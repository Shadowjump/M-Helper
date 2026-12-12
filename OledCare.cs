using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using MHelper.Hardware;

namespace MHelper
{
    /// <summary>
    /// OLED care: pixel shift while the PC is idle. After some minutes without mouse or keyboard input every
    /// visible window is moved by one pixel (left, up, right, down, back) every few seconds, so window edges
    /// and text do not sit on the same pixels. On the next input every window goes back to where it was.
    /// Plain Windows calls only: no firmware, EC or panel command. UI thread only.
    /// </summary>
    public sealed class OledCare : IDisposable
    {
        public const string KeyEnabled = "Oled.PixelShift";
        public const string KeyIdleMinutes = "Oled.PixelShiftIdleMin";
        public const string KeyWholeScreen = "Oled.PixelShiftScreen";   // experimental: move the picture, not the windows
        public const int DefaultIdleMinutes = 3;
        private const int StepSeconds = 3;
        private const int TestSeconds = 20;
        private const int TestStepPx = 10;

        public static readonly OledCare Shared = new OledCare();

        private struct RECT { public int Left, Top, Right, Bottom; }
        private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr wp, IntPtr lp, uint flags, uint ms, out IntPtr result);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
        [DllImport("magnification.dll")] private static extern bool MagInitialize();
        [DllImport("magnification.dll")] private static extern bool MagUninitialize();
        [DllImport("magnification.dll")] private static extern bool MagSetFullscreenTransform(float mag, int x, int y);
        [DllImport("magnification.dll")] private static extern bool MagGetFullscreenTransform(out float mag, out int x, out int y);
        private const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200, SWP_NOSENDCHANGING = 0x400;

        private sealed class Win
        {
            public int HomeX, HomeY;   // where the window was before we touched it
            public int SetX, SetY;     // where we last put it
            public bool Seen;
        }

        // Left, up, right, down, home: the same round MSI's OLED Care makes.
        private static readonly int[] StepDx = { 0, -1, 0, 1, 0 };
        private static readonly int[] StepDy = { 0, 0, -1, 0, 1 };

        private readonly Dictionary<IntPtr, Win> _wins = new Dictionary<IntPtr, Win>();
        private AppSettings _settings;
        private System.Windows.Forms.Timer _timer;
        private bool _shifting;
        private int _phase;
        private int _secsToStep;
        private int _testSecsLeft;
        private Action<string> _testDone;

        // Shown in the Hardware Report, so a tester can prove it ran.
        private DateTime _startedUtc;
        private int _activations, _steps, _restores, _pausedFullscreen;
        private int _lastMoved, _lastFailed, _maxMoved, _skippedBusy;
        private bool _heldOff;
        private int _lastRestoreBack, _lastRestoreLeft, _lastRestoreWrong;
        private DateTime _lastActivationUtc;
        private string _testResult = "not run";

        private OledCare() { }

        public bool Running { get { return _timer != null; } }
        public bool TestRunning { get { return _testSecsLeft > 0; } }
        /// <summary>Tests only: pretend the PC has been idle for this long (ms). Negative = ask Windows.</summary>
        internal long IdleOverrideMs = -1;

        /// <summary>Start / stop to match the saved setting (UI thread). Call once at startup and after a change.</summary>
        public void Update(AppSettings settings)
        {
            _settings = settings;
            bool want = settings != null && settings.GetExtraBool(KeyEnabled, false);
            if (want || TestRunning) EnsureTimer();
            else StopTimer();
        }

        private int IdleMinutes
        {
            get
            {
                int m = _settings != null ? _settings.GetExtraInt(KeyIdleMinutes, DefaultIdleMinutes) : DefaultIdleMinutes;
                return Math.Max(1, Math.Min(60, m));
            }
        }

        private bool Enabled { get { return _settings != null && _settings.GetExtraBool(KeyEnabled, false); } }

