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
        public override Color ToolStripDropDownBackground { get { return Color.FromArgb(24, 26, 31); } }
        public override Color MenuBorder { get { return Color.FromArgb(56, 62, 74); } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color MenuItemSelected { get { return Color.FromArgb(58, 64, 78); } }
        public override Color SeparatorDark { get { return Color.FromArgb(56, 62, 74); } }
        public override Color SeparatorLight { get { return Color.FromArgb(56, 62, 74); } }
        public override Color ImageMarginGradientBegin { get { return Color.FromArgb(24, 26, 31); } }
        public override Color ImageMarginGradientMiddle { get { return Color.FromArgb(24, 26, 31); } }
        public override Color ImageMarginGradientEnd { get { return Color.FromArgb(24, 26, 31); } }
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

        // Submenu arrows: light on the dark menu (the default draws them black).
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item != null && !e.Item.Enabled ? TextDisabled : TextNormal;
            base.OnRenderArrow(e);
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
    /// CheckBox that stays readable when greyed out. WinForms ignores ForeColor on a disabled CheckBox and
    /// derives the text colour from the background, which is near-black on our dark windows.
    /// </summary>
    internal class DarkCheckBox : CheckBox
    {
        private static readonly Color DisabledText = Color.FromArgb(128, 135, 148);

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Enabled || Text.Length == 0) return;

            Size glyph = CheckBoxRenderer.GetGlyphSize(e.Graphics, System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedDisabled);
            var rest = new Rectangle(glyph.Width + 3, 0, Width - glyph.Width - 3, Height - 2);   // lines up with the enabled text
            using (var bg = new SolidBrush(BackColor)) e.Graphics.FillRectangle(bg, glyph.Width + 1, 0, Width - glyph.Width - 1, Height);
            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
            if (!UseMnemonic) flags |= TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics, Text, Font, rest, DisabledText, flags);
        }
    }

    /// <summary>
    /// Button whose greyed-out text stays readable on the dark windows. Flat WinForms buttons draw disabled text in a
    /// darker shade of the background (near black here) and ignore ForeColor, so the disabled text is drawn again in grey.
    /// </summary>
    internal sealed class DarkButton : Button
    {
        private static readonly Color DisabledText = Color.FromArgb(128, 135, 148);

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Enabled || Text.Length == 0) return;

            int b = Math.Max(1, FlatAppearance.BorderSize);
            var inner = new Rectangle(b, b, Width - 2 * b, Height - 2 * b);
            using (var bg = new SolidBrush(BackColor)) e.Graphics.FillRectangle(bg, inner);
            TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
            if (!UseMnemonic) flags |= TextFormatFlags.NoPrefix;
            // On a coloured (selected) button grey is too close to the colour: light text there.
            Color text = BackColor.GetBrightness() > 0.35f ? Color.FromArgb(225, 228, 235) : DisabledText;
            TextRenderer.DrawText(e.Graphics, Text, Font, inner, text, flags);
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
                Title = L.UiFont("Segoe UI Semibold", 13.5f * scale, FontStyle.Bold);
                SubWindowTitle = L.UiFont("Segoe UI Semibold", 11.5f * scale, FontStyle.Bold);
                MainBody = L.UiFont("Segoe UI", 9.5f * scale, FontStyle.Regular);
                DialogBody = L.UiFont("Segoe UI", 9.0f * scale, FontStyle.Regular);
                Semibold90 = L.UiFont("Segoe UI Semibold", 9.0f * scale, FontStyle.Regular);
                Semibold88 = L.UiFont("Segoe UI Semibold", 8.8f * scale, FontStyle.Regular);
                Semibold85 = L.UiFont("Segoe UI Semibold", 8.5f * scale, FontStyle.Regular);
                Semibold84 = L.UiFont("Segoe UI Semibold", 8.4f * scale, FontStyle.Regular);
                Semibold83 = L.UiFont("Segoe UI Semibold", 8.3f * scale, FontStyle.Regular);
                CardHeader = L.UiFont("Segoe UI Semibold", 7.8f * scale, FontStyle.Bold);
                Regular86 = L.UiFont("Segoe UI", 8.6f * scale, FontStyle.Regular);
                Regular85 = L.UiFont("Segoe UI", 8.5f * scale, FontStyle.Regular);
                Regular83 = L.UiFont("Segoe UI", 8.3f * scale, FontStyle.Regular);
                Regular82 = L.UiFont("Segoe UI", 8.2f * scale, FontStyle.Regular);
                Regular80 = L.UiFont("Segoe UI", 8.0f * scale, FontStyle.Regular);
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
    /// Supports click-to-seek, drag, keyboard arrows, and step snapping. Deliberately not the mouse wheel: a touchpad
    /// scroll over a slider would change a fan or power value by accident. The wheel goes on to the window, which scrolls.
    /// </summary>
    internal sealed class ModernSlider : Control
    {
        private static readonly Color TrackBg = Color.FromArgb(20, 22, 27);
        private static readonly Color TrackBorder = Color.FromArgb(56, 62, 74);
        private static readonly Color ThumbFill = Color.FromArgb(245, 247, 250);

        private int _min;
        private int _max = 100;
        private int _value = 50;
        private int _step = 1;
        private Color _accent = Color.FromArgb(59, 130, 246);
        private bool _hover;
        private bool _dragging;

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
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            int pad = Math.Max(8, Height / 2);
            int usable = Math.Max(1, Width - pad * 2);
            int trackH = Math.Max(6, Height / 4);
            int trackY = (Height - trackH) / 2;

            double ratio = (_value - _min) / (double)(_max - _min);
            int fillW = (int)Math.Round(ratio * usable);
            int thumbX = pad + fillW;
            int thumbR = Math.Max(6, (int)Math.Round(Height * 0.28));

            using (var trackBrush = new SolidBrush(TrackBg))
            using (var trackPen = new Pen(TrackBorder, 1f))
            {
                var trackRect = new Rectangle(pad, trackY, usable, trackH);
                g.FillRectangle(trackBrush, trackRect);
                g.DrawRectangle(trackPen, trackRect);
            }

            if (fillW > 0)
            {
                Color fillCol = Enabled ? _accent : Color.FromArgb(90, 96, 110);
                using (var fillBrush = new SolidBrush(fillCol))
                {
                    g.FillRectangle(fillBrush, pad, trackY, fillW, trackH);
                }
            }

            var thumbRect = new Rectangle(thumbX - thumbR, (Height / 2) - thumbR, thumbR * 2, thumbR * 2);
            Color ringCol = Enabled ? _accent : TrackBorder;
            using (var thumbBrush = new SolidBrush(Enabled ? ThumbFill : Color.FromArgb(140, 145, 155)))
            using (var ringPen = new Pen(ringCol, (_hover || _dragging) ? 2.2f : 1.5f))
            {
                g.FillEllipse(thumbBrush, thumbRect);
                g.DrawEllipse(ringPen, thumbRect);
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

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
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
        private static readonly Color FillNormal = Color.FromArgb(46, 51, 62);
        private static readonly Color FillHover = Color.FromArgb(58, 64, 78);
        private static readonly Color FillActive = Color.FromArgb(59, 130, 246);
        private static readonly Color FillActiveHover = Color.FromArgb(74, 142, 250);
        private static readonly Color BorderSubtle = Color.FromArgb(56, 62, 74);
        private static readonly Color TextPrimary = Color.FromArgb(242, 244, 248);
        private static readonly Color TextMuted = Color.FromArgb(148, 156, 170);
        private static readonly Color TextOnBlueMuted = Color.FromArgb(175, 224, 240, 255);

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

        public FontSizeToggleButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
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

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color bg = _isLarge ? (_hover ? FillActiveHover : FillActive) : (_hover ? FillHover : FillNormal);
            Color border = _isLarge ? FillActive : BorderSubtle;

            var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            using (var bgBrush = new SolidBrush(bg))
            using (var borderPen = new Pen(border, 1f))
            {
                g.FillRectangle(bgBrush, rect);
                g.DrawRectangle(borderPen, rect);
            }

            float smallPx = Math.Max(8.5f, Height * 0.43f);
            float largePx = Math.Max(12.5f, Height * 0.67f);
            float barH = Math.Max(2f, Height * 0.085f);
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

                Color cSmall = _isLarge ? TextOnBlueMuted : TextPrimary;
                Color cLarge = _isLarge ? Color.White : TextMuted;
                Color barCol = _isLarge ? Color.White : FillActive;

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

    /// <summary>
    /// The one tip window of all (i) badges, drawn by us. The Windows tooltip kept a clicked tip open next to the hover tip of
    /// another (i), left it on the desktop when M-Helper hid, and was sometimes wider than we measured it, so it ran over the
    /// screen edge (GitHub #24). Here one tip at a time, only while the mouse is on its (i), in the font it was measured with.
    /// UI thread only.
    /// </summary>
    internal sealed class InfoTip : Form
    {
        private static readonly Color Back = Color.FromArgb(38, 43, 53);
        private static readonly Color Edge = Color.FromArgb(78, 86, 102);
        private static readonly Color Fore = Color.FromArgb(242, 244, 248);
        private const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

        private static InfoTip _open;
        private static Control _owner;      // the (i) whose tip is open or about to open
        private static Form _window;        // the window that (i) is in, while its tip is open
        private static System.Windows.Forms.Timer _timer;        // first the short wait before a hover tip, then the check that the mouse is still there
        private static string _text;
        private static float _dpi;

        private readonly string[] _lines;
        private readonly int _pad, _lineH;

        private InfoTip(string text, Font font, float dpi, Rectangle area)
        {
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            ControlBox = false;
            BackColor = Back;
            Font = font;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);

            int margin = (int)Math.Round(4 * dpi);
            _pad = (int)Math.Round(8 * dpi);
            int maxText = Math.Min((int)Math.Round(380 * dpi), area.Width - 2 * (margin + _pad));
            _lines = InfoBadge.WrapTip(text, font, maxText).Split('\n');
            _lineH = TextRenderer.MeasureText("Ag", font, new Size(int.MaxValue, int.MaxValue), Flags).Height;
            int w = 0;
            foreach (string line in _lines) w = Math.Max(w, InfoBadge.TipWidth(line, font));
            Size = new Size(w + 2 * _pad, _lines.Length * _lineH + 2 * _pad);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00000008;   // NOACTIVATE | TOOLWINDOW | TOPMOST (M-Helper's windows are topmost)
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084) { m.Result = (IntPtr)(-1); return; }   // WM_NCHITTEST -> HTTRANSPARENT: the mouse goes through it
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Back);
            using (var pen = new Pen(Edge)) e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            for (int i = 0; i < _lines.Length; i++)
                TextRenderer.DrawText(e.Graphics, _lines[i], Font, new Point(_pad, _pad + i * _lineH), Fore, Flags);
        }

        internal static void Show(Control badge, string text, float dpi, int delayMs)
        {
            if (_owner == badge && _open != null) return;
            CloseOpen();
            _owner = badge;
            _text = text;
            _dpi = dpi;
            if (_timer == null)
            {
                _timer = new System.Windows.Forms.Timer();
                _timer.Tick += delegate { OnTick(); };
            }
            _timer.Stop();
            if (delayMs > 0) { _timer.Interval = delayMs; _timer.Start(); }
            else Open();
        }

        /// <summary>Closes the tip of this (i); another one's stays.</summary>
        internal static void Hide(Control badge)
        {
            if (_owner == badge) CloseOpen();
        }

        private static void OnTick()
        {
            if (!MouseOn(_owner)) CloseOpen();
            else if (_open == null) Open();
        }

        private static bool MouseOn(Control badge)
        {
            return badge != null && !badge.IsDisposed && badge.IsHandleCreated && badge.Visible
                && badge.RectangleToScreen(badge.ClientRectangle).Contains(Cursor.Position);
        }

        private static void Open()
        {
            Control badge = _owner;
            if (badge == null || badge.IsDisposed || !badge.IsHandleCreated || !badge.Visible) { CloseOpen(); return; }
            Rectangle area = Screen.FromControl(badge).WorkingArea;
            var tip = new InfoTip(_text, UiFonts.Regular85, _dpi, area);
            tip.Location = InfoBadge.TipLocation(badge.RectangleToScreen(badge.ClientRectangle), tip.Size, area, (int)Math.Round(4 * _dpi));
            _open = tip;
            _window = badge.FindForm();
            if (_window != null) _window.VisibleChanged += OnWindowVisibleChanged;   // a child gets no event when its window hides
            tip.Show();
            _timer.Interval = 200;   // a mouse-leave can get lost (scrolling, another window on top)
            _timer.Start();
        }

        private static void OnWindowVisibleChanged(object sender, EventArgs e)
        {
            CloseOpen();
        }

        private static void CloseOpen()
        {
            if (_timer != null) _timer.Stop();
            if (_window != null) _window.VisibleChanged -= OnWindowVisibleChanged;
            _window = null;
            _owner = null;
            InfoTip tip = _open;
            _open = null;
            if (tip != null) tip.Dispose();
        }
    }

    internal sealed class InfoBadge : Control
    {
        private static readonly Color BorderSubtle = Color.FromArgb(56, 62, 74);
        private static readonly Color AccentBlue = Color.FromArgb(59, 130, 246);
        private static readonly Color TextPrimary = Color.FromArgb(242, 244, 248);
        private static readonly Color TextMuted = Color.FromArgb(156, 163, 175);

        private bool _hover;

        public InfoBadge()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        private string _tipText;
        private float _tipDpi = 1f;

        /// <summary>The explanation behind the (i): while the mouse is on it, at once on a click.</summary>
        internal void SetTip(string text, float dpi)
        {
            _tipText = text;
            _tipDpi = dpi;
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (_tipText != null) InfoTip.Show(this, _tipText, _tipDpi, 0);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            InfoTip.Hide(this);
            base.OnHandleDestroyed(e);
        }

        /// <summary>Where a tip of this size goes (screen): under the badge, moved left / above it as far as the screen needs.</summary>
        internal static Point TipLocation(Rectangle badge, Size tip, Rectangle area, int gap)
        {
            int x = Math.Max(area.Left + gap, Math.Min(badge.Left + badge.Width / 2, area.Right - gap - tip.Width));
            int y = badge.Bottom + gap;
            if (y + tip.Height > area.Bottom - gap) y = Math.Max(area.Top + gap, badge.Top - gap - tip.Height);
            return new Point(x, y);
        }

        /// <summary>
        /// Breaks lines wider than maxWidth at spaces, or between characters in Chinese and Japanese (no spaces there).
        /// The rest of a "•" line is indented under its text.
        /// </summary>
        internal static string WrapTip(string text, Font font, int maxWidth)
        {
            var sb = new System.Text.StringBuilder();
            foreach (string line in (text ?? "").Split('\n'))
            {
                if (sb.Length > 0) sb.Append('\n');
                string indent = line.StartsWith("•", StringComparison.Ordinal) ? "   " : "";
                string cur = "";
                int i = 0;
                while (i < line.Length)
                {
                    int end = i;
                    // One unit: a word with the spaces after it, or a single CJK character with the punctuation that follows it.
                    if (IsCjk(line[end])) { end++; while (end < line.Length && NoLineStart(line[end])) end++; }
                    else while (end < line.Length && line[end] != ' ' && !IsCjk(line[end])) end++;
                    while (end < line.Length && line[end] == ' ') end++;
                    string unit = line.Substring(i, end - i);
                    i = end;
                    if (cur.Trim().Length > 0 && TipWidth(cur + unit.TrimEnd(), font) > maxWidth)
                    {
                        sb.Append(cur.TrimEnd()).Append('\n');
                        cur = indent;
                    }
                    cur += unit;
                }
                sb.Append(cur.TrimEnd());
            }
            return sb.ToString();
        }

        internal static int TipWidth(string s, Font font)
        {
            return TextRenderer.MeasureText(s, font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
        }

        // Korean is not here: it has spaces between its words.
        private static bool IsCjk(char c)
        {
            return (c >= '\u2E80' && c <= '\u9FFF') || (c >= '\uF900' && c <= '\uFAFF') || (c >= '\uFF00' && c <= '\uFFEF');
        }

        private static bool NoLineStart(char c)
        {
            return "、。，．：；！？）」』】》〉・ー%°".IndexOf(c) >= 0;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
            if (_tipText != null) InfoTip.Show(this, _tipText, _tipDpi, 150);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
            InfoTip.Hide(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            var rect = new Rectangle(1, 1, Math.Max(4, Width - 3), Math.Max(4, Height - 3));
            if (_hover)
            {
                using (var fill = new SolidBrush(Color.FromArgb(46, 56, 74)))
                    g.FillEllipse(fill, rect);
            }
            using (var pen = new Pen(_hover ? AccentBlue : BorderSubtle, 1.3f))
                g.DrawEllipse(pen, rect);

            TextRenderer.DrawText(
                g,
                "i",
                UiFonts.Semibold83,
                ClientRectangle,
                _hover ? TextPrimary : TextMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    public sealed partial class MainForm : Form
    {
        private static readonly Color BgWindow = Color.FromArgb(24, 26, 31);
        private static readonly Color BgCard = Color.FromArgb(34, 38, 46);
        private static readonly Color BgButton = Color.FromArgb(46, 51, 62);
        private static readonly Color BgButtonHover = Color.FromArgb(58, 64, 78);
        private static readonly Color BorderSubtle = Color.FromArgb(56, 62, 74);
        private static readonly Color TextPrimary = Color.FromArgb(242, 244, 248);
        private static readonly Color TextMuted = Color.FromArgb(156, 163, 175);
        private static readonly Color AccentBlue = Color.FromArgb(59, 130, 246);
        private static readonly Color AccentRed = Color.FromArgb(225, 29, 72);
        private static readonly Color AccentGreen = Color.FromArgb(16, 185, 129);
        private static readonly Color AccentAmber = Color.FromArgb(245, 158, 11);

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

        private static readonly string AllHiddenStatusText = L.T("All categories hidden — click '⚙ Settings' to enable modules.");

        private int _refreshInFlight;
        private int _refreshAgain;        // a refresh was asked for while one was running: run another after it
        private int _pendingGpuMuxRead;
        private bool _compactBtnRow;      // button row uses the short labels (set by ApplyCategoryLayout)
        private int _layoutHeight;        // client height the layout needs (the popup scrolls if the screen is smaller)
        private int _lastDeactivateTicks;
        private bool _allowClose;
        private bool _cleanedUp;
        private bool _modalOpen;
        private bool _gpuSwitchInProgress;
        private Form _activeModal;
        private bool _suppressStartupCheck;

        // Cached UEFI GPU MUX state (read on popup open & after switch, NOT every 2s tick)
        private FirmwareGpuInfo _cachedGpuInfo;
        private string _cachedGpuErr = L.T("Reading firmware...");

        // Header telemetry
        private Label _lblSubtitle;
        private Label _lblTempRpm;
        private Label _lblBatteryInfo;

        // Card containers (for dynamic category visibility & zero-gap reflow)
        private Panel _cardPerf;
        private Panel _cardFan;
        private Panel _cardGpu;
        private Panel _cardBat;

        // Performance Mode buttons
        private Button _btnEco;
        private Button _btnBalanced;
        private Button _btnExtreme;

        // Fan / Cooling buttons
        private Button _btnFanAuto;
        private Button _btnFanSilent;
        private Button _btnCoolerBoost;

        // GPU MUX buttons
        private Label _lblGpuStatus;
        private Button _btnGpuHybrid;
        private Button _btnGpuDiscrete;
        private Button _btnGpuIntegrated;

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
        private Button _btnHotkeys;
        private Button _btnGpu;
        private Button _btnOverlay;
        private ToolStripMenuItem _miGpu;
        private ToolStripMenuItem _miOverlay;
        private ToolStripMenuItem _miHotkeys;
        private HotkeyService _hotkeys;
        private HotkeyOsd _osd;
        private OvlHotkeyWindow _winKeyHotkey;   // only while its hotkey is on
        private volatile bool _micLedLit;
        private volatile bool _speakerLedLit;
        private MicMute.SpeakerWatch _speakerWatch;   // only while its light may be used
        private CheckBox _chkStartup;
        private Button _btnExit;
        private Label _lblStatusMsg;
        private Label _lnkUpdate;
        private string _updateTag;          // newer release found on GitHub, e.g. "v1.0.6"
        private bool _updateBusy;
        private string _updateLinkText = L.N("Check for updates");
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
            UiFit.Hook(this);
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
                Text = FitTrayTooltip("M-Helper " + Updater.VersionText.Replace("\n", ", ") + " (" + _modelName + ")"),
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
            RegisterSleepNotice();
            OledCare.Shared.Update(_settings);

            // First: a mode switch resets the CPU limits and the fan table, so those go on after it has settled.
            int tuneDelayMs = RestoreModeAtStartup() ? 2000 : 500;
            RyzenSnapshotSettings snap = _settings.GetSnapshot();
            IntelSnapshotSettings intelSnap = _settings.GetIntelSnapshot();
            UiCategorySettings initCats = _settings.GetCategories();
            if (snap.CrashGuardTriggered || intelSnap.CrashGuardTriggered)
            {
                SetStatus(L.T("Auto-apply off: PC crashed after CPU tuning."), true);
            }
            else
            {
                if (Updater.JustUpdated)
                {
                    SetStatus(L.F("Updated to v{0}.", Updater.CurrentVersion), false);
                    SetUpdateLink(L.N("Up to date"), false);
                    // Running from a folder other than Program Files: refresh the protected startup copy too.
                    if (StartupTask.IsInstalledBinaryOutdated())
                    {
                        string ignoredExe;
                        string copyErr = StartupTask.InstallCopyToProgramFiles(out ignoredExe);
                        SetStatus(copyErr == null
                            ? L.F("Updated to v{0} (startup copy too).", Updater.CurrentVersion)
                            : L.F("Updated, but the startup copy could not be refreshed: {0}", copyErr), copyErr != null);
                    }
                }
                else if (StartupTask.IsInstalledBinaryOutdated())
                {
                    SetStatus(L.T("Startup copy in Program Files is older — re-toggle Startup to update."), true);
                }
                // m-helper.ini put next to the exe by hand while Run on startup is on: the startup copy keeps its own settings.
                if (_settings.IsPortable && StartupTask.IsEnabled())
                    SetStatus(L.T("Portable mode: Run on startup still starts the Program Files copy, with its own settings. Turn Run on startup off."), true);
                if (snap.AutoApplyOnStartup && initCats.ShowRyzenTuning && _smu != null && _smu.IsCpuSupported)
                {
                    ScheduleAutoApplyRyzen(tuneDelayMs);
                }
                if (intelSnap.AutoApplyOnStartup && initCats.ShowRyzenTuning && _intel != null && _intel.IsCpuSupported)
                {
                    ScheduleAutoApplyIntel(tuneDelayMs);
                }
            }

            if (_settings.SettingsUnread)
                SetStatus(L.F("Your settings file could not be read, so these are the defaults. The old file is kept as {0}.", AppSettings.SettingsFileName + AppSettings.UnreadCopySuffix), true);

            CustomFanSettings initFans = _settings.GetCustomFanSettings();
            if (initFans.Enabled && initCats.ShowCustomFanCurves && _acpi != null && _acpi.CanWrite)
            {
                ScheduleAutoApplyCustomFan(tuneDelayMs);
            }
            ScheduleFanCheckCleanup(tuneDelayMs);
            ScheduleReapplyFnWinSwap(500);
            ScheduleReapplyKeyboardRgb(1500);

            _hotkeys = new HotkeyService(this);
            _hotkeys.KeyPressed += OnHotkeyPressed;
            ApplyHotkeyState();
            InitPowerFeatures();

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

        /// <summary>Sends the auto-applied CPU limits and the custom fan curve again (after a wake-up, or a mode switch that reset them).</summary>
        private void ScheduleAutoApplies(int delayMs)
        {
            RyzenSnapshotSettings snap = _settings.GetSnapshot();
            UiCategorySettings cats = _settings.GetCategories();
            if (snap.AutoApplyOnStartup && cats.ShowRyzenTuning && _smu != null && _smu.IsCpuSupported)
                ScheduleAutoApplyRyzen(delayMs);
            IntelSnapshotSettings intelSnap = _settings.GetIntelSnapshot();
            if (intelSnap.AutoApplyOnStartup && cats.ShowRyzenTuning && _intel != null && _intel.IsCpuSupported)
                ScheduleAutoApplyIntel(delayMs);
            CustomFanSettings fanSnap = _settings.GetCustomFanSettings();
            if (fanSnap.Enabled && cats.ShowCustomFanCurves && _acpi != null && _acpi.CanWrite)
                ScheduleAutoApplyCustomFan(delayMs);
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.StatusChange)
            {
                try { BeginInvoke((Action)(() => CheckPowerSource(false))); } catch { }
                return;
            }
            if (e.Mode == PowerModes.Suspend) OnGoingToSleep();
            else if (e.Mode == PowerModes.Resume) OnWokeUp();
        }

        /// <summary>Puts the user's Fn/Win choice back after a boot or sleep. Nothing is written until they have used the switch.</summary>
        private void ScheduleReapplyFnWinSwap(int delayMs)
        {
            if (_acpi == null || !_acpi.CanWrite || !_acpi.HasFnWinSwap) return;
            if (_settings.GetExtra(AppSettings.KeyFnWinSwap) == null) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Thread.Sleep(delayMs);
                    for (int attempt = 0; attempt < 4; attempt++)
                    {
                        if (attempt > 0) Thread.Sleep(2000);
                        if (IsDisposed || !_acpi.CanWrite) return;
                        if (!_settings.GetCategories().ShowHardwareSwitches) return;
                        bool want;
                        if (!bool.TryParse(_settings.GetExtra(AppSettings.KeyFnWinSwap), out want)) return;

                        if (!_acpi.SetFnWinSwap(want)) continue;
                        ExtraSwitchState now = _acpi.ReadExtraSwitches();
                        if (now.Ok && now.FnWinSwapped == want) return;
                    }
                }
                catch { }
            });
        }

        // SteelSeries per-key keyboards and ALC lightbars store nothing: send saved lighting again at startup and after sleep.
        // Only once the user has applied lighting from M-Helper on that device (never touch it before that).
        private void ScheduleReapplyKeyboardRgb(int delayMs)
        {
            if (_rgb == null) return;
            if (!_settings.GetCategories().ShowKeyboardRgb) return;
            KeyboardRgbSettings init = _settings.GetRgbSettings();
            bool doKbd = _rgb.IsSupported && !_rgb.SavesToFlash && init.SteelSeriesReapply;
            bool doBar = _rgb.HasLightbar && init.LightbarReapply;
            if (!doKbd && !doBar) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (delayMs > 0) Thread.Sleep(delayMs);
                    if (IsDisposed || !_settings.GetCategories().ShowKeyboardRgb) return;
                    KeyboardRgbSettings cur = _settings.GetRgbSettings();
                    // Effects this keyboard does not have (saved for another one): leave the keyboard alone.
                    // MS-1562/1563/1564 run Breathing / Cycle themselves (no Wave).
                    bool modeFits = cur.Mode == KeyboardRgbMode.Off || cur.Mode == KeyboardRgbMode.Static ||
                        (_rgb.SupportsLiveEffects && (cur.Mode != KeyboardRgbMode.Wave || _rgb.SupportsWave));   // a SteelSeries keyboard keeps its effect by itself
                    if (doKbd && cur.SteelSeriesReapply && modeFits)
                    {
                        Color col = Color.FromArgb((cur.ColorRgb >> 16) & 0xFF, (cur.ColorRgb >> 8) & 0xFF, cur.ColorRgb & 0xFF);
                        Color[] fx = RgbEffectColors(cur);
                        if (_rgb.Kind == KeyboardRgbKind.SteelSeriesKlc)
                        {
                            _rgb.SetWhiteBalance(cur.WhiteR, cur.WhiteG, cur.WhiteB);
                            _rgb.SetKeyColors(cur.KeyColors);
                        }
                        // After resume the USB interface can take a few seconds to come back: try a few times.
                        for (int attempt = 0; attempt < 4 && !IsDisposed; attempt++)
                        {
                            string ignored;
                            // Same packet as the keyboard window's Apply (it passes the effect colours too).
                            if (_rgb.Apply(cur.Mode, col, cur.BrightnessPct, cur.SpeedPct, false, fx, out ignored))
                                break;
                            Thread.Sleep(2000);
                        }
                    }
                    if (doBar && cur.LightbarReapply)
                    {
                        bool barOn = cur.LightbarSync ? (cur.Mode != KeyboardRgbMode.Off && cur.BrightnessPct > 0) : cur.LightbarOn;
                        int barRgb = cur.LightbarSync ? cur.ColorRgb : cur.LightbarColorRgb;
                        int barBright = cur.LightbarSync ? cur.BrightnessPct : cur.LightbarBrightnessPct;
                        LightbarPattern barPat = cur.LightbarSync ? LightbarPattern.Solid : cur.LightbarPattern;
                        Color barCol = Color.FromArgb((barRgb >> 16) & 0xFF, (barRgb >> 8) & 0xFF, barRgb & 0xFF);
                        Color barCol2 = Color.FromArgb((cur.LightbarColor2Rgb >> 16) & 0xFF, (cur.LightbarColor2Rgb >> 8) & 0xFF, cur.LightbarColor2Rgb & 0xFF);
                        for (int attempt = 0; attempt < 4 && !IsDisposed; attempt++)
                        {
                            string ignored;
                            if (_rgb.ApplyLightbar(barOn, barPat, barCol, barCol2, barBright, out ignored)) break;
                            Thread.Sleep(2000);
                        }
                    }
                    KeyboardRgbLive live = _rgbLive;
                    if (live != null) live.Resend(0);   // the saved lighting just replaced the live one
                }
                catch { }
            });
        }

        /// <summary>M-Helper ended in the middle of a fan check: takes the check's test speeds out of the EC again.</summary>
        private void ScheduleFanCheckCleanup(int delayMs)
        {
            string saved = _settings.GetExtra(FanLink.KeyCheckBefore);
            if (saved == null || _acpi == null || !_acpi.CanWrite) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Thread.Sleep(delayMs);
                    if (IsDisposed) return;
                    // With a custom curve on, the startup re-apply writes that over the test speeds.
                    CustomFanSettings fs = _settings.GetCustomFanSettings();
                    if (!(fs.Enabled && _settings.GetCategories().ShowCustomFanCurves))
                        WriteFansKeepingCoolerBoost(() => FanLink.UndoInterruptedCheck(_acpi, saved));
                    _settings.SetExtra(FanLink.KeyCheckBefore, null);
                    string e; _settings.Save(out e);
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

                    bool ok = WriteFansKeepingCoolerBoost(() => _acpi.ApplyCustomFanSpeeds(fs.CpuSpeeds, fs.GpuSpeeds).Ok);
                    if (ok && !IsDisposed && IsHandleCreated)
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
                        iset.UvEnabled ? (int?)iset.UvMv : null,
                        iset.UvEnabled ? (int?)iset.UvCacheMv : null);
                }
                catch { }
            });
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiChrome.ApplyRoundedDarkBorder(Handle, BorderSubtle);
            if (_commandServer == null && !_cleanedUp) _commandServer = new FanCurveCommand.Server(ApplyFanCurveFromCommand, RememberModeFromCommand, RememberRgbFromCommand, RememberLightbarFromCommand);
        }

        // ---- --fancurve from the command line (GitHub #18): the request arrives on the pipe thread ----

        private FanCurveCommand.Server _commandServer;

        private string ApplyFanCurveFromCommand(string name)
        {
            string reply = FanCurveCommand.ReplyError + "\tM-Helper is busy. Try again.";
            int state = 0;   // 0 waiting, 1 started on the UI thread, 2 given up: a late UI turn must not apply it any more
            // Safe to dispose on return: a UI turn that starts after the time-out (state 2) returns before it touches done,
            // and one that started in time is waited for below.
            using (var done = new ManualResetEvent(false))
            {
                try
                {
                    if (IsDisposed || !IsHandleCreated) return FanCurveCommand.ReplyError + "\tM-Helper is closing.";
                    BeginInvoke((Action)delegate
                    {
                        if (Interlocked.CompareExchange(ref state, 1, 0) != 0) return;
                        try { reply = ApplyFanCurveOnUi(name); }
                        catch (Exception ex) { reply = FanCurveCommand.ReplyError + "\t" + ex.Message; }
                        finally { done.Set(); }
                    });
                }
                catch { return FanCurveCommand.ReplyError + "\tM-Helper is closing."; }
                if (!done.WaitOne(15000) && Interlocked.CompareExchange(ref state, 2, 0) == 0)
                    return FanCurveCommand.ReplyError + "\tM-Helper is busy. Try again.";
                done.WaitOne();   // started on the UI thread before the time-out: wait for its result
                return Volatile.Read(ref reply);
            }
        }

        // --mode set the mode in its own process: remember it like a mode button, for the next start.
        private string RememberModeFromCommand(string mode)
        {
            ShiftMode m = ParseShift(mode);
            if (m == ShiftMode.Unknown) return FanCurveCommand.ReplyError + "\tUnknown mode.";
            if (IsDisposed || !IsHandleCreated) return FanCurveCommand.ReplyError + "\tM-Helper is closing.";
            try { BeginInvoke((Action)(() => { if (!_cleanedUp) { RememberShiftMode(m); RefreshHardwareStateAsync(false); } })); }
            catch { return FanCurveCommand.ReplyError + "\tM-Helper is closing."; }
            return FanCurveCommand.ReplyOk + "\t";
        }

        private string RememberRgbFromCommand(string payload)
        {
            string[] parts = (payload ?? "").Split(';');
            KeyboardRgbMode mode;
            int rgbInt, bright, speed;
            if (parts.Length != 4
                || !Enum.TryParse(parts[0], true, out mode) || !Enum.IsDefined(typeof(KeyboardRgbMode), mode)
                || !int.TryParse(parts[1], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out rgbInt)
                || !int.TryParse(parts[2], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out bright)
                || !int.TryParse(parts[3], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out speed))
                return FanCurveCommand.ReplyError + "\tBad RGB payload.";
            if (IsDisposed || !IsHandleCreated) return FanCurveCommand.ReplyError + "\tM-Helper is closing.";
            try
            {
                BeginInvoke((Action)delegate
                {
                    if (_cleanedUp) return;
                    // Off carries no colour of its own (the command line fills in defaults): keep the saved one, like the tray's Off.
                    KeyboardRgbSettings cur = _settings.GetRgbSettings();
                    if (mode == KeyboardRgbMode.Off) _settings.UpdateRgbPreferences(mode, cur.ColorRgb, cur.BrightnessPct, cur.SpeedPct);
                    else _settings.UpdateRgbPreferences(mode, rgbInt & 0xFFFFFF, bright, speed);
                    if (_rgb != null && _rgb.IsSupported && !_rgb.SavesToFlash)
                        _settings.SetRgbSteelSeriesReapply(true);
                    string saveErr;
                    _settings.Save(out saveErr);
                    if (_rgbLive != null) _rgbLive.Update();
                    if (_rgb != null && _rgb.HasLightbar && cur.LightbarReapply && cur.LightbarSync)   // a matched lightbar follows
                    {
                        KeyboardRgbSettings now = _settings.GetRgbSettings();
                        bool lit = now.Mode != KeyboardRgbMode.Off && now.BrightnessPct > 0;
                        string barErr;
                        _rgb.ApplyLightbar(lit, Color.FromArgb((now.ColorRgb >> 16) & 0xFF, (now.ColorRgb >> 8) & 0xFF, now.ColorRgb & 0xFF), now.BrightnessPct, out barErr);
                    }
                    var rf = _activeModal as KeyboardRgbForm;
                    if (rf != null && !rf.IsDisposed) rf.ReloadLighting();
                });
            }
            catch { return FanCurveCommand.ReplyError + "\tM-Helper is closing."; }
            return FanCurveCommand.ReplyOk + "\t";
        }

        private string RememberLightbarFromCommand(string payload)
        {
            string[] parts = (payload ?? "").Split(';');
            LightbarPattern pattern;
            int rgbInt, rgb2Int, bright;
            if (parts.Length != 5
                || (parts[0] != "0" && parts[0] != "1")
                || !Enum.TryParse(parts[1], true, out pattern) || !Enum.IsDefined(typeof(LightbarPattern), pattern)
                || !int.TryParse(parts[2], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out rgbInt)
                || !int.TryParse(parts[3], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out rgb2Int)
                || !int.TryParse(parts[4], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out bright))
                return FanCurveCommand.ReplyError + "\tBad lightbar payload.";
            bool on = parts[0] == "1" && bright > 0;
            if (IsDisposed || !IsHandleCreated) return FanCurveCommand.ReplyError + "\tM-Helper is closing.";
            try
            {
                BeginInvoke((Action)delegate
                {
                    if (_cleanedUp) return;
                    KeyboardRgbSettings cur = _settings.GetRgbSettings();
                    if (!on) _settings.UpdateLightbarPreferences(false, false, cur.LightbarColorRgb, cur.LightbarBrightnessPct);   // keep the saved look
                    else _settings.UpdateLightbarPreferences(true, false, pattern, rgbInt & 0xFFFFFF,
                        pattern == LightbarPattern.Gradient ? rgb2Int & 0xFFFFFF : cur.LightbarColor2Rgb, bright);
                    _settings.SetLightbarReapply(true);
                    string saveErr;
                    _settings.Save(out saveErr);
                    var rf = _activeModal as KeyboardRgbForm;
                    if (rf != null && !rf.IsDisposed) rf.ReloadLighting();
                });
            }
            catch { return FanCurveCommand.ReplyError + "\tM-Helper is closing."; }
            return FanCurveCommand.ReplyOk + "\t";
        }

        private string ApplyFanCurveOnUi(string name)
        {
            if (_cleanedUp) return FanCurveCommand.ReplyError + "\tM-Helper is closing.";
            if (_gpuSwitchInProgress) return FanCurveCommand.ReplyError + "\tA GPU mode switch is under way. Try again after it.";
            if (Volatile.Read(ref _switchPending) != 0) return FanCurveCommand.ReplyError + "\tM-Helper is switching settings (Game mode / performance mode). Try again in a few seconds.";
            var fans = _activeModal as FansPowerForm;
            // FanLink.CheckRunning too: a check keeps running after its window was closed, and puts its tables back at the end.
            if ((fans != null && fans.FanCheckRunning) || FanLink.CheckRunning) return FanCurveCommand.ReplyError + "\tA fan check is running in Fans + Power. Try again after it.";
            if (fans != null && fans.InstallingPawnIo) return FanCurveCommand.ReplyError + "\tFans + Power is installing PawnIO. Try again after it.";
            if (_settings.FindFanPreset(name) == null)
                return FanCurveCommand.ReplyNotFound + "\tNo saved fan curve named \"" + name + "\".";
            // The fan window's editor would show the old curve and could apply it again: close it, as Game mode does.
            if (fans != null && !fans.IsDisposed) { try { fans.Close(); } catch { } }

            // "Both fans follow the hotter chip": a tick in flight could write the old curve's raised tables after ours
            // and then keep them (they match what it wrote). Stop it here; UpdateFanFollow starts it fresh on the new curve.
            if (_fanFollow != null) { try { _fanFollow.Pause(); } catch { } }
            string message;
            string code;
            try { code = FanCurveCommand.Apply(_acpi, _settings, name, out message); }
            finally { UpdateFanFollow(); }
            if (code == FanCurveCommand.ReplyOk)
            {
                AppSettings.FanPreset p = _settings.FindFanPreset(name);
                ShowOsd(true, L.F("Fan curve: {0}", p != null ? p.Name : name), AccentGreen);
                RefreshHardwareStateAsync(false);
            }
            return code + "\t" + message;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(BorderSubtle, 1))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        private const int WM_QUERYENDSESSION = 0x0011;
        private volatile bool _windowsEnding;   // restart / shutdown / sign-out under way: no waits on the way out
        private const int WM_ENDSESSION = 0x0016;
        private const int WM_DISPLAYCHANGE = 0x007E;

        protected override void WndProc(ref Message m)
        {
            // Normal restart / shutdown / sign-out: tell the crash guard this was not a crash.
            if (m.Msg == WM_QUERYENDSESSION || (m.Msg == WM_ENDSESSION && m.WParam != IntPtr.Zero))
            {
                _windowsEnding = true;
                try { _settings.MarkCleanShutdown(); } catch { }
                if (m.Msg == WM_ENDSESSION) CrashLog.MarkCleanExit();   // Windows may end the process before Main returns
            }
            // The shutdown was cancelled (another program refused it): M-Helper keeps running as before.
            else if (m.Msg == WM_ENDSESSION) _windowsEnding = false;
            // The built-in screen came back (lid opened, external screen removed): a waiting refresh rate goes on now.
            else if (m.Msg == WM_DISPLAYCHANGE && _hzRule != null) _hzRule.Nudge();
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.WindowsShutDown)
            {
                _windowsEnding = true;
                try { _settings.MarkCleanShutdown(); } catch { }
            }
            bool systemClosing = e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing;
            if (e.CloseReason == CloseReason.TaskManagerClosing && !_windowsEnding) CrashLog.NoteClosedFromOutside();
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
                UnregisterSleepNotice();
                OledCare.Shared.Dispose();   // windows go back before we leave
                DisposePowerFeatures();
                if (_activateWaitReg != null) _activateWaitReg.Unregister(null);
                if (_commandServer != null) _commandServer.Dispose();
                _refreshTimer.Stop();
                _refreshTimer.Dispose();
                _toolTip.Dispose();
                if (_hotkeys != null) _hotkeys.Dispose();
                if (_winKeyHotkey != null) _winKeyHotkey.Dispose();
                if (_speakerWatch != null) _speakerWatch.Dispose();
                if (_osd != null) _osd.Dispose();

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
                Location = new Point(pad, y),
                AutoSize = true,
                UseMnemonic = false
            };
            Controls.Add(lblTitle);

            var btnClose = new DarkButton
            {
                Text = "✕",
                FlatStyle = FlatStyle.Flat,
                ForeColor = TextMuted,
                BackColor = BgWindow,
                Size = new Size(S(28), S(26)),
                Location = new Point(ClientSize.Width - pad - S(28), y),
                Cursor = Cursors.Hand,
                TabStop = false,
                UseMnemonic = false
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.FlatAppearance.MouseOverBackColor = BgCard;
            btnClose.Click += delegate { HidePopup(); };
            Controls.Add(btnClose);

            var btnSettings = CreateToggleButton(L.T("⚙ Settings"), btnClose.Left - S(6) - S(88), y + S(1), S(88), S(24));
            btnSettings.Font = UiFonts.Regular82;
            btnSettings.ForeColor = TextMuted;
            btnSettings.Click += delegate { OpenSettingsDialog(); };
            Controls.Add(btnSettings);

            _btnTextScale = new FontSizeToggleButton
            {
                Location = new Point(btnSettings.Left - S(6) - S(46), y + S(1)),
                Size = new Size(S(46), S(24)),
                IsLarge = UiFonts.LargeText
            };
            _toolTip.SetToolTip(
                _btnTextScale,
                UiFonts.LargeText
                    ? L.T("Text size: 150% (click for 100%)")
                    : L.T("Text size: 100% (click for 150%)"));
            _btnTextScale.ToggleClicked += delegate { ToggleFontSize(); };
            Controls.Add(_btnTextScale);

            AddVersionLabel(lblTitle, _btnTextScale.Left, y);

            y += S(27);
            string ecTag = _acpi != null
                ? string.Format("{0}  •  EC {1}  •  WMI {2}.{3}", _modelName, _acpi.EcVersion, _acpi.WmiMajor, _acpi.WmiMinor)
                : L.F("{0}  •  EC unavailable", _modelName);
            _lblSubtitle = new Label
            {
                Text = ecTag,
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                Location = new Point(pad, y),
                Size = new Size(innerW, S(17)),
                UseMnemonic = false
            };
            Controls.Add(_lblSubtitle);

            y += S(20);
            _lblTempRpm = new Label
            {
                Text = L.T("CPU --°C (-- RPM)   •   GPU --°C (-- RPM)"),
                Font = UiFonts.Semibold88,
                ForeColor = AccentGreen,
                Location = new Point(pad, y),
                Size = new Size(innerW, S(19)),
                UseMnemonic = false
            };
            Controls.Add(_lblTempRpm);

            y += S(20);
            _lblBatteryInfo = new Label
            {
                Text = L.T("Battery --%   •   -- W   •   Health --%"),
                Font = UiFonts.Regular83,
                ForeColor = TextMuted,
                Location = new Point(pad, y),
                Size = new Size(innerW, S(18)),
                UseMnemonic = false
            };
            Controls.Add(_lblBatteryInfo);

            y += S(24);
            int cardPad = S(12);
            int gap = S(6);
            int bw3 = (innerW - (cardPad * 2) - (gap * 2)) / 3;
            int badgeX = innerW - cardPad - S(17);
            int badgeY = S(8);

            // --- CARD 1: PERFORMANCE MODE ---
            _cardPerf = CreateCard(pad, y, innerW, S(74), L.T("PERFORMANCE MODE"));
            var infoPerf = CreateInfoBadge(badgeX, badgeY,
                L.T("• Eco: Low power and quietest fans for battery life.") + "\n" +
                L.T("• Balanced: Everyday mix of speed and acoustics (may cap max fan RPM).") + "\n" +
                L.T("• Extreme: Full power limits and highest fan speeds for gaming or heavy work."));
            _btnEco = CreateToggleButton(L.T("Eco"), cardPad, S(32), bw3, S(30));
            _btnBalanced = CreateToggleButton(L.T("Balanced"), cardPad + bw3 + gap, S(32), bw3, S(30));
            _btnExtreme = CreateToggleButton(L.T("Extreme"), cardPad + (bw3 + gap) * 2, S(32), bw3, S(30));
            _btnEco.Click += delegate { PickShiftMode(ShiftMode.Eco); };
            _btnBalanced.Click += delegate { PickShiftMode(ShiftMode.Balanced); };
            _btnExtreme.Click += delegate { PickShiftMode(ShiftMode.Extreme); };
            _cardPerf.Controls.AddRange(new Control[] { infoPerf, _btnEco, _btnBalanced, _btnExtreme });
            Controls.Add(_cardPerf);
            y += _cardPerf.Height + S(10);

            // --- CARD 2: FAN & COOLING ---
            _cardFan = CreateCard(pad, y, innerW, S(74), L.T("FANS & COOLING"));
            var infoFan = CreateInfoBadge(badgeX, badgeY,
                L.T("• Auto: Firmware controls fan speed automatically.") + "\n" +
                L.T("• Silent: Quieter, lower-RPM automatic profile.") + "\n" +
                L.T("• Cooler Boost: Instant full-blast max speed (~5,400 RPM) — also toggles via Fn + ↑.") + "\n" +
                L.T("• Need a custom % (0–150%) or curve? Open 'Fans + Power' below."));
            _btnFanAuto = CreateToggleButton(L.T("Auto"), cardPad, S(32), bw3, S(30));
            _btnFanSilent = CreateToggleButton(L.T("Silent"), cardPad + bw3 + gap, S(32), bw3, S(30));
            _btnCoolerBoost = CreateToggleButton(L.T("Cooler Boost"), cardPad + (bw3 + gap) * 2, S(32), bw3, S(30));
            _btnFanAuto.Click += delegate { ApplyFanMode(FanMode.Auto); };
            _btnFanSilent.Click += delegate { ApplyFanMode(FanMode.Silent); };
            _btnCoolerBoost.Click += delegate { ToggleCoolerBoost(); };
            _cardFan.Controls.AddRange(new Control[] { infoFan, _btnFanAuto, _btnFanSilent, _btnCoolerBoost });
            Controls.Add(_cardFan);
            y += _cardFan.Height + S(10);

            // --- CARD 3: GPU MUX SWITCH ---
            _cardGpu = CreateCard(pad, y, innerW, S(94), L.T("GPU MODE (MUX SWITCH)"));
            var infoGpu = CreateInfoBadge(badgeX, badgeY,
                L.T("• MSHybrid: Uses integrated graphics for daily tasks and wakes the RTX GPU for games (best battery).") + "\n" +
                L.T("• Discrete: Routes the screen straight to the RTX GPU for maximum gaming FPS.") + "\n" +
                L.T("• Integrated: Disables the RTX GPU completely for longest battery life.") + "\n" +
                L.T("• Switching GPU mode requires a full Shut Down & power on."));
            _lblGpuStatus = new Label
            {
                Text = L.T("Reading firmware..."),
                Font = UiFonts.Regular82,
                ForeColor = TextMuted,
                Location = new Point(cardPad, S(28)),
                Size = new Size(innerW - cardPad * 2, S(18)),
                AutoEllipsis = true,
                UseMnemonic = false
            };
            _btnGpuHybrid = CreateToggleButton("MSHybrid", cardPad, S(50), bw3, S(30));
            _btnGpuDiscrete = CreateToggleButton(L.T("Discrete"), cardPad + bw3 + gap, S(50), bw3, S(30));
            _btnGpuIntegrated = CreateToggleButton(L.T("Integrated"), cardPad + (bw3 + gap) * 2, S(50), bw3, S(30));
            _btnGpuHybrid.Click += delegate { RequestGpuSwitch(FirmwareGpuMode.Hybrid); };
            _btnGpuDiscrete.Click += delegate { RequestGpuSwitch(FirmwareGpuMode.Discrete); };
            _btnGpuIntegrated.Click += delegate { RequestGpuSwitch(FirmwareGpuMode.Integrated); };
            _cardGpu.Controls.AddRange(new Control[] { infoGpu, _lblGpuStatus, _btnGpuHybrid, _btnGpuDiscrete, _btnGpuIntegrated });
            Controls.Add(_cardGpu);
            y += _cardGpu.Height + S(10);

            // --- CARD 4: BATTERY CHARGE LIMIT ---
            _cardBat = CreateCard(pad, y, innerW, S(106), L.T("BATTERY CHARGE LIMIT"));
            var infoBat = CreateInfoBadge(badgeX, badgeY,
                L.T("Caps maximum battery charge to reduce wear while plugged in (stored in hardware across reboots).") + "\n" +
                L.T("• 60%: Best if plugged in most of the time.") + "\n" +
                L.T("• 80%: Balanced daily use.") + "\n" +
                L.T("• 100%: Full charge before travel."));
            _lblBatLimit = new Label
            {
                Text = L.T("Limit: --%"),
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
                _lblBatLimit.Text = L.F("Limit: {0}%", _sliderBat.Value);
                _sliderBat.SetAccentColor(_sliderBat.Value <= 65 ? AccentGreen : (_sliderBat.Value <= 85 ? AccentBlue : AccentAmber));
            };
            _sliderBat.ValueCommitted += delegate { ApplyBatteryLimit(_sliderBat.Value); };

            _cardBat.Controls.AddRange(new Control[] { infoBat, _lblBatLimit, _btnBat60, _btnBat80, _btnBat100, _sliderBat });
            Controls.Add(_cardBat);
            y += _cardBat.Height + S(10);

            // --- ACTION ROW: FANS + POWER | KEYBOARD RGB | EXTRA ---
            int bw2 = (innerW - S(8)) / 2;
            _btnFansPower = CreateToggleButton(L.T("Fans + Power"), pad, y, bw2, S(32));
            _btnFansPower.Click += delegate
            {
                if (!_settings.GetCategories().AnyFansPower) return;
                OpenSubWindow(() => new FansPowerForm(_acpi, _smu, _intel, _settings, () => { RefreshHardwareStateAsync(false); UpdateFanFollow(); }));
            };

            _btnKeyboardRgb = CreateToggleButton(UseEcKeyboardBacklight ? L.T("Keyboard light") : L.T("Keyboard RGB"), pad, y, bw2, S(32));
            _btnKeyboardRgb.Click += delegate
            {
                if (!_settings.GetCategories().ShowKeyboardRgb) return;
                OpenKeyboardWindow();
            };

            _btnExtra = CreateToggleButton(L.T("Extra"), pad + bw2 + S(8), y, bw2, S(32));
            _btnExtra.Click += delegate
            {
                if (!_settings.GetCategories().AnyExtra) return;
                OpenSubWindow(() => new ExtraForm(_acpi, _settings, ApplyWinKeyState));
            };

            _btnHotkeys = CreateToggleButton(L.T("Hotkeys"), pad, y, bw2, S(32));
            _btnHotkeys.Click += delegate
            {
                if (!_settings.GetCategories().ShowHotkeys) return;
                OpenHotkeysWindow();
            };

            _btnGpu = CreateToggleButton("GPU", pad, y, bw2, S(32));
            _btnGpu.Click += delegate { OpenGpuWindow(); };
            _btnOverlay = CreateToggleButton(L.T("Overlay"), pad, y, bw2, S(32));
            _btnOverlay.Click += delegate { OpenOverlayWindow(); };

            Controls.AddRange(new Control[] { _btnFansPower, _btnKeyboardRgb, _btnHotkeys, _btnGpu, _btnOverlay, _btnExtra });
            y += S(40);

            // --- STATUS LINE ---
            _lblStatusMsg = new Label
            {
                Text = MsiAcpi.DisplayError(_acpiError) ?? (_acpi != null && !_acpi.CanWrite ? _acpi.WriteDisabledReason : L.T("Zero background GPU polling active.")),
                Font = UiFonts.Regular80,
                ForeColor = (_acpiError != null || (_acpi != null && !_acpi.CanWrite)) ? AccentAmber : TextMuted,
                Location = new Point(pad, y),
                Size = new Size(innerW, S(18)),
                AutoEllipsis = true,   // a long (translated) message ends in "…"; hovering shows all of it
                UseMnemonic = false
            };
            Controls.Add(_lblStatusMsg);
            y += S(22);

            // --- FOOTER ---
            _chkStartup = new DarkCheckBox
            {
                Text = L.T("Run on Startup (no UAC)"),
                ForeColor = TextMuted,
                BackColor = BgWindow,
                Font = UiFonts.Regular86,
                AutoSize = true,
                UseMnemonic = false,
                Location = new Point(pad, y + S(3)),
                Checked = cachedStartupEnabled.HasValue ? cachedStartupEnabled.Value : StartupTask.IsEnabled()
            };
            _chkStartup.CheckedChanged += delegate { OnStartupCheckedChanged(); };
            Controls.Add(_chkStartup);

            _btnExit = CreateToggleButton(L.T("Quit"), ClientSize.Width - pad - S(68), y, S(68), S(26));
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
            _toolTip.SetToolTip(_lnkUpdate, L.T("Check GitHub for a newer M-Helper. Updating downloads it, keeps your settings and restarts M-Helper."));
            Controls.Add(_lnkUpdate);
            LayoutUpdateLink(y);

            ClientSize = new Size(ClientSize.Width, y + S(38));
        }

        /// <summary>Running version between the title and the header buttons; the font shrinks when the gap is tight (large text).</summary>
        private void AddVersionLabel(Label title, int right, int y)
        {
            string text = Updater.VersionText;
            int left = title.Left + title.PreferredSize.Width + S(2);
            int room = right - S(4) - left, height = S(27);
            float size = UiFonts.Regular80.Size;
            Font font = new Font(UiFonts.Regular80.FontFamily, size);
            while (size > 6.5f)
            {
                Size need = TextRenderer.MeasureText(text, font);
                if (need.Width <= room && need.Height <= height) break;
                font.Dispose();
                size -= 0.5f;
                font = new Font(UiFonts.Regular80.FontFamily, size);
            }
            var lbl = new Label
            {
                Text = text,
                Font = font,
                ForeColor = TextMuted,
                BackColor = BgWindow,
                TextAlign = ContentAlignment.MiddleLeft,
                Bounds = new Rectangle(left, y, Math.Max(0, room), height),
                UseMnemonic = false
            };
            lbl.Disposed += delegate { font.Dispose(); };
            Controls.Add(lbl);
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
            // _updateLinkText stays English (state, compared below); translate only what is shown.
            bool isUpdateTo = text.StartsWith("Update to ", StringComparison.Ordinal);
            string shown = isUpdateTo ? L.F("Update to {0}", text.Substring(10)) : L.T(text);
            // Shorten when the footer is tight (large text).
            if (TextRenderer.MeasureText(shown, _lnkUpdate.Font).Width > _lnkUpdate.Width)
            {
                if (text == "Check for updates") shown = L.T("Updates");
                else if (isUpdateTo) shown = L.F("Update {0}", text.Substring(10));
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
            SetUpdateLink(L.N("Checking…"), false);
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
                        SetUpdateLink(L.N("Check for updates"), false);
                        SetStatus(err, true);
                    }
                    else if (latest > Updater.CurrentVersion)
                    {
                        _updateTag = tag;
                        SetUpdateLink("Update to " + tag, true);
                        SetStatus(L.F("M-Helper {0} is available. Click Update to install it.", tag), false);
                    }
                    else
                    {
                        SetUpdateLink(L.N("Up to date"), false);
                        SetStatus(L.F("You have the latest version (v{0}).", Updater.CurrentVersion), false);
                    }
                });
            });
        }

        private void InstallUpdate()
        {
            if (_gpuSwitchInProgress || _modalOpen)
            {
                SetStatus(L.T("Finish the GPU switch / open window first, then update."), true);
                return;
            }

            string tag = _updateTag;
            DialogResult ans;
            _modalOpen = true;
            try
            {
                ans = MessageBox.Show(
                    this,
                    L.F("Download M-Helper {0} from GitHub and restart M-Helper?\n\nYour settings are kept.", tag),
                    L.T("Update M-Helper"),
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
            }
            finally
            {
                _modalOpen = false;
            }
            if (ans != DialogResult.Yes) return;

            _updateBusy = true;
            SetUpdateLink(L.N("Updating…"), false);
            SetStatus(L.F("Downloading M-Helper {0}…", tag), false);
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
                    // The new instance waits only 20 s for this one to exit: start it once nothing blocks the exit.
                    // ExitNow then marks a clean shutdown so the 60 s CPU-tuning guard does not fire on the restart.
                    ExitAppWhenFree(() =>
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo(newExe, Updater.RestartArg)
                            {
                                UseShellExecute = false,
                                WorkingDirectory = Path.GetDirectoryName(newExe)
                            });
                            return true;
                        }
                        catch (Exception ex)
                        {
                            SetUpdateLink(L.N("Up to date"), false);
                            SetStatus(L.F("Updated to {0}, but could not restart ({1}). Quit and start M-Helper again.", tag, ex.Message), true);
                            return false;
                        }
                    });
                });
            });
        }

        /// <summary>The UI language is read once at startup: offer to restart M-Helper now. True = closed (restarting).</summary>
        private bool OfferLanguageRestart()
        {
            DialogResult r;
            _modalOpen = true;
            try
            {
                r = MessageBox.Show(this,
                    L.T("The new language is used after M-Helper restarts. Restart now?"),
                    "M-Helper", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            }
            finally
            {
                _modalOpen = false;
            }
            if (r != DialogResult.Yes) return false;
            // Same path as the self-updater: the new instance waits (20 s at most) for this one to exit, then opens its window.
            // False while the exit waits for a GPU handshake: the caller applies the new settings meanwhile.
            return ExitAppWhenFree(() =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo(Application.ExecutablePath, Program.RelaunchArg)
                    {
                        UseShellExecute = false,
                        WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath)
                    });
                    return true;
                }
                catch (Exception ex)
                {
                    SetStatus(L.F("Could not restart ({0}). Quit and start M-Helper again.", ex.Message), true);
                    return false;
                }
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

            ResetScroll();   // BuildUi places controls from the top of an unscrolled window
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
            UiFit.Apply(this);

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
            SetStatus(isLarge ? L.T("Text size set to 150%.") : L.T("Text size set to 100%."), false);
            RefreshHardwareStateAsync(false);
        }

        private string GetFansPowerButtonLabel(UiCategorySettings c, bool customFanActive, bool compact)
        {
            if (compact)
                return (c.ShowCustomFanCurves && customFanActive) ? L.T("Fans (Custom)") : L.T("Fans + Power");
            if (c.ShowCustomFanCurves && customFanActive) return L.T("Fans + Power (Custom)");
            if (c.ShowRyzenTuning) return (_intel != null && _intel.IsCpuSupported) ? L.T("Fans + Power (Intel)") : L.T("Fans + Power (Ryzen)");
            return L.T("Fans + Power");
        }

        public void ApplyCategoryLayout()
        {
            UiCategorySettings c = _settings.GetCategories();
            int pad = S(14);
            int formW = S(392);   // not ClientSize.Width: a scroll bar (see FitToWorkArea) changes that
            int innerW = formW - (pad * 2);
            ResetScroll();

            SuspendLayout();
            try
            {
                int y = _lblSubtitle.Bottom + S(3);

                if (c.ShowLiveTelemetry)
                {
                    _lblTempRpm.Location = new Point(pad, y);
                    _lblTempRpm.Visible = true;
                    y += S(20);

                    _lblBatteryInfo.Location = new Point(pad, y);
                    _lblBatteryInfo.Visible = true;
                    y += S(24);
                }
                else
                {
                    _lblTempRpm.Visible = false;
                    _lblBatteryInfo.Visible = false;
                    y += S(8);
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

                // Older MSI EC reached through WMI data blocks (Alpha 15): no charge-limit register, so no card.
                bool showBat = c.ShowBatteryLimit && (_acpi == null || _acpi.HasChargeLimit);
                _cardBat.Visible = showBat;
                if (showBat)
                {
                    _cardBat.Location = new Point(pad, y);
                    y += _cardBat.Height + S(10);
                }

                bool showFp = c.AnyFansPower;
                bool showRgb = c.ShowKeyboardRgb;
                bool showEx = c.AnyExtra;
                bool showHk = c.ShowHotkeys;
                bool showGpu = ShowGpuButton;
                bool showOvl = ShowOverlayButton;
                _btnFansPower.Visible = showFp;
                _btnKeyboardRgb.Visible = showRgb;
                _btnExtra.Visible = showEx;
                _btnHotkeys.Visible = showHk;
                _btnGpu.Visible = showGpu;
                _btnOverlay.Visible = showOvl;

                var activeBtns = new System.Collections.Generic.List<Button>(6);
                if (showFp) activeBtns.Add(_btnFansPower);
                if (showRgb) activeBtns.Add(_btnKeyboardRgb);
                if (showHk) activeBtns.Add(_btnHotkeys);
                if (showGpu) activeBtns.Add(_btnGpu);
                if (showOvl) activeBtns.Add(_btnOverlay);
                if (showEx) activeBtns.Add(_btnExtra);

                bool compactRow = activeBtns.Count == 3 || activeBtns.Count >= 5;
                _compactBtnRow = compactRow;   // the refresh relabels Fans + Power with the same rule
                _btnGpu.Font = _btnOverlay.Font = compactRow ? UiFonts.Semibold83 : UiFonts.Semibold85;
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
                if (showHk)
                {
                    _btnHotkeys.Font = compactRow ? UiFonts.Semibold83 : UiFonts.Semibold85;
                }
                if (showEx)
                {
                    _btnExtra.Font = compactRow ? UiFonts.Semibold83 : UiFonts.Semibold85;
                    if (compactRow)
                        _btnExtra.Text = L.T("Extra");
                    else
                        _btnExtra.Text = (c.ShowHardwareSwitches && c.ShowMsiServices)
                            ? L.T("Extra (Switches / MSI)")
                            : (c.ShowHardwareSwitches ? L.T("Extra (Switches)") : L.T("Extra (MSI Services)"));
                }

                if (activeBtns.Count > 0)
                {
                    // 4 buttons -> 2 x 2 grid, 5-6 -> two rows of 3, otherwise one row.
                    int perRow = activeBtns.Count == 4 ? 2 : (activeBtns.Count >= 5 ? 3 : activeBtns.Count);
                    int gap = perRow == 3 ? S(6) : S(8);
                    int bw = (innerW - gap * (perRow - 1)) / perRow;
                    for (int i = 0; i < activeBtns.Count; i++)
                    {
                        int col = i % perRow;
                        int row = i / perRow;
                        int bx = pad + col * (bw + gap);
                        int wBtn = (col == perRow - 1) ? (pad + innerW - bx) : bw;
                        activeBtns[i].Bounds = new Rectangle(bx, y + row * S(40), wBtn, S(32));
                    }
                    y += S(40) * ((activeBtns.Count + perRow - 1) / perRow);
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
                    _lblStatusMsg.Text = MsiAcpi.DisplayError(_acpiError) ?? (_acpi != null && !_acpi.CanWrite ? _acpi.WriteDisabledReason : L.T("Zero background GPU polling active."));
                    _lblStatusMsg.ForeColor = (_acpiError != null || (_acpi != null && !_acpi.CanWrite)) ? AccentAmber : TextMuted;
                }

                _lblStatusMsg.Location = new Point(pad, y);
                y += S(22);

                _chkStartup.Location = new Point(pad, y + S(3));
                _btnExit.Location = new Point(formW - pad - S(68), y);
                LayoutUpdateLink(y);

                _layoutHeight = y + S(38);
                ClientSize = new Size(formW, _layoutHeight);
            }
            finally
            {
                ResumeLayout(true);
            }

            if (_miFansPower != null) _miFansPower.Visible = c.AnyFansPower;
            if (_miExtra != null) _miExtra.Visible = c.AnyExtra;
            if (_miKeyboardRgb != null) _miKeyboardRgb.Visible = c.ShowKeyboardRgb;
            if (_miHotkeys != null) _miHotkeys.Visible = c.ShowHotkeys;
            if (_miGpu != null) _miGpu.Visible = ShowGpuButton;
            if (_miOverlay != null) _miOverlay.Visible = ShowOverlayButton;
            bool showRgbQuick = c.ShowKeyboardRgb && _rgb != null && _rgb.IsSupported;
            if (_miSepRgb != null) _miSepRgb.Visible = showRgbQuick;
            if (_miRgbOff != null) _miRgbOff.Visible = showRgbQuick;
            bool trayBat = c.ShowBatteryLimit && (_acpi == null || _acpi.HasChargeLimit);   // same rule as the battery card
            if (_miSepBattery != null) _miSepBattery.Visible = trayBat;
            if (_miBat60 != null) _miBat60.Visible = trayBat;
            if (_miBat80 != null) _miBat80.Visible = trayBat;
            if (_miBat100 != null) _miBat100.Visible = trayBat;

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
            bool curveWasOn = _settings.GetCategories().ShowCustomFanCurves && _settings.GetCustomFanSettings().Enabled;
            bool saved = false;
            bool languageChanged = false;
            bool portableChanged = false;

            _modalOpen = true;
            try
            {
                using (var dlg = new SettingsForm(_settings))
                {
                    _activeModal = dlg;
                    dlg.CaptureGameProfile = CaptureCurrentAsGameProfile;
                    dlg.ShowDialog(this);
                    saved = dlg.SavedChanges;
                    languageChanged = dlg.LanguageChanged;
                    portableChanged = dlg.PortableChanged;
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
                SetStatus(portableChanged
                    ? (_settings.IsPortable ? L.T("Portable mode on: settings are saved next to M-Helper.exe.") : L.T("Portable mode off: settings are saved in Program Files."))
                    : L.T("Saved category preferences."), false);
                if (portableChanged) SyncStartupCheckbox();
                if (languageChanged && OfferLanguageRestart()) return;
                ApplyCategoryLayout();
                ApplyHotkeyState();
                UpdatePowerFeatures();
                if (curveWasOn && !now.ShowCustomFanCurves) LeaveCustomCurve();
                if (Visible) PositionAboveTray();
                RefreshHardwareStateAsync(!hadGpuBefore && now.ShowGpuMux);
            }
        }

        /// <summary>Custom fan curves were switched off in Settings while one was running: back to the laptop's own (Auto).</summary>
        private void LeaveCustomCurve()
        {
            if (_acpi == null || !_acpi.CanWrite) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    // A fan check puts the tables it found back at its end: not before that.
                    for (int i = 0; i < 60 && FanLink.CheckRunning; i++) Thread.Sleep(500);
                    if (IsDisposed || _settings.GetCategories().ShowCustomFanCurves) return;
                    bool ok = WriteFansKeepingCoolerBoost(() => _acpi.RestoreAutoFanMode(FanMode.Auto));
                    if (IsDisposed || !IsHandleCreated) return;
                    BeginInvoke((Action)(() =>
                    {
                        if (!ok) SetStatus(L.T("Failed to switch back to automatic fan control."), true);
                        RefreshHardwareStateAsync(false);
                    }));
                }
                catch { }
            });
        }

        private void OnStartupCheckedChanged()
        {
            if (_suppressStartupCheck) return;

            if (!_chkStartup.Checked)
            {
                string disableErr = StartupTask.SetEnabled(false, null);
                if (disableErr != null)
                {
                    SetStatus(L.F("Startup task error: {0}", disableErr), true);
                }
                else
                {
                    SetStatus(L.T("Disabled startup task."), false);
                }
                SyncStartupCheckbox();
                return;
            }

            // Portable mode: the no-UAC task would start the Program Files copy, which never reads the ini next to this exe.
            if (_settings.IsPortable)
            {
                SetStatus(L.T("Run on startup is not available in portable mode (Settings)."), true);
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
                        L.F("M-Helper is currently running from a user-writable folder:\n{0}\n\nRegistering an elevated (no-UAC) startup task on a user-writable path would allow unprivileged programs to replace M-Helper.exe.\n\nInstall a protected copy into '{1}' (Admin-only write permissions) and register startup from there?",
                            currentDir, StartupTask.ProtectedInstallDir),
                        L.T("Secure Elevated Startup"),
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question);
                }
                finally
                {
                    _modalOpen = false;
                }

                if (ans != DialogResult.Yes)
                {
                    SetStatus(L.T("Startup task cancelled (requires Admin-protected folder)."), true);
                    SyncStartupCheckbox();
                    return;
                }

                string copyErr = StartupTask.InstallCopyToProgramFiles(out targetExe);
                if (copyErr != null)
                {
                    SetStatus(L.F("Protected install failed: {0}", copyErr), true);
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
                    SetStatus(L.F("Could not secure {0}: {1}", StartupTask.ProtectedInstallDir, repairErr), true);
                    SyncStartupCheckbox();
                    return;
                }
            }

            string err = StartupTask.SetEnabled(true, targetExe);
            if (err != null)
            {
                SetStatus(L.F("Startup task error: {0}", err), true);
            }
            else
            {
                SetStatus(L.F("Enabled secure startup task ({0}).", Path.GetDirectoryName(targetExe) ?? targetExe), false);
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

        private Panel CreateCard(int x, int y, int w, int h, string heading)
        {
            var p = new Panel { Location = new Point(x, y), Size = new Size(w, h), BackColor = BgCard };
            p.Paint += (s, e) => { using (var pen = new Pen(BorderSubtle, 1)) e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); };
            p.Controls.Add(new Label
            {
                Text = heading,
                Font = UiFonts.CardHeader,
                ForeColor = TextMuted,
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
                BackColor = BgCard
            };
            badge.SetTip(tipText, _dpi);
            return badge;
        }

        private Button CreateToggleButton(string text, int x, int y, int w, int h)
        {
            var btn = new DarkButton
            {
                Text = text, Location = new Point(x, y), Size = new Size(w, h),
                FlatStyle = FlatStyle.Flat, BackColor = BgButton, ForeColor = TextPrimary,
                Font = UiFonts.Semibold85, Cursor = Cursors.Hand, TabStop = false, UseMnemonic = false
            };
            btn.FlatAppearance.BorderColor = BorderSubtle;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.MouseOverBackColor = BgButtonHover;
            return btn;
        }

        private void StyleButton(Button btn, bool active, Color activeColor)
        {
            btn.BackColor = active ? activeColor : BgButton;
            btn.FlatAppearance.MouseOverBackColor = active ? activeColor : BgButtonHover;
            btn.FlatAppearance.BorderColor = active ? activeColor : BorderSubtle;
            if (!btn.Enabled)
            {
                btn.ForeColor = TextMuted;
            }
            else if (active && (activeColor.R * 299 + activeColor.G * 587 + activeColor.B * 114) > 155000)
            {
                btn.ForeColor = BgWindow;
            }
            else
            {
                btn.ForeColor = TextPrimary;
            }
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
            menu.Items.Add(CreateTrayItem(L.T("Open M-Helper"), delegate { ShowPopup(); }, UiFonts.Semibold88));
            menu.Items.Add(CreateTrayItem(L.T("Settings..."), delegate
            {
                if (_modalOpen) { FocusActiveModal(); return; }
                ShowPopup();
                OpenSettingsDialog();
            }));
            _miFansPower = CreateTrayItem(L.T("Fans + Power..."), delegate
            {
                if (_modalOpen) { FocusActiveModal(); return; }
                if (!_settings.GetCategories().AnyFansPower) return;
                ShowPopup();
                OpenSubWindow(() => new FansPowerForm(_acpi, _smu, _intel, _settings, () => { RefreshHardwareStateAsync(false); UpdateFanFollow(); }));
            });
            _miExtra = CreateTrayItem(L.T("Extra Settings..."), delegate
            {
                if (_modalOpen) { FocusActiveModal(); return; }
                if (!_settings.GetCategories().AnyExtra) return;
                ShowPopup();
                OpenSubWindow(() => new ExtraForm(_acpi, _settings, ApplyWinKeyState));
            });
            _miKeyboardRgb = CreateTrayItem(UseEcKeyboardBacklight ? L.T("Keyboard light...") : L.T("Keyboard RGB..."), delegate
            {
                if (_modalOpen) { FocusActiveModal(); return; }
                if (!_settings.GetCategories().ShowKeyboardRgb) return;
                ShowPopup();
                OpenKeyboardWindow();
            });
            menu.Items.Add(_miFansPower);
            _miHotkeys = CreateTrayItem(L.T("Hotkeys..."), delegate
            {
                if (_modalOpen) { FocusActiveModal(); return; }
                if (!_settings.GetCategories().ShowHotkeys) return;
                ShowPopup();
                OpenHotkeysWindow();
            });
            _miGpu = CreateTrayItem(L.T("GPU Tuning..."), delegate
            {
                if (_modalOpen) { FocusActiveModal(); return; }
                ShowPopup();
                OpenGpuWindow();
            });
            _miOverlay = CreateTrayItem(L.T("Overlay..."), delegate
            {
                if (_modalOpen) { FocusActiveModal(); return; }
                ShowPopup();
                OpenOverlayWindow();
            });
            menu.Items.Add(_miKeyboardRgb);
            menu.Items.Add(_miHotkeys);
            menu.Items.Add(_miGpu);
            menu.Items.Add(_miOverlay);
            menu.Items.Add(_miExtra);
            menu.Items.Add(CreateTrayItem(L.T("BIOS & driver updates..."), delegate
            {
                if (_modalOpen) { FocusActiveModal(); return; }
                ShowPopup();
                OpenSubWindow(() => new UpdatesForm());
            }));
            menu.Items.Add(CreateTrayItem(L.T("Save Hardware Report..."), delegate { SaveHardwareReport(); }));

            _miSepRgb = new ToolStripSeparator();
            _miRgbOff = CreateTrayItem(L.T("Keyboard RGB: Off"), delegate { TurnOffKeyboardRgb(); });
            menu.Items.Add(_miSepRgb);
            menu.Items.Add(_miRgbOff);

            _miSepBattery = new ToolStripSeparator();
            _miBat60 = CreateTrayItem(L.F("Battery Limit: {0}%", 60), delegate { ApplyBatteryLimit(60); });
            _miBat80 = CreateTrayItem(L.F("Battery Limit: {0}%", 80), delegate { ApplyBatteryLimit(80); });
            _miBat100 = CreateTrayItem(L.F("Battery Limit: {0}%", 100), delegate { ApplyBatteryLimit(100); });
            menu.Items.Add(_miSepBattery);
            menu.Items.Add(_miBat60);
            menu.Items.Add(_miBat80);
            menu.Items.Add(_miBat100);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(CreateTrayItem(L.T("Quit"), delegate { ExitApp(); }, null, "danger"));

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
        }

        private void PositionAboveTray()
        {
            Point cursor = Cursor.Position;
            Screen scr = Screen.FromPoint(cursor) ?? Screen.PrimaryScreen;
            Rectangle wa = scr.WorkingArea;
            Rectangle bounds = scr.Bounds;
            int margin = S(12);
            FitToWorkArea(wa.Height - margin * 2);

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

        // Large text on a small screen: the layout can be taller than the work area. Cap the height and let
        // the popup scroll so the bottom rows (status, Run on Startup, update link, Quit) stay reachable.
        private void FitToWorkArea(int maxH)
        {
            if (_layoutHeight <= 0) return;
            if (_layoutHeight > maxH && maxH > S(200))
            {
                AutoScrollMargin = new Size(0, S(8));
                AutoScroll = true;
                // Window wider by the scroll bar so the client area (and the layout) keeps its width.
                Size = new Size(S(392) + SystemInformation.VerticalScrollBarWidth, maxH);
            }
            else if (AutoScroll)
            {
                ResetScroll();
                ClientSize = new Size(S(392), _layoutHeight);
            }
        }

        private void ResetScroll()
        {
            if (!AutoScroll) return;
            AutoScrollPosition = Point.Empty;
            AutoScroll = false;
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

            // Flag first, then try: a running refresh may have read the EC before the caller's change.
            Interlocked.Exchange(ref _refreshAgain, 1);
            if (Interlocked.CompareExchange(ref _refreshInFlight, 1, 0) != 0) return;
            Interlocked.Exchange(ref _refreshAgain, 0);   // this run reads after the request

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
                        FirmwareGpuSwitch.ReadEcModeFallback(gpu, _acpi);
                    }

                    if (!IsDisposed && IsHandleCreated)
                    {
                        try { BeginInvoke((Action)(() => RenderHardwareState(snap, cats, readGpu, gpu, gpuErr))); }
                        catch { }
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _refreshInFlight, 0);
                    bool again = Interlocked.Exchange(ref _refreshAgain, 0) == 1;
                    if ((again || Interlocked.CompareExchange(ref _pendingGpuMuxRead, 0, 0) == 1) && !IsDisposed)
                    {
                        RefreshHardwareStateAsync(false);
                    }
                }
            });
        }

        // Without a GPU reading both fan speeds still show. No words in that line, so it needs no translation.
        private static string FormatTempLine(EcSnapshot s, bool hideGpu)
        {
            return hideGpu
                ? string.Format("CPU {0}°C ({1} RPM  •  {2} RPM)", s.CpuTempC, s.CpuFanRpm, s.GpuFanRpm)
                : L.F("CPU {0}°C ({1} RPM)   •   GPU {2}°C ({3} RPM)", s.CpuTempC, s.CpuFanRpm, s.GpuTempC, s.GpuFanRpm);
        }

        private void RenderHardwareState(EcSnapshot s, UiCategorySettings cats, bool updatedGpu, FirmwareGpuInfo gpu, string gpuErr)
        {
            if (IsDisposed) return;

            if (updatedGpu)
            {
                _cachedGpuInfo = gpu;
                _cachedGpuErr = gpuErr;
            }

            if (_acpi != null && s != null)
            {
                NoteShiftMode(s.ShiftMode);
                if (cats.ShowLiveTelemetry)
                {
                    if (s.GpuTempC > 0) _sawGpuTemp = true;
                    bool hideGpu = !_sawGpuTemp && !MayHaveDgpu
                        && (_cachedGpuInfo == null || !_cachedGpuInfo.SwitchSupported);
                    _lblTempRpm.Text = FormatTempLine(s, hideGpu);

                    string wattStr = Math.Abs(s.BatteryWatts) < 0.1
                        ? L.T("Idle (0 W)")
                        : (s.BatteryWatts > 0 ? string.Format("+{0:F1} W", s.BatteryWatts) : string.Format("{0:F1} W", s.BatteryWatts));
                    string healthStr = s.BatteryHealthPct > 0 ? L.F("Health {0:F1}%", s.BatteryHealthPct) : L.T("Health --%");
                    _lblBatteryInfo.Text = L.F("Battery {0}% ({1})   •   {2}   •   {3}",
                        s.BatteryPercent, s.AcOnline ? "AC" : "DC", wattStr, healthStr);
                }

                bool canWrite = _acpi.CanWrite;

                if (cats.ShowPerformanceModes)
                {
                    StyleButton(_btnEco, s.ShiftMode == ShiftMode.Eco, AccentGreen);
                    StyleButton(_btnBalanced, s.ShiftMode == ShiftMode.Balanced, AccentBlue);
                    StyleButton(_btnExtreme, s.ShiftMode == ShiftMode.Extreme, AccentRed);
                    _btnEco.Enabled = _btnBalanced.Enabled = _btnExtreme.Enabled = canWrite;
                }

                if (cats.ShowFansCooling)
                {
                    StyleButton(_btnFanAuto, s.FanMode == FanMode.Auto && !s.CoolerBoost, AccentBlue);
                    StyleButton(_btnFanSilent, s.FanMode == FanMode.Silent && !s.CoolerBoost, AccentGreen);
                    StyleButton(_btnCoolerBoost, s.CoolerBoost, AccentRed);
                    _btnFanAuto.Enabled = _btnFanSilent.Enabled = canWrite;
                    _btnCoolerBoost.Enabled = canWrite && _acpi.HasCoolerBoost;
                }

                if (cats.ShowFansCooling || cats.ShowCustomFanCurves)
                {
                    // Keep the last known state when the fan-mode read was skipped or failed (0 / Unknown).
                    if (s.FanMode == FanMode.Auto || s.FanMode == FanMode.Silent || s.FanMode == FanMode.Advanced)
                        _lastCustomFanActive = s.FanMode == FanMode.Advanced && !s.CoolerBoost;
                    if (cats.AnyFansPower)
                    {
                        _btnFansPower.Text = GetFansPowerButtonLabel(cats, _lastCustomFanActive, _compactBtnRow);
                        StyleButton(_btnFansPower, cats.ShowCustomFanCurves && _lastCustomFanActive, AccentBlue);
                    }
                }

                if (cats.ShowBatteryLimit)
                {
                    if (s.ChargeLimitPct >= 50 && s.ChargeLimitPct <= 100 && !_sliderBat.IsDragging)
                    {
                        _lblBatLimit.Text = L.F("Limit: {0}%", s.ChargeLimitPct);
                        _sliderBat.SetValueSilently(s.ChargeLimitPct);
                        _sliderBat.SetAccentColor(s.ChargeLimitPct <= 65 ? AccentGreen : (s.ChargeLimitPct <= 85 ? AccentBlue : AccentAmber));

                        StyleButton(_btnBat60, s.ChargeLimitPct == 60, AccentGreen);
                        StyleButton(_btnBat80, s.ChargeLimitPct == 80, AccentBlue);
                        StyleButton(_btnBat100, s.ChargeLimitPct == 100, AccentAmber);
                    }
                    _btnBat60.Enabled = _btnBat80.Enabled = _btnBat100.Enabled = _sliderBat.Enabled = canWrite && _acpi.HasChargeLimit;
                }
            }

            if (cats.ShowGpuMux)
            {
                if (_cachedGpuInfo != null)
                {
                    string curName = FormatGpuModeName(_cachedGpuInfo.Current);
                    string reqName = FormatGpuModeName(_cachedGpuInfo.Requested);
                    if (_cachedGpuInfo.SwitchPending)
                    {
                        _lblGpuStatus.Text = L.F("Active: {0}  →  Pending: {1} (Shut down to apply)", curName, reqName);
                        _lblGpuStatus.ForeColor = AccentAmber;
                    }
                    else if (!_cachedGpuInfo.SwitchSupported && _cachedGpuInfo.EcMode.HasValue)
                    {
                        // older MSI firmware: the mode is known from the EC, switching is left to MSI Center
                        _lblGpuStatus.Text = L.F("Active: {0} (switch it in MSI Center)", FormatGpuModeName(_cachedGpuInfo.EcMode.Value));
                        _lblGpuStatus.ForeColor = TextMuted;
                    }
                    else if (!_cachedGpuInfo.SwitchSupported)
                    {
                        // the mode bits can't be trusted either, so the reason replaces "Active: ..."
                        _lblGpuStatus.Text = L.T("Firmware reports GPU MUX switch is not supported.");
                        _lblGpuStatus.ForeColor = AccentAmber;
                    }
                    else if (_acpi == null || !_acpi.CanWrite)
                    {
                        _lblGpuStatus.Text = L.T("EC writes are disabled on this system.");
                        _lblGpuStatus.ForeColor = AccentAmber;
                    }
                    else
                    {
                        _lblGpuStatus.Text = L.F("Active: {0}", curName);
                        _lblGpuStatus.ForeColor = TextMuted;
                    }

                    bool canMux = !_gpuSwitchInProgress && _cachedGpuInfo.SwitchSupported && _acpi != null && _acpi.CanWrite;
                    _btnGpuHybrid.Enabled = canMux;
                    _btnGpuDiscrete.Enabled = canMux && _cachedGpuInfo.DiscreteSupported;
                    _btnGpuIntegrated.Enabled = canMux && _cachedGpuInfo.IntegratedSupported;

                    FirmwareGpuMode shown = _cachedGpuInfo.EcMode ?? _cachedGpuInfo.Requested;
                    StyleButton(_btnGpuHybrid, shown == FirmwareGpuMode.Hybrid, AccentBlue);
                    StyleButton(_btnGpuDiscrete, shown == FirmwareGpuMode.Discrete, AccentRed);
                    StyleButton(_btnGpuIntegrated, shown == FirmwareGpuMode.Integrated, AccentGreen);
                }
                else
                {
                    _lblGpuStatus.Text = _cachedGpuErr ?? L.T("GPU MUX not available.");
                    _lblGpuStatus.ForeColor = AccentAmber;
                    _btnGpuHybrid.Enabled = _btnGpuDiscrete.Enabled = _btnGpuIntegrated.Enabled = false;
                }
            }
        }

        // ---------------- MSI Fn hotkeys ----------------

        /// <summary>Starts or stops the key listener (MSI keys and "Disable Windows Key"). False when it could not start.</summary>
        private bool ApplyHotkeyState()
        {
            if (_hotkeys == null) return false;
            bool ok = true;
            UiCategorySettings cats = _settings.GetCategories();
            // Hidden with its card, like the other hardware switches: no blocked key without a visible way back.
            bool winOff = cats.ShowHardwareSwitches && _settings.GetExtraBool(AppSettings.KeyWinKeyOff, false);
            _hotkeys.BlockWinKeys = winOff;
            bool want = winOff || (cats.ShowHotkeys && _settings.GetHotkeySettings().Enabled);
            if (want)
            {
                ok = _hotkeys.Install();
                if (!ok) SetStatus(L.T("Could not start the hotkey listener."), true);
            }
            else
            {
                _hotkeys.Uninstall();
            }
            ApplyWinKeyHotkey(false);
            UpdateSpeakerWatch();
            SyncMicLedFromSystemAsync();
            return ok;
        }

        /// <summary>For the Extra window. suspendHotkey: it records a new combination, so the current one must reach it. Null or what went wrong.</summary>
        private string ApplyWinKeyState(bool suspendHotkey)
        {
            if (suspendHotkey) { ApplyWinKeyHotkey(true); return null; }
            if (!ApplyHotkeyState()) return L.T("Could not start the hotkey listener.");
            return ApplyWinKeyHotkey(false);
        }

        private string ApplyWinKeyHotkey(bool suspend)
        {
            int mods, vk;
            bool on = _settings.GetWinKeyHotkey(out mods, out vk) && _settings.GetCategories().ShowHardwareSwitches && !suspend;
            if (!on)
            {
                if (_winKeyHotkey != null) { _winKeyHotkey.Dispose(); _winKeyHotkey = null; }
                return null;
            }
            if (_winKeyHotkey == null) _winKeyHotkey = new OvlHotkeyWindow(() => ToggleWinKey(true));
            return _winKeyHotkey.Register(mods, vk) ? null : L.F("Hotkey {0} is in use by another program.", OvlConfig.HotkeyText(mods, vk));
        }

        private void ToggleWinKey(bool osd)
        {
            if (!_settings.GetCategories().ShowHardwareSwitches)
            {
                ShowOsd(osd, L.T("Tick Hardware Switches in Settings first."), AccentAmber);
                return;
            }
            bool off = !_settings.GetExtraBool(AppSettings.KeyWinKeyOff, false);
            _settings.SetExtra(AppSettings.KeyWinKeyOff, off);
            string err;
            _settings.Save(out err);
            bool ok = ApplyHotkeyState();
            var extra = _activeModal as ExtraForm;
            if (extra != null && !extra.IsDisposed) extra.ShowWinKeyState();
            string text = !ok ? L.T("Could not start the hotkey listener.") : off ? L.T("Windows key OFF.") : L.T("Windows key ON.");
            SetStatus(text, !ok);
            ShowOsd(osd, text, !ok ? AccentAmber : off ? AccentRed : AccentGreen);
        }

        private void OpenHotkeysWindow()
        {
            OpenSubWindow(() => new HotkeysForm(_settings, _hotkeys, () => ApplyHotkeyState(), MicLedVerifiedModel()));
        }

        private void OnHotkeyPressed(string id)
        {
            var hkForm = _activeModal as HotkeysForm;
            if (hkForm != null && hkForm.IsLearning) return;

            HotkeySettings hs = _settings.GetHotkeySettings();
            if (!hs.Enabled || !_settings.GetCategories().ShowHotkeys) return;   // the listener may run for the Windows key only
            HotkeyAction act;
            if (!hs.Map.TryGetValue(id, out act) || act == HotkeyAction.None) return;
            bool osd = hs.ShowOsd;

            ThreadPool.QueueUserWorkItem(delegate
            {
                // MSI Center does the same job when it runs; acting twice would undo it (mic toggle).
                bool msiHandles = SystemTuning.IsMsiHotkeyServiceRunning();
                if (msiHandles || IsDisposed || !IsHandleCreated) return;
                try { BeginInvoke((Action)delegate { RunHotkeyAction(act, osd); }); } catch { }
            });
        }

        private void RunHotkeyAction(HotkeyAction act, bool osd)
        {
            switch (act)
            {
                case HotkeyAction.MicMute:
                {
                    bool? muted = null;
                    try { muted = MicMute.Toggle(); } catch { }
                    if (muted.HasValue) SyncMicLed(muted.Value);
                    if (!muted.HasValue)
                        ShowOsd(osd, L.T("No microphone found"), AccentAmber);
                    else
                    {
                        SetStatus(muted.Value ? L.T("Microphone muted.") : L.T("Microphone on."), false);
                        ShowOsd(osd, muted.Value ? L.T("Microphone muted") : L.T("Microphone on"), muted.Value ? AccentRed : AccentGreen);
                    }
                    break;
                }
                case HotkeyAction.CyclePerformanceMode:
                {
                    if (_acpi == null || !_acpi.CanWrite) { ShowOsd(osd, L.T("Performance modes not available"), AccentAmber); break; }
                    byte? cur = _acpi.ReadEc(MsiAcpi.RegShiftMode);
                    ShiftMode next;
                    if (cur.HasValue && cur.Value == (byte)ShiftMode.Eco) next = ShiftMode.Balanced;
                    else if (cur.HasValue && cur.Value == (byte)ShiftMode.Balanced) next = ShiftMode.Extreme;
                    else if (cur.HasValue && cur.Value == (byte)ShiftMode.Extreme) next = ShiftMode.Eco;
                    else next = ShiftMode.Balanced;
                    if (_smu != null) _smu.StopLimitWatch("stopped: performance mode changed by hotkey");
                    if (_intel != null) _intel.StopLimitWatch("stopped: performance mode changed by hotkey");
                    bool ok = _acpi.SetShiftMode(next);
                    if (ok) RememberShiftMode(next);
                    SetStatus(ok ? L.F("Performance mode set to {0}.", ShiftModeName(next)) : L.T("Failed to set performance mode."), !ok);
                    if (ok)
                        ShowOsd(osd, L.F("Performance: {0}", ShiftModeName(next)), next == ShiftMode.Eco ? AccentGreen : (next == ShiftMode.Extreme ? AccentRed : AccentBlue));
                    else
                        ShowOsd(osd, L.T("Could not change performance mode"), AccentAmber);
                    RefreshHardwareStateAsync(false);
                    break;
                }
                case HotkeyAction.CoolerBoost:
                {
                    if (_acpi == null || !_acpi.CanWrite || !_acpi.HasCoolerBoost) { ShowOsd(osd, L.T("Cooler Boost not available"), AccentAmber); break; }
                    byte? cb = _acpi.ReadEc(MsiAcpi.RegCoolerBoost);
                    bool target = !(cb.HasValue && (cb.Value & 0x80) != 0);
                    bool ok = _acpi.SetCoolerBoost(target);
                    SetStatus(ok ? (target ? L.T("Cooler Boost ON.") : L.T("Cooler Boost OFF.")) : L.T("Failed to toggle Cooler Boost."), !ok);
                    ShowOsd(osd, ok ? (target ? L.T("Cooler Boost on") : L.T("Cooler Boost off")) : L.T("Could not change Cooler Boost"), ok ? (target ? AccentRed : AccentBlue) : AccentAmber);
                    RefreshHardwareStateAsync(false);
                    break;
                }
                case HotkeyAction.WebcamToggle:
                {
                    if (_acpi == null || !_acpi.CanWrite || !_acpi.HasWebcamSwitch) { ShowOsd(osd, L.T("Webcam switch not available"), AccentAmber); break; }
                    byte? cam = _acpi.ReadEc(MsiAcpi.RegWebcam);
                    bool target = !(cam.HasValue && (cam.Value & 0x02) != 0);
                    bool ok = _acpi.SetWebcamEnabled(target);
                    ShowOsd(osd, ok ? (target ? L.T("Webcam on") : L.T("Webcam off")) : L.T("Could not change webcam"), ok ? (target ? AccentGreen : AccentRed) : AccentAmber);
                    break;
                }
                case HotkeyAction.WindowsKeyToggle:
                    ToggleWinKey(osd);
                    break;
                case HotkeyAction.NextKeyboardEffect:
                {
                    NextKeyboardEffect(osd);
                    break;
                }
                case HotkeyAction.ShowFanMode:
                {
                    // The firmware switches the fans itself; read the result a moment later and show it.
                    if (_acpi == null) break;
                    var t = new System.Windows.Forms.Timer { Interval = 400 };
                    t.Tick += delegate
                    {
                        t.Stop();
                        t.Dispose();
                        byte? cb = _acpi.ReadEc(MsiAcpi.RegCoolerBoost);
                        byte? fm = _acpi.ReadEc(MsiAcpi.RegFanMode);
                        string txt;
                        Color col = AccentBlue;
                        if (cb.HasValue && (cb.Value & 0x80) != 0) { txt = L.T("Cooler Boost on"); col = AccentRed; }
                        else if (fm.HasValue && fm.Value == (byte)FanMode.Silent) { txt = L.T("Fans: Silent"); col = AccentGreen; }
                        else if (fm.HasValue && fm.Value == (byte)FanMode.Advanced) txt = L.T("Fans: Custom");
                        else txt = L.T("Fans: Auto");
                        ShowOsd(osd, txt, col);
                        RefreshHardwareStateAsync(false);
                    };
                    t.Start();
                    break;
                }
                case HotkeyAction.OpenMHelper:
                    if (Visible && !_modalOpen) HidePopup(); else ShowPopup();
                    break;
                case HotkeyAction.BluetoothSettings:
                    try { DisplayPower.OpenBluetoothSettings(); } catch { ShowOsd(osd, L.T("Could not open Bluetooth settings"), AccentAmber); }
                    break;
                case HotkeyAction.DisplayOff:
                {
                    // Wait for the key release, or the key-up itself wakes the screen again.
                    var t = new System.Windows.Forms.Timer { Interval = 1000 };
                    t.Tick += delegate { t.Stop(); t.Dispose(); DisplayPower.TurnOff(); };
                    t.Start();
                    break;
                }
            }
        }

        // Mic-key LED follows the mute state (only while M-Helper handles the keys and the option is on).
        private void SyncMicLed(bool muted)
        {
            if (_acpi == null || !_acpi.CanWrite || !_acpi.HasMicMuteLed) return;
            HotkeySettings hs = _settings.GetHotkeySettings();
            bool allowed = MuteLedsAllowed(hs);
            // With the option off, only undo an LED we lit ourselves; never touch the register otherwise.
            if (!allowed && !_micLedLit) return;
            bool on = muted && allowed;
            try { if (_acpi.SetMicMuteLed(on)) _micLedLit = on; } catch { }
        }

        private bool MuteLedsAllowed(HotkeySettings hs)
        {
            return hs.Enabled && (hs.MicLed.HasValue ? hs.MicLed.Value : MicLedVerifiedModel()) && _settings.GetCategories().ShowHotkeys;
        }

        // Speaker-mute key LED (F1 on the A18): Windows does the muting itself, only the light is ours.
        private void UpdateSpeakerWatch()
        {
            bool want = _acpi != null && _acpi.CanWrite && _acpi.HasSpeakerMuteLed && MuteLedsAllowed(_settings.GetHotkeySettings());
            if (want && _speakerWatch == null)
                _speakerWatch = new MicMute.SpeakerWatch(OnSpeakerMuteChanged);
            else if (!want && _speakerWatch != null)
            {
                _speakerWatch.Dispose();
                _speakerWatch = null;
                if (_speakerLedLit) ThreadPool.QueueUserWorkItem(delegate { try { if (_acpi.SetSpeakerMuteLed(false)) _speakerLedLit = false; } catch { } });
            }
        }

        private bool OnSpeakerMuteChanged(bool muted)
        {
            if (SystemTuning.IsMsiHotkeyServiceRunning()) return false;   // MSI Center owns the LED then
            if (!_acpi.SetSpeakerMuteLed(muted)) return false;
            _speakerLedLit = muted;
            return true;
        }

        // EC 0x2C bit 1 = mic LED is confirmed on these EC firmwares; elsewhere the user opts in.
        /// <summary>No USB RGB keyboard, but msi-ec lists a single-colour EC backlight for this firmware (Katana GF66, #17).</summary>
        private bool UseEcKeyboardBacklight
        {
            get { return (_rgb == null || !_rgb.IsSupported) && _acpi != null && _acpi.HasKbdBacklightRegister; }
        }

        private void OpenKeyboardWindow()
        {
            // The EC window only when the byte really holds 0x80..0x83 now: RGB laptops share these EC layouts.
            if (UseEcKeyboardBacklight && _acpi.ReadKbdBacklightLevel().HasValue)
                OpenSubWindow(() => new KeyboardBacklightForm(_acpi, _settings, _kbdLight, UpdateKbdLight));
            else
                OpenSubWindow(() => new KeyboardRgbForm(_rgb, _settings, UpdateRgbLive, _rgbLive));
        }

        private bool MicLedVerifiedModel()
        {
            string fw = _acpi != null ? (_acpi.EcFirmware ?? "") : "";
            return fw.StartsWith("182L", StringComparison.Ordinal)
                || fw.StartsWith("15M2", StringComparison.Ordinal);
        }

        private void SyncMicLedFromSystemAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (SystemTuning.IsMsiHotkeyServiceRunning()) return;   // MSI Center owns the LED then
                bool muted = false;
                try
                {
                    bool? m = null;
                    Thread t = new Thread(() => { try { m = MicMute.IsMuted(); } catch { } });
                    t.SetApartmentState(ApartmentState.MTA);
                    t.IsBackground = true;
                    t.Start();
                    t.Join(3000);
                    muted = m.HasValue && m.Value;
                }
                catch { }
                SyncMicLed(muted);
            });
        }

        private void ShowOsd(bool enabled, string text, Color accent)
        {
            if (!enabled) return;
            try
            {
                if (_osd == null || _osd.IsDisposed) _osd = new HotkeyOsd();
                _osd.ShowMessage(text, accent);
            }
            catch { }
        }

        /// <summary>A mode button: switches and remembers the choice for the next start.</summary>
        private void PickShiftMode(ShiftMode mode)
        {
            if (ApplyShiftMode(mode)) RememberShiftMode(mode);
        }

        private bool ApplyShiftMode(ShiftMode mode)
        {
            if (_acpi == null || !_acpi.CanWrite) return false;
            if (_smu != null) _smu.StopLimitWatch("stopped: performance mode changed in M-Helper");
            if (_intel != null) _intel.StopLimitWatch("stopped: performance mode changed in M-Helper");
            bool ok = _acpi.SetShiftMode(mode);
            SetStatus(ok ? L.F("Performance mode set to {0}.", ShiftModeName(mode)) : L.T("Failed to set performance mode."), !ok);
            RefreshHardwareStateAsync(false);
            return ok;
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
            // Only Auto / Silent write a fan table (RestoreAutoFanMode); Basic leaves the tables alone.
            if (ok && (mode == FanMode.Auto || mode == FanMode.Silent) && !_acpi.StockFanTableKnown)
            {
                int[] dc, dg;
                SetStatus(FansPowerForm.GenericAutoCurveNote(_settings.TryGetDrawnFanCurve(out dc, out dg)), true);
            }
            else
                SetStatus(ok ? L.F("Fan mode set to {0}.", FanModeName(mode)) : L.T("Failed to set fan mode."), !ok);
            RefreshHardwareStateAsync(false);
        }

        private void ToggleCoolerBoost()
        {
            if (_acpi == null || !_acpi.CanWrite || !_acpi.HasCoolerBoost) return;
            byte? cb = _acpi.ReadEc(MsiAcpi.RegCoolerBoost);
            bool currentlyOn = cb.HasValue && ((cb.Value & 0x80) != 0);
            bool target = !currentlyOn;
            bool ok = _acpi.SetCoolerBoost(target);
            SetStatus(ok ? (target ? L.T("Cooler Boost ON.") : L.T("Cooler Boost OFF.")) : L.T("Failed to toggle Cooler Boost."), !ok);
            RefreshHardwareStateAsync(false);
        }

        private void ApplyBatteryLimit(int pct)
        {
            if (_acpi == null || !_acpi.CanWrite || !_acpi.HasChargeLimit) return;
            bool ok = _acpi.SetChargeLimit(pct);
            SetStatus(ok ? L.F("Battery charge limit set to {0}% (saved in EC).", pct) : L.T("Failed to set battery charge limit."), !ok);
            RefreshHardwareStateAsync(false);
        }

        private static Color[] RgbEffectColors(KeyboardRgbSettings cur)
        {
            if (cur.EffectColors == null || cur.EffectColors.Length == 0) return null;
            var fx = new Color[cur.EffectColors.Length];
            for (int i = 0; i < fx.Length; i++) fx[i] = Color.FromArgb((cur.EffectColors[i] >> 16) & 0xFF, (cur.EffectColors[i] >> 8) & 0xFF, cur.EffectColors[i] & 0xFF);
            return fx;
        }

        // Static -> Breathing -> Cycle -> Wave (if the keyboard has it) -> Off -> Static, like MSI's own effect key.
        private void NextKeyboardEffect(bool osd)
        {
            if (_rgb == null || !_rgb.IsSupported) { ShowOsd(osd, L.T("No MysticLight USB keyboard detected."), AccentAmber); return; }
            KeyboardRgbSettings cur = _settings.GetRgbSettings();
            KeyboardRgbMode next;
            switch (cur.Mode)
            {
                case KeyboardRgbMode.Static: next = KeyboardRgbMode.Breathing; break;
                case KeyboardRgbMode.Breathing: next = KeyboardRgbMode.Cycle; break;
                case KeyboardRgbMode.Cycle: next = _rgb.SupportsWave ? KeyboardRgbMode.Wave : KeyboardRgbMode.Off; break;
                case KeyboardRgbMode.Wave: next = KeyboardRgbMode.Off; break;
                default: next = KeyboardRgbMode.Static; break;
            }
            // Most SteelSeries per-key keyboards have no effects here: the key only switches the lighting off and on.
            if (!_rgb.SupportsEffects) next = cur.Mode == KeyboardRgbMode.Off ? KeyboardRgbMode.Static : KeyboardRgbMode.Off;
            int bright = cur.BrightnessPct > 0 ? cur.BrightnessPct : 100;
            Color col = Color.FromArgb((cur.ColorRgb >> 16) & 0xFF, (cur.ColorRgb >> 8) & 0xFF, cur.ColorRgb & 0xFF);
            Color[] fx = RgbEffectColors(cur);
            // SteelSeries: the saved white balance and painted keys, as the keyboard window sends them (without this a
            // hotkey press before that window was opened sent 100/100/100 and no painted keys).
            if (_rgb.Kind == KeyboardRgbKind.SteelSeriesKlc)
            {
                _rgb.SetWhiteBalance(cur.WhiteR, cur.WhiteG, cur.WhiteB);
                _rgb.SetKeyColors(cur.KeyColors);
            }
            string hwErr;
            if (!_rgb.Apply(next, col, bright, cur.SpeedPct, true, fx, out hwErr))
            {
                SetStatus(L.F("Keyboard RGB error: {0}", hwErr), true);
                ShowOsd(osd, L.T("Keyboard RGB error"), AccentAmber);
                return;
            }
            _settings.UpdateRgbPreferences(next, cur.ColorRgb, bright, cur.SpeedPct);
            UpdateRgbLive();   // lighting that follows the PC starts / stops with the new effect
            if (!_rgb.SavesToFlash) _settings.SetRgbSteelSeriesReapply(true);   // keep the new state after a restart / sleep
            if (_rgb.HasLightbar && cur.LightbarReapply && cur.LightbarSync)    // a matched lightbar goes off and on with it
            {
                string barErr;
                _rgb.ApplyLightbar(next != KeyboardRgbMode.Off, col, bright, out barErr);
            }
            string saveErr;
            _settings.Save(out saveErr);
            RefreshOpenKeyboardWindow();
            string name;
            switch (next)
            {
                case KeyboardRgbMode.Static: name = L.T("Static"); break;
                case KeyboardRgbMode.Breathing: name = L.T("Breathing"); break;
                case KeyboardRgbMode.Cycle: name = L.T("Cycle"); break;
                case KeyboardRgbMode.Wave: name = L.T("Wave"); break;
                default: name = L.T("Off"); break;
            }
            ShowOsd(osd, L.F("Keyboard: {0}", name), next == KeyboardRgbMode.Off ? AccentRed : AccentGreen);
        }

        // The lighting was changed from outside the Keyboard window: it must show that, or its next change sends the old state.
        private void RefreshOpenKeyboardWindow()
        {
            var win = _activeModal as KeyboardRgbForm;
            if (win != null && !win.IsDisposed) win.ReloadLighting();
        }

        private void TurnOffKeyboardRgb()
        {
            if (_rgb == null || !_rgb.IsSupported)
            {
                SetStatus(L.T("No MysticLight USB keyboard detected."), true);
                return;
            }

            KeyboardRgbSettings cur = _settings.GetRgbSettings();
            Color col = Color.FromArgb((cur.ColorRgb >> 16) & 0xFF, (cur.ColorRgb >> 8) & 0xFF, cur.ColorRgb & 0xFF);
            string hwErr;
            bool ok = _rgb.Apply(KeyboardRgbMode.Off, col, cur.BrightnessPct, cur.SpeedPct, true, out hwErr);
            if (!ok)
            {
                SetStatus(L.F("Keyboard RGB error: {0}", hwErr), true);
                return;
            }

            _settings.UpdateRgbPreferences(KeyboardRgbMode.Off, cur.ColorRgb, cur.BrightnessPct, cur.SpeedPct);
            UpdateRgbLive();
            if (!_rgb.SavesToFlash) _settings.SetRgbSteelSeriesReapply(true); // keep it off after a restart / sleep too
            if (_rgb.HasLightbar && cur.LightbarReapply)
            {
                string barErr;
                _rgb.ApplyLightbar(false, Color.Black, 0, out barErr);
                if (!cur.LightbarSync)
                    _settings.UpdateLightbarPreferences(false, false, cur.LightbarColorRgb, cur.LightbarBrightnessPct);
            }
            string saveErr;
            _settings.Save(out saveErr);
            RefreshOpenKeyboardWindow();
            SetStatus(_rgb.SavesToFlash
                ? L.T("Keyboard RGB turned OFF (saved to keyboard flash).")
                : L.T("Keyboard RGB turned OFF."), false);
        }

        private static string FormatGpuModeName(FirmwareGpuMode m)
        {
            switch (m)
            {
                case FirmwareGpuMode.Hybrid: return "MSHybrid";
                case FirmwareGpuMode.Discrete: return L.T("Discrete");
                case FirmwareGpuMode.Integrated: return L.T("Integrated");
                default: return m.ToString();
            }
        }

        // Display names for the enum values printed in status / OSD text (English = the enum name).
        private static string ShiftModeName(ShiftMode m)
        {
            switch (m)
            {
                case ShiftMode.Eco: return L.T("Eco");
                case ShiftMode.Balanced: return L.T("Balanced");
                case ShiftMode.Sport: return L.T("Sport");
                case ShiftMode.Extreme: return L.T("Extreme");
                case ShiftMode.Unknown: return L.T("Unknown");
                default: return m.ToString();
            }
        }

        private static string FanModeName(FanMode m)
        {
            switch (m)
            {
                case FanMode.Auto: return L.T("Auto");
                case FanMode.Silent: return L.T("Silent");
                case FanMode.Advanced: return L.T("Advanced");
                case FanMode.Unknown: return L.T("Unknown");
                default: return m.ToString();
            }
        }

        private void RequestGpuSwitch(FirmwareGpuMode targetMode)
        {
            if (_modalOpen || _gpuSwitchInProgress) return;

            string readErr;
            FirmwareGpuInfo info = FirmwareGpuSwitch.Read(out readErr);
            if (info == null)
            {
                SetStatus(readErr ?? L.T("Cannot read firmware GPU mode."), true);
                return;
            }

            string curLabel = FormatGpuModeName(info.Current);
            string targetLabel = FormatGpuModeName(targetMode);

            if (info.Current == targetMode && info.Requested == targetMode)
            {
                SetStatus(L.F("Already in {0} mode.", targetLabel), false);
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
                        L.F("GPU MUX switch to {0} is already staged for your next cold shutdown.\n\nShut down now to apply it?",
                            targetLabel),
                        L.T("GPU MUX Switch Pending"),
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
                ? "\n\n" + L.T("NOTE: Windows Fast Startup is currently ENABLED. Clicking YES performs a true cold shutdown automatically; if you click NO, use 'Shift + Shut down' later so Windows does not hybrid-hibernate.")
                : "";

            _modalOpen = true;
            DialogResult confirm;
            try
            {
                confirm = MessageBox.Show(
                    this,
                    L.F("Switch GPU MUX mode from {0} to {1}?\n\nA full cold shutdown is required for the firmware to apply this switch.\n\nClick YES to stage the switch and shut down now,\nNO to stage it for your next cold shutdown, or CANCEL to abort.{2}",
                        curLabel, targetLabel, fastNote),
                    L.T("Confirm GPU MUX Switch"),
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
            SetStatus(L.F("Staging GPU MUX switch to {0}...", targetLabel), false);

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
                                bool wasModal = _modalOpen;   // a sub-window opened during the handshake may still be up
                                _modalOpen = true;
                                try { MessageBox.Show(this, err, L.T("GPU MUX Switch Failed"), MessageBoxButtons.OK, MessageBoxIcon.Error); }
                                finally { _modalOpen = wasModal; }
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
                                        ? L.F("Staged {0} — Fast Startup is ON, use Shift+Shut down to apply.", targetLabel)
                                        : L.F("Staged {0} — shut down completely to apply.", targetLabel),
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
                SetStatus(L.T("Wait for GPU MUX switch handshake to finish before quitting."), true);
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
            // User-requested quit: not a crash, even within 60 s of a CPU apply.
            try { _settings.MarkCleanShutdown(); } catch { }
            _allowClose = true;
            Close();
        }

        private System.Windows.Forms.Timer _exitWaitTimer;

        /// <summary>
        /// Restart paths (self-update, language): closes the open sub-window and waits for it and for a GPU handshake
        /// to finish, then runs beforeExit (starts the new instance; false = stay open) and quits.
        /// True = closed right now.
        /// </summary>
        private bool ExitAppWhenFree(Func<bool> beforeExit)
        {
            if (_exitWaitTimer != null) return false;   // already waiting
            if (!_modalOpen && !_gpuSwitchInProgress) return ExitNow(beforeExit);

            _exitWaitTimer = new System.Windows.Forms.Timer { Interval = 200 };
            _exitWaitTimer.Tick += delegate
            {
                if (IsDisposed) { _exitWaitTimer.Stop(); return; }
                if (_modalOpen || _gpuSwitchInProgress)
                {
                    // Retried: a busy window refuses to close until its work is done.
                    if (_activeModal != null && !_activeModal.IsDisposed) { try { _activeModal.Close(); } catch { } }
                    return;
                }
                _exitWaitTimer.Stop();
                _exitWaitTimer.Dispose();
                _exitWaitTimer = null;
                ExitNow(beforeExit);
            };
            if (_activeModal != null && !_activeModal.IsDisposed) { try { _activeModal.Close(); } catch { } }
            _exitWaitTimer.Start();
            return false;
        }

        private bool ExitNow(Func<bool> beforeExit)
        {
            if (beforeExit != null && !beforeExit()) return false;
            try { _settings.MarkCleanShutdown(); } catch { }
            _allowClose = true;
            Close();
            return true;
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
                            return (obj["Model"] as string ?? L.T("MSI Laptop")).Trim();
                        }
                    }
                }
            }
            catch { }
            return L.T("MSI Laptop");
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
                    return L.F("Refusing to install into reparse point / junction '{0}'.", targetDir);

                AppSettings.EnsureProtectedConfigDirectory(targetDir);

                string srcExe = typeof(StartupTask).Assembly.Location;
                string dstExe = Path.Combine(targetDir, "M-Helper.exe");
                if (AppSettings.IsReparsePointOrSymlink(srcExe) || AppSettings.IsReparsePointOrSymlink(dstExe))
                    return L.T("Refusing to copy across a reparse point / symlink.");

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
                    return L.F("Refusing to overwrite reparse point / symlink at '{0}'.", dstMod);

                string modStatus;
                byte[] verifiedModBytes = RyzenSmuController.ReadVerifiedModuleBytes(out modStatus);
                if (verifiedModBytes != null && !string.Equals(Path.GetFullPath(RyzenSmuController.ModulePath), Path.GetFullPath(dstMod), StringComparison.OrdinalIgnoreCase))
                {
                    File.WriteAllBytes(dstMod, verifiedModBytes);
                    ApplyProtectedFileAcl(dstMod);
                }

                string dstIntelMod = Path.Combine(targetDir, "IntelMSR.bin");
                if (AppSettings.IsReparsePointOrSymlink(dstIntelMod))
                    return L.F("Refusing to overwrite reparse point / symlink at '{0}'.", dstIntelMod);

                string intelModStatus;
                byte[] verifiedIntelBytes = IntelMsrController.ReadVerifiedModuleBytes(out intelModStatus);
                if (verifiedIntelBytes != null && !string.Equals(Path.GetFullPath(IntelMsrController.ModulePath), Path.GetFullPath(dstIntelMod), StringComparison.OrdinalIgnoreCase))
                {
                    File.WriteAllBytes(dstIntelMod, verifiedIntelBytes);
                    ApplyProtectedFileAcl(dstIntelMod);
                }

                string dstMchMod = Path.Combine(targetDir, "IntelMCHBAR.bin");
                if (AppSettings.IsReparsePointOrSymlink(dstMchMod))
                    return L.F("Refusing to overwrite reparse point / symlink at '{0}'.", dstMchMod);
                string mchModStatus;
                byte[] verifiedMchBytes = IntelMsrController.ReadVerifiedMchbarModuleBytes(out mchModStatus);
                if (verifiedMchBytes != null && !string.Equals(Path.GetFullPath(IntelMsrController.MchbarModulePath), Path.GetFullPath(dstMchMod), StringComparison.OrdinalIgnoreCase))
                {
                    File.WriteAllBytes(dstMchMod, verifiedMchBytes);
                    ApplyProtectedFileAcl(dstMchMod);
                }

                // GPU Curve Lab from the release zip (GpuCurveLab subfolder), so the GPU window can open it from here too.
                CurveLabLink.CopyBundledTo(Path.GetDirectoryName(Path.GetFullPath(srcExe)), targetDir, ApplyProtectedFileAcl);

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
                // The delete also fails when there was no task, so ask whether one is still there.
                if (RunSchtasks("/Query /TN \"" + TaskName + "\"", out unused) == 0)
                    return L.T("Windows did not delete the task. Delete \"M-Helper\" in Task Scheduler.");
                return null;
            }

            string exe = !string.IsNullOrEmpty(targetExePath) ? targetExePath : typeof(StartupTask).Assembly.Location;
            string workDir = Path.GetDirectoryName(exe) ?? "";

            if (!IsDirectoryAdminOnlyWritable(workDir))
            {
                return L.F("Refusing to register the no-UAC startup task: the folder {0} (or a folder above it) can be changed without admin rights.", workDir);
            }

            try
            {
                if (!File.Exists(exe) || AppSettings.IsReparsePointOrSymlink(exe) || !HasOnlyAdminWriteAces(File.GetAccessControl(exe)))
                {
                    return L.F("Refusing to register the no-UAC startup task: {0} can be changed without admin rights (owner or permissions). Run M-Helper from the folder you unzipped it to and turn Run on Startup on again.", exe);
                }
            }
            catch (Exception ex)
            {
                return L.F("Failed to verify executable ACLs: {0}", ex.Message);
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
                return code == 0 ? null : L.F("schtasks exited with code {0}", code);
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
