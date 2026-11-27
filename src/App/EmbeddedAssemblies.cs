using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;

namespace VantageLite.App
{
    /// <summary>
    /// 单文件支持：把 WebView2 的托管 DLL 与过滤内核从嵌入资源加载进来，并解压原生 Loader。
    /// 依赖：无（不能引用 WebView2 类型，否则会在安装解析器之前触发加载）。
    /// 改动注意：资源一律以 deflate 压缩存放；Initialize 必须是 Main 的第一条语句。
    /// </summary>
    public static class EmbeddedAssemblies
    {
        private const string CoreResource = "VantageLite.Embedded.Microsoft.Web.WebView2.Core.dll";
        private const string WinFormsResource = "VantageLite.Embedded.Microsoft.Web.WebView2.WinForms.dll";
        private const string LoaderResource = "VantageLite.Embedded.WebView2Loader.dll";

        public static string LoaderDirectory { get; private set; }

        public static void Initialize()
        {
            AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;
            LoaderDirectory = ExtractLoader();
        }

        /// <summary>
        /// 读取并解压一个 deflate 嵌入资源；不存在或损坏时返回 null。
        /// </summary>
        internal static byte[] ReadResource(string resourceName)
        {
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
                {
                    if (stream == null)
                    {
                        return null;
                    }

                    using (DeflateStream deflate = new DeflateStream(stream, CompressionMode.Decompress))
                    using (MemoryStream buffer = new MemoryStream())
                    {
                        deflate.CopyTo(buffer);
                        return buffer.ToArray();
                    }
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static Assembly ResolveAssembly(object sender, ResolveEventArgs args)
        {
            string name = new AssemblyName(args.Name).Name;

            if (name == "Microsoft.Web.WebView2.Core")
            {
                return LoadAssembly(CoreResource);
            }

            if (name == "Microsoft.Web.WebView2.WinForms")
            {
                return LoadAssembly(WinFormsResource);
            }

            return null;
        }

        private static Assembly LoadAssembly(string resourceName)
        {
            byte[] data = ReadResource(resourceName);
            return data == null || data.Length == 0 ? null : Assembly.Load(data);
        }

        /// <summary>
        /// 每个进程用独立目录，避免多开时文件占用冲突。
        /// </summary>
        private static string ExtractLoader()
        {
            string dir = Path.Combine(
                Path.GetTempPath(),
                "VantageLite",
                "Loader",
                "x64-" + System.Diagnostics.Process.GetCurrentProcess().Id);

            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "WebView2Loader.dll");

            byte[] data = ReadResource(LoaderResource);
            if (data == null || data.Length == 0)
            {
                throw new InvalidOperationException("WebView2Loader.dll 未嵌入到程序中。");
            }

            File.WriteAllBytes(path, data);
            return dir;
        }
    }
}
