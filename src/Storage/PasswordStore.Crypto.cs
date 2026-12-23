using System;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;

namespace VantageLite.Storage
{
    /// <summary>
    /// 一条保存的登录密码。依赖：无。改动注意：只通过 PasswordStore 读写。
    /// </summary>
    [DataContract]
    public sealed class PasswordEntry
    {
        [DataMember(Name = "id", Order = 0)]
        public string Id { get; set; }

        /// <summary>站点 origin（scheme://host[:port]），小写。</summary>
        [DataMember(Name = "site", Order = 1)]
        public string Site { get; set; }

        [DataMember(Name = "user", Order = 2)]
        public string Username { get; set; }

        [DataMember(Name = "pass", Order = 3)]
        public string Password { get; set; }

        [DataMember(Name = "updated", Order = 4)]
        public long UpdatedUtc { get; set; }
    }

    /// <summary>
    /// 磁盘上的密码库外壳：条目密文（AES-256-CBC + HMAC-SHA256）+ 可选的主密码包裹。
    /// 依赖：PasswordCrypto。改动注意：字段名即 JSON 键，已发布格式不要改。
    /// </summary>
    [DataContract]
    public sealed class PasswordVaultFile
    {
        [DataMember(Name = "version", Order = 0)]
        public int Version { get; set; }

        [DataMember(Name = "iv", Order = 1)]
        public string Iv { get; set; }

        [DataMember(Name = "data", Order = 2)]
        public string Data { get; set; }

        [DataMember(Name = "mac", Order = 3)]
        public string Mac { get; set; }

        [DataMember(Name = "master", Order = 4, EmitDefaultValue = false)]
        public PasswordMasterEnvelope Master { get; set; }
    }

    /// <summary>
    /// 主密码包裹：PBKDF2-HMAC-SHA256 派生密钥，再加密数据密钥。依赖：无。
    /// </summary>
    [DataContract]
    public sealed class PasswordMasterEnvelope
    {
        [DataMember(Name = "salt", Order = 0)]
        public string Salt { get; set; }

        [DataMember(Name = "iterations", Order = 1)]
        public int Iterations { get; set; }

        [DataMember(Name = "iv", Order = 2)]
        public string Iv { get; set; }

        [DataMember(Name = "data", Order = 3)]
        public string Data { get; set; }

        [DataMember(Name = "mac", Order = 4)]
        public string Mac { get; set; }
    }

    /// <summary>
    /// 密码库加解密基元（AES-256-CBC + HMAC-SHA256 encrypt-then-MAC、PBKDF2、DPAPI）。
    /// 依赖：System.Security。改动注意：格式变化会导致旧密码库无法解开。
    /// </summary>
    internal static class PasswordCrypto
    {
        public const int KeyBytes = 32;
        public const int Iterations = 150000;
        private static readonly byte[] MacLabel = Encoding.UTF8.GetBytes("vantage-lite-pwmac");
        private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("VantageLite.Passwords.v1");

        public static byte[] RandomBytes(int length)
        {
            byte[] bytes = new byte[length];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(bytes);
            }

            return bytes;
        }

        /// <summary>加密并返回 iv/data/mac（全部 base64）。</summary>
        public static void Encrypt(byte[] key, byte[] plain, out string ivText, out string dataText, out string macText)
        {
            byte[] iv = RandomBytes(16);

            using (Aes aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = key;
                aes.IV = iv;

                using (ICryptoTransform transform = aes.CreateEncryptor())
                {
                    byte[] cipher = transform.TransformFinalBlock(plain, 0, plain.Length);
                    macText = Convert.ToBase64String(Hmac(key, Combine(iv, cipher)));
                    ivText = Convert.ToBase64String(iv);
                    dataText = Convert.ToBase64String(cipher);
                }
            }
        }