        private void EnsureTimer()
        {
            if (_timer != null) return;
            if (_startedUtc == default(DateTime)) _startedUtc = DateTime.UtcNow;
            _timer = new System.Windows.Forms.Timer { Interval = 1000 };
            _timer.Tick += delegate { Tick(); };
            _timer.Start();
        }

        private void StopTimer()
        {
            if (_timer == null) return;
            _timer.Stop(); _timer.Dispose(); _timer = null;
            if (_shifting) EndShift();
        }

        /// <summary>
        /// Shows the effect now: for 20 seconds every window moves by 10 pixels once a second, input or not,
        /// then everything goes back. <paramref name="done"/> gets a one-line result (UI thread).
        /// </summary>
        public void RunTest(Action<string> done)
        {
            if (TestRunning) return;
            if (_shifting) EndShift();
            _testDone = done;
            _testSecsLeft = TestSeconds;
            _phase = 0;
            _testMoved = 0; _testFailed = 0;
            _testScreen = WholeScreen;
            EnsureTimer();
            if (_testScreen) { ScreenStep(true); return; }
            Step(TestStepPx);
            _testMoved = _lastMoved; _testFailed = _lastFailed;
        }

        private int _testMoved, _testFailed;
        private bool _testScreen;

        internal void Tick()
        {
            if (TestRunning)
            {
                _testSecsLeft--;
                if (_testScreen)
                {
                    if (_testSecsLeft > 0) { ScreenStep(true); return; }
                    bool back = ScreenReset();
                    _testResult = string.Format(CultureInfo.InvariantCulture, "{0:HH:mm} UTC: whole screen, {1} of {2} steps accepted by Windows, reset {3}",
                        DateTime.UtcNow, _scrTestOk, TestSeconds, back ? "ok" : "FAILED");
                    Action<string> cbs = _testDone; _testDone = null;
                    string m = _scrTestOk == 0 ? L.T("Test done: Windows refused to move the screen.")
                        : L.T("Test done. Did the whole screen move, taskbar too?");
                    if (!Enabled) StopTimer();
                    if (cbs != null) { try { cbs(m); } catch { } }
                    return;
                }
                if (_testSecsLeft > 0) { Step(TestStepPx); _testMoved = Math.Max(_testMoved, _lastMoved); _testFailed = Math.Max(_testFailed, _lastFailed); return; }
                Restore();
                _testResult = string.Format(CultureInfo.InvariantCulture, "{0:HH:mm} UTC: {1} windows moved, {2} refused, {3} back in place, {4} not back",
                    DateTime.UtcNow, _testMoved, _testFailed, _lastRestoreBack, _lastRestoreWrong);
                Action<string> cb = _testDone; _testDone = null;
                string msg = _lastRestoreWrong == 0
                    ? L.F("Test done: {0} windows moved and all are back in place.", _testMoved)
                    : L.F("Test done: {0} windows moved, {1} did not go back.", _testMoved, _lastRestoreWrong);
                if (!Enabled) StopTimer();
                if (cb != null) { try { cb(msg); } catch { } }
                return;
            }

            if (!Enabled) { StopTimer(); return; }

            bool idle = IdleMs() >= IdleMinutes * 60000L;
            if (idle && !_shifting)
            {
                // A game or a fullscreen video moves its own picture, and a moved game window can drop out of fullscreen.
                if (FullscreenAppInFront()) { if (!_heldOff) { _heldOff = true; _pausedFullscreen++; } return; }
                _heldOff = false;
                _shifting = true;
                _activations++;
                _lastActivationUtc = DateTime.UtcNow;
                _phase = 0;
                _secsToStep = 0;
            }
            else if (!idle)
            {
                _heldOff = false;
                if (_shifting) EndShift();
                return;
            }
            if (!_shifting) return;

            if (_secsToStep > 0) { _secsToStep--; return; }
            _secsToStep = StepSeconds - 1;
            if (FullscreenAppInFront()) { EndShift(); _heldOff = true; _pausedFullscreen++; return; }
            if (WholeScreen) { if (_wins.Count > 0) Restore(); ScreenStep(false); }
            else { if (_scrActive) ScreenReset(); Step(1); }
        }

