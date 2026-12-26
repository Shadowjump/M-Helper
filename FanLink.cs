using System;
using System.Threading;
using MHelper.Hardware;

namespace MHelper
{
    internal enum FanLinkState { Unknown, Linked, Separate, Single }

    /// <summary>
    /// Whether the firmware drives the CPU and GPU fans separately (two sliders) or ties them together (one slider).
    /// Some MSI laptops (shared heatpipes, e.g. Vector A18 HX) make both fans follow the higher of the two settings;
    /// others (e.g. Vector 16 HX) run each fan on its own. Nothing in the EC map tells them apart, so M-Helper checks:
    /// CPU fan low + GPU fan high for ~15 s. If the CPU fan speeds up with the GPU fan, they are linked.
    /// A GPU fan that stays at 0 RPM while the CPU fan runs: one shared fan (e.g. Cyborg 15 B13WGKG), one slider.
    /// Result is saved per EC firmware: Fan.Link=Linked|Separate|Single, Fan.LinkFw=&lt;EC firmware&gt;.
    /// </summary>
    internal static class FanLink
    {
        public const string KeyLink = "Fan.Link";
        public const string KeyLinkFw = "Fan.LinkFw";
        public const string KeyLock = "Fan.Lock";             // separate fans: both sliders move together
        public const string KeyCurveLock = "Fan.CurveLock";   // separate fans: GPU curve = CPU curve
        public const string KeyFollowHotter = "Fan.FollowHotter";
        public const int CheckSeconds = 15;
        public const string KeyLinkTried = "Fan.LinkTried";

        /// <summary>True while the check runs: nothing else may write the fan tables.</summary>
        public static volatile bool CheckRunning;

        public static FanLinkState Get(AppSettings s, MsiAcpi acpi)
        {
            string fw = acpi != null ? (acpi.EcFirmware ?? "") : "";
            if (fw.Length == 0 || s.GetExtra(KeyLinkFw, "") != Fw12(fw)) return FanLinkState.Unknown;
            string v = s.GetExtra(KeyLink, "");
            if (v == "Linked") return FanLinkState.Linked;
            if (v == "Separate") return FanLinkState.Separate;
            if (v == "Single") return FanLinkState.Single;
            return FanLinkState.Unknown;
        }

        public static void Set(AppSettings s, MsiAcpi acpi, FanLinkState st)
        {
            if (st == FanLinkState.Unknown) return;
            s.SetExtra(KeyLink, st.ToString());
            s.SetExtra(KeyLinkFw, Fw12(acpi != null ? acpi.EcFirmware ?? "" : ""));
        }

        // Ini values must be letters/digits/._- : keep the stable firmware id only (e.g. "182LEMS1.113").
        public static string FwId(MsiAcpi acpi) { return Fw12(acpi != null ? acpi.EcFirmware ?? "" : ""); }

        private static string Fw12(string fw)
        {
            string f = fw.Length >= 12 ? fw.Substring(0, 12) : fw;
            var sb = new System.Text.StringBuilder();
            foreach (char c in f) if (char.IsLetterOrDigit(c) || c == '.') sb.Append(c);
            return sb.ToString();
        }

        /// <summary>
        /// Rpm change of each fan while the CPU fan is set low and the GPU fan high.
        /// Linked fans: the CPU fan speeds up too (measured on Vector A18 HX: +800 vs +1413 rpm in 12 s, ratio 0.57).
        /// Separate fans: the CPU fan stays put or slows down (ratio about 0 or below).
        /// One fan: the GPU fan never showed a speed (gpuRpmSeen = highest reading of the whole check) although it was set
        /// to 100 %, while the CPU fan runs. Without a running CPU fan the readings prove nothing.
        /// </summary>
        public static FanLinkState Classify(int cpuRpm0, int gpuRpm0, int cpuRpm1, int gpuRpm1, int gpuRpmSeen)
        {
            if (gpuRpm0 == 0 && gpuRpm1 == 0 && gpuRpmSeen == 0 && cpuRpm1 >= 500) return FanLinkState.Single;
            int dGpu = gpuRpm1 - gpuRpm0, dCpu = cpuRpm1 - cpuRpm0;
            if (dGpu < 400) return FanLinkState.Unknown;   // GPU fan didn't react enough (already fast?)
            double ratio = (double)dCpu / dGpu;
            return ratio < 0.25 ? FanLinkState.Separate : FanLinkState.Linked;
        }

