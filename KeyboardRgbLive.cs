using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using MHelper.Hardware;

namespace MHelper
{
    /// <summary>
    /// Keyboard lighting that follows the PC: the effect speed and the brightness move with CPU / GPU load or temperature
    /// between the slider value and the chosen full-load value, and the colour runs along the chosen follow colours.
    /// Runs only while one of them is chosen and the mode uses it.
    /// Sends to the keyboard only when the shown value changes, at most every MinSendGapMs, and never saves to the
    /// keyboard's flash: the flash keeps the lighting set in the window, which comes back after a restart.
    /// </summary>
    internal sealed class KeyboardRgbLive : IDisposable
    {
        private const int PollMs = 2000;
        private const int MinSendGapMs = 4000;
        private const int StepPct = 10;
        private const int ColorSteps = 25;    // colour steps from idle to full (every 2 °C over the default range)
        private const int StartHoldMs = 3000;
        private const double Smoothing = 0.5; // weight of a new sample (a short spike moves the speed half way)

        private readonly KeyboardRgbController _rgb;
        private readonly MsiAcpi _acpi;
        private readonly AppSettings _settings;
        private readonly object _gate = new object();
        private volatile System.Threading.Timer _timer;
        private int _busy;

        // Timer thread only (one tick at a time).
        private OvlCpuMeter _cpu;
        private GpuLoadMeter _gpu;
        private readonly Dictionary<KeyboardRgbSensor, double> _raw = new Dictionary<KeyboardRgbSensor, double>();   // smoothed % or °C
        private string _sentKey;               // everything the last live send showed; null = send on the next sample
        private int _sentColor = -1;           // its colour (kept when a temperature has no reading)
        private volatile string _barKey;       // what a matched lightbar was last sent; null = send again
        private int _gen;                      // bumped by Resend: a tick that read older settings sends / records nothing
        private int _lastSpeed = -1, _lastBright = -1, _lastColorStep = -1;   // last computed steps (hysteresis)
        private volatile int _shownSpeed = -1, _shownBright = -1;            // last sent live values, for the window
        private volatile int _shownColor = -1;
        private volatile int _shownColorStep = -1;
        private volatile int _shownMode = -1;                                // the effect shown while the effect follows, else -1
        private bool _effectBusy;                                            // the effect is switched to BusyMode
        private volatile string _shownReadings = "";                         // "GPU 63 °C, CPU load 41%"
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
            return s.SpeedSource != KeyboardRgbSensor.None && rgb != null && rgb.SupportsLiveEffects && IsEffectMode(s.Mode);
        }

        /// <summary>Whether the colour follows a sensor in this state.</summary>
        public static bool ColorIsLive(KeyboardRgbSettings s, KeyboardRgbController rgb)
        {
            if (s.ColorSource == KeyboardRgbSensor.None || rgb == null) return false;
            return s.Mode == KeyboardRgbMode.Static || (rgb.SupportsLiveEffects && IsEffectMode(s.Mode));
        }

        /// <summary>Whether the effect switches to BusyMode with a sensor in this state (Mystic Light only).</summary>
        public static bool EffectIsLive(KeyboardRgbSettings s, KeyboardRgbController rgb)
        {
            return s.EffectSource != KeyboardRgbSensor.None && rgb != null && rgb.SupportsLiveEffects
                && s.Mode != KeyboardRgbMode.Off && BusyModeFor(s.BusyMode, rgb) != s.Mode;
        }

        /// <summary>The busy effect this keyboard can show: Cycle in place of Wave on keyboards without Wave.</summary>
        internal static KeyboardRgbMode BusyModeFor(KeyboardRgbMode busy, KeyboardRgbController rgb)
        {
            return busy == KeyboardRgbMode.Wave && rgb != null && !rgb.SupportsWave ? KeyboardRgbMode.Cycle : busy;
        }

        // A front lightbar / touchpad light set to Match Keyboard shows what the keyboard shows (it stores nothing).
        // Nothing is sent when only the speed or the effect changed.
        private void MatchLightbar(KeyboardRgbSettings s, Color color, int brightPct)
        {
            if (!_rgb.HasLightbar || !s.LightbarReapply || !s.LightbarSync) return;
            bool on = s.Mode != KeyboardRgbMode.Off && brightPct > 0;
            string key = on ? (color.ToArgb() & 0xFFFFFF) + "|" + brightPct : "off";
            if (key == _barKey) return;
            int gen = Volatile.Read(ref _gen);
            string ignored;
            bool ok = _rgb.ApplyLightbar(on, color, brightPct, out ignored);
            _barKey = ok && gen == Volatile.Read(ref _gen) ? key : null;
        }

