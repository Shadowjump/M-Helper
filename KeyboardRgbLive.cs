using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using MHelper.Hardware;

namespace MHelper
{
    /// <summary>
    /// Keyboard lighting that follows the PC: the effect speed and the brightness rise with CPU / GPU load or temperature,
    /// and the colour can go from blue (cool) to red (hot). Runs only while one of them is chosen and the mode uses it.
    /// Sends to the keyboard only when the shown value changes, at most every MinSendGapMs, and never saves to the
    /// keyboard's flash: the flash keeps the lighting set in the window, which comes back after a restart.
    /// </summary>
    internal sealed class KeyboardRgbLive : IDisposable
    {
        public const int ColdC = 40;          // level 0 on the temperature scale: blue, base speed / brightness
        public const int HotC = 90;           // level 1: red, 100 %
        private const int PollMs = 2000;
        private const int MinSendGapMs = 4000;
        private const int StepPct = 10;
        private const int ColorSteps = (HotC - ColdC) / 2;   // a colour step every 2 °C
        private const int StartHoldMs = 3000;
        private const double Smoothing = 0.5; // weight of a new sample (a short spike moves the speed half way)

        private static readonly int[] GradientC = { 40, 52, 62, 72, 81, 90 };
        private static readonly Color[] GradientColors =
        {
            Color.FromArgb(0, 80, 255),
            Color.FromArgb(0, 220, 255),
            Color.FromArgb(0, 255, 60),
            Color.FromArgb(255, 200, 0),
            Color.FromArgb(255, 80, 0),
            Color.FromArgb(255, 0, 0)
        };

        private readonly KeyboardRgbController _rgb;
        private readonly MsiAcpi _acpi;
        private readonly AppSettings _settings;
        private readonly object _gate = new object();
        private volatile System.Threading.Timer _timer;
        private int _busy;

        // Timer thread only (one tick at a time).
        private OvlCpuMeter _cpu;
        private GpuLoadMeter _gpu;
        private readonly Dictionary<KeyboardRgbSensor, double> _levels = new Dictionary<KeyboardRgbSensor, double>();   // smoothed 0..1
        private string _sentKey;               // everything the last live send showed; null = send on the next sample
        private int _sentColor = -1;           // its colour (kept when a temperature has no reading)
        private int _gen;                      // bumped by Resend: a tick that read older settings sends / records nothing
        private int _lastSpeed = -1, _lastBright = -1, _lastColorStep = -1;   // last computed steps (hysteresis)
        private volatile int _shownSpeed = -1, _shownBright = -1;            // last sent live values, for the window
        private bool _sentAny;
        private int _lastSendTick;
        private int _holdUntilTick;

        public KeyboardRgbLive(KeyboardRgbController rgb, MsiAcpi acpi, AppSettings settings)
        {
            _rgb = rgb;
            _acpi = acpi;
            _settings = settings;
        }

        public static bool IsEffectMode(KeyboardRgbMode m)
        {
            return m == KeyboardRgbMode.Breathing || m == KeyboardRgbMode.Cycle || m == KeyboardRgbMode.Wave;
        }

        /// <summary>Whether the speed follows a sensor in this state (Mystic Light effects only).</summary>
        public static bool SpeedIsLive(KeyboardRgbSettings s, KeyboardRgbController rgb)
        {
            return s.SpeedSource != KeyboardRgbSensor.None && rgb != null && rgb.SupportsEffects && IsEffectMode(s.Mode);
        }

        /// <summary>Whether the colour follows a temperature in this state.</summary>
        public static bool ColorIsLive(KeyboardRgbSettings s, KeyboardRgbController rgb)
        {
            if (s.ColorSource == KeyboardRgbSensor.None || rgb == null) return false;
            return s.Mode == KeyboardRgbMode.Static || (rgb.SupportsEffects && IsEffectMode(s.Mode));
        }

        /// <summary>Whether the brightness follows a sensor in this state (any lit mode).</summary>
        public static bool BrightnessIsLive(KeyboardRgbSettings s, KeyboardRgbController rgb)
        {
            return s.BrightnessSource != KeyboardRgbSensor.None && rgb != null;
        }

