using System;
using System.Threading;
using MHelper.Hardware;

namespace MHelper
{
    /// <summary>
    /// Single-colour EC keyboard backlight that follows the CPU temperature (GitHub #26): dimmest while the CPU is cool,
    /// brightest when it is hot. Writes only when the temperature reaches another step, so a level set with the laptop's own
    /// key or --kbdlight stays until then. The level from before comes back when it stops.
    /// </summary>
    internal sealed class KeyboardLightFollow : IDisposable
    {
        public const string KeyOn = "KbdLight.Follow", KeyLow = "KbdLight.LowC", KeyHigh = "KbdLight.HighC", KeyOff = "KbdLight.OffWhenCool";
        public const int DefaultLowC = 45, DefaultHighC = 85, MinC = 30, MaxC = 100, MinRangeC = 5;
        private const int PollMs = 2000;
        private const int MinGapMs = 4000;      // between two changes, so a jumpy load does not make the keys flicker
        private const int BackC = 3;            // a step is left only this far below where it began
        private const double Smoothing = 0.5;   // weight of a new reading (a short spike moves it half way)

        private readonly AppSettings _settings;
        private readonly Func<int?> _readTemp;
        private readonly Func<int?> _readLevel;
        private readonly Func<int, bool> _setLevel;
        private readonly object _gate = new object();   // start / stop / one sample at a time
        private Timer _timer;
        private double? _temp;
        private int _step = -1;       // level for the current temperature, -1 = not known yet
        private int _written = -1;    // level we set last, -1 = none
        private int? _before;         // level from before we started
        private volatile int _shownTemp = -1;
        private int _notBefore;       // Environment.TickCount of the next allowed change
        internal int GapMs = MinGapMs, SampleMs = PollMs;   // tests only: shorter

        internal KeyboardLightFollow(AppSettings settings, Func<int?> readTemp, Func<int?> readLevel, Func<int, bool> setLevel)
        {
            _settings = settings; _readTemp = readTemp; _readLevel = readLevel; _setLevel = setLevel;
        }

        public KeyboardLightFollow(MsiAcpi acpi, AppSettings settings)
            : this(settings, () => CpuTemp(acpi), acpi.ReadKbdBacklightLevel, acpi.SetKbdBacklightLevel) { }

        private static int? CpuTemp(MsiAcpi acpi)
        {
            byte? v = acpi.ReadEc(MsiAcpi.RegCpuTemp);
            return v.HasValue && v.Value > 0 && v.Value <= 120 ? v.Value : (int?)null;
        }

        public bool Running { get { lock (_gate) return _timer != null; } }

        /// <summary>Smoothed CPU temperature the light follows now, or null.</summary>
        public int? ShownTempC { get { int t = _shownTemp; return t < 0 ? (int?)null : t; } }

        public static void GetRange(AppSettings s, out int lowC, out int highC, out bool offWhenCool)
        {
            lowC = Math.Max(MinC, Math.Min(MaxC - MinRangeC, s.GetExtraInt(KeyLow, DefaultLowC)));
            highC = Math.Max(lowC + MinRangeC, Math.Min(MaxC, s.GetExtraInt(KeyHigh, DefaultHighC)));
            offWhenCool = s.GetExtraBool(KeyOff, false);
        }

        /// <summary>
        /// Level for a temperature: the dimmest (Off or Low) below lowC, High from highC, the ones between in equal parts.
        /// prev (-1 = none) is kept until the temperature is BackC below the point where it began.
        /// </summary>
        internal static int LevelFor(double tempC, int lowC, int highC, bool offWhenCool, int prev)
        {
            int min = offWhenCool ? 0 : 1, max = MsiAcpi.KbdBacklightMaxLevel;
            int level = min;
            for (int k = min + 1; k <= max; k++)
            {
                double from = lowC + (highC - lowC) * (k - min - 1) / (double)(max - min - 1);
                if (tempC >= (prev >= k ? from - BackC : from)) level = k;
            }
            return level;
        }

        /// <summary>Start or stop to match the settings. Safe to call often.</summary>
        public void Update(bool allowed)
        {
            bool want = allowed && _settings.GetExtraBool(KeyOn, false);
            lock (_gate)
            {
                if (want && _timer == null)
                {
                    _temp = null; _step = -1; _written = -1; _shownTemp = -1;
                    _before = _readLevel();
                    _notBefore = Environment.TickCount;
                    _timer = new Timer(delegate { Tick(); }, null, Math.Min(300, SampleMs), SampleMs);
                }
                else if (!want && _timer != null) StopLocked();
            }
        }

        /// <summary>Set the level again, no sooner than delayMs (changed settings, or after sleep: the EC may have its own).</summary>
        public void Resend(int delayMs) { lock (_gate) { _step = -1; _temp = null; _notBefore = Environment.TickCount + delayMs; } }

        private void StopLocked()
        {
            _timer.Dispose();
            _timer = null;
            _shownTemp = -1;
            // Not when the level was changed by hand meanwhile.
            if (_written >= 0 && _before.HasValue && _before.Value != _written && _readLevel() == _written) _setLevel(_before.Value);
            _written = -1;
        }

        private void Tick()
        {
            if (!Monitor.TryEnter(_gate)) return;
            try
            {
                if (_timer == null) return;
                int? t = _readTemp();
                if (!t.HasValue) return;
                _temp = _temp.HasValue ? _temp.Value + (t.Value - _temp.Value) * Smoothing : t.Value;
                _shownTemp = (int)Math.Round(_temp.Value);
                int low, high; bool off;
                GetRange(_settings, out low, out high, out off);
                int level = LevelFor(_temp.Value, low, high, off, _step);
                if (level == _step || unchecked(Environment.TickCount - _notBefore) < 0) return;
                if (_readLevel() != level && !_setLevel(level)) return;   // tried again on the next sample
                _step = level;
                _written = level;
                _notBefore = Environment.TickCount + GapMs;
            }
            catch { }
            finally { Monitor.Exit(_gate); }
        }

        public void Dispose() { lock (_gate) if (_timer != null) StopLocked(); }
    }
}
