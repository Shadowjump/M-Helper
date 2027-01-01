using System;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Threading;
using MHelper.Hardware;

namespace MHelper
{
    // Game mode: while a game runs, the game profile (performance mode, Cooler Boost, fan curve, CPU limits,
    // undervolt / Curve Optimizer) replaces the everyday settings; when the game closes, the everyday settings come back.
    // Both sets live in m-helper.ini (Game.Profile.* / Game.Saved.*, Game.Active) so a crash mid-game recovers at startup.
    // Changes made during a game are remembered in the game profile.
    public sealed partial class MainForm
    {
        private GameWatcher _game;
        private int _switchPending;                          // profile switches queued or running
        private readonly object _switchGate = new object();  // one switch at a time

        /// <summary>True while a game profile is active or being swapped: per-mode swaps and battery/AC mode changes wait.</summary>
        private bool GameHoldsSettings { get { return Volatile.Read(ref _switchPending) > 0 || (_game != null && _game.GameActive); } }

        private struct CpuTuneState { public bool Uv, Co, Pl1, Pl2, IntelTemp, Tdp, RyzenTemp; }

        /// <summary>
        /// A limit that only a performance mode change resets was on before and is off now. Each one on its own: a profile
        /// with just a temperature limit must not keep the power limit of the one before. (The Ryzen temperature limit is
        /// not here: it survives a mode change and gets its normal value sent instead.)
        /// </summary>
        private static bool LimitDropped(CpuTuneState before, CpuTuneState now)
        {
            return (before.Pl1 && !now.Pl1) || (before.Pl2 && !now.Pl2) || (before.IntelTemp && !now.IntelTemp) || (before.Tdp && !now.Tdp);
        }

        private CpuTuneState CpuNow()
        {
            IntelSnapshotSettings i = _settings.GetIntelSnapshot();
            RyzenSnapshotSettings r = _settings.GetSnapshot();
            return new CpuTuneState
            {
                Uv = i.UvEnabled,
                Co = r.CoEnabled,
                Pl1 = i.Pl1Enabled, Pl2 = i.Pl2Enabled, IntelTemp = i.TempEnabled, Tdp = r.TdpEnabled,
                RyzenTemp = r.TempEnabled
            };
        }

        private CpuTuneState CpuOfPrefix(string prefix)
        {
            Func<string, bool> b = k => string.Equals(_settings.GetExtra(prefix + k, "False"), "True", StringComparison.OrdinalIgnoreCase);
            return new CpuTuneState
            {
                Uv = b("IntelUvEnabled"),
                Co = b("RyzenCoEnabled"),
                Pl1 = b("IntelPl1Enabled"), Pl2 = b("IntelPl2Enabled"), IntelTemp = b("IntelTempEnabled"), Tdp = b("RyzenTdpEnabled"),
                RyzenTemp = b("RyzenTempEnabled")
            };
        }

        private ShiftMode ReadShiftNow()
        {
            if (_acpi == null) return ShiftMode.Unknown;
            try { return ShiftModeFromByte(_acpi.ReadEc(MsiAcpi.RegShiftMode)); } catch { return ShiftMode.Unknown; }
        }

        private bool ReadCoolerBoostNow()
        {
            if (_acpi == null) return false;
            byte? cb = _acpi.ReadEc(MsiAcpi.RegCoolerBoost);
            return cb.HasValue && (cb.Value & 0x80) != 0;
        }

        private static ShiftMode ParseShift(string s)
        {
            if (s == "Eco") return ShiftMode.Eco;
            if (s == "Balanced") return ShiftMode.Balanced;
            if (s == "Extreme") return ShiftMode.Extreme;
            return ShiftMode.Unknown;
        }

        /// <summary>
        /// The mode to go back to after a game. Also Sport: no button here sets it, but some laptops start in it after a
        /// power off, so it can be the everyday mode.
        /// </summary>
        private ShiftMode SavedEverydayShift()
        {
            string s = _settings.GetExtra(AppSettings.GameSavedPrefix + "Shift", "");
            return s == "Sport" ? ShiftMode.Sport : ParseShift(s);
        }

