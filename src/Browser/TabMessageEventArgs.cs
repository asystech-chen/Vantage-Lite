using System;

namespace VantageLite.Browser
{
    /// <summary>
    /// 带来源与所属标签的 web message 事件参数（密码等需要校验来源的消息使用）。
    /// 依赖：无。改动注意：Source 是 WebView2 提供的发送方 URL，不能信任消息体里的 origin。
    /// </summary>
    public sealed class TabMessageEventArgs : EventArgs
    {
        public TabMessageEventArgs(BrowserTab tab, string text, string source)
        {
            Tab = tab;
            Text = text;
            Source = source;
        }

        public BrowserTab Tab { get; private set; }

        public string Text { get; private set; }

        public string Source { get; private set; }
    }
}
