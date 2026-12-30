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
    // Two overlays share this config: in-game (prefix "Ovl.") and the floating desktop one (prefix "Desk.").
    // Settings (all in m-helper.ini via AppSettings.GetExtra/SetExtra):
    //   per overlay (<p> = Ovl. or Desk.): <p>Enabled, <p>Hotkey, <p>HotkeyMods, <p>HotkeyVk, <p>Opacity (0-80 %),
    //     <p>Interval (500|1000 ms), items on/off: <p>CpuUsage <p>CpuTemp <p>CpuPower <p>GpuTemp <p>GpuPower <p>Vram
    //     <p>RamUsed <p>RamLoad <p>GpuVolt <p>CpuClock <p>GpuClock <p>GpuUsage <p>CpuFan <p>GpuFan (+ Ovl.Fps and Ovl.FpsAvg; the desktop overlay has no FPS)
    //     <p>OrderCpu <p>OrderGpu <p>OrderFps <p>OrderRam: item names of a row, left to right (missing = default order)
    //   in-game only: Ovl.Position (TopLeft|TopRight), Ovl.ShowApi
    //   desktop only: Desk.Pinned (always on top), Desk.X / Desk.Y (screen position, physical pixels)
    //   shared look: Ovl.Font, Ovl.FontSize (9-24), Ovl.PerItemColor, colours (RRGGBB): Ovl.ColRow1..4 (CPU, GPU, FPS, RAM)
    //     and, with per-item colours, Ovl.ColCpuUsage ... Ovl.ColGpuFan
    internal sealed class OvlConfig
    {
        // Stored order (indices are part of the saved colour keys): RAM was added last, but is shown between GPU and FPS.
        public static readonly string[] ItemNames = { "CpuUsage", "CpuTemp", "CpuPower", "GpuTemp", "GpuPower", "Vram", "Fps", "RamUsed", "RamLoad", "GpuVolt", "CpuClock", "GpuClock", "FpsAvg", "GpuUsage", "CpuFan", "GpuFan" };
        public static readonly string[] ItemTitles = { L.T("CPU usage"), L.T("CPU temp"), L.T("CPU power"), L.T("GPU temp"), L.T("GPU power"), L.T("VRAM used"), "FPS", L.T("RAM used"), L.T("RAM load"), L.T("GPU voltage"), L.T("CPU clock"), L.T("GPU clock"), L.T("Average FPS"), L.T("GPU usage"), L.T("CPU fan"), L.T("GPU fan") };   // display only (OverlayForm checkboxes)
        public const int ItemCount = 16;
        public const int ItemFps = 6, ItemRamUsed = 7, ItemRamLoad = 8, ItemGpuVolt = 9, ItemCpuClock = 10, ItemGpuClock = 11, ItemFpsAvg = 12, ItemGpuUsage = 13, ItemCpuFan = 14, ItemGpuFan = 15;
        public const int RowCount = 4, RowCpu = 0, RowGpu = 1, RowFps = 2, RowRam = 3;   // ColRow1..4 follow this order
        private static readonly string[] RowKeys = { "Cpu", "Gpu", "Fps", "Ram" };
        // Items of each row, left to right, until the user drags them. Temperature, power, load: the first two line up
        // with the GPU row (asked for on #4).
        private static readonly int[][] DefaultOrder =
        {
            new[] { 1, 2, 0, ItemCpuClock, ItemCpuFan }, new[] { 3, 4, ItemGpuUsage, 5, ItemGpuClock, ItemGpuVolt, ItemGpuFan }, new[] { ItemFps, ItemFpsAvg }, new[] { ItemRamUsed, ItemRamLoad }
        };
        public int[][] Order = new int[RowCount][];

        public static string OrderKey(bool desk, int row) { return Prefix(desk) + "Order" + RowKeys[row]; }
        public static int RowLength(int row) { return DefaultOrder[row].Length; }

        public static string OrderText(int[] order)
        {
            return string.Join(",", Array.ConvertAll(order, delegate(int i) { return ItemNames[i]; }));
        }

        public static bool IsDefaultOrder(int[] order, int row) { return OrderText(order) == OrderText(DefaultOrder[row]); }

        // Saved names first; unknown, foreign or repeated ones are skipped, items missing from the text (newer version) go last.
        public static int[] ParseOrder(string text, int row)
        {
            List<int> l = new List<int>();
            foreach (string n in (text ?? "").Split(','))
            {
                int i = Array.IndexOf(ItemNames, n.Trim());
                if (i >= 0 && Array.IndexOf(DefaultOrder[row], i) >= 0 && !l.Contains(i)) l.Add(i);
            }
            foreach (int i in DefaultOrder[row]) if (!l.Contains(i)) l.Add(i);
            return l.ToArray();
        }

        public bool Desk, Enabled, Hotkey, Right, PerItem, ShowApi, Pinned;
        public int PosX = int.MinValue, PosY = int.MinValue;   // desktop overlay; MinValue = not placed yet
        public int HotkeyMods = DefaultHotkeyMods, HotkeyVk = DefaultHotkeyVk;   // Win32 MOD_* bits (Alt 1, Ctrl 2, Shift 4, Win 8) + virtual key
        public const int DefaultHotkeyMods = 7, DefaultHotkeyVk = 0x4F;          // Ctrl+Shift+Alt+O (in game)
        public const int DefaultDeskHotkeyVk = 0x44;                             // Ctrl+Shift+Alt+D (desktop)

        /// <summary>Settings key prefix of one overlay.</summary>
        public static string Prefix(bool desk) { return desk ? "Desk." : "Ovl."; }

        public OvlConfig Clone() { return (OvlConfig)MemberwiseClone(); }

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
        public Color[] RowColor = new Color[RowCount];
        public Color?[] ItemColorRaw = new Color?[ItemCount];

        public static int RowOf(int item)
        {
            for (int r = 0; r < RowCount; r++) if (Array.IndexOf(DefaultOrder[r], item) >= 0) return r;
            return RowCpu;
        }

        /// <summary>Only the in-game overlay can show it.</summary>
        public static bool GameOnly(int item) { return item == ItemFps || item == ItemFpsAvg; }

        public static Color DefaultRowColor(int row)
        {
            switch (row)
            {
                case 0: return Color.FromArgb(96, 165, 250);
                case 1: return Color.FromArgb(52, 211, 153);
                case 3: return Color.FromArgb(192, 132, 252);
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

        public static OvlConfig Read(AppSettings st) { return Read(st, false); }

        public static OvlConfig Read(AppSettings st, bool desk)
        {
            OvlConfig c = new OvlConfig();
            string p = Prefix(desk);
            c.Desk = desk;
            c.Enabled = st.GetExtraBool(p + "Enabled", false);
            c.Hotkey = st.GetExtraBool(p + "Hotkey", false);
            int defVk = desk ? DefaultDeskHotkeyVk : DefaultHotkeyVk;
            c.HotkeyVk = defVk;
            int hm = st.GetExtraInt(p + "HotkeyMods", DefaultHotkeyMods), hv = st.GetExtraInt(p + "HotkeyVk", defVk);
            if (hv > 0 && hv < 256 && (hm & ~15) == 0) { c.HotkeyMods = hm; c.HotkeyVk = hv; }
            c.Right = string.Equals(st.GetExtra("Ovl.Position", "TopLeft"), "TopRight", StringComparison.OrdinalIgnoreCase);
            c.PerItem = st.GetExtraBool("Ovl.PerItemColor", false);
            c.ShowApi = st.GetExtraBool("Ovl.ShowApi", true);
            c.FontPt = Math.Max(9, Math.Min(24, st.GetExtraInt("Ovl.FontSize", 12)));
            c.Opacity = Math.Max(0, Math.Min(80, st.GetExtraInt(p + "Opacity", desk ? 60 : 0)));
            c.FontKey = OvlFonts.Normalize(st.GetExtra("Ovl.Font", "Default"));
            c.IntervalMs = st.GetExtraInt(p + "Interval", 1000) <= 500 ? 500 : 1000;
            c.Pinned = st.GetExtraBool("Desk.Pinned", true);
            c.PosX = st.GetExtraInt("Desk.X", int.MinValue);
            c.PosY = st.GetExtraInt("Desk.Y", int.MinValue);
            for (int i = 0; i < ItemCount; i++)
            {
                // RAM is new: on by default on the desktop, off in game (no surprise line for existing overlay users).
                // GPU voltage, the clocks, the average and GPU usage: opt-in on both, so nobody's lines grow by themselves.
                bool def = i >= ItemGpuVolt ? false : i == ItemRamUsed || i == ItemRamLoad ? desk : true;
                c.On[i] = st.GetExtraBool(p + ItemNames[i], def);
                c.ItemColorRaw[i] = ParseHex(st.GetExtra("Ovl.Col" + ItemNames[i]));
            }
            if (desk) c.On[ItemFps] = c.On[ItemFpsAvg] = false;
            for (int r = 0; r < RowCount; r++)
            {
                Color? col = ParseHex(st.GetExtra("Ovl.ColRow" + (r + 1)));
                c.RowColor[r] = col.HasValue ? col.Value : DefaultRowColor(r);
                c.Order[r] = ParseOrder(st.GetExtra(OrderKey(desk, r)), r);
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

                IntPtr scr = GetDC(IntPtr.Zero), mem = IntPtr.Zero, hb = IntPtr.Zero, old = IntPtr.Zero;
                try
                {
                    mem = CreateCompatibleDC(scr);
                    hb = bmp.GetHbitmap(Color.FromArgb(0));
                    old = SelectObject(mem, hb);
                    Point dst = new Point(ox, oy), src = Point.Empty;
                    Size sz = new Size(w, h);
                    BLEND bl = new BLEND { Op = 0, Flags = 0, SrcAlpha = 255, AlphaFormat = 1 };
                    UpdateLayeredWindow(Handle, scr, ref dst, ref sz, mem, ref src, 0, ref bl, 2);
                }
                finally
                {
                    if (old != IntPtr.Zero) SelectObject(mem, old);
                    if (hb != IntPtr.Zero) DeleteObject(hb);
                    if (mem != IntPtr.Zero) DeleteDC(mem);
                    ReleaseDC(IntPtr.Zero, scr);
                }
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

    // The floating desktop overlay: layered (per-pixel alpha), never takes focus, dragged with the left mouse button
    // anywhere on its panel, pin glyph top-right toggles "always on top", right-click opens a small menu.
    // Dragging is done by hand (mouse capture + SetWindowPos): a WS_EX_NOACTIVATE window moved through HTCAPTION
    // does not follow the mouse live on every Windows build.
    internal sealed class DeskOvlWindow : Form
    {
        private const int WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1), HWND_NOTOPMOST = new IntPtr(-2), HWND_TOP = IntPtr.Zero;
        private const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10;
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
        [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr h, IntPtr hdcDst, ref Point pDst, ref Size sz, IntPtr hdcSrc, ref Point pSrc, int key, ref BLEND b, int flags);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [StructLayout(LayoutKind.Sequential)] private struct BLEND { public byte Op, Flags, SrcAlpha, AlphaFormat; }

        private readonly OvlPainter _painter = new OvlPainter();
        private readonly float _scale;
        private int _maxW;
        private string _lastKey = "";
        private bool _pinned = true;
        private bool _placed;
        private Point _wantPos = new Point(int.MinValue, int.MinValue);
        private Point _pos;
        private Size _size;
        private Rectangle _pinRect;          // client coordinates
        private bool _dragging, _moved, _pinDown;
        private Point _dragStart, _dragOrigin;
        private Font _iconFont;
        private string _pinOn = "", _pinOff = "";

        public Action PinClicked;
        public Action<Point> Moved;           // new top-left after a drag (screen pixels)
        public Action<Point> MenuRequested;   // screen point of the right-click

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        public DeskOvlWindow()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-32000, -32000);
            Size = new Size(1, 1);
            _scale = OvlWindow.SystemScale();
            _painter.Scale = _scale;
            Cursor = Cursors.SizeAll;
            // Pin glyphs: Segoe Fluent Icons (Windows 11) or Segoe MDL2 Assets (Windows 10): Pin E718, Pinned E840.
            foreach (string fam in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
            {
                try
                {
                    using (FontFamily ff = new FontFamily(fam))
                        if (ff.IsStyleAvailable(FontStyle.Regular))
                        {
                            _iconFont = new Font(fam, 11f * _scale * 96f / 72f, FontStyle.Regular, GraphicsUnit.Pixel);
                            _pinOn = ""; _pinOff = "";
                            break;
                        }
                }
                catch { }
            }
        }

        /// <summary>Saved position (MinValue = top-right of the main screen). Used at the first draw and after Reset.</summary>
        public void SetWantedPosition(int x, int y)
        {
            _wantPos = new Point(x, y);
            _placed = false;
            _lastKey = "";
        }

        public void ResetLayout() { _maxW = 0; _lastKey = ""; }

        public bool Pinned
        {
            get { return _pinned; }
            set
            {
                if (_pinned == value) return;
                _pinned = value;
                _lastKey = "";
                ApplyZOrder(!value);
            }
        }

        /// <summary>Puts the window at the top of its z-band (pinned: above all normal windows) without activating it.</summary>
        public void ApplyZOrder(bool raise)
        {
            if (!IsHandleCreated || !Visible) return;
            const uint f = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE;
            if (_pinned) { SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, f); return; }
            // HWND_TOP alone keeps a topmost window topmost: drop the flag first, then raise among normal windows.
            SetWindowPos(Handle, HWND_NOTOPMOST, 0, 0, 0, 0, f);
            if (raise) SetWindowPos(Handle, HWND_TOP, 0, 0, 0, 0, f);
        }

        public void KeepTop() { if (_pinned) ApplyZOrder(false); }

        public void HideOverlay()
        {
            if (Visible) Hide();
            _lastKey = "";
            _dragging = false;
            _pinDown = false;
            if (Capture) Capture = false;
        }

        public void Render(List<List<OvlSeg>> rows, OvlConfig cfg)
        {
            if (rows.Count == 0) { HideOverlay(); return; }
            if (_dragging) return;   // a redraw would fight the mouse
            OvlConfig textCfg = cfg.Clone();
            textCfg.Opacity = 0;      // the panel is drawn here (always hit-testable, room for the pin)
            using (Bitmap text = _painter.Draw(rows, textCfg, _maxW))
            {
                _maxW = text.Width;
                int pad = (int)Math.Round(6 * _scale), pinSz = (int)Math.Round(18 * _scale), gap = (int)Math.Round(4 * _scale);
                int w = pad + text.Width + gap + pinSz + pad / 2;
                int h = Math.Max(text.Height, pinSz) + pad * 2;
                bool justPlaced = !_placed;
                if (!_placed)
                {
                    _pos = Place(new Size(w, h));
                    _placed = true;
                }
                else _pos = Clamp(_pos, new Size(w, h), Screen.FromRectangle(new Rectangle(_pos, new Size(w, h))).WorkingArea);   // grew wider at an edge
                StringBuilder key = new StringBuilder();
                foreach (List<OvlSeg> row in rows)
                {
                    foreach (OvlSeg sg in row) key.Append(sg.Text).Append('|').Append(sg.Col.ToArgb()).Append(';');
                    key.Append('\n');
                }
                key.Append(w).Append(',').Append(h).Append(',').Append(cfg.Opacity).Append(',').Append(cfg.FontKey).Append(',').Append(_pinned).Append(',').Append(_pos.X).Append(',').Append(_pos.Y);
                string k = key.ToString();
                if (k == _lastKey && Visible) return;
                _lastKey = k;

                using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Transparent);
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        // At least alpha 3: a layered window lets clicks through fully transparent pixels.
                        int alpha = Math.Max(3, (int)Math.Round(cfg.Opacity * 2.55));
                        int rad = (int)Math.Round(7 * _scale);
                        using (GraphicsPath gp = OvlWindow.RoundRect(new Rectangle(0, 0, w - 1, h - 1), rad))
                        using (SolidBrush bg = new SolidBrush(Color.FromArgb(alpha, 12, 14, 18)))
                            g.FillPath(bg, gp);
                        g.DrawImage(text, pad, (h - text.Height) / 2, text.Width, text.Height);
                        _pinRect = new Rectangle(w - pad / 2 - pinSz, pad / 2, pinSz, pinSz);
                        DrawPin(g, _pinRect);
                    }
                    if (!Visible) { Show(); ApplyZOrder(true); }
                    else if (justPlaced) ApplyZOrder(true);
                    _size = new Size(w, h);

                    IntPtr scr = GetDC(IntPtr.Zero), mem = IntPtr.Zero, hb = IntPtr.Zero, old = IntPtr.Zero;
                    try
                    {
                        mem = CreateCompatibleDC(scr);
                        hb = bmp.GetHbitmap(Color.FromArgb(0));
                        old = SelectObject(mem, hb);
                        Point dst = _pos, src = Point.Empty;
                        Size sz = _size;
                        BLEND bl = new BLEND { Op = 0, Flags = 0, SrcAlpha = 255, AlphaFormat = 1 };
                        UpdateLayeredWindow(Handle, scr, ref dst, ref sz, mem, ref src, 0, ref bl, 2);
                    }
                    finally
                    {
                        if (old != IntPtr.Zero) SelectObject(mem, old);
                        if (hb != IntPtr.Zero) DeleteObject(hb);
                        if (mem != IntPtr.Zero) DeleteDC(mem);
                        ReleaseDC(IntPtr.Zero, scr);
                    }
                }
            }
        }

        private void DrawPin(Graphics g, Rectangle r)
        {
            Color col = _pinned ? Color.FromArgb(96, 165, 250) : Color.FromArgb(150, 156, 168);
            if (_iconFont != null)
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                using (SolidBrush b = new SolidBrush(col))
                    g.DrawString(_pinned ? _pinOn : _pinOff, _iconFont, b, r, sf);
                return;
            }
            // No icon font: a small round head with a needle.
            using (Pen p = new Pen(col, Math.Max(1f, 1.5f * _scale)))
            using (SolidBrush b = new SolidBrush(col))
            {
                int d = r.Width / 2;
                Rectangle head = new Rectangle(r.X + (r.Width - d) / 2, r.Y + r.Height / 8, d, d);
                if (_pinned) g.FillEllipse(b, head); else g.DrawEllipse(p, head);
                g.DrawLine(p, r.X + r.Width / 2, head.Bottom, r.X + r.Width / 2, r.Bottom - r.Height / 8);
            }
        }

        // Saved spot, pulled fully onto the screen it overlaps most (dragged half off the edge, or a resolution change);
        // no overlap with any screen now (monitor unplugged) -> top-right of the main screen's work area.
        private Point Place(Size s)
        {
            if (_wantPos.X != int.MinValue && _wantPos.Y != int.MinValue)
            {
                Rectangle want = new Rectangle(_wantPos, s);
                Rectangle best = Rectangle.Empty;
                int bestArea = 0;
                foreach (Screen sc in Screen.AllScreens)
                {
                    Rectangle hit = Rectangle.Intersect(sc.WorkingArea, want);
                    int a = hit.Width * hit.Height;
                    if (a > bestArea) { bestArea = a; best = sc.WorkingArea; }
                }
                if (bestArea > 0) return Clamp(_wantPos, s, best);
            }
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int m = (int)Math.Round(16 * _scale);
            return new Point(wa.Right - s.Width - m, wa.Top + m);
        }

        [DllImport("user32.dll")] private static extern bool EnableWindow(IntPtr h, bool enable);

        private static Point Clamp(Point p, Size s, Rectangle area)
        {
            return new Point(Math.Max(area.Left, Math.Min(p.X, area.Right - s.Width)),
                             Math.Max(area.Top, Math.Min(p.Y, area.Bottom - s.Height)));
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; }   // WM_MOUSEACTIVATE -> MA_NOACTIVATE
            base.WndProc(ref m);
            // M-Helper's sub-windows are modal (ShowDialog), which disables every other window of the UI thread:
            // keep the panel usable (drag, pin, menu) while one is open.
            if (m.Msg == 0x0A && m.WParam == IntPtr.Zero && IsHandleCreated) EnableWindow(Handle, true);   // WM_ENABLE(false)
        }

        /// <summary>False while an M-Helper window is open modally: the panel then only moves. Pin and menu would save
        /// settings behind that window, which would then show stale values.</summary>
        private static bool SettingsAllowed
        {
            get
            {
                foreach (Form f in Application.OpenForms)
                    if (f.Visible && f.Modal) return false;
                return true;
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _pinDown = false;
            if (_pinRect.Contains(e.Location)) { _pinDown = true; return; }
            _dragging = true; _moved = false;
            _dragStart = Cursor.Position;
            _dragOrigin = _pos;
            Capture = true;
            if (!_pinned) ApplyZOrder(true);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging && (Control.MouseButtons & MouseButtons.Left) == 0)
            {
                // The button was released where we didn't see it (capture lost): end the drag here.
                _dragging = false;
                if (Capture) Capture = false;
                if (_moved) { _wantPos = _pos; if (Moved != null) Moved(_pos); }
            }
            if (_dragging)
            {
                Point c = Cursor.Position;
                int dx = c.X - _dragStart.X, dy = c.Y - _dragStart.Y;
                if (!_moved && Math.Abs(dx) + Math.Abs(dy) < 3) return;
                _moved = true;
                // Stops at the edges of the screen under the mouse (work area: not under the taskbar).
                _pos = Clamp(new Point(_dragOrigin.X + dx, _dragOrigin.Y + dy), _size, Screen.FromPoint(c).WorkingArea);
                SetWindowPos(Handle, IntPtr.Zero, _pos.X, _pos.Y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                return;
            }
            Cursor want = _pinRect.Contains(e.Location) ? Cursors.Hand : Cursors.SizeAll;
            if (Cursor != want) Cursor = want;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right)
            {
                if (MenuRequested != null && SettingsAllowed) MenuRequested(Cursor.Position);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if (_pinDown)
            {
                _pinDown = false;
                if (_pinRect.Contains(e.Location) && PinClicked != null && SettingsAllowed) PinClicked();
                return;
            }
            if (!_dragging) return;
            _dragging = false;
            Capture = false;
            if (_moved)
            {
                _wantPos = _pos;
                if (Moved != null) Moved(_pos);
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) _pinDown = false;
            if (_dragging && !Capture) { _dragging = false; if (_moved && Moved != null) { _wantPos = _pos; Moved(_pos); } }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _painter.Dispose();
                if (_iconFont != null) { _iconFont.Dispose(); _iconFont = null; }
            }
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

    // One sampler and one timer drive both overlays: the in-game one (drawn inside the game window) and the floating
    // desktop one. The desktop overlay steps aside while the in-game overlay is drawing.
    internal sealed class OverlayService : IDisposable
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref Point p);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }

        internal delegate bool FanRpmReader(out int? cpuRpm, out int? gpuRpm);

        private readonly AppSettings _settings;
        private readonly Func<int?> _cpuTempC;
        private readonly Func<double?> _cpuPowerW;
        private readonly FanRpmReader _fanRpms;
        private OvlConfig _cfg, _dcfg;
        private OvlSampler _sampler;
        private OvlWindow _win;
        private DeskOvlWindow _desk;
        private ContextMenuStrip _deskMenu;
        private System.Windows.Forms.Timer _timer;
        private OvlHotkeyWindow _hk, _dhk;
        private bool _visible = true, _dvisible = true;
        private bool _running;
        private bool _disposed;
        private int _tick;
        private string _hkError = "", _dhkError = "";
        private string _applyError = "";   // ApplySettings failed (shown on both tabs)

        /// <summary>Opens the overlay settings on the desktop tab (set by MainForm; used by the desktop overlay's menu).</summary>
        public Action OpenDeskSettings;

        public OverlayService(AppSettings settings, Func<int?> cpuTempC, Func<double?> cpuPowerW, FanRpmReader fanRpms = null)
        {
            _settings = settings;
            _cpuTempC = cpuTempC;
            _cpuPowerW = cpuPowerW;
            _fanRpms = fanRpms;
        }

        /// <summary>True while an overlay is running (enabled and not toggled off with its hotkey).</summary>
        public bool IsRunning { get { return _running; } }

        /// <summary>Text of the last drawn frame (diagnostics).</summary>
        internal string LastText = "";

        /// <summary>Short problem text for the settings window ("" = fine): ETW or hotkey errors of one overlay.</summary>
        public string StatusOf(bool desk)
        {
            if (_applyError.Length > 0) return _applyError;
            if (desk) return _dhkError;
            if (_hkError.Length > 0) return _hkError;
            if (_win != null && _sampler != null && !_sampler.EtwRunning) return _sampler.EtwError.Length > 0 ? L.F("FPS unavailable: {0}", _sampler.EtwError) : "";
            return "";
        }

        public string Status { get { return StatusOf(false); } }

        /// <summary>Releases both hotkeys while the user records a new one (ApplySettings registers them again).</summary>
        public void SuspendHotkey()
        {
            if (_disposed) return;
            if (_hk != null) { _hk.Dispose(); _hk = null; }
            if (_dhk != null) { _dhk.Dispose(); _dhk = null; }
            _hkError = _dhkError = "";
        }

        /// <summary>In-game hotkey: show/hide that overlay without changing the saved setting.</summary>
        public void Toggle()
        {
            if (_disposed || _cfg == null || !_cfg.Enabled) return;
            _visible = !_visible;
            ApplySettings();
        }

        /// <summary>Desktop hotkey: show/hide the desktop overlay without changing the saved setting.</summary>
        public void ToggleDesk()
        {
            if (_disposed || _dcfg == null || !_dcfg.Enabled) return;
            _dvisible = !_dvisible;
            ApplySettings();
            if (_dvisible && _desk != null) _desk.ApplyZOrder(true);
        }

        /// <summary>Start/stop/refresh according to the settings. Call on the UI thread after load and after every settings change.</summary>
        public void ApplySettings()
        {
            if (_disposed) return;
            _applyError = "";
            try
            {
                OvlConfig c = OvlConfig.Read(_settings, false), d = OvlConfig.Read(_settings, true);
                _cfg = c; _dcfg = d;
                UpdateHotkeys();
                // No working hotkey to bring it back -> never stay hidden.
                if (!c.Enabled || !c.Hotkey || _hkError.Length > 0) _visible = true;
                if (!d.Enabled || !d.Hotkey || _dhkError.Length > 0) _dvisible = true;
                bool gameOn = c.Enabled && _visible, deskOn = d.Enabled && _dvisible;
                if (!gameOn && !deskOn) { StopRun(); return; }
                StartRun();
                _sampler.SetWantFps(gameOn);
                if (gameOn && _win == null) _win = new OvlWindow();
                if (!gameOn && _win != null) { _win.Close(); _win.Dispose(); _win = null; }
                if (deskOn && _desk == null) CreateDesk(d);
                if (!deskOn && _desk != null) DisposeDesk();
                if (_desk != null) _desk.Pinned = d.Pinned;
                _timer.Interval = Math.Min(gameOn ? c.IntervalMs : 1000, deskOn ? d.IntervalMs : 1000);
                if (_win != null) _win.ResetLayout();
                if (_desk != null) _desk.ResetLayout();
                DoTick();
            }
            catch (Exception ex) { _applyError = L.F("Overlay: {0}", ex.Message); }
        }

        /// <summary>Puts the desktop overlay back at the top-right corner (forgets the saved spot).</summary>
        public void ResetDeskPosition()
        {
            _settings.SetExtra("Desk.X", (string)null);
            _settings.SetExtra("Desk.Y", (string)null);
            string err; _settings.Save(out err);
            if (_desk != null) { _desk.SetWantedPosition(int.MinValue, int.MinValue); DoTick(); }
        }

        private void UpdateHotkeys()
        {
            bool want = _cfg.Enabled && _cfg.Hotkey, dwant = _dcfg.Enabled && _dcfg.Hotkey;
            bool same = want && dwant && _cfg.HotkeyMods == _dcfg.HotkeyMods && _cfg.HotkeyVk == _dcfg.HotkeyVk;
            if (!want) { if (_hk != null) { _hk.Dispose(); _hk = null; } _hkError = ""; }
            else
            {
                if (_hk == null) _hk = new OvlHotkeyWindow(Toggle);
                _hkError = _hk.Register(_cfg.HotkeyMods, _cfg.HotkeyVk) ? "" : L.F("Hotkey {0} is in use by another program.", OvlConfig.HotkeyText(_cfg.HotkeyMods, _cfg.HotkeyVk));
            }
            if (!dwant || same)
            {
                if (_dhk != null) { _dhk.Dispose(); _dhk = null; }
                _dhkError = same ? L.F("Hotkey {0} is already used by the in-game overlay.", OvlConfig.HotkeyText(_dcfg.HotkeyMods, _dcfg.HotkeyVk)) : "";
            }
            else
            {
                if (_dhk == null) _dhk = new OvlHotkeyWindow(ToggleDesk);
                _dhkError = _dhk.Register(_dcfg.HotkeyMods, _dcfg.HotkeyVk) ? "" : L.F("Hotkey {0} is in use by another program.", OvlConfig.HotkeyText(_dcfg.HotkeyMods, _dcfg.HotkeyVk));
            }
        }

        private void CreateDesk(OvlConfig d)
        {
            _desk = new DeskOvlWindow();
            _desk.SetWantedPosition(d.PosX, d.PosY);
            _desk.Pinned = d.Pinned;
            _desk.PinClicked = delegate { SetPinned(!(_dcfg != null && _dcfg.Pinned)); };
            _desk.Moved = delegate (Point p)
            {
                _settings.SetExtra("Desk.X", p.X);
                _settings.SetExtra("Desk.Y", p.Y);
                string err; _settings.Save(out err);
            };
            _desk.MenuRequested = ShowDeskMenu;
        }

        // The menu is kept until the next right-click / Dispose: its own click handler may get here.
        private void DisposeDesk()
        {
            if (_deskMenu != null) _deskMenu.Close();
            if (_desk != null) { _desk.Close(); _desk.Dispose(); _desk = null; }
        }

        private void SetPinned(bool pinned)
        {
            _settings.SetExtra("Desk.Pinned", pinned);
            string err; _settings.Save(out err);
            ApplySettings();
        }

        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);

        private void ShowDeskMenu(Point at)
        {
            if (_desk == null || _dcfg == null) return;
            if (_deskMenu != null) { _deskMenu.Dispose(); _deskMenu = null; }
            ModernDarkMenuStrip m = new ModernDarkMenuStrip();
            bool pinned = _dcfg.Pinned;
            m.Items.Add(new ToolStripMenuItem(pinned ? L.T("Unpin (stop keeping on top)") : L.T("Pin (keep on top of other windows)"), null, delegate { SetPinned(!pinned); }));
            if (OpenDeskSettings != null)
                m.Items.Add(new ToolStripMenuItem(L.T("Overlay settings..."), null, delegate { if (OpenDeskSettings != null) OpenDeskSettings(); }));
            if (_dcfg.Hotkey && _dhkError.Length == 0)
                m.Items.Add(new ToolStripMenuItem(L.F("Hide ({0} shows it again)", OvlConfig.HotkeyText(_dcfg.HotkeyMods, _dcfg.HotkeyVk)), null, delegate { ToggleDesk(); }));
            m.Items.Add(new ToolStripMenuItem(L.T("Turn off the desktop overlay"), null, delegate
            {
                _settings.SetExtra("Desk.Enabled", false);
                string err; _settings.Save(out err);
                ApplySettings();
            }));
            _deskMenu = m;
            // The panel never activates: without a foreground window of ours the menu would not close on a click elsewhere
            // (same trick as tray menus).
            try { SetForegroundWindow(_desk.Handle); } catch { }
            m.Show(at);
        }

        private void StartRun()
        {
            if (_running) return;
            if (_sampler == null) _sampler = new OvlSampler();
            _sampler.SetWantFps(_cfg != null && _cfg.Enabled && _visible);
            _sampler.Start();
            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 1000;
            _timer.Tick += delegate { DoTick(); };
            _timer.Start();
            _tick = 0;
            _runId++;
            _running = true;
        }

        private void StopRun()
        {
            if (_timer != null) { _timer.Stop(); _timer.Dispose(); _timer = null; }
            if (_sampler != null) _sampler.Stop();
            if (_win != null) { _win.Close(); _win.Dispose(); _win = null; }
            DisposeDesk();
            _running = false;
        }

        // GPU row items that come from the NVIDIA driver (GPU fan RPM comes from the EC and must not wake a sleeping dGPU).
        private static bool AnyNvGpuItem(OvlConfig c) { foreach (int i in c.Order[OvlConfig.RowGpu]) if (i != OvlConfig.ItemGpuFan && c.On[i]) return true; return false; }

        private sealed class Reading { public OvlSnapshot S; public int? CpuTemp; public double? CpuPower; public int? CpuFanRpm; public int? GpuFanRpm; }

        private volatile bool _reading;   // a reading is under way on a background thread
        private bool _tickAgain;          // asked for meanwhile (settings changed)
        private int _runId;               // a reading of an earlier run is thrown away

        // Reads in the background and draws on the UI thread: a slow sensor must not make M-Helper's windows stutter.
        private void DoTick()
        {
            if (!_running || _cfg == null || _dcfg == null) return;
            if (_reading) { _tickAgain = true; return; }
            try
            {
                OvlConfig c = _cfg, d = _dcfg;
                bool gameOn = _win != null, deskOn = _desk != null;
                _sampler.DeskGpu = deskOn && AnyNvGpuItem(d);
                _sampler.GameGpu = gameOn && AnyNvGpuItem(c);
                _sampler.WantCpuMhz = (gameOn && c.On[OvlConfig.ItemCpuClock]) || (deskOn && d.On[OvlConfig.ItemCpuClock]);
                _sampler.WantGpuVolt = (gameOn && c.On[OvlConfig.ItemGpuVolt]) || (deskOn && d.On[OvlConfig.ItemGpuVolt]);
                bool wantTemp = (gameOn && c.On[1]) || (deskOn && d.On[1]), wantPower = (gameOn && c.On[2]) || (deskOn && d.On[2]);
                bool wantFans = (gameOn && (c.On[OvlConfig.ItemCpuFan] || c.On[OvlConfig.ItemGpuFan]))
                             || (deskOn && (d.On[OvlConfig.ItemCpuFan] || d.On[OvlConfig.ItemGpuFan]));
                OvlSampler sampler = _sampler;
                System.Threading.SynchronizationContext ui = System.Threading.SynchronizationContext.Current;
                if (ui == null) { Draw(Read(sampler, wantTemp, wantPower, wantFans)); return; }

                int run = _runId;
                _tickAgain = false;
                _reading = true;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    Reading r = null;
                    try { r = Read(sampler, wantTemp, wantPower, wantFans); } catch { }
                    try
                    {
                        ui.Post(delegate
                        {
                            _reading = false;
                            if (_disposed || !_running) return;
                            if (r != null && run == _runId) Draw(r);
                            if (_tickAgain) DoTick();
                        }, null);
                    }
                    catch { _reading = false; }
                });
            }
            catch { }
        }

        private Reading Read(OvlSampler sampler, bool wantTemp, bool wantPower, bool wantFans)
        {
            var r = new Reading { S = sampler.Sample() };
            if (_cpuTempC != null && wantTemp) { try { r.CpuTemp = _cpuTempC(); } catch { } }
            if (_cpuPowerW != null && wantPower) { try { r.CpuPower = _cpuPowerW(); } catch { } }
            if (!r.CpuPower.HasValue) r.CpuPower = r.S.CpuPowerW;
            if (_fanRpms != null && wantFans)
            {
                try
                {
                    int? cf, gf;
                    if (_fanRpms(out cf, out gf)) { r.CpuFanRpm = cf; r.GpuFanRpm = gf; }
                }
                catch { }
            }
            return r;
        }

        private void Draw(Reading reading)
        {
            try
            {
                OvlConfig c = _cfg, d = _dcfg;
                bool gameOn = _win != null, deskOn = _desk != null;
                OvlSnapshot s = reading.S;
                int? ct = reading.CpuTemp;
                double? cp = reading.CpuPower;
                int? cf = reading.CpuFanRpm;
                int? gf = reading.GpuFanRpm;

                bool gameDrawn = false;
                if (gameOn)
                {
                    List<List<OvlSeg>> rows = Compose(c, s, ct, cp, cf, gf);
                    // Like RivaTuner: drawn inside the game window, only while the game is in front.
                    Rectangle area = Rectangle.Empty;
                    if (s.GamePid != 0) area = GameArea(s.GamePid);
                    if (area.IsEmpty) rows.Clear();
                    gameDrawn = rows.Count > 0;
                    LastText = Describe(rows);
                    _win.Render(rows, c, area);
                }
                if (deskOn)
                {
                    if (gameDrawn)
                    {
                        if (_deskMenu != null && _deskMenu.Visible) _deskMenu.Close();   // else it stays open with no panel
                        _desk.HideOverlay();
                    }
                    else
                    {
                        List<List<OvlSeg>> rows = Compose(d, s, ct, cp, cf, gf);
                        if (!gameOn) LastText = Describe(rows);
                        _desk.Render(rows, d);
                    }
                }
                if (++_tick % Math.Max(1, 1000 / _timer.Interval) == 0)
                {
                    if (_win != null) _win.KeepTop();
                    if (_desk != null) _desk.KeepTop();
                }
            }
            catch { }
        }

        private static string Describe(List<List<OvlSeg>> rows)
        {
            StringBuilder dbg = new StringBuilder();
            foreach (List<OvlSeg> rw in rows) { foreach (OvlSeg sg in rw) dbg.Append(sg.Text).Append(' '); dbg.Append(" / "); }
            return dbg.ToString();
        }

        private Rectangle GameArea(int pid)
        {
            try
            {
                IntPtr fw = GetForegroundWindow();
                if (fw == IntPtr.Zero || (_win != null && fw == _win.Handle) || IsIconic(fw)) return Rectangle.Empty;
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

        private static string Int(int? v) { return v.HasValue ? v.Value.ToString(CultureInfo.InvariantCulture) : null; }
        private static string Round(double? v) { return v.HasValue ? N0(v.Value) : null; }
        private static string Tenth(double? v) { return v.HasValue ? v.Value.ToString("0.0", CultureInfo.InvariantCulture) : null; }

        // Shown order: CPU, GPU, RAM, FPS (RAM is stored after FPS, see OvlConfig); inside a row, the user's order.
        internal static List<List<OvlSeg>> Compose(OvlConfig c, OvlSnapshot s, int? cpuTemp, double? cpuPower, int? cpuFanRpm = null, int? gpuFanRpm = null)
        {
            List<List<OvlSeg>> rows = new List<List<OvlSeg>>();
            foreach (int row in new[] { OvlConfig.RowCpu, OvlConfig.RowGpu, OvlConfig.RowRam, OvlConfig.RowFps })
            {
                if (row == OvlConfig.RowFps && c.Desk) continue;   // FPS is in game only
                List<OvlSeg> r = new List<OvlSeg>();
                foreach (int i in c.Order[row])
                {
                    if (!c.On[i]) continue;
                    switch (i)
                    {
                        case 0: Item(r, c, i, Round(s.CpuPercent), "%"); break;
                        case 1: Item(r, c, i, Int(cpuTemp), "°C"); break;
                        case 2: Item(r, c, i, Round(cpuPower), "W"); break;
                        case 3: Item(r, c, i, Int(s.GpuTempC), "°C"); break;
                        case 4: Item(r, c, i, Round(s.GpuPowerW), "W"); break;
                        case 5: Item(r, c, i, Tenth(s.VramGB), "GB"); break;
                        case OvlConfig.ItemGpuVolt: Item(r, c, i, Int(s.GpuVoltMv), "mV"); break;
                        case OvlConfig.ItemCpuClock: Item(r, c, i, Int(s.CpuMhz), "MHz"); break;
                        case OvlConfig.ItemGpuClock: Item(r, c, i, Int(s.GpuMhz), "MHz"); break;
                        case OvlConfig.ItemFpsAvg: Item(r, c, i, Round(s.FpsAvg), "avg"); break;
                        case OvlConfig.ItemGpuUsage: Item(r, c, i, Int(s.GpuUsage), "%"); break;
                        case OvlConfig.ItemCpuFan: Item(r, c, i, Int(cpuFanRpm), "RPM"); break;
                        case OvlConfig.ItemGpuFan: Item(r, c, i, Int(gpuFanRpm), "RPM"); break;
                        case OvlConfig.ItemRamUsed: Item(r, c, i, Tenth(s.RamUsedGB), "GB"); break;
                        case OvlConfig.ItemRamLoad: Item(r, c, i, Round(s.RamPercent), "%"); break;
                        case OvlConfig.ItemFps: Item(r, c, i, Round(s.Fps), "FPS"); break;
                    }
                }
                string label = "CPU";
                if (row == OvlConfig.RowGpu)
                {
                    label = "GPU";
                    // Desktop: a sleeping dGPU is not woken to be read.
                    if (c.Desk && r.Count == 0 && s.GpuAsleep && AnyNvGpuItem(c)) r.Add(new OvlSeg(L.T("asleep"), Color.FromArgb(160, 166, 178), 1));
                }
                else if (row == OvlConfig.RowRam) label = "RAM";
                // The FPS label is the graphics API (DX12, Vulkan, OpenGL...) like RivaTuner, or "FPS".
                else if (row == OvlConfig.RowFps) label = c.ShowApi && !string.IsNullOrEmpty(s.Api) ? s.Api : "FPS";
                AddRow(rows, r, label, c.RowColor[row]);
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
            if (_dhk != null) { _dhk.Dispose(); _dhk = null; }
            if (_deskMenu != null) { _deskMenu.Dispose(); _deskMenu = null; }
        }
    }
}
