using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using VantageLite.Theming;

namespace VantageLite.UI
{
    /// <summary>
    /// 带行号的规则编辑器：自动换行 + 左侧行号。
    /// 依赖：ThemeManager。改动注意：行号按“逻辑行”编号，折行部分不重复编号。
    /// </summary>
    internal sealed class RuleEditor : Panel
    {
        private readonly RuleEditorBox _box;
        private readonly LineNumberStrip _strip;

        public RuleEditor()
        {
            ThemePalette palette = ThemeManager.Current;

            BorderStyle = BorderStyle.FixedSingle;
            BackColor = palette.AddressBackground;
            DoubleBuffered = true;

            _strip = new LineNumberStrip();
            _strip.Dock = DockStyle.Left;

            _box = new RuleEditorBox();
            _box.Dock = DockStyle.Fill;
            _box.BorderStyle = BorderStyle.None;
            _box.Font = new Font("Consolas", 9.5F);
            _box.WordWrap = true;
            _box.ScrollBars = RichTextBoxScrollBars.Vertical;
            _box.DetectUrls = false;
            _box.AcceptsTab = true;
            _box.HideSelection = false;
            _box.ShortcutsEnabled = true;
            _box.BackColor = palette.AddressBackground;
            _box.ForeColor = palette.TextPrimary;

            _strip.Attach(_box);

            Controls.Add(_box);
            Controls.Add(_strip);
        }

        public string Rules
        {
            get { return _box.Text; }
            set { _box.Text = value ?? string.Empty; }
        }

        public void FocusEditor()
        {
            _box.Focus();
        }
    }

    /// <summary>
    /// RichTextBox 子类：把滚动/输入消息转发成 Scrolled 事件，供行号栏重绘。
    /// </summary>
    internal sealed class RuleEditorBox : RichTextBox
    {
        private const int WmSize = 0x0005;
        private const int WmKeyDown = 0x0100;
        private const int WmChar = 0x0102;
        private const int WmVScroll = 0x0115;
        private const int WmMouseWheel = 0x020A;
        private const int WmLButtonDown = 0x0201;

        public event EventHandler Scrolled;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);

            switch (m.Msg)
            {
                case WmSize:
                case WmKeyDown:
                case WmChar:
                case WmVScroll:
                case WmMouseWheel:
                case WmLButtonDown:
                    RaiseScrolled();
                    break;
            }
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            RaiseScrolled();
        }

        private void RaiseScrolled()
        {
            EventHandler handler = Scrolled;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    /// 行号栏。按逻辑行编号，位置取自 RichTextBox 的字符坐标（已含滚动偏移）。
    /// </summary>
    internal sealed class LineNumberStrip : Control
    {
        private RuleEditorBox _box;
        private int[] _lineStarts = new int[0];

        public LineNumberStrip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);
        }

        public void Attach(RuleEditorBox box)
        {
            _box = box;
            _box.TextChanged += delegate { Rebuild(); };
            _box.Scrolled += delegate { Invalidate(); };
            _box.FontChanged += delegate { Rebuild(); };
            Rebuild();
        }

        private void Rebuild()
        {
            if (_box == null)
            {
                return;
            }

            string text = _box.Text ?? string.Empty;
            List<int> starts = new List<int>();
            starts.Add(0);

            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    starts.Add(i + 1);
                }
            }

            _lineStarts = starts.ToArray();

            int digits = Math.Max(2, _lineStarts.Length.ToString().Length);
            Size size = TextRenderer.MeasureText(new string('9', digits), _box.Font);
            int width = size.Width + 14;

            if (Width != width)
            {
                Width = width;
            }

            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ThemePalette palette = ThemeManager.Current;
            e.Graphics.Clear(palette.ChromeBackground);

            if (_box == null)
            {
                return;
            }

            int lineHeight = _box.Font.Height;
            int firstChar = _box.GetCharIndexFromPosition(new Point(1, 1));
            int index = Array.BinarySearch(_lineStarts, firstChar);

            if (index < 0)
            {
                index = ~index - 1;
            }

            if (index < 0)
            {
                index = 0;
            }

            int bottom = _box.ClientSize.Height;

            for (int i = index; i < _lineStarts.Length; i++)
            {
                Point position = _box.GetPositionFromCharIndex(_lineStarts[i]);
                if (position.Y > bottom)
                {
                    break;
                }

                string label = (i + 1).ToString();
                Size size = TextRenderer.MeasureText(label, _box.Font);
                TextRenderer.DrawText(
                    e.Graphics,
                    label,
                    _box.Font,
                    new Point(Math.Max(2, Width - size.Width - 6), position.Y),
                    palette.TextDisabled);
            }
        }
    }
}
