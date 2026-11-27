using VantageLite.Diagnostics;
using System;
using System.Drawing;
using System.Windows.Forms;
using VantageLite.Browser;
using VantageLite.Filter;
using VantageLite.Storage;
using VantageLite.Theming;

namespace VantageLite.UI
{
    /// <summary>
    /// 设置页「管理规则…」入口。依赖：FilterManagerForm / FilterRuntime。
    /// </summary>
    public sealed partial class MainForm
    {
        private void ApplyContentFilterToTabs(bool active)
        {
            ApplyToTabs(_normalTabManager, active);
            ApplyToTabs(_privateTabManager, active);
        }

        private static void ApplyToTabs(TabManager manager, bool active)
        {
            if (manager == null)
            {
                return;
            }

            System.Collections.Generic.IList<BrowserTab> tabs = manager.Tabs;
            for (int i = 0; i < tabs.Count; i++)
            {
                if (tabs[i] != null)
                {
                    tabs[i].SetContentFilterActive(active);
                }
            }
        }

        private void UpdateFilterButtonState()
        {
            if (_navigationBar == null)
            {
                return;
            }

            BrowserTab tab = ActiveTab;
            string url = tab == null ? null : tab.Url;
            bool available = FilterRuntime.SiteKey(url) != null;
            bool active = available && FilterRuntime.IsActiveForSite(url);
            _navigationBar.SetFilterState(active, available);
        }

        private FilterPopup _filterPopup;

        private void ShowFilterPopup()
        {
            if (_filterPopup != null && !_filterPopup.IsDisposed)
            {
                _filterPopup.Close();
                _filterPopup = null;
                return;
            }

            BrowserTab tab = ActiveTab;
            string url = tab == null ? null : tab.Url;

            if (FilterRuntime.SiteKey(url) == null)
            {
                return;
            }

            FilterPopup popup = new FilterPopup(
                url,
                delegate { ToggleFilterForSite(url); },
                delegate(string id, bool enabled) { FilterRuntime.SetListEnabled(id, enabled); },
                delegate { ShowFilterManager(); },
                delegate { Reload(); });

            Rectangle anchor = _navigationBar.GetFilterButtonScreenBounds();
            Rectangle area = Screen.FromControl(this).WorkingArea;
            int x = anchor.Right - popup.Width;
            int y = anchor.Bottom + WindowChrome.Scale(6);
            x = Math.Max(area.Left + 8, Math.Min(x, area.Right - popup.Width - 8));
            y = Math.Min(y, area.Bottom - popup.Height - 8);
            popup.Location = new Point(x, y);

            popup.FormClosed += delegate { _filterPopup = null; };
            _filterPopup = popup;
            popup.Show(this);
            popup.Activate();
        }

        private void CloseFilterPopup()
        {
            if (_filterPopup != null && !_filterPopup.IsDisposed)
            {
                _filterPopup.Close();
            }

            _filterPopup = null;
        }

        private void ToggleFilterForSite(string url)
        {
            if (FilterRuntime.SiteKey(url) == null)
            {
                return;
            }

            if (FilterRuntime.Enabled)
            {
                FilterRuntime.SetSitePaused(url, !FilterRuntime.IsPausedForSite(url));
            }
            else
            {
                FilterRuntime.SetSiteForced(url, !FilterRuntime.IsForcedForSite(url));
            }

            UpdateFilterButtonState();

            if (_filterPopup != null && !_filterPopup.IsDisposed)
            {
                _filterPopup.RefreshState();
            }

            // 元素隐藏是页面加载时注入的，改完重载一次才能看到效果。
            BrowserTab tab = ActiveTab;
            if (tab != null && string.Equals(tab.Url, url, StringComparison.OrdinalIgnoreCase))
            {
                Reload();
            }

            Log.Info("内容过滤站点覆盖：" + FilterRuntime.SiteKey(url) + " -> " +
                     (FilterRuntime.IsActiveForSite(url) ? "active" : "paused"));
        }

        private void ShowFilterManager()
        {
            using (FilterManagerForm dialog = new FilterManagerForm())
            {
                dialog.ShowDialog(this);
            }

            // 规则或开关可能变化，统一重编译一次（带签名缓存，未变化时立即返回）。
            FilterRuntime.Rebuild();
            UpdateFilterButtonState();

            if (_filterPopup != null && !_filterPopup.IsDisposed)
            {
                _filterPopup.RefreshState();
            }

            Log.Info("内容过滤规则管理器已关闭");
        }
    }
}