        private bool Wanted(out KeyboardRgbSettings s)
        {
            s = _settings.GetRgbSettings();
            if (_rgb == null || !_rgb.IsSupported || !_settings.GetCategories().ShowKeyboardRgb) return false;
            if (s.Mode == KeyboardRgbMode.Off || s.BrightnessPct <= 0) return false;
            return SpeedIsLive(s, _rgb) || ColorIsLive(s, _rgb) || BrightnessIsLive(s, _rgb);
        }

        /// <summary>Start or stop to match the settings, and show a changed base setting on the next sample. Safe to call often.</summary>
        public void Update()
        {
            KeyboardRgbSettings s;
            bool want = Wanted(out s);
            lock (_gate)
            {
                if (want && _timer == null)
                {
                    _levels.Clear(); _sentKey = null; _sentColor = -1; _sentAny = false;
                    _lastSpeed = -1; _lastBright = -1; _lastColorStep = -1; _shownSpeed = -1; _shownBright = -1;
                    // After the startup re-send of a SteelSeries keyboard (1.5 s), which sends the saved lighting.
                    _holdUntilTick = Environment.TickCount + StartHoldMs;
                    _timer = new System.Threading.Timer(delegate { Tick(); }, null, 500, PollMs);
                    return;
                }
            }
            if (!want && _timer != null) Stop(true);
            else if (want) Resend(0);
        }

        /// <summary>Send again on the next sample (no sooner than delayMs), e.g. after resume or a change in the window.</summary>
        public void Resend(int delayMs)
        {
            Interlocked.Increment(ref _gen);
            _sentKey = null;
            _lastSpeed = -1;
            _lastBright = -1;
            _lastSendTick = Environment.TickCount - MinSendGapMs;
            _holdUntilTick = Environment.TickCount + Math.Max(0, delayMs);
        }

        private void Stop(bool restoreBase)
        {
            System.Threading.Timer t;
            lock (_gate) { t = _timer; _timer = null; }
            if (t != null) t.Dispose();
            for (int i = 0; i < 150 && Volatile.Read(ref _busy) != 0; i++) Thread.Sleep(20);
            KeyboardRgbSettings s = _settings.GetRgbSettings();
            // Put back the saved lighting (also in the keyboard's flash), not the last live value; Off too, in case a tick
            // sent after the switch to Off. Not when Keyboard RGB was unticked: the keyboard is handed back to other software.
            if (restoreBase && _sentAny && _rgb != null && _rgb.IsSupported && _settings.GetCategories().ShowKeyboardRgb)
            {
                try
                {
                    PrepareController(s);
                    string ignored;
                    _rgb.Apply(s.Mode, FromRgb(s.ColorRgb), s.BrightnessPct, s.SpeedPct, false, EffectColors(s, null), out ignored);
                }
                catch { }
            }
            _sentAny = false;
            if (Volatile.Read(ref _busy) != 0) return;   // a tick is still in a sensor read: leave the meters to it
            if (_cpu != null) { try { _cpu.Close(); } catch { } _cpu = null; }
            if (_gpu != null) { try { _gpu.Close(); } catch { } _gpu = null; }
        }