        /// <summary>Sets the mode; Sport falls back to Balanced where the EC does not take it. The mode that was set.</summary>
        private ShiftMode SetShiftOrBalanced(ShiftMode mode)
        {
            if (_acpi.SetShiftMode(mode) || mode != ShiftMode.Sport) return mode;
            _acpi.SetShiftMode(ShiftMode.Balanced);
            return ShiftMode.Balanced;
        }

        /// <summary>Display name of a stored / parsed performance mode ("Eco", "Balanced", "Extreme"); other values unchanged.</summary>
        private static string GameShiftLabel(string s)
        {
            switch (s)
            {
                case "Eco": return L.T("Eco");
                case "Balanced": return L.T("Balanced");
                case "Extreme": return L.T("Extreme");
                case "Sport": return L.T("Sport");
                case "Current mode": return L.T("Current mode");
                default: return s;
            }
        }

        private void InitGameMode()
        {
            _game = new GameWatcher(_settings, OnGameStart, OnGameEnd);
            if (_settings.GetExtraBool("Game.Recovered", false)) RecoverAfterGameCrash();
            _game.Update();
        }

        private void UpdateGameMode()
        {
            if (_game == null) return;
            try { _game.Update(); } catch { }
        }

        /// <summary>Saves the current settings (incl. the current performance mode and Cooler Boost) as the game profile.</summary>
        internal void CaptureCurrentAsGameProfile()
        {
            _settings.CaptureGameKeys(AppSettings.GameProfilePrefix);
            ShiftMode m = ReadShiftNow();
            if (m == ShiftMode.Eco || m == ShiftMode.Balanced || m == ShiftMode.Extreme) _settings.SetExtra(AppSettings.GameProfilePrefix + "Shift", m.ToString());
            _settings.SetExtra(AppSettings.GameProfilePrefix + "CoolerBoost", ReadCoolerBoostNow());
            _settings.SetExtra("Game.CpuCrash", null);
            string e; _settings.Save(out e);
        }

        /// <summary>One line for the Settings window, e.g. "Extreme · custom fan curve · undervolt -50 mV".</summary>
        internal static string DescribeGameProfile(AppSettings s)
        {
            if (!s.HasGameProfile) return L.T("Not saved yet: your current settings with Extreme mode will be used.");
            string p = AppSettings.GameProfilePrefix;
            Func<string, bool> b = k => string.Equals(s.GetExtra(p + k, "False"), "True", StringComparison.OrdinalIgnoreCase);
            var sb = new StringBuilder(GameShiftLabel(s.GetExtra(p + "Shift", "Current mode")));
            if (b("CoolerBoost")) sb.Append(" · " + L.T("Cooler Boost"));
            else sb.Append(" · " + (b("CustomFanEnabled") ? L.T("custom fans") : L.T("auto fans")));
            if (b("IntelUvEnabled")) sb.Append(" · " + L.F("undervolt {0} mV", s.GetExtra(p + "IntelUvMv", "0")));
            if (b("RyzenCoEnabled")) sb.Append(" · " + L.F("Curve Optimizer {0}", s.GetExtra(p + "RyzenCoAllCore", "0")));
            if (b("IntelPl1Enabled") || b("IntelPl2Enabled") || b("IntelTempEnabled") || b("RyzenTdpEnabled") || b("RyzenTempEnabled"))
                sb.Append(" · " + L.T("CPU limits"));
            return sb.ToString();
        }

