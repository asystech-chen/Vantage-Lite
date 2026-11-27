using System;
using System.Drawing;
using System.Windows.Forms;
using VantageLite.Localization;
using VantageLite.Theming;
using VantageLite.UI;

namespace VantageLite.Filter
{
    /// <summary>
    /// 两行文本输入框（名称 + 地址）。依赖：ThemePalette / ThemeFonts。
    /// </summary>
    internal sealed class FilterInputForm : Form
    {
        private readonly TextBox _first;
        private readonly TextBox _second;

        public FilterInputForm(
            string title,
            string firstLabel,
            string secondLabel,
            string firstValue,
            string secondValue)
        {
            Text = title;
            Icon = AppIcon.Create();
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ClientSize = new Size(560, 176);
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            Font = ThemeFonts.Ui(9.5F);

            ThemePalette palette = ThemeManager.Current;
            BackColor = palette.WindowBackground;
            ForeColor = palette.TextPrimary;

            Label firstCaption = new Label();
            firstCaption.Text = firstLabel;
            firstCaption.SetBounds(16, 14, 528, 18);
            firstCaption.ForeColor = palette.TextSecondary;

            _first = new TextBox();
            _first.SetBounds(16, 34, 528, 26);
            _first.Text = firstValue ?? string.Empty;
            _first.BackColor = palette.AddressBackground;
            _first.ForeColor = palette.TextPrimary;
            _first.BorderStyle = BorderStyle.FixedSingle;

            Label secondCaption = new Label();
            secondCaption.Text = secondLabel;
            secondCaption.SetBounds(16, 70, 528, 18);
            secondCaption.ForeColor = palette.TextSecondary;

            _second = new TextBox();
            _second.SetBounds(16, 90, 528, 26);
            _second.Text = secondValue ?? string.Empty;
            _second.BackColor = palette.AddressBackground;
            _second.ForeColor = palette.TextPrimary;
            _second.BorderStyle = BorderStyle.FixedSingle;

            Button ok = new Button();
            ok.Text = Loc.T("common.ok");
            ok.SetBounds(372, 132, 80, 30);
            ok.FlatStyle = FlatStyle.System;
            ok.DialogResult = DialogResult.OK;

            Button cancel = new Button();
            cancel.Text = Loc.T("common.cancel");
            cancel.SetBounds(464, 132, 80, 30);
            cancel.FlatStyle = FlatStyle.System;
            cancel.DialogResult = DialogResult.Cancel;

            Controls.Add(firstCaption);
            Controls.Add(_first);
            Controls.Add(secondCaption);
            Controls.Add(_second);
            Controls.Add(ok);
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        public string FirstValue
        {
            get { return _first.Text.Trim(); }
        }

        public string SecondValue
        {
            get { return _second.Text.Trim(); }
        }
    }

    /// <summary>
    /// 规则编辑器：名称 + 多行规则文本。依赖：ThemePalette / ThemeFonts。
    /// </summary>
    internal sealed class FilterRuleEditorForm : Form
    {
        private readonly TextBox _name;
        private readonly RuleEditor _rules;

        public FilterRuleEditorForm(string title, string name, string rules)
        {
            Text = title;
            Icon = AppIcon.Create();
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            ClientSize = new Size(720, 520);
            MinimumSize = new Size(560, 400);
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            Font = ThemeFonts.Ui(9.5F);

            ThemePalette palette = ThemeManager.Current;
            BackColor = palette.WindowBackground;
            ForeColor = palette.TextPrimary;

            Label nameCaption = new Label();
            nameCaption.Text = Loc.T("filter.dialog.listName");
            nameCaption.SetBounds(16, 14, 688, 18);
            nameCaption.ForeColor = palette.TextSecondary;

            _name = new TextBox();
            _name.SetBounds(16, 34, 688, 26);
            _name.Text = string.IsNullOrWhiteSpace(name) ? Loc.T("filter.defaultName") : name;
            _name.BackColor = palette.AddressBackground;
            _name.ForeColor = palette.TextPrimary;
            _name.BorderStyle = BorderStyle.FixedSingle;

            Label rulesCaption = new Label();
            rulesCaption.Text = Loc.T("filter.dialog.rules");
            rulesCaption.SetBounds(16, 70, 688, 18);
            rulesCaption.ForeColor = palette.TextSecondary;

            _rules = new RuleEditor();
            _rules.SetBounds(16, 90, 688, 380);
            _rules.Rules = rules ?? string.Empty;
            _rules.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;

            Button ok = new Button();
            ok.Text = Loc.T("common.save");
            ok.SetBounds(532, 478, 80, 30);
            ok.FlatStyle = FlatStyle.System;
            ok.DialogResult = DialogResult.OK;
            ok.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;

            Button cancel = new Button();
            cancel.Text = Loc.T("common.cancel");
            cancel.SetBounds(624, 478, 80, 30);
            cancel.FlatStyle = FlatStyle.System;
            cancel.DialogResult = DialogResult.Cancel;
            cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;

            Controls.Add(nameCaption);
            Controls.Add(_name);
            Controls.Add(rulesCaption);
            Controls.Add(_rules);
            Controls.Add(ok);
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        public string ListName
        {
            get
            {
                string value = _name.Text.Trim();
                return value.Length == 0 ? Loc.T("filter.defaultName") : value;
            }
        }

        public string Rules
        {
            get { return _rules.Rules; }
        }
    }
}
