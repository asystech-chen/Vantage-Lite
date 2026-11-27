using System;
using VantageLite.Localization;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using VantageLite.Browser;
using VantageLite.Filter;
using VantageLite.Diagnostics;

namespace VantageLite.UI
{
    /// <summary>
    /// MainForm 的事件处理：标签管理器事件、活动标签事件转发。
    /// 依赖：TabManager / BrowserTab。改动注意：只处理活动标签的 UI 更新，后台标签只更新标签条。
    /// </summary>
    public sealed partial class MainForm
    {
        private void TabManager_TabsChanged(object sender, EventArgs e)
        {
            MarkSessionDirty(sender);

            if (!ReferenceEquals(sender, _tabManager))
            {
                return;
            }

            if (_tabStrip != null && _tabManager != null)
            {
                _tabStrip.Sync(_tabManager.Tabs, _tabManager.ActiveTab);
            }
        }

        private void TabManager_ActiveTabChanged(object sender, EventArgs e)
        {
            MarkSessionDirty(sender);

            if (!ReferenceEquals(sender, _tabManager))
            {
                return;
            }

            AttachActiveTab();
            UpdateFromActiveTab();
            ApplyInternalPageTheme(ActiveTab);
            UpdateZoomIndicator(ActiveTab);

            BrowserTab active = ActiveTab;

            if (_autoFallbacks != null &&
                (active == null || active.Id != _autoFallbackTabId))
            {
                ClearAutoFallback();
            }
        }

        private void TabStrip_TabSelected(object sender, int id)
        {
            ActivateTabById(id);
        }

        private void TabManager_ZoomFactorChanged(object sender, double factor)
        {
            BrowserTab tab = sender as BrowserTab;

            if (tab == null || !ReferenceEquals(tab, ActiveTab))
            {
                return;
            }

            UpdateZoomIndicator(tab);
        }

        private void UpdateZoomIndicator(BrowserTab tab)
        {
            if (_navigationBar != null)
            {
                _navigationBar.SetZoom(tab == null ? 1.0 : tab.ZoomFactor);
            }
        }

        private static readonly double[] ZoomSteps =
        {
            0.25, 0.33, 0.5, 0.67, 0.75, 0.8, 0.9, 1.0,
            1.1, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0, 4.0, 5.0
        };

        private async void StepActiveTabZoom(int direction)
        {
            BrowserTab tab = ActiveTab;

            if (tab == null || direction == 0)
            {
                return;
            }

            double current = tab.ZoomFactor;
            int nearest = 0;

            for (int i = 1; i < ZoomSteps.Length; i++)
            {
                if (Math.Abs(ZoomSteps[i] - current) < Math.Abs(ZoomSteps[nearest] - current))
                {
                    nearest = i;
                }
            }

            int target = Math.Max(0, Math.Min(ZoomSteps.Length - 1, nearest + (direction > 0 ? 1 : -1)));
            double factor = ZoomSteps[target];

            tab.SetZoomFactor(factor);
            _navigationBar.SetZoom(factor);

            await Task.Delay(150);

            if (!IsDisposed && ReferenceEquals(tab, ActiveTab))
            {
                UpdateZoomIndicator(tab);
            }
        }

        private async void ResetActiveTabZoom()
        {
            BrowserTab tab = ActiveTab;

            if (tab == null)
            {
                return;
            }

            double target = _settings == null
                ? 1.0
                : _settings.DefaultZoomPercent / 100.0;

            tab.SetZoomFactor(target);

            // 不依赖事件：先直接把指示器归零，随后再按内核真实值校正一次。
            _navigationBar.SetZoom(target);

            await Task.Delay(150);

            if (!IsDisposed && ReferenceEquals(tab, ActiveTab))
            {
                UpdateZoomIndicator(tab);
            }
        }

        private void TabStrip_TabCloseRequested(object sender, int id)
        {
            CloseTabById(id);
        }

