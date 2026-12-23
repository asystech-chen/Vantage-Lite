using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using VantageLite.App;
using VantageLite.Browser;
using VantageLite.Diagnostics;
using VantageLite.Localization;
using VantageLite.Storage;

namespace VantageLite.UI
{
    /// <summary>
    /// MainForm 的密码库（partial）：消息处理、保存提示、解锁与主密码对话框。
    /// 依赖：PasswordStore / InternalPages。改动注意：页面消息校验来源 origin；隐私工作区不读写密码。
    /// </summary>
    public sealed partial class MainForm
    {
        private sealed class PendingPassword
        {
            public string Site;
            public string Username;
            public string Password;
            public bool Update;
        }

        private readonly Dictionary<int, PendingPassword> _pendingPasswords = new Dictionary<int, PendingPassword>();
        private PasswordStore _passwords;
        private bool _passwordMasterAsked;
        private string _pendingPasswordsStatus;

        private void InitializePasswords()
        {
            _passwords = new PasswordStore(
                Path.Combine(AppPaths.DataDirectory, "passwords.json"),
                Path.Combine(AppPaths.DataDirectory, "passwords.key"));
            _passwords.TryUnlockWithDevice();
        }

        private bool PasswordsAvailable
        {
            get { return _settings != null && _settings.SavePasswords && _passwords != null && !_privacyMode; }
        }

