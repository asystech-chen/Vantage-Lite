using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using VantageLite.Diagnostics;
using VantageLite.Localization;
using VantageLite.Storage;

namespace VantageLite.Filter
{
    /// <summary>
    /// 过滤列表的落盘管理：元数据在 data/adblock/lists.json，规则原文在 data/adblock/lists/&lt;id&gt;.txt。
    /// 依赖：JsonFile。改动注意：程序本身**不内置任何有效规则**，首次运行只写入示例（默认关闭）。
    /// </summary>
    internal sealed class FilterListStore
    {
        private const string ExampleResource = "VantageLite.Filter.ExampleRules.txt";

        public FilterListStore(string dataDirectory)
        {
            if (string.IsNullOrWhiteSpace(dataDirectory))
            {
                throw new ArgumentNullException("dataDirectory");
            }

            Root = Path.Combine(dataDirectory, "adblock");
            ListsDirectory = Path.Combine(Root, "lists");
            ListsFile = Path.Combine(Root, "lists.json");
        }

        public string Root { get; private set; }

        public string ListsDirectory { get; private set; }

        public string ListsFile { get; private set; }

        public string EngineCacheFile
        {
            get { return Path.Combine(Root, "engine.dat"); }
        }

        public string EngineSignatureFile
        {
            get { return Path.Combine(Root, "engine.sig"); }
        }

        public FilterListCollection Load()
        {
            Directory.CreateDirectory(ListsDirectory);

            FilterListCollection collection = JsonFile.Load<FilterListCollection>(ListsFile, null);
            if (collection == null || collection.Lists == null)
            {
                collection = new FilterListCollection { Lists = new List<FilterListInfo>() };
            }

            bool changed = false;

            if (collection.Lists.Count == 0)
            {
                FilterListInfo example = CreateExampleList();
                collection.Lists.Add(example);
                WriteRules(example, ReadExampleRules());
                changed = true;
            }
            else
            {
                for (int i = 0; i < collection.Lists.Count; i++)
                {
                    FilterListInfo list = collection.Lists[i];
                    if (list == null || string.IsNullOrEmpty(list.Id))
                    {
                        continue;
                    }

                    if (string.IsNullOrEmpty(list.Format))
                    {
                        list.Format = FilterListInfo.FormatStandard;
                    }

                    if (string.IsNullOrEmpty(list.Kind))
                    {
                        list.Kind = FilterListInfo.KindManual;
                    }

                    // 示例列表的文件被删掉时补回来；其他列表不动（用户可能就是想清空）。
                    if (!File.Exists(ListPath(list)) &&
                        string.Equals(list.Kind, FilterListInfo.KindExample, StringComparison.OrdinalIgnoreCase))
                    {
                        WriteRules(list, ReadExampleRules());
                        changed = true;
                    }
                }
            }

            if (changed)
            {
                Save(collection);
            }

            return collection;
        }

        public void Save(FilterListCollection collection)
        {
            JsonFile.Save(ListsFile, collection);
        }

        public string ListPath(FilterListInfo list)
        {
            string id = SafeId(list.Id);
            return Path.Combine(ListsDirectory, id + ".txt");
        }

        public string ReadRules(FilterListInfo list)
        {
            try
            {
                string path = ListPath(list);
                return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : string.Empty;
            }
            catch (Exception ex)
            {
                Log.Warn("读取过滤列表失败：" + ex.Message);
                return string.Empty;
            }
        }

        public bool WriteRules(FilterListInfo list, string text)
        {
            try
            {
                Directory.CreateDirectory(ListsDirectory);
                string path = ListPath(list);
                string temp = path + ".tmp";
                File.WriteAllText(temp, text ?? string.Empty, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                File.Move(temp, path);
                list.RuleCount = CountRules(text);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("写入过滤列表失败：" + ex.Message);
                return false;
            }
        }

        public void Delete(FilterListInfo list)
        {
            try
            {
                string path = ListPath(list);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("删除过滤列表文件失败：" + ex.Message);
            }
        }

        public static int CountRules(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            int count = 0;
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                if (line[0] == '!' || line[0] == '[' || line[0] == '#')
                {
                    continue;
                }

                count++;
            }

            return count;
        }

        public FilterListInfo CreateManualList(string name)
        {
            FilterListInfo list = new FilterListInfo();
            list.Id = NewId();
            list.Name = string.IsNullOrWhiteSpace(name) ? Loc.T("filter.list.defaultName") : name.Trim();
            list.Kind = FilterListInfo.KindManual;
            list.Format = FilterListInfo.FormatStandard;
            list.Enabled = false;
            list.RuleCount = 0;
            return list;
        }

        public FilterListInfo CreateSubscription(string name, string url)
        {
            FilterListInfo list = new FilterListInfo();
            list.Id = NewId();
            list.Name = string.IsNullOrWhiteSpace(name) ? url : name.Trim();
            list.Url = url;
            list.Kind = FilterListInfo.KindSubscribe;
            list.Format = FilterListInfo.FormatStandard;
            list.Enabled = false;
            list.RuleCount = 0;
            return list;
        }

        public FilterListInfo CreateFromFile(string name, string format)
        {
            FilterListInfo list = new FilterListInfo();
            list.Id = NewId();
            list.Name = string.IsNullOrWhiteSpace(name) ? Loc.T("filter.list.imported") : name.Trim();
            list.Kind = FilterListInfo.KindManual;
            list.Format = string.Equals(format, FilterListInfo.FormatHosts, StringComparison.OrdinalIgnoreCase)
                ? FilterListInfo.FormatHosts
                : FilterListInfo.FormatStandard;
            list.Enabled = false;
            list.RuleCount = 0;
            return list;
        }

        private static FilterListInfo CreateExampleList()
        {
            FilterListInfo list = new FilterListInfo();
            list.Id = "example";
            list.Name = Loc.T("filter.list.example");
            list.Kind = FilterListInfo.KindExample;
            list.Format = FilterListInfo.FormatStandard;
            list.Enabled = false;
            list.RuleCount = 0;
            return list;
        }

        private static string ReadExampleRules()
        {
            try
            {
                Assembly assembly = Assembly.GetExecutingAssembly();
                using (Stream stream = assembly.GetManifestResourceStream(ExampleResource))
                {
                    if (stream == null)
                    {
                        return string.Empty;
                    }

                    using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
                    {
                        return reader.ReadToEnd();
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("读取内置示例规则失败：" + ex.Message);
                return string.Empty;
            }
        }

        private static string SafeId(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return "list";
            }

            StringBuilder sb = new StringBuilder(id.Length);
            for (int i = 0; i < id.Length; i++)
            {
                char c = id[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                          (c >= '0' && c <= '9') || c == '-' || c == '_';
                sb.Append(ok ? c : '_');
            }

            return sb.ToString();
        }

        private static string NewId()
        {
            return "l" + Guid.NewGuid().ToString("N").Substring(0, 10);
        }
    }
}
