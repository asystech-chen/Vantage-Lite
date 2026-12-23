using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using VantageLite.Diagnostics;

namespace VantageLite.Browser
{
    /// <summary>
    /// 标签生命周期管理：创建、切换、关闭、LRU 丢弃。
    /// 依赖：BrowserTab / Log。改动注意：活动标签永远不挂起、不销毁。
    /// </summary>
    public sealed partial class TabManager : IDisposable
    {
        private readonly Control _host;
        private readonly CoreWebView2Environment _environment;
        private readonly bool _enableDevTools;
        private readonly bool _privateMode;
        private int _maxLiveTabs;
        private int _suspendAfterSeconds;
        private int _discardAfterMinutes;
        private double _defaultZoomFactor = 1.0;
        private bool _passwordAutofillEnabled;
        private readonly List<BrowserTab> _tabs;
        private readonly Timer _maintenanceTimer;

        private int _nextId;
        private int _activationVersion;
        private bool _windowMinimized;
        private bool _disposed;
        private bool _maintenanceBusy;

        public event EventHandler TabsChanged;
        public event EventHandler ActiveTabChanged;
        public event EventHandler<string> NewWindowRequested;
        public event EventHandler<NavigatedEventArgs> Navigated;
        public event EventHandler<string> WebMessage;
        public event EventHandler<TabMessageEventArgs> DetailedMessage;
        public event EventHandler LastTabClosed;
        public event EventHandler<CoreWebView2DownloadStartingEventArgs> DownloadStarting;
        public event EventHandler<bool> FullScreenChanged;
        public event EventHandler<double> ZoomFactorChanged;

        public TabManager(
            Control host,
            CoreWebView2Environment environment,
            bool enableDevTools,
            int maxLiveTabs,
            int suspendAfterSeconds,
            int discardAfterMinutes)
            : this(host, environment, enableDevTools, maxLiveTabs, suspendAfterSeconds, discardAfterMinutes, false)
        {
        }

        public TabManager(
            Control host,
            CoreWebView2Environment environment,
            bool enableDevTools,
            int maxLiveTabs,
            int suspendAfterSeconds,
            int discardAfterMinutes,
            bool privateMode)
        {
            _host = host;
            _environment = environment;
            _enableDevTools = enableDevTools;
            _privateMode = privateMode;
            _maxLiveTabs = Math.Max(1, maxLiveTabs);
            _suspendAfterSeconds = Math.Max(0, suspendAfterSeconds);
            _discardAfterMinutes = Math.Max(0, discardAfterMinutes);
            _tabs = new List<BrowserTab>();
            _nextId = 1;

            _maintenanceTimer = new Timer();
            _maintenanceTimer.Interval = 5000;
            _maintenanceTimer.Tick += MaintenanceTimer_Tick;
            _maintenanceTimer.Start();
        }

        public bool IsPrivate
        {
            get { return _privateMode; }
        }

        public IList<BrowserTab> Tabs
        {
            get { return _tabs; }
        }

        public BrowserTab ActiveTab { get; private set; }

        /// <summary>
        /// 内置页 HTML 提供器：丢弃/自愈后恢复 about:newtab 等页面时重新生成内容。
        /// </summary>
        public Func<string, string> InternalHtmlProvider { get; set; }

        public int MaxLiveTabs
        {
            get { return _maxLiveTabs; }
        }

        public void SetMaxLiveTabs(int maxLiveTabs)
        {
            _maxLiveTabs = Math.Max(1, maxLiveTabs);
        }

        public void SetSuspendAfterSeconds(int seconds)
        {
            _suspendAfterSeconds = Math.Max(0, seconds);
        }

        public void SetDiscardAfterMinutes(int minutes)
        {
            _discardAfterMinutes = Math.Max(0, minutes);
        }

        /// <summary>
        /// 密码保存/自动填充开关：影响之后创建的标签（旧标签已注入的脚本由宿主忽略消息）。
        /// </summary>
        public void SetPasswordAutofillEnabled(bool enabled)
        {
            _passwordAutofillEnabled = enabled && !_privateMode;

            for (int i = 0; i < _tabs.Count; i++)
            {
                BrowserTab tab = _tabs[i];
                tab.PasswordAutofillEnabled = _passwordAutofillEnabled;

                if (tab.IsLive && _passwordAutofillEnabled)
                {
                    tab.InstallPasswordScript();
                }
            }
        }

        /// <summary>
        /// 全局默认缩放：立即应用到现有标签，新/恢复的标签创建时继承。
        /// </summary>
        public void SetDefaultZoomFactor(double factor)
        {
            double clamped = factor < 0.25 ? 0.25 : (factor > 5.0 ? 5.0 : factor);

            if (Math.Abs(_defaultZoomFactor - clamped) < 0.001)
            {
                return;
            }

            _defaultZoomFactor = clamped;

            for (int i = 0; i < _tabs.Count; i++)
            {
                BrowserTab tab = _tabs[i];
                tab.DefaultZoomFactor = _defaultZoomFactor;

                if (tab.IsLive)
                {
                    tab.SetZoomFactor(_defaultZoomFactor);
                }
            }
        }