        /// <summary>宿主转发 web message 时先交给我判断是否为密码消息。返回 true 表示已处理。</summary>
        private bool TryHandlePasswordMessage(BrowserTab tab, string source, string message)
        {
            if (string.IsNullOrEmpty(message) ||
                message.IndexOf("\"cmd\":\"pwd", StringComparison.Ordinal) < 0)
            {
                return false;
            }

            PasswordCommand cmd = JsonFile.Parse<PasswordCommand>(message);

            if (cmd == null || string.IsNullOrEmpty(cmd.Cmd))
            {
                return false;
            }

            bool pageMessage = string.Equals(cmd.Cmd, "pwdRequest", StringComparison.Ordinal)
                || string.Equals(cmd.Cmd, "pwdCandidate", StringComparison.Ordinal)
                || string.Equals(cmd.Cmd, "pwdPromptAnswer", StringComparison.Ordinal);

            if (pageMessage)
            {
                if (tab == null)
                {
                    return true;
                }

                string sourceOrigin = OriginOf(source);
                string claimedOrigin = PasswordStore.NormalizeSite(cmd.Origin);

                if (string.IsNullOrEmpty(sourceOrigin) ||
                    !string.Equals(sourceOrigin, claimedOrigin, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warn("[passwords] origin mismatch: source=" + source + " claimed=" + cmd.Origin);
                    return true;
                }

                HandlePagePasswordMessage(tab, sourceOrigin, cmd);
                return true;
            }

            if (!IsInternalPageSource(source))
            {
                return true;
            }

            HandlePasswordsPageCommand(cmd);
            return true;
        }

        private void HandlePagePasswordMessage(BrowserTab tab, string origin, PasswordCommand cmd)
        {
            if (string.Equals(cmd.Cmd, "pwdRequest", StringComparison.Ordinal))
            {
                PasswordDataMessage reply = new PasswordDataMessage
                {
                    Cmd = "pwdData",
                    Entries = new List<PasswordDataItem>()
                };

                if (PasswordsAvailable && _passwords.IsUnlocked)
                {
                    List<PasswordEntry> matches = new List<PasswordEntry>();

                    for (int i = 0; i < _passwords.Entries.Count; i++)
                    {
                        PasswordEntry entry = _passwords.Entries[i];

                        if (string.Equals(entry.Site, origin, StringComparison.OrdinalIgnoreCase))
                        {
                            matches.Add(entry);
                        }
                    }

                    matches.Sort(delegate(PasswordEntry a, PasswordEntry b) { return b.UpdatedUtc.CompareTo(a.UpdatedUtc); });

                    for (int i = 0; i < matches.Count; i++)
                    {
                        reply.Entries.Add(new PasswordDataItem
                        {
                            Username = matches[i].Username,
                            Password = matches[i].Password
                        });
                    }
                }

                tab.PostWebMessage(PasswordMessages.Serialize(reply));
                return;
            }

            if (string.Equals(cmd.Cmd, "pwdCandidate", StringComparison.Ordinal))
            {
                if (!PasswordsAvailable || !_passwords.IsUnlocked || string.IsNullOrEmpty(cmd.Password))
                {
                    return;
                }

                string username = cmd.Username ?? string.Empty;
                PasswordEntry existing = _passwords.Find(origin, username);

                if (existing != null && string.Equals(existing.Password, cmd.Password, StringComparison.Ordinal))
                {
                    return;
                }

                PendingPassword pending = new PendingPassword
                {
                    Site = origin,
                    Username = username,
                    Password = cmd.Password,
                    Update = existing != null
                };
                _pendingPasswords[tab.Id] = pending;

                PasswordPromptMessage prompt = new PasswordPromptMessage
                {
                    Cmd = "pwdPrompt",
                    Mode = pending.Update ? "update" : "save",
                    Username = username,
                    Title = Loc.T(pending.Update ? "pwd.prompt.update" : "pwd.prompt.save"),
                    SaveText = Loc.T(pending.Update ? "pwd.prompt.updateBtn" : "pwd.prompt.saveBtn"),
                    NeverText = Loc.T("pwd.prompt.neverBtn")
                };
                tab.PostWebMessage(PasswordMessages.Serialize(prompt));
                return;
            }

            if (string.Equals(cmd.Cmd, "pwdPromptAnswer", StringComparison.Ordinal))
            {
                PendingPassword pending;

                if (!_pendingPasswords.TryGetValue(tab.Id, out pending))
                {
                    return;
                }

                _pendingPasswords.Remove(tab.Id);

                if (cmd.Accept != true || pending == null || !PasswordsAvailable || !_passwords.IsUnlocked)
                {
                    return;
                }

                bool firstVault = !_passwords.Exists;
                PasswordEntry saved = _passwords.Save(pending.Site, pending.Username, pending.Password);

                if (saved == null)
                {
                    return;
                }

                Log.Info("[passwords] saved entry for " + pending.Site + " (update=" + pending.Update + ")");

                PasswordToastMessage toast = new PasswordToastMessage
                {
                    Cmd = "pwdToast",
                    Text = Loc.T(pending.Update ? "pwd.toast.updated" : "pwd.toast.saved")
                };
                tab.PostWebMessage(PasswordMessages.Serialize(toast));

                if (firstVault)
                {
                    AskMasterPasswordIfUnset();
                }

                RenderPasswordsPage();
            }
        }

        private void HandlePasswordsPageCommand(PasswordCommand cmd)
        {
            if (_passwords == null)
            {
                return;
            }

            if (string.Equals(cmd.Cmd, "pwdUnlock", StringComparison.Ordinal))
            {
                if (!_passwords.IsLocked || !_passwords.HasMasterPassword)
                {
                    return;
                }

                string master = PromptDialog.AskSecret(
                    this,
                    Loc.T("passwords.unlock.title"),
                    Loc.T("passwords.unlock.label"),
                    null,
                    false);

                if (master == null)
                {
                    return;
                }

                if (_passwords.UnlockWithMaster(master))
                {
                    Log.Info("[passwords] vault unlocked with master password");
                    RenderPasswordsPage();
                }
                else
                {
                    RenderPasswordsPage(Loc.T("passwords.unlock.failed"));
                }

                return;
            }

            if (string.Equals(cmd.Cmd, "pwdDelete", StringComparison.Ordinal))
            {
                if (!_passwords.IsUnlocked)
                {
                    return;
                }

                if (MessageDialog.Show(this, Loc.T("passwords.deleteConfirm"), "Vantage Lite", MessageBoxButtons.YesNo) != DialogResult.Yes)
                {
                    return;
                }

                bool removed = _passwords.Delete(cmd.Id);
                RenderPasswordsPage(removed ? Loc.T("passwords.deleted") : null);
                return;
            }

            if (string.Equals(cmd.Cmd, "pwdCopy", StringComparison.Ordinal) ||
                string.Equals(cmd.Cmd, "pwdCopyUser", StringComparison.Ordinal))
            {
                PasswordEntry entry = FindPasswordEntry(cmd.Id);

                if (entry != null)
                {
                    bool copyUser = string.Equals(cmd.Cmd, "pwdCopyUser", StringComparison.Ordinal);

                    try
                    {
                        Clipboard.SetText((copyUser ? entry.Username : entry.Password) ?? string.Empty);
                        RenderPasswordsPage(Loc.T(copyUser ? "passwords.copiedUser" : "passwords.copied"));
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("[passwords] copy failed: " + ex.Message);
                    }
                }

                return;
            }

            if (string.Equals(cmd.Cmd, "pwdSetMaster", StringComparison.Ordinal))
            {
                if (!_passwords.EnsureVault())
                {
                    return;
                }

                bool changing = _passwords.HasMasterPassword;
                string master = PromptDialog.AskSecret(
                    this,
                    Loc.T(changing ? "passwords.master.changeTitle" : "passwords.master.setTitle"),
                    Loc.T(changing ? "passwords.master.changeLabel" : "passwords.master.setLabel"),
                    null,
                    false);

                if (string.IsNullOrEmpty(master))
                {
                    return;
                }

                if (_passwords.SetMasterPassword(master))
                {
                    _passwordMasterAsked = true;
                    Log.Info("[passwords] master password updated");
                    RenderPasswordsPage(Loc.T("passwords.master.saved"));
                }

                return;
            }

            if (string.Equals(cmd.Cmd, "pwdClearMaster", StringComparison.Ordinal))
            {
                if (!_passwords.IsUnlocked || !_passwords.HasMasterPassword)
                {
                    return;
                }

                if (MessageDialog.Show(this, Loc.T("passwords.master.clearConfirm"), "Vantage Lite", MessageBoxButtons.YesNo) != DialogResult.Yes)
                {
                    return;
                }

                _passwords.ClearMasterPassword();
                RenderPasswordsPage(Loc.T("passwords.master.cleared"));
            }
        }

        private PasswordEntry FindPasswordEntry(string id)
        {
            if (_passwords == null || !_passwords.IsUnlocked || string.IsNullOrEmpty(id))
            {
                return null;
            }

            for (int i = 0; i < _passwords.Entries.Count; i++)
            {
                if (string.Equals(_passwords.Entries[i].Id, id, StringComparison.Ordinal))
                {
                    return _passwords.Entries[i];
                }
            }

            return null;
        }

        private void AskMasterPasswordIfUnset()
        {
            if (_passwordMasterAsked || _passwords == null || !_passwords.IsUnlocked || _passwords.HasMasterPassword)
            {
                return;
            }

            _passwordMasterAsked = true;

            string master = PromptDialog.AskSecret(
                this,
                Loc.T("passwords.master.setTitle"),
                Loc.T("passwords.master.setLabel"),
                Loc.T("passwords.master.setHint"),
                true);

            if (!string.IsNullOrEmpty(master))
            {
                _passwords.SetMasterPassword(master);
            }
        }

        private void RenderPasswordsPage(string status = null)
        {
            if (_tabManager == null)
            {
                return;
            }

            if (status != null)
            {
                _pendingPasswordsStatus = status;
            }

            string pageStatus = _pendingPasswordsStatus;
            _pendingPasswordsStatus = null;
            string html = InternalPages.Passwords(_passwords, pageStatus);

            for (int i = 0; i < _tabManager.Tabs.Count; i++)
            {
                BrowserTab tab = _tabManager.Tabs[i];

                if (tab.IsLive &&
                    string.Equals(tab.Url, PasswordAddress, StringComparison.OrdinalIgnoreCase))
                {
                    tab.ShowInternalPage(PasswordAddress, html);
                }
            }
        }

        private static bool IsInternalPageSource(string source)
        {
            return string.IsNullOrEmpty(source)
                || source.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                || source.StartsWith("about:", StringComparison.OrdinalIgnoreCase);
        }

        private static string OriginOf(string url)
        {
            Uri uri;

            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                return null;
            }

            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            {
                return null;
            }

            return uri.Scheme.ToLowerInvariant() + "://" + uri.Host.ToLowerInvariant()
                + (uri.IsDefaultPort ? string.Empty : ":" + uri.Port);
        }
    }
}
