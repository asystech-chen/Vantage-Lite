using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using VantageLite.App;
using VantageLite.Diagnostics;

namespace VantageLite.Filter
{
    /// <summary>
    /// 内容过滤内核（native/vantage_adblock.dll）的加载与 C ABI 绑定。
    /// 依赖：EmbeddedAssemblies 的资源读取、AppPaths。
    /// 改动注意：DLL 以 deflate 资源内嵌，首次运行解压到 data/native/&lt;版本&gt;/；
    /// 内核**不含任何规则**，规则全部来自用户列表。
    /// </summary>
    internal static class NativeAdblock
    {
        private const string DllResource = "VantageLite.Native.vantage_adblock.dll";

        private static readonly object Gate = new object();

        private static bool _initialized;
        private static bool _available;
        private static IntPtr _module;

        private static CreateFn _create;
        private static DestroyFn _destroy;
        private static BuildFn _build;
        private static SerializeFn _serialize;
        private static FreeBytesFn _freeBytes;
        private static DeserializeFn _deserialize;
        private static CheckFn _check;
        private static CosmeticFn _cosmeticSelectors;
        private static CosmeticFn _cosmeticScript;
        private static FreeStringFn _freeString;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr CreateFn();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void DestroyFn(IntPtr handle);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int BuildFn(IntPtr handle, byte[] standard, UIntPtr standardLength, byte[] hosts, UIntPtr hostsLength);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int SerializeFn(IntPtr handle, out IntPtr data, out UIntPtr length);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void FreeBytesFn(IntPtr data, UIntPtr length);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int DeserializeFn(IntPtr handle, byte[] data, UIntPtr length);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int CheckFn(IntPtr handle, byte[] url, byte[] source, byte[] type, byte[] method);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr CosmeticFn(IntPtr handle, byte[] url, out UIntPtr length);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void FreeStringFn(IntPtr text);

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string path);

