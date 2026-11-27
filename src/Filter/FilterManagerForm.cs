using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using VantageLite.App;
using VantageLite.Filter;
using VantageLite.Localization;
using VantageLite.Theming;
using VantageLite.UI;

namespace VantageLite.Filter
{
    /// <summary>
    /// 内容过滤规则管理：列表开关、订阅、导入、手写、更新、删除。
    /// 依赖：FilterListStore / FilterListUpdater / FilterRuntime / MessageDialog。
    /// 改动注意：程序不内置任何规则；示例列表仅演示语法且默认关闭。
    /// </summary>
    internal sealed class FilterManagerForm : Form
    {
        private readonly FilterListStore _store;
        private readonly FilterListCollection _collection;
        private readonly ListView _list;
        private readonly Label _status;
        private readonly Button _updateButton;
        private readonly Button _editButton;
        private readonly Button _deleteButton;
        private bool _loading;

        public FilterManagerForm()
        {
            _store = new FilterListStore(AppPaths.DataDirectory);
            _collection = _store.Load();

            Text = Loc.T("filter.title");
            Icon = AppIcon.Create();
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            ClientSize = new Size(720, 460);
            MinimumSize = new Size(620, 380);
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            Font = ThemeFonts.Ui(9.5F);

            ThemePalette palette = ThemeManager.Current;
            BackColor = palette.WindowBackground;
            ForeColor = palette.TextPrimary;

            Label caption = new Label();
            caption.Text = Loc.T("filter.caption");
            caption.SetBounds(16, 12, 688, 20);
            caption.ForeColor = palette.TextSecondary;

            _list = new ListView();
            _list.SetBounds(16, 42, 688, 336);
            _list.View = View.Details;
            _list.CheckBoxes = true;
            _list.FullRowSelect = true;
            _list.GridLines = false;
            _list.MultiSelect = false;
            _list.HideSelection = false;
            _list.BorderStyle = BorderStyle.FixedSingle;
            _list.BackColor = palette.AddressBackground;
            _list.ForeColor = palette.TextPrimary;
            _list.Columns.Add(Loc.T("filter.column.enabled"), 56, HorizontalAlignment.Left);
            _list.Columns.Add(Loc.T("filter.column.name"), 300, HorizontalAlignment.Left);
            _list.Columns.Add(Loc.T("filter.column.kind"), 70, HorizontalAlignment.Left);
            _list.Columns.Add(Loc.T("filter.column.rules"), 70, HorizontalAlignment.Right);
            _list.Columns.Add(Loc.T("filter.column.updated"), 150, HorizontalAlignment.Left);
            _list.ItemChecked += List_ItemChecked;
            _list.SelectedIndexChanged += delegate { UpdateButtons(); };

            _status = new Label();
            _status.SetBounds(16, 386, 688, 20);
            _status.ForeColor = palette.TextSecondary;
            _status.Text = FilterRuntime.IsReady ? Loc.T("filter.status.ready") : Loc.T("filter.status.pending");

            Button addSubscription = CreateButton(Loc.T("filter.button.addSubscription"), 16, 412, 108);
            addSubscription.Click += AddSubscription_Click;

            Button import = CreateButton(Loc.T("filter.button.import"), 132, 412, 100);
            import.Click += Import_Click;

            Button manual = CreateButton(Loc.T("filter.button.manual"), 240, 412, 112);
            manual.Click += Manual_Click;

            _editButton = CreateButton(Loc.T("filter.button.edit"), 360, 412, 96);
            _editButton.Click += Edit_Click;

            _updateButton = CreateButton(Loc.T("filter.button.update"), 464, 412, 88);
            _updateButton.Click += Update_Click;

            _deleteButton = CreateButton(Loc.T("filter.button.delete"), 560, 412, 68);
            _deleteButton.Click += Delete_Click;

            Button close = CreateButton(Loc.T("filter.button.close"), 636, 412, 68);
            close.Click += delegate { Close(); };

            Controls.Add(caption);
            Controls.Add(_list);
            Controls.Add(_status);
            Controls.Add(addSubscription);
            Controls.Add(import);
            Controls.Add(manual);
            Controls.Add(_editButton);
            Controls.Add(_updateButton);
            Controls.Add(_deleteButton);
            Controls.Add(close);

            Populate();
        }

        private Button CreateButton(string text, int x, int y, int width)
        {
            Button button = new Button();
            button.Text = text;
            button.SetBounds(x, y, width, 30);
            button.FlatStyle = FlatStyle.System;
            return button;
        }

