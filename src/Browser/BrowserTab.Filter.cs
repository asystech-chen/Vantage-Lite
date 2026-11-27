using System;
using System.IO;
using Microsoft.Web.WebView2.Core;
using VantageLite.Diagnostics;
using VantageLite.Filter;

namespace VantageLite.Browser
{
    /// <summary>
    /// 内容过滤接入：请求级拦截 + 页面级元素隐藏。依赖：FilterRuntime。
    /// 改动注意：WebResourceRequested 在 UI 线程高频触发，判定必须轻；
    /// 内核对异常规则一律按“放行”处理，不能把浏览打断。
    /// </summary>
    public sealed partial class BrowserTab
    {
        private bool _contentFilterActive;
        private bool _contentFilterRegistered;

        private void AttachContentFilter(CoreWebView2 core)
        {
            try
            {
                _contentFilterActive = FilterRuntime.Enabled;
                core.WebResourceRequested += Core_WebResourceRequested;
                core.DOMContentLoaded += Core_DOMContentLoaded;

                if (_contentFilterActive)
                {
                    core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                    _contentFilterRegistered = true;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[tab " + _id + "] 内容过滤接入失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 开关内容过滤。关闭时移除请求过滤器，避免所有子资源都绕行宿主进程。
        /// </summary>
        public void SetContentFilterActive(bool active)
        {
            _contentFilterActive = active;

            CoreWebView2 core = _core;
            if (core == null)
            {
                return;
            }

            try
            {
                if (active && !_contentFilterRegistered)
                {
                    core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                    _contentFilterRegistered = true;
                }
                else if (!active && _contentFilterRegistered)
                {
                    core.RemoveWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                    _contentFilterRegistered = false;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[tab " + _id + "] 内容过滤开关失败：" + ex.Message);
            }
        }

        private void Core_WebResourceRequested(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            try
            {
                if (!FilterRuntime.Enabled)
                {
                    return;
                }

                string source = null;

                try
                {
                    source = _core == null ? null : _core.Source;
                }
                catch (Exception)
                {
                }

                if (!FilterRuntime.ShouldBlock(
                        e.Request.Uri,
                        source,
                        MapResourceType(e.ResourceContext)))
                {
                    return;
                }

                e.Response = _core.Environment.CreateWebResourceResponse(
                    Stream.Null, 403, "Blocked", "Content-Length: 0");
            }
            catch (Exception ex)
            {
                Log.Warn("[tab " + _id + "] 内容过滤判定异常：" + ex.Message);
            }
        }

        private void Core_DOMContentLoaded(object sender, CoreWebView2DOMContentLoadedEventArgs e)
        {
            try
            {
                if (_core == null || !FilterRuntime.Enabled)
                {
                    return;
                }

                string url = _core.Source;
                if (string.IsNullOrEmpty(url) || FilterRuntime.IsProtectedUrl(url))
                {
                    return;
                }

                string script = FilterRuntime.BuildCosmeticScript(url);
                if (string.IsNullOrEmpty(script))
                {
                    return;
                }

                // 失败不影响浏览，结果也不关心。
                _core.ExecuteScriptAsync(script);
            }
            catch (Exception ex)
            {
                Log.Warn("[tab " + _id + "] 内容过滤注入失败：" + ex.Message);
            }
        }

        private static string MapResourceType(CoreWebView2WebResourceContext context)
        {
            switch (context)
            {
                case CoreWebView2WebResourceContext.Document:
                    return "document";
                case CoreWebView2WebResourceContext.Stylesheet:
                    return "stylesheet";
                case CoreWebView2WebResourceContext.Image:
                    return "image";
                case CoreWebView2WebResourceContext.Media:
                    return "media";
                case CoreWebView2WebResourceContext.Font:
                    return "font";
                case CoreWebView2WebResourceContext.Script:
                    return "script";
                case CoreWebView2WebResourceContext.XmlHttpRequest:
                    return "xhr";
                case CoreWebView2WebResourceContext.Fetch:
                    return "fetch";
                case CoreWebView2WebResourceContext.Ping:
                    return "ping";
                default:
                    return "other";
            }
        }
    }
}