        public static byte[] Decrypt(byte[] key, string ivText, string dataText, string macText)
        {
            byte[] iv = Convert.FromBase64String(ivText ?? string.Empty);
            byte[] cipher = Convert.FromBase64String(dataText ?? string.Empty);
            byte[] mac = Convert.FromBase64String(macText ?? string.Empty);

            if (iv.Length != 16 || cipher.Length == 0 || mac.Length != 32)
            {
                return null;
            }

            byte[] expected = Hmac(key, Combine(iv, cipher));

            if (!FixedTimeEquals(expected, mac))
            {
                return null;
            }

            try
            {
                using (Aes aes = Aes.Create())
                {
                    aes.KeySize = 256;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = key;
                    aes.IV = iv;

                    using (ICryptoTransform transform = aes.CreateDecryptor())
                    {
                        return transform.TransformFinalBlock(cipher, 0, cipher.Length);
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        public static PasswordMasterEnvelope WrapWithMaster(string master, byte[] dataKey)
        {
            byte[] salt = RandomBytes(16);
            byte[] derived = DeriveMasterKeys(master, salt, Iterations);
            byte[] encKey = Slice(derived, 0, 32);
            byte[] macKey = Slice(derived, 32, 32);
            byte[] iv = RandomBytes(16);

            byte[] cipher;
            using (Aes aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = encKey;
                aes.IV = iv;

                using (ICryptoTransform transform = aes.CreateEncryptor())
                {
                    cipher = transform.TransformFinalBlock(dataKey, 0, dataKey.Length);
                }
            }

            return new PasswordMasterEnvelope
            {
                Salt = Convert.ToBase64String(salt),
                Iterations = Iterations,
                Iv = Convert.ToBase64String(iv),
                Data = Convert.ToBase64String(cipher),
                Mac = Convert.ToBase64String(Hmac(macKey, Combine(iv, cipher)))
            };
        }

        public static byte[] UnwrapWithMaster(string master, PasswordMasterEnvelope envelope)
        {
            if (string.IsNullOrEmpty(master) || envelope == null)
            {
                return null;
            }

            try
            {
                byte[] salt = Convert.FromBase64String(envelope.Salt ?? string.Empty);
                int iterations = envelope.Iterations >= 10000 ? envelope.Iterations : Iterations;
                byte[] derived = DeriveMasterKeys(master, salt, iterations);
                byte[] encKey = Slice(derived, 0, 32);
                byte[] macKey = Slice(derived, 32, 32);
                byte[] iv = Convert.FromBase64String(envelope.Iv ?? string.Empty);
                byte[] cipher = Convert.FromBase64String(envelope.Data ?? string.Empty);
                byte[] mac = Convert.FromBase64String(envelope.Mac ?? string.Empty);

                if (iv.Length != 16 || cipher.Length == 0 || !FixedTimeEquals(Hmac(macKey, Combine(iv, cipher)), mac))
                {
                    return null;
                }

                using (Aes aes = Aes.Create())
                {
                    aes.KeySize = 256;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = encKey;
                    aes.IV = iv;

                    using (ICryptoTransform transform = aes.CreateDecryptor())
                    {
                        return transform.TransformFinalBlock(cipher, 0, cipher.Length);
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        public static string ProtectWithDpapi(byte[] dataKey)
        {
            try
            {
                byte[] protectedBytes = ProtectedData.Protect(dataKey, DpapiEntropy, DataProtectionScope.CurrentUser);
                return Convert.ToBase64String(protectedBytes);
            }
            catch
            {
                return null;
            }
        }

        public static byte[] UnprotectWithDpapi(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            try
            {
                return ProtectedData.Unprotect(
                    Convert.FromBase64String(text.Trim()),
                    DpapiEntropy,
                    DataProtectionScope.CurrentUser);
            }
            catch
            {
                return null;
            }
        }

        private static byte[] DeriveMasterKeys(string master, byte[] salt, int iterations)
        {
            using (Rfc2898DeriveBytes pbkdf2 = new Rfc2898DeriveBytes(master, salt, iterations, HashAlgorithmName.SHA256))
            {
                return pbkdf2.GetBytes(64);
            }
        }

        private static byte[] Hmac(byte[] key, byte[] data)
        {
            using (HMACSHA256 hmac = new HMACSHA256(key))
            {
                return hmac.ComputeHash(data);
            }
        }

        private static byte[] Combine(byte[] a, byte[] b)
        {
            byte[] result = new byte[a.Length + b.Length];
            Buffer.BlockCopy(a, 0, result, 0, a.Length);
            Buffer.BlockCopy(b, 0, result, a.Length, b.Length);
            return result;
        }

        private static byte[] Slice(byte[] source, int offset, int length)
        {
            byte[] result = new byte[length];
            Buffer.BlockCopy(source, offset, result, 0, length);
            return result;
        }

        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
            {
                return false;
            }

            int diff = 0;

            for (int i = 0; i < a.Length; i++)
            {
                diff |= a[i] ^ b[i];
            }

            return diff == 0;
        }
    }
}