        private void Populate()
        {
            _loading = true;

            try
            {
                _list.BeginUpdate();
                _list.Items.Clear();

                for (int i = 0; i < _collection.Lists.Count; i++)
                {
                    FilterListInfo info = _collection.Lists[i];
                    if (info == null)
                    {
                        continue;
                    }

                    ListViewItem item = new ListViewItem(string.Empty);
                    item.SubItems.Add(info.Name ?? string.Empty);
                    item.SubItems.Add(info.KindLabel);
                    item.SubItems.Add(info.RuleCount.ToString());
                    item.SubItems.Add(FormatUpdated(info.Updated));
                    item.Tag = info;
                    item.Checked = info.Enabled;
                    _list.Items.Add(item);
                }
            }
            finally
            {
                _list.EndUpdate();
                _loading = false;
            }

            UpdateButtons();
        }

        private void UpdateButtons()
        {
            FilterListInfo selected = SelectedList();
            _editButton.Enabled = selected != null;
            _deleteButton.Enabled = selected != null && !string.Equals(
                selected.Kind, FilterListInfo.KindExample, StringComparison.OrdinalIgnoreCase);
            _updateButton.Enabled = selected != null && selected.IsSubscription;
        }

        private FilterListInfo SelectedList()
        {
            if (_list.SelectedItems.Count == 0)
            {
                return null;
            }

            return _list.SelectedItems[0].Tag as FilterListInfo;
        }

        private void List_ItemChecked(object sender, ItemCheckedEventArgs e)
        {
            if (_loading)
            {
                return;
            }

            FilterListInfo info = e.Item.Tag as FilterListInfo;
            if (info == null)
            {
                return;
            }

            info.Enabled = e.Item.Checked;
            Persist(Loc.T(info.Enabled ? "filter.status.enabled" : "filter.status.disabled", info.Name));
        }

        private void AddSubscription_Click(object sender, EventArgs e)
        {
            using (FilterInputForm dialog = new FilterInputForm(
                Loc.T("filter.dialog.addSubscription"),
                Loc.T("filter.dialog.nameOptional"),
                Loc.T("filter.dialog.url"),
                string.Empty,
                "https://"))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                string url = dialog.SecondValue;
                if (string.IsNullOrWhiteSpace(url))
                {
                    return;
                }

                string name = string.IsNullOrWhiteSpace(dialog.FirstValue)
                    ? GuessName(url)
                    : dialog.FirstValue.Trim();

                FetchAndAdd(name, url);
            }
        }

        private async void FetchAndAdd(string name, string url)
        {
            SetBusy(true, Loc.T("filter.status.downloading"));

            FetchOutcome outcome = await Task.Run(delegate
            {
                FetchOutcome result = new FetchOutcome();
                result.Text = FilterListUpdater.Fetch(url, out result.Error);
                return result;
            }).ConfigureAwait(true);

            if (outcome.Text == null)
            {
                SetBusy(false, Loc.T("filter.status.downloadFailed"));
                MessageDialog.Show(this, Loc.T("filter.status.downloadFailed") + "：" + (outcome.Error ?? Loc.T("filter.error.unknown")), Loc.T("filter.dialog.addSubscription"), MessageBoxButtons.OK);
                return;
            }

            string text = outcome.Text;

            FilterListInfo info = _store.CreateSubscription(name, url);
            if (!_store.WriteRules(info, text))
            {
                SetBusy(false, Loc.T("filter.error.saveFailed"));
                return;
            }

            info.Updated = DateTime.UtcNow.ToString("o");
            info.Error = null;
            _collection.Lists.Add(info);
            Persist(Loc.T("filter.status.saved", info.Name));
            SetBusy(false, Loc.T("filter.status.added", info.RuleCount));
        }

        private void Import_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = Loc.T("filter.dialog.import");
                dialog.Filter = "规则文件 (*.txt;*.hosts;*.list)|*.txt;*.hosts;*.list|所有文件 (*.*)|*.*";
                dialog.Multiselect = false;

                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                string text;
                try
                {
                    text = File.ReadAllText(dialog.FileName, Encoding.UTF8);
                }
                catch (Exception ex)
                {
                    MessageDialog.Show(this, Loc.T("filter.error.readFailed", ex.Message), Loc.T("filter.dialog.importTitle"), MessageBoxButtons.OK);
                    return;
                }

                string format = DetectHostsFormat(text)
                    ? FilterListInfo.FormatHosts
                    : FilterListInfo.FormatStandard;

                FilterListInfo info = _store.CreateFromFile(
                    Path.GetFileNameWithoutExtension(dialog.FileName), format);

                if (!_store.WriteRules(info, text))
                {
                    return;
                }

