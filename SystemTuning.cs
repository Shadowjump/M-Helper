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
        public int UvMv;
        public bool CrashGuardTriggered;
    }

    public sealed class ModeTuningProfile
    {
        public bool Enabled;
        public int Pl1Watts;
        public int Pl2Watts;
        public int TempLimitC;
        public int EppPct;
        public CpuBoostMode BoostMode;
        public int MaxCpuFreqMhz; // 0 = Unlimited
        public bool DgpuSleep;

        public ModeTuningProfile Clone()
        {
            return new ModeTuningProfile
            {
                Enabled = Enabled,
                Pl1Watts = Pl1Watts,
                Pl2Watts = Pl2Watts,
                TempLimitC = TempLimitC,
                EppPct = EppPct,
                BoostMode = BoostMode,
                MaxCpuFreqMhz = MaxCpuFreqMhz,
                DgpuSleep = DgpuSleep
            };
        }

        public static ModeTuningProfile CreateDefault(int modeIdx)
        {
            switch (modeIdx)
            {
                case 0: // Extreme
                    return new ModeTuningProfile { Enabled = true, Pl1Watts = 65, Pl2Watts = 95, TempLimitC = 95, EppPct = 15, BoostMode = CpuBoostMode.Aggressive, DgpuSleep = false };
                case 2: // Silent
                    return new ModeTuningProfile { Enabled = true, Pl1Watts = 30, Pl2Watts = 45, TempLimitC = 80, EppPct = 70, BoostMode = CpuBoostMode.EfficientEnabled, DgpuSleep = false };
                case 3: // Battery
                    return new ModeTuningProfile { Enabled = true, Pl1Watts = 20, Pl2Watts = 30, TempLimitC = 75, EppPct = 85, BoostMode = CpuBoostMode.Disabled, DgpuSleep = true };
                default: // 1: Balanced
                    return new ModeTuningProfile { Enabled = true, Pl1Watts = 45, Pl2Watts = 65, TempLimitC = 85, EppPct = 45, BoostMode = CpuBoostMode.Aggressive, DgpuSleep = false };
            }
        }
    }

    public sealed class KeyboardRgbSettings
    {
        public KeyboardRgbMode Mode;
        public int ColorRgb;
        public int BrightnessPct;
        public KeyboardRgbSpeed Speed;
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

        private readonly object _gate = new object();
        private readonly string _settingsPath;
        private readonly Dictionary<string, int> _msiServiceOriginalStart = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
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
        private KeyboardRgbMode _rgbMode = KeyboardRgbMode.Static;
        private int _rgbColor = 0xE11D48;
        private int _rgbBrightness = 100;
        private KeyboardRgbSpeed _rgbSpeed = KeyboardRgbSpeed.Medium;
        private bool _uiLargeText;
        private bool _autoAcDcEnabled;
        private readonly ModeTuningProfile[] _modeProfiles =
        {
            ModeTuningProfile.CreateDefault(0),
            ModeTuningProfile.CreateDefault(1),
            ModeTuningProfile.CreateDefault(2),
            ModeTuningProfile.CreateDefault(3)
        };
        private bool _customFanEnabled;
        private int[] _customFanCpuSpeeds;
        private int[] _customFanGpuSpeeds;

        public AppSettings(string customSettingsPath = null)
        {
            _settingsPath = !string.IsNullOrEmpty(customSettingsPath) ? customSettingsPath : DefaultSettingsPath;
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
                throw new InvalidOperationException("Refusing to use reparse point / junction at '" + dirPath + "'.");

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
            }
        }

        public void UpdateIntelUndervolt(bool enabled, int mv)
        {
            lock (_gate)
            {
                _intelUvEnabled = enabled;
                _intelUvMv = Math.Max(IntelMsrController.MinUvMv, Math.Min(IntelMsrController.MaxUvMv, mv));
            }
        }

        public KeyboardRgbSettings GetRgbSettings()
        {
            lock (_gate)
            {
                return new KeyboardRgbSettings
                {
                    Mode = _rgbMode,
                    ColorRgb = _rgbColor,
                    BrightnessPct = _rgbBrightness,
                    Speed = _rgbSpeed
                };
            }
        }

        public void UpdateRgbPreferences(KeyboardRgbMode mode, int colorRgb, int brightnessPct, KeyboardRgbSpeed speed)
        {
            lock (_gate)
            {
                _rgbMode = (KeyboardRgbMode)Math.Max(0, Math.Min(4, (int)mode));
                _rgbColor = colorRgb & 0xFFFFFF;
                _rgbBrightness = Math.Max(0, Math.Min(100, brightnessPct));
                _rgbSpeed = (KeyboardRgbSpeed)Math.Max(0, Math.Min(2, (int)speed));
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

        public bool GetAutoAcDcEnabled()
        {
            lock (_gate) { return _autoAcDcEnabled; }
        }

        public void SetAutoAcDcEnabled(bool enabled)
        {
            lock (_gate) { _autoAcDcEnabled = enabled; }
        }

        public ModeTuningProfile GetModeProfile(int modeIdx)
        {
            int idx = Math.Max(0, Math.Min(3, modeIdx));
            lock (_gate) { return _modeProfiles[idx].Clone(); }
        }

        public void UpdateModeProfile(int modeIdx, ModeTuningProfile profile)
        {
            if (profile == null) return;
            int idx = Math.Max(0, Math.Min(3, modeIdx));
            lock (_gate)
            {
                _modeProfiles[idx] = new ModeTuningProfile
                {
                    Enabled = profile.Enabled,
                    Pl1Watts = Math.Max(IntelMsrController.MinPl1W, Math.Min(IntelMsrController.MaxPl1W, profile.Pl1Watts)),
                    Pl2Watts = Math.Max(IntelMsrController.MinPl2W, Math.Min(IntelMsrController.MaxPl2W, profile.Pl2Watts)),
                    TempLimitC = Math.Max(IntelMsrController.MinTempC, Math.Min(IntelMsrController.MaxTempC, profile.TempLimitC)),
                    EppPct = Math.Max(0, Math.Min(100, profile.EppPct)),
                    BoostMode = profile.BoostMode,
                    MaxCpuFreqMhz = profile.MaxCpuFreqMhz <= 0 ? 0 : Math.Max(1200, Math.Min(4800, profile.MaxCpuFreqMhz)),
                    DgpuSleep = profile.DgpuSleep
                };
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
                    _customFanCpuSpeeds = MsiAcpi.SanitizeFanSpeeds(cpuSpeeds);
                    _customFanGpuSpeeds = MsiAcpi.SanitizeFanSpeeds(gpuSpeeds);
                    _customFanEnabled = _categories.ShowCustomFanCurves;
                }
                else
                {
                    _customFanEnabled = false;
                }
            }
        }

        public void ClearCustomFanAutoApply()
        {
            lock (_gate)
            {
                _customFanEnabled = false;
            }
        }

        private static bool TryParseModeProfile(string raw, int modeIdx, out ModeTuningProfile profile)
        {
            profile = ModeTuningProfile.CreateDefault(modeIdx);
            if (string.IsNullOrEmpty(raw)) return false;
            string[] parts = raw.Split(',');
            if (parts.Length < 6) return false;
            int en, pl1, pl2, temp, epp, boost;
            if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out en) ||
                !int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out pl1) ||
                !int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out pl2) ||
                !int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out temp) ||
                !int.TryParse(parts[4].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out epp) ||
                !int.TryParse(parts[5].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out boost))
            {
                return false;
            }
            profile.Enabled = en != 0;
            profile.Pl1Watts = Math.Max(IntelMsrController.MinPl1W, Math.Min(IntelMsrController.MaxPl1W, pl1));
            profile.Pl2Watts = Math.Max(IntelMsrController.MinPl2W, Math.Min(IntelMsrController.MaxPl2W, pl2));
            profile.TempLimitC = Math.Max(IntelMsrController.MinTempC, Math.Min(IntelMsrController.MaxTempC, temp));
            profile.EppPct = Math.Max(0, Math.Min(100, epp));
            profile.BoostMode = (boost >= 0 && boost <= 4) ? (CpuBoostMode)boost : CpuBoostMode.Aggressive;
            int freqMhz = 0;
            if (parts.Length >= 7 && int.TryParse(parts[6].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out freqMhz))
            {
                profile.MaxCpuFreqMhz = freqMhz <= 0 ? 0 : Math.Max(1200, Math.Min(4800, freqMhz));
            }
            int dgpuSleep = modeIdx == 3 ? 1 : 0;
            if (parts.Length >= 8 && int.TryParse(parts[7].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out dgpuSleep))
            {
                profile.DgpuSleep = dgpuSleep != 0;
            }
            else
            {
                profile.DgpuSleep = (modeIdx == 3);
            }
            return true;
        }

        private static bool TryParseFanCurve(string raw, out int[] speeds)
        {
            speeds = null;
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
            speeds = MsiAcpi.SanitizeFanSpeeds(parsed);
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

        public static AppSettings LoadFrom(string explicitPath)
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
                    // Zero-trust config loading: ONLY load from Admin-protected %ProgramFiles%\M-Helper\m-helper.ini
                    if (File.Exists(DefaultSettingsPath) &&
                        !IsReparsePointOrSymlink(DefaultSettingsPath) &&
                        !IsReparsePointOrSymlink(ProtectedConfigDir))
                    {
                        path = DefaultSettingsPath;
                    }
                }

                if (path == null) return s;

                var lineList = new List<string>();
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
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
                    bool bv;

                    if (k.StartsWith("MsiSvcStart_", StringComparison.Ordinal))
                    {
                        string svcName = k.Substring("MsiSvcStart_".Length);
                        if (SystemTuning.IsKnownMsiServiceName(svcName) && int.TryParse(v, out iv) && (iv == 2 || iv == 3))
                            s._msiServiceOriginalStart[svcName] = iv;
                        continue;
                    }

                    switch (k)
                    {
                        case "RyzenAutoApplyOnStartup": if (bool.TryParse(v, out bv)) s._ryzenAutoApplyOnStartup = bv; break;
                        case "RyzenApplyPending": if (bool.TryParse(v, out bv)) s._ryzenApplyPending = bv; break;
                        case "RyzenCoEnabled": if (bool.TryParse(v, out bv)) s._ryzenCoEnabled = bv; break;
                        case "RyzenCoAllCore":
                            if (int.TryParse(v, out iv))
                                s._ryzenCoAllCore = Math.Max(RyzenSmuController.MinCo, Math.Min(RyzenSmuController.MaxCo, iv));
                            break;
                        case "RyzenTdpEnabled": if (bool.TryParse(v, out bv)) s._ryzenTdpEnabled = bv; break;
                        case "RyzenTdpWatts":
                            if (int.TryParse(v, out iv))
                                s._ryzenTdpWatts = Math.Max(RyzenSmuController.MinTdpW, Math.Min(RyzenSmuController.MaxTdpW, iv));
                            break;
                        case "RyzenTempEnabled": if (bool.TryParse(v, out bv)) s._ryzenTempEnabled = bv; break;
                        case "RyzenTempLimitC":
                            if (int.TryParse(v, out iv))
                                s._ryzenTempLimitC = Math.Max(RyzenSmuController.MinTempC, Math.Min(RyzenSmuController.MaxTempC, iv));
                            break;
                        case "IntelAutoApplyOnStartup": if (bool.TryParse(v, out bv)) s._intelAutoApplyOnStartup = bv; break;
                        case "IntelApplyPending": if (bool.TryParse(v, out bv)) s._intelApplyPending = bv; break;
                        case "IntelPl1Enabled": if (bool.TryParse(v, out bv)) s._intelPl1Enabled = bv; break;
                        case "IntelPl1Watts":
                            if (int.TryParse(v, out iv))
                                s._intelPl1Watts = Math.Max(IntelMsrController.MinPl1W, Math.Min(IntelMsrController.MaxPl1W, iv));
                            break;
                        case "IntelPl2Enabled": if (bool.TryParse(v, out bv)) s._intelPl2Enabled = bv; break;
                        case "IntelPl2Watts":
                            if (int.TryParse(v, out iv))
                                s._intelPl2Watts = Math.Max(IntelMsrController.MinPl2W, Math.Min(IntelMsrController.MaxPl2W, iv));
                            break;
                        case "IntelTempEnabled": if (bool.TryParse(v, out bv)) s._intelTempEnabled = bv; break;
                        case "IntelTempLimitC":
                            if (int.TryParse(v, out iv))
                                s._intelTempLimitC = Math.Max(IntelMsrController.MinTempC, Math.Min(IntelMsrController.MaxTempC, iv));
                            break;
                        case "IntelUvEnabled": if (bool.TryParse(v, out bv)) s._intelUvEnabled = bv; break;
                        case "IntelUvMv":
                            if (int.TryParse(v, out iv))
                                s._intelUvMv = Math.Max(IntelMsrController.MinUvMv, Math.Min(IntelMsrController.MaxUvMv, iv));
                            break;
                        case "CatLiveTelemetry": if (bool.TryParse(v, out bv)) s._categories.ShowLiveTelemetry = bv; break;
                        case "CatPerformanceModes": if (bool.TryParse(v, out bv)) s._categories.ShowPerformanceModes = bv; break;
                        case "CatFansCooling": if (bool.TryParse(v, out bv)) s._categories.ShowFansCooling = bv; break;
                        case "CatGpuMux": if (bool.TryParse(v, out bv)) s._categories.ShowGpuMux = bv; break;
                        case "CatBatteryLimit": if (bool.TryParse(v, out bv)) s._categories.ShowBatteryLimit = bv; break;
                        case "CatKeyboardRgb": if (bool.TryParse(v, out bv)) s._categories.ShowKeyboardRgb = bv; break;
                        case "RgbMode":
                            if (int.TryParse(v, out iv))
                                s._rgbMode = (KeyboardRgbMode)Math.Max(0, Math.Min(4, iv));
                            break;
                        case "RgbColor":
                            if (int.TryParse(v.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out iv))
                                s._rgbColor = iv & 0xFFFFFF;
                            break;
                        case "RgbBrightness":
                            if (int.TryParse(v, out iv))
                                s._rgbBrightness = Math.Max(0, Math.Min(100, iv));
                            break;
                        case "RgbSpeed":
                            if (int.TryParse(v, out iv))
                                s._rgbSpeed = (KeyboardRgbSpeed)Math.Max(0, Math.Min(2, iv));
                            break;
                        case "CatRyzenTuning": if (bool.TryParse(v, out bv)) s._categories.ShowRyzenTuning = bv; break;
                        case "CatWindowsPower": if (bool.TryParse(v, out bv)) s._categories.ShowWindowsPower = bv; break;
                        case "CatCustomFanCurves": if (bool.TryParse(v, out bv)) s._categories.ShowCustomFanCurves = bv; break;
                        case "CatHardwareSwitches": if (bool.TryParse(v, out bv)) s._categories.ShowHardwareSwitches = bv; break;
                        case "CatMsiServices": if (bool.TryParse(v, out bv)) s._categories.ShowMsiServices = bv; break;
                        case "UiLargeText": if (bool.TryParse(v, out bv)) s._uiLargeText = bv; break;
                        case "AutoAcDcEnabled": if (bool.TryParse(v, out bv)) s._autoAcDcEnabled = bv; break;
                        case "ModeProfile_0":
                        case "ModeProfile_1":
                        case "ModeProfile_2":
                        case "ModeProfile_3":
                            int mpIdx = k[k.Length - 1] - '0';
                            ModeTuningProfile mp;
                            if (TryParseModeProfile(v, mpIdx, out mp)) s._modeProfiles[mpIdx] = mp;
                            break;
                        case "CustomFanEnabled": if (bool.TryParse(v, out bv)) s._customFanEnabled = bv; break;
                        case "CustomFanCpu":
                            int[] cpuCurve;
                            if (TryParseFanCurve(v, out cpuCurve)) s._customFanCpuSpeeds = cpuCurve;
                            break;
                        case "CustomFanGpu":
                            int[] gpuCurve;
                            if (TryParseFanCurve(v, out gpuCurve)) s._customFanGpuSpeeds = gpuCurve;
                            break;
                    }
                }

                if (!s._categories.ShowRyzenTuning)
                {
                    s._ryzenAutoApplyOnStartup = false;
                    s._intelAutoApplyOnStartup = false;
                }
                if (!s._categories.ShowCustomFanCurves || s._customFanCpuSpeeds == null || s._customFanGpuSpeeds == null)
                {
                    s._customFanEnabled = false;
                }

                // H4 Crash Guard: if RyzenApplyPending or IntelApplyPending is still True on startup, clear pending & auto-apply
                bool needsGuardSave = false;
                if (s._ryzenApplyPending)
                {
                    s._crashGuardTriggered = true;
                    s._ryzenApplyPending = false;
                    s._ryzenAutoApplyOnStartup = false;
                    needsGuardSave = true;
                }
                if (s._intelApplyPending)
                {
                    s._intelCrashGuardTriggered = true;
                    s._intelApplyPending = false;
                    s._intelAutoApplyOnStartup = false;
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

        public bool Save(out string error)
        {
            lock (_gate)
            {
                return SaveLocked(out error);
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
                sb.AppendLine("RyzenAutoApplyOnStartup=" + _ryzenAutoApplyOnStartup);
                sb.AppendLine("RyzenApplyPending=" + _ryzenApplyPending);
                sb.AppendLine("RyzenCoEnabled=" + _ryzenCoEnabled);
                sb.AppendLine("RyzenCoAllCore=" + _ryzenCoAllCore);
                sb.AppendLine("RyzenTdpEnabled=" + _ryzenTdpEnabled);
                sb.AppendLine("RyzenTdpWatts=" + _ryzenTdpWatts);
                sb.AppendLine("RyzenTempEnabled=" + _ryzenTempEnabled);
                sb.AppendLine("RyzenTempLimitC=" + _ryzenTempLimitC);
                sb.AppendLine("IntelAutoApplyOnStartup=" + _intelAutoApplyOnStartup);
                sb.AppendLine("IntelApplyPending=" + _intelApplyPending);
                sb.AppendLine("IntelPl1Enabled=" + _intelPl1Enabled);
                sb.AppendLine("IntelPl1Watts=" + _intelPl1Watts);
                sb.AppendLine("IntelPl2Enabled=" + _intelPl2Enabled);
                sb.AppendLine("IntelPl2Watts=" + _intelPl2Watts);
                sb.AppendLine("IntelTempEnabled=" + _intelTempEnabled);
                sb.AppendLine("IntelTempLimitC=" + _intelTempLimitC);
                sb.AppendLine("IntelUvEnabled=" + _intelUvEnabled);
                sb.AppendLine("IntelUvMv=" + _intelUvMv);
                sb.AppendLine("CatLiveTelemetry=" + _categories.ShowLiveTelemetry);
                sb.AppendLine("CatPerformanceModes=" + _categories.ShowPerformanceModes);
                sb.AppendLine("CatFansCooling=" + _categories.ShowFansCooling);
                sb.AppendLine("CatGpuMux=" + _categories.ShowGpuMux);
                sb.AppendLine("CatBatteryLimit=" + _categories.ShowBatteryLimit);
                sb.AppendLine("CatKeyboardRgb=" + _categories.ShowKeyboardRgb);
                sb.AppendLine("RgbMode=" + (int)_rgbMode);
                sb.AppendLine("RgbColor=" + _rgbColor.ToString("X6", CultureInfo.InvariantCulture));
                sb.AppendLine("RgbBrightness=" + _rgbBrightness);
                sb.AppendLine("RgbSpeed=" + (int)_rgbSpeed);
                sb.AppendLine("CatRyzenTuning=" + _categories.ShowRyzenTuning);
                sb.AppendLine("CatWindowsPower=" + _categories.ShowWindowsPower);
                sb.AppendLine("CatCustomFanCurves=" + _categories.ShowCustomFanCurves);
                sb.AppendLine("CatHardwareSwitches=" + _categories.ShowHardwareSwitches);
                sb.AppendLine("CatMsiServices=" + _categories.ShowMsiServices);
                sb.AppendLine("UiLargeText=" + _uiLargeText);
                sb.AppendLine("AutoAcDcEnabled=" + _autoAcDcEnabled);
                for (int i = 0; i < 4; i++)
                {
                    ModeTuningProfile mp = _modeProfiles[i];
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "ModeProfile_{0}={1},{2},{3},{4},{5},{6},{7},{8}",
                        i, mp.Enabled ? 1 : 0, mp.Pl1Watts, mp.Pl2Watts, mp.TempLimitC, mp.EppPct, (int)mp.BoostMode, mp.MaxCpuFreqMhz, mp.DgpuSleep ? 1 : 0));
                }
                sb.AppendLine("CustomFanEnabled=" + _customFanEnabled);
                if (_customFanCpuSpeeds != null && _customFanCpuSpeeds.Length == 7)
                    sb.AppendLine("CustomFanCpu=" + FormatFanCurve(_customFanCpuSpeeds));
                if (_customFanGpuSpeeds != null && _customFanGpuSpeeds.Length == 7)
                    sb.AppendLine("CustomFanGpu=" + FormatFanCurve(_customFanGpuSpeeds));
                foreach (KeyValuePair<string, int> kv in _msiServiceOriginalStart)
                {
                    sb.AppendLine("MsiSvcStart_" + kv.Key + "=" + kv.Value);
                }

                if (IsReparsePointOrSymlink(target))
                    throw new InvalidOperationException("Refusing to overwrite reparse point / symlink at '" + target + "'.");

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
                return new RyzenApplyResult { Ok = false, Summary = "SMU controller unavailable." };

            string saveErr;
            lock (_gate)
            {
                _ryzenApplyPending = true;
                if (!SaveLocked(out saveErr))
                {
                    _ryzenApplyPending = false;
                    return new RyzenApplyResult
                    {
                        Ok = false,
                        Summary = "Cannot persist crash-guard marker (" + saveErr + "); SMU apply aborted."
                    };
                }
            }

            RyzenApplyResult res = smu.ApplyTuning(co, tdp, temp);

            lock (_gate)
            {
                if (!res.Ok)
                {
                    _ryzenApplyPending = false;
                    if (_stabilityTimer != null)
                    {
                        _stabilityTimer.Change(Timeout.Infinite, Timeout.Infinite);
                    }
                    string ignoreErr;
                    SaveLocked(out ignoreErr);
                    return res;
                }

                if (!_disposed)
                {
                    if (_stabilityTimer == null)
                    {
                        _stabilityTimer = new Timer(OnStabilityWindowElapsed, null, StabilityGuardWindowMs, Timeout.Infinite);
                    }
                    else
                    {
                        _stabilityTimer.Change(StabilityGuardWindowMs, Timeout.Infinite);
                    }
                }
            }

            return res;
        }

        public IntelApplyResult ApplyIntelWithCrashGuard(IntelMsrController intel, int? pl1, int? pl2, int? temp, int? uvMv = null)
        {
            if (intel == null)
                return new IntelApplyResult { Ok = false, Summary = "Intel MSR controller unavailable." };

            string saveErr;
            lock (_gate)
            {
                _intelApplyPending = true;
                if (!SaveLocked(out saveErr))
                {
                    _intelApplyPending = false;
                    return new IntelApplyResult
                    {
                        Ok = false,
                        Summary = "Cannot persist crash-guard marker (" + saveErr + "); Intel MSR apply aborted."
                    };
                }
            }

            IntelApplyResult res = intel.ApplyTuning(pl1, pl2, temp, uvMv);

            lock (_gate)
            {
                if (!res.Ok)
                {
                    _intelApplyPending = false;
                    if (_stabilityTimer != null && !_ryzenApplyPending)
                    {
                        _stabilityTimer.Change(Timeout.Infinite, Timeout.Infinite);
                    }
                    string ignoreErr;
                    SaveLocked(out ignoreErr);
                    return res;
                }

                if (!_disposed)
                {
                    if (_stabilityTimer == null)
                    {
                        _stabilityTimer = new Timer(OnStabilityWindowElapsed, null, StabilityGuardWindowMs, Timeout.Infinite);
                    }
                    else
                    {
                        _stabilityTimer.Change(StabilityGuardWindowMs, Timeout.Infinite);
                    }
                }
            }

            return res;
        }

        /// <summary>
        /// Windows is restarting / shutting down / signing out normally. A clean shutdown proves the
        /// CPU tuning applied at startup did not crash the PC, so the 60 s crash guard must not fire on
        /// the next boot. Crashes, power loss and hard resets never get here, so they are still caught.
        /// </summary>
        public void MarkCleanShutdown()
        {
            lock (_gate)
            {
                if (_disposed || (!_ryzenApplyPending && !_intelApplyPending)) return;
                _ryzenApplyPending = false;
                _intelApplyPending = false;
                if (_stabilityTimer != null)
                    _stabilityTimer.Change(Timeout.Infinite, Timeout.Infinite);
                string ignoreErr;
                SaveLocked(out ignoreErr);
            }
        }

        private void OnStabilityWindowElapsed(object state)
        {
            lock (_gate)
            {
                if (_disposed || (!_ryzenApplyPending && !_intelApplyPending)) return;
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
        private static readonly Guid SettingPerfEpp = new Guid("36687f9e-e3a5-4dbf-b1dc-15eb381c6863");
        private static readonly Guid SettingProcFreqMax = new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e100");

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

        public static int GetMaxCpuFreqMhz()
        {
            IntPtr pScheme = IntPtr.Zero;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out pScheme) != 0 || pScheme == IntPtr.Zero)
                    return 0;
                Guid scheme = (Guid)Marshal.PtrToStructure(pScheme, typeof(Guid));
                Guid sub = SubProcessor;
                Guid set = SettingProcFreqMax;
                uint val;
                if (PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref set, out val) == 0)
                    return (int)val;
            }
            catch { }
            finally
            {
                if (pScheme != IntPtr.Zero) LocalFree(pScheme);
            }
            return 0;
        }

        public static bool SetMaxCpuFreqMhz(int mhz)
        {
            IntPtr pScheme = IntPtr.Zero;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out pScheme) != 0 || pScheme == IntPtr.Zero)
                    return false;
                Guid scheme = (Guid)Marshal.PtrToStructure(pScheme, typeof(Guid));
                Guid sub = SubProcessor;
                Guid set = SettingProcFreqMax;
                uint v = mhz <= 0 ? 0u : (uint)Math.Max(1200, Math.Min(4800, mhz));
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

        public static int GetSpeedShiftEppPct()
        {
            IntPtr pScheme = IntPtr.Zero;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out pScheme) != 0 || pScheme == IntPtr.Zero)
                    return 50;
                Guid scheme = (Guid)Marshal.PtrToStructure(pScheme, typeof(Guid));
                Guid sub = SubProcessor;
                Guid set = SettingPerfEpp;
                uint val;
                if (PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref set, out val) == 0 && val <= 100)
                    return (int)val;
            }
            catch { }
            finally
            {
                if (pScheme != IntPtr.Zero) LocalFree(pScheme);
            }
            return 50;
        }

        public static bool SetSpeedShiftEppPct(int pct)
        {
            int clamped = Math.Max(0, Math.Min(100, pct));
            return SetSpeedShiftEppAcDc(clamped, clamped);
        }

        public static bool SetSpeedShiftEppAcDc(int acPct, int dcPct)
        {
            IntPtr pScheme = IntPtr.Zero;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out pScheme) != 0 || pScheme == IntPtr.Zero)
                    return false;
                Guid scheme = (Guid)Marshal.PtrToStructure(pScheme, typeof(Guid));
                Guid sub = SubProcessor;
                Guid set = SettingPerfEpp;
                uint ac = (uint)Math.Max(0, Math.Min(100, acPct));
                uint dc = (uint)Math.Max(0, Math.Min(100, dcPct));
                uint rcAc = PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref set, ac);
                uint rcDc = PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref set, dc);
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
