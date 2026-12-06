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
        public static readonly string[] ItemTitles = { "CPU usage", "CPU temp", "CPU power", "GPU temp", "GPU power", "VRAM used", "FPS" };
        public const int ItemCount = 7;

        public bool Enabled, Hotkey, Right, PerItem, ShowApi;
        public int FontPt = 12, Opacity = 50, IntervalMs = 1000;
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

        public Color ColorOf(int item)
        {
            if (PerItem && ItemColorRaw[item].HasValue) return ItemColorRaw[item].Value;
            return RowColor[RowOf(item)];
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
            c.Right = string.Equals(st.GetExtra("Ovl.Position", "TopLeft"), "TopRight", StringComparison.OrdinalIgnoreCase);
            c.PerItem = st.GetExtraBool("Ovl.PerItemColor", false);
            c.ShowApi = st.GetExtraBool("Ovl.ShowApi", true);
            c.FontPt = Math.Max(9, Math.Min(24, st.GetExtraInt("Ovl.FontSize", 12)));
            c.Opacity = Math.Max(0, Math.Min(80, st.GetExtraInt("Ovl.Opacity", 50)));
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

    internal struct OvlSeg
    {
        public string Text;
        public Color Col;
        public OvlSeg(string t, Color c) { Text = t; Col = c; }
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

        // Ctrl+Shift+Alt+O
        public bool Register()
        {
            if (_registered) return true;
            _registered = RegisterHotKey(Handle, Id, 0x2 | 0x4 | 0x1 | 0x4000, 0x4F);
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

        private Font _font;
        private int _fontPt = -1;
        private float _cw;
        private int _lineH;
        private float _scale = 1f;
        private int _cols;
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
            try { uint d = GetDpiForSystem(); if (d >= 96 && d <= 480) _scale = d / 96f; } catch { }
        }

        // New settings: forget the grown width so the box can shrink again.
        public void ResetLayout() { _cols = 0; _lastKey = ""; }

        private void EnsureFont(int pt)
        {
            if (_font != null && _fontPt == pt) return;
            if (_font != null) _font.Dispose();
            _fontPt = pt;
            _font = new Font("Consolas", pt * _scale * 96f / 72f, FontStyle.Bold, GraphicsUnit.Pixel);
            using (Bitmap b = new Bitmap(1, 1))
            using (Graphics g = Graphics.FromImage(b))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                _cw = g.MeasureString("WWWWWWWWWW", _font, 0, StringFormat.GenericTypographic).Width / 10f;
            }
            _lineH = _font.Height;
            _cols = 0; _lastKey = "";
        }

        public void Render(List<List<OvlSeg>> rows, OvlConfig cfg, Rectangle screen)
        {
            if (rows.Count == 0)
            {
                if (Visible) Hide();
                _lastKey = "";
                return;
            }
            EnsureFont(cfg.FontPt);

            int maxCols = 0;
            StringBuilder key = new StringBuilder();
            foreach (List<OvlSeg> row in rows)
            {
                int n = 0;
                foreach (OvlSeg s in row)
                {
                    n += s.Text.Length + 1;
                    key.Append(s.Text).Append('|').Append(s.Col.ToArgb()).Append(';');
                }
                maxCols = Math.Max(maxCols, n - 1);
                key.Append('\n');
            }
            _cols = Math.Max(_cols, maxCols);
            int padX = (int)Math.Round(7 * _scale), padY = (int)Math.Round(5 * _scale), margin = (int)Math.Round(12 * _scale);
            int w = (int)Math.Ceiling(_cols * _cw) + padX * 2;
            int h = rows.Count * _lineH + padY * 2;
            int x = cfg.Right ? screen.Right - w - margin : screen.Left + margin;
            int y = screen.Top + margin;
            key.Append(w).Append(',').Append(h).Append(',').Append(x).Append(',').Append(y).Append(',').Append(cfg.Opacity);
            string k = key.ToString();
            if (k == _lastKey && Visible) return;
            _lastKey = k;

            if (!Visible) Show();

            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    if (cfg.Opacity > 0)
                    {
                        int r = (int)Math.Round(6 * _scale);
                        using (GraphicsPath gp = RoundRect(new Rectangle(0, 0, w - 1, h - 1), r))
                        using (SolidBrush bg = new SolidBrush(Color.FromArgb((int)Math.Round(cfg.Opacity * 2.55), 0, 0, 0)))
                            g.FillPath(bg, gp);
                    }
                    StringFormat sf = StringFormat.GenericTypographic;
                    float sh = Math.Max(1f, _scale);
                    using (SolidBrush shadow = new SolidBrush(Color.FromArgb(170, 0, 0, 0)))
                    {
                        for (int ri = 0; ri < rows.Count; ri++)
                        {
                            int col = 0;
                            float ty = padY + ri * _lineH;
                            foreach (OvlSeg s in rows[ri])
                            {
                                float tx = padX + col * _cw;
                                g.DrawString(s.Text, _font, shadow, tx + sh, ty + sh, sf);
                                using (SolidBrush fg = new SolidBrush(s.Col))
                                    g.DrawString(s.Text, _font, fg, tx, ty, sf);
                                col += s.Text.Length + 1;
                            }
                        }
                    }
                }
                IntPtr scr = GetDC(IntPtr.Zero);
                IntPtr mem = CreateCompatibleDC(scr);
                IntPtr hb = bmp.GetHbitmap(Color.FromArgb(0));
                IntPtr old = SelectObject(mem, hb);
                Point dst = new Point(x, y), src = Point.Empty;
                Size sz = new Size(w, h);
                BLEND bl = new BLEND { Op = 0, Flags = 0, SrcAlpha = 255, AlphaFormat = 1 };
                UpdateLayeredWindow(Handle, scr, ref dst, ref sz, mem, ref src, 0, ref bl, 2);
                SelectObject(mem, old); DeleteObject(hb); DeleteDC(mem); ReleaseDC(IntPtr.Zero, scr);
            }
        }

        private static GraphicsPath RoundRect(Rectangle r, int rad)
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
            if (disposing && _font != null) { _font.Dispose(); _font = null; }
            base.Dispose(disposing);
        }
    }

    internal sealed class OverlayService : IDisposable
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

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
                if (_running && _sampler != null && !_sampler.EtwRunning) return _sampler.EtwError.Length > 0 ? "FPS unavailable: " + _sampler.EtwError : "";
                return "";
            }
        }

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
                if (!c.Enabled) { _visible = true; StopRun(); return; }
                if (!_visible) { StopRun(); return; }
                bool wasRunning = _running;
                StartRun();
                _timer.Interval = c.IntervalMs;
                _win.ResetLayout();
                if (wasRunning || _running) DoTick();
            }
            catch (Exception ex) { _hkError = "Overlay: " + ex.Message; }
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
            _hkError = _hk.Register() ? "" : "Hotkey Ctrl+Shift+Alt+O is in use by another program.";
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
                List<List<OvlSeg>> rows = Compose(c, s, ct, cp);

                Rectangle scr = Screen.PrimaryScreen.Bounds;
                try
                {
                    IntPtr fw = GetForegroundWindow();
                    if (fw != IntPtr.Zero && fw != _win.Handle) scr = Screen.FromHandle(fw).Bounds;
                }
                catch { }
                StringBuilder dbg = new StringBuilder();
                foreach (List<OvlSeg> rw in rows) { foreach (OvlSeg sg in rw) dbg.Append(sg.Text).Append(' '); dbg.Append(" / "); }
                LastText = dbg.ToString();
                _win.Render(rows, c, scr);
                if (++_tick % Math.Max(1, 1000 / c.IntervalMs) == 0) _win.KeepTop();
            }
            catch { }
        }

        private static string N0(double v) { return ((int)Math.Round(v)).ToString(CultureInfo.InvariantCulture); }

        internal static List<List<OvlSeg>> Compose(OvlConfig c, OvlSnapshot s, int? cpuTemp, double? cpuPower)
        {
            List<List<OvlSeg>> rows = new List<List<OvlSeg>>();
            string dash = "—";

            // Row 1: CPU
            List<OvlSeg> r1 = new List<OvlSeg>();
            if (c.On[0]) r1.Add(new OvlSeg(s.CpuPercent.HasValue ? N0(s.CpuPercent.Value) + "%" : dash, c.ColorOf(0)));
            if (c.On[1]) r1.Add(new OvlSeg(cpuTemp.HasValue ? cpuTemp.Value.ToString(CultureInfo.InvariantCulture) + "°C" : dash, c.ColorOf(1)));
            if (c.On[2]) r1.Add(new OvlSeg(cpuPower.HasValue ? N0(cpuPower.Value) + "W" : dash, c.ColorOf(2)));
            AddRow(rows, r1, "CPU ");

            // Row 2: GPU (all "—" collapses to one "GPU —")
            List<OvlSeg> r2 = new List<OvlSeg>();
            bool any = s.GpuTempC.HasValue || s.GpuPowerW.HasValue || s.VramGB.HasValue;
            if (c.On[3]) r2.Add(new OvlSeg(s.GpuTempC.HasValue ? s.GpuTempC.Value.ToString(CultureInfo.InvariantCulture) + "°C" : dash, c.ColorOf(3)));
            if (c.On[4]) r2.Add(new OvlSeg(s.GpuPowerW.HasValue ? N0(s.GpuPowerW.Value) + "W" : dash, c.ColorOf(4)));
            if (c.On[5]) r2.Add(new OvlSeg(s.VramGB.HasValue ? s.VramGB.Value.ToString("0.0", CultureInfo.InvariantCulture) + "GB" : dash, c.ColorOf(5)));
            if (!any && r2.Count > 1) r2.RemoveRange(1, r2.Count - 1);
            AddRow(rows, r2, "GPU ");

            // Row 3: FPS (+ API)
            if (c.On[6])
            {
                string t = s.Fps.HasValue ? N0(s.Fps.Value) + " FPS" + (c.ShowApi && !string.IsNullOrEmpty(s.Api) ? " " + s.Api : "") : dash + " FPS";
                List<OvlSeg> r3 = new List<OvlSeg>();
                r3.Add(new OvlSeg(t, c.ColorOf(6)));
                rows.Add(r3);
            }
            return rows;
        }

        private static void AddRow(List<List<OvlSeg>> rows, List<OvlSeg> row, string label)
        {
            if (row.Count == 0) return;
            row[0] = new OvlSeg(label + row[0].Text, row[0].Col);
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
