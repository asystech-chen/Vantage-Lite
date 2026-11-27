using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using VantageLite.Diagnostics;
using VantageLite.Storage;

namespace VantageLite.Filter
{
    /// <summary>
    /// 内容过滤运行时：持有内核实例、负责编译/缓存/热切换。
    /// 依赖：NativeAdblock、FilterListStore。
    /// 改动注意：引擎切换在锁内完成，WebView2 事件（UI 线程）与后台编译不会同时触碰旧实例。
    /// </summary>
    internal static class FilterRuntime
    {
        private static readonly object Gate = new object();

        private static FilterListStore _store;
        private static bool _enabled;
        private static bool _building;
        private static bool _rebuildPending;
        private static NativeEngine _engine;
        private static string _signature;

        internal sealed class FilterStats
        {
            public long Total;
            public long Blocked;
        }

        private static readonly Dictionary<string, FilterStats> _stats =
            new Dictionary<string, FilterStats>(StringComparer.Ordinal);

        // 按站点的临时覆盖：仅本次运行有效，不写入 settings.json。
        private static readonly HashSet<string> _pausedSites = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> _forcedSites = new HashSet<string>(StringComparer.Ordinal);

        public static bool Enabled
        {
            get
            {
                lock (Gate)
                {
                    return _enabled;
                }
            }
        }

        public static bool IsReady
        {
            get
            {
                lock (Gate)
                {
                    return _engine != null;
                }
            }
        }

        public static void Initialize(AppSettings settings, string dataDirectory)
        {
            lock (Gate)
            {
                _store = new FilterListStore(dataDirectory);
                _enabled = settings != null && settings.EnableContentFilter;
            }

            if (!_enabled)
            {
                return;
            }

            if (!NativeAdblock.TryEnsureLoaded())
            {
                Log.Warn("内容过滤已开启，但内核不可用");
                return;
            }

            Rebuild();
        }

        public static void SetEnabled(bool enabled)
        {
            NativeEngine retired = null;

            lock (Gate)
            {
                _enabled = enabled;
                if (!enabled)
                {
                    retired = _engine;
                    _engine = null;
                    _signature = null;
                }
            }

            if (retired != null)
            {
                retired.Dispose();
            }

            if (enabled && NativeAdblock.TryEnsureLoaded())
            {
                Rebuild();
            }
        }

        public static void Rebuild()
        {
            lock (Gate)
            {
                if (_store == null || (!_enabled && _forcedSites.Count == 0))
                {
                    return;
                }

                if (_building)
                {
                    _rebuildPending = true;
                    return;
                }

                _building = true;
            }

            Task.Run(new Action(BuildWorker));
        }

        /// <summary>
        /// 站点键：主机名小写并去掉 www. 前缀。非 http(s) 返回 null。
        /// </summary>
        public static string SiteKey(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                return null;
            }

            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                return null;
            }

            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            {
                return null;
            }

            string host = uri.Host;
            if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            {
                host = host.Substring(4);
            }