        [DllImport("kernel32", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        public static bool IsAvailable
        {
            get
            {
                lock (Gate)
                {
                    return EnsureLoadedLocked();
                }
            }
        }

        public static bool TryEnsureLoaded()
        {
            lock (Gate)
            {
                return EnsureLoadedLocked();
            }
        }

        internal static IntPtr Create()
        {
            lock (Gate)
            {
                if (!EnsureLoadedLocked())
                {
                    return IntPtr.Zero;
                }

                try
                {
                    return _create();
                }
                catch (Exception ex)
                {
                    Log.Error("内容过滤内核创建失败：" + ex.Message);
                    return IntPtr.Zero;
                }
            }
        }

        internal static void Destroy(IntPtr handle)
        {
            if (handle == IntPtr.Zero)
            {
                return;
            }

            try
            {
                _destroy(handle);
            }
            catch (Exception ex)
            {
                Log.Warn("内容过滤内核释放失败：" + ex.Message);
            }
        }

        internal static bool Build(IntPtr handle, string standard, string hosts)
        {
            if (handle == IntPtr.Zero)
            {
                return false;
            }

            byte[] standardBytes = Utf8(standard);
            byte[] hostsBytes = Utf8(hosts);

            try
            {
                return _build(handle, standardBytes, Length(standardBytes), hostsBytes, Length(hostsBytes)) == 0;
            }
            catch (Exception ex)
            {
                Log.Error("内容过滤内核编译失败：" + ex.Message);
                return false;
            }
        }

        internal static byte[] Serialize(IntPtr handle)
        {
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            IntPtr data = IntPtr.Zero;
            UIntPtr length = UIntPtr.Zero;

            try
            {
                if (_serialize(handle, out data, out length) != 0 || data == IntPtr.Zero)
                {
                    return null;
                }

                int size = checked((int)length.ToUInt64());
                byte[] result = new byte[size];
                Marshal.Copy(data, result, 0, size);
                return result;
            }
            catch (Exception ex)
            {
                Log.Warn("内容过滤缓存序列化失败：" + ex.Message);
                return null;
            }
            finally
            {
                if (data != IntPtr.Zero)
                {
                    try
                    {
                        _freeBytes(data, length);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        internal static bool Deserialize(IntPtr handle, byte[] data)
        {
            if (handle == IntPtr.Zero || data == null || data.Length == 0)
            {
                return false;
            }

            try
            {
                return _deserialize(handle, data, Length(data)) == 0;
            }
            catch (Exception ex)
            {
                Log.Warn("内容过滤缓存读取失败：" + ex.Message);
                return false;
            }
        }

        internal static bool Check(IntPtr handle, string url, string source, string type)
        {
            if (handle == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                return _check(handle, Utf8(url), Utf8(source), Utf8(type), Utf8("GET")) == 1;
            }
            catch (Exception ex)
            {
                Log.Warn("内容过滤判定失败：" + ex.Message);
                return false;
            }
        }

        internal static string CosmeticSelectors(IntPtr handle, string url)
        {
            return ReadString(_cosmeticSelectors, handle, url);
        }

        internal static string CosmeticScript(IntPtr handle, string url)
        {
            return ReadString(_cosmeticScript, handle, url);
        }

        private static string ReadString(CosmeticFn fn, IntPtr handle, string url)
        {
            if (handle == IntPtr.Zero || fn == null)
            {
                return null;
            }

            IntPtr text = IntPtr.Zero;
            UIntPtr length = UIntPtr.Zero;

            try
            {
                text = fn(handle, Utf8(url), out length);
                if (text == IntPtr.Zero)
                {
                    return null;
                }

                int size = checked((int)length.ToUInt64());
                if (size <= 0)
                {
                    return null;
                }

                byte[] buffer = new byte[size];
                Marshal.Copy(text, buffer, 0, size);
                return Encoding.UTF8.GetString(buffer);
            }
            catch (Exception ex)
            {
                Log.Warn("内容过滤取选择器失败：" + ex.Message);
                return null;
            }
            finally
            {
                if (text != IntPtr.Zero)
                {
                    try
                    {
                        _freeString(text);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        private static bool EnsureLoadedLocked()
        {
            if (_initialized)
            {
                return _available;
            }

            _initialized = true;

            try
            {
                string path = ExtractDll();
                if (path == null)
                {
                    Log.Warn("内容过滤内核不可用：内嵌 DLL 缺失");
                    return false;
                }

                _module = LoadLibraryW(path);
                if (_module == IntPtr.Zero)
                {
                    Log.Error("内容过滤内核加载失败，Win32 错误 " + Marshal.GetLastWin32Error());
                    return false;
                }

                _create = Bind<CreateFn>("vl_create");
                _destroy = Bind<DestroyFn>("vl_destroy");
                _build = Bind<BuildFn>("vl_build");
                _serialize = Bind<SerializeFn>("vl_serialize");
                _freeBytes = Bind<FreeBytesFn>("vl_free_bytes");
                _deserialize = Bind<DeserializeFn>("vl_deserialize");
                _check = Bind<CheckFn>("vl_check");
                _cosmeticSelectors = Bind<CosmeticFn>("vl_cosmetic_selectors");
                _cosmeticScript = Bind<CosmeticFn>("vl_cosmetic_script");
                _freeString = Bind<FreeStringFn>("vl_free_string");

                _available = _create != null && _destroy != null && _build != null &&
                             _serialize != null && _freeBytes != null && _deserialize != null &&
                             _check != null && _cosmeticSelectors != null &&
                             _cosmeticScript != null && _freeString != null;

                if (!_available)
                {
                    Log.Error("内容过滤内核缺少导出函数");
                }
                else
                {
                    Log.Info("内容过滤内核已加载：" + path);
                }
            }
            catch (Exception ex)
            {
                Log.Error("内容过滤内核初始化失败：" + ex.Message);
                _available = false;
            }

            return _available;
        }

        private static T Bind<T>(string name) where T : class
        {
            IntPtr address = GetProcAddress(_module, name);
            if (address == IntPtr.Zero)
            {
                Log.Warn("内容过滤内核缺少导出：" + name);
                return null;
            }

            return Marshal.GetDelegateForFunctionPointer(address, typeof(T)) as T;
        }

        private static string ExtractDll()
        {
            byte[] data = EmbeddedAssemblies.ReadResource(DllResource);
            if (data == null || data.Length == 0)
            {
                return null;
            }

            string version = Assembly.GetExecutingAssembly().GetName().Version.ToString();
            string dir = Path.Combine(AppPaths.DataDirectory, "native", version);
            string path = Path.Combine(dir, "vantage_adblock.dll");

            if (File.Exists(path) && new FileInfo(path).Length == data.Length)
            {
                return path;
            }

            Directory.CreateDirectory(dir);
            string temp = path + ".tmp";
            File.WriteAllBytes(temp, data);
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            File.Move(temp, path);
            return path;
        }

        private static byte[] Utf8(string value)
        {
            return Encoding.UTF8.GetBytes((value ?? string.Empty) + "\0");
        }

        private static UIntPtr Length(byte[] bytes)
        {
            return new UIntPtr((ulong)(bytes == null ? 0 : bytes.Length));
        }
    }
}
