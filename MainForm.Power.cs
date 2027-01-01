using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    // Per-mode settings (fan curve + CPU limits follow the performance mode) and
    // automatic battery / plugged-in switching (performance mode + built-in screen refresh rate).
    public sealed partial class MainForm
    {
        private ShiftMode _lastShift = ShiftMode.Unknown;
        private System.Windows.Forms.Timer _modeWatch;
        private int _lastAc = -1;              // -1 unknown, 0 battery, 1 plugged in
        private int _modeWatchBusy;
        private FanFollowHotter _fanFollow;
        private KeyboardRgbLive _rgbLive;
        private KeyboardLightFollow _kbdLight;   // single-colour EC backlight that follows the CPU temperature
        private ShiftMode _gameShiftPick = ShiftMode.Unknown;   // mode the user picked during the running game
        private RefreshRateRule _hzRule;
        private bool _powerModeDeferred;       // a battery / plugged-in mode was skipped while a game held the settings

        internal const string KeyAutoEnabled = "Auto.Enabled";
        internal const string KeyAutoBatMode = "Auto.BatMode";
        internal const string KeyAutoAcMode = "Auto.AcMode";
        internal const string KeyAutoBatHz = "Auto.BatHz";
        internal const string KeyAutoAcHz = "Auto.AcHz";

        private void InitPowerFeatures()
        {
            _hzRule = new RefreshRateRule(WantedHz, delegate(int hz)
            {
                var o = new RefreshRateRule.Outcome();
                o.Ok = DisplayRefresh.SetInternal(hz, out o.Text, out o.Changed);
                return o;
            });
            RegisterScreenNotice();
            _modeWatch = new System.Windows.Forms.Timer { Interval = 3000 };
            _modeWatch.Tick += delegate { PollShiftMode(); };
            if (_acpi != null) _fanFollow = new FanFollowHotter(_acpi, _settings);
            if (_rgb != null && _rgb.IsSupported) _rgbLive = new KeyboardRgbLive(_rgb, _acpi, _settings);
            if (UseEcKeyboardBacklight) _kbdLight = new KeyboardLightFollow(_acpi, _settings);
            InitGameMode();
            UpdatePowerFeatures();   // also starts the overlay (if its category is on)

            // Startup: put the laptop in the state chosen for the current power source.
            var t = new System.Windows.Forms.Timer { Interval = 1500 };
            t.Tick += delegate { t.Stop(); t.Dispose(); if (IsDisposed) return; CheckPowerSourceAtStartup(); ApplyGpuTuningAsync(0); };
            t.Start();
        }

        /// <summary>Call after settings change: starts / stops the light mode watcher.</summary>
        private void UpdatePowerFeatures()
        {
            UpdateFanFollow();
            UpdateRgbLive();
            UpdateKbdLight();
            UpdateGameMode();
            if (_modeWatch == null) return;
            UpdateOverlay();
            bool need = _settings.PerModeEnabled && _acpi != null && _acpi.CanWrite;
            if (need && !_modeWatch.Enabled) { _lastShift = ShiftMode.Unknown; PollShiftMode(); _modeWatch.Start(); }
            else if (!need && _modeWatch.Enabled) _modeWatch.Stop();
        }

        // ---- Performance mode across restarts ----
        // The firmware does not keep the mode: after a power off the EC starts in its own (0xD2 = C0 Sport on a Vector 16 HX).

        /// <summary>Remembers a mode the user picked (button / hotkey). Not during a game: that one belongs to the game profile.</summary>
        private void RememberShiftMode(ShiftMode mode)
        {
            if (ParseShift(mode.ToString()) == ShiftMode.Unknown) return;
            if (GameHoldsSettings) { _gameShiftPick = mode; return; }
            if (_settings.GetExtra(AppSettings.KeyLastMode) == mode.ToString()) return;
            _settings.SetExtra(AppSettings.KeyLastMode, mode.ToString());
            string e; _settings.Save(out e);
        }

        /// <summary>
        /// Puts the mode back when M-Helper starts: the battery / plugged-in rule's mode if it has one for the current power
        /// source, else the user's last pick. True when the mode was switched (CPU limits and fan curve must wait for it).
        /// </summary>
        private bool RestoreModeAtStartup()
        {
            try
            {
                if (_acpi == null || !_acpi.CanWrite) return false;
                if (_settings.GetExtraBool("Game.Recovered", false)) return false;   // RecoverAfterGameCrash sets the mode

                ShiftMode target = PowerRuleMode();
                if (target == ShiftMode.Unknown)
                {
                    target = ParseShift(_settings.GetExtra(AppSettings.KeyLastMode, ""));
                    if (target == ShiftMode.Unknown || !_settings.GetCategories().ShowPerformanceModes) return false;
                    if (SystemTuning.IsMsiHotkeyServiceRunning()) return false;      // MSI Center sets its own mode
                }

                bool switched = false;
                if (ReadShiftNow() != target)
                {
                    bool ok = _acpi.SetShiftMode(target);
                    if (!ok) { Thread.Sleep(200); ok = _acpi.SetShiftMode(target); }
                    SetStatus(ok ? L.F("Performance mode set to {0}.", ShiftModeName(target)) : L.T("Failed to set performance mode."), !ok);
                    if (!ok) return false;
                    switched = true;
                }

                // Per-mode settings: the live ones may belong to another mode (it was changed outside M-Helper before the exit).
                string live = _settings.GetExtra(AppSettings.KeyLiveMode);
                if (_settings.PerModeEnabled && live != null && live != target.ToString())
                {
                    _settings.CaptureModeProfile(live);
                    if (!_settings.RestoreModeProfile(target.ToString())) _settings.CaptureModeProfile(target.ToString());
                    _settings.SetExtra(AppSettings.KeyLiveMode, target.ToString());
                    string e; _settings.Save(out e);
                }
                return switched;
            }
            catch { return false; }
        }

        /// <summary>Mode the battery / plugged-in rule wants for the current power source; Unknown when it has none.</summary>
        private ShiftMode PowerRuleMode()
        {
            if (!_settings.GetExtraBool(KeyAutoEnabled, false)) return ShiftMode.Unknown;
            PowerLineStatus pls = SystemInformation.PowerStatus.PowerLineStatus;
            if (pls == PowerLineStatus.Unknown) return ShiftMode.Unknown;
            return ParseShift(_settings.GetExtra(pls == PowerLineStatus.Online ? KeyAutoAcMode : KeyAutoBatMode, "None"));
        }

        private void DisposePowerFeatures()
        {
            UnregisterScreenNotice();
            if (_hzRule != null) _hzRule.Dispose();
            EndGameOnExit();
            StopGpuWait();
            if (_modeWatch != null) { _modeWatch.Stop(); _modeWatch.Dispose(); _modeWatch = null; }
            DisposeOverlay();
            if (_fanFollow != null) { try { _fanFollow.Dispose(); } catch { } _fanFollow = null; }
            if (_rgbLive != null) { try { _rgbLive.Dispose(); } catch { } _rgbLive = null; }
            if (_kbdLight != null) { try { _kbdLight.Dispose(); } catch { } _kbdLight = null; }
        }

        /// <summary>Starts / stops keyboard lighting that follows load or temperature, to match the settings.</summary>
        private void UpdateRgbLive()
        {
            if (_rgbLive != null) { try { _rgbLive.Update(); } catch { } }
        }

        /// <summary>Starts / stops the single-colour backlight that follows the CPU temperature.</summary>
        private void UpdateKbdLight()
        {
            if (_kbdLight != null) { try { _kbdLight.Update(_settings.GetCategories().ShowKeyboardRgb); } catch { } }
        }

        /// <summary>Starts / stops "both fans follow the hotter chip" to match the settings.</summary>
        private void UpdateFanFollow()
        {
            if (_fanFollow != null) { try { _fanFollow.Update(); } catch { } }
        }

        // One EC register read every 3 s, only while per-mode settings are on (no GPU access).
        private void PollShiftMode()
        {
            if (_acpi == null || Interlocked.CompareExchange(ref _modeWatchBusy, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    byte? raw = _acpi.ReadEc(MsiAcpi.RegShiftMode);
                    ShiftMode m = ShiftModeFromByte(raw);
                    if (m != ShiftMode.Unknown && !IsDisposed && IsHandleCreated)
                    {
                        try { BeginInvoke((Action)(() => NoteShiftMode(m))); } catch { }
                    }
                }
                catch { }
                finally { Interlocked.Exchange(ref _modeWatchBusy, 0); }
            });
        }

        private static ShiftMode ShiftModeFromByte(byte? raw)
        {
            if (!raw.HasValue) return ShiftMode.Unknown;
            switch (raw.Value)
            {
                case (byte)ShiftMode.Eco: return ShiftMode.Eco;
                case (byte)ShiftMode.Balanced: return ShiftMode.Balanced;
                case (byte)ShiftMode.Extreme: return ShiftMode.Extreme;
                case (byte)ShiftMode.Sport: return ShiftMode.Sport;
                default: return ShiftMode.Unknown;
            }
        }

        /// <summary>Seen the current performance mode (UI thread). On a change, swaps the per-mode settings.</summary>
        private void NoteShiftMode(ShiftMode now)
        {
            // Only real modes: a skipped / failed read can arrive as 0 or Unknown and would swap profiles back and forth.
            if (now != ShiftMode.Eco && now != ShiftMode.Balanced && now != ShiftMode.Sport && now != ShiftMode.Extreme) return;
            // A mode round trip to undo a power limit (MsiAcpi.CyclePerformanceMode) is not a real switch.
            if (DateTime.UtcNow.Ticks < Interlocked.Read(ref MsiAcpi.ModeCycleQuietUntil)) return;
            ShiftMode old = _lastShift;
            _lastShift = now;
            if (old == ShiftMode.Unknown) NoteLiveMode(now);
            if (old == ShiftMode.Unknown || old == now) return;
            // Switched outside M-Helper (MSI key, another app): the firmware's limits for the new mode apply now, so the
            // old limit watch stops. Not during a Game mode switch: that one stops it itself and starts the profile's.
            if (Volatile.Read(ref _switchPending) == 0)
            {
                if (_smu != null) _smu.StopLimitWatch("stopped: performance mode changed");
                if (_intel != null) _intel.StopLimitWatch("stopped: performance mode changed");
            }
            ApplyGpuTuningAsync(2000);
            if (!_settings.PerModeEnabled || GameHoldsSettings) return;   // a game profile owns the settings right now

            bool fanWasOn = _settings.GetCustomFanSettings().Enabled;
            RyzenSnapshotSettings was = _settings.GetSnapshot();
            _settings.CaptureModeProfile(old.ToString());
            bool had = _settings.RestoreModeProfile(now.ToString());
            if (!had) _settings.CaptureModeProfile(now.ToString());   // first visit: starts as a copy
            _settings.SetExtra(AppSettings.KeyLiveMode, now.ToString());
            string err;
            _settings.Save(out err);
            ApplyModeProfileAsync(fanWasOn, was);
            // A sub-window showing the old values is now stale: close it so it reopens with this mode's values.
            if (_activeModal is FansPowerForm) { try { _activeModal.Close(); } catch { } }
        }

        /// <summary>Per-mode settings on: records which mode the live fan curve + CPU limits belong to (RestoreModeAtStartup).</summary>
        private void NoteLiveMode(ShiftMode now)
        {
            if (!_settings.PerModeEnabled || GameHoldsSettings) return;
            if (_settings.GetExtra(AppSettings.KeyLiveMode) == now.ToString()) return;
            _settings.SetExtra(AppSettings.KeyLiveMode, now.ToString());
            string e; _settings.Save(out e);
        }

        /// <summary>
        /// A fan write M-Helper does by itself (startup, resume, a mode or profile change). Both fan writes turn Cooler
        /// Boost off, so if it is on now (or forced), it goes back on afterwards. Not for a curve the user applies: there it
        /// has to go off, or the curve would not run.
        /// </summary>
        private bool WriteFansKeepingCoolerBoost(Func<bool> write, bool force = false)
        {
            bool boost = force || ReadCoolerBoostNow();
            bool ok = write();
            if (boost) _acpi.SetCoolerBoost(true);
            return ok;
        }

        // Applies the (just restored) fan curve + CPU limits after the firmware has settled into the new mode.
        // was: the CPU settings of the mode just left. The mode switch itself resets the power limit; CO and the
        // temperature limit stay, so a box on there and off here sends the normal value.
        // keepCoolerBoost: the caller turned Cooler Boost on for this profile.
        private void ApplyModeProfileAsync(bool fanWasOn, RyzenSnapshotSettings was, bool keepCoolerBoost = false)
        {
            UiCategorySettings cats = _settings.GetCategories();
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Thread.Sleep(1500);
                    if (IsDisposed) return;

                    if (_acpi != null && _acpi.CanWrite)
                    {
                        CustomFanSettings fs = _settings.GetCustomFanSettings();
                        if (fs.Enabled && cats.ShowCustomFanCurves && fs.CpuSpeeds != null && fs.GpuSpeeds != null)
                            WriteFansKeepingCoolerBoost(() => _acpi.ApplyCustomFanSpeeds(fs.CpuSpeeds, fs.GpuSpeeds).Ok, keepCoolerBoost);
                        else if (fanWasOn)
                            WriteFansKeepingCoolerBoost(() => _acpi.RestoreAutoFanMode(FanMode.Auto), keepCoolerBoost);
                    }

                    if (cats.ShowRyzenTuning && RyzenSmuController.IsPawnIoInstalled())
                    {
                        if (_intel != null && _intel.IsCpuSupported)
                        {
                            _settings.ApplyIntelSettings(_intel, true);
                        }
                        else if (_smu != null && _smu.IsCpuSupported)
                        {
                            RyzenSnapshotSettings r = _settings.GetSnapshot();
                            // It crashed the PC: not sent again until the user presses Apply.
                            if (_settings.CpuTuneHeld) r.CoEnabled = r.TdpEnabled = r.TempEnabled = false;
                            bool undoCo = was != null && was.CoEnabled && !r.CoEnabled;
                            bool undoTemp = was != null && was.TempEnabled && !r.TempEnabled;
                            if (r.CoEnabled || r.TdpEnabled || r.TempEnabled || undoCo || undoTemp)
                                _settings.ApplyWithCrashGuard(_smu,
                                    r.CoEnabled ? (int?)r.CoAllCore : (undoCo ? (int?)0 : null),
                                    r.TdpEnabled ? (int?)r.TdpWatts : null,
                                    r.TempEnabled ? (int?)r.TempLimitC : (undoTemp ? (int?)_smu.StockTempC : null));
                        }
                    }

                    if (!IsDisposed && IsHandleCreated)
                    {
                        try { BeginInvoke((Action)(() => { RefreshHardwareStateAsync(false); UpdateFanFollow(); })); } catch { }
                    }
                }
                catch { }
            });
        }

        // ---- Battery / plugged in ----

        /// <summary>
        /// The rule's mode is normally set already (RestoreModeAtStartup). If the EC is in another one by now, setting it wipes
        /// the CPU limits and the fan curve that went on in the meantime: send them again after it has settled.
        /// </summary>
        private void CheckPowerSourceAtStartup()
        {
            ShiftMode want = GameHoldsSettings ? ShiftMode.Unknown : PowerRuleMode();
            bool switches = want != ShiftMode.Unknown && _acpi != null && _acpi.CanWrite && ReadShiftNow() != want;
            CheckPowerSource(true);
            if (switches) ScheduleAutoApplies(2000);
        }

        // ---- Sleep and wake-up ----

        // SystemEvents.PowerModeChanged stays silent on a laptop with Modern Standby (S0): seen on an i5-1035G1, where nothing
        // was sent again after a real sleep. Windows reports that kind of sleep only to programs that register for it. Both
        // stay on, because either one may be the only one that arrives; the second notice of the same sleep is ignored.
        private const uint DeviceNotifyCallback = 2;
        private const uint PbtSuspend = 0x04, PbtResumeSuspend = 0x07, PbtResumeAutomatic = 0x12;
        private const int SameSleepMs = 10000;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate uint SleepNoticeCallback(IntPtr context, uint type, IntPtr setting);

        [StructLayout(LayoutKind.Sequential)]
        private struct SleepNoticeParams
        {
            public SleepNoticeCallback Callback;
            public IntPtr Context;
        }

        [DllImport("powrprof.dll")]
        private static extern uint PowerRegisterSuspendResumeNotification(uint flags, ref SleepNoticeParams recipient, out IntPtr handle);
        [DllImport("powrprof.dll")]
        private static extern uint PowerUnregisterSuspendResumeNotification(IntPtr handle);

        private SleepNoticeCallback _sleepNotice;   // kept referenced: Windows calls it
        private IntPtr _sleepNoticeHandle;
        private readonly object _sleepGate = new object();
        private bool _sleeping, _wokeBefore;
        private int _sleptAt, _wokeAt;              // Environment.TickCount

        private void RegisterSleepNotice()
        {
            try
            {
                _sleepNotice = OnSleepNotice;
                var p = new SleepNoticeParams { Callback = _sleepNotice };
                if (PowerRegisterSuspendResumeNotification(DeviceNotifyCallback, ref p, out _sleepNoticeHandle) != 0) _sleepNoticeHandle = IntPtr.Zero;
            }
            catch { _sleepNoticeHandle = IntPtr.Zero; }   // SystemEvents still works on S3 laptops
        }

        private void UnregisterSleepNotice()
        {
            if (_sleepNoticeHandle == IntPtr.Zero) return;
            try { PowerUnregisterSuspendResumeNotification(_sleepNoticeHandle); } catch { }
            _sleepNoticeHandle = IntPtr.Zero;
        }

        // Screen on / off, from Windows: with the charger changed during sleep, the refresh rate waits for the screen.
        private const uint PbtPowerSettingChange = 0x8013;
        private static readonly Guid ConsoleDisplayState = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");
        [DllImport("powrprof.dll")]
        private static extern uint PowerSettingRegisterNotification(ref Guid setting, uint flags, ref SleepNoticeParams recipient, out IntPtr handle);
        [DllImport("powrprof.dll")]
        private static extern uint PowerSettingUnregisterNotification(IntPtr handle);
        private SleepNoticeCallback _screenNotice;   // kept referenced: Windows calls it
        private IntPtr _screenNoticeHandle;

        private void RegisterScreenNotice()
        {
            try
            {
                _screenNotice = OnScreenNotice;
                var p = new SleepNoticeParams { Callback = _screenNotice };
                Guid g = ConsoleDisplayState;
                if (PowerSettingRegisterNotification(ref g, DeviceNotifyCallback, ref p, out _screenNoticeHandle) != 0) _screenNoticeHandle = IntPtr.Zero;
            }
            catch { _screenNoticeHandle = IntPtr.Zero; }   // the rule then takes the screen as on and just retries
        }

        private void UnregisterScreenNotice()
        {
            if (_screenNoticeHandle == IntPtr.Zero) return;
            try { PowerSettingUnregisterNotification(_screenNoticeHandle); } catch { }
            _screenNoticeHandle = IntPtr.Zero;
        }

        // POWERBROADCAST_SETTING: the setting's id (16 bytes), data length (4), data: 0 = off, 1 = on, 2 = dimmed.
        private uint OnScreenNotice(IntPtr context, uint type, IntPtr setting)
        {
            try
            {
                if (type != PbtPowerSettingChange || setting == IntPtr.Zero || Marshal.ReadInt32(setting, 16) < 4) return 0;
                bool on = Marshal.ReadInt32(setting, 20) != 0;
                RefreshRateRule.Note(on ? "screen on" : "screen off");
                if (_hzRule != null) _hzRule.SetScreenOn(on);
            }
            catch { }
            return 0;
        }

        // On a Windows thread: an exception here would end the program.
        private uint OnSleepNotice(IntPtr context, uint type, IntPtr setting)
        {
            try
            {
                if (type == PbtSuspend) OnGoingToSleep();
                else if (type == PbtResumeSuspend || type == PbtResumeAutomatic) OnWokeUp();
            }
            catch { }
            return 0;
        }

        private void OnGoingToSleep()
        {
            lock (_sleepGate)
            {
                int now = Environment.TickCount;
                if (_sleeping && unchecked(now - _sleptAt) < SameSleepMs) return;
                _sleeping = true;
                _sleptAt = now;
                // The firmware puts its own limits back across sleep; auto-apply on resume starts a new watch if wanted.
                if (_smu != null) _smu.StopLimitWatch("stopped: sleep");
                if (_intel != null) _intel.StopLimitWatch("stopped: sleep");
                NoteModeBeforeSleep();
                RefreshRateRule.Note("sleep, " + _acAtSleep);
            }
        }

        private void OnWokeUp()
        {
            lock (_sleepGate)
            {
                int now = Environment.TickCount;
                bool same = !_sleeping && _wokeBefore && unchecked(now - _wokeAt) < SameSleepMs;
                _sleeping = false;
                if (same) return;
                _wokeBefore = true;
                _wokeAt = now;
                RestoreAfterSleep();   // the mode, then the CPU limits and the fan curve
            }
            try { BeginInvoke((Action)OnResumeGame); } catch { }
            ScheduleReapplyFnWinSwap(2500);
            MicMute.SpeakerWatch speaker = _speakerWatch;
            if (speaker != null) ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(3000); speaker.Resend(); });
            ScheduleReapplyKeyboardRgb(2500);
            if (_rgbLive != null) _rgbLive.Resend(6000);   // after the SteelSeries re-send above and its retries
            if (_kbdLight != null) _kbdLight.Resend(4000);
            ApplyGpuTuningAsync(2500);   // skipped while the GPU sleeps or GPU Curve Lab owns the clocks
        }

        // ---- Performance mode across sleep / hibernate ----

        private const int ResumeEcMs = 1500;                     // the EC needs a moment after waking up
        private ShiftMode _shiftAtSleep = ShiftMode.Unknown;     // written and read under _sleepGate
        private PowerLineStatus _acAtSleep = PowerLineStatus.Unknown;
        private bool _gameAtSleep;                               // a game profile was in use then

        private void NoteModeBeforeSleep()
        {
            // During a game it is the game's mode: without it the firmware's own would stay on and be saved into the game
            // profile when the game closes. Not in the middle of a profile switch.
            _gameAtSleep = _game != null && _game.GameActive;
            bool can = Volatile.Read(ref _switchPending) == 0 && _acpi != null && _acpi.CanWrite
                && (_gameAtSleep || _settings.GetCategories().ShowPerformanceModes);
            _shiftAtSleep = can ? ReadShiftNow() : ShiftMode.Unknown;
            _acAtSleep = SystemInformation.PowerStatus.PowerLineStatus;
        }

        /// <summary>
        /// Some firmware wakes up in its own mode. Puts the one from before the sleep back (the battery / plugged-in rule's if
        /// the charger was connected or removed meanwhile), then the auto-applied CPU limits and fan curve: a mode switch would reset those.
        /// </summary>
        private void RestoreAfterSleep()
        {
            ShiftMode want = _shiftAtSleep;
            _shiftAtSleep = ShiftMode.Unknown;
            PowerLineStatus acBefore = _acAtSleep;
            bool game = _gameAtSleep;
            RefreshRateRule.Note("wake, " + SystemInformation.PowerStatus.PowerLineStatus);
            // Keeps the per-mode watcher from taking the firmware's mode for a switch by the user.
            if (want != ShiftMode.Unknown) Interlocked.Exchange(ref MsiAcpi.ModeCycleQuietUntil, DateTime.UtcNow.AddMilliseconds(ResumeEcMs + 3000).Ticks);
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool switched = false;
                try
                {
                    Thread.Sleep(ResumeEcMs);
                    if (IsDisposed) return;
                    // Same power source: a mode picked by hand stays, as it does without a sleep.
                    // During a game the game's mode wins (ApplyPowerSource catches up afterwards).
                    ShiftMode rule = !game && acBefore != PowerLineStatus.Unknown && SystemInformation.PowerStatus.PowerLineStatus != acBefore ? PowerRuleMode() : ShiftMode.Unknown;
                    if (rule != ShiftMode.Unknown) want = rule;
                    else if (SystemTuning.IsMsiHotkeyServiceRunning()) want = ShiftMode.Unknown;   // MSI Center sets its own mode
                    // The game started or ended meanwhile: that switch sets its own mode.
                    bool same = game ? _game != null && _game.GameActive && Volatile.Read(ref _switchPending) == 0 : !GameHoldsSettings;
                    if (want != ShiftMode.Unknown && same && _acpi != null && _acpi.CanWrite)
                    {
                        ShiftMode now = ReadShiftNow();
                        if (now != ShiftMode.Unknown && now != want)
                        {
                            switched = _acpi.SetShiftMode(want);
                            if (!switched) { Thread.Sleep(200); switched = _acpi.SetShiftMode(want); }
                            if (IsHandleCreated) BeginInvoke((Action)(() => { RefreshHardwareStateAsync(false); if (switched) ApplyGpuTuningAsync(2000); }));
                        }
                    }
                }
                catch { }
                if (IsDisposed) return;
                CheckPowerSourceAfterWake(acBefore);
                ScheduleAutoApplies(switched ? 2000 : 1000);
                // The battery driver can still give the old answer right after waking up.
                Thread.Sleep(5000); CheckPowerSourceAfterWake(PowerLineStatus.Unknown);
                Thread.Sleep(10000); CheckPowerSourceAfterWake(PowerLineStatus.Unknown);
            });
        }

        /// <summary>
        /// Windows does not always report a charger that was connected or removed during sleep. Same power source as before:
        /// nothing is set, so a refresh rate picked by hand stays.
        /// </summary>
        private void CheckPowerSourceAfterWake(PowerLineStatus before)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((Action)(() =>
                {
                    PowerLineStatus now = SystemInformation.PowerStatus.PowerLineStatus;
                    CheckPowerSource(false);
                    if (_hzRule == null) return;
                    // Reported during the sleep already: its rate may have been set while the panel was off.
                    if (before != PowerLineStatus.Unknown && now != PowerLineStatus.Unknown && now != before) _hzRule.Request(null);
                    else _hzRule.Nudge();
                }));
            }
            catch { }
        }

        private void CheckPowerSource(bool force)
        {
            PowerLineStatus pls = SystemInformation.PowerStatus.PowerLineStatus;
            if (pls == PowerLineStatus.Unknown) return;
            int ac = pls == PowerLineStatus.Online ? 1 : 0;
            if (!force && ac == _lastAc) return;
            _lastAc = ac;
            ApplyPowerSource(ac == 1, !force);
        }

        /// <summary>Game profile released: apply the battery / plugged-in mode only if one was skipped meanwhile
        /// (else a mode the user picked by hand before the game would be overridden).</summary>
        private void CatchUpPowerSource()
        {
            if (!_powerModeDeferred) return;
            _powerModeDeferred = false;
            CheckPowerSource(true);
        }

        /// <summary>The refresh rate for the power source right now (0 = leave it, -1 = lowest, -2 = highest, null = not known yet).</summary>
        private int? WantedHz()
        {
            if (!_settings.GetExtraBool(KeyAutoEnabled, false)) return 0;
            PowerLineStatus pls = SystemInformation.PowerStatus.PowerLineStatus;
            if (pls == PowerLineStatus.Unknown) return null;
            return _settings.GetExtraInt(pls == PowerLineStatus.Online ? KeyAutoAcHz : KeyAutoBatHz, 0);
        }

        // Display name of a performance mode on the battery / plugged-in OSD (English = the enum name).
        private static string PowerSourceModeName(ShiftMode m)
        {
            switch (m)
            {
                case ShiftMode.Eco: return L.T("Eco");
                case ShiftMode.Balanced: return L.T("Balanced");
                case ShiftMode.Extreme: return L.T("Extreme");
                default: return m.ToString();
            }
        }

        private void ApplyPowerSource(bool pluggedIn, bool announce)
        {
            if (!_settings.GetExtraBool(KeyAutoEnabled, false)) return;
            string modeName = _settings.GetExtra(pluggedIn ? KeyAutoAcMode : KeyAutoBatMode, "None");

            ShiftMode mode = ShiftMode.Unknown;
            if (modeName == "Eco") mode = ShiftMode.Eco;
            else if (modeName == "Balanced") mode = ShiftMode.Balanced;
            else if (modeName == "Extreme") mode = ShiftMode.Extreme;
            if (GameHoldsSettings && mode != ShiftMode.Unknown)
            {
                mode = ShiftMode.Unknown;   // the game profile's mode wins until the game closes
                _powerModeDeferred = true;  // caught up when the game ends (CatchUpPowerSource)
            }
            // Already in it (set at startup): writing it again does nothing but stop the Ryzen limit watch.
            if (mode != ShiftMode.Unknown && _acpi != null && _acpi.CanWrite && ReadShiftNow() != mode) ApplyShiftMode(mode);

            bool osd = announce && _settings.GetHotkeySettings().ShowOsd;
            if (_hzRule == null) return;   // still starting: CheckPowerSourceAtStartup does it
            _hzRule.Request(delegate(string hzText)
            {
                if (!osd || IsDisposed || !IsHandleCreated) return;
                string modeText = mode != ShiftMode.Unknown ? PowerSourceModeName(mode) : null;
                string text;
                if (modeText != null && hzText != null)
                    text = pluggedIn ? L.F("Plugged in: {0}, {1}", modeText, hzText) : L.F("On battery: {0}, {1}", modeText, hzText);
                else if (modeText != null || hzText != null)
                    text = pluggedIn ? L.F("Plugged in: {0}", modeText ?? hzText) : L.F("On battery: {0}", modeText ?? hzText);
                else
                    text = pluggedIn ? L.T("Plugged in") : L.T("On battery");
                try { BeginInvoke((Action)(() => ShowOsd(true, text, pluggedIn ? AccentBlue : AccentGreen))); } catch { }
            });
        }
    }
}
