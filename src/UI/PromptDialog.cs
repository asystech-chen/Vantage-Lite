using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;
using VantageLite.Diagnostics;
using VantageLite.Localization;
using VantageLite.Theming;

namespace VantageLite.UI
{
    /// <summary>
    /// 完全自绘的平面按钮：不画系统边框/焦点虚框，禁用态用主题色。
    /// 依赖：ThemeManager。改动注意：支持图片+文字和纯文字两种布局。
    /// </summary>
    internal class FlatButton : Button
    {
        private bool _hover;
        private bool _pressed;

        public FlatButton()
        {
            FlatStyle = FlatStyle.Flat;
            UseVisualStyleBackColor = false;
            FlatAppearance.BorderSize = 0;
            TabStop = false;
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.ResizeRedraw,
                true);
            SetStyle(ControlStyles.Selectable, false);
        }

        protected override bool ShowFocusCues
        {
            get { return false; }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            _pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                Invalidate();
            }

            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _pressed = false;
                Invalidate();
            }

            base.OnMouseUp(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color background = BackColor;

            if (Enabled)
            {
                if (_pressed)
                {
                    background = FlatAppearance.MouseDownBackColor;
                }
                else if (_hover)
                {
                    background = FlatAppearance.MouseOverBackColor;
                }
            }

            // 未设置悬停/按下色时回退到 BackColor，否则会填透明色导致透出下层内容。
            if (background.IsEmpty)
            {
                background = BackColor;
            }

            using (SolidBrush brush = new SolidBrush(background))
            {
                e.Graphics.FillRectangle(brush, ClientRectangle);
            }

            int x = Padding.Left;

            if (Image != null)
            {
                int y = Math.Max(0, (Height - Image.Height) / 2);
                e.Graphics.DrawImage(Image, new Rectangle(x, y, Image.Width, Image.Height));
                x += Image.Width + 4;
            }

            Color foreground = Enabled ? ForeColor : ThemeManager.Current.TextDisabled;
            Rectangle textBounds = new Rectangle(x, 0, Math.Max(0, Width - x - Padding.Right), Height);

            TextFormatFlags flags =
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix |
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.SingleLine;

            if (TextAlign == ContentAlignment.MiddleCenter ||
                TextAlign == ContentAlignment.TopCenter ||
                TextAlign == ContentAlignment.BottomCenter)
            {
                flags |= TextFormatFlags.HorizontalCenter;
            }
            else
            {
                flags |= TextFormatFlags.Left;
            }

            TextRenderer.DrawText(e.Graphics, Text, Font, textBounds, foreground, flags);
        }
    }

    /// <summary>
    /// 简单的单行输入对话框。依赖：ThemeManager。改动注意：只在 UI 线程调用。
    /// </summary>
    internal static class PromptDialog
    {
        public static string Ask(IWin32Window owner, string title, string label, string value)
        {
            using (Form form = new Form())
            {
                form.Icon = VantageLite.Theming.AppIcon.Create();
                form.Text = title;
                form.AutoScaleMode = AutoScaleMode.Dpi;
                form.AutoScaleDimensions = new SizeF(96F, 96F);
                form.StartPosition = FormStartPosition.CenterParent;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.ClientSize = new Size(380, 132);
                form.MinimizeBox = false;
                form.MaximizeBox = false;
                form.ShowInTaskbar = false;
                form.Font = ThemeFonts.Ui(9.5F);

                ThemePalette palette = ThemeManager.Current;
                form.BackColor = palette.WindowBackground;
                form.ForeColor = palette.TextPrimary;

                Label caption = new Label();
                caption.Text = label;
                caption.Left = 16;
                caption.Top = 16;
                caption.Width = 340;
                caption.ForeColor = palette.TextSecondary;

                TextBox box = new TextBox();
                box.Left = 16;
                box.Top = 42;
                box.Width = 348;
                box.Text = value ?? string.Empty;
                box.BorderStyle = BorderStyle.FixedSingle;
                box.BackColor = palette.AddressBackground;
                box.ForeColor = palette.TextPrimary;

                Button ok = new FlatButton();
                ok.Text = Loc.T("common.ok");
                ok.DialogResult = DialogResult.OK;
                ok.Left = 208;
                ok.Top = 82;
                ok.Width = 74;
                ApplyButtonTheme(ok, palette);

                Button cancel = new FlatButton();
                cancel.Text = Loc.T("common.cancel");
                cancel.DialogResult = DialogResult.Cancel;
                cancel.Left = 290;
                cancel.Top = 82;
                cancel.Width = 74;
                ApplyButtonTheme(cancel, palette);

                form.Controls.Add(caption);
                form.Controls.Add(box);
                form.Controls.Add(ok);
                form.Controls.Add(cancel);

                form.AcceptButton = ok;
                form.CancelButton = cancel;

                form.Shown += delegate
                {
                    ThemeManager.ApplyWindowTheme(form);
                    box.Focus();
                    box.SelectAll();
                };

                return form.ShowDialog(owner) == DialogResult.OK ? box.Text.Trim() : null;
            }
        }

        /// <summary>
        /// 密码/主密码输入框：掩码显示。返回 null = 取消，空串 = 跳过（allowSkip 时），否则输入内容。
        /// </summary>
        public static string AskSecret(IWin32Window owner, string title, string label, string hint, bool allowSkip)
        {
            using (Form form = new Form())
            {
                form.Icon = VantageLite.Theming.AppIcon.Create();
                form.Text = title;
                form.AutoScaleMode = AutoScaleMode.Dpi;
                form.AutoScaleDimensions = new SizeF(96F, 96F);
                form.StartPosition = FormStartPosition.CenterParent;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.ClientSize = new Size(380, hint != null ? 160 : 132);
                form.MinimizeBox = false;
                form.MaximizeBox = false;
                form.ShowInTaskbar = false;
                form.Font = ThemeFonts.Ui(9.5F);

                ThemePalette palette = ThemeManager.Current;
                form.BackColor = palette.WindowBackground;
                form.ForeColor = palette.TextPrimary;

                Label caption = new Label();
                caption.Text = label;
                caption.Left = 16;
                caption.Top = 16;
                caption.Width = 340;
                caption.ForeColor = palette.TextSecondary;

                TextBox box = new TextBox();
                box.Left = 16;
                box.Top = 42;
                box.Width = 348;
                box.UseSystemPasswordChar = true;
                box.BorderStyle = BorderStyle.FixedSingle;
                box.BackColor = palette.AddressBackground;
                box.ForeColor = palette.TextPrimary;

                int buttonsTop = 82;

                if (hint != null)
                {
                    Label hintLabel = new Label();
                    hintLabel.Text = hint;
                    hintLabel.Left = 16;
                    hintLabel.Top = 72;
                    hintLabel.Width = 340;
                    hintLabel.Height = 20;
                    hintLabel.ForeColor = palette.TextSecondary;
                    form.Controls.Add(hintLabel);
                    buttonsTop = 100;
                }

                Button ok = new FlatButton();
                ok.Text = Loc.T("common.ok");
                ok.DialogResult = DialogResult.OK;
                ok.Left = 208;
                ok.Top = buttonsTop;
                ok.Width = 74;
                ApplyButtonTheme(ok, palette);

                Button cancel = new FlatButton();
                cancel.Text = Loc.T(allowSkip ? "common.skip" : "common.cancel");
                cancel.DialogResult = allowSkip ? DialogResult.Ignore : DialogResult.Cancel;
                cancel.Left = 290;
                cancel.Top = buttonsTop;
                cancel.Width = 74;
                ApplyButtonTheme(cancel, palette);

                form.Controls.Add(caption);
                form.Controls.Add(box);
                form.Controls.Add(ok);
                form.Controls.Add(cancel);
                form.AcceptButton = ok;
                form.CancelButton = cancel;

                form.Shown += delegate
                {
                    ThemeManager.ApplyWindowTheme(form);
                    box.Focus();
                };

                DialogResult result = form.ShowDialog(owner);
                if (result == DialogResult.OK)
                {
                    return box.Text ?? string.Empty;
                }

                return result == DialogResult.Ignore ? string.Empty : null;
            }
        }

        private static void ApplyButtonTheme(Button button, ThemePalette palette)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.UseVisualStyleBackColor = false;
            button.BackColor = palette.ChromeBackground;
            button.ForeColor = palette.TextPrimary;
            button.FlatAppearance.BorderColor = palette.AddressBorder;
            button.FlatAppearance.MouseOverBackColor = palette.ButtonHover;
            button.FlatAppearance.MouseDownBackColor = palette.ButtonPressed;
        }
    }

    /// <summary>
    /// 诊断信息弹出窗口：只读文本 + 复制/打开目录。
    /// 依赖：ThemeManager。改动注意：窗口是模态的，调用方在 UI 线程。
    /// </summary>
    internal static class DiagnosticsForm
    {
        public static void Show(IWin32Window owner, string text, string dataDirectory, string logDirectory)
        {
            using (Form form = new Form())
            {
                form.Icon = VantageLite.Theming.AppIcon.Create();
                ThemePalette palette = ThemeManager.Current;

                form.Text = Loc.T("dlg.diagnostics");
                form.AutoScaleMode = AutoScaleMode.Dpi;
                form.AutoScaleDimensions = new SizeF(96F, 96F);
                form.StartPosition = FormStartPosition.CenterParent;
                form.ClientSize = new Size(740, 580);
                form.MinimumSize = new Size(560, 420);
                form.MinimizeBox = false;
                form.ShowInTaskbar = false;
                form.Font = ThemeFonts.Ui(9.5F);
                form.BackColor = palette.WindowBackground;
                form.ForeColor = palette.TextPrimary;

                Panel bottom = new Panel();
                bottom.Dock = DockStyle.Bottom;
                bottom.Height = 46;
                bottom.BackColor = palette.WindowBackground;

                TextBox box = new TextBox();
                box.Multiline = true;
                box.ReadOnly = true;
                box.ScrollBars = ScrollBars.Both;
                box.WordWrap = false;
                box.Dock = DockStyle.Fill;
                box.BorderStyle = BorderStyle.FixedSingle;
                box.BackColor = palette.ChromeBackground;
                box.ForeColor = palette.TextPrimary;
                box.Font = new Font("Consolas", 9F);
                box.Text = text ?? string.Empty;

                Button copy = CreateButton(Loc.T("dlg.copyAll"), palette);
                copy.Click += delegate
                {
                    try
                    {
                        Clipboard.SetText(box.Text);
                    }
                    catch
                    {
                    }
                };

                Button openData = CreateButton(Loc.T("dlg.openData"), palette);
                openData.Click += delegate { OpenDirectory(dataDirectory); };

                Button openLogs = CreateButton(Loc.T("dlg.openLogs"), palette);
                openLogs.Click += delegate { OpenDirectory(logDirectory); };

                Button close = CreateButton(Loc.T("common.close"), palette);
                close.Click += delegate { form.Close(); };

                int right = bottom.Width;
                bottom.Controls.Add(close);
                bottom.Controls.Add(openLogs);
                bottom.Controls.Add(openData);
                bottom.Controls.Add(copy);

                close.SetBounds(0, 8, 84, 30);
                openLogs.SetBounds(0, 8, 110, 30);
                openData.SetBounds(0, 8, 110, 30);
                copy.SetBounds(0, 8, 84, 30);

                bottom.Layout += delegate
                {
                    int x = bottom.Width - 12 - 84;
                    close.Left = x;
                    x -= 110 + 8;
                    openLogs.Left = x;
                    x -= 110 + 8;
                    openData.Left = x;
                    x -= 84 + 8;
                    copy.Left = x;
                };

                form.Controls.Add(box);
                form.Controls.Add(bottom);
                form.Shown += delegate
                {
                    ThemeManager.ApplyWindowTheme(form);
                    box.SelectionStart = 0;
                    box.SelectionLength = 0;
                };

                form.ShowDialog(owner);
            }
        }

        private static void OpenDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            try
            {
                System.IO.Directory.CreateDirectory(path);
                Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch
            {
            }
        }

        private static Button CreateButton(string text, ThemePalette palette)
        {
            Button button = new FlatButton();
            button.Text = text;
            button.Height = 30;
            button.Width = 84;
            button.FlatStyle = FlatStyle.Flat;
            button.UseVisualStyleBackColor = false;
            button.BackColor = palette.ChromeBackground;
            button.ForeColor = palette.TextPrimary;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = palette.AddressBorder;
            button.FlatAppearance.MouseOverBackColor = palette.ButtonHover;
            button.FlatAppearance.MouseDownBackColor = palette.ButtonPressed;
            return button;
        }
    }

    /// <summary>
    /// 主题化消息框，替代系统 MessageBox，避免深色模式下弹出白底窗口。
    /// 依赖：ThemeManager。改动注意：只覆盖提示与确认两类按钮组合，不处理输入。
    /// </summary>
    internal static class MessageDialog
    {
        public static DialogResult Show(
            IWin32Window owner,
            string text,
            string caption,
            MessageBoxButtons buttons)
        {
            using (Form form = new Form())
            {
                form.Icon = VantageLite.Theming.AppIcon.Create();
                ThemePalette palette = ThemeManager.Current;

                form.Text = string.IsNullOrEmpty(caption) ? "Vantage Lite" : caption;
                form.AutoScaleMode = AutoScaleMode.Dpi;
                form.AutoScaleDimensions = new SizeF(96F, 96F);
                form.StartPosition = FormStartPosition.CenterParent;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.MinimizeBox = false;
                form.MaximizeBox = false;
                form.ShowInTaskbar = false;
                form.Font = ThemeFonts.Ui(9.5F);
                form.BackColor = palette.WindowBackground;
                form.ForeColor = palette.TextPrimary;

                Size measured = TextRenderer.MeasureText(
                    text ?? string.Empty,
                    form.Font,
                    new Size(364, 1000),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

                int textHeight = Math.Max(24, Math.Min(400, measured.Height + 4));
                int buttonTop = 18 + textHeight + 18;
                form.ClientSize = new Size(400, buttonTop + 30 + 18);

                Label label = new Label();
                label.Text = text ?? string.Empty;
                label.SetBounds(18, 18, 364, textHeight);
                label.ForeColor = palette.TextPrimary;
                form.Controls.Add(label);

                Button ok = CreateButton(Loc.T("common.ok"), DialogResult.OK, palette);
                Button cancel = CreateButton(Loc.T("common.cancel"), DialogResult.Cancel, palette);
                Button yes = CreateButton(Loc.T("common.yes"), DialogResult.Yes, palette);
                Button no = CreateButton(Loc.T("common.no"), DialogResult.No, palette);

                Button primary = ok;
                Button secondary = null;

                if (buttons == MessageBoxButtons.YesNo)
                {
                    primary = yes;
                    secondary = no;
                }
                else if (buttons == MessageBoxButtons.OKCancel)
                {
                    primary = ok;
                    secondary = cancel;
                }

                const int width = 84;
                const int gap = 8;
                int right = 400 - 18;

                if (secondary != null)
                {
                    secondary.SetBounds(right - width, buttonTop, width, 28);
                    form.Controls.Add(secondary);

                    primary.SetBounds(right - width - gap - width, buttonTop, width, 28);
                    form.CancelButton = secondary;
                }
                else
                {
                    primary.SetBounds(right - width, buttonTop, width, 28);
                }

                form.Controls.Add(primary);
                form.AcceptButton = primary;

                form.Shown += delegate
                {
                    ThemeManager.ApplyWindowTheme(form);
                    primary.Focus();
                };

                return form.ShowDialog(owner);
            }
        }

        private static Button CreateButton(string text, DialogResult result, ThemePalette palette)
        {
            Button button = new FlatButton();
            button.Text = text;
            button.DialogResult = result;
            button.Width = 84;
            button.Height = 28;
            button.FlatStyle = FlatStyle.Flat;
            button.UseVisualStyleBackColor = false;
            button.BackColor = palette.ChromeBackground;
            button.ForeColor = palette.TextPrimary;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = palette.AddressBorder;
            button.FlatAppearance.MouseOverBackColor = palette.ButtonHover;
            button.FlatAppearance.MouseDownBackColor = palette.ButtonPressed;
            return button;
        }
    }

    /// <summary>
    /// 关于窗口：图标 + 名称 + 版本 + 说明 + 链接。
    /// 依赖：ThemeManager / 嵌入的 logo（由 SVG 预渲染）。
    /// 改动注意：所有尺寸按宿主 DPI 缩放；标签用 AutoSize，禁止固定高度，避免缩放后遮挡文字。
    /// </summary>
    internal static class AboutDialog
    {
        public static bool Show(IWin32Window owner, string version, Action<string> openUrl)
        {
            bool diagnosticsRequested = false;

            int dpi = WindowChrome.GlobalDpi;
            Control ownerControl = owner as Control;

            if (ownerControl != null && ownerControl.DeviceDpi > 0)
            {
                dpi = ownerControl.DeviceDpi;
            }

            Func<int, int> px = delegate(int value)
            {
                return (int)Math.Round(value * dpi / 96.0);
            };

            // Windows「文本大小」辅助功能（100–225%）。不改变布局基准，只放大文字，
            // 再根据文字实际高度把对话框撑大，保证不遮挡。
            double textScale = ReadTextScaleFactor();
            Func<float, Font> ui = delegate(float points)
            {
                return ThemeFonts.Ui((float)(points * textScale));
            };

            using (Form form = new Form())
            {
                form.Icon = VantageLite.Theming.AppIcon.Create();
                ThemePalette palette = ThemeManager.Current;

                form.Text = Loc.T("about.title");
                form.StartPosition = FormStartPosition.CenterParent;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.ClientSize = new Size(px(470), px(350));
                form.MinimizeBox = false;
                form.MaximizeBox = false;
                form.ShowInTaskbar = false;
                form.Font = ui(9.5f);
                form.BackColor = palette.WindowBackground;
                form.ForeColor = palette.TextPrimary;

                PictureBox icon = new PictureBox();
                icon.SizeMode = PictureBoxSizeMode.Zoom;
                icon.Image = LoadLogo(px(64));

                Label title = new Label();
                title.AutoSize = true;
                title.Text = "Vantage Lite";
                title.Font = ui(15f);
                title.ForeColor = palette.TextPrimary;

                Label versionLabel = new Label();
                versionLabel.AutoSize = true;
                versionLabel.Text = Loc.T("about.version", string.IsNullOrWhiteSpace(version) ? "unknown" : version);
                versionLabel.ForeColor = palette.TextSecondary;

                Label description = new Label();
                description.AutoSize = true;
                description.MaximumSize = new Size(px(414), 0);
                description.Text = Loc.T("about.tagline");
                description.ForeColor = palette.TextPrimary;

                LinkLabel repo = new LinkLabel();
                repo.AutoSize = true;
                repo.Text = "GitHub";
                repo.LinkColor = palette.Accent;
                repo.ActiveLinkColor = palette.Accent;
                repo.VisitedLinkColor = palette.Accent;
                repo.LinkClicked += delegate
                {
                    string url = "https://github.com/asystech-chen/Vantage-Lite";
                    Log.Info("About: GitHub clicked, callback=" + (openUrl != null));
                    form.Close();

                    if (openUrl != null)
                    {
                        openUrl(url);
                        return;
                    }

                    try
                    {
                        Process.Start(url);
                    }
                    catch
                    {
                    }
                };

                Label license = new Label();
                license.AutoSize = true;
                license.Text = "Mozilla Public License 2.0";
                license.ForeColor = palette.TextSecondary;

                Label copyright = new Label();
                copyright.AutoSize = true;
                copyright.Text = "2026© ASYS Technology";
                copyright.ForeColor = palette.TextSecondary;

                Button diagnostics = CreateButton(Loc.T("about.diagnostics"), palette);
                diagnostics.Click += delegate
                {
                    diagnosticsRequested = true;
                    form.Close();
                };

                Button ok = CreateButton(Loc.T("common.ok"), palette);
                ok.Click += delegate { form.Close(); };

                form.Controls.Add(icon);
                form.Controls.Add(title);
                form.Controls.Add(versionLabel);
                form.Controls.Add(description);
                form.Controls.Add(repo);
                form.Controls.Add(license);
                form.Controls.Add(copyright);
                form.Controls.Add(diagnostics);
                form.Controls.Add(ok);

                form.Load += delegate
                {
                    int left = px(28);
                    int top = px(26);
                    int iconSize = px(64);

                    icon.SetBounds(left, top, iconSize, iconSize);

                    int textLeft = px(108);
                    title.Location = new Point(textLeft, top);
                    versionLabel.Location = new Point(textLeft, title.Bottom + px(2));

                    int contentTop = Math.Max(top + iconSize, versionLabel.Bottom) + px(16);
                    description.Location = new Point(left, contentTop);

                    int y = description.Bottom + px(12);
                    repo.Location = new Point(left, y);

                    y = repo.Bottom + px(8);
                    license.Location = new Point(left, y);

                    y = license.Bottom + px(10);
                    copyright.Location = new Point(left, y);

                    // 文字放大后按实际内容撑大对话框，避免任何遮挡。
                    int contentRight = Math.Max(description.Right, title.Right);
                    int neededWidth = Math.Max(px(470), contentRight + px(28));
                    int neededHeight = Math.Max(px(350), copyright.Bottom + px(24) + px(30) + px(12));

                    if (neededWidth > form.ClientSize.Width || neededHeight > form.ClientSize.Height)
                    {
                        form.ClientSize = new Size(
                            Math.Max(neededWidth, form.ClientSize.Width),
                            Math.Max(neededHeight, form.ClientSize.Height));
                    }

                    int buttonY = form.ClientSize.Height - px(28) - px(30);
                    int okWidth = px(84);
                    int diagnosticsWidth = px(100);

                    ok.SetBounds(
                        form.ClientSize.Width - px(28) - okWidth,
                        buttonY,
                        okWidth,
                        px(30));

                    diagnostics.SetBounds(
                        ok.Left - px(8) - diagnosticsWidth,
                        buttonY,
                        diagnosticsWidth,
                        px(30));
                };

                form.Shown += delegate
                {
                    ThemeManager.ApplyWindowTheme(form);
                    ok.Focus();
                };

                form.FormClosed += delegate
                {
                    Image image = icon.Image;
                    icon.Image = null;

                    if (image != null)
                    {
                        image.Dispose();
                    }
                };

                form.ShowDialog(owner);
                return diagnosticsRequested;
            }
        }

        /// <summary>
        /// 读取 Windows「文本大小」缩放因子（100–225），失败或未设置时返回 1.0。
        /// </summary>
        private static double ReadTextScaleFactor()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Accessibility"))
                {
                    object value = key == null ? null : key.GetValue("TextScaleFactor");

                    if (value != null)
                    {
                        int factor = Convert.ToInt32(value);

                        if (factor >= 100 && factor <= 225)
                        {
                            return factor / 100.0;
                        }
                    }
                }
            }
            catch
            {
            }

            return 1.0;
        }

        /// <summary>
        /// 从嵌入资源读取由 SVG 预渲染的透明 PNG，按目标尺寸高质量缩放。
        /// 依赖：Resources/vantage-logo.png（与 vantage-logo.svg 同源）。
        /// </summary>
        private static Image LoadLogo(int size)
        {
            try
            {
                using (Stream stream = typeof(AboutDialog).Assembly
                    .GetManifestResourceStream("VantageLite.Logo.png"))
                {
                    if (stream == null)
                    {
                        return null;
                    }

                    using (Image source = Image.FromStream(stream))
                    {
                        Bitmap bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);

                        using (Graphics graphics = Graphics.FromImage(bitmap))
                        {
                            graphics.Clear(Color.Transparent);
                            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                            graphics.DrawImage(source, new Rectangle(0, 0, size, size));
                        }

                        return bitmap;
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static Button CreateButton(string text, ThemePalette palette)
        {
            Button button = new FlatButton();
            button.Text = text;
            button.FlatStyle = FlatStyle.Flat;
            button.UseVisualStyleBackColor = false;
            button.BackColor = palette.ChromeBackground;
            button.ForeColor = palette.TextPrimary;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = palette.AddressBorder;
            button.FlatAppearance.MouseOverBackColor = palette.ButtonHover;
            button.FlatAppearance.MouseDownBackColor = palette.ButtonPressed;
            return button;
        }
    }
}