        private void Tick()
        {
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
            try
            {
                int gen = Volatile.Read(ref _gen);
                KeyboardRgbSettings s;
                if (_timer == null || !Wanted(out s)) return;
                bool speedLive = SpeedIsLive(s, _rgb);
                bool colorLive = ColorIsLive(s, _rgb);
                bool brightLive = BrightnessIsLive(s, _rgb);

                var read = new Dictionary<KeyboardRgbSensor, double?>();
                int speed = s.SpeedPct;
                if (speedLive) speed = _lastSpeed = LiveValue(s.SpeedPct, Level(s.SpeedSource, read) ?? 0.0, _lastSpeed);
                int bright = s.BrightnessPct;
                if (brightLive) bright = _lastBright = Math.Max(1, LiveValue(s.BrightnessPct, Level(s.BrightnessSource, read) ?? 0.0, _lastBright));
                int colorRgb = s.ColorRgb & 0xFFFFFF;
                bool tempColor = false;   // false until a temperature was read: Wave / Cycle keep their own colours
                if (colorLive)
                {
                    double? l = Level(s.ColorSource, read);
                    if (l.HasValue)
                    {
                        _lastColorStep = ColorStep(l.Value, _lastColorStep);
                        colorRgb = StepColor(_lastColorStep).ToArgb() & 0xFFFFFF;
                        tempColor = true;
                    }
                    else if (_sentColor >= 0 && _sentKey != null) { colorRgb = _sentColor; tempColor = true; }   // keep what is shown
                }

                Color color = FromRgb(colorRgb);
                Color[] effect = EffectColors(s, tempColor ? (Color?)color : null);
                string key = SentKey(s.Mode, speed, colorRgb, bright, effect);
                int now = Environment.TickCount;
                if (key == _sentKey) return;
                if (unchecked(now - _holdUntilTick) < 0 || unchecked(now - _lastSendTick) < MinSendGapMs) return;
                if (_timer == null || gen != Volatile.Read(ref _gen)) return;

                PrepareController(s);
                string err;
                if (_rgb.Apply(s.Mode, color, bright, speed, false, effect, out err) && gen == Volatile.Read(ref _gen))
                {
                    _sentKey = key;
                    _sentColor = colorRgb;
                    _sentAny = true;
                    _shownSpeed = speedLive ? speed : -1;
                    _shownBright = brightLive ? bright : -1;
                }
                else if (gen != Volatile.Read(ref _gen))
                {
                    // Settings changed during the send: the next sample sends them, without waiting MinSendGapMs.
                    _sentAny = true;
                    return;
                }
                _lastSendTick = now;
            }
            catch { }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        private static string SentKey(KeyboardRgbMode mode, int speed, int colorRgb, int bright, Color[] effect)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append((int)mode).Append('|').Append(speed).Append('|').Append(colorRgb).Append('|').Append(bright);
            foreach (Color c in effect) sb.Append('|').Append(c.ToArgb() & 0xFFFFFF);
            return sb.ToString();
        }

        /// <summary>Live speed / brightness last sent (-1 = not following, or nothing sent yet).</summary>
        public bool TryGetShown(out int speedPct, out int brightPct)
        {
            speedPct = _shownSpeed;
            brightPct = _shownBright;
            return _timer != null && (speedPct >= 0 || brightPct >= 0);
        }

        /// <summary>
        /// The slider value at level 0, 100 % at level 1, in StepPct steps. Hysteresis: prev (the last value, -1 = none)
        /// is kept until the exact value is 3/4 of a step away, so a load hovering at a step edge sends nothing.
        /// </summary>
        internal static int LiveValue(int basePct, double level, int prev)
        {
            int b = Math.Max(0, Math.Min(100, basePct));
            double l = Math.Max(0.0, Math.Min(1.0, level));
            double exact = b + (100 - b) * l;
            if (prev >= b && prev <= 100 && Math.Abs(exact - prev) < StepPct * 0.75) return prev;
            int extra = (int)Math.Round((100 - b) * l / StepPct) * StepPct;
            return Math.Min(100, b + extra);
        }

        /// <summary>Colour step 0..ColorSteps for a level, with the same hysteresis as LiveValue (prev -1 = none).</summary>
        internal static int ColorStep(double level, int prev)
        {
            double exact = Math.Max(0.0, Math.Min(1.0, level)) * ColorSteps;
            if (prev >= 0 && prev <= ColorSteps && Math.Abs(exact - prev) < 0.75) return prev;
            return (int)Math.Round(exact);
        }

        internal static Color StepColor(int step)
        {
            return TempColor((int)Math.Round(ColdC + step * (HotC - ColdC) / (double)ColorSteps));
        }

        // Smoothed level of a sensor; each sensor is read once per sample (read caches it). Null = no reading yet.
        private double? Level(KeyboardRgbSensor src, Dictionary<KeyboardRgbSensor, double?> read)
        {
            double? raw;
            if (!read.TryGetValue(src, out raw))
            {
                raw = ReadLevel(src);
                read[src] = raw;
                double prev;
                if (raw.HasValue)
                    _levels[src] = _levels.TryGetValue(src, out prev) ? prev + (raw.Value - prev) * Smoothing : raw.Value;
            }
            double cur;
            return _levels.TryGetValue(src, out cur) ? cur : (double?)null;
        }