                info.Updated = DateTime.UtcNow.ToString("o");
                _collection.Lists.Add(info);
                Persist(Loc.T("filter.status.imported", info.Name));
            }
        }

        private void Manual_Click(object sender, EventArgs e)
        {
            using (FilterRuleEditorForm dialog = new FilterRuleEditorForm(Loc.T("filter.dialog.manual"), string.Empty, string.Empty))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                FilterListInfo info = _store.CreateManualList(dialog.ListName);
                if (!_store.WriteRules(info, dialog.Rules))
                {
                    return;
                }

                info.Updated = DateTime.UtcNow.ToString("o");
                _collection.Lists.Add(info);
                Persist(Loc.T("filter.status.saved", info.Name));
            }
        }

        private void Edit_Click(object sender, EventArgs e)
        {
            FilterListInfo info = SelectedList();
            if (info == null)
            {
                return;
            }

            using (FilterRuleEditorForm dialog = new FilterRuleEditorForm(
                Loc.T("filter.dialog.edit"),
                info.Name,
                _store.ReadRules(info)))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                info.Name = dialog.ListName;
                if (!_store.WriteRules(info, dialog.Rules))
                {
                    return;
                }

                info.Updated = DateTime.UtcNow.ToString("o");
                Persist(Loc.T("filter.status.updated", info.Name));
            }
        }

        private async void Update_Click(object sender, EventArgs e)
        {
            FilterListInfo info = SelectedList();
            if (info == null || !info.IsSubscription)
            {
                return;
            }

            SetBusy(true, Loc.T("filter.status.updating", info.Name));
            string url = info.Url;

            FetchOutcome outcome = await Task.Run(delegate
            {
                FetchOutcome result = new FetchOutcome();
                result.Text = FilterListUpdater.Fetch(url, out result.Error);
                return result;
            }).ConfigureAwait(true);

            if (outcome.Text == null)
            {
                SetBusy(false, Loc.T("filter.status.updateFailed"));
                MessageDialog.Show(this, Loc.T("filter.status.updateFailed"), Loc.T("filter.dialog.update"), MessageBoxButtons.OK);
                return;
            }

            string text = outcome.Text;

            if (!_store.WriteRules(info, text))
            {
                SetBusy(false, Loc.T("filter.error.saveFailed"));
                return;
            }

            info.Updated = DateTime.UtcNow.ToString("o");
            info.Error = null;
            Persist(Loc.T("filter.status.updated", info.Name));
            SetBusy(false, Loc.T("filter.status.updatedRules", info.RuleCount));
        }

        private void Delete_Click(object sender, EventArgs e)
        {
            FilterListInfo info = SelectedList();
            if (info == null)
            {
                return;
            }

            if (MessageDialog.Show(
                    this,
                    Loc.T("filter.delete.confirm", info.Name),
                    Loc.T("filter.delete.title"),
                    MessageBoxButtons.OKCancel) != DialogResult.OK)
            {
                return;
            }

            _store.Delete(info);
            _collection.Lists.Remove(info);
            Persist(Loc.T("filter.status.deleted", info.Name));
        }

        private void Persist(string status)
        {
            _store.Save(_collection);
            Populate();
            _status.Text = status;
            FilterRuntime.Rebuild();
        }

        private void SetBusy(bool busy, string status)
        {
            _status.Text = status;
            _list.Enabled = !busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private static bool DetectHostsFormat(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            int hostsLines = 0;
            int checkedLines = 0;

            for (int i = 0; i < lines.Length && checkedLines < 40; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line[0] == '!' || line[0] == '[' || line[0] == '#')
                {
                    continue;
                }

                checkedLines++;
                if (line.StartsWith("0.0.0.0 ", StringComparison.Ordinal) ||
                    line.StartsWith("127.0.0.1 ", StringComparison.Ordinal) ||
                    line.StartsWith("::1 ", StringComparison.Ordinal))
                {
                    hostsLines++;
                }
            }

            return checkedLines > 0 && hostsLines * 2 >= checkedLines;
        }

        private static string GuessName(string url)
        {
            try
            {
                Uri uri = new Uri(url);
                string name = uri.Host;
                if (!string.IsNullOrEmpty(uri.AbsolutePath) && uri.AbsolutePath != "/")
                {
                    name += uri.AbsolutePath;
                }

                return name.Length > 60 ? name.Substring(0, 60) : name;
            }
            catch (Exception)
            {
                return url;
            }
        }

        private sealed class FetchOutcome
        {
            public string Text;
            public string Error;
        }

        private static string FormatUpdated(string value)
        {
            DateTime parsed;
            if (!DateTime.TryParse(value, out parsed))
            {
                return "—";
            }

            return parsed.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        }
    }
}