        /// <summary>Whether the brightness follows a sensor in this state (any lit mode; on SteelSeries only Static).</summary>
        public static bool BrightnessIsLive(KeyboardRgbSettings s, KeyboardRgbController rgb)
        {
            return s.BrightnessSource != KeyboardRgbSensor.None && rgb != null && (rgb.SupportsLiveEffects || !IsEffectMode(s.Mode));
        }

        private bool Wanted(out KeyboardRgbSettings s)
        {
            s = _settings.GetRgbSettings();
            if (_rgb == null || !_rgb.IsSupported || !_settings.GetCategories().ShowKeyboardRgb) return false;
            if (s.Mode == KeyboardRgbMode.Off || s.BrightnessPct <= 0) return false;
            if (s.Mode == KeyboardRgbMode.Wave && !_rgb.SupportsWave) return false;   // saved for another keyboard
            return EffectIsLive(s, _rgb) || SpeedIsLive(s, _rgb) || ColorIsLive(s, _rgb) || BrightnessIsLive(s, _rgb);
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
                    _raw.Clear(); _barKey = null; _sentKey = null; _sentColor = -1; _sentAny = false;
                    _lastSpeed = -1; _lastBright = -1; _lastColorStep = -1; _effectBusy = false;
                    _shownSpeed = -1; _shownBright = -1; _shownColor = -1; _shownColorStep = -1; _shownMode = -1; _shownReadings = "";
                    // After the startup re-send of a SteelSeries keyboard (1.5 s), which sends the saved lighting.
                    _holdUntilTick = Environment.TickCount + StartHoldMs;
                    // Not 0: the tick count is negative from day 25 to 50 of uptime, and "4 s since the last send" never came.
                    _lastSendTick = Environment.TickCount - MinSendGapMs;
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
            _barKey = null;
            _lastSpeed = -1;
            _lastBright = -1;
            _lastColorStep = -1;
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
                    MatchLightbar(s, FromRgb(s.ColorRgb), s.BrightnessPct);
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
                var read = new Dictionary<KeyboardRgbSensor, double?>();
                bool effectLive = EffectIsLive(s, _rgb);
                if (effectLive)
                {
                    double? l = Level(s, s.EffectSource, read);
                    if (l.HasValue) _effectBusy = EffectBusy(l.Value, s.EffectSwitchPct, _effectBusy);
                    if (_effectBusy) s.Mode = BusyModeFor(s.BusyMode, _rgb);   // a copy: the other followers below see the effect shown
                }
                else _effectBusy = false;
                bool speedLive = SpeedIsLive(s, _rgb);
                bool colorLive = ColorIsLive(s, _rgb);
                bool brightLive = BrightnessIsLive(s, _rgb);

                int speed = s.SpeedPct;
                if (speedLive)
                    speed = _lastSpeed = LiveValue(s.SpeedPct, s.SpeedMaxPct, Level(s, s.SpeedSource, read) ?? 0.0, _lastSpeed);
                speed = _rgb.EffectiveSpeedPct(speed);   // no new send (which may restart the effect) for the same real speed
                int bright = s.BrightnessPct;
                if (brightLive)
                    bright = _lastBright = Math.Max(1, LiveValue(s.BrightnessPct, s.BrightnessMaxPct, Level(s, s.BrightnessSource, read) ?? 0.0, _lastBright));
                int colorRgb = s.ColorRgb & 0xFFFFFF;
                bool followColor = false;   // false until the sensor was read: Wave / Cycle keep their own colours
                if (colorLive)
                {
                    double? l = Level(s, s.ColorSource, read);
                    if (l.HasValue)
                    {
                        _lastColorStep = ColorStep(l.Value, _lastColorStep);
                        colorRgb = StepColor(_lastColorStep, s.FollowColors).ToArgb() & 0xFFFFFF;
                        followColor = true;
                    }
                    else if (_sentColor >= 0 && _sentKey != null) { colorRgb = _sentColor; followColor = true; }   // keep what is shown
                }

                _shownReadings = Readings(s, effectLive, speedLive, brightLive, colorLive);
                Color color = FromRgb(colorRgb);
                Color[] effect = EffectColors(s, followColor ? (Color?)color : null);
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
                    MatchLightbar(s, color, bright);
                    _shownSpeed = speedLive ? speed : -1;
                    _shownBright = brightLive ? bright : -1;
                    _shownColor = colorLive && followColor ? colorRgb : -1;
                    _shownColorStep = colorLive && followColor ? _lastColorStep : -1;
                    _shownMode = effectLive ? (int)s.Mode : -1;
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

        /// <summary>
        /// What the keyboard shows now while following: speed / brightness (-1 = not following), colour (0xRRGGBB, -1 = none)
        /// and the sensor readings followed ("" before the first sample). False when nothing follows the PC.
        /// </summary>
        public bool TryGetShown(out int mode, out int speedPct, out int brightPct, out int colorRgb, out string readings)
        {
            mode = _shownMode;
            speedPct = _shownSpeed;
            brightPct = _shownBright;
            colorRgb = _shownColor;
            readings = _shownReadings;
            return _timer != null && (mode >= 0 || speedPct >= 0 || brightPct >= 0 || colorRgb >= 0 || readings.Length > 0);
        }

        /// <summary>Where along the follow colours the shown colour is (0..1), or null.</summary>
        public double? ShownColorLevel
        {
            get
            {
                int step = _shownColorStep;
                return step < 0 ? (double?)null : step / (double)ColorSteps;
            }
        }

        /// <summary>
        /// basePct at level 0, topPct at level 1 (topPct below basePct runs downwards), in StepPct steps from basePct;
        /// topPct itself within half a step of it. Hysteresis: prev (the last value, -1 = none) is kept until the exact
        /// value is 1 1/4 steps away, so a load that wanders by a few % sends nothing; both ends are reached within a
        /// quarter step (of a range narrower than a step: a quarter of it) of them.
        /// </summary>
        internal static int LiveValue(int basePct, int topPct, double level, int prev)
        {
            int b = Math.Max(0, Math.Min(100, basePct));
            int t = Math.Max(0, Math.Min(100, topPct));
            double l = Math.Max(0.0, Math.Min(1.0, level));
            double exact = b + (t - b) * l;
            int lo = Math.Min(b, t), hi = Math.Max(b, t);
            if (l >= 1.0) return t;
            if (l <= 0.0) return b;
            double snap = Math.Min(StepPct, hi - lo) / 4.0;   // a quarter of a narrow range, so the two ends never meet
            if (Math.Abs(t - exact) <= snap) return t;
            if (Math.Abs(b - exact) <= snap) return b;
            if (prev >= lo && prev <= hi && Math.Abs(exact - prev) < StepPct * 1.25) return prev;
            if (Math.Abs(t - exact) < StepPct / 2.0) return t;
            int steps = (int)Math.Round(Math.Abs(t - b) * l / StepPct, MidpointRounding.AwayFromZero);
            int v = b + Math.Sign(t - b) * steps * StepPct;
            return Math.Max(lo, Math.Min(hi, v));
        }

        /// <summary>
        /// Busy once level reaches switchPct, idle again only below it by a tenth of the range (or half of switchPct when
        /// smaller), so a load at the switch point does not flip the effect back and forth.
        /// </summary>
        internal static bool EffectBusy(double level, int switchPct, bool wasBusy)
        {
            double on = Math.Max(0.0, Math.Min(1.0, switchPct / 100.0));
            double off = on - Math.Min(0.1, on / 2);
            return wasBusy ? level >= off : level >= on;
        }

        /// <summary>
        /// Colour step 0..ColorSteps for a level (prev -1 = none). prev is kept until the exact value is 1.25 steps away
        /// (2.5 °C over the default range), so a temperature that wanders by a degree sends nothing; both ends are always reached.
        /// </summary>
        internal static int ColorStep(double level, int prev)
        {
            double exact = Math.Max(0.0, Math.Min(1.0, level)) * ColorSteps;
            if (exact >= ColorSteps - 0.5) return ColorSteps;
            if (exact <= 0.5) return 0;
            if (prev >= 0 && prev <= ColorSteps && Math.Abs(exact - prev) < 1.25) return prev;
            return (int)Math.Round(exact);
        }

        internal static Color StepColor(int step, int[] colors)
        {
            return ColorAt(Math.Max(0, Math.Min(ColorSteps, step)) / (double)ColorSteps, colors);
        }

        /// <summary>The colour at level 0..1 along colors (0xRRGGBB, evenly spaced, blended between neighbours).</summary>
        internal static Color ColorAt(double level, int[] colors)
        {
            if (colors == null || colors.Length == 0) colors = AppSettings.DefaultRgbFollowColors;
            if (colors.Length == 1) return FromRgb(colors[0]);
            double pos = Math.Max(0.0, Math.Min(1.0, level)) * (colors.Length - 1);
            int i = Math.Min(colors.Length - 2, (int)Math.Floor(pos));
            double f = pos - i;
            Color a = FromRgb(colors[i]), b = FromRgb(colors[i + 1]);
            return Color.FromArgb(
                (int)Math.Round(a.R + (b.R - a.R) * f),
                (int)Math.Round(a.G + (b.G - a.G) * f),
                (int)Math.Round(a.B + (b.B - a.B) * f));
        }

        // Smoothed reading of a sensor (load % or °C); each sensor is read once per sample (read caches it). Null = none yet.
        private double? Raw(KeyboardRgbSensor src, Dictionary<KeyboardRgbSensor, double?> read)
        {
            double? raw;
            if (!read.TryGetValue(src, out raw))
            {
                raw = ReadRaw(src);
                read[src] = raw;
                double prev;
                if (raw.HasValue)
                    _raw[src] = _raw.TryGetValue(src, out prev) ? prev + (raw.Value - prev) * Smoothing : raw.Value;
            }
            double cur;
            return _raw.TryGetValue(src, out cur) ? cur : (double?)null;
        }

        // 0..1: load 0..100 %, or temperature over the chosen range.
        private double? Level(KeyboardRgbSettings s, KeyboardRgbSensor src, Dictionary<KeyboardRgbSensor, double?> read)
        {
            double? r = Raw(src, read);
            if (!r.HasValue) return null;
            return AppSettings.IsTempSensor(src) ? TempLevel(r.Value, s.TempLowC, s.TempHighC) : Math.Max(0.0, Math.Min(1.0, r.Value / 100.0));
        }

        internal static double TempLevel(double tempC, int lowC, int highC)
        {
            if (highC <= lowC) return tempC >= highC ? 1.0 : 0.0;
            return Math.Max(0.0, Math.Min(1.0, (tempC - lowC) / (highC - lowC)));
        }

        // "GPU 63 °C, CPU load 41%" for the sensors followed now, from this sample's smoothed readings.
        private string Readings(KeyboardRgbSettings s, bool effectLive, bool speedLive, bool brightLive, bool colorLive)
        {
            var srcs = new List<KeyboardRgbSensor>();
            if (effectLive) srcs.Add(s.EffectSource);
            if (speedLive && !srcs.Contains(s.SpeedSource)) srcs.Add(s.SpeedSource);
            if (brightLive && !srcs.Contains(s.BrightnessSource)) srcs.Add(s.BrightnessSource);
            if (colorLive && !srcs.Contains(s.ColorSource)) srcs.Add(s.ColorSource);
            var parts = new List<string>();
            foreach (KeyboardRgbSensor src in srcs)
            {
                double v;
                if (!_raw.TryGetValue(src, out v)) continue;
                int r = (int)Math.Round(v);
                switch (src)
                {
                    case KeyboardRgbSensor.CpuLoad: parts.Add(L.F("CPU load {0}%", r)); break;
                    case KeyboardRgbSensor.GpuLoad: parts.Add(L.F("GPU load {0}%", r)); break;
                    case KeyboardRgbSensor.MaxLoad: parts.Add(L.F("load {0}%", r)); break;
                    case KeyboardRgbSensor.CpuTemp: parts.Add(L.F("CPU {0} °C", r)); break;
                    case KeyboardRgbSensor.GpuTemp: parts.Add(L.F("GPU {0} °C", r)); break;
                    case KeyboardRgbSensor.MaxTemp: parts.Add(L.F("hottest {0} °C", r)); break;
                }
            }
            return string.Join(", ", parts.ToArray());
        }

        // Load 0..100 or °C, or null when the sensor gave nothing this time.
        private double? ReadRaw(KeyboardRgbSensor src)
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
                    return Max(cpu, gpu);
                }
                default:
                {
                    int? t = ReadTemp(src);
                    return t.HasValue ? t.Value : (double?)null;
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

        // Wave / Cycle with a follow colour run as a single-colour effect in that colour.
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
        private double? _last;         // last value, returned while the query is built again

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

        /// <summary>
        /// 0..100, or null (no counters on this PC, or no value yet; a failed build is tried again after RebuildMs).
        /// The sample that builds the query again has no value of its own: it returns the last one, so a follower of
        /// "the higher of CPU and GPU" does not drop to the CPU load every RebuildMs.
        /// </summary>
        public double? Read()
        {
            if (_q == IntPtr.Zero || unchecked((uint)(Environment.TickCount - _builtAt)) >= RebuildMs)
            {
                if (!Build()) _last = null;
                return _last;
            }
            _last = ReadNow();
            return _last;
        }

        private double? ReadNow()
        {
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
