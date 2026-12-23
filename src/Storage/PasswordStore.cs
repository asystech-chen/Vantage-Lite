using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using VantageLite.App;
using VantageLite.Diagnostics;

namespace VantageLite.Storage
{
    /// <summary>
    /// 登录密码库：条目整体用随机数据密钥加密；数据密钥同时用 DPAPI（本机）和主密码（跨机）包裹。
    /// 依赖：PasswordCrypto / JsonFile。改动注意：解锁前不能读写条目；保存一律走 SaveVault。
    /// </summary>
    public sealed class PasswordStore
    {
        private readonly string _vaultPath;
        private readonly string _keyPath;
        private PasswordVaultFile _vault;
        private List<PasswordEntry> _entries;
        private byte[] _dataKey;

        public PasswordStore(string vaultPath, string keyPath)
        {
            _vaultPath = vaultPath;
            _keyPath = keyPath;
            _vault = JsonFile.Load<PasswordVaultFile>(vaultPath, null);
        }

        public bool Exists
        {
            get { return _vault != null; }
        }

        public bool IsUnlocked
        {
            get { return _dataKey != null && _entries != null; }
        }

        public bool IsLocked
        {
            get { return _vault != null && !IsUnlocked; }
        }

        public bool HasMasterPassword
        {
            get { return _vault != null && _vault.Master != null; }
        }

        public int Count
        {
            get { return _entries == null ? 0 : _entries.Count; }
        }

        public IList<PasswordEntry> Entries
        {
            get { return _entries; }
        }

        /// <summary>用本机 DPAPI 包裹的数据密钥解锁；换机或换 Windows 账户会失败。</summary>
        public bool TryUnlockWithDevice()
        {
            if (IsUnlocked)
            {
                return true;
            }

            if (_vault == null)
            {
                return false;
            }

            string text = null;

            try
            {
                if (File.Exists(_keyPath))
                {
                    text = File.ReadAllText(_keyPath, Encoding.UTF8);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("读取密码库密钥失败：" + ex.Message);
            }

            byte[] key = PasswordCrypto.UnprotectWithDpapi(text);

            if (key == null || key.Length != PasswordCrypto.KeyBytes)
            {
                return false;
            }

            return ApplyKey(key);
        }

        /// <summary>用主密码解锁；成功后顺手写入本机 DPAPI 密钥，之后免输入。</summary>
        public bool UnlockWithMaster(string master)
        {
            if (_vault == null || _vault.Master == null)
            {
                return false;
            }

            byte[] key = PasswordCrypto.UnwrapWithMaster(master, _vault.Master);

            if (key == null || !ApplyKey(key))
            {
                return false;
            }

            PersistDeviceKey(key);
            return true;
        }

        /// <summary>
        /// 确保密码库已初始化并解锁：首次使用时创建随机数据密钥并写入 DPAPI 密钥文件。
        /// 已被锁定（有库但解不开）时返回 false。
        /// </summary>
        public bool EnsureVault()
        {
            if (IsUnlocked)
            {
                return true;
            }

            if (_vault != null)
            {
                return false;
            }

            _vault = new PasswordVaultFile { Version = 1 };
            _dataKey = PasswordCrypto.RandomBytes(PasswordCrypto.KeyBytes);
            _entries = new List<PasswordEntry>();
            PersistDeviceKey(_dataKey);
            SaveVault();
            return true;
        }

        /// <summary>设置或修改主密码；空密码忽略。</summary>
        public bool SetMasterPassword(string master)
        {
            if (!EnsureVault() || string.IsNullOrEmpty(master))
            {
                return false;
            }

            _vault.Master = PasswordCrypto.WrapWithMaster(master, _dataKey);
            SaveVault();
            return true;
        }

        public void ClearMasterPassword()
        {
            if (!IsUnlocked || _vault == null)
            {
                return;
            }

            _vault.Master = null;
            SaveVault();
        }

        public PasswordEntry Find(string site, string username)
        {
            if (_entries == null)
            {
                return null;
            }

            for (int i = 0; i < _entries.Count; i++)
            {
                PasswordEntry entry = _entries[i];

                if (string.Equals(entry.Site, site, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(entry.Username ?? string.Empty, username ?? string.Empty, StringComparison.Ordinal))
                {
                    return entry;
                }
            }

            return null;
        }

        /// <summary>保存或更新一条密码；首次保存时创建随机数据密钥并用 DPAPI 包裹。</summary>
        public PasswordEntry Save(string site, string username, string password)
        {
            if (string.IsNullOrWhiteSpace(site) || password == null)
            {
                return null;
            }

            EnsureUnlocked();

            PasswordEntry entry = Find(site, username);

            if (entry == null)
            {
                entry = new PasswordEntry
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Site = NormalizeSite(site),
                    Username = username ?? string.Empty,
                    Password = password,
                    UpdatedUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                };
                _entries.Add(entry);
            }
            else if (!string.Equals(entry.Password, password, StringComparison.Ordinal))
            {
                entry.Password = password;
                entry.UpdatedUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            }
            else
            {
                return entry;
            }

            SaveVault();
            return entry;
        }

        public bool Delete(string id)
        {
            if (!IsUnlocked || string.IsNullOrEmpty(id))
            {
                return false;
            }

            for (int i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].Id, id, StringComparison.Ordinal))
                {
                    _entries.RemoveAt(i);
                    SaveVault();
                    return true;
                }
            }