        /// <summary>Runs the check (blocking, ~15 s, call off the UI thread) and puts the fans back as they were.</summary>
        private static int _checkBusy;   // one check at a time, also from a reopened Fans + Power window

        /// <param name="testStarts">Gets the state to go back to (UndoInterruptedCheck) right before the test speeds are written.</param>
        public static FanLinkState Check(MsiAcpi acpi, Action<int> secondsLeft, Action<string> testStarts, out string message)
        {
            if (Interlocked.CompareExchange(ref _checkBusy, 1, 0) != 0) { message = L.T("Checking the fans"); return FanLinkState.Unknown; }
            try { return CheckOnce(acpi, secondsLeft, testStarts, out message); }
            finally { Volatile.Write(ref _checkBusy, 0); }
        }

        private static FanLinkState CheckOnce(MsiAcpi acpi, Action<int> secondsLeft, Action<string> testStarts, out string message)
        {
            message = "";
            if (acpi == null || !acpi.CanWrite) { message = L.T("EC writes are locked."); return FanLinkState.Unknown; }
            int c0, g0, duty;
            FanMode mode;
            bool cb;
            // Unknown mode: there would be nothing safe to restore afterwards.
            if (!acpi.TryReadFanLiveState(out c0, out g0, out duty, out mode, out cb) || mode == FanMode.Unknown) { message = L.T("Could not read the fans."); return FanLinkState.Unknown; }
            if (cb) { message = L.T("Turn off Cooler Boost first, then check again."); return FanLinkState.Unknown; }
            FanTables before;
            if (!acpi.TryReadFanTables(out before)) { message = L.T("Could not read the fan tables."); return FanLinkState.Unknown; }

            int c1 = c0, g1 = g0, gSeen = g0;
            bool restoreOk = false;
            CheckRunning = true;
            try
            {
                if (testStarts != null) testStarts((int)mode + ";" + Join(before.CpuSpeeds) + ";" + Join(before.GpuSpeeds));
                FanApplyResult r = acpi.ApplyCustomFanSpeeds(Flat(20), Flat(100));
                if (!r.Ok) { message = r.Message; return FanLinkState.Unknown; }
                for (int s = CheckSeconds; s > 0; s--)
                {
                    if (secondsLeft != null) { try { secondsLeft(s); } catch { } }
                    Thread.Sleep(1000);
                    // Still 0 near the end: look every second, so one bad reading can't pass for a missing GPU fan.
                    int cs, gs;
                    if (s <= 5 && gSeen == 0 && acpi.TryReadFanRpms(out cs, out gs)) gSeen = Math.Max(gSeen, gs);
                }
                int d2; FanMode m2; bool cb2;
                // A failed read (0 RPM), Cooler Boost turned on meanwhile (both fans to max) or a mode change would make
                // separate fans look linked: no verdict then.
                if (!acpi.TryReadFanLiveState(out c1, out g1, out d2, out m2, out cb2) || cb2 || m2 != FanMode.Advanced)
                {
                    message = L.T("The fans changed during the check (Cooler Boost or a mode switch). Check again.");
                    return FanLinkState.Unknown;
                }
            }
            finally
            {
                // Put everything back exactly as it was (the tables read above, not stock/default tables).
                // CheckRunning stays set until then so a follower tick cannot write in between.
                string restoreErr = L.T("Failed to switch back to automatic fan control.");
                try
                {
                    if (mode == FanMode.Advanced)
                    {
                        // Not the apply's own Message: its "original curve restored" would mean the 20/100 test tables.
                        restoreErr = L.T("Failed to apply custom fan curve and rollback was incomplete — click 'Switch Back to Auto'.");
                        restoreOk = acpi.ApplyCustomFanSpeeds(before.CpuSpeeds, before.GpuSpeeds).Ok;
                    }
                    else restoreOk = acpi.RestoreAutoFanMode(mode, before.CpuSpeeds, before.GpuSpeeds);
                }
                catch { }
                CheckRunning = false;
                if (!restoreOk) message = restoreErr;
            }
            if (!restoreOk) return FanLinkState.Unknown;

            FanLinkState st = Classify(c0, g0, c1, g1, gSeen);
            message = L.F("CPU fan {0}→{1} rpm, GPU fan {2}→{3} rpm. {4}", c0, c1, g0, g1,
                      st == FanLinkState.Separate ? L.T("Your fans can be set separately.")
                       : st == FanLinkState.Linked ? L.T("Your fans are linked by the firmware, so one slider controls both.")
                       : st == FanLinkState.Single ? L.T("Only one fan reports a speed, so one slider controls it.")
                       : L.T("The GPU fan barely sped up. Try again when the laptop is cool and quiet."));
            return st;
        }

