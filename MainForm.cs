using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using MHelper.Hardware;

namespace MHelper
{
    internal static class UiDpi
    {
        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        public static float GetScale(Control ctrl)
        {
            float baseScale = 1.0f;
            try
            {
                uint dpi = GetDpiForSystem();
                if (dpi >= 96 && dpi <= 480) baseScale = dpi / 96f;
            }
            catch { }

            if (baseScale <= 1.0f && ctrl != null)
            {
                try
                {
                    using (Graphics g = ctrl.CreateGraphics())
                    {
                        if (g.DpiX >= 96f) baseScale = g.DpiX / 96f;
                    }
                }
                catch { }
            }

            return baseScale * UiFonts.TextScale;
        }
    }

    internal static class UiChrome
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        public static void ApplyRoundedDarkBorder(IntPtr hwnd, Color borderColor)
        {
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
                int cornerPref = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33, ref cornerPref, sizeof(int));
                int borderCol = ColorTranslator.ToWin32(borderColor);
                DwmSetWindowAttribute(hwnd, 34, ref borderCol, sizeof(int));
            }
            catch { }
        }

        public static void BeginDragWindow(Form form, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && form != null && form.IsHandleCreated)
            {
                ReleaseCapture();
                SendMessage(form.Handle, 0x00A1 /* WM_NCLBUTTONDOWN */, 0x02 /* HTCAPTION */, 0);
            }
        }
    }

    internal sealed class ModernDarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return UiTheme.BgCard; } }
        public override Color MenuBorder { get { return UiTheme.BorderSubtle; } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color MenuItemSelected { get { return UiTheme.BgButtonHover; } }
        public override Color SeparatorDark { get { return UiTheme.BorderSubtle; } }
        public override Color SeparatorLight { get { return UiTheme.BorderSubtle; } }
        public override Color ImageMarginGradientBegin { get { return UiTheme.BgCard; } }
        public override Color ImageMarginGradientMiddle { get { return UiTheme.BgCard; } }
        public override Color ImageMarginGradientEnd { get { return UiTheme.BgCard; } }
    }

    internal sealed class ModernDarkMenuRenderer : ToolStripProfessionalRenderer
    {
        private static readonly Color BgMenu = Color.FromArgb(24, 26, 31);
        private static readonly Color BorderMenu = Color.FromArgb(56, 62, 74);
        private static readonly Color HoverItem = Color.FromArgb(52, 58, 72);
        private static readonly Color HoverDanger = Color.FromArgb(135, 30, 56);
        private static readonly Color TextNormal = Color.FromArgb(242, 244, 248);
        private static readonly Color TextDanger = Color.FromArgb(255, 205, 214);
        private static readonly Color TextDisabled = Color.FromArgb(118, 126, 140);

        public ModernDarkMenuRenderer() : base(new ModernDarkColorTable())
        {
            RoundedEdges = false;
        }

        private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var bg = new SolidBrush(BgMenu))
            {
                e.Graphics.FillRectangle(bg, e.AffectedBounds);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var r = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
            using (var pen = new Pen(BorderMenu, 1f))
            {
                e.Graphics.DrawRectangle(pen, r);
            }
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item == null || !e.Item.Enabled) return;
            if (!e.Item.Selected && !e.Item.Pressed) return;

            int menuW = (e.ToolStrip != null) ? e.ToolStrip.ClientSize.Width : e.Item.Width;
            int padX = Math.Max(4, (int)Math.Round(4 * UiFonts.TextScale));
            var pill = new Rectangle(-e.Item.Bounds.X + padX, 1, Math.Max(8, menuW - padX * 2), Math.Max(8, e.Item.Height - 2));
            bool isDanger = "danger".Equals(e.Item.Tag as string, StringComparison.Ordinal);
            Color fill = isDanger ? HoverDanger : HoverItem;

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = CreateRoundedRect(pill, 5))
            using (var br = new SolidBrush(fill))
            {
                e.Graphics.FillPath(br, path);
            }
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int menuW = (e.ToolStrip != null) ? e.ToolStrip.ClientSize.Width : e.Item.Width;
            int padX = Math.Max(10, (int)Math.Round(10 * UiFonts.TextScale));
            int x1 = -e.Item.Bounds.X + padX;
            int x2 = -e.Item.Bounds.X + Math.Max(padX, menuW - padX);
            int y = e.Item.Height / 2;
            using (var pen = new Pen(BorderMenu, 1f))
            {
                e.Graphics.DrawLine(pen, x1, y, x2, y);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (e.Item == null) return;
            bool isDanger = "danger".Equals(e.Item.Tag as string, StringComparison.Ordinal);
            Color textCol = !e.Item.Enabled
                ? TextDisabled
                : (isDanger && (e.Item.Selected || e.Item.Pressed) ? TextDanger : TextNormal);
            int menuW = (e.ToolStrip != null) ? e.ToolStrip.ClientSize.Width : e.Item.Width;
            var rect = new Rectangle(-e.Item.Bounds.X, 0, Math.Max(1, menuW), e.Item.Height);
            TextRenderer.DrawText(
                e.Graphics,
                e.Text,
                e.TextFont,
                rect,
                textCol,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    internal sealed class ModernDarkMenuStrip : ContextMenuStrip
    {
        public ModernDarkMenuStrip()
        {
            ShowImageMargin = false;
            ShowCheckMargin = false;
            DropShadowEnabled = true;
            BackColor = Color.FromArgb(24, 26, 31);
            ForeColor = Color.FromArgb(242, 244, 248);
            Font = UiFonts.Regular86;
            int hPad = (int)Math.Round(4 * UiFonts.TextScale);
            int vPad = (int)Math.Round(6 * UiFonts.TextScale);
            Padding = new Padding(hPad, vPad, hPad, vPad);
            Renderer = new ModernDarkMenuRenderer();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiChrome.ApplyRoundedDarkBorder(Handle, Color.FromArgb(56, 62, 74));
        }
    }

    /// <summary>
    /// Pre-cached dual-scale (100% / 150%) shared fonts so toggling text size
    /// or opening/closing sub-forms creates zero per-open GDI font handles.
    /// </summary>
    internal static class UiFonts
    {
        private sealed class FontSet
        {
            public readonly Font Title;
            public readonly Font SubWindowTitle;
            public readonly Font MainBody;
            public readonly Font DialogBody;
            public readonly Font Semibold90;
            public readonly Font Semibold88;
            public readonly Font Semibold85;
            public readonly Font Semibold84;
            public readonly Font Semibold83;
            public readonly Font CardHeader;
            public readonly Font Regular86;
            public readonly Font Regular85;
            public readonly Font Regular83;
            public readonly Font Regular82;
            public readonly Font Regular80;

            public FontSet(float scale)
            {
                Title = new Font("Segoe UI Semibold", 13.5f * scale, FontStyle.Bold);
                SubWindowTitle = new Font("Segoe UI Semibold", 11.5f * scale, FontStyle.Bold);
                MainBody = new Font("Segoe UI", 9.5f * scale, FontStyle.Regular);
                DialogBody = new Font("Segoe UI", 9.0f * scale, FontStyle.Regular);
                Semibold90 = new Font("Segoe UI Semibold", 9.0f * scale, FontStyle.Regular);
                Semibold88 = new Font("Segoe UI Semibold", 8.8f * scale, FontStyle.Regular);
                Semibold85 = new Font("Segoe UI Semibold", 8.5f * scale, FontStyle.Regular);
                Semibold84 = new Font("Segoe UI Semibold", 8.4f * scale, FontStyle.Regular);
                Semibold83 = new Font("Segoe UI Semibold", 8.3f * scale, FontStyle.Regular);
                CardHeader = new Font("Segoe UI Semibold", 7.8f * scale, FontStyle.Bold);
                Regular86 = new Font("Segoe UI", 8.6f * scale, FontStyle.Regular);
                Regular85 = new Font("Segoe UI", 8.5f * scale, FontStyle.Regular);
                Regular83 = new Font("Segoe UI", 8.3f * scale, FontStyle.Regular);
                Regular82 = new Font("Segoe UI", 8.2f * scale, FontStyle.Regular);
                Regular80 = new Font("Segoe UI", 8.0f * scale, FontStyle.Regular);
            }
        }

        private static readonly FontSet NormalSet = new FontSet(1.0f);
        private static readonly FontSet LargeSet = new FontSet(1.5f);

        public static bool LargeText { get; private set; }
        public static float TextScale { get { return LargeText ? 1.5f : 1.0f; } }

        public static void SetLargeText(bool large)
        {
            LargeText = large;
        }

        private static FontSet Current { get { return LargeText ? LargeSet : NormalSet; } }

        public static Font Title { get { return Current.Title; } }
        public static Font SubWindowTitle { get { return Current.SubWindowTitle; } }
        public static Font MainBody { get { return Current.MainBody; } }
        public static Font DialogBody { get { return Current.DialogBody; } }
        public static Font Semibold90 { get { return Current.Semibold90; } }
        public static Font Semibold88 { get { return Current.Semibold88; } }
        public static Font Semibold85 { get { return Current.Semibold85; } }
        public static Font Semibold84 { get { return Current.Semibold84; } }
        public static Font Semibold83 { get { return Current.Semibold83; } }
        public static Font CardHeader { get { return Current.CardHeader; } }
        public static Font Regular86 { get { return Current.Regular86; } }
        public static Font Regular85 { get { return Current.Regular85; } }
        public static Font Regular83 { get { return Current.Regular83; } }
        public static Font Regular82 { get { return Current.Regular82; } }
        public static Font Regular80 { get { return Current.Regular80; } }
    }

    /// <summary>
    /// Minimal dark-themed slider replacing legacy white Win32 TrackBar.
    /// Supports click-to-seek, drag, mouse wheel, keyboard arrows, and step snapping.
    /// </summary>
    internal sealed class ModernSlider : Control
    {
        private static readonly Color TrackBg = UiTheme.BgWindow;
        private static readonly Color TrackBorder = UiTheme.BorderSubtle;
        private static readonly Color ThumbFill = UiTheme.TextPrimary;

        private int _min;
        private int _max = 100;
        private int _value = 50;
        private int _step = 1;
        private Color _accent = Color.FromArgb(59, 130, 246);
        private bool _hover;
        private bool _dragging;
        private bool _focusFromKeyboard;

        public event EventHandler ValueChanged;
        public event EventHandler ValueCommitted;

        public ModernSlider(int min, int max, int value, int step, Color accent)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            _min = min;
            _max = Math.Max(min + 1, max);
            _step = Math.Max(1, step);
            _accent = accent;
            _value = SnapAndClamp(value);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }
        protected override void OnGotFocus(EventArgs e) { _focusFromKeyboard = base.ShowFocusCues; Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { _focusFromKeyboard = false; Invalidate(); base.OnLostFocus(e); }

        public int Minimum { get { return _min; } }
        public int Maximum { get { return _max; } }
        public int Value
        {
            get { return _value; }
            set { SetInternal(value, true); }
        }
        public bool IsDragging { get { return _dragging; } }

        public void SetValueSilently(int value)
        {
            SetInternal(value, false);
        }

        public void SetAccentColor(Color c)
        {
            if (_accent != c)
            {
                _accent = c;
                Invalidate();
            }
        }

        private int SnapAndClamp(int raw)
        {
            int clamped = Math.Max(_min, Math.Min(_max, raw));
            if (_step > 1)
            {
                int offset = (int)Math.Round((clamped - _min) / (double)_step) * _step;
                clamped = Math.Max(_min, Math.Min(_max, _min + offset));
            }
            return clamped;
        }

        private void SetInternal(int nextRaw, bool raiseEvent)
        {
            int next = SnapAndClamp(nextRaw);
            if (next == _value) return;
            _value = next;
            Invalidate();
            if (raiseEvent && ValueChanged != null)
                ValueChanged(this, EventArgs.Empty);
        }

        private int ValueFromX(int x)
        {
            int pad = Math.Max(8, Height / 2);
            int usable = Math.Max(1, Width - pad * 2);
            double ratio = Math.Max(0.0, Math.Min(1.0, (x - pad) / (double)usable));
            int raw = (int)Math.Round(_min + ratio * (_max - _min));
            return SnapAndClamp(raw);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color surface = UiTheme.GetSurfaceBg(this, BackColor);
            g.Clear(surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int pad = Math.Max(8, Height / 2);
            int usable = Math.Max(1, Width - pad * 2);
            int trackH = Math.Max(6, Height / 4);
            float trackY = (Height - trackH) / 2f;
            float trackR = trackH / 2f;

            double ratio = (_value - _min) / (double)(_max - _min);
            float fillW = (float)(ratio * usable);
            int thumbX = pad + (int)Math.Round(fillW);
            int thumbR = Math.Max(6, (int)Math.Round(Height * 0.27));

            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var trackRect = new RectangleF(pad, trackY, usable, trackH);
            using (GraphicsPath trackPath = UiTheme.CreateRoundedRectF(trackRect, trackR))
            using (var trackBrush = new SolidBrush(TrackBg))
            using (var trackPen = new Pen(Enabled ? TrackBorder : UiTheme.BorderDisabled, 1f))
            {
                g.FillPath(trackBrush, trackPath);
                if (fillW > 1f)
                {
                    Color fillCol = Enabled ? _accent : UiTheme.Mix(UiTheme.TextDim, surface, 0.35f);
                    var fillRect = new RectangleF(pad, trackY, Math.Max(trackH, fillW), trackH);
                    g.SetClip(trackPath);
                    using (GraphicsPath fillPath = UiTheme.CreateRoundedRectF(fillRect, trackR))
                    using (var fillBrush = new SolidBrush(fillCol))
                    {
                        g.FillPath(fillBrush, fillPath);
                    }
                    g.ResetClip();
                }
                g.DrawPath(trackPen, trackPath);
            }

            if (Enabled && (_hover || _dragging || (_focusFromKeyboard && Focused)))
            {
                int haloR = thumbR + 3;
                var haloRect = new RectangleF(thumbX - haloR, (Height / 2f) - haloR, haloR * 2, haloR * 2);
                using (var haloBr = new SolidBrush(Color.FromArgb(_dragging ? 56 : 38, _accent)))
                {
                    g.FillEllipse(haloBr, haloRect);
                }
            }

            var thumbRect = new RectangleF(thumbX - thumbR, (Height / 2f) - thumbR, thumbR * 2, thumbR * 2);
            Color ringCol = Enabled ? _accent : UiTheme.BorderDisabled;
            using (var thumbBrush = new SolidBrush(Enabled ? ThumbFill : Color.FromArgb(130, 134, 144)))
            using (var ringPen = new Pen(ringCol, (_hover || _dragging) ? 2.1f : 1.5f))
            {
                g.FillEllipse(thumbBrush, thumbRect);
                g.DrawEllipse(ringPen, thumbRect);
            }
            g.PixelOffsetMode = PixelOffsetMode.Default;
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

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _focusFromKeyboard = false;
            if (!Enabled || e.Button != MouseButtons.Left) return;
            Focus();
            _dragging = true;
            Capture = true;
            SetInternal(ValueFromX(e.X), true);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging && Enabled)
            {
                if ((e.Button & MouseButtons.Left) == 0)
                {
                    _dragging = false;
                    Capture = false;
                    Invalidate();
                    return;
                }
                SetInternal(ValueFromX(e.X), true);
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (_dragging && !Capture)
            {
                _dragging = false;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging && e.Button == MouseButtons.Left)
            {
                _dragging = false;
                Capture = false;
                Invalidate();
                if (ValueCommitted != null) ValueCommitted(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!Enabled || e.Delta == 0) return;
            int dir = e.Delta > 0 ? 1 : -1;
            int before = _value;
            SetInternal(_value + dir * _step, true);
            if (_value != before && ValueCommitted != null)
                ValueCommitted(this, EventArgs.Empty);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Left:
                case Keys.Right:
                case Keys.Up:
                case Keys.Down:
                case Keys.Home:
                case Keys.End:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled) return;
            int next = _value;
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) next = _value - _step;
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) next = _value + _step;
            else if (e.KeyCode == Keys.Home) next = _min;
            else if (e.KeyCode == Keys.End) next = _max;
            else return;

            int before = _value;
            SetInternal(next, true);
            if (_value != before && ValueCommitted != null)
                ValueCommitted(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    /// <summary>
    /// Small-A / Large-A header button toggling between 100% and 150% UI text size,
    /// with unmistakable visual highlight on the active size.
    /// </summary>
    internal sealed class FontSizeToggleButton : Control
    {
        private static readonly Color FillNormal = UiTheme.BgInset;
        private static readonly Color FillHover = UiTheme.BgButtonHover;
        private static readonly Color FillActive = UiTheme.Mix(UiTheme.BgPillActive, UiTheme.AccentBlue, 0.22f);
        private static readonly Color FillActiveHover = UiTheme.Mix(UiTheme.BgPillActive, UiTheme.AccentBlue, 0.34f);
        private static readonly Color BorderSubtle = UiTheme.BorderSubtle;
        private static readonly Color TextPrimary = UiTheme.TextPrimary;
        private static readonly Color TextMuted = UiTheme.TextMuted;

        private bool _isLarge;
        private bool _hover;

        public event EventHandler ToggleClicked;

        public bool IsLarge
        {
            get { return _isLarge; }
            set
            {
                if (_isLarge != value)
                {
                    _isLarge = value;
                    Invalidate();
                }
            }
        }

        public int HeaderGlowHeight { get; set; }

        public FontSizeToggleButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = UiTheme.BgWindow;
            Cursor = Cursors.Hand;
            TabStop = false;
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
            if (ToggleClicked != null) ToggleClicked(this, EventArgs.Empty);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                if (ToggleClicked != null) ToggleClicked(this, EventArgs.Empty);
                e.Handled = true;
            }
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.None;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            if (HeaderGlowHeight > 0 && Parent != null)
                UiTheme.DrawHeaderGlowAt(g, Parent.ClientSize.Width, HeaderGlowHeight, Left, Top);
            else
                g.Clear(UiTheme.BgWindow);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color bg = _isLarge ? (_hover ? FillActiveHover : FillActive) : (_hover ? FillHover : FillNormal);
            Color border = _isLarge ? UiTheme.Mix(UiTheme.AccentBlue, bg, 0.38f) : (_hover ? BorderSubtle : Color.Empty);

            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1f), Math.Max(1f, Height - 1f));
            using (GraphicsPath path = UiTheme.CreateRoundedRectF(rect, 8f))
            using (var bgBrush = new SolidBrush(bg))
            {
                g.FillPath(bgBrush, path);
                if (border != Color.Empty)
                {
                    using (var bpen = new Pen(border, 1f))
                        g.DrawPath(bpen, path);
                }
            }
            g.PixelOffsetMode = PixelOffsetMode.Default;

            float smallPx = Math.Max(8.5f, Height * 0.42f);
            float largePx = Math.Max(12.0f, Height * 0.64f);
            float barH = Math.Max(2f, Height * 0.08f);
            float bottomY = Height * 0.74f;
            float gap = Math.Max(2.5f, Width * 0.055f);

            using (var fSmall = new Font("Segoe UI Semibold", smallPx, _isLarge ? FontStyle.Regular : FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fLarge = new Font("Segoe UI Semibold", largePx, _isLarge ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (var sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                SizeF szSmall = g.MeasureString("A", fSmall, 200, sf);
                SizeF szLarge = g.MeasureString("A", fLarge, 200, sf);

                float totalW = szSmall.Width + gap + szLarge.Width;
                float startX = (Width - totalW) / 2f;
                float smallX = startX;
                float largeX = startX + szSmall.Width + gap;

                Color cSmall = _isLarge ? TextMuted : TextPrimary;
                Color cLarge = _isLarge ? TextPrimary : TextMuted;
                Color barCol = UiTheme.AccentBlue;

                using (var bSmall = new SolidBrush(cSmall))
                using (var bLarge = new SolidBrush(cLarge))
                using (var bBar = new SolidBrush(barCol))
                {
                    g.DrawString("A", fSmall, bSmall, smallX, bottomY - szSmall.Height, sf);
                    g.DrawString("A", fLarge, bLarge, largeX, bottomY - szLarge.Height, sf);

                    float barY = Math.Min(Height - barH - 2f, bottomY + Math.Max(1.5f, Height * 0.06f));
                    if (_isLarge)
                        g.FillRectangle(bBar, largeX, barY, szLarge.Width, barH);
                    else
                        g.FillRectangle(bBar, smallX, barY, szSmall.Width, barH);
                }
            }
        }
    }

    internal sealed class InfoBadge : Control
    {
        private static readonly Color BorderSubtle = UiTheme.BorderSubtle;
        private static readonly Color AccentBlue = UiTheme.AccentBlue;
        private static readonly Color TextPrimary = UiTheme.TextPrimary;
        private static readonly Color TextMuted = UiTheme.TextMuted;

        private bool _hover;

        public InfoBadge()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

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
            Graphics g = e.Graphics;
            Color surface = UiTheme.GetSurfaceBg(this, BackColor);
            g.Clear(surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            var rect = new RectangleF(1f, 1f, Math.Max(4f, Width - 2f), Math.Max(4f, Height - 2f));
            if (_hover)
            {
                using (var fill = new SolidBrush(UiTheme.Mix(surface, AccentBlue, 0.20f)))
                    g.FillEllipse(fill, rect);
            }
            using (var pen = new Pen(_hover ? AccentBlue : BorderSubtle, 1.3f))
                g.DrawEllipse(pen, rect);
            g.PixelOffsetMode = PixelOffsetMode.Default;

            TextRenderer.DrawText(
                g,
                "i",
                UiFonts.Semibold83,
                ClientRectangle,
                _hover ? TextPrimary : TextMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    public sealed class MainForm : Form
    {
        private static readonly Color BgWindow = UiTheme.BgWindow;
        private static readonly Color BgCard = UiTheme.BgCard;
        private static readonly Color BgButton = UiTheme.BgButton;
        private static readonly Color BgButtonHover = UiTheme.BgButtonHover;
        private static readonly Color BorderSubtle = UiTheme.BorderSubtle;
        private static readonly Color TextPrimary = UiTheme.TextPrimary;
        private static readonly Color TextMuted = UiTheme.TextMuted;
        private static readonly Color AccentBlue = UiTheme.AccentBlue;
        private static readonly Color AccentRed = UiTheme.AccentRed;
        private static readonly Color AccentGreen = UiTheme.AccentGreen;
        private static readonly Color AccentAmber = UiTheme.AccentAmber;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private readonly MsiAcpi _acpi;
        private readonly RyzenSmuController _smu;
        private readonly IntelMsrController _intel;
        private readonly KeyboardRgbController _rgb;
        private readonly AppSettings _settings;
        private readonly EventWaitHandle _activateEvent;
        private readonly RegisteredWaitHandle _activateWaitReg;
        private readonly string _acpiError;
        private readonly string _modelName;
        private readonly NotifyIcon _trayIcon;
        private readonly System.Windows.Forms.Timer _refreshTimer;
        private readonly ToolTip _toolTip = new ToolTip { AutoPopDelay = 25000, InitialDelay = 120, ReshowDelay = 50, ShowAlways = true };
        private float _dpi;

        private const string AllHiddenStatusText = "All categories hidden — click 'Settings' to enable modules.";

        private int _refreshInFlight;
        private int _pendingGpuMuxRead;
        private int _lastDeactivateTicks;
        private bool _allowClose;
        private bool _cleanedUp;
        private bool _modalOpen;
        private bool _gpuSwitchInProgress;
        private bool _dgpuToggleInProgress;
        private Form _activeModal;
        private bool _suppressStartupCheck;
        private bool? _lastPowerOnline;

        // Cached UEFI GPU MUX state (read on popup open & after switch, NOT every 2s tick)
        private FirmwareGpuInfo _cachedGpuInfo;
        private string _cachedGpuErr = "Reading firmware...";
        private DgpuStatus _cachedDgpuStatus;

        // Header telemetry
        private Label _lblSubtitle;
        private LiveTelemetryCard _telemetryCard;

        // Card containers (for dynamic category visibility & zero-gap reflow)
        private Panel _cardPerf;
        private Panel _cardFan;
        private Panel _cardGpu;
        private Panel _cardBat;

        // Performance Mode (4-segment pill + description)
        private SegmentedPillTrack _segMode;
        private Label _lblModeDesc;

        // Fan / Cooling buttons
        private Button _btnFanAuto;
        private Button _btnFanSilent;
        private Button _btnCoolerBoost;

        // GPU MUX & dGPU sleep buttons
        private Label _lblGpuStatus;
        private Button _btnGpuHybrid;
        private Button _btnGpuDiscrete;
        private Button _btnGpuIntegrated;
        private Button _btnDgpuSleep;

        // Battery Limit controls
        private Label _lblBatLimit;
        private Button _btnBat60;
        private Button _btnBat80;
        private Button _btnBat100;
        private ModernSlider _sliderBat;

        // Sub-window & Footer controls
        private FontSizeToggleButton _btnTextScale;
        private Button _btnFansPower;
        private Button _btnKeyboardRgb;
        private Button _btnExtra;
        private DarkCheckBox _chkStartup;
        private Button _btnExit;
        private Label _lblStatusMsg;
        private Label _lnkUpdate;
        private string _updateTag;          // newer release found on GitHub, e.g. "v1.0.6"
        private bool _updateBusy;
        private string _updateLinkText = "Check for updates";
        private bool _updateLinkAccent;
        private bool _lastCustomFanActive;

        // Dynamic tray menu items
        private ToolStripMenuItem _miFansPower;
        private ToolStripMenuItem _miExtra;
        private ToolStripMenuItem _miKeyboardRgb;
        private ToolStripSeparator _miSepRgb;
        private ToolStripMenuItem _miRgbOff;
        private ToolStripSeparator _miSepBattery;
        private ToolStripMenuItem _miBat60;
        private ToolStripMenuItem _miBat80;
        private ToolStripMenuItem _miBat100;

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        public MainForm(MsiAcpi acpi, RyzenSmuController smu, IntelMsrController intel, KeyboardRgbController rgb, AppSettings settings, EventWaitHandle activateEvent, string acpiError, bool startHidden)
        {
            _acpi = acpi;
            _smu = smu;
            _intel = intel;
            _rgb = rgb;
            _settings = settings;
            _activateEvent = activateEvent;
            _acpiError = acpiError;
            _modelName = QueryModelName();

            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);
            UiTheme.ConfigureDarkToolTip(_toolTip);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = BgWindow;
            ForeColor = TextPrimary;
            Font = UiFonts.MainBody;
            ClientSize = new Size(S(392), S(576));
            DoubleBuffered = true;

            BuildUi(null);

            _refreshTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            _refreshTimer.Tick += delegate { RefreshHardwareStateAsync(false); };

            _trayIcon = new NotifyIcon
            {
                Icon = CreateTrayIcon(),
                Text = FitTrayTooltip("M-Helper (" + _modelName + ")"),
                Visible = true,
                ContextMenuStrip = BuildTrayMenu()
            };
            _trayIcon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) TogglePopup();
            };

            ApplyCategoryLayout();

            if (_activateEvent != null)
            {
                _activateWaitReg = ThreadPool.RegisterWaitForSingleObject(
                    _activateEvent,
                    delegate
                    {
                        if (!IsDisposed && IsHandleCreated)
                        {
                            try { BeginInvoke((Action)ShowPopup); } catch { }
                        }
                    },
                    null,
                    -1,
                    false);
            }

            Deactivate += (s, e) =>
            {
                if (!_modalOpen && Visible)
                {
                    _lastDeactivateTicks = Environment.TickCount;
                    HidePopup();
                }
            };

            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape && !_modalOpen) HidePopup();
            };

            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            RyzenSnapshotSettings snap = _settings.GetSnapshot();
            IntelSnapshotSettings intelSnap = _settings.GetIntelSnapshot();
            UiCategorySettings initCats = _settings.GetCategories();
            if (snap.CrashGuardTriggered || intelSnap.CrashGuardTriggered)
            {
                SetStatus("Auto-apply off: PC crashed after CPU tuning.", true);
            }
            else
            {
                if (Updater.JustUpdated)
                {
                    SetStatus("Updated to v" + Updater.CurrentVersion + ".", false);
                    SetUpdateLink("Up to date", false);
                    // Running from a folder other than Program Files: refresh the protected startup copy too.
                    if (StartupTask.IsInstalledBinaryOutdated())
                    {
                        string ignoredExe;
                        string copyErr = StartupTask.InstallCopyToProgramFiles(out ignoredExe);
                        SetStatus(copyErr == null
                            ? "Updated to v" + Updater.CurrentVersion + " (startup copy too)."
                            : "Updated, but the startup copy could not be refreshed: " + copyErr, copyErr != null);
                    }
                }
                else if (StartupTask.IsInstalledBinaryOutdated())
                {
                    SetStatus("Startup copy in Program Files is older — re-toggle Startup to update.", true);
                }
                if (snap.AutoApplyOnStartup && initCats.ShowRyzenTuning && _smu != null && _smu.IsCpuSupported)
                {
                    ScheduleAutoApplyRyzen(500);
                }
                if (intelSnap.AutoApplyOnStartup && initCats.ShowRyzenTuning && _intel != null && _intel.IsCpuSupported)
                {
                    ScheduleAutoApplyIntel(500);
                }
            }

            CustomFanSettings initFans = _settings.GetCustomFanSettings();
            if (initFans.Enabled && initCats.ShowCustomFanCurves && _acpi != null && _acpi.CanWrite)
            {
                ScheduleAutoApplyCustomFan(500);
            }

            if (startHidden)
            {
                Opacity = 0;
                Shown += (s, e) =>
                {
                    Hide();
                    Opacity = 1;
                };
            }
            else
            {
                Shown += (s, e) =>
                {
                    ActiveControl = null;
                    PositionAboveTray();
                    RefreshHardwareStateAsync(true);
                    if (_settings.GetCategories().AnyEcPollingNeeded)
                        _refreshTimer.Start();
                };
            }
        }

        private static string FitTrayTooltip(string text)
        {
            return text.Length > 63 ? text.Substring(0, 63) : text;
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.StatusChange)
            {
                ApplyAutoAcDcProfileIfEnabled();
                return;
            }

            if (e.Mode == PowerModes.Resume)
            {
                RyzenSnapshotSettings snap = _settings.GetSnapshot();
                UiCategorySettings cats = _settings.GetCategories();
                if (snap.AutoApplyOnStartup && cats.ShowRyzenTuning && _smu != null && _smu.IsCpuSupported)
                {
                    ScheduleAutoApplyRyzen(2500);
                }
                IntelSnapshotSettings intelSnap = _settings.GetIntelSnapshot();
                if (intelSnap.AutoApplyOnStartup && cats.ShowRyzenTuning && _intel != null && _intel.IsCpuSupported)
                {
                    ScheduleAutoApplyIntel(2500);
                }
                CustomFanSettings fanSnap = _settings.GetCustomFanSettings();
                if (fanSnap.Enabled && cats.ShowCustomFanCurves && _acpi != null && _acpi.CanWrite)
                {
                    ScheduleAutoApplyCustomFan(2500);
                }
                ApplyAutoAcDcProfileIfEnabled();
            }
        }

        private void ApplyAutoAcDcProfileIfEnabled()
        {
            if (!_settings.GetAutoAcDcEnabled()) return;
            bool isAc = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online;
            if (_lastPowerOnline.HasValue && _lastPowerOnline.Value == isAc) return;
            _lastPowerOnline = isAc;

            int targetModeIdx = isAc ? 1 : 3; // Balanced on AC, Battery on DC
            ApplyModeProfileAsync(targetModeIdx, true);
        }

        private void ApplyModeProfileAsync(int modeIdx, bool alsoSetEcMode)
        {
            ModeTuningProfile mp = _settings.GetModeProfile(modeIdx);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (IsDisposed) return;
                    if (alsoSetEcMode && _acpi != null && _acpi.CanWrite)
                    {
                        switch (modeIdx)
                        {
                            case 0:
                                _acpi.SetShiftMode(ShiftMode.Extreme);
                                if (_acpi.ReadSnapshot().FanMode == FanMode.Silent) _acpi.RestoreAutoFanMode(FanMode.Auto);
                                break;
                            case 1:
                                _acpi.SetShiftMode(ShiftMode.Balanced);
                                if (_acpi.ReadSnapshot().FanMode == FanMode.Silent) _acpi.RestoreAutoFanMode(FanMode.Auto);
                                break;
                            case 2:
                                _acpi.SetShiftMode(ShiftMode.Balanced);
                                _acpi.RestoreAutoFanMode(FanMode.Silent);
                                break;
                            case 3:
                                _acpi.SetShiftMode(ShiftMode.Eco);
                                if (_acpi.ReadSnapshot().FanMode == FanMode.Silent) _acpi.RestoreAutoFanMode(FanMode.Auto);
                                break;
                        }
                    }

                    if (mp.Enabled)
                    {
                        SystemTuning.SetSpeedShiftEppPct(mp.EppPct);
                        SystemTuning.SetCpuBoostMode(mp.BoostMode);
                        SystemTuning.SetMaxCpuFreqMhz(mp.MaxCpuFreqMhz);
                        if (_intel != null && _intel.IsCpuSupported)
                        {
                            _intel.ApplyTuning(mp.Pl1Watts, mp.Pl2Watts, mp.TempLimitC, null);
                        }
                    }

                    string dgpuWarn = null;
                    DgpuStatus curDgpu = DgpuSleepController.GetStatus();
                    if (curDgpu.Found && curDgpu.IsSleeping != mp.DgpuSleep)
                    {
                        string dgpuErr;
                        if (!DgpuSleepController.SetSleep(mp.DgpuSleep, out dgpuErr) && !string.IsNullOrEmpty(dgpuErr))
                        {
                            dgpuWarn = dgpuErr;
                        }
                    }

                    if (!IsDisposed && IsHandleCreated)
                    {
                        try
                        {
                            BeginInvoke((Action)(() =>
                            {
                                if (!IsDisposed)
                                {
                                    if (!string.IsNullOrEmpty(dgpuWarn)) SetStatus(dgpuWarn, true);
                                    if (Visible) RefreshHardwareStateAsync(false);
                                }
                            }));
                        }
                        catch { }
                    }
                }
                catch { }
            });
        }

        private void ScheduleAutoApplyCustomFan(int delayMs)
        {
            if (_acpi == null || !_acpi.CanWrite) return;
            if (!_settings.GetCategories().ShowCustomFanCurves) return;
            CustomFanSettings initial = _settings.GetCustomFanSettings();
            if (!initial.Enabled || initial.CpuSpeeds == null || initial.GpuSpeeds == null) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (delayMs > 0) Thread.Sleep(delayMs);
                    if (IsDisposed || _acpi == null || !_acpi.CanWrite) return;
                    if (!_settings.GetCategories().ShowCustomFanCurves) return;

                    CustomFanSettings fs = _settings.GetCustomFanSettings();
                    if (!fs.Enabled || fs.CpuSpeeds == null || fs.GpuSpeeds == null) return;

                    FanApplyResult res = _acpi.ApplyCustomFanSpeeds(fs.CpuSpeeds, fs.GpuSpeeds);
                    if (res.Ok && !IsDisposed && IsHandleCreated)
                    {
                        try
                        {
                            BeginInvoke((Action)(() =>
                            {
                                if (!IsDisposed && Visible)
                                    RefreshHardwareStateAsync(false);
                            }));
                        }
                        catch { }
                    }
                }
                catch { }
            });
        }

        private void ScheduleAutoApplyRyzen(int delayMs)
        {
            if (!_settings.GetCategories().ShowRyzenTuning) return;
            RyzenSnapshotSettings initial = _settings.GetSnapshot();
            if (!initial.CoEnabled && !initial.TdpEnabled && !initial.TempEnabled) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (delayMs > 0) Thread.Sleep(delayMs);
                    if (IsDisposed || !RyzenSmuController.IsPawnIoInstalled()) return;
                    if (!_settings.GetCategories().ShowRyzenTuning) return;

                    RyzenSnapshotSettings rs = _settings.GetSnapshot();
                    if (!rs.AutoApplyOnStartup) return;
                    if (!rs.CoEnabled && !rs.TdpEnabled && !rs.TempEnabled) return;

                    _settings.ApplyWithCrashGuard(
                        _smu,
                        rs.CoEnabled ? (int?)rs.CoAllCore : null,
                        rs.TdpEnabled ? (int?)rs.TdpWatts : null,
                        rs.TempEnabled ? (int?)rs.TempLimitC : null);
                }
                catch { }
            });
        }

        private void ScheduleAutoApplyIntel(int delayMs)
        {
            if (_intel == null || !_intel.IsCpuSupported) return;
            if (!_settings.GetCategories().ShowRyzenTuning) return;
            IntelSnapshotSettings initial = _settings.GetIntelSnapshot();
            if (!initial.Pl1Enabled && !initial.Pl2Enabled && !initial.TempEnabled && !initial.UvEnabled) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (delayMs > 0) Thread.Sleep(delayMs);
                    if (IsDisposed || !RyzenSmuController.IsPawnIoInstalled()) return;
                    if (!_settings.GetCategories().ShowRyzenTuning) return;

                    IntelSnapshotSettings iset = _settings.GetIntelSnapshot();
                    if (!iset.AutoApplyOnStartup) return;
                    if (!iset.Pl1Enabled && !iset.Pl2Enabled && !iset.TempEnabled && !iset.UvEnabled) return;

                    _settings.ApplyIntelWithCrashGuard(
                        _intel,
                        iset.Pl1Enabled ? (int?)iset.Pl1Watts : null,
                        iset.Pl2Enabled ? (int?)iset.Pl2Watts : null,
                        iset.TempEnabled ? (int?)iset.TempLimitC : null,
                        iset.UvEnabled ? (int?)iset.UvMv : null);
                }
                catch { }
            });
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiChrome.ApplyRoundedDarkBorder(Handle, BorderSubtle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            UiTheme.DrawHeaderGlow(e.Graphics, Width, S(104));
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                HidePopup();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private const int WM_QUERYENDSESSION = 0x0011;
        private const int WM_ENDSESSION = 0x0016;

        protected override void WndProc(ref Message m)
        {
            // Normal restart / shutdown / sign-out: tell the crash guard this was not a crash.
            if (m.Msg == WM_QUERYENDSESSION || (m.Msg == WM_ENDSESSION && m.WParam != IntPtr.Zero))
            {
                try { _settings.MarkCleanShutdown(); } catch { }
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.WindowsShutDown)
            {
                try { _settings.MarkCleanShutdown(); } catch { }
            }
            bool systemClosing = e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing;
            if (!_allowClose && !systemClosing && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HidePopup();
                return;
            }

            if (!_cleanedUp)
            {
                _cleanedUp = true;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                if (_activateWaitReg != null) _activateWaitReg.Unregister(null);
                _refreshTimer.Stop();
                _refreshTimer.Dispose();
                _toolTip.Dispose();

                _trayIcon.Visible = false;
                if (_trayIcon.ContextMenuStrip != null)
                {
                    ContextMenuStrip cms = _trayIcon.ContextMenuStrip;
                    _trayIcon.ContextMenuStrip = null;
                    cms.Dispose();
                }
                Icon trayIco = _trayIcon.Icon;
                _trayIcon.Icon = null;
                _trayIcon.Dispose();
                if (trayIco != null) trayIco.Dispose();
            }

            base.OnFormClosing(e);
        }

        private void BuildUi(bool? cachedStartupEnabled)
        {
            int pad = S(14);
            int innerW = ClientSize.Width - (pad * 2);
            int y = S(12);

            // --- HEADER ---
            var lblTitle = new Label
            {
                Text = "M-Helper",
                Font = UiFonts.Title,
                ForeColor = TextPrimary,
                BackColor = Color.Transparent,
                Location = new Point(pad, y),
                AutoSize = true,
                UseMnemonic = false
            };
            Controls.Add(lblTitle);

            var btnClose = new PillButton
            {
                Text = "✕",
                CornerRadius = 8,
                HeaderGlowHeight = S(104),
                InactiveFill = Color.Transparent,
                HoverFill = BgButtonHover,
                ForeColor = TextMuted,
                Size = new Size(S(28), S(26)),
                Location = new Point(ClientSize.Width - pad - S(28), y),
                Font = UiFonts.Semibold85
            };
            btnClose.Click += delegate { HidePopup(); };
            Controls.Add(btnClose);

            var btnSettings = new PillButton
            {
                Text = "Settings",
                ShowSettingsGearIcon = true,
                CornerRadius = 8,
                HeaderGlowHeight = S(104),
                Location = new Point(btnClose.Left - S(6) - S(86), y + S(1)),
                Size = new Size(S(86), S(24)),
                Font = UiFonts.Regular82,
                ForeColor = TextMuted
            };
            btnSettings.Click += delegate { OpenSettingsDialog(); };
            Controls.Add(btnSettings);

            _btnTextScale = new FontSizeToggleButton
            {
                HeaderGlowHeight = S(104),
                Location = new Point(btnSettings.Left - S(6) - S(46), y + S(1)),
                Size = new Size(S(46), S(24)),
                IsLarge = UiFonts.LargeText
            };
            _toolTip.SetToolTip(
                _btnTextScale,
                UiFonts.LargeText
                    ? "Text size: 150% (click for 100%)"
                    : "Text size: 100% (click for 150%)");
            _btnTextScale.ToggleClicked += delegate { ToggleFontSize(); };
            Controls.Add(_btnTextScale);

            y += S(27);
            string ecTag = _acpi != null
                ? string.Format("{0}  •  EC {1}  •  WMI {2}.{3}", _modelName, _acpi.EcVersion, _acpi.WmiMajor, _acpi.WmiMinor)
                : _modelName + "  •  EC unavailable";
            _lblSubtitle = new Label
            {
                Text = ecTag,
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                Location = new Point(pad, y),
                Size = new Size(innerW, S(17)),
                UseMnemonic = false
            };
            Controls.Add(_lblSubtitle);

            y += S(22);
            _telemetryCard = new LiveTelemetryCard
            {
                Location = new Point(pad, y),
                Size = new Size(innerW, S(74))
            };
            Controls.Add(_telemetryCard);

            y += _telemetryCard.Height + S(10);
            int cardPad = S(12);
            int gap = S(6);
            int bw3 = (innerW - (cardPad * 2) - (gap * 2)) / 3;
            int badgeX = innerW - cardPad - S(17);
            int badgeY = S(8);

            // --- CARD 1: MODE (open-msi-control 4-segment pill + description) ---
            _cardPerf = CreateCard(pad, y, innerW, S(94), "MODE");
            var infoPerf = CreateInfoBadge(badgeX, badgeY,
                "• Extreme: Full power limits and highest fan speeds for gaming.\n" +
                "• Balanced: Everyday mix of speed and acoustics.\n" +
                "• Silent: Quiet operation with lower fan speeds.\n" +
                "• Battery: Reduced power limits for longer battery life.");
            _segMode = new SegmentedPillTrack("Extreme", "Balanced", "Silent", "Battery")
            {
                Location = new Point(cardPad, S(31)),
                Size = new Size(innerW - cardPad * 2, S(32))
            };
            _segMode.SetSegmentAccents(AccentRed, AccentBlue, AccentGreen, AccentGreen);
            _segMode.SegmentClicked += delegate(int idx) { ApplyUnifiedMode(idx); };
            _lblModeDesc = new Label
            {
                Text = _acpi == null ? "EC unavailable — power mode controls disabled." : "Reading power mode...",
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                BackColor = BgCard,
                Location = new Point(cardPad + S(2), S(68)),
                Size = new Size(innerW - cardPad * 2, S(18)),
                UseMnemonic = false
            };
            _cardPerf.Controls.AddRange(new Control[] { infoPerf, _segMode, _lblModeDesc });
            Controls.Add(_cardPerf);
            y += _cardPerf.Height + S(10);

            // --- CARD 2: FAN & COOLING ---
            _cardFan = CreateCard(pad, y, innerW, S(74), "FANS & COOLING");
            var infoFan = CreateInfoBadge(badgeX, badgeY,
                "• Auto: Firmware controls fan speed automatically.\n" +
                "• Silent: Quieter, lower-RPM automatic profile.\n" +
                "• Cooler Boost: Instant full-blast max speed (~5,400 RPM) — also toggles via Fn + ↑.\n" +
                "• Need a custom % (0–150%) or curve? Open 'Fans + Power' below.");
            _btnFanAuto = CreateToggleButton("Auto", cardPad, S(32), bw3, S(30));
            _btnFanSilent = CreateToggleButton("Silent", cardPad + bw3 + gap, S(32), bw3, S(30));
            _btnCoolerBoost = CreateToggleButton("Cooler Boost", cardPad + (bw3 + gap) * 2, S(32), bw3, S(30));
            _btnFanAuto.Click += delegate { ApplyFanMode(FanMode.Auto); };
            _btnFanSilent.Click += delegate { ApplyFanMode(FanMode.Silent); };
            _btnCoolerBoost.Click += delegate { ToggleCoolerBoost(); };
            _cardFan.Controls.AddRange(new Control[] { infoFan, _btnFanAuto, _btnFanSilent, _btnCoolerBoost });
            Controls.Add(_cardFan);
            y += _cardFan.Height + S(10);

            // --- CARD 3: GPU MODE & dGPU SLEEP ---
            _cardGpu = CreateCard(pad, y, innerW, S(126), "GPU MODE");
            var infoGpu = CreateInfoBadge(badgeX, badgeY,
                "• dGPU Sleep (iGPU Only): Puts the discrete RTX GPU to sleep without needing a reboot or MUX switch.\n" +
                "  Battery mode enables this by default — customize per-mode behavior in 'Fans + Power'.\n" +
                "• MSHybrid / Discrete / Integrated: Firmware MUX switch (on supported models; requires Shut Down).");
            _lblGpuStatus = new Label
            {
                Text = "Reading GPU state...",
                Font = UiFonts.Regular82,
                ForeColor = TextMuted,
                Location = new Point(cardPad, S(28)),
                Size = new Size(innerW - cardPad * 2, S(18)),
                UseMnemonic = false
            };
            _btnGpuHybrid = CreateToggleButton("MSHybrid", cardPad, S(50), bw3, S(30));
            _btnGpuDiscrete = CreateToggleButton("Discrete", cardPad + bw3 + gap, S(50), bw3, S(30));
            _btnGpuIntegrated = CreateToggleButton("Integrated", cardPad + (bw3 + gap) * 2, S(50), bw3, S(30));
            _btnDgpuSleep = CreateToggleButton("dGPU Sleep: Checking...", cardPad, S(86), innerW - cardPad * 2, S(30));
            _btnGpuHybrid.Click += delegate { RequestGpuSwitch(FirmwareGpuMode.Hybrid); };
            _btnGpuDiscrete.Click += delegate { RequestGpuSwitch(FirmwareGpuMode.Discrete); };
            _btnGpuIntegrated.Click += delegate { RequestGpuSwitch(FirmwareGpuMode.Integrated); };
            _btnDgpuSleep.Click += delegate { ToggleDgpuSleepAsync(); };
            _cardGpu.Controls.AddRange(new Control[] { infoGpu, _lblGpuStatus, _btnGpuHybrid, _btnGpuDiscrete, _btnGpuIntegrated, _btnDgpuSleep });
            Controls.Add(_cardGpu);
            y += _cardGpu.Height + S(10);

            // --- CARD 4: BATTERY CHARGE LIMIT ---
            _cardBat = CreateCard(pad, y, innerW, S(106), "BATTERY CHARGE LIMIT");
            var infoBat = CreateInfoBadge(badgeX, badgeY,
                "Caps maximum battery charge to reduce wear while plugged in (stored in hardware across reboots).\n" +
                "• 60%: Best if plugged in most of the time.\n" +
                "• 80%: Balanced daily use.\n" +
                "• 100%: Full charge before travel.");
            _lblBatLimit = new Label
            {
                Text = "Limit: --%",
                Font = UiFonts.Semibold90,
                ForeColor = TextPrimary,
                TextAlign = ContentAlignment.TopRight,
                Location = new Point(badgeX - S(8) - S(90), S(9)),
                Size = new Size(S(90), S(18)),
                UseMnemonic = false
            };
            _btnBat60 = CreateToggleButton("60%", cardPad, S(32), bw3, S(28));
            _btnBat80 = CreateToggleButton("80%", cardPad + bw3 + gap, S(32), bw3, S(28));
            _btnBat100 = CreateToggleButton("100%", cardPad + (bw3 + gap) * 2, S(32), bw3, S(28));
            _btnBat60.Click += delegate { ApplyBatteryLimit(60); };
            _btnBat80.Click += delegate { ApplyBatteryLimit(80); };
            _btnBat100.Click += delegate { ApplyBatteryLimit(100); };

            _sliderBat = new ModernSlider(50, 100, 60, 5, AccentGreen)
            {
                BackColor = BgCard,
                Location = new Point(cardPad - S(4), S(68)),
                Size = new Size(innerW - (cardPad - S(4)) * 2, S(26))
            };
            _sliderBat.ValueChanged += delegate
            {
                _lblBatLimit.Text = "Limit: " + _sliderBat.Value + "%";
                _sliderBat.SetAccentColor(_sliderBat.Value <= 65 ? AccentGreen : (_sliderBat.Value <= 85 ? AccentBlue : AccentAmber));
            };
            _sliderBat.ValueCommitted += delegate { ApplyBatteryLimit(_sliderBat.Value); };

            _cardBat.Controls.AddRange(new Control[] { infoBat, _lblBatLimit, _btnBat60, _btnBat80, _btnBat100, _sliderBat });
            Controls.Add(_cardBat);
            y += _cardBat.Height + S(10);

            // --- ACTION ROW: FANS + POWER | KEYBOARD RGB | EXTRA ---
            int bw2 = (innerW - S(8)) / 2;
            _btnFansPower = CreateToggleButton("Fans + Power", pad, y, bw2, S(32));
            _btnFansPower.Click += delegate
            {
                if (!_settings.GetCategories().AnyFansPower) return;
                OpenSubWindow(() => new FansPowerForm(_acpi, _smu, _intel, _settings, () => RefreshHardwareStateAsync(false)));
            };

            _btnKeyboardRgb = CreateToggleButton("Keyboard RGB", pad, y, bw2, S(32));
            _btnKeyboardRgb.Click += delegate
            {
                if (!_settings.GetCategories().ShowKeyboardRgb) return;
                OpenSubWindow(() => new KeyboardRgbForm(_rgb, _settings, null));
            };

            _btnExtra = CreateToggleButton("Extra", pad + bw2 + S(8), y, bw2, S(32));
            _btnExtra.Click += delegate
            {
                if (!_settings.GetCategories().AnyExtra) return;
                OpenSubWindow(() => new ExtraForm(_acpi, _settings));
            };

            Controls.AddRange(new Control[] { _btnFansPower, _btnKeyboardRgb, _btnExtra });
            y += S(40);

            // --- STATUS LINE ---
            _lblStatusMsg = new Label
            {
                Text = _acpiError ?? (_acpi != null && !_acpi.CanWrite ? _acpi.WriteDisabledReason : "Zero background GPU polling active."),
                Font = UiFonts.Regular80,
                ForeColor = (_acpiError != null || (_acpi != null && !_acpi.CanWrite)) ? AccentAmber : TextMuted,
                Location = new Point(pad, y),
                Size = new Size(innerW, S(18)),
                UseMnemonic = false
            };
            Controls.Add(_lblStatusMsg);
            y += S(26);

            // --- FOOTER ---
            _chkStartup = new DarkCheckBox
            {
                Text = "Run on Startup (no UAC)",
                ForeColor = TextMuted,
                BackColor = BgWindow,
                Font = UiFonts.Regular86,
                AutoSize = true,
                UseMnemonic = false,
                Checked = cachedStartupEnabled.HasValue ? cachedStartupEnabled.Value : StartupTask.IsEnabled()
            };
            _chkStartup.Location = new Point(pad, y + Math.Max(0, (S(26) - _chkStartup.Height) / 2));
            _chkStartup.CheckedChanged += delegate { OnStartupCheckedChanged(); };
            Controls.Add(_chkStartup);

            _btnExit = CreateToggleButton("Quit", ClientSize.Width - pad - S(68), y, S(68), S(26));
            _btnExit.Click += delegate { ExitApp(); };
            Controls.Add(_btnExit);

            _lnkUpdate = new Label
            {
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleRight,
                Font = UiFonts.Regular80,
                BackColor = BgWindow,
                Cursor = Cursors.Hand,
                UseMnemonic = false
            };
            _lnkUpdate.Click += delegate { OnUpdateLinkClicked(); };
            _lnkUpdate.MouseEnter += delegate { _lnkUpdate.ForeColor = TextPrimary; };
            _lnkUpdate.MouseLeave += delegate { _lnkUpdate.ForeColor = _updateLinkAccent ? AccentBlue : TextMuted; };
            _toolTip.SetToolTip(_lnkUpdate, "Check GitHub for a newer M-Helper. Updating downloads it, keeps your settings and restarts M-Helper.");
            Controls.Add(_lnkUpdate);
            LayoutUpdateLink(y);

            ClientSize = new Size(ClientSize.Width, y + S(38));
        }

        // --- Self-update (footer link between Run on Startup and Quit) ---

        private void LayoutUpdateLink(int y)
        {
            if (_lnkUpdate == null) return;
            int left = _chkStartup.Left + _chkStartup.PreferredSize.Width + S(6);
            int right = _btnExit.Left - S(8);
            _lnkUpdate.Bounds = new Rectangle(left, y, Math.Max(0, right - left), S(26));
            SetUpdateLink(_updateLinkText, _updateLinkAccent);
        }

        private void SetUpdateLink(string text, bool accent)
        {
            _updateLinkText = text;
            _updateLinkAccent = accent;
            if (_lnkUpdate == null || _lnkUpdate.IsDisposed) return;
            // Shorten when the footer is tight (large text).
            string shown = text;
            if (TextRenderer.MeasureText(shown, _lnkUpdate.Font).Width > _lnkUpdate.Width)
            {
                if (text == "Check for updates") shown = "Updates";
                else if (text.StartsWith("Update to ", StringComparison.Ordinal)) shown = "Update " + text.Substring(10);
            }
            _lnkUpdate.Text = shown;
            _lnkUpdate.ForeColor = accent ? AccentBlue : TextMuted;
        }

        private void RunOnUi(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke((Action)(() => { if (!IsDisposed) a(); })); } catch (InvalidOperationException) { }
        }

        private void OnUpdateLinkClicked()
        {
            if (_updateBusy) return;
            if (_updateTag == null) CheckForUpdates();
            else InstallUpdate();
        }

        private void CheckForUpdates()
        {
            _updateBusy = true;
            SetUpdateLink("Checking…", false);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string tag, err;
                Version latest;
                bool ok = Updater.TryGetLatest(out tag, out latest, out err);
                RunOnUi(() =>
                {
                    _updateBusy = false;
                    if (!ok)
                    {
                        SetUpdateLink("Check for updates", false);
                        SetStatus(err, true);
                    }
                    else if (latest > Updater.CurrentVersion)
                    {
                        _updateTag = tag;
                        SetUpdateLink("Update to " + tag, true);
                        SetStatus("M-Helper " + tag + " is available. Click Update to install it.", false);
                    }
                    else
                    {
                        SetUpdateLink("Up to date", false);
                        SetStatus("You have the latest version (v" + Updater.CurrentVersion + ").", false);
                    }
                });
            });
        }

        private void InstallUpdate()
        {
            if (_gpuSwitchInProgress || _modalOpen)
            {
                SetStatus("Finish the GPU switch / open window first, then update.", true);
                return;
            }

            string tag = _updateTag;
            DialogResult ans;
            _modalOpen = true;
            try
            {
                ans = MessageBox.Show(
                    this,
                    "Download M-Helper " + tag + " from GitHub and restart M-Helper?\n\nYour settings are kept.",
                    "Update M-Helper",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
            }
            finally
            {
                _modalOpen = false;
            }
            if (ans != DialogResult.Yes) return;

            _updateBusy = true;
            SetUpdateLink("Updating…", false);
            SetStatus("Downloading M-Helper " + tag + "…", false);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string newExe;
                string err = Updater.DownloadAndInstall(tag, out newExe);
                RunOnUi(() =>
                {
                    _updateBusy = false;
                    if (err != null)
                    {
                        SetUpdateLink("Update to " + tag, true);
                        SetStatus(err, true);
                        return;
                    }
                    try
                    {
                        // Not a crash: don't let the 60 s CPU-tuning guard fire on the restart.
                        _settings.MarkCleanShutdown();
                        Process.Start(new ProcessStartInfo(newExe, Updater.RestartArg)
                        {
                            UseShellExecute = false,
                            WorkingDirectory = Path.GetDirectoryName(newExe)
                        });
                    }
                    catch (Exception ex)
                    {
                        SetUpdateLink("Up to date", false);
                        SetStatus("Updated to " + tag + ", but could not restart (" + ex.Message + "). Quit and start M-Helper again.", true);
                        return;
                    }
                    ExitApp();
                });
            });
        }

        internal void ToggleFontSize()
        {
            if (_modalOpen || _gpuSwitchInProgress) return;
            bool nextLarge = !UiFonts.LargeText;
            UiFonts.SetLargeText(nextLarge);
            _settings.SetLargeText(nextLarge);
            string ignoreErr;
            _settings.Save(out ignoreErr);

            if (IsHandleCreated)
                BeginInvoke((Action)(() => { if (!IsDisposed) RebuildUiForScale(nextLarge); }));
            else
                RebuildUiForScale(nextLarge);
        }

        private void RebuildUiForScale(bool isLarge)
        {
            bool startupChecked = _chkStartup != null ? _chkStartup.Checked : StartupTask.IsEnabled();
            bool wasVisible = Visible;
            if (wasVisible)
            {
                _refreshTimer.Stop();
                Hide();
            }

            _toolTip.RemoveAll();

            SuspendLayout();
            try
            {
                var old = new Control[Controls.Count];
                Controls.CopyTo(old, 0);
                Controls.Clear();
                for (int i = 0; i < old.Length; i++)
                {
                    old[i].Dispose();
                }

                _dpi = UiDpi.GetScale(this);
                Font = UiFonts.MainBody;
                ClientSize = new Size(S(392), S(576));
                BuildUi(startupChecked);

                if (_trayIcon != null)
                {
                    ContextMenuStrip oldMenu = _trayIcon.ContextMenuStrip;
                    _trayIcon.ContextMenuStrip = BuildTrayMenu();
                    if (oldMenu != null) oldMenu.Dispose();
                }

                ApplyCategoryLayout();
            }
            finally
            {
                ResumeLayout(true);
            }

            if (wasVisible)
            {
                PositionAboveTray();
                Show();
                if (WindowState == FormWindowState.Minimized)
                    WindowState = FormWindowState.Normal;
                Activate();
                BringToFront();
                Refresh();
                if (_settings.GetCategories().AnyEcPollingNeeded)
                    _refreshTimer.Start();
            }
            SetStatus(isLarge ? "Text size set to 150%." : "Text size set to 100%.", false);
            RefreshHardwareStateAsync(false);
        }

        private string GetFansPowerButtonLabel(UiCategorySettings c, bool customFanActive, bool compact)
        {
            if (compact)
                return (c.ShowCustomFanCurves && customFanActive) ? "Fans (Custom)" : "Fans + Power";
            if (c.ShowCustomFanCurves && customFanActive) return "Fans + Power (Custom)";
            if (c.ShowRyzenTuning) return (_intel != null && _intel.IsCpuSupported) ? "Fans + Power (Intel)" : "Fans + Power (Ryzen)";
            return "Fans + Power";
        }

        public void ApplyCategoryLayout()
        {
            UiCategorySettings c = _settings.GetCategories();
            int pad = S(14);
            int innerW = ClientSize.Width - (pad * 2);

            SuspendLayout();
            try
            {
                int y = _lblSubtitle.Bottom + S(8);

                if (c.ShowLiveTelemetry)
                {
                    _telemetryCard.Location = new Point(pad, y);
                    _telemetryCard.Visible = true;
                    y += _telemetryCard.Height + S(10);
                }
                else
                {
                    _telemetryCard.Visible = false;
                    y += S(4);
                }

                _cardPerf.Visible = c.ShowPerformanceModes;
                if (c.ShowPerformanceModes)
                {
                    _cardPerf.Location = new Point(pad, y);
                    y += _cardPerf.Height + S(10);
                }

                _cardFan.Visible = c.ShowFansCooling;
                if (c.ShowFansCooling)
                {
                    _cardFan.Location = new Point(pad, y);
                    y += _cardFan.Height + S(10);
                }

                _cardGpu.Visible = c.ShowGpuMux;
                if (c.ShowGpuMux)
                {
                    _cardGpu.Location = new Point(pad, y);
                    y += _cardGpu.Height + S(10);
                }

                _cardBat.Visible = c.ShowBatteryLimit;
                if (c.ShowBatteryLimit)
                {
                    _cardBat.Location = new Point(pad, y);
                    y += _cardBat.Height + S(10);
                }

                bool showFp = c.AnyFansPower;
                bool showRgb = c.ShowKeyboardRgb;
                bool showEx = c.AnyExtra;
                _btnFansPower.Visible = showFp;
                _btnKeyboardRgb.Visible = showRgb;
                _btnExtra.Visible = showEx;

                var activeBtns = new System.Collections.Generic.List<Button>(3);
                if (showFp) activeBtns.Add(_btnFansPower);
                if (showRgb) activeBtns.Add(_btnKeyboardRgb);
                if (showEx) activeBtns.Add(_btnExtra);

                bool compactRow = activeBtns.Count == 3;
                if (showFp)
                {
                    _btnFansPower.Text = GetFansPowerButtonLabel(c, _lastCustomFanActive, compactRow);
                    _btnFansPower.Font = compactRow ? UiFonts.Semibold83 : UiFonts.Semibold85;
                    StyleButton(_btnFansPower, c.ShowCustomFanCurves && _lastCustomFanActive, AccentBlue);
                }
                if (showRgb)
                {
                    _btnKeyboardRgb.Font = compactRow ? UiFonts.Semibold83 : UiFonts.Semibold85;
                }
                if (showEx)
                {
                    _btnExtra.Font = compactRow ? UiFonts.Semibold83 : UiFonts.Semibold85;
                    if (compactRow)
                        _btnExtra.Text = "Extra";
                    else
                        _btnExtra.Text = (c.ShowHardwareSwitches && c.ShowMsiServices)
                            ? "Extra (Switches / MSI)"
                            : (c.ShowHardwareSwitches ? "Extra (Switches)" : "Extra (MSI Services)");
                }

                if (activeBtns.Count > 0)
                {
                    int gap = activeBtns.Count == 3 ? S(6) : S(8);
                    int bw = (innerW - gap * (activeBtns.Count - 1)) / activeBtns.Count;
                    for (int i = 0; i < activeBtns.Count; i++)
                    {
                        int bx = pad + i * (bw + gap);
                        int wBtn = (i == activeBtns.Count - 1) ? (pad + innerW - bx) : bw;
                        activeBtns[i].Bounds = new Rectangle(bx, y, wBtn, S(32));
                    }
                    y += S(40);
                }

                bool allHidden = !c.ShowLiveTelemetry && !c.ShowPerformanceModes && !c.ShowFansCooling &&
                                 !c.ShowGpuMux && !c.ShowBatteryLimit && activeBtns.Count == 0;
                if (allHidden && _acpiError == null)
                {
                    _lblStatusMsg.Text = AllHiddenStatusText;
                    _lblStatusMsg.ForeColor = TextMuted;
                }
                else if (!allHidden && _lblStatusMsg.Text == AllHiddenStatusText)
                {
                    _lblStatusMsg.Text = _acpiError ?? (_acpi != null && !_acpi.CanWrite ? _acpi.WriteDisabledReason : "Zero background GPU polling active.");
                    _lblStatusMsg.ForeColor = (_acpiError != null || (_acpi != null && !_acpi.CanWrite)) ? AccentAmber : TextMuted;
                }

                _lblStatusMsg.Location = new Point(pad, y);
                y += S(26);

                _chkStartup.Location = new Point(pad, y + Math.Max(0, (S(26) - _chkStartup.Height) / 2));
                _btnExit.Location = new Point(ClientSize.Width - pad - S(68), y);
                LayoutUpdateLink(y);

                ClientSize = new Size(ClientSize.Width, y + S(38));
            }
            finally
            {
                ResumeLayout(true);
            }

            if (_miFansPower != null) _miFansPower.Visible = c.AnyFansPower;
            if (_miExtra != null) _miExtra.Visible = c.AnyExtra;
            if (_miKeyboardRgb != null) _miKeyboardRgb.Visible = c.ShowKeyboardRgb;
            bool showRgbQuick = c.ShowKeyboardRgb && _rgb != null && _rgb.IsSupported;
            if (_miSepRgb != null) _miSepRgb.Visible = showRgbQuick;
            if (_miRgbOff != null) _miRgbOff.Visible = showRgbQuick;
            if (_miSepBattery != null) _miSepBattery.Visible = c.ShowBatteryLimit;
            if (_miBat60 != null) _miBat60.Visible = c.ShowBatteryLimit;
            if (_miBat80 != null) _miBat80.Visible = c.ShowBatteryLimit;
            if (_miBat100 != null) _miBat100.Visible = c.ShowBatteryLimit;

            if (Visible)
            {
                if (c.AnyEcPollingNeeded) _refreshTimer.Start();
                else _refreshTimer.Stop();
            }

            Invalidate();
        }

        private void OpenSettingsDialog()
        {
            if (_modalOpen)
            {
                FocusActiveModal();
                return;
            }

            bool hadGpuBefore = _settings.GetCategories().ShowGpuMux;
            bool saved = false;

            _modalOpen = true;
            try
            {
                using (var dlg = new SettingsForm(_settings))
                {
                    _activeModal = dlg;
                    PositionBesideMain(dlg);
                    dlg.ShowDialog(this);
                    saved = dlg.SavedChanges;
                }
            }
            finally
            {
                _activeModal = null;
                _modalOpen = false;
            }

            if (saved)
            {
                UiCategorySettings now = _settings.GetCategories();
                SetStatus("Saved category preferences.", false);
                ApplyCategoryLayout();
                if (Visible) PositionAboveTray();
                RefreshHardwareStateAsync(!hadGpuBefore && now.ShowGpuMux);
            }
        }

        private void OnStartupCheckedChanged()
        {
            if (_suppressStartupCheck) return;

            if (!_chkStartup.Checked)
            {
                string disableErr = StartupTask.SetEnabled(false, null);
                if (disableErr != null)
                {
                    SetStatus("Startup task error: " + disableErr, true);
                }
                else
                {
                    SetStatus("Disabled startup task.", false);
                }
                SyncStartupCheckbox();
                return;
            }

            string currentExe = typeof(StartupTask).Assembly.Location;
            string currentDir = Path.GetDirectoryName(currentExe) ?? AppDomain.CurrentDomain.BaseDirectory;
            string targetExe = currentExe;

            if (!StartupTask.IsDirectoryAdminOnlyWritable(currentDir))
            {
                if (_modalOpen)
                {
                    SyncStartupCheckbox();
                    return;
                }

                DialogResult ans;
                _modalOpen = true;
                try
                {
                    ans = MessageBox.Show(
                        this,
                        "M-Helper is currently running from a user-writable folder:\n" + currentDir + "\n\n" +
                        "Registering an elevated (no-UAC) startup task on a user-writable path would allow unprivileged programs to replace M-Helper.exe.\n\n" +
                        "Install a protected copy into '" + StartupTask.ProtectedInstallDir + "' (Admin-only write permissions) and register startup from there?",
                        "Secure Elevated Startup",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question);
                }
                finally
                {
                    _modalOpen = false;
                }

                if (ans != DialogResult.Yes)
                {
                    SetStatus("Startup task cancelled (requires Admin-protected folder).", true);
                    SyncStartupCheckbox();
                    return;
                }

                string copyErr = StartupTask.InstallCopyToProgramFiles(out targetExe);
                if (copyErr != null)
                {
                    SetStatus("Protected install failed: " + copyErr, true);
                    SyncStartupCheckbox();
                    return;
                }
            }
            else if (string.Equals(Path.GetFullPath(currentDir).TrimEnd('\\'), Path.GetFullPath(StartupTask.ProtectedInstallDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                // Already running from Program Files\M-Helper (e.g. a new version unzipped over the old one by hand):
                // files copied that way can be owned by the user, which the elevated-task check rightly refuses.
                // Re-apply the admin-only owner + ACLs to the folder and every file before registering.
                string repairErr = StartupTask.InstallCopyToProgramFiles(out targetExe);
                if (repairErr != null)
                {
                    SetStatus("Could not secure " + StartupTask.ProtectedInstallDir + ": " + repairErr, true);
                    SyncStartupCheckbox();
                    return;
                }
            }

            string err = StartupTask.SetEnabled(true, targetExe);
            if (err != null)
            {
                SetStatus("Startup task error: " + err, true);
            }
            else
            {
                SetStatus("Enabled secure startup task (" + (Path.GetDirectoryName(targetExe) ?? targetExe) + ").", false);
            }
            SyncStartupCheckbox();
        }

        private void SyncStartupCheckbox()
        {
            _suppressStartupCheck = true;
            _chkStartup.Checked = StartupTask.IsEnabled();
            _suppressStartupCheck = false;
        }

        private void FocusActiveModal()
        {
            if (_activeModal != null && !_activeModal.IsDisposed)
            {
                try
                {
                    if (_activeModal.WindowState == FormWindowState.Minimized)
                        _activeModal.WindowState = FormWindowState.Normal;
                    _activeModal.Activate();
                    _activeModal.BringToFront();
                }
                catch { }
            }
        }

        private void OpenSubWindow(Func<Form> factory)
        {
            if (_modalOpen)
            {
                FocusActiveModal();
                return;
            }

            _modalOpen = true;
            try
            {
                using (Form dlg = factory())
                {
                    _activeModal = dlg;
                    PositionBesideMain(dlg);
                    dlg.ShowDialog(this);
                }
            }
            finally
            {
                _activeModal = null;
                _modalOpen = false;
            }
            RefreshHardwareStateAsync(false);
        }

        private void PositionBesideMain(Form dlg)
        {
            if (dlg == null) return;
            Screen scr = Screen.FromControl(this) ?? Screen.PrimaryScreen;
            Rectangle wa = scr.WorkingArea;
            int gap = S(10);
            int margin = S(8);

            int x = Left - dlg.Width - gap;
            if (x < wa.Left + margin)
                x = Right + gap;
            x = Math.Max(wa.Left + margin, Math.Min(x, wa.Right - dlg.Width - margin));

            int y = Bottom - dlg.Height;
            y = Math.Max(wa.Top + margin, Math.Min(y, wa.Bottom - dlg.Height - margin));

            dlg.StartPosition = FormStartPosition.Manual;
            dlg.Location = new Point(x, y);
        }

        private Panel CreateCard(int x, int y, int w, int h, string heading)
        {
            var p = new RoundedCardPanel(12) { Location = new Point(x, y), Size = new Size(w, h) };
            p.Controls.Add(new Label
            {
                Text = heading,
                Font = UiFonts.CardHeader,
                ForeColor = TextMuted,
                BackColor = BgCard,
                Location = new Point(S(12), S(9)),
                AutoSize = true,
                UseMnemonic = false
            });
            return p;
        }

        private InfoBadge CreateInfoBadge(int x, int y, string tipText)
        {
            int sz = S(17);
            var badge = new InfoBadge
            {
                Location = new Point(x, y),
                Size = new Size(sz, sz),
                BackColor = BgCard,
                Tag = tipText
            };
            Action showInward = delegate
            {
                Size measured = TextRenderer.MeasureText(tipText, UiFonts.Regular82, new Size(300, 0),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                int tipW = Math.Min(320, measured.Width + 20);
                int offsetX = -tipW + badge.Width;
                _toolTip.Show(tipText, badge, offsetX, badge.Height + S(6), 12000);
            };
            badge.MouseEnter += delegate { showInward(); };
            badge.MouseLeave += delegate { _toolTip.Hide(badge); };
            badge.Click += delegate { showInward(); };
            return badge;
        }

        private Button CreateToggleButton(string text, int x, int y, int w, int h)
        {
            var btn = new PillButton
            {
                Text = text, Location = new Point(x, y), Size = new Size(w, h),
                ForeColor = TextPrimary, Font = UiFonts.Semibold85
            };
            return btn;
        }

        private void StyleButton(Button btn, bool active, Color activeColor)
        {
            UiTheme.StylePillButton(btn, active, activeColor);
        }

        private void SaveHardwareReport()
        {
            if (_modalOpen) { FocusActiveModal(); return; }
            _modalOpen = true;
            try
            {
                HardwareReport.SaveWithDialog(Visible ? this : null, _acpi, _acpiError, _smu, _intel, _rgb);
            }
            finally
            {
                _modalOpen = false;
            }
        }

        private static ToolStripMenuItem CreateTrayItem(string text, EventHandler onClick, Font font = null, string tag = null)
        {
            var mi = new ToolStripMenuItem(text, null, onClick)
            {
                AutoSize = false,
                Padding = Padding.Empty,
                Margin = Padding.Empty,
                Tag = tag
            };
            if (font != null) mi.Font = font;
            return mi;
        }

        private ContextMenuStrip BuildTrayMenu()
        {
            var menu = new ModernDarkMenuStrip();
            menu.Items.Add(CreateTrayItem("Open M-Helper", delegate { ShowPopup(); }, UiFonts.Semibold88));
            menu.Items.Add(CreateTrayItem("Settings...", delegate
            {
                if (_modalOpen) { FocusActiveModal(); return; }
                ShowPopup();
                OpenSettingsDialog();
            }));
            _miFansPower = CreateTrayItem("Fans + Power...", delegate
            {
                if (_modalOpen) { FocusActiveModal(); return; }
                if (!_settings.GetCategories().AnyFansPower) return;
                ShowPopup();
                OpenSubWindow(() => new FansPowerForm(_acpi, _smu, _intel, _settings, () => RefreshHardwareStateAsync(false)));
            });
            _miExtra = CreateTrayItem("Extra Settings...", delegate
            {
                if (_modalOpen) { FocusActiveModal(); return; }
                if (!_settings.GetCategories().AnyExtra) return;
                ShowPopup();
                OpenSubWindow(() => new ExtraForm(_acpi, _settings));
            });
            _miKeyboardRgb = CreateTrayItem("Keyboard RGB...", delegate
            {
                if (_modalOpen) { FocusActiveModal(); return; }
                if (!_settings.GetCategories().ShowKeyboardRgb) return;
                ShowPopup();
                OpenSubWindow(() => new KeyboardRgbForm(_rgb, _settings, null));
            });
            menu.Items.Add(_miFansPower);
            menu.Items.Add(_miKeyboardRgb);
            menu.Items.Add(_miExtra);
            menu.Items.Add(CreateTrayItem("Save Hardware Report...", delegate { SaveHardwareReport(); }));

            _miSepRgb = new ToolStripSeparator();
            _miRgbOff = CreateTrayItem("Keyboard RGB: Off", delegate { TurnOffKeyboardRgb(); });
            menu.Items.Add(_miSepRgb);
            menu.Items.Add(_miRgbOff);

            _miSepBattery = new ToolStripSeparator();
            _miBat60 = CreateTrayItem("Battery Limit: 60%", delegate { ApplyBatteryLimit(60); });
            _miBat80 = CreateTrayItem("Battery Limit: 80%", delegate { ApplyBatteryLimit(80); });
            _miBat100 = CreateTrayItem("Battery Limit: 100%", delegate { ApplyBatteryLimit(100); });
            menu.Items.Add(_miSepBattery);
            menu.Items.Add(_miBat60);
            menu.Items.Add(_miBat80);
            menu.Items.Add(_miBat100);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(CreateTrayItem("Quit", delegate { ExitApp(); }, null, "danger"));

            int maxTextW = 0;
            int maxTextH = 0;
            foreach (ToolStripItem item in menu.Items)
            {
                var mi = item as ToolStripMenuItem;
                if (mi == null) continue;
                Size sz = TextRenderer.MeasureText(
                    mi.Text,
                    mi.Font ?? menu.Font,
                    Size.Empty,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                if (sz.Width > maxTextW) maxTextW = sz.Width;
                if (sz.Height > maxTextH) maxTextH = sz.Height;
            }

            int hPad = S(24);
            int vPad = S(6);
            int rowW = Math.Max(S(168), maxTextW + hPad * 2);
            int rowH = Math.Max(S(28), maxTextH + vPad * 2);
            int sepH = Math.Max(6, S(8));
            menu.MinimumSize = new Size(rowW, 0);

            foreach (ToolStripItem item in menu.Items)
            {
                if (item is ToolStripSeparator)
                {
                    item.AutoSize = false;
                    item.Margin = Padding.Empty;
                    item.Size = new Size(rowW, sepH);
                }
                else
                {
                    item.AutoSize = false;
                    item.Size = new Size(rowW, rowH);
                }
            }

            return menu;
        }

        public void TogglePopup()
        {
            if (_modalOpen)
            {
                FocusActiveModal();
                return;
            }

            if (Visible)
            {
                HidePopup();
                return;
            }

            if (unchecked((uint)(Environment.TickCount - _lastDeactivateTicks)) < 250u)
                return;

            ShowPopup();
        }

        public void ShowPopup()
        {
            if (_modalOpen)
            {
                FocusActiveModal();
                return;
            }

            PositionAboveTray();
            RefreshHardwareStateAsync(true);
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            ActiveControl = null;
            Activate();
            BringToFront();
            if (_settings.GetCategories().AnyEcPollingNeeded)
                _refreshTimer.Start();
            else
                _refreshTimer.Stop();
        }

        private void HidePopup()
        {
            if (_modalOpen) return;
            _refreshTimer.Stop();
            Hide();
            UiTheme.TrimWorkingSet();
        }

        private void PositionAboveTray()
        {
            Point cursor = Cursor.Position;
            Screen scr = Screen.FromPoint(cursor) ?? Screen.PrimaryScreen;
            Rectangle wa = scr.WorkingArea;
            Rectangle bounds = scr.Bounds;
            int margin = S(12);

            int x = (wa.Left > bounds.Left)
                ? wa.Left + margin
                : wa.Right - Width - margin;
            int y = (wa.Top > bounds.Top)
                ? wa.Top + margin
                : wa.Bottom - Height - margin;

            x = Math.Max(wa.Left + margin, Math.Min(wa.Right - Width - margin, x));
            y = Math.Max(wa.Top + margin, Math.Min(wa.Bottom - Height - margin, y));
            Location = new Point(x, y);
        }

        private void SetStatus(string msg, bool warn)
        {
            _lblStatusMsg.Text = msg;
            _lblStatusMsg.ForeColor = warn ? AccentAmber : TextMuted;
        }

        private void RefreshHardwareStateAsync(bool includeGpuMux)
        {
            if (includeGpuMux)
                Interlocked.Exchange(ref _pendingGpuMuxRead, 1);

            if (Interlocked.CompareExchange(ref _refreshInFlight, 1, 0) != 0) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    UiCategorySettings cats = _settings.GetCategories();
                    bool requestedGpu = Interlocked.Exchange(ref _pendingGpuMuxRead, 0) == 1;
                    bool readGpu = requestedGpu && cats.ShowGpuMux;
                    EcSnapshot snap = (_acpi != null && cats.AnyEcPollingNeeded) ? _acpi.ReadSnapshot(cats) : null;

                    FirmwareGpuInfo gpu = null;
                    string gpuErr = null;
                    if (readGpu)
                    {
                        gpu = FirmwareGpuSwitch.Read(out gpuErr);
                    }
                    DgpuStatus dgpu = cats.ShowGpuMux ? DgpuSleepController.GetStatus() : null;

                    if (!IsDisposed && IsHandleCreated)
                    {
                        try { BeginInvoke((Action)(() => RenderHardwareState(snap, cats, readGpu, gpu, gpuErr, dgpu))); }
                        catch { }
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _refreshInFlight, 0);
                    if (Interlocked.CompareExchange(ref _pendingGpuMuxRead, 0, 0) == 1 && !IsDisposed)
                    {
                        RefreshHardwareStateAsync(false);
                    }
                }
            });
        }

        private void RenderHardwareState(EcSnapshot s, UiCategorySettings cats, bool updatedGpu, FirmwareGpuInfo gpu, string gpuErr, DgpuStatus dgpu)
        {
            if (IsDisposed) return;

            if (updatedGpu)
            {
                _cachedGpuInfo = gpu;
                _cachedGpuErr = gpuErr;
            }
            if (dgpu != null)
            {
                _cachedDgpuStatus = dgpu;
            }

            if (_acpi != null && s != null)
            {
                if (cats.ShowLiveTelemetry)
                {
                    string wattStr = Math.Abs(s.BatteryWatts) < 0.1
                        ? "Idle (0 W)"
                        : (s.BatteryWatts > 0 ? string.Format("+{0:F1} W", s.BatteryWatts) : string.Format("{0:F1} W", s.BatteryWatts));
                    string healthStr = s.BatteryHealthPct > 0 ? string.Format("Health {0:F1}%", s.BatteryHealthPct) : "Health --%";
                    string batLine = string.Format("Battery {0}% ({1})  •  {2}  •  {3}",
                        s.BatteryPercent, s.AcOnline ? "AC" : "DC", wattStr, healthStr);

                    int? cpuT = s.CpuTempC > 0 ? (int?)s.CpuTempC : null;
                    int? gpuT = s.GpuTempC > 0 ? (int?)s.GpuTempC : null;
                    _telemetryCard.UpdateReadings(cpuT, gpuT, s.CpuFanRpm, s.GpuFanRpm, 0, batLine, _acpi.IsSingleFanModel);
                }

                bool canWrite = _acpi.CanWrite;

                if (cats.ShowPerformanceModes)
                {
                    int modeIdx = -1;
                    string modeDesc = "Reading power mode...";
                    if (s.ShiftMode == ShiftMode.Extreme || s.ShiftMode == ShiftMode.Sport)
                    {
                        modeIdx = 0;
                        modeDesc = "Full power limits for gaming and heavy workloads.";
                    }
                    else if (s.ShiftMode == ShiftMode.Balanced)
                    {
                        if (s.FanMode == FanMode.Silent && !s.CoolerBoost)
                        {
                            modeIdx = 2;
                            modeDesc = "Quiet operation with reduced fan noise.";
                        }
                        else
                        {
                            modeIdx = 1;
                            modeDesc = "Balanced power limits for everyday work.";
                        }
                    }
                    else if (s.ShiftMode == ShiftMode.Eco)
                    {
                        modeIdx = 3;
                        modeDesc = "Reduced power limits for longer battery life.";
                    }
                    _segMode.SelectedIndex = modeIdx;
                    _segMode.Enabled = canWrite;
                    _lblModeDesc.Text = modeDesc;
                }

                if (cats.ShowFansCooling)
                {
                    StyleButton(_btnFanAuto, s.FanMode == FanMode.Auto && !s.CoolerBoost, AccentBlue);
                    StyleButton(_btnFanSilent, s.FanMode == FanMode.Silent && !s.CoolerBoost, AccentGreen);
                    StyleButton(_btnCoolerBoost, s.CoolerBoost, AccentRed);
                    _btnFanAuto.Enabled = _btnFanSilent.Enabled = _btnCoolerBoost.Enabled = canWrite;
                }

                if (cats.ShowFansCooling || cats.ShowCustomFanCurves)
                {
                    _lastCustomFanActive = s.FanMode == FanMode.Advanced && !s.CoolerBoost;
                    if (cats.AnyFansPower)
                    {
                        bool compactRow = cats.ShowKeyboardRgb && cats.AnyExtra;
                        _btnFansPower.Text = GetFansPowerButtonLabel(cats, _lastCustomFanActive, compactRow);
                        StyleButton(_btnFansPower, cats.ShowCustomFanCurves && _lastCustomFanActive, AccentBlue);
                    }
                }

                if (cats.ShowBatteryLimit)
                {
                    if (s.ChargeLimitPct >= 50 && s.ChargeLimitPct <= 100 && !_sliderBat.IsDragging)
                    {
                        _lblBatLimit.Text = "Limit: " + s.ChargeLimitPct + "%";
                        _sliderBat.SetValueSilently(s.ChargeLimitPct);
                        _sliderBat.SetAccentColor(s.ChargeLimitPct <= 65 ? AccentGreen : (s.ChargeLimitPct <= 85 ? AccentBlue : AccentAmber));

                        StyleButton(_btnBat60, s.ChargeLimitPct == 60, AccentGreen);
                        StyleButton(_btnBat80, s.ChargeLimitPct == 80, AccentBlue);
                        StyleButton(_btnBat100, s.ChargeLimitPct == 100, AccentAmber);
                    }
                    _btnBat60.Enabled = _btnBat80.Enabled = _btnBat100.Enabled = _sliderBat.Enabled = canWrite;
                }
            }

            if (cats.ShowGpuMux)
            {
                bool hasDgpu = _cachedDgpuStatus != null && _cachedDgpuStatus.Found;
                bool dgpuSleeping = hasDgpu && _cachedDgpuStatus.IsSleeping;

                if (_cachedGpuInfo != null)
                {
                    string curName = FormatGpuModeName(_cachedGpuInfo.Current);
                    string reqName = FormatGpuModeName(_cachedGpuInfo.Requested);
                    if (_cachedGpuInfo.SwitchPending)
                    {
                        _lblGpuStatus.Text = string.Format("Active: {0}  →  Pending: {1} (Shut down to apply)", curName, reqName);
                        _lblGpuStatus.ForeColor = AccentAmber;
                    }
                    else if (!_cachedGpuInfo.SwitchSupported)
                    {
                        string dgpuText = hasDgpu
                            ? (dgpuSleeping ? "dGPU Sleeping (iGPU Only)" : "dGPU Awake (" + curName + ")")
                            : ("Active: " + curName);
                        _lblGpuStatus.Text = dgpuText + "  •  No MUX switch";
                        _lblGpuStatus.ForeColor = dgpuSleeping ? AccentGreen : TextMuted;
                    }
                    else
                    {
                        _lblGpuStatus.Text = hasDgpu && dgpuSleeping
                            ? "Active: " + curName + "  •  dGPU Sleeping (iGPU Only)"
                            : "Active: " + curName;
                        _lblGpuStatus.ForeColor = (hasDgpu && dgpuSleeping) ? AccentGreen : TextMuted;
                    }

                    bool canMux = !_gpuSwitchInProgress && _cachedGpuInfo.SwitchSupported && _acpi != null && _acpi.CanWrite;
                    _btnGpuHybrid.Enabled = canMux;
                    _btnGpuDiscrete.Enabled = canMux && _cachedGpuInfo.DiscreteSupported;
                    _btnGpuIntegrated.Enabled = canMux && _cachedGpuInfo.IntegratedSupported;

                    StyleButton(_btnGpuHybrid, _cachedGpuInfo.Requested == FirmwareGpuMode.Hybrid, AccentBlue);
                    StyleButton(_btnGpuDiscrete, _cachedGpuInfo.Requested == FirmwareGpuMode.Discrete, AccentRed);
                    StyleButton(_btnGpuIntegrated, _cachedGpuInfo.Requested == FirmwareGpuMode.Integrated, AccentGreen);
                }
                else
                {
                    _lblGpuStatus.Text = hasDgpu
                        ? (dgpuSleeping ? "dGPU Sleeping (iGPU Only)" : "dGPU Awake (iGPU + dGPU)")
                        : (_cachedGpuErr ?? "GPU MUX not available.");
                    _lblGpuStatus.ForeColor = (hasDgpu && dgpuSleeping) ? AccentGreen : AccentAmber;
                    _btnGpuHybrid.Enabled = _btnGpuDiscrete.Enabled = _btnGpuIntegrated.Enabled = false;
                }

                _btnDgpuSleep.Enabled = hasDgpu && !_dgpuToggleInProgress && !_gpuSwitchInProgress;
                if (_dgpuToggleInProgress)
                {
                    _btnDgpuSleep.Text = "Switching dGPU...";
                }
                else if (hasDgpu)
                {
                    _btnDgpuSleep.Text = dgpuSleeping
                        ? "dGPU Sleep: ON  (iGPU Only — Click to Wake)"
                        : "dGPU Sleep: OFF  (Click to Put dGPU to Sleep)";
                }
                else
                {
                    _btnDgpuSleep.Text = "dGPU Sleep: Unavailable (No Discrete GPU)";
                }
                StyleButton(_btnDgpuSleep, dgpuSleeping, AccentGreen);
            }
        }

        private void ApplyUnifiedMode(int idx)
        {
            if (_acpi == null || !_acpi.CanWrite) return;
            bool ok = false;
            string name = "";
            switch (idx)
            {
                case 0: // Extreme
                    ok = _acpi.SetShiftMode(ShiftMode.Extreme);
                    if (ok && _acpi.ReadSnapshot().FanMode == FanMode.Silent)
                        _acpi.RestoreAutoFanMode(FanMode.Auto);
                    name = "Extreme";
                    break;
                case 1: // Balanced
                    ok = _acpi.SetShiftMode(ShiftMode.Balanced);
                    if (ok && _acpi.ReadSnapshot().FanMode == FanMode.Silent)
                        _acpi.RestoreAutoFanMode(FanMode.Auto);
                    name = "Balanced";
                    break;
                case 2: // Silent
                    ok = _acpi.SetShiftMode(ShiftMode.Balanced) && _acpi.RestoreAutoFanMode(FanMode.Silent);
                    name = "Silent";
                    break;
                case 3: // Battery (Eco)
                    ok = _acpi.SetShiftMode(ShiftMode.Eco);
                    if (ok && _acpi.ReadSnapshot().FanMode == FanMode.Silent)
                        _acpi.RestoreAutoFanMode(FanMode.Auto);
                    name = "Battery";
                    break;
            }
            ModeTuningProfile mp = _settings.GetModeProfile(idx);
            string extra = mp.Enabled
                ? string.Format(" ({0}W/{1}W, EPP {2}%{3})", mp.Pl1Watts, mp.Pl2Watts, mp.EppPct, mp.DgpuSleep ? ", dGPU Sleep" : "")
                : (mp.DgpuSleep ? " (dGPU Sleep)" : "");
            SetStatus(ok ? "Mode set to " + name + extra + "." : "Failed to set mode.", !ok);
            if (ok) ApplyModeProfileAsync(idx, false);
            RefreshHardwareStateAsync(false);
        }

        private void ApplyFanMode(FanMode mode)
        {
            if (_acpi == null || !_acpi.CanWrite) return;
            bool ok = (mode == FanMode.Auto || mode == FanMode.Silent)
                ? _acpi.RestoreAutoFanMode(mode)
                : (_acpi.SetCoolerBoost(false) && _acpi.SetFanMode(mode));
            if (ok && (mode == FanMode.Auto || mode == FanMode.Silent))
            {
                _settings.ClearCustomFanAutoApply();
                string ignoreErr;
                _settings.Save(out ignoreErr);
            }
            SetStatus(ok ? "Fan mode set to " + mode + "." : "Failed to set fan mode.", !ok);
            RefreshHardwareStateAsync(false);
        }

        private void ToggleCoolerBoost()
        {
            if (_acpi == null || !_acpi.CanWrite) return;
            byte? cb = _acpi.ReadEc(MsiAcpi.RegCoolerBoost);
            bool currentlyOn = cb.HasValue && ((cb.Value & 0x80) != 0);
            bool target = !currentlyOn;
            bool ok = _acpi.SetCoolerBoost(target);
            SetStatus(ok ? ("Cooler Boost " + (target ? "ON" : "OFF") + ".") : "Failed to toggle Cooler Boost.", !ok);
            RefreshHardwareStateAsync(false);
        }

        private void ApplyBatteryLimit(int pct)
        {
            if (_acpi == null || !_acpi.CanWrite) return;
            bool ok = _acpi.SetChargeLimit(pct);
            SetStatus(ok ? string.Format("Battery charge limit set to {0}% (saved in EC).", pct) : "Failed to set battery charge limit.", !ok);
            RefreshHardwareStateAsync(false);
        }

        private void TurnOffKeyboardRgb()
        {
            if (_rgb == null || !_rgb.IsSupported)
            {
                SetStatus("No MysticLight USB keyboard detected.", true);
                return;
            }

            KeyboardRgbSettings cur = _settings.GetRgbSettings();
            Color col = Color.FromArgb((cur.ColorRgb >> 16) & 0xFF, (cur.ColorRgb >> 8) & 0xFF, cur.ColorRgb & 0xFF);
            string hwErr;
            bool ok = _rgb.Apply(KeyboardRgbMode.Off, col, cur.BrightnessPct, cur.Speed, true, out hwErr);
            if (!ok)
            {
                SetStatus("Keyboard RGB error: " + hwErr, true);
                return;
            }

            _settings.UpdateRgbPreferences(KeyboardRgbMode.Off, cur.ColorRgb, cur.BrightnessPct, cur.Speed);
            string saveErr;
            _settings.Save(out saveErr);
            SetStatus("Keyboard RGB turned OFF (saved to keyboard flash).", false);
        }

        private static string FormatGpuModeName(FirmwareGpuMode m)
        {
            return m == FirmwareGpuMode.Hybrid ? "MSHybrid" : m.ToString();
        }

        private void ToggleDgpuSleepAsync()
        {
            if (_dgpuToggleInProgress || _gpuSwitchInProgress) return;
            bool targetSleep = _cachedDgpuStatus == null || !_cachedDgpuStatus.IsSleeping;
            _dgpuToggleInProgress = true;
            _btnDgpuSleep.Enabled = false;
            _btnDgpuSleep.Text = targetSleep ? "Putting dGPU to sleep..." : "Waking dGPU...";
            SetStatus(targetSleep ? "Putting discrete GPU to sleep (iGPU only)..." : "Waking discrete GPU...", false);

            ThreadPool.QueueUserWorkItem(delegate
            {
                string err;
                bool ok = DgpuSleepController.SetSleep(targetSleep, out err);
                DgpuStatus latest = DgpuSleepController.GetStatus();
                if (!IsDisposed && IsHandleCreated)
                {
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            _dgpuToggleInProgress = false;
                            _cachedDgpuStatus = latest;
                            if (IsDisposed) return;
                            if (!ok)
                            {
                                SetStatus(err ?? "Failed to change dGPU sleep state.", true);
                            }
                            else
                            {
                                SetStatus(targetSleep ? "dGPU sleeping (iGPU only)." : "dGPU awake (MSHybrid active).", false);
                            }
                            RefreshHardwareStateAsync(false);
                        }));
                    }
                    catch { }
                }
            });
        }

        private void RequestGpuSwitch(FirmwareGpuMode targetMode)
        {
            if (_modalOpen || _gpuSwitchInProgress) return;

            string readErr;
            FirmwareGpuInfo info = FirmwareGpuSwitch.Read(out readErr);
            if (info == null)
            {
                SetStatus(readErr ?? "Cannot read firmware GPU mode.", true);
                return;
            }

            string curLabel = FormatGpuModeName(info.Current);
            string targetLabel = FormatGpuModeName(targetMode);

            if (info.Current == targetMode && info.Requested == targetMode)
            {
                SetStatus("Already in " + targetLabel + " mode.", false);
                return;
            }

            if (info.Requested == targetMode)
            {
                DialogResult shutNow;
                _modalOpen = true;
                try
                {
                    shutNow = MessageBox.Show(
                        this,
                        string.Format(
                            "GPU MUX switch to {0} is already staged for your next cold shutdown.\n\nShut down now to apply it?",
                            targetLabel),
                        "GPU MUX Switch Pending",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question);
                }
                finally
                {
                    _modalOpen = false;
                }
                if (shutNow == DialogResult.Yes)
                {
                    FirmwareGpuSwitch.ShutDownToApply();
                }
                return;
            }

            bool fastStartupOn = FirmwareGpuSwitch.IsFastStartupEnabled();
            string fastNote = fastStartupOn
                ? "\n\nNOTE: Windows Fast Startup is currently ENABLED. Clicking YES performs a true cold shutdown automatically; if you click NO, use 'Shift + Shut down' later so Windows does not hybrid-hibernate."
                : "";

            _modalOpen = true;
            DialogResult confirm;
            try
            {
                confirm = MessageBox.Show(
                    this,
                    string.Format(
                        "Switch GPU MUX mode from {0} to {1}?\n\n" +
                        "A full cold shutdown is required for the firmware to apply this switch.\n\n" +
                        "Click YES to stage the switch and shut down now,\n" +
                        "NO to stage it for your next cold shutdown, or CANCEL to abort.{2}",
                        curLabel, targetLabel, fastNote),
                    "Confirm GPU MUX Switch",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Question);
            }
            finally
            {
                _modalOpen = false;
            }

            if (confirm == DialogResult.Cancel) return;

            _gpuSwitchInProgress = true;
            _btnGpuHybrid.Enabled = _btnGpuDiscrete.Enabled = _btnGpuIntegrated.Enabled = false;
            SetStatus("Staging GPU MUX switch to " + targetLabel + "...", false);

            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = FirmwareGpuSwitch.RequestMode(targetMode, _acpi);
                bool dispatched = false;
                if (!IsDisposed && IsHandleCreated)
                {
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            _gpuSwitchInProgress = false;
                            if (IsDisposed) return;

                            if (err != null)
                            {
                                _modalOpen = true;
                                try { MessageBox.Show(this, err, "GPU MUX Switch Failed", MessageBoxButtons.OK, MessageBoxIcon.Error); }
                                finally { _modalOpen = false; }
                                SetStatus(err, true);
                                RefreshHardwareStateAsync(true);
                                return;
                            }

                            RefreshHardwareStateAsync(true);
                            if (confirm == DialogResult.Yes)
                            {
                                FirmwareGpuSwitch.ShutDownToApply();
                            }
                            else
                            {
                                SetStatus(
                                    fastStartupOn
                                        ? ("Staged " + targetLabel + " — Fast Startup is ON, use Shift+Shut down to apply.")
                                        : ("Staged " + targetLabel + " — shut down completely to apply."),
                                    fastStartupOn);
                            }
                        }));
                        dispatched = true;
                    }
                    catch { }
                }
                if (!dispatched)
                {
                    _gpuSwitchInProgress = false;
                }
            });
        }

        private void ExitApp()
        {
            if (_gpuSwitchInProgress)
            {
                SetStatus("Wait for GPU MUX switch handshake to finish before quitting.", true);
                return;
            }
            if (_modalOpen)
            {
                FocusActiveModal();
                if (_activeModal != null && !_activeModal.IsDisposed)
                {
                    _activeModal.Close();
                }
                if (_modalOpen) return;
            }
            _allowClose = true;
            Close();
        }

        private static string QueryModelName()
        {
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Model FROM Win32_ComputerSystem"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementBaseObject obj in col)
                    {
                        using (obj)
                        {
                            return (obj["Model"] as string ?? "MSI Laptop").Trim();
                        }
                    }
                }
            }
            catch { }
            return "MSI Laptop";
        }

        private static Icon CreateTrayIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var bg = new SolidBrush(AccentRed))
                    g.FillEllipse(bg, 2, 2, 28, 28);
                using (var f = new Font("Segoe UI", 16f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString("M", f, Brushes.White, new RectangleF(1, 2, 30, 29), sf);

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }
    }

    public static class StartupTask
    {
        private const string TaskName = "M-Helper";
        private const string LegacyTaskName = "MHelperStartup";
        private static readonly SecurityIdentifier TrustedInstallerSid =
            new SecurityIdentifier("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");
        private static readonly SecurityIdentifier CreatorOwnerSid =
            new SecurityIdentifier("S-1-3-0");

        private const uint WriteOrMutateMask = 0x500D0156u;

        public static string ProtectedInstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "M-Helper"); }
        }

        public static bool IsDirectoryAdminOnlyWritable(string dirPath)
        {
            if (string.IsNullOrEmpty(dirPath) || !Directory.Exists(dirPath))
                return false;

            try
            {
                string fullDir = Path.GetFullPath(dirPath).TrimEnd('\\');
                string pf = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)).TrimEnd('\\');
                string win = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows)).TrimEnd('\\');

                string requiredRoot = null;
                if (fullDir.Equals(pf, StringComparison.OrdinalIgnoreCase) ||
                    fullDir.StartsWith(pf + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    requiredRoot = pf;
                }
                else if (fullDir.Equals(win, StringComparison.OrdinalIgnoreCase) ||
                         fullDir.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    requiredRoot = win;
                }
                else
                {
                    return false;
                }

                string cur = fullDir;
                while (!string.IsNullOrEmpty(cur))
                {
                    if (AppSettings.IsReparsePointOrSymlink(cur))
                        return false;
                    if (!HasOnlyAdminWriteAces(Directory.GetAccessControl(cur)))
                        return false;
                    if (cur.Equals(requiredRoot, StringComparison.OrdinalIgnoreCase))
                        break;
                    cur = Path.GetDirectoryName(cur);
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static bool HasOnlyAdminWriteAces(FileSystemSecurity sec)
        {
            if (sec == null) return false;
            var adminSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

            var owner = sec.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            if (owner == null || (!owner.Equals(adminSid) && !owner.Equals(systemSid) && !owner.Equals(TrustedInstallerSid)))
                return false;

            AuthorizationRuleCollection rules = sec.GetAccessRules(true, true, typeof(SecurityIdentifier));
            bool sawAdminOrSystemAllow = false;

            foreach (FileSystemAccessRule rule in rules)
            {
                if (rule.AccessControlType != AccessControlType.Allow) continue;
                var sid = rule.IdentityReference as SecurityIdentifier;
                if (sid == null) return false;

                uint mask = unchecked((uint)rule.FileSystemRights);
                if (sid.Equals(adminSid) || sid.Equals(systemSid) || sid.Equals(TrustedInstallerSid))
                {
                    if ((mask & WriteOrMutateMask) != 0) sawAdminOrSystemAllow = true;
                    continue;
                }
                if (sid.Equals(CreatorOwnerSid))
                    continue;

                if ((mask & WriteOrMutateMask) != 0)
                    return false;
            }

            return sawAdminOrSystemAllow;
        }

        internal static void ApplyProtectedFileAcl(string filePath)
        {
            var sec = new FileSecurity();
            sec.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            sec.SetAccessRuleProtection(true, false);
            sec.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl,
                AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl,
                AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.ReadAndExecute,
                AccessControlType.Allow));
            File.SetAccessControl(filePath, sec);
        }

        public static string InstallCopyToProgramFiles(out string installedExePath)
        {
            installedExePath = null;
            try
            {
                string targetDir = ProtectedInstallDir;
                if (AppSettings.IsReparsePointOrSymlink(targetDir))
                    return "Refusing to install into reparse point / junction '" + targetDir + "'.";

                AppSettings.EnsureProtectedConfigDirectory(targetDir);

                string srcExe = typeof(StartupTask).Assembly.Location;
                string dstExe = Path.Combine(targetDir, "M-Helper.exe");
                if (AppSettings.IsReparsePointOrSymlink(srcExe) || AppSettings.IsReparsePointOrSymlink(dstExe))
                    return "Refusing to copy across a reparse point / symlink.";

                if (!string.Equals(Path.GetFullPath(srcExe), Path.GetFullPath(dstExe), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(srcExe, dstExe, true);
                }
                if (File.Exists(dstExe))
                {
                    ApplyProtectedFileAcl(dstExe);
                }

                string dstMod = Path.Combine(targetDir, "RyzenSMU.bin");
                if (AppSettings.IsReparsePointOrSymlink(dstMod))
                    return "Refusing to overwrite reparse point / symlink at '" + dstMod + "'.";

                string modStatus;
                byte[] verifiedModBytes = RyzenSmuController.ReadVerifiedModuleBytes(out modStatus);
                if (verifiedModBytes != null && !string.Equals(Path.GetFullPath(RyzenSmuController.ModulePath), Path.GetFullPath(dstMod), StringComparison.OrdinalIgnoreCase))
                {
                    File.WriteAllBytes(dstMod, verifiedModBytes);
                    ApplyProtectedFileAcl(dstMod);
                }

                string dstIntelMod = Path.Combine(targetDir, "IntelMSR.bin");
                if (AppSettings.IsReparsePointOrSymlink(dstIntelMod))
                    return "Refusing to overwrite reparse point / symlink at '" + dstIntelMod + "'.";

                string intelModStatus;
                byte[] verifiedIntelBytes = IntelMsrController.ReadVerifiedModuleBytes(out intelModStatus);
                if (verifiedIntelBytes != null && !string.Equals(Path.GetFullPath(IntelMsrController.ModulePath), Path.GetFullPath(dstIntelMod), StringComparison.OrdinalIgnoreCase))
                {
                    File.WriteAllBytes(dstIntelMod, verifiedIntelBytes);
                    ApplyProtectedFileAcl(dstIntelMod);
                }

                string dstMchMod = Path.Combine(targetDir, "IntelMCHBAR.bin");
                if (AppSettings.IsReparsePointOrSymlink(dstMchMod))
                    return "Refusing to overwrite reparse point / symlink at '" + dstMchMod + "'.";
                string mchModStatus;
                byte[] verifiedMchBytes = IntelMsrController.ReadVerifiedMchbarModuleBytes(out mchModStatus);
                if (verifiedMchBytes != null && !string.Equals(Path.GetFullPath(IntelMsrController.MchbarModulePath), Path.GetFullPath(dstMchMod), StringComparison.OrdinalIgnoreCase))
                {
                    File.WriteAllBytes(dstMchMod, verifiedMchBytes);
                    ApplyProtectedFileAcl(dstMchMod);
                }

                installedExePath = dstExe;
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        private static string UnescapeXmlText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            SecurityElement parsed = SecurityElement.FromString("<x>" + raw + "</x>");
            return parsed != null && parsed.Text != null ? parsed.Text : raw;
        }

        internal static bool ParseAndValidateTaskXml(string stdout, string expectedUserName, string expectedUserSid, out string cmdPath)
        {
            cmdPath = null;
            if (string.IsNullOrEmpty(stdout)) return false;

            // Reject disabled task or disabled trigger
            if (Regex.IsMatch(stdout, @"<Enabled>\s*false\s*</Enabled>", RegexOptions.IgnoreCase))
                return false;

            // Require HighestAvailable run level
            if (!Regex.IsMatch(stdout, @"<RunLevel>\s*HighestAvailable\s*</RunLevel>", RegexOptions.IgnoreCase))
                return false;

            // Require single Command element
            MatchCollection cmdMatches = Regex.Matches(stdout, @"<Command>([^<]+)</Command>", RegexOptions.IgnoreCase);
            if (cmdMatches.Count != 1) return false;
            cmdPath = UnescapeXmlText(cmdMatches[0].Groups[1].Value).Trim().Trim('"');
            if (string.IsNullOrEmpty(cmdPath)) return false;

            // Require single Arguments element equal to --tray (blocks CLI flag tampering)
            MatchCollection argMatches = Regex.Matches(stdout, @"<Arguments>([^<]*)</Arguments>", RegexOptions.IgnoreCase);
            if (argMatches.Count != 1) return false;
            string argText = UnescapeXmlText(argMatches[0].Groups[1].Value).Trim();
            if (!string.Equals(argText, "--tray", StringComparison.Ordinal)) return false;

            // Verify Principal/Trigger UserId matches current user's account name or SID
            MatchCollection userMatches = Regex.Matches(stdout, @"<UserId>([^<]+)</UserId>", RegexOptions.IgnoreCase);
            if (userMatches.Count == 0) return false;
            for (int i = 0; i < userMatches.Count; i++)
            {
                string uid = UnescapeXmlText(userMatches[i].Groups[1].Value).Trim();
                bool matchesName = !string.IsNullOrEmpty(expectedUserName) && string.Equals(uid, expectedUserName, StringComparison.OrdinalIgnoreCase);
                bool matchesSid = !string.IsNullOrEmpty(expectedUserSid) && string.Equals(uid, expectedUserSid, StringComparison.OrdinalIgnoreCase);
                if (!matchesName && !matchesSid) return false;
            }

            return true;
        }

        public static bool IsEnabled()
        {
            string stdout;
            if (RunSchtasks("/Query /TN \"" + TaskName + "\" /XML", out stdout) != 0 || string.IsNullOrEmpty(stdout))
                return false;

            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                string expectedName = id != null ? id.Name : "";
                string expectedSid = id != null && id.User != null ? id.User.Value : "";

                string cmdPath;
                if (!ParseAndValidateTaskXml(stdout, expectedName, expectedSid, out cmdPath))
                    return false;

                if (!File.Exists(cmdPath) || AppSettings.IsReparsePointOrSymlink(cmdPath)) return false;
                string dir = Path.GetDirectoryName(cmdPath);
                if (!IsDirectoryAdminOnlyWritable(dir)) return false;
                return HasOnlyAdminWriteAces(File.GetAccessControl(cmdPath));
            }
            catch
            {
                return false;
            }
        }

        private static bool TryHashBoundedFile(string path, long maxBytes, out long length, out string shaHex)
        {
            length = 0;
            shaHex = null;
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    long len = fs.Length;
                    if (len <= 0 || len > maxBytes)
                        return false;
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                    {
                        byte[] buf = new byte[32768];
                        long total = 0;
                        int read;
                        while ((read = fs.Read(buf, 0, buf.Length)) > 0)
                        {
                            total += read;
                            if (total > maxBytes) return false;
                            sha.TransformBlock(buf, 0, read, null, 0);
                        }
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                        byte[] hash = sha.Hash;
                        var sb = new StringBuilder(hash.Length * 2);
                        for (int i = 0; i < hash.Length; i++)
                            sb.Append(hash[i].ToString("X2"));
                        length = total;
                        shaHex = sb.ToString();
                        return true;
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool IsInstalledBinaryOutdated()
        {
            try
            {
                if (!IsEnabled()) return false;
                string curExe = typeof(StartupTask).Assembly.Location;
                string dstExe = Path.Combine(ProtectedInstallDir, "M-Helper.exe");
                if (!File.Exists(curExe) || !File.Exists(dstExe)) return false;
                if (AppSettings.IsReparsePointOrSymlink(curExe) || AppSettings.IsReparsePointOrSymlink(dstExe))
                    return true;
                if (string.Equals(Path.GetFullPath(curExe), Path.GetFullPath(dstExe), StringComparison.OrdinalIgnoreCase))
                    return false;

                const long MaxExeSizeBytes = 16L * 1024L * 1024L;
                long curLen, dstLen;
                string curHash, dstHash;
                if (!TryHashBoundedFile(curExe, MaxExeSizeBytes, out curLen, out curHash) ||
                    !TryHashBoundedFile(dstExe, MaxExeSizeBytes, out dstLen, out dstHash))
                    return true;
                if (curLen != dstLen)
                    return true;
                return !string.Equals(curHash, dstHash, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static string SetEnabled(bool enable, string targetExePath)
        {
            string unused;
            RunSchtasks("/Delete /TN \"" + LegacyTaskName + "\" /F", out unused);

            if (!enable)
            {
                RunSchtasks("/Delete /TN \"" + TaskName + "\" /F", out unused);
                return null;
            }

            string exe = !string.IsNullOrEmpty(targetExePath) ? targetExePath : typeof(StartupTask).Assembly.Location;
            string workDir = Path.GetDirectoryName(exe) ?? "";

            if (!IsDirectoryAdminOnlyWritable(workDir))
            {
                return "Refusing to register the no-UAC startup task: the folder " + workDir + " (or a folder above it) can be changed without admin rights.";
            }

            try
            {
                if (!File.Exists(exe) || AppSettings.IsReparsePointOrSymlink(exe) || !HasOnlyAdminWriteAces(File.GetAccessControl(exe)))
                {
                    return "Refusing to register the no-UAC startup task: " + exe + " can be changed without admin rights (owner or permissions). Run M-Helper from the folder you unzipped it to and turn Run on Startup on again.";
                }
            }
            catch (Exception ex)
            {
                return "Failed to verify executable ACLs: " + ex.Message;
            }

            string userId = WindowsIdentity.GetCurrent().Name;

            string xml =
                "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                "  <Triggers>\r\n" +
                "    <LogonTrigger>\r\n" +
                "      <Enabled>true</Enabled>\r\n" +
                "      <UserId>" + SecurityElement.Escape(userId) + "</UserId>\r\n" +
                "    </LogonTrigger>\r\n" +
                "  </Triggers>\r\n" +
                "  <Principals>\r\n" +
                "    <Principal id=\"Author\">\r\n" +
                "      <UserId>" + SecurityElement.Escape(userId) + "</UserId>\r\n" +
                "      <LogonType>InteractiveToken</LogonType>\r\n" +
                "      <RunLevel>HighestAvailable</RunLevel>\r\n" +
                "    </Principal>\r\n" +
                "  </Principals>\r\n" +
                "  <Settings>\r\n" +
                "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
                "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
                "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
                "    <AllowHardTerminate>true</AllowHardTerminate>\r\n" +
                "    <StartWhenAvailable>true</StartWhenAvailable>\r\n" +
                "    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\r\n" +
                "    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n" +
                "    <Enabled>true</Enabled>\r\n" +
                "    <Hidden>false</Hidden>\r\n" +
                "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
                "    <Priority>7</Priority>\r\n" +
                "  </Settings>\r\n" +
                "  <Actions Context=\"Author\">\r\n" +
                "    <Exec>\r\n" +
                "      <Command>" + SecurityElement.Escape(exe) + "</Command>\r\n" +
                "      <Arguments>--tray</Arguments>\r\n" +
                "      <WorkingDirectory>" + SecurityElement.Escape(workDir) + "</WorkingDirectory>\r\n" +
                "    </Exec>\r\n" +
                "  </Actions>\r\n" +
                "</Task>\r\n";

            string xmlPath = Path.Combine(workDir, "_task_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                using (var fs = new FileStream(xmlPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                using (var sw = new StreamWriter(fs, Encoding.Unicode))
                {
                    sw.Write(xml);
                    sw.Flush();
                }
                int code = RunSchtasks(string.Format("/Create /TN \"{0}\" /XML \"{1}\" /F", TaskName, xmlPath), out unused);
                return code == 0 ? null : "schtasks exited with code " + code;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
            finally
            {
                try { if (File.Exists(xmlPath)) File.Delete(xmlPath); } catch { }
            }
        }

        private static int RunSchtasks(string args, out string stdout)
        {
            stdout = "";
            try
            {
                bool captureOut = args.IndexOf("/Query", StringComparison.OrdinalIgnoreCase) >= 0;
                using (var p = new Process())
                {
                    p.StartInfo = new ProcessStartInfo(
                        Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args)
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false,
                        RedirectStandardOutput = captureOut,
                        WorkingDirectory = Environment.SystemDirectory
                    };

                    var sb = captureOut ? new StringBuilder() : null;
                    using (var eof = captureOut ? new ManualResetEvent(false) : null)
                    {
                        if (captureOut)
                        {
                            p.OutputDataReceived += (s, e) =>
                            {
                                if (e.Data == null)
                                {
                                    try { eof.Set(); } catch (ObjectDisposedException) { }
                                }
                                else
                                {
                                    lock (sb) { sb.AppendLine(e.Data); }
                                }
                            };
                        }

                        if (!p.Start()) return -1;
                        if (captureOut) p.BeginOutputReadLine();

                        if (!p.WaitForExit(5000))
                        {
                            try { p.Kill(); } catch { }
                            return -1;
                        }
                        if (captureOut)
                        {
                            eof.WaitOne(1000);
                            lock (sb) { stdout = sb.ToString(); }
                        }
                        return p.ExitCode;
                    }
                }
            }
            catch
            {
                return -1;
            }
        }
    }
}
