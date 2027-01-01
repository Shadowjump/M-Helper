using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using MHelper;

namespace MHelper.Hardware
{
    public enum WindowsPowerMode
    {
        BestPowerEfficiency = 0,
        Balanced = 1,
        BestPerformance = 2
    }

    public enum CpuBoostMode
    {
        Disabled = 0,
        Enabled = 1,
        Aggressive = 2,
        EfficientEnabled = 3,
        EfficientAggressive = 4
    }

    public sealed class RyzenSnapshotSettings
    {
        public bool AutoApplyOnStartup;
        public bool CoEnabled;
        public int CoAllCore;
        public bool TdpEnabled;
        public int TdpWatts;
        public bool TempEnabled;
        public int TempLimitC;
        public bool CrashGuardTriggered;
    }

    public sealed class IntelSnapshotSettings
    {
        public bool AutoApplyOnStartup;
        public bool Pl1Enabled;
        public int Pl1Watts;
        public bool Pl2Enabled;
        public int Pl2Watts;
        public bool TempEnabled;
        public int TempLimitC;
        public bool UvEnabled;
        public int UvMv;          // core
        public int UvCacheMv;
        public bool UvLinked;     // cache follows core
        public bool CrashGuardTriggered;
    }

    /// <summary>What a live keyboard lighting setting follows. None = fixed.</summary>
    public enum KeyboardRgbSensor
    {
        None = 0,
        CpuLoad = 1,
        GpuLoad = 2,
        MaxLoad = 3,   // the higher of CPU and GPU load
        CpuTemp = 4,
        GpuTemp = 5,
        MaxTemp = 6    // the hotter of CPU and GPU
    }

    public sealed class KeyboardRgbSettings
    {
        public KeyboardRgbMode Mode;
        public int ColorRgb;
        public int BrightnessPct;
        public int SpeedPct;                    // Breathing / Cycle / Wave speed, 0 (slowest) .. 100 (fastest)
        public KeyboardRgbSensor SpeedSource;   // speeds the effect up from SpeedPct towards 100 % (load or temperature)
        public KeyboardRgbSensor ColorSource;   // the colour runs along FollowColors with load or temperature
        public KeyboardRgbSensor BrightnessSource;   // brightens from BrightnessPct towards BrightnessMaxPct
        public int SpeedMaxPct = 100;           // speed at full load / TempHighC (below SpeedPct: slows down instead)
        public int BrightnessMaxPct = 100;      // brightness at full load / TempHighC (below BrightnessPct: dims instead)
        public int TempLowC = AppSettings.DefaultRgbTempLowC;    // temperature at which a follower is at its idle end
        public int TempHighC = AppSettings.DefaultRgbTempHighC;  // temperature at which it is at its full end
        public int[] FollowColors;              // 0xRRGGBB, idle to full, 2..MaxRgbFollowColors
        public KeyboardRgbSensor EffectSource;  // switches Mode to BusyMode at EffectSwitchPct of the range
        public KeyboardRgbMode BusyMode = KeyboardRgbMode.Wave;
        public int EffectSwitchPct = AppSettings.DefaultRgbEffectSwitchPct;
        public int[] EffectColors;   // Wave / Cycle colours (0xRRGGBB); empty = rainbow
        // SteelSeries per-key keyboards only (nothing is stored in the keyboard):
        public int WhiteR = 100, WhiteG = 100, WhiteB = 100;   // white balance, percent per channel (10..100)
        public bool SteelSeriesReapply;                        // set once the user applied lighting from M-Helper
        public Dictionary<byte, int> KeyColors;                // per-key colours (HID usage -> 0xRRGGBB) over the Static colour
        // SteelSeries ALC front lightbar (1038:114B; stores nothing):
        public bool LightbarOn = true;
        public bool LightbarSync = true;                       // follow keyboard colour + brightness
        public LightbarPattern LightbarPattern = LightbarPattern.Solid;
        public int LightbarColorRgb = 0xE11D48;
        public int LightbarColor2Rgb = 0x3B82F6;               // right-end colour for Gradient pattern
        public int LightbarBrightnessPct = 100;
        public bool LightbarReapply;                           // set once the user applied lightbar lighting from M-Helper
    }

    public sealed class HotkeySettings
    {
        public bool Enabled;
        public bool ShowOsd;
        public bool? MicLed;      // null = not chosen yet (on only for models where the LED register is verified)
        public Dictionary<string, HotkeyAction> Map;
    }

    public sealed class CustomFanSettings
    {
        public bool Enabled;
        public int[] CpuSpeeds;
        public int[] GpuSpeeds;
    }

    public sealed class UiCategorySettings
    {
        public bool ShowLiveTelemetry = true;
        public bool ShowPerformanceModes = true;
        public bool ShowFansCooling = true;
        public bool ShowGpuMux = true;
        public bool ShowBatteryLimit = true;
        public bool ShowKeyboardRgb = true;
        public bool ShowRyzenTuning = true;
        public bool ShowWindowsPower = true;
        public bool ShowCustomFanCurves = true;
        public bool ShowHardwareSwitches = true;
        public bool ShowMsiServices = true;
        public bool ShowHotkeys = true;

        public bool AnyFansPower
        {
            get { return ShowRyzenTuning || ShowWindowsPower || ShowCustomFanCurves; }
        }

        public bool AnyExtra
        {
            get { return ShowHardwareSwitches || ShowMsiServices; }
        }

        public bool AnyEcPollingNeeded
        {
            get { return ShowLiveTelemetry || ShowPerformanceModes || ShowFansCooling || ShowBatteryLimit || ShowCustomFanCurves; }
        }

        public UiCategorySettings Clone()
        {
            return (UiCategorySettings)MemberwiseClone();
        }
    }

    public sealed class AppSettings : IDisposable
    {
        public const int StabilityGuardWindowMs = 60000;
        public const string KeyFnWinSwap = "Kbd.FnWinSwap";   // absent until the user touches the switch
        public const string KeyWinKeyOff = "Kbd.WinKeyOff";   // True = HotkeyService swallows the Windows keys
        public const string KeyWinKeyHotkey = "Kbd.WinKeyHotkey", KeyWinKeyHotkeyMods = "Kbd.WinKeyHotkeyMods", KeyWinKeyHotkeyVk = "Kbd.WinKeyHotkeyVk";

        /// <summary>The key combination that switches the Windows key (Win32 MOD_* bits + virtual key). Default Ctrl+Shift+Alt+W, off.</summary>
        public bool GetWinKeyHotkey(out int mods, out int vk)
        {
            mods = GetExtraInt(KeyWinKeyHotkeyMods, 7);
            vk = GetExtraInt(KeyWinKeyHotkeyVk, 0x57);
            if (vk <= 0 || vk > 255 || (mods & ~7) != 0) { mods = 7; vk = 0x57; }
            return GetExtraBool(KeyWinKeyHotkey, false);
        }

        public const string KeyLastMode = "Perf.LastMode";    // Eco / Balanced / Extreme the user picked; absent until they pick one
        public const string KeyLiveMode = "Mode.Live";        // per-mode settings: the mode the live fan curve + CPU limits belong to

        private readonly object _gate = new object();
        private const int MaxExtraKeys = 512;   // settings file sanity cap (all features + per-mode + game profiles + 8 curves fit)
        private string _settingsPath;   // changes only through SetPortable
        private readonly Dictionary<string, int> _msiServiceOriginalStart = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // Namespaced feature settings ("Area.Key", e.g. "Gpu.CoreMhz", "Ovl.Row1Color"): kept as text, written back as-is.
        private bool _loadedFromFile;   // false = no ini yet, or it could not be read (then these are only defaults)
        private string _unreadPath;     // the ini that exists but could not be read: kept as a copy before the first save over it
        private readonly SortedDictionary<string, string> _extra = new SortedDictionary<string, string>(StringComparer.Ordinal);
        private UiCategorySettings _categories = new UiCategorySettings();
        private Timer _stabilityTimer;
        private bool _disposed;

        private bool _ryzenAutoApplyOnStartup = true;   // on by default (crash guard protects)
        private bool _ryzenApplyPending;
        private bool _crashGuardTriggered;
        private bool _ryzenCoEnabled;
        private int _ryzenCoAllCore = -25;
        private bool _ryzenTdpEnabled;
        private int _ryzenTdpWatts = 35;
        private bool _ryzenTempEnabled;
        private int _ryzenTempLimitC = 75;
        private bool _intelAutoApplyOnStartup = true;
        private bool _intelApplyPending;
        private bool _intelCrashGuardTriggered;
        private bool _intelPl1Enabled;
        private int _intelPl1Watts = 45;
        private bool _intelPl2Enabled;
        private int _intelPl2Watts = 65;
        private bool _intelTempEnabled;
        private int _intelTempLimitC = 85;
        private bool _intelUvEnabled;
        private int _intelUvMv = 0;
        private int _intelUvCacheMv = 0;
        private bool _intelUvLinked = true;
        private bool _hotkeysEnabled = true;
        private bool _hotkeyOsd = true;
        private bool? _hotkeyMicLed;
        private Dictionary<string, HotkeyAction> _hotkeyMap;   // null = built-in defaults
        private KeyboardRgbMode _rgbMode = KeyboardRgbMode.Static;
        private int _rgbColor = 0xE11D48;
        private int _rgbBrightness = 100;
        private int _rgbSpeedPct = KeyboardRgbController.DefaultSpeedPct;
        private KeyboardRgbSensor _rgbSpeedSource = KeyboardRgbSensor.None;
        private KeyboardRgbSensor _rgbColorSource = KeyboardRgbSensor.None;
        private KeyboardRgbSensor _rgbBrightnessSource = KeyboardRgbSensor.None;
        private int _rgbSpeedMaxPct = 100, _rgbBrightnessMaxPct = 100;
        private int _rgbTempLowC = DefaultRgbTempLowC, _rgbTempHighC = DefaultRgbTempHighC;
        private int[] _rgbFollowColors = (int[])DefaultRgbFollowColors.Clone();
        private KeyboardRgbSensor _rgbEffectSource = KeyboardRgbSensor.None;
        private KeyboardRgbMode _rgbBusyMode = KeyboardRgbMode.Wave;
        private int _rgbEffectSwitchPct = DefaultRgbEffectSwitchPct;
        private bool _rgbSpeedPctRead;   // load only: RgbSpeedPct was in the file, so an older RgbSpeed is ignored
        private int[] _rgbEffectColors = new int[0];
        private int _rgbWhiteR = 100, _rgbWhiteG = 100, _rgbWhiteB = 100;
        private bool _rgbSteelSeriesReapply;
        private Dictionary<byte, int> _rgbKeyColors = new Dictionary<byte, int>();
        private bool _lightbarOn = true;
        private bool _lightbarSync = true;
        private LightbarPattern _lightbarPattern = LightbarPattern.Solid;
        private int _lightbarColor = 0xE11D48;
        private int _lightbarColor2 = 0x3B82F6;
        private int _lightbarBrightness = 100;
        private bool _lightbarReapply;
        private bool _uiLargeText;
        private bool _customFanEnabled;
        private int[] _customFanCpuSpeeds;
        private int[] _customFanGpuSpeeds;
        // The last curve drawn and applied in the curve editor. A manual (fixed) speed is saved in the CustomFan* slot
        // too, so without this a fixed 50 % replaced the user's curve (tomek #1). Null = take CustomFan* if it is drawn.
        private int[] _drawnFanCpuSpeeds;
        private int[] _drawnFanGpuSpeeds;

        public AppSettings(string customSettingsPath = null)
        {
            _settingsPath = !string.IsNullOrEmpty(customSettingsPath) ? customSettingsPath : ActiveSettingsPath;
        }

        // ---------------- Portable mode (issue #16) ----------------
        // An m-helper.ini next to M-Helper.exe turns it on: settings are read from and saved there, so they live with the app
        // (another drive, survives a Windows reinstall). The file's presence is the switch, nothing in Program Files or the
        // registry. Never for the copy in %ProgramFiles%\M-Helper (the startup task's), whose ini is the protected one anyway.
        // Trust: an ini beside a user-writable exe is as writable as the exe itself, which the user starts elevated anyway;
        // the no-UAC startup task never reads it (Run on startup stays off in portable mode, see MainForm).
        public const string SettingsFileName = "m-helper.ini";

        /// <summary>Folder of the running M-Helper.exe.</summary>
        public static string ExeDirectory
        {
            get { return Path.GetDirectoryName(typeof(AppSettings).Assembly.Location) ?? AppDomain.CurrentDomain.BaseDirectory; }
        }

        public static string PortableSettingsPath
        {
            get { return Path.Combine(ExeDirectory, SettingsFileName); }
        }

        /// <summary>True when this exe runs from %ProgramFiles%\M-Helper: portable mode makes no sense there.</summary>
        public static bool RunsFromProtectedDir
        {
            get
            {
                try
                {
                    return string.Equals(Path.GetFullPath(ExeDirectory).TrimEnd('\\'), Path.GetFullPath(ProtectedConfigDir).TrimEnd('\\'),
                        StringComparison.OrdinalIgnoreCase);
                }
                catch { return true; }
            }
        }

        /// <summary>An m-helper.ini sits next to this exe (not a link, folder not a link) and the exe is not the Program Files copy.</summary>
        public static bool PortableFilePresent
        {
            get
            {
                try
                {
                    if (RunsFromProtectedDir) return false;
                    string p = PortableSettingsPath;
                    return File.Exists(p) && !IsLinkReparsePoint(p) && !IsLinkReparsePoint(ExeDirectory);
                }
                catch { return false; }
            }
        }

