using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using VantageLite.Filter;
using VantageLite.Localization;
using VantageLite.Theming;

namespace VantageLite.UI
{
    /// <summary>
    /// 工具栏内容过滤浮层（uBO 风格）：站点开关、会话统计、规则列表。
    /// 依赖：FilterRuntime / ThemeManager / WindowChrome。
    /// 改动注意：尺寸全部由字体行高推算，避免写死坐标导致文本被裁；所有值再乘 UI 缩放。
    /// </summary>
    internal sealed class FilterPopup : Form
    {
        private const int BaseWidth = 300;
        private const int MaxVisibleRows = 5;

        private readonly string _url;
        private readonly Action _toggleSite;
        private readonly Action<string, bool> _toggleList;
        private readonly Action _manage;
        private readonly Action _reload;

        private readonly Label _siteLabel;
        private readonly Label _sessionLabel;
        private readonly Label _statsLabel;
        private readonly Label _listsCaption;
        private readonly ToggleSwitch _power;
        private readonly Panel _listsPanel;
        private readonly List<FilterListRow> _rows = new List<FilterListRow>();
        private readonly LinkLabel _manageLink;
        private readonly LinkLabel _reloadLink;

        private readonly Font _siteFont;
        private readonly Font _smallFont;
        private readonly Font _bodyFont;
        private readonly Font _rowFont;

        private int _dividerY;

        public FilterPopup(
            string url,
            Action toggleSite,
            Action<string, bool> toggleList,
            Action manage,
            Action reload)
        {
            _url = url;
            _toggleSite = toggleSite;
            _toggleList = toggleList;
            _manage = manage;
            _reload = reload;

            ThemePalette palette = ThemeManager.Current;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = palette.WindowBackground;

            _siteFont = ThemeFonts.UiPx(10.5F, FontStyle.Bold);
            _smallFont = ThemeFonts.UiPx(8.5F);
            _bodyFont = ThemeFonts.UiPx(9.5F);
            _rowFont = ThemeFonts.UiPx(9F);

            int pad = S(14);
            int innerWidth = S(BaseWidth) - pad * 2;
            int y = S(12);

            string site = FilterRuntime.SiteKey(url) ?? string.Empty;

            _power = new ToggleSwitch();
            _power.Size = new Size(S(40), S(22));
            _power.Location = new Point(S(BaseWidth) - pad - _power.Width, y + S(1));
            _power.BackColor = palette.WindowBackground;
            _power.CheckedChanged += delegate
            {
                if (_toggleSite != null)
                {
                    _toggleSite();
                }

                RefreshState();
            };

            int siteHeight = _siteFont.Height + S(2);
            int sessionHeight = _smallFont.Height + S(2);
            int bodyHeight = _bodyFont.Height + S(2);

            _siteLabel = CreateLabel(palette.TextPrimary, _siteFont);
            _siteLabel.Text = site;
            _siteLabel.AutoEllipsis = true;
            _siteLabel.SetBounds(pad, y, innerWidth - _power.Width - S(8), siteHeight);
            y += Math.Max(siteHeight, _power.Height + S(2));

            _sessionLabel = CreateLabel(palette.TextSecondary, _smallFont);
            _sessionLabel.SetBounds(pad, y + S(1), innerWidth, sessionHeight);
            y += sessionHeight + S(7);

            _statsLabel = CreateLabel(palette.TextPrimary, _bodyFont);
            _statsLabel.SetBounds(pad, y, innerWidth, bodyHeight);
            y += bodyHeight + S(8);

            _dividerY = y;

            y += 1 + S(8);

            _listsCaption = CreateLabel(palette.TextSecondary, _smallFont);
            _listsCaption.Text = Loc.T("filter.popup.rules");
            _listsCaption.SetBounds(pad, y, innerWidth, sessionHeight);
            y += sessionHeight + S(3);

            _listsPanel = new Panel();
            _listsPanel.SetBounds(pad, y, innerWidth, S(FilterListRow.RowHeight));
            _listsPanel.AutoScroll = false;
            _listsPanel.BackColor = palette.WindowBackground;
            _listsPanel.ClientSizeChanged += delegate { LayoutRows(); };

            BuildRows();

            y += _listsPanel.Height + S(8);

            _manageLink = CreateLink(Loc.T("filter.popup.manage"));
            _manageLink.LinkClicked += delegate
            {
                Close();
                if (_manage != null)
                {
                    _manage();
                }
            };
            int footerHeight = sessionHeight + S(4);
            _manageLink.SetBounds(pad, y, S(90), footerHeight);

            _reloadLink = CreateLink(Loc.T("filter.popup.reload"));
            _reloadLink.LinkClicked += delegate
            {
                Close();
                if (_reload != null)
                {
                    _reload();
                }
            };
            _reloadLink.SetBounds(S(BaseWidth) - pad - S(64), y, S(64), footerHeight);

            y += footerHeight + S(10);

            Controls.Add(_siteLabel);
            Controls.Add(_sessionLabel);
            Controls.Add(_statsLabel);
            Controls.Add(_power);
            Controls.Add(_listsCaption);
            Controls.Add(_listsPanel);
            Controls.Add(_manageLink);
            Controls.Add(_reloadLink);
            _power.BringToFront();

            ClientSize = new Size(S(BaseWidth), y);

            Deactivate += delegate { Close(); };
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    Close();
                }
            };