        private void ApplyDefaultZoom()
        {
            if (_settings == null)
            {
                return;
            }

            double factor = _settings.DefaultZoomPercent / 100.0;

            if (_normalTabManager != null)
            {
                _normalTabManager.SetDefaultZoomFactor(factor);
            }

            if (_privateTabManager != null)
            {
                _privateTabManager.SetDefaultZoomFactor(factor);
            }

            UpdateZoomIndicator(ActiveTab);
        }

        private void ApplyZoomMode()
        {
            if (_navigationBar == null || _settings == null)
            {
                return;
            }

            _navigationBar.SetZoomMode(
                _settings.ShowZoomControls,
                _settings.DefaultZoomPercent / 100.0);
            UpdateZoomIndicator(ActiveTab);
        }

        private void ApplyTabMouseSettings()
        {
            if (_tabStrip == null || _settings == null)
            {
                return;
            }

            _tabStrip.DoubleClickCloseEnabled = _settings.TabDoubleClickClose;
            _tabStrip.MiddleClickCloseEnabled = _settings.TabMiddleClickClose;

            if (!_settings.PinnedTabs)
            {
                if (_normalTabManager != null)
                {
                    _normalTabManager.ClearPinned();
                }

                if (_privateTabManager != null)
                {
                    _privateTabManager.ClearPinned();
                }
            }
        }

        private void TabStrip_TabMuteToggleRequested(object sender, int id)
        {
            BrowserTab tab = FindTabById(id);

            if (tab != null)
            {
                tab.ToggleMute();
            }
        }

        private void TabStrip_NewTabRequested(object sender, EventArgs e)
        {
            CreateNewTab();
        }

        private void TabStrip_TabReorderRequested(object sender, TabReorderEventArgs e)
        {
            if (_tabManager != null)
            {
                _tabManager.MoveTab(e.FromIndex, e.ToIndex);
            }
        }

        /// <summary>
        /// 标签条右键菜单：标签上显示标签操作，空白处只显示新建/重新打开。
        /// </summary>
        private void TabStrip_ContextMenuRequested(object sender, TabContextEventArgs e)
        {
            if (_tabManager == null)
            {
                return;
            }

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;
            menu.Font = VantageLite.Theming.ThemeFonts.UiPx(9.5F);
            VantageLite.Theming.ThemeManager.ApplyMenuTheme(menu);

            if (e.TabId > 0)
            {
                BuildTabContextMenu(menu, e.TabId);
            }
            else
            {
                menu.Items.Add(AddMenuItem(Loc.T("menu.newTab"), delegate { CreateNewTab(); }));
                menu.Items.Add(CreateReopenMenuItem());
            }

            menu.Closed += delegate { DisposeMenu(menu); };
            // 标签菜单条目短，保持原生宽度；固定宽度会在右侧留下大片空白。
            MenuPositioner.Show(menu, this, e.ScreenPoint, false);
        }

