using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    // Settings (all in m-helper.ini via AppSettings.GetExtra/SetExtra):
    //   Ovl.Enabled, Ovl.Hotkey, Ovl.Position (TopLeft|TopRight), Ovl.FontSize (9-24), Ovl.Opacity (0-80 %),
    //   Ovl.Interval (500|1000 ms), Ovl.PerItemColor, Ovl.ShowApi,
    //   items on/off: Ovl.CpuUsage Ovl.CpuTemp Ovl.CpuPower Ovl.GpuTemp Ovl.GpuPower Ovl.Vram Ovl.Fps,
    //   colours (RRGGBB): Ovl.ColRow1..3 and, with per-item colours, Ovl.ColCpuUsage ... Ovl.ColFps
    internal sealed class OvlConfig
    {
        public static readonly string[] ItemNames = { "CpuUsage", "CpuTemp", "CpuPower", "GpuTemp", "GpuPower", "Vram", "Fps" };
        public static readonly string[] ItemTitles = { L.T("CPU usage"), L.T("CPU temp"), L.T("CPU power"), L.T("GPU temp"), L.T("GPU power"), L.T("VRAM used"), "FPS" };   // display only (OverlayForm checkboxes)
        public const int ItemCount = 7;

        public bool Enabled, Hotkey, Right, PerItem, ShowApi;
        public int HotkeyMods = DefaultHotkeyMods, HotkeyVk = DefaultHotkeyVk;   // Win32 MOD_* bits (Alt 1, Ctrl 2, Shift 4, Win 8) + virtual key
        public const int DefaultHotkeyMods = 7, DefaultHotkeyVk = 0x4F;          // Ctrl+Shift+Alt+O

        public static string HotkeyText(int mods, int vk)
        {
            StringBuilder sb = new StringBuilder();
            if ((mods & 2) != 0) sb.Append("Ctrl+");
            if ((mods & 4) != 0) sb.Append("Shift+");
            if ((mods & 1) != 0) sb.Append("Alt+");
            if ((mods & 8) != 0) sb.Append("Win+");
            Keys k = (Keys)vk;
            string n;
            if (k >= Keys.D0 && k <= Keys.D9) n = ((char)('0' + (k - Keys.D0))).ToString();
            else if (k >= Keys.NumPad0 && k <= Keys.NumPad9) n = "Num " + (k - Keys.NumPad0);
            else
            {
                switch (k)
                {
                    case Keys.Oemtilde: n = "`"; break;
                    case Keys.OemMinus: n = "-"; break;
                    case Keys.Oemplus: n = "="; break;
                    case Keys.OemOpenBrackets: n = "["; break;
                    case Keys.Oem6: n = "]"; break;
                    case Keys.Oem5: n = "\\"; break;
                    case Keys.Oem1: n = ";"; break;
                    case Keys.Oem7: n = "'"; break;
                    case Keys.Oemcomma: n = ","; break;
                    case Keys.OemPeriod: n = "."; break;
                    case Keys.OemQuestion: n = "/"; break;
                    case Keys.Next: n = "PageDown"; break;
                    case Keys.Prior: n = "PageUp"; break;
                    case Keys.Scroll: n = "ScrollLock"; break;
                    default: n = k.ToString(); break;
                }
            }
            return sb.Append(n).ToString();
        }
        public int FontPt = 12, Opacity = 0, IntervalMs = 1000;
        public string FontKey = "Default";
        public bool[] On = new bool[ItemCount];
        public Color[] RowColor = new Color[3];
        public Color?[] ItemColorRaw = new Color?[ItemCount];

        public static int RowOf(int item) { return item < 3 ? 0 : (item < 6 ? 1 : 2); }

        public static Color DefaultRowColor(int row)
        {
            switch (row)
            {
                case 0: return Color.FromArgb(96, 165, 250);
                case 1: return Color.FromArgb(52, 211, 153);
                default: return Color.FromArgb(251, 191, 36);
            }
        }

        // RivaTuner look: the row label takes the row colour, values are white unless the item has its own colour.
        public Color ColorOf(int item)
        {
            if (PerItem && ItemColorRaw[item].HasValue) return ItemColorRaw[item].Value;
            return Color.White;
        }

        public static string ToHex(Color c) { return (c.R << 16 | c.G << 8 | c.B).ToString("X6", CultureInfo.InvariantCulture); }

        public static Color? ParseHex(string s)
        {
            int v;
            if (string.IsNullOrEmpty(s) || s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return null;
            return Color.FromArgb((v >> 16) & 255, (v >> 8) & 255, v & 255);
        }

        public static OvlConfig Read(AppSettings st)
        {
            OvlConfig c = new OvlConfig();
            c.Enabled = st.GetExtraBool("Ovl.Enabled", false);
            c.Hotkey = st.GetExtraBool("Ovl.Hotkey", false);
            int hm = st.GetExtraInt("Ovl.HotkeyMods", DefaultHotkeyMods), hv = st.GetExtraInt("Ovl.HotkeyVk", DefaultHotkeyVk);
            if (hv > 0 && hv < 256 && (hm & ~15) == 0) { c.HotkeyMods = hm; c.HotkeyVk = hv; }
            c.Right = string.Equals(st.GetExtra("Ovl.Position", "TopLeft"), "TopRight", StringComparison.OrdinalIgnoreCase);
            c.PerItem = st.GetExtraBool("Ovl.PerItemColor", false);
            c.ShowApi = st.GetExtraBool("Ovl.ShowApi", true);
            c.FontPt = Math.Max(9, Math.Min(24, st.GetExtraInt("Ovl.FontSize", 12)));
            c.Opacity = Math.Max(0, Math.Min(80, st.GetExtraInt("Ovl.Opacity", 0)));
            c.FontKey = OvlFonts.Normalize(st.GetExtra("Ovl.Font", "Default"));
            c.IntervalMs = st.GetExtraInt("Ovl.Interval", 1000) <= 500 ? 500 : 1000;
            for (int i = 0; i < ItemCount; i++)
            {
                c.On[i] = st.GetExtraBool("Ovl." + ItemNames[i], true);
                c.ItemColorRaw[i] = ParseHex(st.GetExtra("Ovl.Col" + ItemNames[i]));
            }
            for (int r = 0; r < 3; r++)
            {
                Color? col = ParseHex(st.GetExtra("Ovl.ColRow" + (r + 1)));
                c.RowColor[r] = col.HasValue ? col.Value : DefaultRowColor(r);
            }
            return c;
        }
    }

    // One piece of overlay text. Kind: 0 = row label, 1 = value, 2 = unit (smaller, right after its value).
    internal struct OvlSeg
    {
        public string Text;
        public Color Col;
        public int Kind;
        public OvlSeg(string t, Color c, int kind) { Text = t; Col = c; Kind = kind; }
    }

    // Message-only window that owns the toggle hotkey (exists only while the overlay feature is enabled and the hotkey is on).
    internal sealed class OvlHotkeyWindow : NativeWindow, IDisposable
    {
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr h, int id);
        private const int Id = 0x4F56;
        private readonly Action _onHotkey;
        private bool _registered;

        public OvlHotkeyWindow(Action onHotkey)
        {
            _onHotkey = onHotkey;
            CreateParams cp = new CreateParams();
            cp.Parent = new IntPtr(-3);   // HWND_MESSAGE
            CreateHandle(cp);
        }

        private int _mods = -1, _vk = -1;

        public bool Register(int mods, int vk)
        {
            if (_registered && mods == _mods && vk == _vk) return true;
            if (_registered) { UnregisterHotKey(Handle, Id); _registered = false; }
            _mods = mods; _vk = vk;
            _registered = RegisterHotKey(Handle, Id, (uint)mods | 0x4000, (uint)vk);
            return _registered;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == Id)
            {
                try { if (_onHotkey != null) _onHotkey(); } catch { }
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
            {
                if (_registered) { UnregisterHotKey(Handle, Id); _registered = false; }
                DestroyHandle();
            }
        }
    }

    // Layered, click-through, topmost, non-activating window drawn with per-pixel alpha.
    internal sealed class OvlWindow : Form
    {
        private const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
        [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr h, IntPtr hdcDst, ref Point pDst, ref Size sz, IntPtr hdcSrc, ref Point pSrc, int key, ref BLEND b, int flags);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [StructLayout(LayoutKind.Sequential)] private struct BLEND { public byte Op, Flags, SrcAlpha, AlphaFormat; }

        private readonly OvlPainter _painter = new OvlPainter();
        private float _scale = 1f;
        private int _maxW;
        private string _lastKey = "";

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        public OvlWindow()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-32000, -32000);
            Size = new Size(1, 1);
            _scale = SystemScale();
            _painter.Scale = _scale;
        }

        /// <summary>Overlay scale: system DPI only (no large-text factor). The settings preview uses it too.</summary>
        internal static float SystemScale()
        {
            try { uint d = GetDpiForSystem(); if (d >= 96 && d <= 480) return d / 96f; } catch { }
            return 1f;
        }

        // New settings: forget the grown width so the text block can shrink again.
        public void ResetLayout() { _maxW = 0; _lastKey = ""; }

        public void HideOverlay()
        {
            if (Visible) Hide();
            _lastKey = "";
        }

        /// <summary>Draws the rows inside area (the game's client area): outlined text, no panel unless a background is set.</summary>
        public void Render(List<List<OvlSeg>> rows, OvlConfig cfg, Rectangle area)
        {
            if (rows.Count == 0 || area.Width < 50 || area.Height < 50) { HideOverlay(); return; }
            using (Bitmap bmp = _painter.Draw(rows, cfg, _maxW))
            {
                int w = bmp.Width, h = bmp.Height;
                _maxW = w;
                int margin = (int)Math.Round(10 * _scale);
                int ox = cfg.Right ? area.Right - w - margin : area.Left + margin;
                int oy = area.Top + margin;
                StringBuilder key = new StringBuilder();
                foreach (List<OvlSeg> row in rows)
                {
                    foreach (OvlSeg sg in row) key.Append(sg.Text).Append('|').Append(sg.Col.ToArgb()).Append(';');
                    key.Append('\n');
                }
                key.Append(w).Append(',').Append(h).Append(',').Append(ox).Append(',').Append(oy).Append(',').Append(cfg.Opacity).Append(',').Append(cfg.FontKey);
                string k = key.ToString();
                if (k == _lastKey && Visible) return;
                _lastKey = k;
                if (!Visible) Show();

                IntPtr scr = GetDC(IntPtr.Zero);
                IntPtr mem = CreateCompatibleDC(scr);
                IntPtr hb = bmp.GetHbitmap(Color.FromArgb(0));
                IntPtr old = SelectObject(mem, hb);
                Point dst = new Point(ox, oy), src = Point.Empty;
                Size sz = new Size(w, h);
                BLEND bl = new BLEND { Op = 0, Flags = 0, SrcAlpha = 255, AlphaFormat = 1 };
                UpdateLayeredWindow(Handle, scr, ref dst, ref sz, mem, ref src, 0, ref bl, 2);
                SelectObject(mem, old); DeleteObject(hb); DeleteDC(mem); ReleaseDC(IntPtr.Zero, scr);
            }
        }

        internal static GraphicsPath RoundRect(Rectangle r, int rad)
        {
            GraphicsPath p = new GraphicsPath();
            int d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public void KeepTop()
        {
            if (Visible && IsHandleCreated)
                SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _painter.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Draws the overlay text into a bitmap: smooth black outline + crisp letters. Used in game and for the preview.</summary>
    internal sealed class OvlPainter : IDisposable
    {
        private Font _font, _small;
        private int _fontPt = -1;
        private string _fontKey = "";
        public float Scale = 1f;

        private void EnsureFont(int pt, string fontKey)
        {
            if (_font != null && _fontPt == pt && _fontKey == fontKey) return;
            if (_font != null) _font.Dispose();
            if (_small != null) _small.Dispose();
            _fontPt = pt; _fontKey = fontKey;
            FontStyle st; float k;
            FontFamily ff = OvlFonts.Family(fontKey, out st, out k);
            float px = pt * Scale * 96f / 72f * k;
            if (ff != null)
            {
                _font = new Font(ff, px, st, GraphicsUnit.Pixel);
                _small = new Font(ff, px * 0.7f, st, GraphicsUnit.Pixel);
                return;
            }
            string fam = PickFamily();
            st = fam == "Segoe UI" ? FontStyle.Bold : FontStyle.Regular;
            _font = new Font(fam, px, st, GraphicsUnit.Pixel);
            _small = new Font(fam, px * 0.7f, st, GraphicsUnit.Pixel);
        }

        // Bahnschrift (Windows 10+, clean DIN-style) or Segoe UI Semibold.
        private static string PickFamily()
        {
            foreach (string n in new[] { "Bahnschrift SemiBold", "Bahnschrift", "Segoe UI Semibold" })
            {
                try { using (FontFamily f = new FontFamily(n)) if (f.IsStyleAvailable(FontStyle.Regular)) return n; } catch { }
            }
            return "Segoe UI";
        }

        private static float Ascent(Font f)
        {
            FontFamily ff = f.FontFamily;
            return f.Size * ff.GetCellAscent(f.Style) / ff.GetEmHeight(f.Style);
        }

        private static float TextW(Graphics g, string t, Font f)
        {
            if (string.IsNullOrEmpty(t)) return 0;
            return g.MeasureString(t, f, PointF.Empty, StringFormat.GenericTypographic).Width;
        }

        private const float OutlineW = 1.0f;   // black outline outside the letters, in pixels

        /// <summary>The text block as a premultiplied bitmap, at least minW wide (so it does not jitter as numbers change).</summary>
        public Bitmap Draw(List<List<OvlSeg>> rows, OvlConfig cfg, int minW)
        {
            EnsureFont(cfg.FontPt, cfg.FontKey);
            float big = _font.Size;
            float gap = big * 0.55f, thin = big * 0.12f, lineH = big * 1.22f;
            float aBig = Ascent(_font), aSmall = Ascent(_small);
            int outlinePx = (int)Math.Ceiling(OutlineW);
            int pad = (cfg.Opacity > 0 ? (int)Math.Round(6 * Scale) : 0) + outlinePx + 1;

            // positions: label column, then value+unit groups
            List<List<float>> xs = new List<List<float>>();
            float labelCol = 0, maxRow = 0;
            using (Bitmap mb = new Bitmap(1, 1))
            using (Graphics mg = Graphics.FromImage(mb))
            {
                mg.TextRenderingHint = TextRenderingHint.AntiAlias;
                foreach (List<OvlSeg> row in rows)
                    if (row.Count > 0 && row[0].Kind == 0) labelCol = Math.Max(labelCol, TextW(mg, row[0].Text, _font));
                if (labelCol > 0) labelCol += gap;
                foreach (List<OvlSeg> row in rows)
                {
                    List<float> px = new List<float>();
                    float x = 0;
                    bool first = true;
                    foreach (OvlSeg sg in row)
                    {
                        if (sg.Kind == 0) { px.Add(0); x = labelCol; continue; }
                        if (sg.Kind == 1) { if (!first) x += gap; first = false; }
                        else x += thin;
                        px.Add(x);
                        x += TextW(mg, sg.Text, sg.Kind == 2 ? _small : _font);
                    }
                    xs.Add(px);
                    maxRow = Math.Max(maxRow, x);
                }
            }
            int w = (int)Math.Ceiling(maxRow) + pad * 2;
            w = Math.Max(minW, w);
            int h = (int)Math.Ceiling(rows.Count * lineH) + pad * 2;
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    if (cfg.Opacity > 0)
                    {
                        int r = (int)Math.Round(6 * Scale);
                        using (GraphicsPath gp = OvlWindow.RoundRect(new Rectangle(0, 0, w - 1, h - 1), r))
                        using (SolidBrush bg = new SolidBrush(Color.FromArgb((int)Math.Round(cfg.Opacity * 2.55), 0, 0, 0)))
                            g.FillPath(bg, gp);
                    }
                    // Smooth outline drawn as text shapes at 3x size (black round-joined stroke) and shrunk with high-quality
                    // filtering; then the letters on top with Windows' pixel-snapped text, so straight edges stay crisp.
                    const int SS = 3;
                    float stroke = OutlineW * SS * 2;   // the stroke is centred on the edge: half of it shows outside
                    using (Bitmap big3 = new Bitmap(w * SS, h * SS, PixelFormat.Format32bppPArgb))
                    {
                        using (Graphics g3 = Graphics.FromImage(big3))
                        using (StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone())
                        using (Pen pen = new Pen(Color.Black, stroke) { LineJoin = LineJoin.Round })
                        {
                            g3.Clear(Color.Transparent);
                            g3.SmoothingMode = SmoothingMode.AntiAlias;
                            g3.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            for (int ri = 0; ri < rows.Count; ri++)
                            {
                                float rowTop = pad + ri * lineH;
                                for (int si = 0; si < rows[ri].Count; si++)
                                {
                                    OvlSeg sg = rows[ri][si];
                                    Font f = sg.Kind == 2 ? _small : _font;
                                    float tx = (float)Math.Round(pad + xs[ri][si]);
                                    float ty = (float)Math.Round(rowTop + (sg.Kind == 2 ? aBig - aSmall : 0));
                                    using (GraphicsPath gp = new GraphicsPath())
                                    {
                                        gp.AddString(sg.Text, f.FontFamily, (int)f.Style, f.Size * SS, new PointF(tx * SS, ty * SS), sf);
                                        g3.DrawPath(pen, gp);
                                    }
                                }
                            }
                        }
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.DrawImage(big3, new Rectangle(0, 0, w, h), 0, 0, w * SS, h * SS, GraphicsUnit.Pixel);
                    }
                    g.PixelOffsetMode = PixelOffsetMode.Default;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    StringFormat sfx = StringFormat.GenericTypographic;
                    for (int ri = 0; ri < rows.Count; ri++)
                    {
                        float rowTop = pad + ri * lineH;
                        for (int si = 0; si < rows[ri].Count; si++)
                        {
                            OvlSeg sg = rows[ri][si];
                            Font f = sg.Kind == 2 ? _small : _font;
                            float tx = (float)Math.Round(pad + xs[ri][si]);
                            float ty = (float)Math.Round(rowTop + (sg.Kind == 2 ? aBig - aSmall : 0));
                            using (SolidBrush fg = new SolidBrush(sg.Col)) g.DrawString(sg.Text, f, fg, tx, ty, sfx);
                        }
                    }
                }
            }
            return bmp;
        }

        public void Dispose()
        {
            if (_font != null) _font.Dispose();
            if (_small != null) _small.Dispose();
            _font = _small = null;
        }
    }

    /// <summary>Fonts bundled in the exe (SIL Open Font License, see fonts\OFL-*.txt) plus the Windows default.</summary>
    internal static class OvlFonts
    {
        public static readonly string[] Keys = { "Default", "Orbitron", "Tomorrow" };
        public static readonly string[] Titles = { L.T("Default"), "Orbitron", "Tomorrow" };   // display only (OverlayForm); Keys stay English
        private static readonly string[] Families = { null, "Orbitron Black", "Tomorrow" };
        private static readonly string[] Files = { null, "Orbitron.ttf", "Tomorrow-Bold.ttf" };
        private static readonly float[] SizeK = { 1f, 0.9f, 1f };   // similar visual size at the same pt
        private static readonly object Lk = new object();
        private static PrivateFontCollection _pfc;
        private static readonly List<IntPtr> Mem = new List<IntPtr>();   // AddMemoryFont needs the bytes to stay put

        public static string Normalize(string key)
        {
            foreach (string k in Keys) if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) return k;
            return "Default";
        }

        /// <summary>The bundled family for a key (null = use the Windows default font).</summary>
        public static FontFamily Family(string key, out FontStyle style, out float sizeK)
        {
            style = FontStyle.Regular; sizeK = 1f;
            int i = Array.IndexOf(Keys, Normalize(key));
            if (i <= 0) return null;
            sizeK = SizeK[i];
            lock (Lk)
            {
                if (_pfc == null) Load();
                foreach (FontFamily f in _pfc.Families)
                    if (f.Name == Families[i])
                    {
                        style = f.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold;
                        return f;
                    }
            }
            return null;
        }

        private static void Load()
        {
            _pfc = new PrivateFontCollection();
            var asm = typeof(OvlFonts).Assembly;
            foreach (string file in Files)
            {
                if (file == null) continue;
                try
                {
                    using (System.IO.Stream st = asm.GetManifestResourceStream("MHelper.Fonts." + file))
                    {
                        if (st == null) continue;
                        byte[] b = new byte[st.Length];
                        int n = 0, r;
                        while (n < b.Length && (r = st.Read(b, n, b.Length - n)) > 0) n += r;
                        IntPtr p = Marshal.AllocCoTaskMem(b.Length);
                        Marshal.Copy(b, 0, p, b.Length);
                        _pfc.AddMemoryFont(p, b.Length);
                        Mem.Add(p);
                    }
                }
                catch { }
            }
        }
    }

    internal sealed class OverlayService : IDisposable
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref Point p);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }

        private readonly AppSettings _settings;
        private readonly Func<int?> _cpuTempC;
        private readonly Func<double?> _cpuPowerW;
        private OvlConfig _cfg;
        private OvlSampler _sampler;
        private OvlWindow _win;
        private System.Windows.Forms.Timer _timer;
        private OvlHotkeyWindow _hk;
        private bool _visible = true;
        private bool _running;
        private bool _disposed;
        private int _tick;
        private string _hkError = "";

        public OverlayService(AppSettings settings, Func<int?> cpuTempC, Func<double?> cpuPowerW)
        {
            _settings = settings;
            _cpuTempC = cpuTempC;
            _cpuPowerW = cpuPowerW;
        }

        /// <summary>True while the overlay is drawn (feature enabled and not toggled off with the hotkey).</summary>
        public bool IsRunning { get { return _running; } }

        /// <summary>Text of the last drawn frame (diagnostics).</summary>
        internal string LastText = "";

        /// <summary>Short problem text for the settings window ("" = fine): ETW or hotkey errors.</summary>
        public string Status
        {
            get
            {
                if (_hkError.Length > 0) return _hkError;
                if (_running && _sampler != null && !_sampler.EtwRunning) return _sampler.EtwError.Length > 0 ? L.F("FPS unavailable: {0}", _sampler.EtwError) : "";
                return "";
            }
        }

        /// <summary>Releases the hotkey while the user records a new one (ApplySettings registers it again).</summary>
        public void SuspendHotkey() { if (!_disposed) UpdateHotkey(false); }

        /// <summary>Hotkey: show/hide the overlay without changing the saved setting. No effect while the feature is disabled.</summary>
        public void Toggle()
        {
            if (_disposed || _cfg == null || !_cfg.Enabled) return;
            _visible = !_visible;
            ApplySettings();
        }

        /// <summary>Start/stop/refresh according to the settings. Call on the UI thread after load and after every settings change.</summary>
        public void ApplySettings()
        {
            if (_disposed) return;
            try
            {
                OvlConfig c = OvlConfig.Read(_settings);
                _cfg = c;
                UpdateHotkey(c.Enabled && c.Hotkey);
                // No working hotkey to bring it back -> never stay hidden.
                if (!c.Hotkey || _hkError.Length > 0) _visible = true;
                if (!c.Enabled) { _visible = true; StopRun(); return; }
                if (!_visible) { StopRun(); return; }
                bool wasRunning = _running;
                StartRun();
                _timer.Interval = c.IntervalMs;
                _win.ResetLayout();
                if (wasRunning || _running) DoTick();
            }
            catch (Exception ex) { _hkError = L.F("Overlay: {0}", ex.Message); }
        }

        private void UpdateHotkey(bool want)
        {
            if (!want)
            {
                if (_hk != null) { _hk.Dispose(); _hk = null; }
                _hkError = "";
                return;
            }
            if (_hk == null) _hk = new OvlHotkeyWindow(Toggle);
            _hkError = _hk.Register(_cfg.HotkeyMods, _cfg.HotkeyVk) ? "" : L.F("Hotkey {0} is in use by another program.", OvlConfig.HotkeyText(_cfg.HotkeyMods, _cfg.HotkeyVk));
        }

        private void StartRun()
        {
            if (_running) return;
            if (_sampler == null) _sampler = new OvlSampler();
            _sampler.Start();
            _win = new OvlWindow();
            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 1000;
            _timer.Tick += delegate { DoTick(); };
            _timer.Start();
            _tick = 0;
            _running = true;
        }

        private void StopRun()
        {
            if (_timer != null) { _timer.Stop(); _timer.Dispose(); _timer = null; }
            if (_sampler != null) _sampler.Stop();
            if (_win != null) { _win.Close(); _win.Dispose(); _win = null; }
            _running = false;
        }

        private void DoTick()
        {
            if (!_running || _win == null || _cfg == null) return;
            try
            {
                OvlConfig c = _cfg;
                OvlSnapshot s = _sampler.Sample();
                int? ct = null; double? cp = null;
                if (c.On[1] && _cpuTempC != null) { try { ct = _cpuTempC(); } catch { } }
                if (c.On[2] && _cpuPowerW != null) { try { cp = _cpuPowerW(); } catch { } }
                if (!cp.HasValue) cp = s.CpuPowerW;
                List<List<OvlSeg>> rows = Compose(c, s, ct, cp);

                // Like RivaTuner: drawn inside the game window, only while the game is in front.
                Rectangle area = Rectangle.Empty;
                if (s.GamePid != 0) area = GameArea(s.GamePid);
                if (area.IsEmpty) rows.Clear();
                StringBuilder dbg = new StringBuilder();
                foreach (List<OvlSeg> rw in rows) { foreach (OvlSeg sg in rw) dbg.Append(sg.Text).Append(' '); dbg.Append(" / "); }
                LastText = dbg.ToString();
                _win.Render(rows, c, area);
                if (++_tick % Math.Max(1, 1000 / c.IntervalMs) == 0) _win.KeepTop();
            }
            catch { }
        }

        private Rectangle GameArea(int pid)
        {
            try
            {
                IntPtr fw = GetForegroundWindow();
                if (fw == IntPtr.Zero || fw == _win.Handle || IsIconic(fw)) return Rectangle.Empty;
                uint fp;
                GetWindowThreadProcessId(fw, out fp);
                if (fp != (uint)pid) return Rectangle.Empty;
                RECT rc;
                if (!GetClientRect(fw, out rc)) return Rectangle.Empty;
                if (rc.R - rc.L < 400 || rc.B - rc.T < 300) return Rectangle.Empty;   // popups / flyouts, not a game window
                Point o = Point.Empty;
                if (!ClientToScreen(fw, ref o)) return Rectangle.Empty;
                return new Rectangle(o.X, o.Y, rc.R - rc.L, rc.B - rc.T);
            }
            catch { return Rectangle.Empty; }
        }

        private static string N0(double v) { return ((int)Math.Round(v)).ToString(CultureInfo.InvariantCulture); }

        internal static List<List<OvlSeg>> Compose(OvlConfig c, OvlSnapshot s, int? cpuTemp, double? cpuPower)
        {
            List<List<OvlSeg>> rows = new List<List<OvlSeg>>();

            List<OvlSeg> r1 = new List<OvlSeg>();
            if (c.On[0]) Item(r1, c, 0, s.CpuPercent.HasValue ? N0(s.CpuPercent.Value) : null, "%");
            if (c.On[1]) Item(r1, c, 1, cpuTemp.HasValue ? cpuTemp.Value.ToString(CultureInfo.InvariantCulture) : null, "°C");
            if (c.On[2]) Item(r1, c, 2, cpuPower.HasValue ? N0(cpuPower.Value) : null, "W");
            AddRow(rows, r1, "CPU", c.RowColor[0]);

            List<OvlSeg> r2 = new List<OvlSeg>();
            if (c.On[3]) Item(r2, c, 3, s.GpuTempC.HasValue ? s.GpuTempC.Value.ToString(CultureInfo.InvariantCulture) : null, "°C");
            if (c.On[4]) Item(r2, c, 4, s.GpuPowerW.HasValue ? N0(s.GpuPowerW.Value) : null, "W");
            if (c.On[5]) Item(r2, c, 5, s.VramGB.HasValue ? s.VramGB.Value.ToString("0.0", CultureInfo.InvariantCulture) : null, "GB");
            AddRow(rows, r2, "GPU", c.RowColor[1]);

            // Row 3: the label is the graphics API (DX12, Vulkan, OpenGL...) like RivaTuner, or "FPS".
            if (c.On[6])
            {
                List<OvlSeg> r3 = new List<OvlSeg>();
                Item(r3, c, 6, s.Fps.HasValue ? N0(s.Fps.Value) : null, "FPS");
                AddRow(rows, r3, c.ShowApi && !string.IsNullOrEmpty(s.Api) ? s.Api : "FPS", c.RowColor[2]);
            }
            return rows;
        }

        // Missing values are left out (an all-missing row disappears).
        private static void Item(List<OvlSeg> row, OvlConfig c, int item, string value, string unit)
        {
            if (value == null) return;
            row.Add(new OvlSeg(value, c.ColorOf(item), 1));
            row.Add(new OvlSeg(unit, c.ColorOf(item), 2));
        }

        private static void AddRow(List<List<OvlSeg>> rows, List<OvlSeg> row, string label, Color labelCol)
        {
            if (row.Count == 0) return;
            row.Insert(0, new OvlSeg(label, labelCol, 0));
            rows.Add(row);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { StopRun(); } catch { }
            if (_sampler != null) { _sampler.Dispose(); _sampler = null; }
            if (_hk != null) { _hk.Dispose(); _hk = null; }
        }
    }
}