        /// <summary>
        /// 任取一个存活标签的 Profile；全部挂起/丢弃时返回 null。
        /// </summary>
        public CoreWebView2Profile GetProfile()
        {
            for (int i = 0; i < _tabs.Count; i++)
            {
                CoreWebView2Profile profile = _tabs[i].Profile;
                if (profile != null)
                {
                    return profile;
                }
            }

            return null;
        }

        public Task<BrowserTab> CreateTabAsync(string url)
        {
            return CreateTabAsync(url, null, null);
        }

        public async Task<BrowserTab> CreateTabAsync(string url, string internalAddress, string internalHtml)
        {
            BrowserTab tab = new BrowserTab(_nextId++, _environment, _enableDevTools, url, internalAddress, internalHtml, _privateMode);
            tab.DefaultZoomFactor = _defaultZoomFactor;
            tab.InternalHtmlProvider = InternalHtmlProvider;
            tab.PasswordAutofillEnabled = _passwordAutofillEnabled && !_privateMode;
            WireTab(tab);
            _tabs.Add(tab);
            _host.Controls.Add(tab);
            tab.Dock = DockStyle.Fill;
            // 初始化期间保持可见，避免隐藏父容器导致 WebView2 创建失败；激活时会隐藏其他标签。
            tab.SetContentVisibility(true);

            try
            {
                await tab.EnsureLiveAsync();
            }
            catch (Exception ex)
            {
                Log.Error("[tabs] create failed for tab " + tab.Id, ex);
                await CloseTabAsync(tab.Id, false);
                throw;
            }

            await ActivateTabAsync(tab.Id);

            // 下载目录设置放在标签条刷新之后，避免 Profile COM 调用拖慢新标签出现。
            ApplyDownloadDirectory(tab);
            await EnforceLiveLimitAsync();

            if (_windowMinimized && tab.IsLive)
            {
                tab.SetContentVisibility(false);
                await tab.SuspendAsync();
            }

            LogTabState("create");
            return tab;
        }

        /// <summary>
        /// 新建标签后立即执行上限检查，避免定时器 5 秒间隔内内存冲高。
        /// </summary>
        private async Task EnforceLiveLimitAsync()
        {
            if (_disposed || _maintenanceBusy)
            {
                return;
            }

            _maintenanceBusy = true;

            try
            {
                if (await TrimToLiveLimitAsync())
                {
                    RaiseTabsChanged();
                    LogTabState("limit");
                }
            }
            catch (Exception ex)
            {
                Log.Error("[tabs] enforce limit failed", ex);
            }
            finally
            {
                _maintenanceBusy = false;
            }
        }

        /// <summary>
        /// 会话恢复用：只占位、不创建 WebView2；激活时再由 EnsureLiveAsync 拉起。
        /// </summary>
        public BrowserTab AddPlaceholderTab(string url, string internalAddress, string title)
        {
            BrowserTab tab = new BrowserTab(_nextId++, _environment, _enableDevTools, url, internalAddress, null, _privateMode);
            tab.DefaultZoomFactor = _defaultZoomFactor;
            tab.InternalHtmlProvider = InternalHtmlProvider;
            tab.PasswordAutofillEnabled = _passwordAutofillEnabled && !_privateMode;

            if (!string.IsNullOrWhiteSpace(title))
            {
                tab.SetPlaceholderTitle(title);
            }

            WireTab(tab);
            _tabs.Add(tab);
            _host.Controls.Add(tab);
            tab.Dock = DockStyle.Fill;
            tab.SetContentVisibility(false);
            return tab;
        }

        private void WireTab(BrowserTab tab)
        {
            tab.TitleChanged += TabTitleChanged;
            tab.NewWindowRequested += TabNewWindowRequested;
            tab.Navigated += TabNavigated;
            tab.WebMessage += TabWebMessage;
            tab.DetailedMessage += TabDetailedMessage;
            tab.DownloadStarting += TabDownloadStarting;
            tab.FullScreenChanged += TabFullScreenChanged;
            tab.ZoomFactorChanged += TabZoomFactorChanged;
        }

        private void TabFullScreenChanged(object sender, bool full)
        {
            EventHandler<bool> handler = FullScreenChanged;
            if (handler != null)
            {
                handler(this, full);
            }
        }

        private void TabZoomFactorChanged(object sender, double factor)
        {
            EventHandler<double> handler = ZoomFactorChanged;
            if (handler != null)
            {
                // 转发时保留标签作为 sender，宿主可以过滤掉非活动标签的缩放变化。
                handler(sender, factor);
            }
        }

