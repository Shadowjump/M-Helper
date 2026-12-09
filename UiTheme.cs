using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MHelper
{
    /// <summary>
    /// Shared obsidian palette, borderless rounded widgets, and low-overhead GDI+ helpers
    /// (zero DirectX/WPF so the discrete GPU stays asleep).
    /// </summary>
    internal static class UiTheme
    {
        // Neutral obsidian layered surfaces (zero blue tint)
        public static readonly Color BgWindow         = Color.FromArgb(13, 13, 15);   // #0D0D0F
        public static readonly Color BgCard           = Color.FromArgb(23, 23, 26);   // #17171A
        public static readonly Color BgInset          = Color.FromArgb(30, 30, 34);   // #1E1E22
        public static readonly Color BgButton         = Color.FromArgb(33, 33, 38);   // #212126
        public static readonly Color BgButtonHover    = Color.FromArgb(44, 44, 50);   // #2C2C32
        public static readonly Color BgPillActive     = Color.FromArgb(54, 54, 61);   // #36363D
        public static readonly Color BgDisabledPill   = Color.FromArgb(27, 27, 32);   // #1B1B20 (visible recessed surface on BgCard)
        public static readonly Color BorderSubtle     = Color.FromArgb(42, 42, 48);   // #2A2A30
        public static readonly Color BorderDisabled   = Color.FromArgb(37, 37, 44);   // #25252C
        public static readonly Color TextPrimary      = Color.FromArgb(242, 242, 245);
        public static readonly Color TextMuted        = Color.FromArgb(148, 148, 158);
        public static readonly Color TextDim          = Color.FromArgb(108, 108, 120);
        public static readonly Color TextDisabledLbl  = Color.FromArgb(118, 118, 130);

        // Refined accents (mint green / soft blue / crimson / amber)
        public static readonly Color AccentBlue    = Color.FromArgb(91, 155, 213);
        public static readonly Color AccentGreen   = Color.FromArgb(61, 214, 140);
        public static readonly Color AccentRed     = Color.FromArgb(225, 29, 72);
        public static readonly Color AccentAmber   = Color.FromArgb(245, 158, 11);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string pszSubAppName, string pszSubIdList);

        /// <summary>
        /// Releases unused UI pages when M-Helper is hidden to the system tray,
        /// keeping background RAM minimal without hurting wake responsiveness.
        /// </summary>
        public static void TrimWorkingSet()
        {
            try
            {
                using (Process p = Process.GetCurrentProcess())
                {
                    SetProcessWorkingSetSize(p.Handle, new IntPtr(-1), new IntPtr(-1));
                }
            }
            catch { }
        }

        /// <summary>
        /// Applies Windows 10/11 dark explorer scrollbar styling to a scrollable container handle.
        /// </summary>
        public static void ApplyDarkScrollBar(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try { SetWindowTheme(hwnd, "DarkMode_Explorer", null); } catch { }
        }

        /// <summary>
        /// Resolves the actual opaque surface color behind a child control (accounting for RoundedCardPanel).
        /// </summary>
        public static Color GetSurfaceBg(Control ctrl, Color fallback)
        {
            if (ctrl == null || ctrl.Parent == null) return fallback;
            var card = ctrl.Parent as RoundedCardPanel;
            if (card != null) return card.CardColor;
            Color bg = ctrl.Parent.BackColor;
            return (bg == Color.Transparent) ? fallback : bg;
        }

        /// <summary>
        /// Draws a subtle crimson atmospheric glow in the top header (pure GDI+, zero GPU).
        /// </summary>
        public static void DrawHeaderGlow(Graphics g, int width, int height)
        {
            DrawHeaderGlowAt(g, width, height, 0, 0);
        }

        public static void DrawHeaderGlowAt(Graphics g, int formWidth, int glowHeight, int offsetX, int offsetY)
        {
            if (g == null || formWidth <= 0 || glowHeight <= 0) return;
            SmoothingMode prevMode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            Color topGlow = Color.FromArgb(38, 17, 22);
            var gradRect = new Rectangle(0, -offsetY, Math.Max(1, formWidth), Math.Max(2, glowHeight));
            using (var lgb = new LinearGradientBrush(gradRect, topGlow, BgWindow, LinearGradientMode.Vertical))
            {
                g.FillRectangle(lgb, -offsetX - 1, -offsetY - 1, formWidth + 2, glowHeight + 2);
            }
            g.SmoothingMode = prevMode;
        }

        /// <summary>
        /// Styles a WinForms ToolTip with a dark surface, border, and DPI/scale-aware text wrapping.
        /// </summary>
        public static void ConfigureDarkToolTip(ToolTip tt)
        {
            if (tt == null) return;
            tt.OwnerDraw = true;
            tt.BackColor = Color.FromArgb(28, 28, 34);
            tt.ForeColor = TextPrimary;
            tt.Popup += delegate(object sender, PopupEventArgs e)
            {
                string txt = tt.GetToolTip(e.AssociatedControl);
                if (string.IsNullOrEmpty(txt) && e.AssociatedControl != null)
                    txt = e.AssociatedControl.Tag as string;
                if (string.IsNullOrEmpty(txt)) return;
                float scale = UiFonts.TextScale;
                int wrapW = Math.Max(260, (int)Math.Round(300 * scale));
                int maxW = Math.Max(280, (int)Math.Round(340 * scale));
                Size sz = TextRenderer.MeasureText(txt, UiFonts.Regular82, new Size(wrapW, 0),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                e.ToolTipSize = new Size(Math.Min(maxW, sz.Width + 22), sz.Height + 16);
            };
            tt.Draw += delegate(object sender, DrawToolTipEventArgs e)
            {
                Graphics g = e.Graphics;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                using (var bg = new SolidBrush(Color.FromArgb(28, 28, 34)))
                {
                    g.FillRectangle(bg, e.Bounds);
                }
                using (var pen = new Pen(Color.FromArgb(54, 54, 64), 1f))
                {
                    g.DrawRectangle(pen, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                }
                var textRect = new Rectangle(11, 8, Math.Max(10, e.Bounds.Width - 22), Math.Max(10, e.Bounds.Height - 16));
                TextRenderer.DrawText(g, e.ToolTipText ?? "", UiFonts.Regular82, textRect, TextPrimary,
                    TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix);
            };
        }

        public static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
        {
            return CreateRoundedRectF(new RectangleF(bounds.X, bounds.Y, bounds.Width, bounds.Height), radius);
        }

        public static GraphicsPath CreateRoundedRectF(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath();
            if (bounds.Width <= 0f || bounds.Height <= 0f) return path;
            float maxR = Math.Min(bounds.Width, bounds.Height) / 2f - 0.1f;
            float r = Math.Max(1f, Math.Min(radius, Math.Max(1f, maxR)));
            float d = r * 2f;
            path.AddArc(bounds.X, bounds.Y, d, d, 180f, 90f);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270f, 90f);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0f, 90f);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        public static Color Mix(Color a, Color b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            int r = (int)Math.Round(a.R + (b.R - a.R) * t);
            int g = (int)Math.Round(a.G + (b.G - a.G) * t);
            int bl = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(255, r, g, bl);
        }

        public static void StylePillButton(Button btn, bool active, Color accent, bool isPrimary = false)
        {
            if (btn == null) return;
            var pill = btn as PillButton;
            if (pill != null)
            {
                pill.IsPrimary = isPrimary;
                pill.IsActive = active;
                pill.AccentColor = accent;
                pill.Invalidate();
                return;
            }
            btn.BackColor = active ? Mix(BgInset, accent, 0.28f) : BgButton;
            btn.FlatAppearance.MouseOverBackColor = active ? Mix(BgInset, accent, 0.36f) : BgButtonHover;
            btn.FlatAppearance.BorderColor = active ? accent : BorderSubtle;
            btn.ForeColor = !btn.Enabled ? TextDim : TextPrimary;
        }
    }

    /// <summary>
    /// Borderless, anti-aliased rounded card surface separated by lightness.
    /// </summary>
    internal sealed class RoundedCardPanel : Panel
    {
        public int CornerRadius { get; set; }
        public Color CardColor { get; set; }

        public RoundedCardPanel(int radius = 12)
        {
            CornerRadius = radius;
            CardColor = UiTheme.BgCard;
            BackColor = UiTheme.BgCard;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color outer = Parent != null ? Parent.BackColor : UiTheme.BgWindow;
            e.Graphics.Clear(outer);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var r = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1f), Math.Max(1f, Height - 1f));
            using (GraphicsPath path = UiTheme.CreateRoundedRectF(r, CornerRadius))
            using (var fill = new SolidBrush(CardColor))
            {
                e.Graphics.FillPath(fill, path);
            }
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Default;
        }
    }

    /// <summary>
    /// Modern rounded pill button with subtle accent fill/border when active,
    /// recessed disabled surface, keyboard focus cue, and optional vector icon.
    /// </summary>
    internal sealed class PillButton : Button
    {
        private bool _hover;
        private bool _pressed;
        private bool _active;
        private bool _primary;
        private bool _focusFromKeyboard;
        private Color _accent = UiTheme.AccentBlue;

        public int CornerRadius { get; set; }
        public Color InactiveFill { get; set; }
        public Color HoverFill { get; set; }
        public bool ShowActiveDot { get; set; }
        public bool ShowSettingsGearIcon { get; set; }
        public int HeaderGlowHeight { get; set; }

        public bool IsActive
        {
            get { return _active; }
            set { if (_active != value) { _active = value; Invalidate(); } }
        }

        public bool IsPrimary
        {
            get { return _primary; }
            set { if (_primary != value) { _primary = value; Invalidate(); } }
        }

        public Color AccentColor
        {
            get { return _accent; }
            set { if (_accent != value) { _accent = value; Invalidate(); } }
        }

        protected override bool ShowFocusCues { get { return false; } }

        public PillButton()
        {
            CornerRadius = 10;
            InactiveFill = UiTheme.BgInset;
            HoverFill = UiTheme.BgButtonHover;
            ShowActiveDot = false;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            TabStop = true;
            UseMnemonic = false;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        }

        public override void NotifyDefault(bool value)
        {
            // Never draw native Win32 accept-button outline.
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            _focusFromKeyboard = false;
            if (mevent.Button == MouseButtons.Left) { _pressed = true; Invalidate(); }
            base.OnMouseDown(mevent);
        }
        protected override void OnMouseUp(MouseEventArgs mevent) { if (_pressed) { _pressed = false; Invalidate(); } base.OnMouseUp(mevent); }
        protected override void OnEnabledChanged(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e)
        {
            _focusFromKeyboard = base.ShowFocusCues;
            Invalidate();
            base.OnGotFocus(e);
        }
        protected override void OnLostFocus(EventArgs e)
        {
            _focusFromKeyboard = false;
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.None;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            if (HeaderGlowHeight > 0 && Parent != null)
            {
                UiTheme.DrawHeaderGlowAt(g, Parent.ClientSize.Width, HeaderGlowHeight, Left, Top);
            }
            else
            {
                Color parentBg = UiTheme.GetSurfaceBg(this, UiTheme.BgCard);
                g.Clear(parentBg);
            }

            g.SmoothingMode = SmoothingMode.AntiAlias;

            bool isDangerAccent = _accent == UiTheme.AccentRed;
            Color fill;
            Color borderCol = Color.Empty;

            if (!Enabled)
            {
                if (_active)
                {
                    fill = UiTheme.Mix(UiTheme.BgDisabledPill, _accent, 0.12f);
                    borderCol = UiTheme.Mix(UiTheme.BorderDisabled, _accent, 0.25f);
                }
                else
                {
                    fill = UiTheme.BgDisabledPill;
                    borderCol = UiTheme.BorderDisabled;
                }
            }
            else if (_primary)
            {
                float mixAmt = _pressed ? 0.22f : (_hover ? 0.48f : 0.36f);
                fill = UiTheme.Mix(UiTheme.BgPillActive, _accent, mixAmt);
                borderCol = UiTheme.Mix(_accent, Color.White, _hover ? 0.18f : 0.05f);
            }
            else if (_active)
            {
                if (isDangerAccent)
                {
                    fill = _hover ? UiTheme.Mix(UiTheme.BgPillActive, _accent, 0.34f) : UiTheme.Mix(UiTheme.BgPillActive, _accent, 0.25f);
                }
                else
                {
                    fill = _hover ? UiTheme.Mix(UiTheme.BgPillActive, _accent, 0.22f) : UiTheme.Mix(UiTheme.BgPillActive, _accent, 0.15f);
                }
                borderCol = UiTheme.Mix(_accent, fill, 0.42f);
            }
            else
            {
                fill = _pressed ? UiTheme.BgPillActive : (_hover ? HoverFill : InactiveFill);
                if (_hover && fill != Color.Transparent)
                    borderCol = UiTheme.BorderSubtle;
            }

            if (_focusFromKeyboard && Focused && Enabled)
            {
                borderCol = UiTheme.AccentBlue;
            }

            var rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1f), Math.Max(1f, Height - 1f));
            if (fill != Color.Transparent)
            {
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (GraphicsPath path = UiTheme.CreateRoundedRectF(rect, CornerRadius))
                using (var br = new SolidBrush(fill))
                {
                    g.FillPath(br, path);
                    if (borderCol != Color.Empty)
                    {
                        using (var pen = new Pen(borderCol, (_focusFromKeyboard && Focused) ? 1.4f : 1f))
                        {
                            g.DrawPath(pen, path);
                        }
                    }
                }
                g.PixelOffsetMode = PixelOffsetMode.Default;
            }

            Color txtCol = !Enabled
                ? (_active ? UiTheme.TextMuted : UiTheme.TextDim)
                : ((_active || _primary || _hover || ForeColor == UiTheme.TextPrimary) ? UiTheme.TextPrimary : UiTheme.TextMuted);

            if (Text == "✕")
            {
                float arm = Math.Max(4f, Math.Min(Width, Height) * 0.19f);
                float cx = Width / 2f;
                float cy = Height / 2f;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (var xpen = new Pen(txtCol, Math.Max(1.4f, arm * 0.28f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(xpen, cx - arm, cy - arm, cx + arm, cy + arm);
                    g.DrawLine(xpen, cx + arm, cy - arm, cx - arm, cy + arm);
                }
                g.PixelOffsetMode = PixelOffsetMode.Default;
                return;
            }

            // Always keep textRect horizontally inset from x=0 so GDI DrawTextEx never touches the outer AA boundary
            int insetX = Math.Max(6, CornerRadius / 2 + 1);
            Rectangle textRect = new Rectangle(insetX, 0, Math.Max(1, Width - insetX * 2), Height);

            if (ShowSettingsGearIcon)
            {
                int iconSz = Math.Max(10, (int)Math.Round(Height * 0.46f));
                Size txtSz = TextRenderer.MeasureText(g, Text ?? "", Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                int gap = Math.Max(4, iconSz / 3);
                int totalW = iconSz + gap + txtSz.Width;
                int startX = Math.Max(insetX, (Width - totalW) / 2);
                int iconY = (Height - iconSz) / 2;
                DrawGearIcon(g, startX, iconY, iconSz, txtCol);
                textRect = new Rectangle(startX + iconSz + gap, 0, Math.Max(1, Width - (startX + iconSz + gap) - insetX), Height);
                TextRenderer.DrawText(
                    g,
                    Text ?? "",
                    Font,
                    textRect,
                    txtCol,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                return;
            }

            if (_active && ShowActiveDot && Enabled && Width >= 56)
            {
                int dotSz = Math.Max(5, Height / 5);
                int dotX = Math.Max(8, dotSz + 3);
                int dotY = (Height - dotSz) / 2;
                using (var dbr = new SolidBrush(_accent))
                {
                    g.FillEllipse(dbr, dotX, dotY, dotSz, dotSz);
                }
                int leftText = dotX + dotSz + 4;
                textRect = new Rectangle(leftText, 0, Math.Max(1, Width - leftText - insetX), Height);
            }

            TextRenderer.DrawText(
                g,
                Text ?? "",
                Font,
                textRect,
                txtCol,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private static void DrawGearIcon(Graphics g, int x, int y, int sz, Color col)
        {
            float cx = x + sz / 2f;
            float cy = y + sz / 2f;
            float outerR = sz * 0.45f;
            float innerR = sz * 0.28f;
            using (var pen = new Pen(col, Math.Max(1.3f, sz * 0.14f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                for (int i = 0; i < 6; i++)
                {
                    double ang = i * Math.PI / 3.0;
                    float cos = (float)Math.Cos(ang);
                    float sin = (float)Math.Sin(ang);
                    g.DrawLine(pen, cx + cos * innerR, cy + sin * innerR, cx + cos * outerR, cy + sin * outerR);
                }
                g.DrawEllipse(pen, cx - innerR * 0.85f, cy - innerR * 0.85f, innerR * 1.7f, innerR * 1.7f);
            }
        }
    }

    /// <summary>
    /// Custom dark-themed rounded checkbox replacing legacy Win32 CheckBox
    /// (zero white box glare, readable disabled labels, crisp vector checkmark).
    /// </summary>
    internal sealed class DarkCheckBox : Control
    {
        private bool _checked;
        private bool _hover;
        private bool _pressed;
        private bool _autoSize = true;
        private bool _focusFromKeyboard;
        private Color _accent = UiTheme.AccentBlue;

        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked != value)
                {
                    _checked = value;
                    Invalidate();
                    if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
                }
            }
        }

        public Color AccentColor
        {
            get { return _accent; }
            set { if (_accent != value) { _accent = value; Invalidate(); } }
        }

        public bool UseMnemonic { get; set; }

        public override bool AutoSize
        {
            get { return _autoSize; }
            set { _autoSize = value; if (value) UpdatePreferredBounds(); }
        }

        public DarkCheckBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            ForeColor = UiTheme.TextPrimary;
            BackColor = UiTheme.BgCard;
            Cursor = Cursors.Hand;
            TabStop = true;
            Size = new Size(120, 20);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); if (_autoSize) UpdatePreferredBounds(); Invalidate(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); if (_autoSize) UpdatePreferredBounds(); Invalidate(); }
        protected override void OnCreateControl() { base.OnCreateControl(); if (_autoSize) UpdatePreferredBounds(); }

        public override Size GetPreferredSize(Size proposedSize)
        {
            int boxSz = GetBoxSize();
            int gap = Math.Max(7, boxSz / 2);
            Size textSz = TextRenderer.MeasureText(Text ?? "", Font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int w = 2 + boxSz + (string.IsNullOrEmpty(Text) ? 2 : gap + textSz.Width + 6);
            int h = Math.Max(boxSz + 4, textSz.Height + 4);
            return new Size(w, h);
        }

        private void UpdatePreferredBounds()
        {
            if (!_autoSize) return;
            Size pref = GetPreferredSize(Size.Empty);
            if (Size != pref) Size = pref;
        }

        private int GetBoxSize()
        {
            return Math.Max(14, (int)Math.Round(Font.Height * 0.90f));
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            _focusFromKeyboard = false;
            if (Enabled && e.Button == MouseButtons.Left)
            {
                _pressed = true;
                Focus();
                Invalidate();
            }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_pressed)
            {
                _pressed = false;
                if (Enabled && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location))
                {
                    Checked = !Checked;
                }
                Invalidate();
            }
            base.OnMouseUp(e);
        }
        protected override void OnGotFocus(EventArgs e) { _focusFromKeyboard = base.ShowFocusCues; Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { _focusFromKeyboard = false; Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnEnabledChanged(e); }

        protected override bool IsInputKey(Keys keyData)
        {
            if ((keyData & Keys.KeyCode) == Keys.Space || (keyData & Keys.KeyCode) == Keys.Enter) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled) return;
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                Checked = !Checked;
                e.Handled = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color surface = UiTheme.GetSurfaceBg(this, BackColor);
            g.Clear(surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            int boxSz = GetBoxSize();
            float bx = 1.5f;
            float by = (Height - boxSz) / 2f;
            var boxRect = new RectangleF(bx, by, boxSz, boxSz);

            Color boxFill;
            Color boxBorder;
            if (!Enabled)
            {
                boxFill = _checked ? UiTheme.Mix(surface, _accent, 0.28f) : Color.FromArgb(26, 26, 30);
                boxBorder = Color.FromArgb(52, 52, 60);
            }
            else if (_checked)
            {
                boxFill = _pressed ? UiTheme.Mix(_accent, Color.Black, 0.15f) : (_hover ? UiTheme.Mix(_accent, Color.White, 0.14f) : _accent);
                boxBorder = boxFill;
            }
            else
            {
                boxFill = _pressed ? UiTheme.BgButtonHover : UiTheme.BgInset;
                boxBorder = _hover ? UiTheme.TextMuted : Color.FromArgb(62, 62, 72);
            }

            if (_focusFromKeyboard && Focused && Enabled)
            {
                var focusRect = new RectangleF(bx - 1.5f, by - 1.5f, boxSz + 3f, boxSz + 3f);
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (GraphicsPath fpath = UiTheme.CreateRoundedRectF(focusRect, 5f))
                using (var fpen = new Pen(UiTheme.Mix(UiTheme.AccentBlue, surface, 0.25f), 1.4f))
                {
                    g.DrawPath(fpen, fpath);
                }
            }

            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (GraphicsPath path = UiTheme.CreateRoundedRectF(boxRect, 4f))
            using (var fillBr = new SolidBrush(boxFill))
            using (var borderPen = new Pen(boxBorder, 1.2f))
            {
                g.FillPath(fillBr, path);
                g.DrawPath(borderPen, path);
            }

            if (_checked)
            {
                Color checkCol = Enabled ? Color.White : UiTheme.TextMuted;
                float stroke = Math.Max(1.8f, boxSz * 0.14f);
                using (var cpen = new Pen(checkCol, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    PointF p1 = new PointF(bx + boxSz * 0.24f, by + boxSz * 0.53f);
                    PointF p2 = new PointF(bx + boxSz * 0.43f, by + boxSz * 0.72f);
                    PointF p3 = new PointF(bx + boxSz * 0.77f, by + boxSz * 0.30f);
                    g.DrawLines(cpen, new[] { p1, p2, p3 });
                }
            }
            g.PixelOffsetMode = PixelOffsetMode.Default;

            if (!string.IsNullOrEmpty(Text))
            {
                int gap = Math.Max(7, boxSz / 2);
                int textX = (int)Math.Ceiling(bx + boxSz) + gap;
                Rectangle textRect = new Rectangle(textX, 0, Math.Max(1, Width - textX), Height);
                Color textCol = !Enabled
                    ? UiTheme.TextDisabledLbl
                    : ((ForeColor == Color.Empty || ForeColor == Color.Black) ? UiTheme.TextPrimary : ForeColor);
                TextRenderer.DrawText(
                    g,
                    Text,
                    Font,
                    textRect,
                    textCol,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
    }

    /// <summary>
    /// Dark rounded numeric input with vector up/down steppers, wheel/key stepping,
    /// and click-to-type inline editing (replaces glaring white Win32 NumericUpDown).
    /// </summary>
    internal sealed class DarkNumericBox : Control
    {
        private decimal _min = 0;
        private decimal _max = 100;
        private decimal _inc = 1;
        private decimal _value = 0;
        private int _hoverZone; // 0=none, 1=body, 2=up, 3=down
        private int _pressZone; // 0=none, 2=up, 3=down
        private bool _focusFromKeyboard;
        private TextBox _editor;
        private readonly Timer _repeatTimer;
        private int _repeatTicks;

        public event EventHandler ValueChanged;

        public decimal Minimum
        {
            get { return _min; }
            set { _min = value; if (_max < _min) _max = _min; Value = _value; }
        }

        public decimal Maximum
        {
            get { return _max; }
            set { _max = value; if (_min > _max) _min = _max; Value = _value; }
        }

        public decimal Increment
        {
            get { return _inc; }
            set { _inc = value > 0 ? value : 1; }
        }

        public decimal Value
        {
            get { return _value; }
            set
            {
                decimal clamped = Math.Max(_min, Math.Min(_max, value));
                if (_value != clamped)
                {
                    _value = clamped;
                    Invalidate();
                    if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                }
                else
                {
                    Invalidate();
                }
            }
        }

        public BorderStyle BorderStyle { get; set; }
        public HorizontalAlignment TextAlign { get; set; }

        public DarkNumericBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = UiTheme.BgInset;
            ForeColor = UiTheme.TextPrimary;
            Cursor = Cursors.Hand;
            TabStop = true;
            TextAlign = HorizontalAlignment.Center;
            _repeatTimer = new Timer { Interval = 65 };
            _repeatTimer.Tick += delegate
            {
                _repeatTicks++;
                if (_repeatTicks >= 5 && Enabled)
                {
                    if (_pressZone == 2) StepBy(_inc);
                    else if (_pressZone == 3) StepBy(-_inc);
                }
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _repeatTimer.Stop();
                _repeatTimer.Dispose();
                if (_editor != null) { _editor.Dispose(); _editor = null; }
            }
            base.Dispose(disposing);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        private int StepperWidth()
        {
            return Math.Max(15, Math.Min(22, (int)Math.Round(Height * 0.72f)));
        }

        private int HitZone(Point pt)
        {
            if (!Enabled || !ClientRectangle.Contains(pt)) return 0;
            int sw = StepperWidth();
            if (pt.X >= Width - sw)
                return pt.Y < Height / 2 ? 2 : 3;
            return 1;
        }

        private void StepBy(decimal delta)
        {
            Value = _value + delta;
        }

        private void BeginInlineEdit()
        {
            if (!Enabled || _editor != null) return;
            int sw = StepperWidth();
            _editor = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = UiTheme.BgInset,
                ForeColor = UiTheme.TextPrimary,
                Font = Font,
                TextAlign = HorizontalAlignment.Center,
                Text = ((int)Math.Round(_value)).ToString(System.Globalization.CultureInfo.InvariantCulture)
            };
            int txH = Math.Min(Height - 4, _editor.PreferredHeight);
            _editor.Bounds = new Rectangle(4, Math.Max(2, (Height - txH) / 2), Math.Max(16, Width - sw - 6), txH);
            _editor.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    CommitInlineEdit(true);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    CommitInlineEdit(false);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };
            _editor.LostFocus += delegate { CommitInlineEdit(true); };
            Controls.Add(_editor);
            _editor.Focus();
            _editor.SelectAll();
            Invalidate();
        }

        private void CommitInlineEdit(bool apply)
        {
            if (_editor == null) return;
            TextBox ed = _editor;
            _editor = null;
            if (apply)
            {
                decimal parsed;
                if (decimal.TryParse(ed.Text.Trim(), System.Globalization.NumberStyles.Integer | System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out parsed))
                {
                    Value = parsed;
                }
            }
            Controls.Remove(ed);
            ed.Dispose();
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int z = HitZone(e.Location);
            if (z != _hoverZone)
            {
                _hoverZone = z;
                Cursor = (z == 1) ? Cursors.IBeam : Cursors.Hand;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hoverZone != 0) { _hoverZone = 0; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            _focusFromKeyboard = false;
            if (!Enabled || e.Button != MouseButtons.Left) { base.OnMouseDown(e); return; }
            Focus();
            int z = HitZone(e.Location);
            if (z == 2 || z == 3)
            {
                _pressZone = z;
                _repeatTicks = 0;
                StepBy(z == 2 ? _inc : -_inc);
                _repeatTimer.Start();
                Capture = true;
                Invalidate();
            }
            else if (z == 1)
            {
                BeginInlineEdit();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_pressZone != 0)
            {
                _pressZone = 0;
                _repeatTimer.Stop();
                Capture = false;
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!Enabled || e.Delta == 0) return;
            StepBy(e.Delta > 0 ? _inc : -_inc);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Up:
                case Keys.Down:
                case Keys.PageUp:
                case Keys.PageDown:
                case Keys.Enter:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled) return;
            if (e.KeyCode == Keys.Up) { StepBy(_inc); e.Handled = true; }
            else if (e.KeyCode == Keys.Down) { StepBy(-_inc); e.Handled = true; }
            else if (e.KeyCode == Keys.PageUp) { StepBy(_inc * 5); e.Handled = true; }
            else if (e.KeyCode == Keys.PageDown) { StepBy(-_inc * 5); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.F2) { BeginInlineEdit(); e.Handled = true; }
        }

        protected override void OnGotFocus(EventArgs e) { _focusFromKeyboard = base.ShowFocusCues; Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { _focusFromKeyboard = false; Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { _hoverZone = 0; _pressZone = 0; _repeatTimer.Stop(); Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color surface = UiTheme.GetSurfaceBg(this, UiTheme.BgCard);
            g.Clear(surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color fill = Enabled ? UiTheme.BgInset : UiTheme.BgDisabledPill;
            Color border = !Enabled
                ? UiTheme.BorderDisabled
                : ((_editor != null || (_focusFromKeyboard && Focused)) ? UiTheme.AccentBlue : (_hoverZone != 0 ? Color.FromArgb(66, 66, 76) : UiTheme.BorderSubtle));

            var rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1f), Math.Max(1f, Height - 1f));
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (GraphicsPath path = UiTheme.CreateRoundedRectF(rect, 7f))
            using (var fbr = new SolidBrush(fill))
            {
                g.FillPath(fbr, path);

                int sw = StepperWidth();
                int divX = Width - sw;
                int midY = Height / 2;

                if (Enabled && (_hoverZone == 2 || _pressZone == 2))
                {
                    g.SetClip(path);
                    using (var hbr = new SolidBrush(_pressZone == 2 ? UiTheme.BgPillActive : UiTheme.BgButtonHover))
                        g.FillRectangle(hbr, divX, 0, sw, midY);
                    g.ResetClip();
                }
                else if (Enabled && (_hoverZone == 3 || _pressZone == 3))
                {
                    g.SetClip(path);
                    using (var hbr = new SolidBrush(_pressZone == 3 ? UiTheme.BgPillActive : UiTheme.BgButtonHover))
                        g.FillRectangle(hbr, divX, midY, sw, Height - midY);
                    g.ResetClip();
                }

                using (var bpen = new Pen(border, 1f))
                {
                    g.DrawPath(bpen, path);
                }

                using (var divPen = new Pen(Enabled ? Color.FromArgb(44, 44, 52) : Color.FromArgb(34, 34, 40), 1f))
                {
                    g.DrawLine(divPen, divX, 2f, divX, Height - 2f);
                    g.DrawLine(divPen, divX + 1f, midY, Width - 2f, midY);
                }

                // Draw crisp up/down chevrons inside stepper column
                float cx = divX + (sw - 1) / 2f;
                float chevW = Math.Max(2.8f, sw * 0.19f);
                float chevH = Math.Max(1.8f, Height * 0.08f);
                Color upCol = !Enabled ? UiTheme.TextDim : ((_hoverZone == 2 || _pressZone == 2) ? UiTheme.TextPrimary : UiTheme.TextMuted);
                Color dnCol = !Enabled ? UiTheme.TextDim : ((_hoverZone == 3 || _pressZone == 3) ? UiTheme.TextPrimary : UiTheme.TextMuted);

                float upCy = midY / 2f + 0.5f;
                using (var penUp = new Pen(upCol, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    g.DrawLines(penUp, new[]
                    {
                        new PointF(cx - chevW, upCy + chevH * 0.5f),
                        new PointF(cx, upCy - chevH * 0.6f),
                        new PointF(cx + chevW, upCy + chevH * 0.5f)
                    });
                }

                float dnCy = midY + (Height - midY) / 2f - 0.5f;
                using (var penDn = new Pen(dnCol, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    g.DrawLines(penDn, new[]
                    {
                        new PointF(cx - chevW, dnCy - chevH * 0.5f),
                        new PointF(cx, dnCy + chevH * 0.6f),
                        new PointF(cx + chevW, dnCy - chevH * 0.5f)
                    });
                }
            }
            g.PixelOffsetMode = PixelOffsetMode.Default;

            if (_editor == null)
            {
                int sw = StepperWidth();
                var textRect = new Rectangle(4, 0, Math.Max(8, Width - sw - 6), Height);
                string txt = ((int)Math.Round(_value)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                TextRenderer.DrawText(
                    g,
                    txt,
                    Font,
                    textRect,
                    Enabled ? UiTheme.TextPrimary : UiTheme.TextDim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
    }

    /// <summary>
    /// Rounded color swatch pill with clean active ring (replaces sharp square Win32 buttons).
    /// </summary>
    internal sealed class ColorSwatchButton : Control
    {
        private Color _swatch = Color.White;
        private bool _selected;
        private bool _hover;

        public Color SwatchColor
        {
            get { return _swatch; }
            set { if (_swatch != value) { _swatch = value; Invalidate(); } }
        }

        public bool IsSelected
        {
            get { return _selected; }
            set { if (_selected != value) { _selected = value; Invalidate(); } }
        }

        public ColorSwatchButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { _hover = false; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color surface = UiTheme.GetSurfaceBg(this, UiTheme.BgCard);
            g.Clear(surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            Color col = Enabled ? _swatch : UiTheme.Mix(_swatch, surface, 0.65f);
            float inset = _selected ? 3f : 1.5f;
            var fillRect = new RectangleF(inset, inset, Math.Max(4f, Width - inset * 2f), Math.Max(4f, Height - inset * 2f));
            using (GraphicsPath fillPath = UiTheme.CreateRoundedRectF(fillRect, _selected ? 5f : 7f))
            using (var fbr = new SolidBrush(col))
            {
                g.FillPath(fbr, fillPath);
            }

            if (_selected)
            {
                var ringRect = new RectangleF(1f, 1f, Math.Max(6f, Width - 2f), Math.Max(6f, Height - 2f));
                using (GraphicsPath ringPath = UiTheme.CreateRoundedRectF(ringRect, 7f))
                using (var rpen = new Pen(Enabled ? UiTheme.TextPrimary : UiTheme.TextDim, 1.8f))
                {
                    g.DrawPath(rpen, ringPath);
                }
            }
            else if (_hover && Enabled)
            {
                var ringRect = new RectangleF(0.75f, 0.75f, Math.Max(6f, Width - 1.5f), Math.Max(6f, Height - 1.5f));
                using (GraphicsPath ringPath = UiTheme.CreateRoundedRectF(ringRect, 7f))
                using (var rpen = new Pen(UiTheme.TextMuted, 1.2f))
                {
                    g.DrawPath(rpen, ringPath);
                }
            }
            else
            {
                using (GraphicsPath borderPath = UiTheme.CreateRoundedRectF(fillRect, 7f))
                using (var bpen = new Pen(Color.FromArgb(40, 255, 255, 255), 1f))
                {
                    g.DrawPath(bpen, borderPath);
                }
            }
            g.PixelOffsetMode = PixelOffsetMode.Default;
        }
    }

    /// <summary>
    /// Compact dual CPU/GPU live telemetry bar with segmented duty meter.
    /// Only repaints when values actually change.
    /// </summary>
    internal sealed class LiveTelemetryCard : Control
    {
        private int? _cpuTemp;
        private int? _gpuTemp;
        private int _cpuRpm;
        private int _gpuRpm;
        private int _dutyPct;
        private bool _singleFan;
        private string _batteryLine = "Battery --%  •  -- W  •  Health --%";

        public LiveTelemetryCard()
        {
            BackColor = UiTheme.BgWindow;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        public void UpdateReadings(int? cpuTemp, int? gpuTemp, int cpuRpm, int gpuRpm, int dutyPct, string batteryLine, bool singleFan = false)
        {
            string b = batteryLine ?? "";
            if (_cpuTemp == cpuTemp && _gpuTemp == gpuTemp && _cpuRpm == cpuRpm &&
                _gpuRpm == gpuRpm && _dutyPct == dutyPct && _batteryLine == b && _singleFan == singleFan)
            {
                return;
            }
            _cpuTemp = cpuTemp;
            _gpuTemp = gpuTemp;
            _cpuRpm = cpuRpm;
            _gpuRpm = gpuRpm;
            _dutyPct = dutyPct;
            _singleFan = singleFan;
            _batteryLine = b;
            Invalidate();
        }

        private static Color TempColor(int? t)
        {
            if (!t.HasValue) return UiTheme.TextDim;
            if (t.Value >= 90) return UiTheme.AccentRed;
            if (t.Value >= 78) return UiTheme.AccentAmber;
            return UiTheme.AccentGreen;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(UiTheme.BgWindow);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var cardRect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1f), Math.Max(1f, Height - 1f));
            using (GraphicsPath path = UiTheme.CreateRoundedRectF(cardRect, 12f))
            using (var fill = new SolidBrush(UiTheme.BgCard))
            {
                g.FillPath(fill, path);
            }
            g.PixelOffsetMode = PixelOffsetMode.Default;

            int padX = Math.Max(10, Height / 7);
            int rowH = Math.Max(18, (Height - padX * 2 - 4) / 3);
            int totalH = rowH * 3 + 6;
            int y1 = Math.Max(4, (Height - totalH) / 2);
            int y2 = y1 + rowH + 2;
            int y3 = y2 + rowH + 4;

            DrawSensorRow(g, padX, y1, Width - padX * 2, rowH, "CPU", _cpuTemp, _cpuRpm, _dutyPct, TempColor(_cpuTemp), true);
            DrawSensorRow(g, padX, y2, Width - padX * 2, rowH, "GPU", _gpuTemp, _gpuRpm, _dutyPct, _gpuTemp.HasValue ? UiTheme.AccentBlue : UiTheme.TextDim, !_singleFan);

            var batRect = new Rectangle(padX, y3, Width - padX * 2, rowH);
            TextRenderer.DrawText(g, _batteryLine, UiFonts.Regular80, batRect, UiTheme.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private static void DrawSensorRow(Graphics g, int x, int y, int w, int h, string name, int? temp, int rpm, int dutyPct, Color accent, bool showFanMeter)
        {
            int dotSz = Math.Max(6, h / 3);
            using (var dbr = new SolidBrush(accent))
            {
                g.FillEllipse(dbr, x, y + (h - dotSz) / 2, dotSz, dotSz);
            }

            int labelX = x + dotSz + 7;
            int labelW = Math.Max(34, h * 2);
            TextRenderer.DrawText(g, name, UiFonts.Semibold85, new Rectangle(labelX, y, labelW, h), UiTheme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            string tempStr = temp.HasValue ? (temp.Value + "°C") : "Sleep";
            int tempX = labelX + labelW;
            int tempW = Math.Max(48, h * 3);
            TextRenderer.DrawText(g, tempStr, UiFonts.Semibold88, new Rectangle(tempX, y, tempW, h), temp.HasValue ? accent : UiTheme.TextDim,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            if (!showFanMeter)
            {
                string note = temp.HasValue ? "Single-fan cooling" : "dGPU sleeping";
                TextRenderer.DrawText(g, note, UiFonts.Regular80, new Rectangle(tempX + tempW, y, Math.Max(10, x + w - (tempX + tempW)), h), UiTheme.TextDim,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }

            int segCount = 10;
            int segW = Math.Max(3, h / 5);
            int segGap = 2;
            int barW = segCount * segW + (segCount - 1) * segGap;
            int rpmW = Math.Max(78, h * 4 + 10);
            int rpmX = x + w - rpmW;
            int barX = rpmX - barW - 10;
            int barH = Math.Max(8, h - 8);
            int barY = y + (h - barH) / 2;

            int activeSegs = 0;
            if (rpm > 0)
            {
                int pct = dutyPct > 0 ? Math.Min(100, dutyPct) : Math.Min(100, (int)Math.Round(rpm / 54.0));
                activeSegs = Math.Max(1, (int)Math.Round(pct / 10.0));
            }

            for (int i = 0; i < segCount; i++)
            {
                Color c = i < activeSegs ? accent : UiTheme.BgInset;
                using (var sbr = new SolidBrush(c))
                {
                    g.FillRectangle(sbr, barX + i * (segW + segGap), barY, segW, barH);
                }
            }

            string rpmStr = rpm > 0 ? (rpm + " rpm") : "0 rpm";
            TextRenderer.DrawText(g, rpmStr, UiFonts.Regular83, new Rectangle(rpmX, y, rpmW, h), UiTheme.TextMuted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>
    /// Unified segmented pill track (dark pill container with elevated active segment).
    /// </summary>
    internal sealed class SegmentedPillTrack : Control
    {
        private readonly string[] _items;
        private Color[] _accents;
        private int _selectedIndex = -1;
        private int _hoverIndex = -1;
        private bool _focusFromKeyboard;

        public event Action<int> SegmentClicked;

        public void SetSegmentAccents(params Color[] accents)
        {
            _accents = accents;
            Invalidate();
        }

        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set { if (_selectedIndex != value) { _selectedIndex = value; Invalidate(); } }
        }

        public SegmentedPillTrack(params string[] items)
        {
            _items = items ?? new string[0];
            BackColor = UiTheme.BgCard;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            TabStop = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        private int HitTest(int x)
        {
            if (_items.Length == 0 || Width <= 0) return -1;
            int pad = 3;
            int innerW = Math.Max(1, Width - pad * 2);
            int idx = (x - pad) * _items.Length / innerW;
            if (idx < 0) idx = 0;
            if (idx >= _items.Length) idx = _items.Length - 1;
            return idx;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = Enabled ? HitTest(e.X) : -1;
            if (h != _hoverIndex) { _hoverIndex = h; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hoverIndex != -1) { _hoverIndex = -1; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            _focusFromKeyboard = false;
            if (Enabled && e.Button == MouseButtons.Left)
            {
                int idx = HitTest(e.X);
                if (idx >= 0 && SegmentClicked != null) SegmentClicked(idx);
            }
            base.OnMouseDown(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if ((keyData & Keys.KeyCode) == Keys.Left || (keyData & Keys.KeyCode) == Keys.Right) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled || _items.Length == 0) return;
            if (e.KeyCode == Keys.Left)
            {
                int next = _selectedIndex <= 0 ? 0 : _selectedIndex - 1;
                if (SegmentClicked != null) SegmentClicked(next);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Right)
            {
                int next = _selectedIndex < 0 ? 0 : Math.Min(_items.Length - 1, _selectedIndex + 1);
                if (SegmentClicked != null) SegmentClicked(next);
                e.Handled = true;
            }
        }

        protected override void OnGotFocus(EventArgs e) { _focusFromKeyboard = base.ShowFocusCues; Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { _focusFromKeyboard = false; Invalidate(); base.OnLostFocus(e); }

        protected override void OnEnabledChanged(EventArgs e)
        {
            _hoverIndex = -1;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color parentBg = UiTheme.GetSurfaceBg(this, UiTheme.BgCard);
            g.Clear(parentBg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var trackRect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1f), Math.Max(1f, Height - 1f));
            float trackRadius = Math.Max(7f, Height / 2f - 1f);
            using (GraphicsPath tpath = UiTheme.CreateRoundedRectF(trackRect, trackRadius))
            using (var tbr = new SolidBrush(Color.FromArgb(16, 16, 19)))
            {
                g.FillPath(tbr, tpath);
                if (_focusFromKeyboard && Focused && Enabled)
                {
                    using (var fpen = new Pen(UiTheme.AccentBlue, 1.3f))
                        g.DrawPath(fpen, tpath);
                }
            }

            if (_items.Length == 0)
            {
                g.PixelOffsetMode = PixelOffsetMode.Default;
                return;
            }

            int pad = 3;
            float segW = (Width - pad * 2) / (float)_items.Length;
            float pillH = Math.Max(8f, Height - pad * 2);
            float pillRadius = Math.Max(5f, pillH / 2f - 0.5f);

            for (int i = 0; i < _items.Length; i++)
            {
                float sx = pad + i * segW;
                float sw = pad + (i + 1) * segW - sx;
                var segRect = new RectangleF(sx + 0.5f, pad + 0.5f, Math.Max(4f, sw - 1f), pillH - 1f);
                bool active = (i == _selectedIndex);
                bool hover = (i == _hoverIndex && Enabled);

                if (active || hover)
                {
                    Color accent = (_accents != null && i < _accents.Length) ? _accents[i] : Color.Empty;
                    Color fill;
                    if (!Enabled)
                    {
                        fill = accent != Color.Empty
                            ? UiTheme.Mix(UiTheme.BgDisabledPill, accent, 0.10f)
                            : UiTheme.BgDisabledPill;
                    }
                    else if (active)
                    {
                        fill = accent != Color.Empty
                            ? UiTheme.Mix(Color.FromArgb(44, 44, 50), accent, 0.16f)
                            : Color.FromArgb(46, 46, 53);
                    }
                    else
                    {
                        fill = Color.FromArgb(30, 30, 35);
                    }

                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    using (GraphicsPath spath = UiTheme.CreateRoundedRectF(segRect, pillRadius))
                    using (var sbr = new SolidBrush(fill))
                    {
                        g.FillPath(sbr, spath);
                        if (active && accent != Color.Empty)
                        {
                            Color borderCol = Enabled
                                ? UiTheme.Mix(accent, fill, 0.40f)
                                : UiTheme.Mix(UiTheme.BorderDisabled, accent, 0.25f);
                            using (var apen = new Pen(borderCol, 1f))
                            {
                                g.DrawPath(apen, spath);
                            }
                        }
                    }
                }

                g.PixelOffsetMode = PixelOffsetMode.Default;
                Color txt = !Enabled
                    ? (active ? UiTheme.TextMuted : UiTheme.TextDim)
                    : (active || hover ? UiTheme.TextPrimary : UiTheme.TextMuted);
                Font f = active ? UiFonts.Semibold85 : UiFonts.Regular83;
                var textBounds = new Rectangle((int)Math.Round(sx + 4), pad, Math.Max(4, (int)Math.Round(sw - 8)), (int)pillH);
                TextRenderer.DrawText(g, _items[i], f, textBounds, txt,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }

    /// <summary>
    /// Interactive 7-point draggable fan curve graph with DPI/text-scale-aware plot margins.
    /// </summary>
    internal sealed class FanCurveGraph : Control
    {
        private readonly int[] _speeds = new int[7];
        private readonly int[] _floors = new int[7];
        private readonly string[] _labels = new string[7];
        private int _maxPct = 150;
        private int _dragIndex = -1;
        private int _hoverIndex = -1;
        private float _scale = 1.0f;

        public event Action<int, int> PointChanged;

        public float UiScale
        {
            get { return _scale; }
            set { _scale = Math.Max(1.0f, value); Invalidate(); }
        }

        public FanCurveGraph()
        {
            BackColor = UiTheme.BgCard;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
        }

        public void SetData(int[] speeds, int[] floors, string[] labels, int maxPct)
        {
            _maxPct = Math.Max(100, maxPct);
            for (int i = 0; i < 7; i++)
            {
                _speeds[i] = speeds != null && i < speeds.Length ? speeds[i] : 0;
                _floors[i] = floors != null && i < floors.Length ? floors[i] : 0;
                _labels[i] = labels != null && i < labels.Length ? labels[i] : ("P" + i);
            }
            Invalidate();
        }

        public void SetPointSpeed(int index, int pct)
        {
            if (index < 0 || index >= 7) return;
            _speeds[index] = Math.Max(_floors[index], Math.Min(_maxPct, pct));
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        private int S(int px) { return (int)Math.Round(px * _scale); }

        private Rectangle PlotRect()
        {
            int padL = S(22), padR = S(22), padT = S(20), padB = S(24);
            return new Rectangle(padL, padT, Math.Max(40, Width - padL - padR), Math.Max(30, Height - padT - padB));
        }

        private Point GetNodePos(int i, Rectangle plot)
        {
            int x = plot.Left + (int)Math.Round(i * (plot.Width / 6.0));
            float t = _speeds[i] / (float)_maxPct;
            int y = plot.Bottom - (int)Math.Round(t * plot.Height);
            return new Point(x, y);
        }

        private int HitNode(Point pt, Rectangle plot)
        {
            int best = -1;
            int hitR = S(18);
            int bestDist = hitR * hitR;
            for (int i = 0; i < 7; i++)
            {
                Point np = GetNodePos(i, plot);
                int dx = pt.X - np.X;
                int dy = pt.Y - np.Y;
                int d2 = dx * dx + dy * dy;
                if (d2 <= bestDist) { bestDist = d2; best = i; }
            }
            return best;
        }

        private void ApplyDragY(int y, Rectangle plot)
        {
            if (_dragIndex < 0 || _dragIndex >= 7) return;
            float t = (plot.Bottom - y) / (float)Math.Max(1, plot.Height);
            int raw = (int)Math.Round(t * _maxPct);
            int snapped = (int)Math.Round(raw / 5.0) * 5;
            int clamped = Math.Max(_floors[_dragIndex], Math.Min(_maxPct, snapped));
            if (_speeds[_dragIndex] != clamped)
            {
                _speeds[_dragIndex] = clamped;
                Invalidate();
                if (PointChanged != null) PointChanged(_dragIndex, clamped);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (Enabled && e.Button == MouseButtons.Left)
            {
                Rectangle plot = PlotRect();
                _dragIndex = HitNode(e.Location, plot);
                if (_dragIndex >= 0) { Capture = true; ApplyDragY(e.Y, plot); }
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Rectangle plot = PlotRect();
            if (_dragIndex >= 0)
            {
                ApplyDragY(e.Y, plot);
            }
            else
            {
                int h = Enabled ? HitNode(e.Location, plot) : -1;
                if (h != _hoverIndex) { _hoverIndex = h; Invalidate(); }
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragIndex >= 0) { _dragIndex = -1; Capture = false; Invalidate(); }
            base.OnMouseUp(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hoverIndex != -1) { _hoverIndex = -1; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color surface = UiTheme.GetSurfaceBg(this, UiTheme.BgCard);
            g.Clear(surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Rectangle plot = PlotRect();
            using (var gridPen = new Pen(Color.FromArgb(34, 34, 42), 1f) { DashStyle = DashStyle.Dot })
            {
                for (int gIdx = 0; gIdx <= 3; gIdx++)
                {
                    int gy = plot.Top + (int)Math.Round(gIdx * (plot.Height / 3.0));
                    g.DrawLine(gridPen, plot.Left, gy, plot.Right, gy);
                }
            }

            var pts = new Point[7];
            for (int i = 0; i < 7; i++) pts[i] = GetNodePos(i, plot);

            Color lineCol = Enabled ? UiTheme.AccentGreen : UiTheme.Mix(UiTheme.AccentGreen, surface, 0.45f);
            using (var areaPath = new GraphicsPath())
            {
                areaPath.AddLine(pts[0].X, plot.Bottom, pts[0].X, pts[0].Y);
                for (int i = 0; i < 6; i++) areaPath.AddLine(pts[i], pts[i + 1]);
                areaPath.AddLine(pts[6].X, pts[6].Y, pts[6].X, plot.Bottom);
                areaPath.CloseFigure();
                int topAlpha = Enabled ? 55 : 28;
                using (var areaBr = new LinearGradientBrush(plot, Color.FromArgb(topAlpha, 61, 214, 140), Color.FromArgb(4, 61, 214, 140), LinearGradientMode.Vertical))
                {
                    g.FillPath(areaBr, areaPath);
                }
            }

            using (var linePen = new Pen(lineCol, 2f))
            {
                g.DrawLines(linePen, pts);
            }

            int lblW = S(40);
            int valH = S(16);
            int botH = S(18);

            for (int i = 0; i < 7; i++)
            {
                bool active = Enabled && (i == _dragIndex || i == _hoverIndex);
                Color nodeCol = active ? UiTheme.AccentAmber : lineCol;
                int r = active ? S(5) : S(4);
                using (var fillBr = new SolidBrush(surface))
                using (var ringPen = new Pen(nodeCol, 2f))
                {
                    g.FillEllipse(fillBr, pts[i].X - r, pts[i].Y - r, r * 2, r * 2);
                    g.DrawEllipse(ringPen, pts[i].X - r, pts[i].Y - r, r * 2, r * 2);
                }

                int valY = Math.Max(0, pts[i].Y - r - valH - 1);
                TextRenderer.DrawText(g, _speeds[i].ToString(), UiFonts.Regular80,
                    new Rectangle(pts[i].X - lblW / 2, valY, lblW, valH),
                    active ? UiTheme.TextPrimary : UiTheme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Bottom | TextFormatFlags.NoPrefix);

                TextRenderer.DrawText(g, _labels[i], UiFonts.Regular80,
                    new Rectangle(pts[i].X - lblW / 2, Math.Min(Height - botH, plot.Bottom + S(3)), lblW, botH),
                    UiTheme.TextDim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix);
            }
        }
    }
}