        /// <summary>Fan mode and tables from before a running check ("mode;7 CPU speeds;7 GPU speeds"); removed when it ends.</summary>
        public const string KeyCheckBefore = "Fan.CheckBefore";

        private static string Join(int[] a)
        {
            return string.Join(",", Array.ConvertAll(a, v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        private static bool Split(string s, out int[] a)
        {
            string[] p = s.Split(',');
            a = new int[7];
            if (p.Length != 7) return false;
            for (int i = 0; i < 7; i++)
                if (!int.TryParse(p[i], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out a[i]) || a[i] < 0 || a[i] > 255) return false;
            return true;
        }

        /// <summary>
        /// Puts back what a check saved, only while its test speeds are still what the EC runs (a restart or the firmware may
        /// have replaced them). True when nothing had to be done or it worked.
        /// </summary>
        public static bool UndoInterruptedCheck(MsiAcpi acpi, string saved)
        {
            string[] p = saved.Split(';');
            int mode;
            int[] cpu, gpu;
            if (p.Length != 3 || !int.TryParse(p[0], out mode) || !Split(p[1], out cpu) || !Split(p[2], out gpu)) return true;
            byte? now = acpi.ReadEc(MsiAcpi.RegFanMode);
            FanTables t;
            if (!now.HasValue || now.Value != (byte)FanMode.Advanced || !acpi.TryReadFanTables(out t)) return true;
            int[] testCpu = acpi.FanSpeedsAsWritten(Flat(20)), testGpu = acpi.FanSpeedsAsWritten(Flat(100));
            for (int i = 0; i < 7; i++) if (t.CpuSpeeds[i] != testCpu[i] || t.GpuSpeeds[i] != testGpu[i]) return true;
            if (mode == (int)FanMode.Advanced) return acpi.ApplyCustomFanSpeeds(cpu, gpu).Ok;
            return acpi.RestoreAutoFanMode(mode == (int)FanMode.Silent ? FanMode.Silent : FanMode.Auto, cpu, gpu);
        }

        public static int[] Flat(int v)
        {
            int[] r = new int[7];
            for (int i = 0; i < 7; i++) r[i] = v;
            return r;
        }

        public static bool IsFlat(int[] a)
        {
            if (a == null || a.Length != 7) return true;
            for (int i = 1; i < 7; i++) if (a[i] != a[0]) return false;
            return true;
        }

        /// <summary>
        /// A manual speed as saved: Flat(p) after the safety floor, i.e. a[i] == Max(a[0], MinSafeFanFloor[i])
        /// (30% is saved as 30,30,30,30,40,50,60). A drawn curve of exactly that shape also counts.
        /// </summary>
        public static bool IsManualSpeed(int[] a)
        {
            if (IsFlat(a)) return true;
            for (int i = 1; i < 7; i++) if (a[i] != Math.Max(a[0], MsiAcpi.MinSafeFanFloor[i])) return false;
            return true;
        }

        /// <summary>Speed the EC uses at temp t: slot 0 below T0, slot i (1..6) from T(i-1) up.</summary>
        public static int StepDuty(int[] speeds, int[] temps, int t)
        {
            return speeds[StepIndex(temps, t)];
        }

        public static int StepIndex(int[] temps, int t)
        {
            int idx = 0;
            for (int i = 0; i < 6; i++) if (t >= temps[i]) idx = i + 1;
            return idx;
        }

        /// <summary>
        /// Like StepIndex, but only steps down once t is HystC below the step's threshold. The EC holds a fan step until
        /// the temp drops a few degrees under it; without this the other fan dropped while this one stayed up (tomek #1).
        /// </summary>
        public static int StepIndexSticky(int[] temps, int t, int prevIdx, int hystC)
        {
            int idx = StepIndex(temps, t);
            if (prevIdx > idx && prevIdx >= 1 && prevIdx <= 6)
            {
                int down = StepIndex(temps, t + hystC);
                idx = Math.Max(idx, Math.Min(prevIdx, down));
            }
            return idx;
        }
    }

    /// <summary>
    /// "Both fans follow the hotter chip" (separate fans + custom curve only): every 2 s, works out what each curve wants
    /// for its own chip and raises the other fan's curve to at least that speed. Only writes when the floor changes.
    /// A raise needs RaiseAfterTicks samples in a row (~4-6 s of heat), so a short spike leaves the other fan alone;
    /// each chip's own fan still follows its own curve in the EC at once.
    /// If M-Helper stops, the tables keep a floor no higher than what the hotter chip needed; the EC still ramps up with temps.
    /// </summary>
    internal sealed class FanFollowHotter : IDisposable
    {
        private readonly MsiAcpi _acpi;
        private readonly AppSettings _settings;
        private volatile System.Threading.Timer _timer;
        private int _busy;
        private int _lastFloor = -1;
        private int _lowerTicks;
        private int _raiseTicks;
        private int[] _cpuTemps, _gpuTemps;
        private int[] _lastCpu, _lastGpu;
        private int _n;
        private int _cpuIdx = -1, _gpuIdx = -1;
        private const int HystC = 6;          // °C a chip must cool below a step before its fan counts as stepped down
        private const int LowerAfterTicks = 8; // ~16 s of a lower floor before slowing the other fan
        private const int RaiseAfterTicks = 3; // 3 samples in a row (~4-6 s) before speeding the other fan up (tomek #1:
                                               // a 2 s spike made both fans ramp after the temp was already back down)
        public FanFollowHotter(MsiAcpi acpi, AppSettings settings) { _acpi = acpi; _settings = settings; }

        public bool Running { get { return _timer != null; } }

        private bool Wanted(out CustomFanSettings fs)
        {
            fs = _settings.GetCustomFanSettings();
            return _acpi != null && _acpi.CanWrite &&
                   _settings.GetExtraBool(FanLink.KeyFollowHotter, false) &&
                   FanLink.Get(_settings, _acpi) == FanLinkState.Separate &&
                   fs.Enabled && fs.CpuSpeeds != null && fs.GpuSpeeds != null &&
                   !(FanLink.IsManualSpeed(fs.CpuSpeeds) && FanLink.IsManualSpeed(fs.GpuSpeeds));
        }

        /// <summary>Start or stop to match the settings. Safe to call often.</summary>
        public void Update()
        {
            CustomFanSettings fs;
            bool want = Wanted(out fs);
            if (want && _timer == null)
            {
                _lastFloor = -1; _cpuTemps = null; _gpuTemps = null; _cpuIdx = -1; _gpuIdx = -1; _lowerTicks = 0; _raiseTicks = 0;
                _timer = new System.Threading.Timer(delegate { Tick(); }, null, 500, 2000);
            }
            else if (!want && _timer != null)
            {
                Stop(true);
            }
        }

        /// <summary>Stops without putting the plain curves back (the caller writes new ones); Update starts it fresh.</summary>
        public void Pause() { Stop(false); }

        private void Stop(bool restoreBase)
        {
            System.Threading.Timer t = _timer;
            _timer = null;
            if (t != null) t.Dispose();
            // A tick may be mid-way through its EC calls: let it finish first, or it would write its raised
            // tables after the plain curves are put back below.
            for (int i = 0; i < 150 && Volatile.Read(ref _busy) != 0; i++) Thread.Sleep(20);
            if (restoreBase && _lastFloor > 0)
            {
                CustomFanSettings fs = _settings.GetCustomFanSettings();
                try
                {
                    // Tables only: must not turn Cooler Boost off or change the fan mode (writes nothing outside Advanced).
                    if (fs.Enabled && fs.CpuSpeeds != null && fs.GpuSpeeds != null) _acpi.WriteCustomFanTables(fs.CpuSpeeds, fs.GpuSpeeds);
                }
                catch { }
            }
            _lastFloor = -1;
        }

        private void Tick()
        {
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
            try
            {
                CustomFanSettings fs;
                if (_timer == null || FanLink.CheckRunning || !Wanted(out fs)) return;
                int c, g, d; FanMode m; bool cb;
                if (!_acpi.TryReadFanLiveState(out c, out g, out d, out m, out cb) || cb || m != FanMode.Advanced) return;
                if (_cpuTemps == null)
                {
                    FanTables t;
                    if (!_acpi.TryReadFanTables(out t)) return;
                    _cpuTemps = t.CpuTemps; _gpuTemps = t.GpuTemps;
                }
                byte? ct = _acpi.ReadEc(MsiAcpi.RegCpuTemp), gt = _acpi.ReadEc(MsiAcpi.RegGpuTemp);
                if (!ct.HasValue || !gt.HasValue || ct.Value == 0 || ct.Value > 120 || gt.Value > 120) return;

                // What each fan really runs at: its own (sanitized) curve at its chip's step, with the EC's hysteresis.
                _cpuIdx = FanLink.StepIndexSticky(_cpuTemps, ct.Value, _cpuIdx, HystC);
                _gpuIdx = FanLink.StepIndexSticky(_gpuTemps, gt.Value, _gpuIdx, HystC);
                int floor = Math.Max(MsiAcpi.SanitizeFanSpeeds(fs.CpuSpeeds)[_cpuIdx],
                                     MsiAcpi.SanitizeFanSpeeds(fs.GpuSpeeds)[_gpuIdx]);
                if (floor == _lastFloor)
                {
                    _lowerTicks = 0; _raiseTicks = 0;
                    // Every ~10 s make sure nothing (wake, mode change) replaced our tables.
                    if (++_n % 5 != 0 || TablesMatch()) return;
                    _lastFloor = -1;
                }
                if (!FloorChangeDue(_lastFloor, floor, ref _lowerTicks, ref _raiseTicks)) return;

                int[] cpu = new int[7], gpu = new int[7];
                for (int i = 0; i < 7; i++)
                {
                    cpu[i] = Math.Max(fs.CpuSpeeds[i], floor);
                    gpu[i] = Math.Max(fs.GpuSpeeds[i], floor);
                }
                if (_timer == null || FanLink.CheckRunning) return;   // stopped, or the fan check began, during the reads above
                // Tables only, and only while the EC is still in Advanced (checked inside the same EC lock): a Cooler Boost
                // or Auto / Silent switch made during the reads above is never undone by this write.
                if (_acpi.WriteCustomFanTables(cpu, gpu, () => _timer != null && !FanLink.CheckRunning)) { _lastFloor = floor; _lastCpu = _acpi.FanSpeedsAsWritten(cpu); _lastGpu = _acpi.FanSpeedsAsWritten(gpu); }
            }
            catch { }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        /// <summary>
        /// Whether a new floor (different from lastFloor, or lastFloor -1 = nothing written yet) should be written now.
        /// Lower: after LowerAfterTicks samples in a row. Higher: after RaiseAfterTicks in a row.
        /// </summary>
        internal static bool FloorChangeDue(int lastFloor, int floor, ref int lowerTicks, ref int raiseTicks)
        {
            if (lastFloor >= 0 && floor < lastFloor)
            {
                raiseTicks = 0;
                if (++lowerTicks < LowerAfterTicks) return false;
            }
            else if (lastFloor >= 0 && floor > lastFloor)
            {
                lowerTicks = 0;
                if (++raiseTicks < RaiseAfterTicks) return false;
            }
            lowerTicks = 0; raiseTicks = 0;
            return true;
        }

        private bool TablesMatch()
        {
            if (_lastCpu == null || _lastGpu == null) return true;
            FanTables t;
            if (!_acpi.TryReadFanTables(out t)) return true;
            for (int i = 0; i < 7; i++)
                if (t.CpuSpeeds[i] != _lastCpu[i] || t.GpuSpeeds[i] != _lastGpu[i]) return false;
            return true;
        }

        public void Dispose() { Stop(true); }
    }
}