        private void BuildTabContextMenu(ContextMenuStrip menu, int tabId)
        {
            BrowserTab tab = FindTabById(tabId);

            if (tab == null)
            {
                return;
            }

            int index = IndexOfTab(tabId);
            int count = _tabManager.Tabs.Count;

            if (_settings != null && _settings.PinnedTabs)
            {
                menu.Items.Add(AddMenuItem(
                    Loc.T(tab.IsPinned ? "tab.unpin" : "tab.pin"),
                    delegate { _tabManager.SetPinned(tabId, !tab.IsPinned); }));
            }

            menu.Items.Add(AddMenuItem(
                Loc.T(tab.IsMuted ? "tab.unmute" : "tab.mute"),
                delegate { tab.ToggleMute(); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(AddMenuItem(Loc.T("tab.copy"), delegate { DuplicateTab(tabId); }));

            ToolStripMenuItem closeOthers = AddMenuItem(Loc.T("tab.closeOthers"), delegate { CloseOtherTabs(tabId); });
            closeOthers.Enabled = count > 1;
            menu.Items.Add(closeOthers);

            ToolStripMenuItem closeRight = AddMenuItem(Loc.T("tab.closeRight"), delegate { CloseTabsToRight(tabId); });
            closeRight.Enabled = index >= 0 && index < count - 1;
            menu.Items.Add(closeRight);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(CreateReopenMenuItem());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(AddMenuItem(Loc.T("tab.close"), delegate { CloseTabById(tabId); }));
        }

        private ToolStripMenuItem CreateReopenMenuItem()
        {
            ToolStripMenuItem item = AddMenuItem(Loc.T("tab.reopen"), delegate { ReopenClosedTab(); });
            item.Enabled = _closedTabs.Count > 0;
            return item;
        }

        private void DisposeMenu(ContextMenuStrip menu)
        {
            if (IsHandleCreated)
            {
                try
                {
                    BeginInvoke(new Action(menu.Dispose));
                    return;
                }
                catch
                {
                }
            }

            menu.Dispose();
        }

        private async void ActivateTabById(int id)
        {
            if (_tabManager != null)
            {
                await _tabManager.ActivateTabAsync(id);
            }
        }

        private async void CloseTabById(int id)
        {
            if (_tabManager == null)
            {
                return;
            }

            RememberClosedTab(id);

            try
            {
                await _tabManager.CloseTabAsync(id);
            }
            catch (Exception ex)
            {
                Log.Error("Close tab failed", ex);
            }
        }

        private void AttachActiveTab()
        {
            BrowserTab next = ActiveTab;
            if (_attachedTab == next)
            {
                return;
            }

            DetachTab(_attachedTab);
            _attachedTab = next;
            AttachTab(next);
        }

        private void AttachTab(BrowserTab tab)
        {
            if (tab == null)
            {
                return;
            }

            tab.TitleChanged += Tab_TitleChanged;
            tab.AddressChanged += Tab_AddressChanged;
            tab.NavigationStateChanged += Tab_NavigationStateChanged;
            tab.LoadingChanged += Tab_LoadingChanged;
            tab.ProcessFailed += Tab_ProcessFailed;
            tab.NavigationFailed += Tab_NavigationFailed;
        }

        private void DetachTab(BrowserTab tab)
        {
            if (tab == null)
            {
                return;
            }

            tab.TitleChanged -= Tab_TitleChanged;
            tab.AddressChanged -= Tab_AddressChanged;
            tab.NavigationStateChanged -= Tab_NavigationStateChanged;
            tab.LoadingChanged -= Tab_LoadingChanged;
            tab.ProcessFailed -= Tab_ProcessFailed;
            tab.NavigationFailed -= Tab_NavigationFailed;
        }

        private void Tab_TitleChanged(object sender, string title)
        {
            if (sender == ActiveTab)
            {
                UpdateWindowTitle();
            }
        }

        private void Tab_AddressChanged(object sender, string url)
        {
            if (sender == ActiveTab)
            {
                _navigationBar.SetAddress(url);
                UpdateBookmarkState();
            }
        }

        /// <summary>
        /// 地址栏自动补全：HTTPS 失败后按候选序列尝试 www / http。
        /// </summary>
        private void Tab_NavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            BrowserTab tab = sender as BrowserTab;

            if (tab == null || _autoFallbacks == null || _autoFallbackTried == null)
            {
                return;
            }

            if (tab.Id != _autoFallbackTabId)
            {
                return;
            }

            if (_autoFallbackIndex < 0 || _autoFallbackIndex >= _autoFallbacks.Length)
            {
                ClearAutoFallback();
                return;
            }

            if (!string.Equals(e.Url, _autoFallbacks[_autoFallbackIndex], StringComparison.OrdinalIgnoreCase))
            {
                ClearAutoFallback();
                return;
            }

            int next = FindNextAutoFallback(e.Status);

            if (next < 0)
            {
                ClearAutoFallback();
                return;
            }

            _autoFallbackIndex = next;
            _autoFallbackTried[next] = true;

            Log.Info("[auto] " + e.Status + " -> " + _autoFallbacks[next]);
            tab.Navigate(_autoFallbacks[next]);
        }

        /// <summary>
        /// 解析失败类型：DNS 失败尝试同协议的 www 变体，连接失败尝试 http 变体。
        /// 证书错误不降级、不绕过。
        /// </summary>
        private int FindNextAutoFallback(CoreWebView2WebErrorStatus status)
        {
            if (_autoFallbacks == null || _autoFallbackTried == null)
            {
                return -1;
            }

            bool dnsFailure = status == CoreWebView2WebErrorStatus.HostNameNotResolved;
            bool connectFailure =
                status == CoreWebView2WebErrorStatus.CannotConnect ||
                status == CoreWebView2WebErrorStatus.Timeout ||
                status == CoreWebView2WebErrorStatus.ServerUnreachable;

            if (!dnsFailure && !connectFailure)
            {
                return -1;
            }

            for (int i = 0; i < _autoFallbacks.Length; i++)
            {
                if (_autoFallbackTried[i])
                {
                    continue;
                }

                Uri uri;
                if (!Uri.TryCreate(_autoFallbacks[i], UriKind.Absolute, out uri))
                {
                    continue;
                }

                if (dnsFailure)
                {
                    if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
                        uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
                    {
                        return i;
                    }
                }
                else if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
        }

        private void TabManager_Navigated(object sender, NavigatedEventArgs e)
        {
            MarkSessionDirty(sender);

            if (!ReferenceEquals(sender, _tabManager))
            {
                return;
            }

            UpdateFilterButtonState();

            if (e != null && !string.IsNullOrEmpty(e.Url))
            {
                if (_filterPopup != null && !_filterPopup.IsDisposed &&
                    !string.Equals(_filterPopup.SiteKey, FilterRuntime.SiteKey(e.Url), StringComparison.OrdinalIgnoreCase))
                {
                    CloseFilterPopup();
                }
                else if (_filterPopup != null && !_filterPopup.IsDisposed)
                {
                    _filterPopup.RefreshState();
                }
            }

            // 隐私工作区的访问不写入历史。
            if (_privacyMode)
            {
                return;
            }

            if (e == null || string.IsNullOrEmpty(e.Url))
            {
                return;
            }

            _history.Add(e.Url, e.Title);
        }

        private void Tab_NavigationStateChanged(object sender, EventArgs e)
        {
            if (sender == ActiveTab)
            {
                UpdateNavigationState();
            }
        }

        private void Tab_LoadingChanged(object sender, bool loading)
        {
            if (sender == ActiveTab)
            {
                _navigationBar.SetLoading(loading);
            }
        }

        private async void TabManager_NewWindowRequested(object sender, string url)
        {
            if (!ReferenceEquals(sender, _tabManager) || _tabManager == null)
            {
                return;
            }

            try
            {
                await _tabManager.CreateTabAsync(url);
            }
            catch (Exception ex)
            {
                Log.Error("Open new tab failed: " + url, ex);
            }
        }

        private async void MainForm_Resize(object sender, EventArgs e)
        {
            if (_tabManager == null)
            {
                return;
            }

            bool minimized = WindowState == FormWindowState.Minimized;

            if (minimized != _minimized)
            {
                _minimized = minimized;

                try
                {
                    await _tabManager.SetMinimizedAsync(minimized);
                }
                catch (Exception ex)
                {
                    Log.Error("window state transition failed", ex);
                }
            }

            if (minimized)
            {
                return;
            }

            // 缩放期间先关掉链接预览条，避免它停在旧位置；停止缩放后再恢复。
            BrowserTab active = ActiveTab;
            if (active != null)
            {
                active.SuppressStatusBar();
            }

            _resizeSettleTimer.Stop();
            _resizeSettleTimer.Start();
        }

        private void ResizeSettleTimer_Tick(object sender, EventArgs e)
        {
            _resizeSettleTimer.Stop();

            BrowserTab active = ActiveTab;
            if (active != null)
            {
                active.RestoreStatusBar();
            }
        }

        private void Tab_ProcessFailed(object sender, string kind)
        {
            if (sender != ActiveTab)
            {
                return;
            }

            MessageDialog.Show(
                this,
                Loc.T("tab.crash") + "\n" + kind,
                "Vantage Lite",
                MessageBoxButtons.OK);
        }

    }
}