            RefreshState();
        }

        private static int S(int value)
        {
            return WindowChrome.Scale(value);
        }

        private Label CreateLabel(Color color, Font font)
        {
            Label label = new Label();
            label.AutoSize = false;
            label.BackColor = Color.Transparent;
            label.Font = font;
            label.ForeColor = color;
            label.TextAlign = ContentAlignment.TopLeft;
            label.UseMnemonic = false;
            return label;
        }

        private LinkLabel CreateLink(string text)
        {
            ThemePalette palette = ThemeManager.Current;

            LinkLabel link = new LinkLabel();
            link.Text = text;
            link.Font = _smallFont;
            link.LinkColor = palette.Accent;
            link.ActiveLinkColor = palette.Accent;
            link.VisitedLinkColor = palette.Accent;
            link.LinkBehavior = LinkBehavior.HoverUnderline;
            link.AutoSize = false;
            link.TextAlign = ContentAlignment.TopLeft;
            return link;
        }

        private void BuildRows()
        {
            FilterListCollection collection = FilterRuntime.LoadLists();
            int count = collection == null || collection.Lists == null ? 0 : collection.Lists.Count;

            _rows.Clear();
            _listsPanel.Controls.Clear();

            if (count == 0)
            {
                Label empty = CreateLabel(ThemeManager.Current.TextSecondary, _smallFont);
                empty.Text = Loc.T("filter.popup.empty");
                empty.SetBounds(0, S(2), _listsPanel.Width, _smallFont.Height + S(2));
                _listsPanel.Controls.Add(empty);
                _listsPanel.Height = _smallFont.Height + S(8);
                return;
            }

            int rowHeight = S(FilterListRow.RowHeight);

            for (int i = 0; i < count; i++)
            {
                FilterListInfo info = collection.Lists[i];
                if (info == null)
                {
                    continue;
                }

                FilterListRow row = new FilterListRow(info, _rowFont, _smallFont, rowHeight);
                row.SetBounds(0, i * rowHeight, Math.Max(S(60), _listsPanel.ClientSize.Width), rowHeight);
                row.Toggled += delegate(object sender, bool enabled)
                {
                    FilterListRow source = sender as FilterListRow;
                    if (source != null && _toggleList != null)
                    {
                        _toggleList(source.ListId, enabled);
                    }
                };

                _listsPanel.Controls.Add(row);
                _rows.Add(row);
            }

            int visible = Math.Min(Math.Max(_rows.Count, 1), MaxVisibleRows);
            _listsPanel.AutoScroll = _rows.Count > MaxVisibleRows;
            _listsPanel.Height = rowHeight * visible + S(2);
            LayoutRows();
        }

        private void LayoutRows()
        {
            if (_rows.Count == 0)
            {
                return;
            }

            int rowHeight = S(FilterListRow.RowHeight);

            // 面板带滚动条时，ClientSize 未必扣除滚动条宽度；显式留出，避免开关压在滚动条下。
            int reserved = _rows.Count > MaxVisibleRows ? WindowChrome.Scale(20) : 0;
            int rowWidth = Math.Max(S(60), _listsPanel.ClientSize.Width - reserved);

            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i].SetBounds(0, i * rowHeight, rowWidth, rowHeight);
            }
        }

        public void RefreshState()
        {
            bool active = FilterRuntime.IsActiveForSite(_url);
            bool globalOn = FilterRuntime.Enabled;
            bool forced = FilterRuntime.IsForcedForSite(_url);

            _power.Checked = active;

            if (globalOn)
            {
                _sessionLabel.Text = Loc.T("filter.popup.session");
            }
            else if (forced)
            {
                _sessionLabel.Text = Loc.T("filter.popup.forced");
            }
            else
            {
                _sessionLabel.Text = Loc.T("filter.popup.off");
            }

            FilterRuntime.FilterStats stats = FilterRuntime.GetStats(_url);
            long blocked = stats == null ? 0 : stats.Blocked;
            long total = stats == null ? 0 : stats.Total;

            if (total <= 0)
            {
                _statsLabel.Text = Loc.T("filter.popup.noRequests");
            }
            else
            {
                long percent = (long)Math.Round(blocked * 100.0 / total);
                _statsLabel.Text = Loc.T("filter.popup.stats", blocked, total, percent);
            }

            FilterListCollection current = FilterRuntime.LoadLists();
            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i].RefreshChecked(current);
            }

            Invalidate();
        }

        public string SiteKey
        {
            get { return FilterRuntime.SiteKey(_url) ?? string.Empty; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);

            using (GraphicsPath path = Rounded(new Rectangle(0, 0, Width, Height), S(10)))
            {
                Region = new Region(path);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            ThemePalette palette = ThemeManager.Current;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            using (Pen pen = new Pen(palette.AddressBorder))
            using (GraphicsPath path = Rounded(new Rectangle(0, 0, Width - 1, Height - 1), S(10)))
            {
                e.Graphics.DrawPath(pen, path);

                using (Pen divider = new Pen(palette.AddressBorder))
                {
                    e.Graphics.DrawLine(divider, S(14), _dividerY, Width - S(14), _dividerY);
                }
            }
        }

        private static GraphicsPath Rounded(Rectangle bounds, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = Math.Max(2, radius * 2);

            path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _siteFont.Dispose();
                _smallFont.Dispose();
                _bodyFont.Dispose();
                _rowFont.Dispose();
            }

            base.Dispose(disposing);
        }

        /// <summary>
        /// 规则列表的一行：名称 + 规则数 + 开关。
        /// </summary>
        internal sealed class FilterListRow : Control
        {
            public const int RowHeight = 26;

            private readonly FilterListInfo _info;
            private readonly ToggleSwitch _toggle;
            private readonly Label _name;
            private readonly Label _count;
            private readonly Font _smallFont;

            public event EventHandler<bool> Toggled;

            public FilterListRow(FilterListInfo info, Font nameFont, Font smallFont, int rowHeight)
            {
                _info = info;
                _smallFont = smallFont;

                ThemePalette palette = ThemeManager.Current;
                BackColor = palette.WindowBackground;

                _name = new Label();
                _name.Text = info.Name;
                _name.Font = nameFont;
                _name.ForeColor = palette.TextPrimary;
                _name.BackColor = Color.Transparent;
                _name.AutoEllipsis = true;
                _name.UseMnemonic = false;
                _name.TextAlign = ContentAlignment.MiddleLeft;

                _count = new Label();
                _count.Text = info.RuleCount.ToString();
                _count.Font = smallFont;
                _count.ForeColor = palette.TextSecondary;
                _count.BackColor = Color.Transparent;
                _count.TextAlign = ContentAlignment.MiddleRight;
                _count.UseMnemonic = false;

                _toggle = new ToggleSwitch();
                _toggle.Size = new Size(WindowChrome.Scale(36), WindowChrome.Scale(20));
                _toggle.Checked = info.Enabled;
                _toggle.BackColor = palette.WindowBackground;
                _toggle.CheckedChanged += delegate
                {
                    EventHandler<bool> handler = Toggled;
                    if (handler != null)
                    {
                        handler(this, _toggle.Checked);
                    }
                };

                int textTop = Math.Max(0, (rowHeight - nameFont.Height) / 2);
                _name.SetBounds(0, textTop, 100, nameFont.Height);

                Controls.Add(_name);
                Controls.Add(_count);
                Controls.Add(_toggle);
            }

            public string ListId
            {
                get { return _info.Id; }
            }

            public void RefreshChecked(FilterListCollection collection)
            {
                if (collection == null || collection.Lists == null)
                {
                    return;
                }

                for (int i = 0; i < collection.Lists.Count; i++)
                {
                    FilterListInfo item = collection.Lists[i];
                    if (item != null && string.Equals(item.Id, _info.Id, StringComparison.Ordinal))
                    {
                        _toggle.Checked = item.Enabled;
                        _count.Text = item.RuleCount.ToString();
                        break;
                    }
                }
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);

                if (_toggle == null)
                {
                    return;
                }

                _toggle.Location = new Point(
                    Width - _toggle.Width - WindowChrome.Scale(1),
                    (Height - _toggle.Height) / 2);

                int countWidth = WindowChrome.Scale(40);
                _count.SetBounds(_toggle.Left - countWidth - WindowChrome.Scale(6),
                    Math.Max(0, (Height - _smallFont.Height) / 2), countWidth, _smallFont.Height);

                int nameWidth = Math.Max(40, _count.Left - WindowChrome.Scale(4));
                _name.SetBounds(0, Math.Max(0, (Height - _name.Font.Height) / 2), nameWidth, _name.Font.Height);
            }
        }

        /// <summary>
        /// 自绘开关：圆角胶囊 + 圆点，无动画。
        /// </summary>
        internal sealed class ToggleSwitch : Control
        {
            private bool _checked;
            private bool _hover;

            public event EventHandler CheckedChanged;

            public ToggleSwitch()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.AllPaintingInWmPaint | ControlStyles.SupportsTransparentBackColor, true);
                Cursor = Cursors.Hand;
                TabStop = false;
            }

            public bool Checked
            {
                get { return _checked; }
                set
                {
                    if (_checked == value)
                    {
                        return;
                    }

                    _checked = value;
                    Invalidate();
                }
            }

            protected override void OnClick(EventArgs e)
            {
                base.OnClick(e);
                _checked = !_checked;
                Invalidate();

                EventHandler handler = CheckedChanged;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                _hover = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                _hover = false;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                ThemePalette palette = ThemeManager.Current;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

                int inset = 1;
                Rectangle track = new Rectangle(inset, inset, Width - inset * 2 - 1, Height - inset * 2 - 1);

                Color trackColor = _checked
                    ? palette.Accent
                    : (_hover ? palette.ButtonHover : palette.ButtonPressed);

                int radius = track.Height;

                using (GraphicsPath path = new GraphicsPath())
                {
                    path.AddArc(track.Left, track.Top, radius, radius, 90, 180);
                    path.AddArc(track.Right - radius, track.Top, radius, radius, 270, 180);
                    path.CloseFigure();

                    using (SolidBrush brush = new SolidBrush(trackColor))
                    {
                        e.Graphics.FillPath(brush, path);
                    }

                    int knob = track.Height - WindowChrome.Scale(4);
                    int knobX = _checked ? track.Right - knob - WindowChrome.Scale(2) : track.Left + WindowChrome.Scale(2);

                    using (SolidBrush knobBrush = new SolidBrush(Color.White))
                    {
                        e.Graphics.FillEllipse(knobBrush, knobX, track.Top + WindowChrome.Scale(2), knob, knob);
                    }
                }
            }
        }
    }
}