            return host.ToLowerInvariant();
        }

        public static bool IsPausedForSite(string url)
        {
            string site = SiteKey(url);
            if (site == null)
            {
                return false;
            }

            lock (Gate)
            {
                return _pausedSites.Contains(site);
            }
        }

        public static bool IsForcedForSite(string url)
        {
            string site = SiteKey(url);
            if (site == null)
            {
                return false;
            }

            lock (Gate)
            {
                return _forcedSites.Contains(site);
            }
        }

        public static bool IsActiveForSite(string url)
        {
            string site = SiteKey(url);
            if (site == null)
            {
                return false;
            }

            lock (Gate)
            {
                if (_pausedSites.Contains(site))
                {
                    return false;
                }

                return _enabled || _forcedSites.Contains(site);
            }
        }

        public static void SetSitePaused(string url, bool paused)
        {
            string site = SiteKey(url);
            if (site == null)
            {
                return;
            }

            lock (Gate)
            {
                if (paused)
                {
                    _pausedSites.Add(site);
                }
                else
                {
                    _pausedSites.Remove(site);
                }
            }
        }

        public static void SetSiteForced(string url, bool forced)
        {
            string site = SiteKey(url);
            if (site == null)
            {
                return;
            }

            bool needBuild = false;

            lock (Gate)
            {
                if (forced)
                {
                    _forcedSites.Add(site);
                    needBuild = _engine == null;
                }
                else
                {
                    _forcedSites.Remove(site);
                }
            }

            if (forced && needBuild && NativeAdblock.TryEnsureLoaded())
            {
                Rebuild();
            }
        }

        public static FilterStats GetStats(string url)
        {
            string site = SiteKey(url);
            if (site == null)
            {
                return null;
            }

            lock (Gate)
            {
                FilterStats stats;
                if (!_stats.TryGetValue(site, out stats))
                {
                    return null;
                }

                return new FilterStats { Total = stats.Total, Blocked = stats.Blocked };
            }
        }

        public static void ResetStats(string url)
        {
            string site = SiteKey(url);
            if (site == null)
            {
                return;
            }

            lock (Gate)
            {
                _stats.Remove(site);
            }
        }

        public static FilterListCollection LoadLists()
        {
            lock (Gate)
            {
                return _store == null ? null : _store.Load();
            }
        }

        public static bool SetListEnabled(string listId, bool enabled)
        {
            FilterListCollection collection;
            FilterListStore store;

            lock (Gate)
            {
                store = _store;
                if (store == null)
                {
                    return false;
                }

                collection = store.Load();
            }

            if (collection == null || collection.Lists == null)
            {
                return false;
            }

            bool found = false;
            for (int i = 0; i < collection.Lists.Count; i++)
            {
                FilterListInfo list = collection.Lists[i];
                if (list != null && string.Equals(list.Id, listId, StringComparison.Ordinal))
                {
                    list.Enabled = enabled;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }

            store.Save(collection);
            Rebuild();
            return true;
        }

        /// <summary>
        /// 内置页 / 本地页的硬编码白名单，优先级高于任何用户规则。
        /// 规则再怎么改，管理界面本身都不会被自己的过滤器挡住。
        /// </summary>
        internal static bool IsProtectedUrl(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                return false;
            }

            return url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("vantage:", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("edge:", StringComparison.OrdinalIgnoreCase);
        }

        public static bool ShouldBlock(string url, string sourceUrl, string requestType)
        {
            // 白名单在锁外先判：目标或来源任一为内置页，直接放行。
            if (IsProtectedUrl(url) || IsProtectedUrl(sourceUrl))
            {
                return false;
            }

            // 主文档按目标站点判定；子资源按“发起页”判定（暂停某站即放行它加载的一切）。
            string site = string.Equals(requestType, "document", StringComparison.OrdinalIgnoreCase)
                ? SiteKey(url)
                : SiteKey(sourceUrl);
            if (site == null)
            {
                site = SiteKey(url);
            }

            lock (Gate)
            {
                if (site != null && _pausedSites.Contains(site))
                {
                    return false;
                }

                bool active = _enabled || (site != null && _forcedSites.Contains(site));
                if (!active || _engine == null)
                {
                    return false;
                }

                bool blocked = _engine.Check(url, sourceUrl, requestType);

                if (site != null)
                {
                    FilterStats stats;
                    if (!_stats.TryGetValue(site, out stats))
                    {
                        stats = new FilterStats();
                        _stats[site] = stats;
                    }

                    stats.Total++;
                    if (blocked)
                    {
                        stats.Blocked++;
                    }
                }

                return blocked;
            }
        }

        /// <summary>
        /// 生成页面级注入脚本（元素隐藏 + scriptlet）。没有命中时返回 null。
        /// </summary>
        public static string BuildCosmeticScript(string pageUrl)
        {
            lock (Gate)
            {
                if (_engine == null || string.IsNullOrEmpty(pageUrl))
                {
                    return null;
                }

                string site = SiteKey(pageUrl);
                if (site != null && _pausedSites.Contains(site))
                {
                    return null;
                }

                if (!_enabled && (site == null || !_forcedSites.Contains(site)))
                {
                    return null;
                }

                string selectors = _engine.CosmeticSelectors(pageUrl);
                string script = _engine.CosmeticScript(pageUrl);

                if (string.IsNullOrEmpty(selectors) && string.IsNullOrEmpty(script))
                {
                    return null;
                }

                StringBuilder css = new StringBuilder();

                if (!string.IsNullOrEmpty(selectors))
                {
                    string[] lines = selectors.Replace("\r\n", "\n").Split('\n');
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string selector = lines[i].Trim();
                        if (selector.Length == 0 || selector[0] == '{')
                        {
                            // 跳过 procedural 规则（JSON），标准 CSS 无法表达。
                            continue;
                        }

                        css.Append(selector).Append("{display:none !important}\n");
                    }
                }

                StringBuilder js = new StringBuilder();
                js.Append("(function(){try{");

                if (css.Length > 0)
                {
                    js.Append("var css=").Append(JsString(css.ToString())).Append(";");
                    js.Append("var apply=function(){try{var p=document.head||document.documentElement;")
                      .Append("if(!p){return;}var s=document.createElement('style');s.textContent=css;p.appendChild(s);}")
                      .Append("catch(e){}};apply();")
                      .Append("if(document.readyState==='loading'){document.addEventListener('DOMContentLoaded',apply,{once:true});}");
                }

                if (!string.IsNullOrEmpty(script))
                {
                    js.Append("try{").Append(script).Append("}catch(e){}");
                }

                js.Append("}catch(e){}})();");
                return js.ToString();
            }
        }

        private static void BuildWorker()
        {
            NativeEngine built = null;

            try
            {
                FilterListStore store;
                lock (Gate)
                {
                    store = _store;
                }

                if (store == null)
                {
                    return;
                }

                lock (Gate)
                {
                    if (!_enabled && _forcedSites.Count == 0)
                    {
                        return;
                    }
                }

                FilterListCollection collection = store.Load();
                StringBuilder standard = new StringBuilder();
                StringBuilder hosts = new StringBuilder();
                int enabledCount = 0;
                ulong hash = 1469598103934665603UL;

                for (int i = 0; i < collection.Lists.Count; i++)
                {
                    FilterListInfo list = collection.Lists[i];
                    if (list == null || !list.Enabled)
                    {
                        continue;
                    }

                    string text = store.ReadRules(list);
                    hash = Mix(hash, list.Id);
                    hash = Mix(hash, text ?? string.Empty);
                    hash = Mix(hash, list.Format ?? string.Empty);

                    if (list.IsHostsFormat)
                    {
                        hosts.Append(text).Append('\n');
                    }
                    else
                    {
                        standard.Append(text).Append('\n');
                    }

                    enabledCount++;
                }

                string signature = hash.ToString("x16") + "-" + enabledCount.ToString();

                lock (Gate)
                {
                    if (signature == _signature && _engine != null)
                    {
                        return;
                    }
                }

                built = new NativeEngine();
                if (!built.IsValid)
                {
                    Log.Warn("内容过滤内核句柄创建失败");
                    return;
                }

                bool ok = false;
                bool cacheHit = false;

                if (ReadSignature(store) == signature)
                {
                    byte[] cached = ReadCache(store);
                    if (cached != null)
                    {
                        ok = built.Load(cached);
                        cacheHit = ok;
                    }
                }

                if (!ok)
                {
                    ok = built.Build(standard.ToString(), hosts.ToString());
                }

                if (!ok)
                {
                    Log.Error("内容过滤规则编译失败（列表可能损坏）");
                    return;
                }

                if (!cacheHit)
                {
                    byte[] data = built.Serialize();
                    if (data != null)
                    {
                        WriteCache(store, data);
                        WriteSignature(store, signature);
                    }
                }

                NativeEngine retired = null;

                lock (Gate)
                {
                    if (!_enabled && _forcedSites.Count == 0)
                    {
                        // 编译期间被关闭：丢弃结果，保持关闭状态。
                        built.Dispose();
                        built = null;
                        return;
                    }

                    retired = _engine;
                    _engine = built;
                    _signature = signature;
                    built = null;
                }

                if (retired != null)
                {
                    retired.Dispose();
                }

                Log.Info("内容过滤已生效：" + enabledCount + " 个列表");
            }
            catch (Exception ex)
            {
                Log.Error("内容过滤编译异常：" + ex.Message);
            }
            finally
            {
                if (built != null)
                {
                    built.Dispose();
                }

                bool again;

                lock (Gate)
                {
                    _building = false;
                    again = _rebuildPending;
                    _rebuildPending = false;
                }

                if (again)
                {
                    Rebuild();
                }
            }
        }

        private static byte[] ReadCache(FilterListStore store)
        {
            try
            {
                string path = store.EngineCacheFile;
                return File.Exists(path) ? File.ReadAllBytes(path) : null;
            }
            catch (Exception ex)
            {
                Log.Warn("读取内容过滤缓存失败：" + ex.Message);
                return null;
            }
        }

        private static void WriteCache(FilterListStore store, byte[] data)
        {
            try
            {
                Directory.CreateDirectory(store.Root);
                File.WriteAllBytes(store.EngineCacheFile, data);
            }
            catch (Exception ex)
            {
                Log.Warn("写入内容过滤缓存失败：" + ex.Message);
            }
        }

        private static string ReadSignature(FilterListStore store)
        {
            try
            {
                string path = store.EngineSignatureFile;
                return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void WriteSignature(FilterListStore store, string signature)
        {
            try
            {
                File.WriteAllText(store.EngineSignatureFile, signature, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Log.Warn("写入内容过滤签名失败：" + ex.Message);
            }
        }

        private static ulong Mix(ulong hash, string text)
        {
            if (text != null)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    hash ^= text[i];
                    hash *= 1099511628211UL;
                }
            }

            hash ^= 0xFFUL;
            hash *= 1099511628211UL;
            return hash;
        }

        private static string JsString(string value)
        {
            StringBuilder sb = new StringBuilder(value.Length + 2);
            sb.Append('"');

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '\\':
                        sb.Append("\\\\");
                        break;
                    case '"':
                        sb.Append("\\\"");
                        break;
                    case '\n':
                        sb.Append("\\n");
                        break;
                    case '\r':
                        sb.Append("\\r");
                        break;
                    case '\t':
                        sb.Append("\\t");
                        break;
                    default:
                        if (c < 32)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4"));
                        }
                        else
                        {
                            sb.Append(c);
                        }

                        break;
                }
            }

            sb.Append('"');
            return sb.ToString();
        }
    }

    /// <summary>
    /// 一个内核实例的托管包装。依赖：NativeAdblock。改动注意：Dispose 之后句柄不可再用。
    /// </summary>
    internal sealed class NativeEngine : IDisposable
    {
        private IntPtr _handle;

        public NativeEngine()
        {
            _handle = NativeAdblock.Create();
        }

        public bool IsValid
        {
            get { return _handle != IntPtr.Zero; }
        }

        public bool Build(string standard, string hosts)
        {
            return NativeAdblock.Build(_handle, standard, hosts);
        }

        public bool Load(byte[] data)
        {
            return NativeAdblock.Deserialize(_handle, data);
        }

        public byte[] Serialize()
        {
            return NativeAdblock.Serialize(_handle);
        }

        public bool Check(string url, string sourceUrl, string requestType)
        {
            return NativeAdblock.Check(_handle, url, sourceUrl, requestType);
        }

        public string CosmeticSelectors(string pageUrl)
        {
            return NativeAdblock.CosmeticSelectors(_handle, pageUrl);
        }

        public string CosmeticScript(string pageUrl)
        {
            return NativeAdblock.CosmeticScript(_handle, pageUrl);
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero)
            {
                NativeAdblock.Destroy(_handle);
                _handle = IntPtr.Zero;
            }
        }
    }
}