            return false;
        }

        public static string NormalizeSite(string site)
        {
            if (string.IsNullOrWhiteSpace(site))
            {
                return string.Empty;
            }

            return site.Trim().TrimEnd('/').ToLowerInvariant();
        }

        private void EnsureUnlocked()
        {
            if (IsUnlocked)
            {
                return;
            }

            if (_vault == null)
            {
                _vault = new PasswordVaultFile { Version = 1 };
                _dataKey = PasswordCrypto.RandomBytes(PasswordCrypto.KeyBytes);
                _entries = new List<PasswordEntry>();
                PersistDeviceKey(_dataKey);
                return;
            }

            throw new InvalidOperationException("密码库已锁定");
        }

        private bool ApplyKey(byte[] key)
        {
            byte[] plain = PasswordCrypto.Decrypt(key, _vault.Iv, _vault.Data, _vault.Mac);
            List<PasswordEntry> entries = DeserializeEntries(plain);

            if (plain == null || entries == null)
            {
                return false;
            }

            _dataKey = key;
            _entries = entries;
            return true;
        }

        private void SaveVault()
        {
            if (_dataKey == null || _entries == null)
            {
                return;
            }

            string iv;
            string data;
            string mac;
            PasswordCrypto.Encrypt(_dataKey, SerializeEntries(_entries), out iv, out data, out mac);
            _vault.Version = 1;
            _vault.Iv = iv;
            _vault.Data = data;
            _vault.Mac = mac;
            JsonFile.Save(_vaultPath, _vault);
        }

        private void PersistDeviceKey(byte[] key)
        {
            string text = PasswordCrypto.ProtectWithDpapi(key);

            if (text == null)
            {
                Log.Warn("DPAPI 包裹密码库密钥失败；下次打开需要主密码");
                return;
            }

            try
            {
                AppPaths.EnsureDirectoryForFile(_keyPath);
                File.WriteAllText(_keyPath, text, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Log.Warn("写入密码库密钥失败：" + ex.Message);
            }
        }

        private static byte[] SerializeEntries(List<PasswordEntry> entries)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(List<PasswordEntry>));
                serializer.WriteObject(stream, entries);
                return stream.ToArray();
            }
        }

        private static List<PasswordEntry> DeserializeEntries(byte[] plain)
        {
            if (plain == null || plain.Length == 0)
            {
                return null;
            }

            try
            {
                using (MemoryStream stream = new MemoryStream(plain))
                {
                    DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(List<PasswordEntry>));
                    return serializer.ReadObject(stream) as List<PasswordEntry> ?? new List<PasswordEntry>();
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
