using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using VantageLite.Theming;

namespace VantageLite.UI
{
    /// <summary>
    /// 地址栏内的内容过滤盾牌：开启=盾牌+勾（强调色），暂停=盾牌+斜线（次要色）。
    /// 依赖：ThemeManager / IconFont。改动注意：自绘矢量图标，不依赖字体码位。
    /// </summary>
    internal sealed class ShieldButton : Control
    {
        private bool _active;
        private bool _available;
        private bool _hover;

        public ShieldButton()
        {
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.SupportsTransparentBackColor,
                true);
            TabStop = false;
            Cursor = Cursors.Default;
            BackColor = Color.Transparent;
        }

        public void SetState(bool active, bool available)
        {
            _active = active;
            _available = available;
            Cursor = available ? Cursors.Hand : Cursors.Default;
            Invalidate();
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

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);

            if (!_available)
            {
                return;
            }

            EventHandler handler = Clicked;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        public event EventHandler Clicked;

        protected override void OnPaint(PaintEventArgs e)
        {
            ThemePalette palette = ThemeManager.Current;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            if (BackColor.A > 0)
            {
                using (SolidBrush background = new SolidBrush(BackColor))
                {
                    e.Graphics.FillRectangle(background, ClientRectangle);
                }
            }

            if (_hover && _available)
            {
                using (GraphicsPath hover = Rounded(new Rectangle(0, 0, Width - 1, Height - 1), WindowChrome.Scale(4)))
                using (SolidBrush brush = new SolidBrush(palette.ButtonHover))
                {
                    e.Graphics.FillPath(brush, hover);
                }
            }

            Color color = !_available
                ? palette.TextDisabled
                : (_active ? palette.Accent : palette.TextSecondary);

            float icon = WindowChrome.Scale(16);
            float ox = (Width - icon) / 2f;
            float oy = (Height - icon) / 2f;
            float scale = icon / 24f;
            float stroke = Math.Max(1.4f, (float)(WindowChrome.ScaleFactor * 1.7f)) / scale;

            GraphicsState state = e.Graphics.Save();
            e.Graphics.TranslateTransform(ox, oy);
            e.Graphics.ScaleTransform(scale, scale);

            using (Pen pen = new Pen(color, stroke))
            {
                pen.LineJoin = LineJoin.Round;
                using (GraphicsPath shield = BuildShield())
                {
                    e.Graphics.DrawPath(pen, shield);
                }
            }

            if (_available)
            {
                using (Pen pen = new Pen(color, stroke))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;

                    if (_active)
                    {
                        e.Graphics.DrawLines(pen, new[]
                        {
                            new PointF(8f, 12.5f),
                            new PointF(11f, 15.5f),
                            new PointF(16.5f, 8.5f),
                        });
                    }
                    else
                    {
                        e.Graphics.DrawLine(pen, 8.5f, 8.5f, 15.5f, 15.5f);
                    }
                }
            }

            e.Graphics.Restore(state);
        }

        private static GraphicsPath BuildShield()
        {
            GraphicsPath path = new GraphicsPath();
            path.AddLine(12f, 2f, 21f, 5.5f);
            path.AddLine(21f, 5.5f, 21f, 12f);
            path.AddBezier(21f, 12f, 21f, 17.5f, 17f, 20.5f, 12f, 22f);
            path.AddBezier(12f, 22f, 7f, 20.5f, 3f, 17.5f, 3f, 12f);
            path.AddLine(3f, 12f, 3f, 5.5f);
            path.CloseFigure();
            return path;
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
    }
}