        public async Task ActivateTabAsync(int id)
        {
            BrowserTab tab = Find(id);
            if (tab == null || _disposed)
            {
                return;
            }

            // 激活序号：连续快速点击时只有最后一次激活可以改焦点。
            int version = ++_activationVersion;

            if (tab == ActiveTab)
            {
                if (tab.IsDiscarded)
                {
                    await tab.EnsureLiveAsync();
                }

                if (version != _activationVersion || _disposed || tab.IsDisposed)
                {
                    return;
                }

                tab.SetContentVisibility(true);
                tab.Resume();
                tab.RestoreStatusBar();
                tab.FocusContent();
                RaiseTabsChanged();
                return;
            }

            if (ActiveTab != null)
            {
                ActiveTab.LastDeactivatedUtc = DateTime.UtcNow;
            }

            ActiveTab = tab;
            tab.LastActivatedUtc = DateTime.UtcNow;
            tab.LastDeactivatedUtc = DateTime.MinValue;

            for (int i = 0; i < _tabs.Count; i++)
            {
                _tabs[i].SetContentVisibility(_tabs[i] == tab);
            }

            if (tab.IsDiscarded)
            {
                try
                {
                    await tab.EnsureLiveAsync();
                }
                catch (Exception ex)
                {
                    Log.Error("[tabs] restore failed for tab " + tab.Id, ex);
                }
            }
            else
            {
                tab.Resume();
            }

            if (version != _activationVersion || _disposed || tab.IsDisposed)
            {
                Log.Debug("[tabs] activation superseded: tab " + tab.Id);
                return;
            }

            tab.RestoreStatusBar();
            tab.FocusContent();
            RaiseActiveChanged();
            RaiseTabsChanged();
            LogTabState("activate");
        }

        public Task CloseTabAsync(int id)
        {
            return CloseTabAsync(id, true);
        }

        private async Task CloseTabAsync(int id, bool keepAlive)
        {
            BrowserTab tab = Find(id);
            if (tab == null)
            {
                return;
            }

            int index = _tabs.IndexOf(tab);
            bool wasActive = (tab == ActiveTab);

            _tabs.Remove(tab);
            _host.Controls.Remove(tab);
            tab.Dispose();

            if (wasActive)
            {
                ActiveTab = null;

                if (_tabs.Count == 0)
                {
                    RaiseActiveChanged();
                    RaiseTabsChanged();
                    LogTabState("close");

                    // 保留一个标签，不直接退出浏览器；由主窗口按设置创建。
                    if (keepAlive && !_disposed)
                    {
                        EventHandler handler = LastTabClosed;

                        if (handler != null)
                        {
                            handler(this, EventArgs.Empty);
                        }
                        else
                        {
                            await CreateTabAsync("about:blank");
                        }
                    }

                    return;
                }

                int nextIndex = Math.Min(index, _tabs.Count - 1);
                await ActivateTabAsync(_tabs[nextIndex].Id);
            }

            RaiseTabsChanged();
            LogTabState("close");
        }

        public void ApplyTheme()
        {
            for (int i = 0; i < _tabs.Count; i++)
            {
                _tabs[i].ApplyTheme();
            }
        }

        public async Task ActivateNextAsync(int direction)
        {
            if (_tabs.Count == 0)
            {
                return;
            }

            int index = ActiveTab == null ? 0 : _tabs.IndexOf(ActiveTab);
            int next = (index + direction + _tabs.Count) % _tabs.Count;
            await ActivateTabAsync(_tabs[next].Id);
        }

        public async Task ActivateIndexAsync(int index)
        {
            if (index < 0 || index >= _tabs.Count)
            {
                return;
            }

            await ActivateTabAsync(_tabs[index].Id);
        }

        /// <summary>
        /// 固定/取消固定标签，并把标签移到固定区末尾/非固定区开头。
        /// </summary>
        public void SetPinned(int id, bool pinned)
        {
            BrowserTab tab = Find(id);

            if (tab == null || tab.IsPinned == pinned)
            {
                return;
            }

            tab.IsPinned = pinned;
            _tabs.Remove(tab);

            int index = 0;
            while (index < _tabs.Count && _tabs[index].IsPinned)
            {
                index++;
            }

            _tabs.Insert(index, tab);
            Log.Info("[tabs] " + (pinned ? "pinned" : "unpinned") + " tab " + id);
            RaiseTabsChanged();
        }

        /// <summary>
        /// 关闭“固定标签”功能时，把所有已固定标签恢复为普通标签。
        /// </summary>
        public void ClearPinned()
        {
            bool changed = false;

            for (int i = 0; i < _tabs.Count; i++)
            {
                if (_tabs[i].IsPinned)
                {
                    _tabs[i].IsPinned = false;
                    changed = true;
                }
            }

            if (changed)
            {
                RaiseTabsChanged();
            }
        }

        /// <summary>
        /// 拖拽排序：把 fromIndex 处的标签移到 toIndex。活动标签与 WebView2 实例都不受影响。
        /// </summary>
        public void MoveTab(int fromIndex, int toIndex)
        {
            if (_disposed || _tabs.Count < 2)
            {
                return;
            }

            if (fromIndex < 0 || fromIndex >= _tabs.Count ||
                toIndex < 0 || toIndex >= _tabs.Count ||
                fromIndex == toIndex)
            {
                return;
            }

            BrowserTab tab = _tabs[fromIndex];
            _tabs.RemoveAt(fromIndex);
            _tabs.Insert(toIndex, tab);

            Log.Info("[tabs] moved tab " + tab.Id + ": " + fromIndex + " -> " + toIndex);
            RaiseTabsChanged();
        }

    }
}