        private void EndShift()
        {
            _shifting = false;
            if (_scrActive) ScreenReset();
            if (_wins.Count > 0 || !WholeScreen) Restore();
        }

        private long IdleMs()
        {
            if (IdleOverrideMs >= 0) return IdleOverrideMs;
            var lii = new LASTINPUTINFO();
            lii.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!GetLastInputInfo(ref lii)) return 0;
            return unchecked((uint)Environment.TickCount - lii.dwTime);
        }

        private static bool FullscreenAppInFront()
        {
            int state;
            // 2 = a fullscreen app, 3 = fullscreen Direct3D, 4 = presentation mode
            if (SHQueryUserNotificationState(out state) != 0) return false;
            return state == 2 || state == 3 || state == 4;
        }

        /// <summary>Moves every visible window to the next place of the round.</summary>
        private void Step(int px)
        {
            _phase = (_phase + 1) % StepDx.Length;
            int dx = StepDx[_phase] * px, dy = StepDy[_phase] * px;
            int moved = 0, failed = 0;
            foreach (Win w in _wins.Values) w.Seen = false;

            foreach (IntPtr h in VisibleWindows())
            {
                RECT r;
                if (!GetWindowRect(h, out r) || r.Right == r.Left || r.Bottom == r.Top) continue;
                Win w;
                if (!_wins.TryGetValue(h, out w))
                {
                    w = new Win { HomeX = r.Left, HomeY = r.Top };
                    _wins[h] = w;
                }
                else if (r.Left != w.SetX || r.Top != w.SetY)
                {
                    // Something else moved it since our last step: that place is its new home.
                    w.HomeX = r.Left; w.HomeY = r.Top;
                }
                w.Seen = true;
                int x = w.HomeX + dx, y = w.HomeY + dy;
                if (Move(h, x, y)) moved++; else failed++;
                // What Windows really did (a maximized or snapped window may not move): compare against that later.
                if (GetWindowRect(h, out r)) { w.SetX = r.Left; w.SetY = r.Top; } else { w.SetX = x; w.SetY = y; }
            }

            var gone = new List<IntPtr>();
            foreach (KeyValuePair<IntPtr, Win> kv in _wins) if (!kv.Value.Seen) gone.Add(kv.Key);
            foreach (IntPtr h in gone) _wins.Remove(h);   // closed or hidden meanwhile: nothing to put back

            _steps++;
            _lastMoved = moved; _lastFailed = failed;
            if (moved > _maxMoved) _maxMoved = moved;
        }

        /// <summary>Puts every window we moved back where it was, unless something else moved it meanwhile.</summary>
        private void Restore()
        {
            int back = 0, left = 0, wrong = 0;
            foreach (KeyValuePair<IntPtr, Win> kv in _wins)
            {
                IntPtr h = kv.Key; Win w = kv.Value;
                RECT r;
                if (!IsWindow(h) || !GetWindowRect(h, out r)) continue;
                if (r.Left != w.SetX || r.Top != w.SetY) { left++; continue; }   // the user or the app moved it: leave it
                if (r.Left != w.HomeX || r.Top != w.HomeY) { if (!Answers(h)) { wrong++; continue; } Move(h, w.HomeX, w.HomeY); }
                if (GetWindowRect(h, out r) && r.Left == w.HomeX && r.Top == w.HomeY) back++; else wrong++;
            }
            _wins.Clear();
            _phase = 0;
            _restores++;
            _lastRestoreBack = back; _lastRestoreLeft = left; _lastRestoreWrong = wrong;
        }

        private static bool Answers(IntPtr h)
        {
            IntPtr res;
            return !IsHungAppWindow(h) && SendMessageTimeout(h, 0 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero, 0x2 /* SMTO_ABORTIFHUNG */, 100, out res) != IntPtr.Zero;
        }

        private static bool Move(IntPtr h, int x, int y)
        {
            return SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_NOSENDCHANGING);
        }

        private List<IntPtr> VisibleWindows()
        {
            var list = new List<IntPtr>();
            var sb = new StringBuilder(64);
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (!IsWindowVisible(h) || IsIconic(h)) return true;
                sb.Length = 0;
                GetClassName(h, sb, sb.Capacity);
                string cls = sb.ToString();
                // The desktop and the taskbar place themselves; Windows puts them straight back.
                if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd") return true;
                // "Visible" but not on screen (a suspended Store app, another virtual desktop): nothing to protect.
                int cloaked;
                if (DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out cloaked, 4) == 0 && cloaked != 0) return true;
                // Moving a window waits for its program. One that does not answer would freeze M-Helper: leave it.
                if (!Answers(h)) { _skippedBusy++; return true; }
                list.Add(h);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public void Dispose()
        {
            StopTimer();
            if (_wins.Count > 0) Restore();
            if (_scrActive) ScreenReset();
            if (_magInit) { try { MagUninitialize(); } catch { } _magInit = false; }
        }

        // ---------------------------------------------------------------- whole screen (experimental)
        // Windows' magnifier can slide the whole picture, taskbar and wallpaper included, but only while it is
        // zoomed in: at exactly 1.0 it ignores the offsets. So the picture is enlarged by about 0.2 %, just
        // enough to slide it 4 pixels each way, and the offsets walk left, up, right, down around the middle.
        // The mouse is not re-mapped while zoomed, which is why this only runs while nobody is at the PC.
        // Windows drops the zoom by itself when M-Helper exits or is killed.

        private const int ScreenOrbitPx = 2;      // real use: +-2 px around the middle
        private const int ScreenTestOrbitPx = 20; // test button: +-20 px, easy to see
        private bool _magInit, _scrActive;
        private int _scrSteps, _scrRefused, _scrResets, _scrTestOk;
        private string _scrLast = "never set";

        private bool WholeScreen { get { return _settings != null && _settings.GetExtraBool(KeyWholeScreen, false); } }

        private bool ScreenStep(bool test)
        {
            int orbit = test ? ScreenTestOrbitPx : ScreenOrbitPx;
            System.Drawing.Rectangle b = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            // Room to slide 2 * orbit pixels on the tighter axis: size - size / zoom >= 2 * orbit.
            int smaller = Math.Min(b.Width, b.Height);
            if (smaller <= orbit * 4) return false;
            float zoom = (float)smaller / (smaller - 2 * orbit);
            if (_phase == 0 && !_scrActive) _scrTestOk = 0;
            _phase = (_phase + 1) % StepDx.Length;
            int x = orbit + StepDx[_phase] * orbit, y = orbit + StepDy[_phase] * orbit;
            bool ok = false;
            try
            {
                if (!_magInit) _magInit = MagInitialize();
                ok = _magInit && MagSetFullscreenTransform(zoom, x, y);
            }
            catch (Exception ex) { _scrLast = "error: " + ex.GetType().Name; }
            _steps++; _scrSteps++;
            if (ok)
            {
                _scrActive = true;
                if (test) _scrTestOk++;
                _scrLast = string.Format(CultureInfo.InvariantCulture, "zoom {0:0.0000}, offset {1},{2} on {3}x{4}; Windows reads back {5}", zoom, x, y, b.Width, b.Height, ScreenReadBack());
            }
            else { _scrRefused++; if (!_scrLast.StartsWith("error", StringComparison.Ordinal)) _scrLast = _magInit ? "Windows refused the last step" : "the magnifier could not be started"; }
            return ok;
        }

        private bool ScreenReset()
        {
            bool ok = false;
            try { ok = _magInit && MagSetFullscreenTransform(1.0f, 0, 0); } catch { }
            _scrActive = false;
            _phase = 0;
            _scrResets++;
            if (!ok) _scrRefused++;
            return ok;
        }

        private static string ScreenReadBack()
        {
            float m; int x, y;
            try { if (MagGetFullscreenTransform(out m, out x, out y)) return string.Format(CultureInfo.InvariantCulture, "{0:0.0000} {1},{2}", m, x, y); } catch { }
            return "nothing";
        }

        /// <summary>Tests only: what Windows says the screen transform is right now.</summary>
        internal static string ScreenNow() { try { MagInitialize(); } catch { } return ScreenReadBack(); }

        // ---------------------------------------------------------------- Hardware Report

        /// <summary>Panel IDs of the connected displays, e.g. "SDC4191". Read-only.</summary>
        public static List<string> DescribePanels()
        {
            var ids = new List<string>();
            try
            {
                using (var s = new ManagementObjectSearcher("root\\wmi", "SELECT InstanceName FROM WmiMonitorID WHERE Active = TRUE"))
                using (ManagementObjectCollection col = s.Get())
                    foreach (ManagementBaseObject o in col)
                    {
                        // DISPLAY\SDC4191\4&12345&0&UID8388688_0 -> SDC4191 (the rest is a device instance id: not printed)
                        string[] parts = Convert.ToString(o["InstanceName"], CultureInfo.InvariantCulture).Split('\\');
                        if (parts.Length >= 2 && !ids.Contains(parts[1].ToUpperInvariant())) ids.Add(parts[1].ToUpperInvariant());
                        o.Dispose();
                    }
            }
            catch { }
            return ids;
        }

        public void WriteReport(TextWriter w, AppSettings settings)
        {
            List<string> panels = DescribePanels();
            w.WriteLine("  Display(s)    : {0}", panels.Count == 0 ? "not read" : string.Join(", ", panels.ToArray()));
            AppSettings s = settings ?? _settings;
            if (s == null) { w.WriteLine("  Pixel shift   : not running in this process (save the report from the tray icon of the running M-Helper)"); return; }
            w.WriteLine("  Pixel shift   : {0} ({3}), after {1} min idle, one step every {2} s",
                s.GetExtraBool(KeyEnabled, false) ? "ON" : "OFF", Math.Max(1, Math.Min(60, s.GetExtraInt(KeyIdleMinutes, DefaultIdleMinutes))), StepSeconds,
                s.GetExtraBool(KeyWholeScreen, false) ? "whole screen, experimental" : "windows");
            if (_startedUtc == default(DateTime))
            {
                w.WriteLine("  This run      : pixel shift has not run in this M-Helper process (save the report from the tray icon of the running M-Helper)");
                return;
            }
            w.WriteLine("  Watching since: {0:yyyy-MM-dd HH:mm} UTC ({1} min ago), timer {2}", _startedUtc,
                (int)(DateTime.UtcNow - _startedUtc).TotalMinutes, Running ? "running" : "stopped");
            w.WriteLine("  Idle now      : {0} s{1}", IdleMs() / 1000, _shifting ? " (shifting right now)" : "");
            w.WriteLine("  Kicked in     : {0} time(s){1}", _activations,
                _activations > 0 ? string.Format(CultureInfo.InvariantCulture, ", last at {0:HH:mm} UTC", _lastActivationUtc) : "");
            w.WriteLine("  Steps         : {0} (last step: {1} windows moved, {2} refused; most in one step: {3}; skipped because the program did not answer: {4})", _steps, _lastMoved, _lastFailed, _maxMoved, _skippedBusy);
            w.WriteLine("  Put back      : {0} time(s) (last: {1} back in place, {2} moved by something else, {3} NOT back)",
                _restores, _lastRestoreBack, _lastRestoreLeft, _lastRestoreWrong);
            w.WriteLine("  Held off      : {0} time(s) because a fullscreen app was in front", _pausedFullscreen);
            w.WriteLine("  Whole screen  : {0} step(s), {1} refused, {2} reset(s); last: {3}", _scrSteps, _scrRefused, _scrResets, _scrLast);
            w.WriteLine("  Test button   : {0}", _testResult);
        }
    }
}