        /// <summary>
        /// A symlink, junction or mount point (a reparse point that redirects to another name). Unlike IsReparsePointOrSymlink,
        /// cloud placeholders (OneDrive, Synology Drive: whole synced folders carry the reparse attribute) are not links.
        /// Used only for portable mode; an unreadable tag counts as a link.
        /// </summary>
        public static bool IsLinkReparsePoint(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path)) return false;
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0) return false;
                WIN32_FIND_DATAW fd;
                IntPtr h = FindFirstFileW(path.TrimEnd('\\'), out fd);
                if (h == new IntPtr(-1)) return true;
                FindClose(h);
                return (fd.dwReserved0 & 0x20000000u) != 0;   // IsReparseTagNameSurrogate: symlink / junction / mount point
            }
            catch
            {
                return true;
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WIN32_FIND_DATAW
        {
            public uint dwFileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime, ftLastAccessTime, ftLastWriteTime;
            public uint nFileSizeHigh, nFileSizeLow, dwReserved0, dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstFileW(string lpFileName, out WIN32_FIND_DATAW lpFindFileData);

        [DllImport("kernel32.dll")]
        private static extern bool FindClose(IntPtr hFindFile);

        /// <summary>Where settings are read and saved when no explicit path is given.</summary>
        public static string ActiveSettingsPath
        {
            get { return PortableFilePresent ? PortableSettingsPath : DefaultSettingsPath; }
        }

        /// <summary>For the hardware report: which file is in use, without the folder (it can hold the user name).</summary>
        public static string DescribeSettingsLocation()
        {
            if (PortableFilePresent) return "portable (" + SettingsFileName + " next to M-Helper.exe)";
            return "%ProgramFiles%\\M-Helper\\" + SettingsFileName + (RunsFromProtectedDir ? "" : " (exe runs from another folder)");
        }

        /// <summary>This instance reads and saves the ini next to the exe.</summary>
        public bool IsPortable
        {
            get
            {
                lock (_gate)
                {
                    // From Program Files the ini next to the exe IS the protected one: never portable there.
                    try { return !RunsFromProtectedDir && string.Equals(Path.GetFullPath(_settingsPath), Path.GetFullPath(PortableSettingsPath), StringComparison.OrdinalIgnoreCase); }
                    catch { return false; }
                }
            }
        }

        /// <summary>
        /// Moves the settings: on = write them to the ini next to the exe and use it; off = write them back to Program Files
        /// and delete the ini next to the exe (else the next start would be portable again). The new file is written before
        /// the old one is touched; on any failure the instance keeps its old file.
        /// </summary>
        public bool SetPortable(bool on, out string error)
        {
            lock (_gate)
            {
                error = null;
                string oldPath = _settingsPath;
                if (on)
                {
                    if (RunsFromProtectedDir) { error = L.T("M-Helper runs from Program Files: its settings already sit next to it."); return false; }
                    if (IsLinkReparsePoint(ExeDirectory) || IsLinkReparsePoint(PortableSettingsPath)) { error = L.F("Refusing to use reparse point / junction at '{0}'.", ExeDirectory); return false; }
                    _settingsPath = PortableSettingsPath;
                    if (!SaveLocked(out error) || !File.Exists(_settingsPath)) { _settingsPath = oldPath; if (error == null) error = L.T("Could not save the setting."); return false; }
                    return true;
                }

                _settingsPath = DefaultSettingsPath;
                if (!SaveLocked(out error)) { _settingsPath = oldPath; return false; }
                try
                {
                    string local = PortableSettingsPath;
                    if (File.Exists(local) && !IsLinkReparsePoint(local) && !RunsFromProtectedDir) File.Delete(local);
                }
                catch (Exception ex)
                {
                    // Still there: the next start would read it, so stay portable now too.
                    _settingsPath = oldPath;
                    error = ex.Message;
                    return false;
                }
                return true;
            }
        }

        public static string ProtectedConfigDir
        {
            // Stored under %ProgramFiles%\M-Helper so standard users can NEVER pre-create the folder,
            // plant NTFS directory junctions, or retain Creator-Owner WRITE_DAC rights.
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "M-Helper"); }
        }

        public static string DefaultSettingsPath
        {
            get { return Path.Combine(ProtectedConfigDir, "m-helper.ini"); }
        }

        public static bool IsReparsePointOrSymlink(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path)) return false;
                FileAttributes attr = File.GetAttributes(path);
                return (attr & FileAttributes.ReparsePoint) != 0;
            }
            catch
            {
                return true;
            }
        }

        internal static void EnsureProtectedConfigDirectory(string dirPath)
        {
            if (string.IsNullOrEmpty(dirPath)) return;
            if (IsReparsePointOrSymlink(dirPath))
                throw new InvalidOperationException(L.F("Refusing to use reparse point / junction at '{0}'.", dirPath));

            var sec = new DirectorySecurity();
            sec.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            sec.SetAccessRuleProtection(true, false);
            sec.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.ReadAndExecute,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            if (!Directory.Exists(dirPath))
                Directory.CreateDirectory(dirPath, sec);
            else
                Directory.SetAccessControl(dirPath, sec);
        }

        public bool CrashGuardTriggered
        {
            get { lock (_gate) return _crashGuardTriggered; }
        }

        private const string KeyCpuTuneHeld = "Cpu.TuneHeld";

        /// <summary>
        /// The PC crashed right after CPU tuning: nothing sends it by itself any more (auto-apply, a mode change with
        /// per-mode settings, Game mode) until the user presses Apply in Fans + Power. Kept across restarts.
        /// </summary>
        public bool CpuTuneHeld { get { return GetExtraBool(KeyCpuTuneHeld, false); } }

        public RyzenSnapshotSettings GetSnapshot()
        {
            lock (_gate)
            {
                return new RyzenSnapshotSettings
                {
                    AutoApplyOnStartup = _ryzenAutoApplyOnStartup,
                    CoEnabled = _ryzenCoEnabled,
                    CoAllCore = _ryzenCoAllCore,
                    TdpEnabled = _ryzenTdpEnabled,
                    TdpWatts = _ryzenTdpWatts,
                    TempEnabled = _ryzenTempEnabled,
                    TempLimitC = _ryzenTempLimitC,
                    CrashGuardTriggered = _crashGuardTriggered
                };
            }
        }

        public void UpdateRyzenPreferences(bool autoApply, bool coEn, int co, bool tdpEn, int tdp, bool tempEn, int temp)
        {
            lock (_gate)
            {
                _ryzenAutoApplyOnStartup = autoApply && _categories.ShowRyzenTuning;
                _ryzenCoEnabled = coEn;
                _ryzenCoAllCore = co;
                _ryzenTdpEnabled = tdpEn;
                _ryzenTdpWatts = tdp;
                _ryzenTempEnabled = tempEn;
                _ryzenTempLimitC = temp;
                if (_ryzenAutoApplyOnStartup) _crashGuardTriggered = false;
                _extra.Remove(KeyCpuTuneHeld);
            }
        }

        public IntelSnapshotSettings GetIntelSnapshot()
        {
            lock (_gate)
            {
                return new IntelSnapshotSettings
                {
                    AutoApplyOnStartup = _intelAutoApplyOnStartup,
                    Pl1Enabled = _intelPl1Enabled,
                    Pl1Watts = _intelPl1Watts,
                    Pl2Enabled = _intelPl2Enabled,
                    Pl2Watts = _intelPl2Watts,
                    TempEnabled = _intelTempEnabled,
                    TempLimitC = _intelTempLimitC,
                    UvEnabled = _intelUvEnabled,
                    UvMv = _intelUvMv,
                    UvCacheMv = _intelUvLinked ? _intelUvMv : _intelUvCacheMv,
                    UvLinked = _intelUvLinked,
                    CrashGuardTriggered = _intelCrashGuardTriggered
                };
            }
        }

        public void UpdateIntelPreferences(bool autoApply, bool pl1En, int pl1, bool pl2En, int pl2, bool tempEn, int temp)
        {
            lock (_gate)
            {
                _intelAutoApplyOnStartup = autoApply && _categories.ShowRyzenTuning;
                _intelPl1Enabled = pl1En;
                _intelPl1Watts = Math.Max(IntelMsrController.MinPl1W, Math.Min(IntelMsrController.MaxPl1W, pl1));
                _intelPl2Enabled = pl2En;
                _intelPl2Watts = Math.Max(IntelMsrController.MinPl2W, Math.Min(IntelMsrController.MaxPl2W, pl2));
                _intelTempEnabled = tempEn;
                _intelTempLimitC = Math.Max(IntelMsrController.MinTempC, Math.Min(IntelMsrController.MaxTempC, temp));
                if (_intelAutoApplyOnStartup) _intelCrashGuardTriggered = false;
                _extra.Remove(KeyCpuTuneHeld);
            }
        }

        public void UpdateIntelUndervolt(bool enabled, int mv)
        {
            UpdateIntelUndervolt(enabled, mv, mv, true);
        }

        public void UpdateIntelUndervolt(bool enabled, int coreMv, int cacheMv, bool linked)
        {
            lock (_gate)
            {
                _intelUvEnabled = enabled;
                _intelUvMv = Math.Max(IntelMsrController.MinUvMv, Math.Min(IntelMsrController.MaxUvMv, coreMv));
                _intelUvLinked = linked;
                _intelUvCacheMv = linked ? _intelUvMv : Math.Max(IntelMsrController.MinUvMv, Math.Min(IntelMsrController.MaxUvMv, cacheMv));
            }
        }

        public HotkeySettings GetHotkeySettings()
        {
            lock (_gate)
            {
                return new HotkeySettings
                {
                    Enabled = _hotkeysEnabled,
                    ShowOsd = _hotkeyOsd,
                    MicLed = _hotkeyMicLed,
                    Map = _hotkeyMap != null
                        ? new Dictionary<string, HotkeyAction>(_hotkeyMap, StringComparer.Ordinal)
                        : HotkeyCatalog.Defaults()
                };
            }
        }

        public void UpdateHotkeySettings(bool enabled, bool showOsd, bool? micLed, Dictionary<string, HotkeyAction> map)
        {
            lock (_gate)
            {
                _hotkeysEnabled = enabled;
                _hotkeyOsd = showOsd;
                _hotkeyMicLed = micLed;
                if (map == null)
                {
                    _hotkeyMap = null;
                }
                else
                {
                    var copy = new Dictionary<string, HotkeyAction>(StringComparer.Ordinal);
                    foreach (KeyValuePair<string, HotkeyAction> kv in map)
                    {
                        if (copy.Count >= HotkeyCatalog.MaxKeys) break;
                        if (HotkeyCatalog.IsValidKeyId(kv.Key) && Enum.IsDefined(typeof(HotkeyAction), kv.Value))
                            copy[kv.Key] = kv.Value;
                    }
                    _hotkeyMap = copy;
                }
            }
        }

        // ---- Per-mode settings: fan curve + CPU limits remembered per performance mode ----
        private static readonly string[] PerModeKeys =
        {
            "CustomFanEnabled", "CustomFanCpu", "CustomFanGpu", "CustomFanCurveCpu", "CustomFanCurveGpu",
            "IntelPl1Enabled", "IntelPl1Watts", "IntelPl2Enabled", "IntelPl2Watts", "IntelTempEnabled", "IntelTempLimitC",
            "RyzenTdpEnabled", "RyzenTdpWatts", "RyzenTempEnabled", "RyzenTempLimitC"
        };

        internal const string KeyPerMode = "Mode.PerMode";

        public bool PerModeEnabled
        {
            get { return GetExtraBool(KeyPerMode, false); }
            set { SetExtra(KeyPerMode, value); }
        }

        /// <summary>Stores the current fan curve + CPU limits as the profile of this mode.</summary>
        public void CaptureModeProfile(string mode) { CaptureKeys("Mode." + mode + ".", PerModeKeys); }

        /// <summary>Loads this mode's profile into the live settings. False when the mode has none yet (settings stay as they are).</summary>
        public bool RestoreModeProfile(string mode) { return RestoreKeys("Mode." + mode + ".", PerModeKeys); }

        // ---- Game mode: a full profile (per-mode keys + undervolt / Curve Optimizer) swapped in while a game runs ----
        // Game.Profile.* = the game profile, Game.Saved.* = everyday settings while a game runs, Game.Active = swap in effect.
        // Not under "Mode." so ClearModeProfiles never wipes it. Performance mode / Cooler Boost: Game.Profile.Shift / .CoolerBoost.
        internal static readonly string[] GameKeys =
        {
            "CustomFanEnabled", "CustomFanCpu", "CustomFanGpu", "CustomFanCurveCpu", "CustomFanCurveGpu",
            "IntelPl1Enabled", "IntelPl1Watts", "IntelPl2Enabled", "IntelPl2Watts", "IntelTempEnabled", "IntelTempLimitC",
            "IntelUvEnabled", "IntelUvMv", "IntelUvCacheMv", "IntelUvLinked",
            "RyzenTdpEnabled", "RyzenTdpWatts", "RyzenTempEnabled", "RyzenTempLimitC",
            "RyzenCoEnabled", "RyzenCoAllCore"
        };
        public const string GameProfilePrefix = "Game.Profile.", GameSavedPrefix = "Game.Saved.";

        public bool HasGameProfile { get { lock (_gate) return _extra.ContainsKey(GameProfilePrefix + "Saved"); } }
        public void CaptureGameKeys(string prefix) { CaptureKeys(prefix, GameKeys); }
        public bool RestoreGameKeys(string prefix) { return RestoreKeys(prefix, GameKeys); }

        private void CaptureKeys(string prefix, string[] keys)
        {
            lock (_gate)
            {
                var sb = new StringBuilder();
                AppendIniLines(sb);
                var wanted = new HashSet<string>(keys, StringComparer.Ordinal);
                foreach (string k in keys) _extra.Remove(prefix + k);   // no stale values from an older capture
                foreach (string line in sb.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq);
                    if (wanted.Contains(k)) _extra[prefix + k] = line.Substring(eq + 1);
                }
                _extra[prefix + "Saved"] = "True";
            }
        }

        private bool RestoreKeys(string prefix, string[] keys)
        {
            lock (_gate)
            {
                if (!_extra.ContainsKey(prefix + "Saved")) return false;
                // Keys a profile lacks (e.g. no fan curve saved) fall back to "off".
                var set = new HashSet<string>(keys, StringComparer.Ordinal);
                _customFanEnabled = false;
                // The previous mode's curve must not stay behind (the editor would show it as this mode's).
                if (set.Contains("CustomFanCurveCpu")) { _drawnFanCpuSpeeds = null; _drawnFanGpuSpeeds = null; _customFanCpuSpeeds = null; _customFanGpuSpeeds = null; }
                _intelPl1Enabled = _intelPl2Enabled = _intelTempEnabled = false;
                _ryzenTdpEnabled = _ryzenTempEnabled = false;
                if (set.Contains("IntelUvEnabled")) _intelUvEnabled = false;
                if (set.Contains("RyzenCoEnabled")) _ryzenCoEnabled = false;
                foreach (string key in keys)
                {
                    string v;
                    if (_extra.TryGetValue(prefix + key, out v)) ParseKey(this, key, v);
                }
                if (!_categories.ShowCustomFanCurves || _customFanCpuSpeeds == null || _customFanGpuSpeeds == null)
                    _customFanEnabled = false;
                return true;
            }
        }

        /// <summary>
        /// Startup after a crash / kill during a game: puts the everyday settings back before anything is auto-applied.
        /// A crash inside the 60 s CPU-tuning guard during a game blames the game profile's CPU part, not everyday auto-apply.
        /// </summary>
        private void RecoverFromGameLocked()
        {
            string act;
            if (!_extra.TryGetValue("Game.Active", out act) || act != "True") return;
            bool hadEveryday = _extra.ContainsKey(GameSavedPrefix + "Saved");
            // Record before the flags below are cleared: MainForm resets a still-applied game undervolt / CO from these.
            string gv;
            bool hadUv = _intelUvEnabled || (_extra.TryGetValue(GameProfilePrefix + "IntelUvEnabled", out gv) && string.Equals(gv, "True", StringComparison.OrdinalIgnoreCase));
            bool hadCo = _ryzenCoEnabled || (_extra.TryGetValue(GameProfilePrefix + "RyzenCoEnabled", out gv) && string.Equals(gv, "True", StringComparison.OrdinalIgnoreCase));
            _extra["Game.CrashHadUv"] = hadUv ? "True" : "False";
            _extra["Game.CrashHadCo"] = hadCo ? "True" : "False";
            if (_ryzenApplyPending || _intelApplyPending)
            {
                _ryzenApplyPending = false;
                _intelApplyPending = false;
                foreach (string k in new[] { "IntelPl1Enabled", "IntelPl2Enabled", "IntelTempEnabled", "IntelUvEnabled",
                                             "RyzenTdpEnabled", "RyzenTempEnabled", "RyzenCoEnabled" })
                    _extra[GameProfilePrefix + k] = "False";
                _extra["Game.CpuCrash"] = "True";
            }
            if (hadEveryday) RestoreKeys(GameSavedPrefix, GameKeys);
            _extra["Game.Active"] = "False";
            _extra["Game.Recovered"] = "True";   // MainForm puts the performance mode / Cooler Boost back and resets UV / CO
        }

        public void ClearModeProfiles()
        {
            lock (_gate)
            {
                var drop = new List<string>();
                foreach (string k in _extra.Keys) if (k.StartsWith("Mode.", StringComparison.Ordinal) && k != "Mode.PerMode") drop.Add(k);
                foreach (string k in drop) _extra.Remove(k);
            }
        }

        private static bool IsSafeExtraKey(string k)
        {
            if (k.Length > 64) return false;
            foreach (char c in k)
                if (!(char.IsLetterOrDigit(c) || c == '.' || c == '_')) return false;
            return true;
        }

        /// <summary>Feature setting stored as "Area.Key=value" (Area.Key = letters/digits/_ with a dot). Null when absent.</summary>
        public string GetExtra(string key)
        {
            lock (_gate)
            {
                string v;
                return _extra.TryGetValue(key, out v) ? v : null;
            }
        }

        public string GetExtra(string key, string fallback)
        {
            return GetExtra(key) ?? fallback;
        }

        public int GetExtraInt(string key, int fallback)
        {
            int v;
            return int.TryParse(GetExtra(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        public bool GetExtraBool(string key, bool fallback)
        {
            bool v;
            return bool.TryParse(GetExtra(key), out v) ? v : fallback;
        }

        /// <summary>Sets (or with null removes) a feature setting. Call Save() afterwards. Value must be one line.</summary>
        public void SetExtra(string key, string value)
        {
            if (key == null || key.IndexOf('.') <= 0 || !IsSafeExtraKey(key))
                throw new ArgumentException("Extra setting keys look like Area.Key", "key");
            lock (_gate)
            {
                if (value == null) { _extra.Remove(key); return; }
                value = value.Replace("\r", " ").Replace("\n", " ");
                if (_extra.Count >= MaxExtraKeys && !_extra.ContainsKey(key)) return;
                _extra[key] = value;
            }
        }

        public void SetExtra(string key, int value) { SetExtra(key, value.ToString(CultureInfo.InvariantCulture)); }
        public void SetExtra(string key, bool value) { SetExtra(key, value.ToString()); }

        public KeyboardRgbSettings GetRgbSettings()
        {
            lock (_gate)
            {
                return new KeyboardRgbSettings
                {
                    Mode = _rgbMode,
                    ColorRgb = _rgbColor,
                    BrightnessPct = _rgbBrightness,
                    SpeedPct = _rgbSpeedPct,
                    SpeedSource = _rgbSpeedSource,
                    ColorSource = _rgbColorSource,
                    BrightnessSource = _rgbBrightnessSource,
                    SpeedMaxPct = _rgbSpeedMaxPct,
                    BrightnessMaxPct = _rgbBrightnessMaxPct,
                    TempLowC = _rgbTempLowC,
                    TempHighC = _rgbTempHighC,
                    FollowColors = (int[])_rgbFollowColors.Clone(),
                    EffectSource = _rgbEffectSource,
                    BusyMode = _rgbBusyMode,
                    EffectSwitchPct = _rgbEffectSwitchPct,
                    EffectColors = (int[])_rgbEffectColors.Clone(),
                    WhiteR = _rgbWhiteR,
                    WhiteG = _rgbWhiteG,
                    WhiteB = _rgbWhiteB,
                    SteelSeriesReapply = _rgbSteelSeriesReapply,
                    KeyColors = new Dictionary<byte, int>(_rgbKeyColors),
                    LightbarOn = _lightbarOn,
                    LightbarSync = _lightbarSync,
                    LightbarPattern = _lightbarPattern,
                    LightbarColorRgb = _lightbarColor,
                    LightbarColor2Rgb = _lightbarColor2,
                    LightbarBrightnessPct = _lightbarBrightness,
                    LightbarReapply = _lightbarReapply
                };
            }
        }

        public void UpdateRgbPreferences(KeyboardRgbMode mode, int colorRgb, int brightnessPct, int speedPct)
        {
            lock (_gate)
            {
                _rgbMode = (KeyboardRgbMode)Math.Max(0, Math.Min(4, (int)mode));
                _rgbColor = colorRgb & 0xFFFFFF;
                _rgbBrightness = Math.Max(0, Math.Min(100, brightnessPct));
                _rgbSpeedPct = Math.Max(0, Math.Min(100, speedPct));
            }
        }

        public void UpdateRgbSources(KeyboardRgbSensor speedSource, KeyboardRgbSensor colorSource, KeyboardRgbSensor brightnessSource)
        {
            lock (_gate)
            {
                _rgbSpeedSource = ClampSensor(speedSource);
                _rgbBrightnessSource = ClampSensor(brightnessSource);
                _rgbColorSource = ClampSensor(colorSource);
            }
        }

        public const int DefaultRgbTempLowC = 40, DefaultRgbTempHighC = 90;
        public const int DefaultRgbEffectSwitchPct = 60, MinRgbEffectSwitchPct = 10, MaxRgbEffectSwitchPct = 90;

        /// <summary>The effect used while busy: a sensor (None = fixed), the effect, and the switch point (% of the range).</summary>
        public void UpdateRgbEffectFollow(KeyboardRgbSensor source, KeyboardRgbMode busyMode, int switchPct)
        {
            lock (_gate)
            {
                _rgbEffectSource = ClampSensor(source);
                _rgbBusyMode = ClampBusyMode(busyMode);
                _rgbEffectSwitchPct = ClampSwitchPct(switchPct);
            }
        }

        private static KeyboardRgbMode ClampBusyMode(KeyboardRgbMode m)
        {
            return m >= KeyboardRgbMode.Static && m <= KeyboardRgbMode.Wave ? m : KeyboardRgbMode.Wave;
        }

        private static int ClampSwitchPct(int v)
        {
            return Math.Max(MinRgbEffectSwitchPct, Math.Min(MaxRgbEffectSwitchPct, v));
        }
        public const int MinRgbTempC = 20, MaxRgbTempC = 100, MinRgbTempSpanC = 10;
        public const int MinRgbFollowColors = 2, MaxRgbFollowColors = 6;
        public static readonly int[] DefaultRgbFollowColors = { 0x0050FF, 0xFF7800, 0xFF0000 };

        /// <summary>The ends of speed / brightness at full load, the temperature range and the follow colours.</summary>
        public void UpdateRgbFollow(int speedMaxPct, int brightnessMaxPct, int tempLowC, int tempHighC, int[] followColors)
        {
            lock (_gate)
            {
                _rgbSpeedMaxPct = Math.Max(0, Math.Min(100, speedMaxPct));
                _rgbBrightnessMaxPct = Math.Max(1, Math.Min(100, brightnessMaxPct));
                ClampTempRange(tempLowC, tempHighC, out _rgbTempLowC, out _rgbTempHighC);
                _rgbFollowColors = ClampFollowColors(followColors);
            }
        }

        public static void ClampTempRange(int low, int high, out int clampedLow, out int clampedHigh)
        {
            // On the window's 5 °C grid, so the drop-downs show exactly what is used.
            low = (int)Math.Round(low / 5.0, MidpointRounding.AwayFromZero) * 5;
            high = (int)Math.Round(high / 5.0, MidpointRounding.AwayFromZero) * 5;
            clampedLow = Math.Max(MinRgbTempC, Math.Min(MaxRgbTempC - MinRgbTempSpanC, low));
            clampedHigh = Math.Max(clampedLow + MinRgbTempSpanC, Math.Min(MaxRgbTempC, high));
        }

        private static int[] ClampFollowColors(int[] colors)
        {
            var list = new List<int>();
            if (colors != null)
                foreach (int c in colors)
                    if (list.Count < MaxRgbFollowColors) list.Add(c & 0xFFFFFF);
            return list.Count >= MinRgbFollowColors ? list.ToArray() : (int[])DefaultRgbFollowColors.Clone();
        }

        private static KeyboardRgbSensor ClampSensor(KeyboardRgbSensor v)
        {
            return (KeyboardRgbSensor)Math.Max(0, Math.Min((int)KeyboardRgbSensor.MaxTemp, (int)v));
        }

        public static bool IsTempSensor(KeyboardRgbSensor v)
        {
            return v == KeyboardRgbSensor.CpuTemp || v == KeyboardRgbSensor.GpuTemp || v == KeyboardRgbSensor.MaxTemp;
        }

        public void UpdateRgbWhiteBalance(int redPct, int greenPct, int bluePct)
        {
            lock (_gate)
            {
                _rgbWhiteR = KeyboardRgbController.ClampWhiteBalance(redPct);
                _rgbWhiteG = KeyboardRgbController.ClampWhiteBalance(greenPct);
                _rgbWhiteB = KeyboardRgbController.ClampWhiteBalance(bluePct);
            }
        }

        public void UpdateRgbKeyColors(IDictionary<byte, int> keyColors)
        {
            var copy = new Dictionary<byte, int>();
            if (keyColors != null)
                foreach (KeyValuePair<byte, int> kv in keyColors)
                    if (KeyboardRgbController.IsKlcKey(kv.Key)) copy[kv.Key] = kv.Value & 0xFFFFFF;
            lock (_gate) { _rgbKeyColors = copy; }
        }

        public void UpdateLightbarPreferences(bool on, bool sync, int colorRgb, int brightnessPct)
        {
            lock (_gate)
            {
                _lightbarOn = on;
                _lightbarSync = sync;
                _lightbarColor = colorRgb & 0xFFFFFF;
                _lightbarBrightness = Math.Max(0, Math.Min(100, brightnessPct));
            }
        }

        public void UpdateLightbarPreferences(bool on, bool sync, LightbarPattern pattern, int colorRgb, int color2Rgb, int brightnessPct)
        {
            lock (_gate)
            {
                _lightbarOn = on;
                _lightbarSync = sync;
                _lightbarPattern = pattern;
                _lightbarColor = colorRgb & 0xFFFFFF;
                _lightbarColor2 = color2Rgb & 0xFFFFFF;
                _lightbarBrightness = Math.Max(0, Math.Min(100, brightnessPct));
            }
        }

        public void SetLightbarReapply(bool enabled)
        {
            lock (_gate) { _lightbarReapply = enabled; }
        }

        /// <summary>SteelSeries keyboards: M-Helper sends the saved lighting again at startup and after sleep once this is set.</summary>
        public void SetRgbSteelSeriesReapply(bool on)
        {
            lock (_gate) { _rgbSteelSeriesReapply = on; }
        }

        public const int MaxRgbEffectColors = 6;

        public void UpdateRgbEffectColors(int[] colors)
        {
            lock (_gate)
            {
                var list = new List<int>();
                if (colors != null)
                    foreach (int c in colors)
                        if (list.Count < MaxRgbEffectColors) list.Add(c & 0xFFFFFF);
                _rgbEffectColors = list.ToArray();
            }
        }

        public bool GetLargeText()
        {
            lock (_gate)
            {
                return _uiLargeText;
            }
        }

        public void SetLargeText(bool large)
        {
            lock (_gate)
            {
                _uiLargeText = large;
            }
        }

        public CustomFanSettings GetCustomFanSettings()
        {
            lock (_gate)
            {
                bool valid = _customFanCpuSpeeds != null && _customFanCpuSpeeds.Length == 7 &&
                             _customFanGpuSpeeds != null && _customFanGpuSpeeds.Length == 7;
                return new CustomFanSettings
                {
                    Enabled = _customFanEnabled && valid,
                    CpuSpeeds = valid ? (int[])_customFanCpuSpeeds.Clone() : null,
                    GpuSpeeds = valid ? (int[])_customFanGpuSpeeds.Clone() : null
                };
            }
        }

        public void UpdateCustomFanSettings(bool enabled, int[] cpuSpeeds, int[] gpuSpeeds)
        {
            lock (_gate)
            {
                if (enabled && cpuSpeeds != null && gpuSpeeds != null && cpuSpeeds.Length == 7 && gpuSpeeds.Length == 7)
                {
                    int[] cpu = MsiAcpi.SanitizeFanSpeeds(cpuSpeeds);
                    int[] gpu = MsiAcpi.SanitizeFanSpeeds(gpuSpeeds);
                    if (!IsManualPair(cpu, gpu))
                    {
                        _drawnFanCpuSpeeds = (int[])cpu.Clone();
                        _drawnFanGpuSpeeds = (int[])gpu.Clone();
                    }
                    else if (_drawnFanCpuSpeeds == null && IsDrawnPair(_customFanCpuSpeeds, _customFanGpuSpeeds))
                    {
                        // An ini from before the separate slot: keep the drawn curve before the fixed speed replaces it.
                        _drawnFanCpuSpeeds = (int[])_customFanCpuSpeeds.Clone();
                        _drawnFanGpuSpeeds = (int[])_customFanGpuSpeeds.Clone();
                    }
                    _customFanCpuSpeeds = cpu;
                    _customFanGpuSpeeds = gpu;
                    _customFanEnabled = _categories.ShowCustomFanCurves;
                }
                else
                {
                    _customFanEnabled = false;
                }
            }
        }

        /// <summary>
        /// The user's drawn curve, for the curve editor: kept when a fixed speed or Auto is used later. False when none
        /// was ever drawn (only a fixed speed, or nothing).
        /// </summary>
        public bool TryGetDrawnFanCurve(out int[] cpu, out int[] gpu)
        {
            lock (_gate)
            {
                int[] c = _drawnFanCpuSpeeds, g = _drawnFanGpuSpeeds;
                if (c == null || g == null) { c = _customFanCpuSpeeds; g = _customFanGpuSpeeds; }
                if (!IsDrawnPair(c, g)) { cpu = null; gpu = null; return false; }
                cpu = (int[])c.Clone();
                gpu = (int[])g.Clone();
                return true;
            }
        }

        // ---- named fan curves the user saves and picks by hand (tomek #1) ----
        // One line each, "FanPreset.N=cpu7;gpu7;name" (name last, so it may hold ';'). Not part of the per-mode or
        // Game profile keys: the same list in every mode.

        public const int MaxFanPresets = 8;
        public const int MaxFanPresetName = 32;
        private const string FanPresetPrefix = "FanPreset.";

        public sealed class FanPreset
        {
            public string Name;
            public int[] Cpu, Gpu;
        }

        /// <summary>The saved named curves, in slot order. Unreadable lines are skipped.</summary>
        public List<FanPreset> GetFanPresets()
        {
            lock (_gate)   // one consistent read of all slots (the lock is re-entrant: GetExtra takes it too)
            {
                var list = new List<FanPreset>();
                for (int n = 1; n <= MaxFanPresets; n++)
                {
                    FanPreset p = ReadFanPreset(n);
                    if (p != null) list.Add(p);
                }
                return list;
            }
        }

        private FanPreset ReadFanPreset(int slot)
        {
            string raw = GetExtra(FanPresetPrefix + slot.ToString(CultureInfo.InvariantCulture));
            if (string.IsNullOrEmpty(raw)) return null;
            string[] parts = raw.Split(new[] { ';' }, 3);
            int[] cpu, gpu;
            if (parts.Length != 3 || !TryParseFanCurve(parts[0], out cpu) || !TryParseFanCurve(parts[1], out gpu)) return null;
            string name = CleanFanPresetName(parts[2]);
            if (name.Length == 0) return null;
            return new FanPreset { Name = name, Cpu = cpu, Gpu = gpu };
        }

        public static string CleanFanPresetName(string name)
        {
            string s = (name ?? "").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
            if (s.Length > MaxFanPresetName) s = s.Substring(0, MaxFanPresetName).TrimEnd();
            return s;
        }

        private int FindFanPresetSlot(string name)
        {
            for (int n = 1; n <= MaxFanPresets; n++)
            {
                FanPreset p = ReadFanPreset(n);
                if (p != null && string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)) return n;
            }
            return 0;
        }

        public bool HasFanPreset(string name)
        {
            return FindFanPresetSlot(CleanFanPresetName(name)) > 0;
        }

        /// <summary>
        /// True when the next normal start has recovery to do (a game swap left on, a CPU apply that never finished).
        /// The --fancurve command then leaves the file alone, so that recovery and its warning still happen.
        /// </summary>
        public bool NeedsStartupRecovery
        {
            get
            {
                lock (_gate)
                {
                    string ga;
                    return _ryzenApplyPending || _intelApplyPending || (_extra.TryGetValue("Game.Active", out ga) && ga == "True");
                }
            }
        }

        /// <summary>The saved curve with this name (any case), or null.</summary>
        public FanPreset FindFanPreset(string name)
        {
            lock (_gate)
            {
                int slot = FindFanPresetSlot(CleanFanPresetName(name));
                return slot > 0 ? ReadFanPreset(slot) : null;
            }
        }

        /// <summary>
        /// Saves a named curve (same name, any case: replaced). False when the name is empty, the curve is not 7 + 7
        /// speeds, or all slots are taken. Call Save() afterwards.
        /// </summary>
        public bool SaveFanPreset(string name, int[] cpu, int[] gpu)
        {
            name = CleanFanPresetName(name);
            if (name.Length == 0 || cpu == null || gpu == null || cpu.Length != 7 || gpu.Length != 7) return false;
            lock (_gate) { return SaveFanPresetLocked(name, cpu, gpu); }
        }

        // Find-a-slot and write in one step, so two saves can't pick the same free slot.
        private bool SaveFanPresetLocked(string name, int[] cpu, int[] gpu)
        {
            int slot = FindFanPresetSlot(name);
            if (slot == 0)
                for (int n = 1; n <= MaxFanPresets && slot == 0; n++)
                    if (ReadFanPreset(n) == null) slot = n;
            if (slot == 0) return false;
            string key = FanPresetPrefix + slot.ToString(CultureInfo.InvariantCulture);
            string value = FormatFanCurve(MsiAcpi.SanitizeFanSpeeds(cpu)) + ";" + FormatFanCurve(MsiAcpi.SanitizeFanSpeeds(gpu)) + ";" + name;
            SetExtra(key, value);
            return GetExtra(key) == value;   // SetExtra skips new keys once the settings file holds MaxExtraKeys of them
        }

        public bool DeleteFanPreset(string name)
        {
            lock (_gate)
            {
                int slot = FindFanPresetSlot(CleanFanPresetName(name));
                if (slot == 0) return false;
                SetExtra(FanPresetPrefix + slot.ToString(CultureInfo.InvariantCulture), (string)null);
                return true;
            }
        }

        // ---- named SteelSeries per-key colour layouts (up to 8 slots in _extra) ----
        // Format: "KeyPreset.N=RRGGBB;04:FF0000,1A:00FF00;name" (name last, so it may hold ';').

        public const int MaxKeyPresets = 8;
        private const string KeyPresetPrefix = "KeyPreset.";

        public sealed class KeyLayoutPreset
        {
            public string Name;
            public int BaseColorRgb;
            public Dictionary<byte, int> KeyColors;
        }

        internal static string FormatKeyColors(IDictionary<byte, int> map)
        {
            if (map == null || map.Count == 0) return "";
            var parts = new List<string>(map.Count);
            foreach (KeyValuePair<byte, int> kv in map)
                if (KeyboardRgbController.IsKlcKey(kv.Key))
                    parts.Add(kv.Key.ToString("X2", CultureInfo.InvariantCulture) + ":" + (kv.Value & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture));
            return string.Join(",", parts.ToArray());
        }

        internal static Dictionary<byte, int> ParseKeyColors(string text)
        {
            var map = new Dictionary<byte, int>();
            if (string.IsNullOrEmpty(text)) return map;
            foreach (string part in text.Split(','))
            {
                string[] kc = part.Trim().Split(':');
                byte code; int c;
                if (kc.Length == 2 &&
                    byte.TryParse(kc[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code) &&
                    int.TryParse(kc[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out c) &&
                    KeyboardRgbController.IsKlcKey(code))
                    map[code] = c & 0xFFFFFF;
            }
            return map;
        }

        public List<KeyLayoutPreset> GetKeyPresets()
        {
            lock (_gate)
            {
                var list = new List<KeyLayoutPreset>();
                for (int n = 1; n <= MaxKeyPresets; n++)
                {
                    KeyLayoutPreset p = ReadKeyPreset(n);
                    if (p != null) list.Add(p);
                }
                return list;
            }
        }

        private KeyLayoutPreset ReadKeyPreset(int slot)
        {
            string raw = GetExtra(KeyPresetPrefix + slot.ToString(CultureInfo.InvariantCulture));
            if (string.IsNullOrEmpty(raw)) return null;
            string[] parts = raw.Split(new[] { ';' }, 3);
            int baseRgb;
            if (parts.Length != 3 || !int.TryParse(parts[0].Trim().TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out baseRgb))
                return null;
            string name = CleanFanPresetName(parts[2]);
            if (name.Length == 0) return null;
            return new KeyLayoutPreset
            {
                Name = name,
                BaseColorRgb = baseRgb & 0xFFFFFF,
                KeyColors = ParseKeyColors(parts[1])
            };
        }

        private int FindKeyPresetSlot(string name)
        {
            for (int n = 1; n <= MaxKeyPresets; n++)
            {
                KeyLayoutPreset p = ReadKeyPreset(n);
                if (p != null && string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)) return n;
            }
            return 0;
        }

        public KeyLayoutPreset FindKeyPreset(string name)
        {
            lock (_gate)
            {
                int slot = FindKeyPresetSlot(CleanFanPresetName(name));
                return slot > 0 ? ReadKeyPreset(slot) : null;
            }
        }

        public bool SaveKeyPreset(string name, int baseColorRgb, IDictionary<byte, int> keyColors)
        {
            name = CleanFanPresetName(name);
            if (name.Length == 0) return false;
            lock (_gate)
            {
                int slot = 0, firstFree = 0;
                for (int n = 1; n <= MaxKeyPresets; n++)
                {
                    KeyLayoutPreset p = ReadKeyPreset(n);
                    if (p == null) { if (firstFree == 0) firstFree = n; }
                    else if (string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)) { slot = n; break; }
                }
                if (slot == 0) slot = firstFree;
                if (slot == 0) return false;
                string key = KeyPresetPrefix + slot.ToString(CultureInfo.InvariantCulture);
                string value = (baseColorRgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture) + ";" + FormatKeyColors(keyColors) + ";" + name;
                SetExtra(key, value);
                return true;
            }
        }

        public bool DeleteKeyPreset(string name)
        {
            lock (_gate)
            {
                int slot = FindKeyPresetSlot(CleanFanPresetName(name));
                if (slot == 0) return false;
                SetExtra(KeyPresetPrefix + slot.ToString(CultureInfo.InvariantCulture), (string)null);
                return true;
            }
        }

        private static bool IsManualPair(int[] cpu, int[] gpu)
        {
            return FanLink.IsManualSpeed(cpu) && FanLink.IsManualSpeed(gpu);
        }

        private static bool IsDrawnPair(int[] cpu, int[] gpu)
        {
            return cpu != null && gpu != null && cpu.Length == 7 && gpu.Length == 7 && !IsManualPair(cpu, gpu);
        }

        public void ClearCustomFanAutoApply()
        {
            lock (_gate)
            {
                _customFanEnabled = false;
            }
        }

        /// <summary>
        /// Remembers the laptop's own Auto fan table (one ini line per EC firmware), so "back to Auto" restores it even
        /// when M-Helper starts while a custom curve is active and cannot read it. The first table seen wins: later ones
        /// could be a custom table another tool left under Auto. Call once, before anything writes the fans.
        /// </summary>
        public void SyncStockFanTable(MsiAcpi acpi)
        {
            if (acpi == null || !acpi.CanWrite || string.IsNullOrEmpty(acpi.EcFirmware)) return;
            var key = new StringBuilder("Fan.Stock_");
            foreach (char ch in acpi.EcFirmware)
                key.Append((ch >= '0' && ch <= '9') || (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') ? ch : '_');

            int[] cpu, gpu;
            string[] saved = (GetExtra(key.ToString()) ?? "").Split(';');
            if (saved.Length == 2 && TryParseSeven(saved[0], out cpu) && TryParseSeven(saved[1], out gpu)
                && acpi.SetStockFanTable(cpu, gpu)) return;

            if (!acpi.TryGetStockFanTable(out cpu, out gpu)) return;
            lock (_gate)
            {
                // The user's own curve sitting under Auto: not proof of what the laptop's table is, so do not keep it.
                if (SameCurve(cpu, _customFanCpuSpeeds) && SameCurve(gpu, _customFanGpuSpeeds)) return;
            }
            SetExtra(key.ToString(), FormatFanCurve(cpu) + ";" + FormatFanCurve(gpu));
            // No ini yet, or it could not be read: saving now would write defaults over the user's settings.
            // The line then goes out with the next ordinary save.
            if (!_loadedFromFile) return;
            string ignoreErr;
            Save(out ignoreErr);
        }

        private static bool SameCurve(int[] a, int[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static bool TryParseFanCurve(string raw, out int[] speeds)
        {
            int[] parsed;
            speeds = TryParseSeven(raw, out parsed) ? MsiAcpi.SanitizeFanSpeeds(parsed) : null;
            return speeds != null;
        }

        private static bool TryParseSeven(string raw, out int[] values)
        {
            values = null;
            if (string.IsNullOrEmpty(raw)) return false;
            string[] parts = raw.Split(',');
            if (parts.Length != 7) return false;
            int[] parsed = new int[7];
            for (int i = 0; i < 7; i++)
            {
                int val;
                if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out val))
                    return false;
                parsed[i] = val;
            }
            values = parsed;
            return true;
        }

        private static string FormatFanCurve(int[] speeds)
        {
            string[] parts = new string[7];
            for (int i = 0; i < 7; i++)
                parts[i] = speeds[i].ToString(CultureInfo.InvariantCulture);
            return string.Join(",", parts);
        }

        public UiCategorySettings GetCategories()
        {
            lock (_gate)
            {
                return _categories.Clone();
            }
        }

        public void UpdateCategories(UiCategorySettings updated)
        {
            lock (_gate)
            {
                _categories = updated != null ? updated.Clone() : new UiCategorySettings();
                // Never run background SMU/MSR startup/wake auto-apply if CPU Tuning category is disabled
                if (!_categories.ShowRyzenTuning)
                {
                    _ryzenAutoApplyOnStartup = false;
                    _intelAutoApplyOnStartup = false;
                }
                // Never run background custom fan startup/wake auto-apply if Custom Fan Curves category is disabled
                if (!_categories.ShowCustomFanCurves)
                {
                    _customFanEnabled = false;
                }
            }
        }

        /// <summary>
        /// Remembers the categories, what switching one off clears (auto-apply, custom fan curve) and the given feature
        /// settings. Calling the result puts them back: for a window whose save failed.
        /// </summary>
        public Action RememberForUndo(params string[] extraKeys)
        {
            lock (_gate)
            {
                UiCategorySettings cats = _categories.Clone();
                bool ryzenAuto = _ryzenAutoApplyOnStartup, intelAuto = _intelAutoApplyOnStartup, fan = _customFanEnabled;
                var old = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string k in extraKeys) { string v; old[k] = _extra.TryGetValue(k, out v) ? v : null; }
                return delegate
                {
                    lock (_gate)
                    {
                        _categories = cats;
                        _ryzenAutoApplyOnStartup = ryzenAuto;
                        _intelAutoApplyOnStartup = intelAuto;
                        _customFanEnabled = fan;
                        foreach (KeyValuePair<string, string> kv in old)
                            if (kv.Value == null) _extra.Remove(kv.Key); else _extra[kv.Key] = kv.Value;
                    }
                };
            }
        }

        public void SetServiceOriginalStart(string serviceName, int startType)
        {
            if (string.IsNullOrEmpty(serviceName)) return;
            if (startType != 2 && startType != 3) return;
            lock (_gate)
            {
                _msiServiceOriginalStart[serviceName] = startType;
            }
        }

        public int GetServiceOriginalStart(string serviceName, int fallback)
        {
            lock (_gate)
            {
                int val;
                return _msiServiceOriginalStart.TryGetValue(serviceName, out val) ? val : fallback;
            }
        }

        public static AppSettings Load()
        {
            return LoadFrom(null);
        }

        /// <summary>Same as Load() but without crash-guard / game recovery and never saves: for read-only users (hardware report).</summary>
        public static AppSettings LoadReadOnly()
        {
            return LoadFrom(null, true);
        }

        public static AppSettings LoadFrom(string explicitPath)
        {
            return LoadFrom(explicitPath, false);
        }

        private static AppSettings LoadFrom(string explicitPath, bool readOnly)
        {
            var s = new AppSettings(explicitPath);
            try
            {
                string path = null;
                if (!string.IsNullOrEmpty(explicitPath))
                {
                    if (File.Exists(explicitPath) && !IsReparsePointOrSymlink(explicitPath))
                        path = explicitPath;
                }
                else
                {
                    // Portable mode (an m-helper.ini next to the exe, never for the Program Files copy): that file.
                    // Otherwise only the Admin-protected %ProgramFiles%\M-Helper\m-helper.ini.
                    if (PortableFilePresent)
                    {
                        path = PortableSettingsPath;
                    }
                    else if (File.Exists(DefaultSettingsPath) &&
                        !IsReparsePointOrSymlink(DefaultSettingsPath) &&
                        !IsReparsePointOrSymlink(ProtectedConfigDir))
                    {
                        path = DefaultSettingsPath;
                    }
                }

                if (path == null) return s;

                s._unreadPath = path;   // cleared once it was read
                var lineList = new List<string>();
                using (FileStream fs = OpenSettingsForRead(path))
                {
                    if (fs.Length > 65536) return s;
                    byte[] rawBytes = new byte[65537];
                    int total = 0;
                    int n;
                    while (total < rawBytes.Length && (n = fs.Read(rawBytes, total, rawBytes.Length - total)) > 0)
                    {
                        total += n;
                    }
                    if (total > 65536) return s;
                    using (var ms = new MemoryStream(rawBytes, 0, total, false))
                    using (var sr = new StreamReader(ms, Encoding.UTF8, true))
                    {
                        string line;
                        while ((line = sr.ReadLine()) != null)
                            lineList.Add(line);
                    }
                }

                foreach (string rawLine in lineList)
                {
                    int eq = rawLine.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = rawLine.Substring(0, eq).Trim();
                    string v = rawLine.Substring(eq + 1).Trim();
                    int iv;

                    if (k.IndexOf('.') > 0 && IsSafeExtraKey(k))
                    {
                        if (s._extra.Count < MaxExtraKeys) s._extra[k] = v;
                        continue;
                    }

                    if (k.StartsWith("MsiSvcStart_", StringComparison.Ordinal))
                    {
                        string svcName = k.Substring("MsiSvcStart_".Length);
                        if (SystemTuning.IsKnownMsiServiceName(svcName) && TryParseIniInt(v, out iv) && (iv == 2 || iv == 3))
                            s._msiServiceOriginalStart[svcName] = iv;
                        continue;
                    }

                    ParseKey(s, k, v);
                }
                s._loadedFromFile = true;
                s._unreadPath = null;
                ClampTempRange(s._rgbTempLowC, s._rgbTempHighC, out s._rgbTempLowC, out s._rgbTempHighC);

                if (!s._categories.ShowRyzenTuning)
                {
                    s._ryzenAutoApplyOnStartup = false;
                    s._intelAutoApplyOnStartup = false;
                }
                if (!s._categories.ShowCustomFanCurves || s._customFanCpuSpeeds == null || s._customFanGpuSpeeds == null)
                {
                    s._customFanEnabled = false;
                }

                if (readOnly) return s;

                bool gameRecovered = false;
                lock (s._gate)
                {
                    string ga;
                    if (s._extra.TryGetValue("Game.Active", out ga) && ga == "True") { s.RecoverFromGameLocked(); gameRecovered = true; }
                }

                // H4 Crash Guard: if RyzenApplyPending or IntelApplyPending is still True on startup, clear pending & auto-apply
                bool needsGuardSave = gameRecovered;
                if (s._ryzenApplyPending)
                {
                    s._crashGuardTriggered = true;
                    s._ryzenApplyPending = false;
                    s._ryzenAutoApplyOnStartup = false;
                    s._extra[KeyCpuTuneHeld] = "True";
                    needsGuardSave = true;
                }
                if (s._intelApplyPending)
                {
                    s._intelCrashGuardTriggered = true;
                    s._intelApplyPending = false;
                    s._intelAutoApplyOnStartup = false;
                    s._extra[KeyCpuTuneHeld] = "True";
                    needsGuardSave = true;
                }
                if (needsGuardSave)
                {
                    string ignoreErr;
                    s.Save(out ignoreErr);
                }
            }
            catch { }
            return s;
        }

        // A backup, sync or antivirus program can hold the file for a moment: wait for it (up to ~2 s) instead of
        // starting on defaults.
        private static FileStream OpenSettingsForRead(string path)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
                catch (FileNotFoundException) { throw; }
                catch (DirectoryNotFoundException) { throw; }
                catch (IOException) { if (attempt >= 10) throw; }
                catch (UnauthorizedAccessException) { if (attempt >= 10) throw; }
                Thread.Sleep(200);
            }
        }

        /// <summary>True when the settings came from the ini (false = no ini yet, or it could not be read).</summary>
        public bool LoadedFromFile { get { return _loadedFromFile; } }

        /// <summary>The settings file is there but could not be read: these are defaults, not the user's settings.</summary>
        public bool SettingsUnread { get { lock (_gate) return _unreadPath != null; } }

        public const string UnreadCopySuffix = ".unread.bak";

        // First save after a failed read: the user's own file is still there and about to be replaced by defaults.
        // Keep a copy next to it; if that can't be made, don't save.
        private void KeepUnreadFileLocked()
        {
            if (_unreadPath == null) return;
            if (File.Exists(_unreadPath))   // also when saving elsewhere: turning portable mode off deletes the old file
            {
                string copy = _unreadPath + UnreadCopySuffix;
                if (IsLinkReparsePoint(copy)) throw new InvalidOperationException(L.F("Refusing to overwrite reparse point / symlink at '{0}'.", copy));
                File.Copy(_unreadPath, copy, true);
            }
            _unreadPath = null;
        }

        // ini numbers are invariant; the current-culture retry only reads files written by older versions.
        private static bool TryParseIniInt(string v, out int iv)
        {
            return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out iv) ||
                   int.TryParse(v, NumberStyles.Integer, CultureInfo.CurrentCulture, out iv);
        }

        private static string IniInt(int v)
        {
            return v.ToString(CultureInfo.InvariantCulture);
        }

        private static void ParseKey(AppSettings s, string k, string v)
        {
            int iv;
            bool bv;
            switch (k)
            {
                case "RyzenAutoApplyOnStartup": if (bool.TryParse(v, out bv)) s._ryzenAutoApplyOnStartup = bv; break;
                case "RyzenApplyPending": if (bool.TryParse(v, out bv)) s._ryzenApplyPending = bv; break;
                case "RyzenCoEnabled": if (bool.TryParse(v, out bv)) s._ryzenCoEnabled = bv; break;
                case "RyzenCoAllCore":
                    if (TryParseIniInt(v, out iv))
                        s._ryzenCoAllCore = Math.Max(RyzenSmuController.StrixMinCo, Math.Min(RyzenSmuController.MaxCo, iv));
                    break;
                case "RyzenTdpEnabled": if (bool.TryParse(v, out bv)) s._ryzenTdpEnabled = bv; break;
                case "RyzenTdpWatts":
                    if (TryParseIniInt(v, out iv))
                        s._ryzenTdpWatts = Math.Max(RyzenSmuController.MinTdpW, Math.Min(RyzenSmuController.MaxTdpW, iv));
                    break;
                case "RyzenTempEnabled": if (bool.TryParse(v, out bv)) s._ryzenTempEnabled = bv; break;
                case "RyzenTempLimitC":
                    if (TryParseIniInt(v, out iv))
                        s._ryzenTempLimitC = Math.Max(RyzenSmuController.MinTempC, Math.Min(RyzenSmuController.MaxTempC, iv));
                    break;
                case "IntelAutoApplyOnStartup": if (bool.TryParse(v, out bv)) s._intelAutoApplyOnStartup = bv; break;
                case "IntelApplyPending": if (bool.TryParse(v, out bv)) s._intelApplyPending = bv; break;
                case "IntelPl1Enabled": if (bool.TryParse(v, out bv)) s._intelPl1Enabled = bv; break;
                case "IntelPl1Watts":
                    if (TryParseIniInt(v, out iv))
                        s._intelPl1Watts = Math.Max(IntelMsrController.MinPl1W, Math.Min(IntelMsrController.MaxPl1W, iv));
                    break;
                case "IntelPl2Enabled": if (bool.TryParse(v, out bv)) s._intelPl2Enabled = bv; break;
                case "IntelPl2Watts":
                    if (TryParseIniInt(v, out iv))
                        s._intelPl2Watts = Math.Max(IntelMsrController.MinPl2W, Math.Min(IntelMsrController.MaxPl2W, iv));
                    break;
                case "IntelTempEnabled": if (bool.TryParse(v, out bv)) s._intelTempEnabled = bv; break;
                case "IntelTempLimitC":
                    if (TryParseIniInt(v, out iv))
                        s._intelTempLimitC = Math.Max(IntelMsrController.MinTempC, Math.Min(IntelMsrController.MaxTempC, iv));
                    break;
                case "IntelUvEnabled": if (bool.TryParse(v, out bv)) s._intelUvEnabled = bv; break;
                case "IntelUvMv":
                    if (TryParseIniInt(v, out iv))
                        s._intelUvMv = Math.Max(IntelMsrController.MinUvMv, Math.Min(IntelMsrController.MaxUvMv, iv));
                    break;
                case "IntelUvCacheMv":
                    if (TryParseIniInt(v, out iv))
                        s._intelUvCacheMv = Math.Max(IntelMsrController.MinUvMv, Math.Min(IntelMsrController.MaxUvMv, iv));
                    break;
                case "IntelUvLinked": if (bool.TryParse(v, out bv)) s._intelUvLinked = bv; break;
                case "CatLiveTelemetry": if (bool.TryParse(v, out bv)) s._categories.ShowLiveTelemetry = bv; break;
                case "CatPerformanceModes": if (bool.TryParse(v, out bv)) s._categories.ShowPerformanceModes = bv; break;
                case "CatFansCooling": if (bool.TryParse(v, out bv)) s._categories.ShowFansCooling = bv; break;
                case "CatGpuMux": if (bool.TryParse(v, out bv)) s._categories.ShowGpuMux = bv; break;
                case "CatBatteryLimit": if (bool.TryParse(v, out bv)) s._categories.ShowBatteryLimit = bv; break;
                case "CatKeyboardRgb": if (bool.TryParse(v, out bv)) s._categories.ShowKeyboardRgb = bv; break;
                case "RgbMode":
                    if (TryParseIniInt(v, out iv))
                        s._rgbMode = (KeyboardRgbMode)Math.Max(0, Math.Min(4, iv));
                    break;
                case "RgbColor":
                    if (int.TryParse(v.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out iv))
                        s._rgbColor = iv & 0xFFFFFF;
                    break;
                case "RgbBrightness":
                    if (TryParseIniInt(v, out iv))
                        s._rgbBrightness = Math.Max(0, Math.Min(100, iv));
                    break;
                case "RgbSpeed":
                    // Older files: 0 Slow, 1 Medium, 2 Fast. RgbSpeedPct wins when both are present.
                    if (!s._rgbSpeedPctRead && TryParseIniInt(v, out iv))
                        s._rgbSpeedPct = Math.Max(0, Math.Min(2, iv)) * 50;
                    break;
                case "RgbSpeedPct":
                    if (TryParseIniInt(v, out iv))
                    {
                        s._rgbSpeedPct = Math.Max(0, Math.Min(100, iv));
                        s._rgbSpeedPctRead = true;
                    }
                    break;
                case "RgbSpeedSource":
                    if (TryParseIniInt(v, out iv))
                        s._rgbSpeedSource = ClampSensor((KeyboardRgbSensor)iv);
                    break;
                case "RgbBrightnessSource":
                    if (TryParseIniInt(v, out iv))
                        s._rgbBrightnessSource = ClampSensor((KeyboardRgbSensor)iv);
                    break;
                case "RgbColorSource":
                    if (TryParseIniInt(v, out iv))
                        s._rgbColorSource = ClampSensor((KeyboardRgbSensor)iv);
                    break;
                case "RgbSpeedMaxPct": if (TryParseIniInt(v, out iv)) s._rgbSpeedMaxPct = Math.Max(0, Math.Min(100, iv)); break;
                case "RgbBrightnessMaxPct": if (TryParseIniInt(v, out iv)) s._rgbBrightnessMaxPct = Math.Max(1, Math.Min(100, iv)); break;
                case "RgbTempLowC": if (TryParseIniInt(v, out iv)) s._rgbTempLowC = iv; break;
                case "RgbTempHighC": if (TryParseIniInt(v, out iv)) s._rgbTempHighC = iv; break;
                case "RgbEffectSource": if (TryParseIniInt(v, out iv)) s._rgbEffectSource = ClampSensor((KeyboardRgbSensor)iv); break;
                case "RgbBusyMode": if (TryParseIniInt(v, out iv)) s._rgbBusyMode = ClampBusyMode((KeyboardRgbMode)iv); break;
                case "RgbEffectSwitchPct": if (TryParseIniInt(v, out iv)) s._rgbEffectSwitchPct = ClampSwitchPct(iv); break;
                case "RgbFollowColors":
                {
                    var list = new List<int>();
                    foreach (string part in v.Split(','))
                    {
                        int c;
                        if (int.TryParse(part.Trim().TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out c))
                            list.Add(c);
                    }
                    s._rgbFollowColors = ClampFollowColors(list.ToArray());
                    break;
                }
                case "RgbWhiteR": if (TryParseIniInt(v, out iv)) s._rgbWhiteR = KeyboardRgbController.ClampWhiteBalance(iv); break;
                case "RgbWhiteG": if (TryParseIniInt(v, out iv)) s._rgbWhiteG = KeyboardRgbController.ClampWhiteBalance(iv); break;
                case "RgbWhiteB": if (TryParseIniInt(v, out iv)) s._rgbWhiteB = KeyboardRgbController.ClampWhiteBalance(iv); break;
                case "RgbSteelSeriesReapply": if (bool.TryParse(v, out bv)) s._rgbSteelSeriesReapply = bv; break;
                case "LightbarOn": if (bool.TryParse(v, out bv)) s._lightbarOn = bv; break;
                case "LightbarSync": if (bool.TryParse(v, out bv)) s._lightbarSync = bv; break;
                case "LightbarPattern":
                    LightbarPattern lp;
                    if (Enum.TryParse(v, true, out lp) && Enum.IsDefined(typeof(LightbarPattern), lp))
                        s._lightbarPattern = lp;
                    break;
                case "LightbarColor":
                    if (int.TryParse(v.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out iv))
                        s._lightbarColor = iv & 0xFFFFFF;
                    break;
                case "LightbarColor2":
                    if (int.TryParse(v.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out iv))
                        s._lightbarColor2 = iv & 0xFFFFFF;
                    break;
                case "LightbarBrightness":
                    if (TryParseIniInt(v, out iv))
                        s._lightbarBrightness = Math.Max(0, Math.Min(100, iv));
                    break;
                case "LightbarReapply": if (bool.TryParse(v, out bv)) s._lightbarReapply = bv; break;
                case "RgbKeyColors": s._rgbKeyColors = ParseKeyColors(v); break;
                case "RgbEffectColors":
                {
                    var list = new List<int>();
                    foreach (string part in v.Split(','))
                    {
                        int c;
                        if (list.Count < MaxRgbEffectColors &&
                            int.TryParse(part.Trim().TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out c))
                            list.Add(c & 0xFFFFFF);
                    }
                    s._rgbEffectColors = list.ToArray();
                    break;
                }
                case "CatRyzenTuning": if (bool.TryParse(v, out bv)) s._categories.ShowRyzenTuning = bv; break;
                case "CatWindowsPower": if (bool.TryParse(v, out bv)) s._categories.ShowWindowsPower = bv; break;
                case "CatCustomFanCurves": if (bool.TryParse(v, out bv)) s._categories.ShowCustomFanCurves = bv; break;
                case "CatHardwareSwitches": if (bool.TryParse(v, out bv)) s._categories.ShowHardwareSwitches = bv; break;
                case "CatMsiServices": if (bool.TryParse(v, out bv)) s._categories.ShowMsiServices = bv; break;
                case "CatHotkeys": if (bool.TryParse(v, out bv)) s._categories.ShowHotkeys = bv; break;
                case "HotkeysEnabled": if (bool.TryParse(v, out bv)) s._hotkeysEnabled = bv; break;
                case "HotkeyOsd": if (bool.TryParse(v, out bv)) s._hotkeyOsd = bv; break;
                case "HotkeyMicLed": if (bool.TryParse(v, out bv)) s._hotkeyMicLed = bv; break;
                case "HotkeyMap": s._hotkeyMap = HotkeyCatalog.ParseMap(v); break;
                case "UiLargeText": if (bool.TryParse(v, out bv)) s._uiLargeText = bv; break;
                case "CustomFanEnabled": if (bool.TryParse(v, out bv)) s._customFanEnabled = bv; break;
                case "CustomFanCpu":
                    int[] cpuCurve;
                    if (TryParseFanCurve(v, out cpuCurve)) s._customFanCpuSpeeds = cpuCurve;
                    break;
                case "CustomFanGpu":
                    int[] gpuCurve;
                    if (TryParseFanCurve(v, out gpuCurve)) s._customFanGpuSpeeds = gpuCurve;
                    break;
                case "CustomFanCurveCpu":
                    int[] drawnCpu;
                    if (TryParseFanCurve(v, out drawnCpu)) s._drawnFanCpuSpeeds = drawnCpu;
                    break;
                case "CustomFanCurveGpu":
                    int[] drawnGpu;
                    if (TryParseFanCurve(v, out drawnGpu)) s._drawnFanGpuSpeeds = drawnGpu;
                    break;
            }
        }

        public bool Save(out string error)
        {
            lock (_gate)
            {
                return SaveLocked(out error);
            }
        }

        private void AppendIniLines(StringBuilder sb)
        {
            sb.AppendLine("RyzenAutoApplyOnStartup=" + _ryzenAutoApplyOnStartup);
            sb.AppendLine("RyzenApplyPending=" + _ryzenApplyPending);
            sb.AppendLine("RyzenCoEnabled=" + _ryzenCoEnabled);
            sb.AppendLine("RyzenCoAllCore=" + IniInt(_ryzenCoAllCore));
            sb.AppendLine("RyzenTdpEnabled=" + _ryzenTdpEnabled);
            sb.AppendLine("RyzenTdpWatts=" + IniInt(_ryzenTdpWatts));
            sb.AppendLine("RyzenTempEnabled=" + _ryzenTempEnabled);
            sb.AppendLine("RyzenTempLimitC=" + IniInt(_ryzenTempLimitC));
            sb.AppendLine("IntelAutoApplyOnStartup=" + _intelAutoApplyOnStartup);
            sb.AppendLine("IntelApplyPending=" + _intelApplyPending);
            sb.AppendLine("IntelPl1Enabled=" + _intelPl1Enabled);
            sb.AppendLine("IntelPl1Watts=" + IniInt(_intelPl1Watts));
            sb.AppendLine("IntelPl2Enabled=" + _intelPl2Enabled);
            sb.AppendLine("IntelPl2Watts=" + IniInt(_intelPl2Watts));
            sb.AppendLine("IntelTempEnabled=" + _intelTempEnabled);
            sb.AppendLine("IntelTempLimitC=" + IniInt(_intelTempLimitC));
            sb.AppendLine("IntelUvEnabled=" + _intelUvEnabled);
            sb.AppendLine("IntelUvMv=" + IniInt(_intelUvMv));
            sb.AppendLine("IntelUvCacheMv=" + IniInt(_intelUvLinked ? _intelUvMv : _intelUvCacheMv));
            sb.AppendLine("IntelUvLinked=" + _intelUvLinked);
            sb.AppendLine("CatLiveTelemetry=" + _categories.ShowLiveTelemetry);
            sb.AppendLine("CatPerformanceModes=" + _categories.ShowPerformanceModes);
            sb.AppendLine("CatFansCooling=" + _categories.ShowFansCooling);
            sb.AppendLine("CatGpuMux=" + _categories.ShowGpuMux);
            sb.AppendLine("CatBatteryLimit=" + _categories.ShowBatteryLimit);
            sb.AppendLine("CatKeyboardRgb=" + _categories.ShowKeyboardRgb);
            sb.AppendLine("RgbMode=" + IniInt((int)_rgbMode));
            sb.AppendLine("RgbColor=" + _rgbColor.ToString("X6", CultureInfo.InvariantCulture));
            sb.AppendLine("RgbBrightness=" + IniInt(_rgbBrightness));
            sb.AppendLine("RgbSpeedPct=" + IniInt(_rgbSpeedPct));
            sb.AppendLine("RgbSpeedSource=" + IniInt((int)_rgbSpeedSource));
            sb.AppendLine("RgbColorSource=" + IniInt((int)_rgbColorSource));
            sb.AppendLine("RgbBrightnessSource=" + IniInt((int)_rgbBrightnessSource));
            sb.AppendLine("RgbSpeedMaxPct=" + IniInt(_rgbSpeedMaxPct));
            sb.AppendLine("RgbBrightnessMaxPct=" + IniInt(_rgbBrightnessMaxPct));
            sb.AppendLine("RgbTempLowC=" + IniInt(_rgbTempLowC));
            sb.AppendLine("RgbTempHighC=" + IniInt(_rgbTempHighC));
            sb.AppendLine("RgbEffectSource=" + IniInt((int)_rgbEffectSource));
            sb.AppendLine("RgbBusyMode=" + IniInt((int)_rgbBusyMode));
            sb.AppendLine("RgbEffectSwitchPct=" + IniInt(_rgbEffectSwitchPct));
            {
                var parts = new List<string>();
                foreach (int c in _rgbFollowColors) parts.Add(c.ToString("X6", CultureInfo.InvariantCulture));
                sb.AppendLine("RgbFollowColors=" + string.Join(",", parts.ToArray()));
            }
            {
                var parts = new List<string>();
                foreach (int c in _rgbEffectColors) parts.Add(c.ToString("X6", CultureInfo.InvariantCulture));
                sb.AppendLine("RgbEffectColors=" + string.Join(",", parts.ToArray()));
            }
            sb.AppendLine("RgbWhiteR=" + IniInt(_rgbWhiteR));
            sb.AppendLine("RgbWhiteG=" + IniInt(_rgbWhiteG));
            sb.AppendLine("RgbWhiteB=" + IniInt(_rgbWhiteB));
            sb.AppendLine("RgbSteelSeriesReapply=" + _rgbSteelSeriesReapply);
            sb.AppendLine("LightbarOn=" + _lightbarOn);
            sb.AppendLine("LightbarSync=" + _lightbarSync);
            sb.AppendLine("LightbarPattern=" + _lightbarPattern);
            sb.AppendLine("LightbarColor=" + _lightbarColor.ToString("X6", CultureInfo.InvariantCulture));
            sb.AppendLine("LightbarColor2=" + _lightbarColor2.ToString("X6", CultureInfo.InvariantCulture));
            sb.AppendLine("LightbarBrightness=" + IniInt(_lightbarBrightness));
            sb.AppendLine("LightbarReapply=" + _lightbarReapply);
            sb.AppendLine("RgbKeyColors=" + FormatKeyColors(_rgbKeyColors));
            sb.AppendLine("CatRyzenTuning=" + _categories.ShowRyzenTuning);
            sb.AppendLine("CatWindowsPower=" + _categories.ShowWindowsPower);
            sb.AppendLine("CatCustomFanCurves=" + _categories.ShowCustomFanCurves);
            sb.AppendLine("CatHardwareSwitches=" + _categories.ShowHardwareSwitches);
            sb.AppendLine("CatMsiServices=" + _categories.ShowMsiServices);
            sb.AppendLine("CatHotkeys=" + _categories.ShowHotkeys);
            sb.AppendLine("HotkeysEnabled=" + _hotkeysEnabled);
            sb.AppendLine("HotkeyOsd=" + _hotkeyOsd);
            if (_hotkeyMicLed.HasValue)
                sb.AppendLine("HotkeyMicLed=" + _hotkeyMicLed.Value);
            if (_hotkeyMap != null)
                sb.AppendLine("HotkeyMap=" + HotkeyCatalog.FormatMap(_hotkeyMap));
            sb.AppendLine("UiLargeText=" + _uiLargeText);
            sb.AppendLine("CustomFanEnabled=" + _customFanEnabled);
            if (_customFanCpuSpeeds != null && _customFanCpuSpeeds.Length == 7)
                sb.AppendLine("CustomFanCpu=" + FormatFanCurve(_customFanCpuSpeeds));
            if (_customFanGpuSpeeds != null && _customFanGpuSpeeds.Length == 7)
                sb.AppendLine("CustomFanGpu=" + FormatFanCurve(_customFanGpuSpeeds));
            if (_drawnFanCpuSpeeds != null && _drawnFanCpuSpeeds.Length == 7 && _drawnFanGpuSpeeds != null && _drawnFanGpuSpeeds.Length == 7)
            {
                sb.AppendLine("CustomFanCurveCpu=" + FormatFanCurve(_drawnFanCpuSpeeds));
                sb.AppendLine("CustomFanCurveGpu=" + FormatFanCurve(_drawnFanGpuSpeeds));
            }
            foreach (KeyValuePair<string, int> kv in _msiServiceOriginalStart)
            {
                sb.AppendLine("MsiSvcStart_" + kv.Key + "=" + IniInt(kv.Value));
            }
            foreach (KeyValuePair<string, string> kv in _extra)
            {
                sb.AppendLine(kv.Key + "=" + kv.Value);
            }
        }

        private bool SaveLocked(out string error)
        {
            string target = _settingsPath;
            string dir = Path.GetDirectoryName(target);
            string tmp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                if (string.Equals(dir, ProtectedConfigDir, StringComparison.OrdinalIgnoreCase))
                {
                    EnsureProtectedConfigDirectory(dir);
                }
                else if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var sb = new StringBuilder();
                AppendIniLines(sb);

                // The portable ini may sit in a synced folder (cloud placeholder): there only real links are refused.
                bool portableTarget = !RunsFromProtectedDir && string.Equals(target, PortableSettingsPath, StringComparison.OrdinalIgnoreCase);
                if (portableTarget ? IsLinkReparsePoint(target) : IsReparsePointOrSymlink(target))
                    throw new InvalidOperationException(L.F("Refusing to overwrite reparse point / symlink at '{0}'.", target));
                KeepUnreadFileLocked();

                byte[] bytes = Encoding.UTF8.GetBytes(sb.ToString());
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(true);
                }

                if (File.Exists(target))
                {
                    try
                    {
                        File.Replace(tmp, target, null, true);
                    }
                    catch
                    {
                        File.Copy(tmp, target, true);
                        File.Delete(tmp);
                    }
                }
                else
                {
                    File.Move(tmp, target);
                }

                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        public RyzenApplyResult ApplyWithCrashGuard(RyzenSmuController smu, int? co, int? tdp, int? temp)
        {
            if (smu == null)
                return new RyzenApplyResult { Ok = false, Summary = L.T("SMU controller unavailable.") };
            if (co.HasValue) co = smu.ClampCo(co.Value);
            if (tdp.HasValue) tdp = smu.ClampTdp(tdp.Value);

            string saveErr;
            bool wasPending;
            lock (_gate)
            {
                wasPending = _ryzenApplyPending;
                _ryzenApplyPending = true;
                if (!SaveLocked(out saveErr))
                {
                    _ryzenApplyPending = wasPending;
                    return new RyzenApplyResult
                    {
                        Ok = false,
                        Summary = L.F("Cannot persist crash-guard marker ({0}); SMU apply aborted.", saveErr)
                    };
                }
                BeginGuardedApplyLocked();
            }

            RyzenApplyResult res;
            try { res = smu.ApplyTuning(co, tdp, temp); }
            catch { lock (_gate) EndGuardedApplyLocked(); throw; }

            lock (_gate)
            {
                // Disarm only when nothing reached the hardware; a partial apply stays guarded. An earlier
                // apply's pending flag stays (the re-armed timer clears it when it fires).
                // ...and only when no other apply is writing right now (its crash must still be caught).
                if (!res.Ok && !res.AnythingApplied && !wasPending && _guardedApplies == 1)
                {
                    _ryzenApplyPending = false;
                    string ignoreErr;
                    SaveLocked(out ignoreErr);
                }
                EndGuardedApplyLocked();
            }

            return res;
        }

        private const string KeyIntelBaseline = "Intel.Baseline";

        /// <summary>Gives the controller the laptop's own limits saved by an earlier run (they outlive M-Helper until a restart).</summary>
        private void LoadIntelBaseline(IntelMsrController intel)
        {
            if (intel.Baseline == null) intel.Baseline = IntelBaseline.Parse(GetExtra(KeyIntelBaseline));
        }

        private bool NoteIntelBaseline(IntelMsrController intel)
        {
            string text = intel.Baseline.ToString();
            if (GetExtra(KeyIntelBaseline) == text) return false;
            SetExtra(KeyIntelBaseline, text);
            return true;
        }

        /// <summary>A limit M-Helper wrote may still be in the CPU: an apply without it puts the laptop's own back.</summary>
        internal bool IntelHasOurs(IntelMsrController intel)
        {
            if (intel == null) return false;
            LoadIntelBaseline(intel);
            return intel.Baseline.AnyOurs;
        }

        /// <summary>
        /// Sends exactly the live Intel settings: what is ticked is applied, what isn't goes back to the laptop's own value.
        /// Nothing ticked and nothing of ours left: does nothing. guard = false only when M-Helper quits (nothing would clear
        /// the crash marker any more; these values ran before).
        /// </summary>
        internal void ApplyIntelSettings(IntelMsrController intel, bool guard)
        {
            IntelSnapshotSettings i = GetIntelSnapshot();
            // It crashed the PC: not sent again until the user presses Apply.
            if (CpuTuneHeld) i.Pl1Enabled = i.Pl2Enabled = i.TempEnabled = i.UvEnabled = false;
            if (!i.Pl1Enabled && !i.Pl2Enabled && !i.TempEnabled && !i.UvEnabled && !IntelHasOurs(intel)) return;
            int? pl1 = i.Pl1Enabled ? (int?)i.Pl1Watts : null, pl2 = i.Pl2Enabled ? (int?)i.Pl2Watts : null;
            int? temp = i.TempEnabled ? (int?)i.TempLimitC : null;
            int? uv = i.UvEnabled ? (int?)i.UvMv : null, uvCache = i.UvEnabled ? (int?)i.UvCacheMv : null;
            if (guard) { ApplyIntelWithCrashGuard(intel, pl1, pl2, temp, uv, uvCache); return; }
            LoadIntelBaseline(intel);
            intel.ApplyTuning(pl1, pl2, temp, uv, uvCache);
            string err;
            if (NoteIntelBaseline(intel)) Save(out err);
        }

        public IntelApplyResult ApplyIntelWithCrashGuard(IntelMsrController intel, int? pl1, int? pl2, int? temp, int? uvMv = null, int? uvCacheMv = null)
        {
            if (intel == null)
                return new IntelApplyResult { Ok = false, Summary = L.T("Intel MSR controller unavailable.") };

            LoadIntelBaseline(intel);
            string saveErr;
            bool wasPending;
            lock (_gate)
            {
                wasPending = _intelApplyPending;
                _intelApplyPending = true;
                if (!SaveLocked(out saveErr))
                {
                    _intelApplyPending = wasPending;
                    return new IntelApplyResult
                    {
                        Ok = false,
                        Summary = L.F("Cannot persist crash-guard marker ({0}); Intel MSR apply aborted.", saveErr)
                    };
                }
                BeginGuardedApplyLocked();
            }

            IntelApplyResult res;
            try { res = intel.ApplyTuning(pl1, pl2, temp, uvMv, uvCacheMv); }
            catch { lock (_gate) EndGuardedApplyLocked(); throw; }

            lock (_gate)
            {
                string saveBaseErr;
                if (NoteIntelBaseline(intel)) SaveLocked(out saveBaseErr);
                // Disarm only when nothing reached the hardware; a partial apply stays guarded. An earlier
                // apply's pending flag stays (the re-armed timer clears it when it fires).
                if (!res.Ok && !res.AnythingApplied && !wasPending && _guardedApplies == 1)
                {
                    _intelApplyPending = false;
                    string ignoreErr;
                    SaveLocked(out ignoreErr);
                }
                EndGuardedApplyLocked();
            }

            return res;
        }

        /// <summary>
        /// Windows is restarting / shutting down / signing out normally. A clean shutdown proves the
        /// CPU tuning applied at startup did not crash the PC, so the 60 s crash guard must not fire on
        /// the next boot. Crashes, power loss and hard resets never get here, so they are still caught.
        /// Also used on a normal Quit / restart; works before or after Dispose. Call it after any exit-time CPU apply.
        /// </summary>
        public void MarkCleanShutdown()
        {
            lock (_gate)
            {
                if (!_ryzenApplyPending && !_intelApplyPending) return;
                _ryzenApplyPending = false;
                _intelApplyPending = false;
                if (_stabilityTimer != null)
                    _stabilityTimer.Change(Timeout.Infinite, Timeout.Infinite);
                string ignoreErr;
                SaveLocked(out ignoreErr);
            }
        }

        private int _guardedApplies;   // applies running right now (under _gate)

        // An apply is about to write: hold the 60 s window (an earlier apply's timer must not clear the pending flag
        // while this one is still writing, or a crash it causes would not be caught on the next boot).
        private void BeginGuardedApplyLocked()
        {
            _guardedApplies++;
            if (!_disposed && _stabilityTimer != null) _stabilityTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        // The apply finished: a full window again from now while anything is still pending.
        private void EndGuardedApplyLocked()
        {
            if (_guardedApplies > 0) _guardedApplies--;
            if (_disposed || _guardedApplies > 0 || (!_ryzenApplyPending && !_intelApplyPending)) return;
            if (_stabilityTimer == null) _stabilityTimer = new Timer(OnStabilityWindowElapsed, null, StabilityGuardWindowMs, Timeout.Infinite);
            else _stabilityTimer.Change(StabilityGuardWindowMs, Timeout.Infinite);
        }

        private void OnStabilityWindowElapsed(object state)
        {
            lock (_gate)
            {
                if (_disposed || _guardedApplies > 0 || (!_ryzenApplyPending && !_intelApplyPending)) return;
                _ryzenApplyPending = false;
                _intelApplyPending = false;
                string ignoreErr;
                SaveLocked(out ignoreErr);
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                if (_stabilityTimer != null)
                {
                    _stabilityTimer.Dispose();
                    _stabilityTimer = null;
                }
            }
        }
    }

    public static class SystemTuning
    {
        private static readonly Guid OverlayEfficiency = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
        private static readonly Guid OverlayBalanced = Guid.Empty;
        private static readonly Guid OverlayPerformance = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");

        private static readonly Guid SubProcessor = new Guid("54533251-82be-4824-96c1-47b60b740d00");
        private static readonly Guid SettingPerfBoostMode = new Guid("be337238-0d82-4146-a960-4f3749d470c7");

        private static readonly string[] MsiServiceNames =
        {
            "MSI_Center_Service",
            "MSI Foundation Service",
            "Micro Star SCM",
            "MSI Sendevsvc"
        };

        private static readonly string[] MsiUserProcessNames =
        {
            "MSI.CentralServer",
            "MSI.TerminalServer",
            "MSI Center",
            "DCv2",
            "NVChecker",
            "OmApSvcBroker"
        };

        [DllImport("powrprof.dll")]
        private static extern uint PowerGetEffectiveOverlayScheme(out Guid effectiveOverlayGuid);

        [DllImport("powrprof.dll")]
        private static extern uint PowerSetActiveOverlayScheme(Guid overlaySchemeGuid);

        [DllImport("powrprof.dll")]
        private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

        [DllImport("powrprof.dll")]
        private static extern uint PowerReadACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid powerSettingGuid, out uint acValueIndex);

        [DllImport("powrprof.dll")]
        private static extern uint PowerWriteACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid powerSettingGuid, uint acValueIndex);

        [DllImport("powrprof.dll")]
        private static extern uint PowerWriteDCValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid powerSettingGuid, uint dcValueIndex);

        [DllImport("powrprof.dll")]
        private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);

        public static WindowsPowerMode GetWindowsPowerMode()
        {
            try
            {
                Guid g;
                if (PowerGetEffectiveOverlayScheme(out g) == 0)
                {
                    if (g == OverlayEfficiency) return WindowsPowerMode.BestPowerEfficiency;
                    if (g == OverlayPerformance) return WindowsPowerMode.BestPerformance;
                }
            }
            catch { }
            return WindowsPowerMode.Balanced;
        }

        public static bool SetWindowsPowerMode(WindowsPowerMode mode)
        {
            try
            {
                Guid g = mode == WindowsPowerMode.BestPowerEfficiency ? OverlayEfficiency
                    : mode == WindowsPowerMode.BestPerformance ? OverlayPerformance
                    : OverlayBalanced;
                return PowerSetActiveOverlayScheme(g) == 0;
            }
            catch
            {
                return false;
            }
        }

        public static CpuBoostMode GetCpuBoostMode()
        {
            IntPtr pScheme = IntPtr.Zero;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out pScheme) != 0 || pScheme == IntPtr.Zero)
                    return CpuBoostMode.Aggressive;
                Guid scheme = (Guid)Marshal.PtrToStructure(pScheme, typeof(Guid));
                Guid sub = SubProcessor;
                Guid set = SettingPerfBoostMode;
                uint val;
                if (PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref set, out val) == 0)
                {
                    if (val <= 4) return (CpuBoostMode)val;
                }
            }
            catch { }
            finally
            {
                if (pScheme != IntPtr.Zero) LocalFree(pScheme);
            }
            return CpuBoostMode.Aggressive;
        }

        public static bool SetCpuBoostMode(CpuBoostMode mode)
        {
            IntPtr pScheme = IntPtr.Zero;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out pScheme) != 0 || pScheme == IntPtr.Zero)
                    return false;
                Guid scheme = (Guid)Marshal.PtrToStructure(pScheme, typeof(Guid));
                Guid sub = SubProcessor;
                Guid set = SettingPerfBoostMode;
                uint v = (uint)mode;
                uint rcAc = PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref set, v);
                uint rcDc = PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref set, v);
                uint rcSet = PowerSetActiveScheme(IntPtr.Zero, ref scheme);
                return rcAc == 0 && rcDc == 0 && rcSet == 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (pScheme != IntPtr.Zero) LocalFree(pScheme);
            }
        }

        // ---------------- Maximum CPU clock (Windows "Maximum processor frequency", MHz, 0 = no limit) ----------------
        // Stored by Windows in the active power plan, per power source; it stays without M-Helper and after a restart.
        // One setting per core type: class 0 = all cores, or the slower ones on hybrid CPUs (classes 1 and 2 = the faster ones).
        private static readonly Guid[] SettingMaxFreq =
        {
            new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e100"),
            new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e101"),
            new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e102")
        };

        [DllImport("powrprof.dll")]
        private static extern uint PowerReadDCValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid powerSettingGuid, out uint dcValueIndex);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetLogicalProcessorInformationEx(int relationshipType, byte[] buffer, ref int returnedLength);

        private static int _fastCoreClass = -1;

        /// <summary>Efficiency class of the fastest cores: 0 when all cores are the same, capped at the last setting Windows has.</summary>
        private static int FastCoreClass()
        {
            if (_fastCoreClass >= 0) return _fastCoreClass;
            int best = 0;
            try
            {
                int len = 0;
                GetLogicalProcessorInformationEx(0, null, ref len);   // 0 = RelationProcessorCore
                if (len > 0)
                {
                    var buf = new byte[len];
                    if (GetLogicalProcessorInformationEx(0, buf, ref len))
                        for (int o = 0; o + 10 <= len; )
                        {
                            int size = BitConverter.ToInt32(buf, o + 4);
                            if (size < 10) break;
                            best = Math.Max(best, buf[o + 9]);        // PROCESSOR_RELATIONSHIP.EfficiencyClass
                            o += size;
                        }
                }
            }
            catch { }
            _fastCoreClass = Math.Min(best, SettingMaxFreq.Length - 1);
            return _fastCoreClass;
        }

        /// <summary>The limit on the fastest cores in MHz, plugged in and on battery (0 = no limit). False = Windows has no such setting.</summary>
        public static bool TryGetMaxCpuMhz(out int acMhz, out int dcMhz)
        {
            acMhz = dcMhz = 0;
            IntPtr pScheme = IntPtr.Zero;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out pScheme) != 0 || pScheme == IntPtr.Zero) return false;
                Guid scheme = (Guid)Marshal.PtrToStructure(pScheme, typeof(Guid));
                Guid sub = SubProcessor;
                Guid set = SettingMaxFreq[FastCoreClass()];
                uint ac, dc;
                if (PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref set, out ac) != 0) return false;
                if (PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref set, out dc) != 0) return false;
                acMhz = (int)Math.Min(ac, 99999u);
                dcMhz = (int)Math.Min(dc, 99999u);
                return true;
            }
            catch { return false; }
            finally
            {
                if (pScheme != IntPtr.Zero) LocalFree(pScheme);
            }
        }

        /// <summary>Sets the limit in MHz on every core type for one or both power sources (null = leave it, 0 = no limit).</summary>
        public static bool SetMaxCpuMhz(int? acMhz, int? dcMhz)
        {
            IntPtr pScheme = IntPtr.Zero;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out pScheme) != 0 || pScheme == IntPtr.Zero) return false;
                Guid scheme = (Guid)Marshal.PtrToStructure(pScheme, typeof(Guid));
                Guid sub = SubProcessor;
                bool ok = true;
                int needed = FastCoreClass();
                for (int i = 0; i < SettingMaxFreq.Length; i++)
                {
                    Guid set = SettingMaxFreq[i];
                    uint rc = 0;
                    if (acMhz.HasValue) rc |= PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref set, (uint)Math.Max(0, acMhz.Value));
                    if (dcMhz.HasValue) rc |= PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref set, (uint)Math.Max(0, dcMhz.Value));
                    if (rc != 0 && i <= needed) ok = false;   // older Windows versions lack the settings for the other core types
                }
                return PowerSetActiveScheme(IntPtr.Zero, ref scheme) == 0 && ok;
            }
            catch { return false; }
            finally
            {
                if (pScheme != IntPtr.Zero) LocalFree(pScheme);
            }
        }

        internal static string DescribeMaxCpuMhz()
        {
            int ac, dc;
            if (!TryGetMaxCpuMhz(out ac, out dc)) return "not available";
            return string.Format("plugged in {0}, battery {1}", ac == 0 ? "no limit" : ac + " MHz", dc == 0 ? "no limit" : dc + " MHz");
        }

        internal static bool IsKnownMsiServiceName(string candidate)
        {
            if (string.IsNullOrEmpty(candidate)) return false;
            foreach (string s in MsiServiceNames)
            {
                if (string.Equals(s, candidate, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        // The MSI services that answer the Fn hotkeys (telemetry-only services don't count).
        private static readonly string[] MsiHotkeyServiceNames = { "MSI_Center_Service", "MSI Foundation Service", "Micro Star SCM" };

        public static bool IsMsiHotkeyServiceRunning()
        {
            foreach (string name in MsiHotkeyServiceNames)
            {
                try
                {
                    using (var sc = new ServiceController(name))
                    {
                        var st = sc.Status;
                        if (st == ServiceControllerStatus.Running || st == ServiceControllerStatus.StartPending) return true;
                    }
                }
                catch { }
            }
            return false;
        }

        public static int CountRunningMsiServices(out int installedCount)
        {
            installedCount = 0;
            int running = 0;
            foreach (string name in MsiServiceNames)
            {
                try
                {
                    using (var sc = new ServiceController(name))
                    {
                        var st = sc.Status;
                        installedCount++;
                        if (st == ServiceControllerStatus.Running || st == ServiceControllerStatus.StartPending)
                            running++;
                    }
                }
                catch { }
            }
            return running;
        }

        private static int ReadRegistryServiceStartType(string serviceName)
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + serviceName))
                {
                    if (key != null && key.GetValue("Start") != null)
                        return Convert.ToInt32(key.GetValue("Start"));
                }
            }
            catch { }
            return -1;
        }

        internal static bool IsVerifiedMsiProcessPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string[] trustedRoots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetEnvironmentVariable("ProgramW6432")
            };
            foreach (string root in trustedRoots)
            {
                if (string.IsNullOrEmpty(root)) continue;
                string cleanRoot = root.TrimEnd('\\');
                if (path.StartsWith(cleanRoot + @"\MSI\", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (path.StartsWith(cleanRoot + @"\WindowsApps\MICRO-STARINTERNATION.MSICenter", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool IsVerifiedMsiProcess(Process p)
        {
            try
            {
                string path = p.MainModule != null ? p.MainModule.FileName : null;
                return IsVerifiedMsiProcessPath(path);
            }
            catch
            {
                return false;
            }
        }

        public static int StopAndDisableMsiServices(AppSettings settings)
        {
            int affected = 0;
            foreach (string name in MsiServiceNames)
            {
                try
                {
                    using (var sc = new ServiceController(name))
                    {
                        ServiceControllerStatus st = sc.Status;

                        int curStart = ReadRegistryServiceStartType(name);
                        if (settings != null && (curStart == 2 || curStart == 3))
                        {
                            settings.SetServiceOriginalStart(name, curStart);
                        }

                        if (st != ServiceControllerStatus.Stopped && st != ServiceControllerStatus.StopPending)
                        {
                            try
                            {
                                sc.Stop();
                                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5));
                            }
                            catch { }
                        }

                        if (RunSc("config \"" + name + "\" start= disabled") == 0)
                        {
                            affected++;
                        }
                    }
                }
                catch { }
            }

            if (settings != null)
            {
                string ignoreErr;
                settings.Save(out ignoreErr);
            }

            // Terminate MSI Center companion/GPU-polling processes (verified by MSI path)
            foreach (string procName in MsiUserProcessNames)
            {
                try
                {
                    foreach (Process p in Process.GetProcessesByName(procName))
                    {
                        using (p)
                        {
                            try
                            {
                                if (IsVerifiedMsiProcess(p)) p.Kill();
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }
            return affected;
        }

        public static int EnableAndStartMsiServices(AppSettings settings)
        {
            int affected = 0;
            foreach (string name in MsiServiceNames)
            {
                try
                {
                    using (var sc = new ServiceController(name))
                    {
                        ServiceControllerStatus st = sc.Status;
                        int origStart = settings != null ? settings.GetServiceOriginalStart(name, 2) : 2;
                        string startMode = origStart == 3 ? "demand" : "auto";

                        if (RunSc("config \"" + name + "\" start= " + startMode) == 0)
                        {
                            affected++;
                        }

                        if (origStart == 2 && st == ServiceControllerStatus.Stopped)
                        {
                            try { sc.Start(); } catch { }
                        }
                    }
                }
                catch { }
            }
            return affected;
        }

        private static int RunSc(string args)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(
                    Path.Combine(Environment.SystemDirectory, "sc.exe"), args)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WorkingDirectory = Environment.SystemDirectory
                }))
                {
                    if (p == null) return -1;
                    if (!p.WaitForExit(5000))
                    {
                        try { p.Kill(); } catch { }
                        return -1;
                    }
                    return p.ExitCode;
                }
            }
            catch
            {
                return -1;
            }
        }
    }
}