        private void OnGameStart(int pid, string exe)
        {
            if (_acpi == null || !_acpi.CanWrite) return;
            try
            {
                ShiftMode cur = ReadShiftNow();
                bool cb = ReadCoolerBoostNow();
                CpuTuneState before = CpuNow();
                bool fanWasOn = _settings.GetCustomFanSettings().Enabled;

                if (!_settings.HasGameProfile)
                {
                    _settings.CaptureGameKeys(AppSettings.GameProfilePrefix);
                    _settings.SetExtra(AppSettings.GameProfilePrefix + "Shift", "Extreme");
                    _settings.SetExtra(AppSettings.GameProfilePrefix + "CoolerBoost", false);
                }
                if (_settings.PerModeEnabled && cur != ShiftMode.Unknown) _settings.CaptureModeProfile(cur.ToString());

                _settings.CaptureGameKeys(AppSettings.GameSavedPrefix);
                _settings.SetExtra(AppSettings.GameSavedPrefix + "Shift", cur != ShiftMode.Unknown ? cur.ToString() : "");
                _settings.SetExtra(AppSettings.GameSavedPrefix + "CoolerBoost", cb);
                _settings.SetExtra("Game.Active", true);
                _gameShiftPick = ShiftMode.Unknown;
                _settings.RestoreGameKeys(AppSettings.GameProfilePrefix);
                string e; _settings.Save(out e);

                ShiftMode target = ParseShift(_settings.GetExtra(AppSettings.GameProfilePrefix + "Shift", ""));
                bool tcb = _settings.GetExtraBool(AppSettings.GameProfilePrefix + "CoolerBoost", false);
                SwitchProfile(before, cur, target, cb, tcb, fanWasOn, null);
                ShowOsd(true, target != ShiftMode.Unknown ? L.F("Game mode: {0} · {1}", exe, GameShiftLabel(target.ToString())) : L.F("Game mode: {0}", exe), AccentRed);
                if (_activeModal is FansPowerForm) { try { _activeModal.Close(); } catch { } }
            }
            catch { }
        }

        private void OnGameEnd(string exe)
        {
            if (!_settings.GetExtraBool("Game.Active", false)) return;
            try
            {
                ShiftMode cur = ReadShiftNow();
                bool cb = ReadCoolerBoostNow();
                CpuTuneState before = CpuNow();
                bool fanWasOn = _settings.GetCustomFanSettings().Enabled;

                // Remember what the game ended with (changes made during the game stay in the game profile).
                // Skipped while the start switch is still running: the hardware is half-way there.
                if (Volatile.Read(ref _switchPending) == 0)
                {
                    _settings.CaptureGameKeys(AppSettings.GameProfilePrefix);
                    // Ended by unplugging: some firmware changes the mode itself on battery, so take the user's own pick
                    // during the game, if any, instead of what the EC shows now.
                    bool onBattery = System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline;
                    ShiftMode keep = onBattery ? _gameShiftPick : cur;
                    if (keep != ShiftMode.Unknown && keep != ShiftMode.Sport) _settings.SetExtra(AppSettings.GameProfilePrefix + "Shift", keep.ToString());
                    _settings.SetExtra(AppSettings.GameProfilePrefix + "CoolerBoost", cb);
                }

                _settings.RestoreGameKeys(AppSettings.GameSavedPrefix);
                _settings.SetExtra("Game.Active", false);
                string e; _settings.Save(out e);

                ShiftMode target = SavedEverydayShift();
                bool tcb = _settings.GetExtraBool(AppSettings.GameSavedPrefix + "CoolerBoost", false);
                SwitchProfile(before, cur, target, cb, tcb, fanWasOn, CatchUpPowerSource);
                ShowOsd(true, target != ShiftMode.Unknown ? L.F("Game closed: back to {0}", GameShiftLabel(target.ToString())) : L.T("Game closed"), AccentGreen);
                if (_activeModal is FansPowerForm) { try { _activeModal.Close(); } catch { } }
            }
            catch { }
        }