        internal static double TempLevel(int tempC)
        {
            return Math.Max(0.0, Math.Min(1.0, (tempC - ColdC) / (double)(HotC - ColdC)));
        }

        /// <summary>Blue at ColdC and below, through cyan, green, yellow and orange, to red at HotC and above.</summary>
        internal static Color TempColor(int tempC)
        {
            if (tempC <= GradientC[0]) return GradientColors[0];
            for (int i = 1; i < GradientC.Length; i++)
            {
                if (tempC > GradientC[i]) continue;
                double f = (tempC - GradientC[i - 1]) / (double)(GradientC[i] - GradientC[i - 1]);
                Color a = GradientColors[i - 1], b = GradientColors[i];
                return Color.FromArgb(
                    (int)Math.Round(a.R + (b.R - a.R) * f),
                    (int)Math.Round(a.G + (b.G - a.G) * f),
                    (int)Math.Round(a.B + (b.B - a.B) * f));
            }
            return GradientColors[GradientColors.Length - 1];
        }

        // 0..1, or null when the sensor gave nothing this time.
        private double? ReadLevel(KeyboardRgbSensor src)
        {
            switch (src)
            {
                case KeyboardRgbSensor.CpuLoad:
                case KeyboardRgbSensor.GpuLoad:
                case KeyboardRgbSensor.MaxLoad:
                {
                    double? cpu = null, gpu = null;
                    if (src != KeyboardRgbSensor.GpuLoad)
                    {
                        if (_cpu == null) _cpu = new OvlCpuMeter();
                        cpu = _cpu.Read();
                    }
                    if (src != KeyboardRgbSensor.CpuLoad)
                    {
                        if (_gpu == null) _gpu = new GpuLoadMeter();
                        gpu = _gpu.Read();
                    }
                    double? max = Max(cpu, gpu);
                    return max.HasValue ? max.Value / 100.0 : (double?)null;
                }
                default:
                {
                    int? t = ReadTemp(src);
                    return t.HasValue ? TempLevel(t.Value) : (double?)null;
                }
            }
        }

        // From the EC, like the fan curves. 0 / out of range = no reading (a sleeping dGPU reads 0).
        private int? ReadTemp(KeyboardRgbSensor src)
        {
            if (_acpi == null) return null;
            int? cpu = null, gpu = null;
            if (src == KeyboardRgbSensor.CpuTemp || src == KeyboardRgbSensor.MaxTemp) cpu = EcTemp(MsiAcpi.RegCpuTemp);
            if (src == KeyboardRgbSensor.GpuTemp || src == KeyboardRgbSensor.MaxTemp) gpu = EcTemp(MsiAcpi.RegGpuTemp);
            if (cpu.HasValue && gpu.HasValue) return Math.Max(cpu.Value, gpu.Value);
            return cpu ?? gpu;
        }

        private int? EcTemp(byte reg)
        {
            byte? v = _acpi.ReadEc(reg);
            if (!v.HasValue || v.Value == 0 || v.Value > 120) return null;
            return v.Value;
        }

        private static double? Max(double? a, double? b)
        {
            if (a.HasValue && b.HasValue) return Math.Max(a.Value, b.Value);
            return a ?? b;
        }

        // SteelSeries keyboards: white balance and per-key colours live in the controller; set them as saved.
        private void PrepareController(KeyboardRgbSettings s)
        {
            if (_rgb.Kind != KeyboardRgbKind.SteelSeriesKlc) return;
            _rgb.SetWhiteBalance(s.WhiteR, s.WhiteG, s.WhiteB);
            _rgb.SetKeyColors(s.KeyColors);
        }

        // Wave / Cycle with a temperature colour run as a single-colour effect in that colour.
        private static Color[] EffectColors(KeyboardRgbSettings s, Color? liveColor)
        {
            if (liveColor.HasValue && (s.Mode == KeyboardRgbMode.Wave || s.Mode == KeyboardRgbMode.Cycle))
                return new[] { liveColor.Value };
            var list = new List<Color>();
            if (s.EffectColors != null)
                foreach (int c in s.EffectColors) list.Add(FromRgb(c));
            return list.ToArray();
        }

