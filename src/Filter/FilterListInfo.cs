using System;
using VantageLite.Localization;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace VantageLite.Filter
{
    /// <summary>
    /// 一条过滤列表的元数据。依赖：无。
    /// 改动注意：字段名即 lists.json 里的键；改键要兼容旧文件。
    /// </summary>
    [DataContract]
    internal sealed class FilterListInfo
    {
        public const string KindExample = "example";
        public const string KindSubscribe = "subscribe";
        public const string KindManual = "manual";

        public const string FormatStandard = "standard";
        public const string FormatHosts = "hosts";

        [DataMember(Name = "id", Order = 0)]
        public string Id { get; set; }

        [DataMember(Name = "name", Order = 1)]
        public string Name { get; set; }

        [DataMember(Name = "url", Order = 2, EmitDefaultValue = false)]
        public string Url { get; set; }

        [DataMember(Name = "enabled", Order = 3)]
        public bool Enabled { get; set; }

        [DataMember(Name = "format", Order = 4)]
        public string Format { get; set; }

        [DataMember(Name = "kind", Order = 5)]
        public string Kind { get; set; }

        [DataMember(Name = "updated", Order = 6, EmitDefaultValue = false)]
        public string Updated { get; set; }

        [DataMember(Name = "rules", Order = 7)]
        public int RuleCount { get; set; }

        [DataMember(Name = "error", Order = 8, EmitDefaultValue = false)]
        public string Error { get; set; }

        public bool IsSubscription
        {
            get { return string.Equals(Kind, KindSubscribe, StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsHostsFormat
        {
            get { return string.Equals(Format, FormatHosts, StringComparison.OrdinalIgnoreCase); }
        }

        public string KindLabel
        {
            get
            {
                if (string.Equals(Kind, KindExample, StringComparison.OrdinalIgnoreCase)) return Loc.T("filter.kind.example");
                if (IsSubscription) return Loc.T("filter.kind.subscribe");
                return Loc.T("filter.kind.manual");
            }
        }
    }

    /// <summary>
    /// lists.json 的根对象。依赖：无。
    /// </summary>
    [DataContract]
    internal sealed class FilterListCollection
    {
        [DataMember(Name = "lists", Order = 0)]
        public List<FilterListInfo> Lists { get; set; }
    }
}