        /// <summary>
        /// Moves the hardware from the old settings to the (already loaded) new ones: performance mode, Cooler Boost,
        /// undervolt / Curve Optimizer back to 0 when the new settings don't use them, then fan curve + CPU limits.
        /// CPU limits reset with the performance mode; if the mode stays the same, it is bounced once to reset them.
        /// </summary>
        private void SwitchProfile(CpuTuneState before, ShiftMode curMode, ShiftMode target, bool curCb, bool targetCb, bool fanWasOn, Action after)
        {
            CpuTuneState now = CpuNow();
            Interlocked.Increment(ref _switchPending);
            ThreadPool.QueueUserWorkItem(delegate
            {
              lock (_switchGate)
              {
                try
                {
                    if (_acpi != null && _acpi.CanWrite)
                    {
                        // Re-read: an earlier switch may have finished while this one waited.
                        try { curMode = ReadShiftNow(); curCb = ReadCoolerBoostNow(); } catch { }
                        // A mode change brings the firmware's own power limits: the old profile's limit watch must not
                        // send its TDP over them (ApplyModeProfileAsync below starts a new one if this profile has one).
                        // Always: the new profile's own TDP (if any) starts a new watch in ApplyModeProfileAsync below.
                        if (_smu != null) _smu.StopLimitWatch("stopped: Game mode profile switch");
                        if (_intel != null) _intel.StopLimitWatch("stopped: Game mode profile switch");
                        if (target != ShiftMode.Unknown && target != curMode) SetShiftOrBalanced(target);
                        else if (target != ShiftMode.Unknown && LimitDropped(before, now))
                        {
                            _acpi.SetShiftMode(target == ShiftMode.Balanced ? ShiftMode.Extreme : ShiftMode.Balanced);
                            Thread.Sleep(1500);
                            SetShiftOrBalanced(target);
                        }
                        if (targetCb != curCb) _acpi.SetCoolerBoost(targetCb);
                    }

                    UiCategorySettings cats = _settings.GetCategories();
                    if (cats.ShowRyzenTuning && RyzenSmuController.IsPawnIoInstalled())
                    {
                        if (before.Uv && !now.Uv && _intel != null && _intel.IsCpuSupported)
                            _settings.ApplyIntelWithCrashGuard(_intel, null, null, null, 0, 0);
                        if (before.Co && !now.Co && _smu != null && _smu.IsCpuSupported)
                            _settings.ApplyWithCrashGuard(_smu, 0, null, null);
                        // The temperature limit survives a mode change: put the normal one back when this profile has none.
                        if (before.RyzenTemp && !now.RyzenTemp && _smu != null && _smu.IsCpuSupported)
                            _settings.ApplyWithCrashGuard(_smu, null, null, _smu.StockTempC);
                    }
                }
                catch { }
                ApplyModeProfileAsync(fanWasOn, null, targetCb);   // fan curve + enabled CPU limits / UV / CO after the mode settles (~1.5 s)

                Thread.Sleep(3500);
              }
                if (IsDisposed || !IsHandleCreated) { Interlocked.Decrement(ref _switchPending); return; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _lastShift = ReadShiftNow();
                        Interlocked.Decrement(ref _switchPending);
                        if (after != null) after();
                        RefreshHardwareStateAsync(false);
                    }));
                }
                catch { Interlocked.Decrement(ref _switchPending); }
            });
        }

        // Startup after a crash or kill during a game: AppSettings already put the everyday settings back.
        private void RecoverAfterGameCrash()
        {
            _settings.SetExtra("Game.Recovered", null);
            bool cpuCrash = _settings.GetExtraBool("Game.CpuCrash", false);
            // UV / CO the game had on: the crash guard may already have reset them in the game profile.
            bool crashHadUv = _settings.GetExtraBool("Game.CrashHadUv", false);
            bool crashHadCo = _settings.GetExtraBool("Game.CrashHadCo", false);
            _settings.SetExtra("Game.CrashHadUv", null);
            _settings.SetExtra("Game.CrashHadCo", null);
            string e; _settings.Save(out e);
            if (_acpi == null || !_acpi.CanWrite) return;
            CpuTuneState before = CpuOfPrefix(AppSettings.GameProfilePrefix);
            if (crashHadUv) before.Uv = true;
            if (crashHadCo) before.Co = true;
            bool fanWasOn = _settings.GetExtraBool(AppSettings.GameProfilePrefix + "CustomFanEnabled", false);
            ShiftMode target = SavedEverydayShift();
            bool tcb = _settings.GetExtraBool(AppSettings.GameSavedPrefix + "CoolerBoost", false);
            SwitchProfile(before, ReadShiftNow(), target, ReadCoolerBoostNow(), tcb, fanWasOn, CatchUpPowerSource);
            if (cpuCrash) SetStatus(L.T("PC crashed during a game: the game profile's CPU tuning was turned off."), true);
        }

        /// <summary>App closing during a game: put the everyday settings back right away.</summary>
        private void EndGameOnExit()
        {
            if (_game == null) return;
            try
            {
                if (_settings.GetExtraBool("Game.Active", false) && _acpi != null && _acpi.CanWrite)
                {
                    CpuTuneState before = CpuNow();
                    bool fanWasOn = _settings.GetCustomFanSettings().Enabled;
                    // Mid-switch the live keys are half old, half new profile: don't save them as the game profile.
                    if (Volatile.Read(ref _switchPending) == 0) _settings.CaptureGameKeys(AppSettings.GameProfilePrefix);
                    _settings.RestoreGameKeys(AppSettings.GameSavedPrefix);
                    _settings.SetExtra("Game.Active", false);
                    string e; _settings.Save(out e);
                    CpuTuneState now = CpuNow();
                    ShiftMode target = SavedEverydayShift();
                    if (_smu != null) _smu.StopLimitWatch("stopped: quit during a game");
                    if (_intel != null) _intel.StopLimitWatch("stopped: quit during a game");
                    UiCategorySettings cats = _settings.GetCategories();
                    bool sameMode = target == ReadShiftNow();
                    // Same mode, but the game had a power limit the everyday settings don't: only a mode change resets it.
                    // Not while Windows is shutting down (the limit ends with it, and there is little time).
                    bool bounce = sameMode && target != ShiftMode.Unknown && !_windowsEnding && LimitDropped(before, now);
                    if (bounce)
                    {
                        _acpi.SetShiftMode(target == ShiftMode.Balanced ? ShiftMode.Extreme : ShiftMode.Balanced);
                        Thread.Sleep(1500);
                    }
                    if (target != ShiftMode.Unknown && (bounce || !sameMode))
                    {
                        SetShiftOrBalanced(target);
                        // The firmware writes its own fan table after a mode switch: ours goes on after it. Not while Windows
                        // is shutting down (it has little time; the firmware's own table is fine then).
                        if (!_windowsEnding) Thread.Sleep(1500);
                    }
                    CustomFanSettings fs = _settings.GetCustomFanSettings();
                    if (cats.ShowCustomFanCurves && fs.Enabled && fs.CpuSpeeds != null && fs.GpuSpeeds != null) _acpi.ApplyCustomFanSpeeds(fs.CpuSpeeds, fs.GpuSpeeds);
                    else if (fanWasOn) _acpi.RestoreAutoFanMode(FanMode.Auto);
                    // After the fan write: both fan writes above turn Cooler Boost off.
                    bool wantCb = _settings.GetExtraBool(AppSettings.GameSavedPrefix + "CoolerBoost", false);
                    if (ReadCoolerBoostNow() != wantCb) _acpi.SetCoolerBoost(wantCb);
                    if (cats.ShowRyzenTuning && RyzenSmuController.IsPawnIoInstalled())
                    {
                        // The everyday limits, and the laptop's own where the game had one and they don't.
                        if (!_windowsEnding && _intel != null && _intel.IsCpuSupported) _settings.ApplyIntelSettings(_intel, false);
                        if (_smu != null && _smu.IsCpuSupported)
                        {
                            RyzenSnapshotSettings r = _settings.GetSnapshot();
                            // It crashed the PC: not sent again until the user presses Apply. Windows ending: only the undo.
                            if (_windowsEnding || _settings.CpuTuneHeld) r.CoEnabled = r.TdpEnabled = r.TempEnabled = false;
                            int? co = r.CoEnabled ? (int?)_smu.ClampCo(r.CoAllCore) : (before.Co && !now.Co ? (int?)0 : null);
                            int? tdp = r.TdpEnabled ? (int?)_smu.ClampTdp(r.TdpWatts) : null;
                            int? temp = r.TempEnabled ? (int?)r.TempLimitC : (before.RyzenTemp && !now.RyzenTemp ? (int?)_smu.StockTempC : null);
                            if (co.HasValue || tdp.HasValue || temp.HasValue) _smu.ApplyTuning(co, tdp, temp);
                        }
                    }
                }
            }
            catch { }
            try { _game.Dispose(); } catch { }
            _game = null;
        }

        /// <summary>After sleep during a game: the firmware may have dropped the profile, apply it again.</summary>
        private void OnResumeGame()
        {
            if (_game == null || !_game.GameActive) return;
            ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(2000); ApplyModeProfileAsync(false, null); });
        }
    }
}