        private static Color FromRgb(int c)
        {
            return Color.FromArgb((c >> 16) & 0xFF, (c >> 8) & 0xFF, c & 0xFF);
        }

        public void Dispose()
        {
            Stop(true);
        }
    }

    /// <summary>
    /// GPU load as Task Manager shows it: the busiest 3D engine of the busiest GPU, from the Windows "GPU Engine"
    /// performance counters (any vendor; reads the graphics kernel's counters, not the card, so it does not wake a
    /// sleeping dGPU). The query is built again every RebuildMs so engines of programs started later are counted.
    /// </summary>
    internal sealed class GpuLoadMeter
    {
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQueryW(string src, IntPtr ud, out IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounterW(IntPtr q, string path, IntPtr ud, out IntPtr c);
        [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhGetFormattedCounterArrayW(IntPtr c, uint fmt, ref uint bufSize, out uint count, IntPtr items);

        [StructLayout(LayoutKind.Sequential)] private struct FMT { public uint status; public double v; }
        [StructLayout(LayoutKind.Sequential)] private struct ITEM { public IntPtr name; public FMT value; }

        private const uint PdhMoreData = 0x800007D2;
        private const uint FmtDoubleNoCap = 0x00000200 | 0x00008000;
        private const int RebuildMs = 10000;

        private IntPtr _q, _c;
        private int _builtAt;

        private bool Build()
        {
            CloseQuery();
            _builtAt = Environment.TickCount;
            try
            {
                if (PdhOpenQueryW(null, IntPtr.Zero, out _q) != 0) { _q = IntPtr.Zero; return false; }
                if (PdhAddEnglishCounterW(_q, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _c) != 0)
                {
                    CloseQuery();
                    return false;
                }
                PdhCollectQueryData(_q);   // rate counter: the first value comes from the next collect
                return true;
            }
            catch { CloseQuery(); return false; }
        }

        /// <summary>0..100, or null (no counters on this PC, or the query was just built; a failed build is tried again after RebuildMs).</summary>
        public double? Read()
        {
            if (_q == IntPtr.Zero || unchecked((uint)(Environment.TickCount - _builtAt)) >= RebuildMs)
            {
                Build();
                return null;
            }
            IntPtr buf = IntPtr.Zero;
            try
            {
                if (PdhCollectQueryData(_q) != 0) return null;
                uint size = 0, count;
                uint rc = PdhGetFormattedCounterArrayW(_c, FmtDoubleNoCap, ref size, out count, IntPtr.Zero);
                if (rc != PdhMoreData || size == 0) return null;
                buf = Marshal.AllocHGlobal((int)size);
                if (PdhGetFormattedCounterArrayW(_c, FmtDoubleNoCap, ref size, out count, buf) != 0) return null;

                // Instance names: pid_<n>_luid_<a>_<b>_phys_<n>_eng_<n>_engtype_3D. Sum per engine over all processes.
                var perEngine = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                int stride = Marshal.SizeOf(typeof(ITEM));
                for (int i = 0; i < count; i++)
                {
                    var item = (ITEM)Marshal.PtrToStructure(IntPtr.Add(buf, i * stride), typeof(ITEM));
                    if (item.value.status != 0 && item.value.status != 1) continue;
                    if (double.IsNaN(item.value.v) || item.value.v <= 0) continue;
                    string name = Marshal.PtrToStringUni(item.name) ?? "";
                    int at = name.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
                    string engine = at >= 0 ? name.Substring(at) : name;
                    double sum;
                    perEngine.TryGetValue(engine, out sum);
                    perEngine[engine] = sum + item.value.v;
                }
                double max = 0;
                foreach (double v in perEngine.Values) max = Math.Max(max, v);
                return Math.Min(100.0, max);
            }
            catch { return null; }
            finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); }
        }

        private void CloseQuery()
        {
            if (_q != IntPtr.Zero) { try { PdhCloseQuery(_q); } catch { } }
            _q = IntPtr.Zero;
            _c = IntPtr.Zero;
        }

        public void Close() { CloseQuery(); }
    }
}
