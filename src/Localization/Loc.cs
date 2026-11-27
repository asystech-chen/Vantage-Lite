using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using VantageLite.App;

namespace VantageLite.Localization
{
    /// <summary>
    /// 界面文案本地化。依赖：EmbeddedAssemblies（deflate 资源）。
    /// 改动注意：资源缺键时回落 zh-Hans，再缺显示键名；不要在这里写死任何界面文案。
    /// </summary>
    internal static class Loc
    {
        public const string Auto = "auto";
        public const string Simplified = "zh-Hans";
        public const string Traditional = "zh-Hant";
        public const string English = "en";

        private static readonly object Gate = new object();
        private static Dictionary<string, string> _current;
        private static Dictionary<string, string> _fallback;
        private static string _language = Simplified;

        public static string Language
        {
            get { lock (Gate) { return _language; } }
        }

        public static string[] Languages
        {
            get { return new[] { Simplified, Traditional, English }; }
        }

        public static void Initialize(string preference)
        {
            string language = Resolve(preference);
            Dictionary<string, string> fallback = Load(Simplified);
            Dictionary<string, string> current = language == Simplified ? fallback : Load(language);

            lock (Gate)
            {
                _fallback = fallback ?? new Dictionary<string, string>();
                _current = current ?? _fallback;
                _language = language;
            }
        }

        public static string T(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return string.Empty;
            }

            EnsureLoaded();

            string value;
            lock (Gate)
            {
                if (_current != null && _current.TryGetValue(key, out value))
                {
                    return value;
                }

                if (_fallback != null && _fallback.TryGetValue(key, out value))
                {
                    return value;
                }
            }

            return key;
        }

        public static string T(string key, params object[] args)
        {
            return string.Format(CultureInfo.CurrentCulture, T(key), args);
        }

        /// <summary>当前语言的全部键值，供内置页注入使用。</summary>
        public static string ToJson()
        {
            EnsureLoaded();

            Dictionary<string, string> map;
            lock (Gate)
            {
                map = _current ?? _fallback;
            }

            if (map == null)
            {
                return "{}";
            }

            StringBuilder sb = new StringBuilder();
            sb.Append('{');
            bool first = true;

            foreach (KeyValuePair<string, string> pair in map)
            {
                if (!first)
                {
                    sb.Append(',');
                }

                first = false;
                sb.Append(Quote(pair.Key)).Append(':').Append(Quote(pair.Value));
            }

            sb.Append('}');
            return sb.ToString();
        }

        public static string Resolve(string preference)
        {
            if (!string.IsNullOrEmpty(preference) && preference != Auto)
            {
                foreach (string language in Languages)
                {
                    if (string.Equals(language, preference, StringComparison.OrdinalIgnoreCase))
                    {
                        return language;
                    }
                }
            }

            CultureInfo culture = CultureInfo.CurrentUICulture;
            string name = culture == null ? string.Empty : culture.Name;

            if (name.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            {
                if (name.IndexOf("TW", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("HK", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("MO", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Hant", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return Traditional;
                }

                return Simplified;
            }

            return English;
        }

        private static void EnsureLoaded()
        {
            lock (Gate)
            {
                if (_current != null)
                {
                    return;
                }
            }

            Initialize(Auto);
        }

        private static Dictionary<string, string> Load(string language)
        {
            byte[] data = EmbeddedAssemblies.ReadResource("VantageLite.Loc." + language + ".json");
            if (data == null || data.Length == 0)
            {
                return null;
            }

            try
            {
                return Parse(Encoding.UTF8.GetString(data));
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static Dictionary<string, string> Parse(string json)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
            int i = 0;

            Skip(json, ref i);
            Expect(json, ref i, '{');

            while (true)
            {
                Skip(json, ref i);

                if (i < json.Length && json[i] == '}')
                {
                    i++;
                    break;
                }

                string key = ReadString(json, ref i);
                Skip(json, ref i);
                Expect(json, ref i, ':');
                Skip(json, ref i);
                map[key] = ReadString(json, ref i);

                Skip(json, ref i);
                if (i < json.Length && json[i] == ',')
                {
                    i++;
                }
            }

            return map;
        }

        private static void Skip(string json, ref int i)
        {
            while (i < json.Length && char.IsWhiteSpace(json[i]))
            {
                i++;
            }
        }

        private static void Expect(string json, ref int i, char c)
        {
            if (i >= json.Length || json[i] != c)
            {
                throw new FormatException("JSON: expect " + c);
            }

            i++;
        }

        private static string ReadString(string json, ref int i)
        {
            Expect(json, ref i, '"');
            StringBuilder sb = new StringBuilder();

            while (i < json.Length)
            {
                char c = json[i++];

                if (c == '"')
                {
                    return sb.ToString();
                }

                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }

                char esc = json[i++];
                switch (esc)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        sb.Append((char)Convert.ToInt32(json.Substring(i, 4), 16));
                        i += 4;
                        break;
                    default:
                        sb.Append(esc);
                        break;
                }
            }

            throw new FormatException("JSON: unterminated string");
        }

        private static string Quote(string value)
        {
            StringBuilder sb = new StringBuilder(value.Length + 2);
            sb.Append('"');

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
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
}
