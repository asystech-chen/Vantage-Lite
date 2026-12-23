using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace VantageLite.Storage
{
    /// <summary>
    /// 页面/内置页通过 web message 发回的密码相关命令。依赖：无。改动注意：字段名即 JS 里的 JSON 键。
    /// </summary>
    [DataContract]
    public sealed class PasswordCommand
    {
        [DataMember(Name = "cmd", Order = 0)]
        public string Cmd { get; set; }

        [DataMember(Name = "origin", Order = 1, EmitDefaultValue = false)]
        public string Origin { get; set; }

        [DataMember(Name = "user", Order = 2, EmitDefaultValue = false)]
        public string Username { get; set; }

        [DataMember(Name = "pass", Order = 3, EmitDefaultValue = false)]
        public string Password { get; set; }

        [DataMember(Name = "id", Order = 4, EmitDefaultValue = false)]
        public string Id { get; set; }

        [DataMember(Name = "accept", Order = 5, EmitDefaultValue = false)]
        public bool? Accept { get; set; }
    }

    [DataContract]
    public sealed class PasswordDataItem
    {
        [DataMember(Name = "user", Order = 0)]
        public string Username { get; set; }

        [DataMember(Name = "pass", Order = 1)]
        public string Password { get; set; }
    }

    [DataContract]
    public sealed class PasswordDataMessage
    {
        [DataMember(Name = "cmd", Order = 0)]
        public string Cmd { get; set; }

        [DataMember(Name = "entries", Order = 1)]
        public List<PasswordDataItem> Entries { get; set; }
    }

    [DataContract]
    public sealed class PasswordPromptMessage
    {
        [DataMember(Name = "cmd", Order = 0)]
        public string Cmd { get; set; }

        [DataMember(Name = "mode", Order = 1)]
        public string Mode { get; set; }

        [DataMember(Name = "user", Order = 2, EmitDefaultValue = false)]
        public string Username { get; set; }

        [DataMember(Name = "title", Order = 3)]
        public string Title { get; set; }

        [DataMember(Name = "saveText", Order = 4)]
        public string SaveText { get; set; }

        [DataMember(Name = "neverText", Order = 5)]
        public string NeverText { get; set; }
    }

    [DataContract]
    public sealed class PasswordToastMessage
    {
        [DataMember(Name = "cmd", Order = 0)]
        public string Cmd { get; set; }

        [DataMember(Name = "text", Order = 1)]
        public string Text { get; set; }
    }

    /// <summary>密码消息序列化为 JSON 字符串。依赖：DataContractJsonSerializer。</summary>
    internal static class PasswordMessages
    {
        public static string Serialize<T>(T value)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(T));
                serializer.WriteObject(stream, value);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }
    }
}
