using System;
using VantageLite.Localization;
using System.IO;
using System.Net;
using System.Text;

namespace VantageLite.Filter
{
    /// <summary>
    /// 订阅规则下载。依赖：无（BCL 的 HttpWebRequest）。
    /// 改动注意：只接受 http/https、限制 8MB、失败不覆盖旧文件；TLS 尽量跟随系统能力。
    /// </summary>
    internal static class FilterListUpdater
    {
        private const int MaxBytes = 8 * 1024 * 1024;

        public static string Fetch(string url, out string error)
        {
            error = null;

            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                error = Loc.T("filter.error.urlScheme");
                return null;
            }

            EnableModernTls();

            try
            {
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(uri);
                request.Method = "GET";
                request.Timeout = 20000;
                request.ReadWriteTimeout = 20000;
                request.AllowAutoRedirect = true;
                request.MaximumAutomaticRedirections = 5;
                request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                request.UserAgent = "VantageLite/1.0 (+https://asystech.cn/vantage/lite/)";

                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                using (Stream stream = response.GetResponseStream())
                {
                    if (stream == null)
                    {
                        error = Loc.T("filter.error.emptyResponse");
                        return null;
                    }

                    using (MemoryStream buffer = new MemoryStream())
                    {
                        byte[] chunk = new byte[16384];
                        int total = 0;
                        int read;

                        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
                        {
                            total += read;
                            if (total > MaxBytes)
                            {
                                error = Loc.T("filter.error.tooLarge");
                                return null;
                            }

                            buffer.Write(chunk, 0, read);
                        }

                        string text = Decode(buffer.ToArray());
                        if (LooksLikeHtml(text))
                        {
                            error = Loc.T("filter.error.notRules");
                            return null;
                        }

                        return text;
                    }
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        private static void EnableModernTls()
        {
            try
            {
                // 交给系统选择：Win10 走 TLS 1.2，Win11 还可用 TLS 1.3。
                ServicePointManager.SecurityProtocol = SecurityProtocolType.SystemDefault;
            }
            catch (Exception)
            {
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                }
                catch (Exception)
                {
                }
            }

            ServicePointManager.Expect100Continue = false;
        }

        private static string Decode(byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                return string.Empty;
            }

            int offset = 0;
            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            {
                offset = 3;
            }

            return Encoding.UTF8.GetString(data, offset, data.Length - offset);
        }

        private static bool LooksLikeHtml(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            string head = text.TrimStart();
            if (head.Length > 512)
            {
                head = head.Substring(0, 512);
            }

            head = head.ToLowerInvariant();
            return head.StartsWith("<!doctype") || head.StartsWith("<html") ||
                   (head.IndexOf("<body", StringComparison.Ordinal) >= 0 &&
                    head.IndexOf("[adblock", StringComparison.Ordinal) < 0);
        }
    }
}
