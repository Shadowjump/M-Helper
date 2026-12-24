using System;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using MHelper;

namespace MHelper.Hardware
{
    /// <summary>
    /// Registers M-Helper's own ACPI-WMI MOF classes for MSI's BIOS-provided GUID
    /// {ABBC0F6E-8EA1-11d1-00A0-C90629100000} (served by Windows' built-in wmiacpi.sys),
    /// so M-Helper works cleanly even after MSI Center is completely uninstalled.
    /// </summary>
    public static class WmiSchema
    {
        public const string AcpiClass = "MHelper_MsiAcpi";
        public const string PackageClass = "MHelper_MsiPackage32";
        private const string Version = "MHelper MSI ACPI v2";

        private static readonly string Mof =
            "#pragma namespace(\"\\\\\\\\.\\\\root\\\\WMI\")\r\n" +
            "\r\n" +
            "[WMI, Locale(\"MS\\\\0x409\"), Description(\"" + Version + ": 32-byte package\"), guid(\"{ABBC0F63-8EA1-11d1-00A0-C90629100000}\")]\r\n" +
            "class " + PackageClass + "\r\n" +
            "{\r\n" +
            "    [WmiDataId(1), read, write, MAX(32)] uint8 Bytes[];\r\n" +
            "};\r\n" +
            "\r\n" +
            "[WMI, dynamic: ToInstance, provider(\"WmiProv\"), Locale(\"MS\\\\0x409\"), Description(\"" + Version + "\"), guid(\"{ABBC0F6E-8EA1-11d1-00A0-C90629100000}\")]\r\n" +
            "class " + AcpiClass + "\r\n" +
            "{\r\n" +
            "    [key, read] string InstanceName;\r\n" +
            "    [read] boolean Active;\r\n" +
            "    [WmiMethodId(3), Implemented, read, write] void Get_EC([out] " + PackageClass + " Data);\r\n" +
            "    [WmiMethodId(9), Implemented, read, write] void Get_MasterBattery([in, out] " + PackageClass + " Data);\r\n" +
            "    [WmiMethodId(13), Implemented, read, write] void Get_Temperature([in, out] " + PackageClass + " Data);\r\n" +
            "    [WmiMethodId(17), Implemented, read, write] void Get_Fan([in, out] " + PackageClass + " Data);\r\n" +
            "    [WmiMethodId(19), Implemented, read, write] void Get_Device([in, out] " + PackageClass + " Data);\r\n" +
            "    [WmiMethodId(25), Implemented, read, write] void Get_AP([in, out] " + PackageClass + " Data);\r\n" +
            "    [WmiMethodId(27), Implemented, read, write] void Get_Data([in, out] " + PackageClass + " Data);\r\n" +
            "    [WmiMethodId(28), Implemented, read, write] void Set_Data([in, out] " + PackageClass + " Data);\r\n" +
            "    [WmiMethodId(29), Implemented, read, write] void Get_WMI([out] " + PackageClass + " Data);\r\n" +
            "};\r\n";

        public static bool IsRegistered()
        {
            try
            {
                using (var cls = new ManagementClass(@"root\WMI", AcpiClass, null))
                {
                    cls.Get();
                    return string.Equals(cls.Qualifiers["Description"].Value as string, Version, StringComparison.Ordinal);
                }
            }
            catch
            {
                return false;
            }
        }

        public static string EnsureRegistered()
        {
            using (Mutex gate = MsiAcpi.OpenGlobalEcMutex())
            {
                bool held = false;
                try
                {
                    try { held = gate.WaitOne(2000); }
                    catch (AbandonedMutexException) { held = true; }

                    return EnsureRegisteredUnlocked();
                }
                finally
                {
                    if (held)
                    {
                        try { gate.ReleaseMutex(); } catch { }
                    }
                }
            }
        }

        internal static string EnsureRegisteredUnlocked()
        {
            if (IsRegistered()) return null;

            string err = Compile(Mof);
            if (err != null)
            {
                Remove();
                err = Compile(Mof);
            }
            return err;
        }

        public static void Remove()
        {
            foreach (var name in new[] { AcpiClass, PackageClass })
            {
                try
                {
                    using (var cls = new ManagementClass(@"root\WMI", name, null))
                        cls.Delete();
                }
                catch { }
            }
        }

        private static readonly Guid MofCompilerClsid = new Guid("6daf9757-2e37-11d2-aec9-00c04fb68820");

        [StructLayout(LayoutKind.Sequential)]
        private struct CompileStatus
        {
            public int PhaseError;
            public int HResult;
            public int ObjectNumber;
            public int FirstLine;
            public int LastLine;
            public uint OutFlags;
        }

        [ComImport, Guid("6daf974e-2e37-11d2-aec9-00c04fb68820"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMofCompiler
        {
            [PreserveSig]
            int CompileFile(
                [MarshalAs(UnmanagedType.LPWStr)] string fileName,
                [MarshalAs(UnmanagedType.LPWStr)] string serverAndNamespace,
                [MarshalAs(UnmanagedType.LPWStr)] string user,
                [MarshalAs(UnmanagedType.LPWStr)] string authority,
                [MarshalAs(UnmanagedType.LPWStr)] string password,
                int optionFlags, int classFlags, int instanceFlags, ref CompileStatus info);

            [PreserveSig]
            int CompileBuffer(
                int bufferSize,
                [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] byte[] buffer,
                [MarshalAs(UnmanagedType.LPWStr)] string serverAndNamespace,
                [MarshalAs(UnmanagedType.LPWStr)] string user,
                [MarshalAs(UnmanagedType.LPWStr)] string authority,
                [MarshalAs(UnmanagedType.LPWStr)] string password,
                int optionFlags, int classFlags, int instanceFlags, ref CompileStatus info);
        }

        internal static string Compile(string mof)
        {
            object instance = null;
            try
            {
                instance = Activator.CreateInstance(Type.GetTypeFromCLSID(MofCompilerClsid, true));
                var compiler = instance as IMofCompiler;
                if (compiler == null) return "WMI MOF compiler unavailable.";

                byte[] bytes = Encoding.ASCII.GetBytes(mof);
                CompileStatus status = new CompileStatus();
                int hr = compiler.CompileBuffer(bytes.Length, bytes, null, null, null, null, 0, 0, 0, ref status);
                return hr == 0 ? null : string.Format("MOF compile failed: 0x{0:X8} (phase {1}, lines {2}-{3})", hr, status.PhaseError, status.FirstLine, status.LastLine);
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
            finally
            {
                if (instance != null && Marshal.IsComObject(instance))
                    Marshal.ReleaseComObject(instance);
            }
        }
    }

    public enum ShiftMode
    {
        Unknown = -1,
        Eco = 0xC2,
        Balanced = 0xC1,
        Sport = 0xC0,
        Extreme = 0xC4
    }

    public enum FanMode
    {
        Unknown = -1,
        Auto = 0x0D,
        Silent = 0x1D,
        Advanced = 0x8D
    }

    public sealed class FanTables
    {
        public int[] CpuTemps = new int[6];   // 0x6A - 0x6F
        public int[] CpuSpeeds = new int[7];  // 0x72 - 0x78 (slot 0 = below T0, slots 1..6 = at T0..T5)
        public int[] GpuTemps = new int[6];   // 0x82 - 0x87
        public int[] GpuSpeeds = new int[7];  // 0x8A - 0x90
    }

    public sealed class FanApplyResult
    {
        public bool Ok;
        public string Message;
        public int[] AppliedCpuSpeeds;
        public int[] AppliedGpuSpeeds;
    }

    public sealed class ExtraSwitchState
    {
        public bool Ok;
        public bool WebcamEnabled;
        public bool FnWinSwapped;
    }

    public sealed class EcSnapshot
    {
        public int CpuTempC;
        public int GpuTempC;
        public int CpuFanRpm;
        public int GpuFanRpm;
        public int ChargeLimitPct;
        public ShiftMode ShiftMode = ShiftMode.Unknown;   // stays Unknown when the read is skipped or fails (not 0)
        public FanMode FanMode = FanMode.Unknown;
        public bool CoolerBoost;
        public bool GpuSwitchSupportedByEc;
        public bool WebcamEnabled;
        public bool FnWinSwapped;
        public int BatteryPercent;
        public bool AcOnline;
        public double BatteryWatts;       // +charging, -discharging, 0 idle
        public double BatteryHealthPct;   // 0 if unknown
    }

    /// <summary>
    /// Serialized, driver-free access to MSI's WMI v2 Embedded Controller interface.
    /// Self-heals if the Windows WMI service restarts, disposes all COM enumerators/objects cleanly,
    /// and reads CPU/GPU temps & fan RPMs directly from EC registers so the discrete GPU is never woken.
    /// </summary>
    public sealed class MsiAcpi : IDisposable
    {
        /// <summary>TryOpen errors stay English (they also go into the hardware report); the UI translates them.</summary>
        internal const string AcpiOpenFailedPrefix = "Failed to open MSI ACPI-WMI: ";

        /// <summary>Translated text of a TryOpen error, for display only.</summary>
        public static string DisplayError(string error)
        {
            if (error == null) return null;
            if (error.StartsWith(AcpiOpenFailedPrefix, StringComparison.Ordinal))
                return L.F("Failed to open MSI ACPI-WMI: {0}", error.Substring(AcpiOpenFailedPrefix.Length));
            return L.T(error);
        }

        public const int PackageSize = 32;

        // Verified MSI EC registers (corroborated against upstream MControlSuite/msi-ec CONF_G2_10 for 182LIMS1.1)
        public const byte RegSpeakerMuteLed = 0x2D;   // bit 1 (0x02) = speaker-mute key LED (msi-ec: next to the mic LED in every Gen-2 layout that has one)
        public const byte RegMicMuteLed = 0x2C;       // bit 1 (0x02) = mic-mute key LED (msi-ec G2 layout; verified on Vector A18 HX)
        public const byte RegWebcam = 0x2E;           // bit 1 (0x02) = Webcam enable
        public const byte RegCapabilities = 0x2F;     // bit 6 (0x40) = GpuSwitch
        public const byte RegCpuTemp = 0x68;
        public const byte RegCpuFanTempsBase = 0x6A;  // 6 bytes (0x6A..0x6F)
        public const byte RegCpuFanLiveDuty = 0x71;
        public const byte RegCpuFanSpeedsBase = 0x72; // 7 bytes (0x72..0x78)
        public const byte RegGpuTemp = 0x80;
        public const byte RegGpuFanLiveDuty = 0x89;
        public const byte RegGpuFanTempsBase = 0x82;  // 6 bytes (0x82..0x87)
        public const byte RegGpuFanSpeedsBase = 0x8A; // 7 bytes (0x8A..0x90)
        public const byte RegCoolerBoost = 0x98;      // bit 7 (0x80)
        public const byte RegBiosStatus = 0xBE;
        public const byte RegFan1RpmHi = 0xC8;
        public const byte RegFan1RpmLo = 0xC9;
        public const byte RegFan2RpmHi = 0xCA;
        public const byte RegFan2RpmLo = 0xCB;
        public const byte RegGpuSwitchRequest = 0xD1;
        public const byte RegShiftMode = 0xD2;
        public const byte RegFanMode = 0xD4;
        public const byte RegChargeLimit = 0xD7;      // 0x80 + percentage
        public const byte RegFnWinSwap = 0xE8;        // bit 4 (0x10) = Swap Fn <-> Windows key
        public const byte RegKbdBacklight = 0xD3;     // single-colour keyboard backlight: 0x80 + level 0..3 (msi-ec kbd_bl, G2 layouts)
        public const int KbdBacklightMaxLevel = 3;

        // Per-slot minimum safe fan floor (%) — allows silent 0% at low idle (slots 0..1),
        // enforces active cooling from step 2 upward so [0,0,0,0,0,0,45] is impossible.
        public const int MaxFanSpeedPct = 150;
        public static readonly int[] MinSafeFanFloor = { 0, 0, 20, 30, 40, 50, 60 };
        public static readonly int[] DefaultAutoCpuSpeeds = { 20, 25, 30, 35, 45, 55, 65 };
        public static readonly int[] DefaultAutoGpuSpeeds = { 0, 20, 25, 35, 45, 55, 65 };

        private static readonly Regex EcFirmwarePattern = new Regex(@"^[0-9A-Z]{4}[A-Z0-9]{4}\.[0-9A-Z]{3}", RegexOptions.CultureInvariant);
        private static readonly object ProcessGate = new object();
        private static readonly TimeSpan ReconnectBackoff = TimeSpan.FromSeconds(5);

        private readonly Mutex _machineGate = OpenGlobalEcMutex();

        private static MutexSecurity BuildAdminMutexSecurity()
        {
            var sec = new MutexSecurity();
            sec.SetAccessRuleProtection(true, false);
            sec.AddAccessRule(new MutexAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                MutexRights.FullControl,
                AccessControlType.Allow));
            sec.AddAccessRule(new MutexAccessRule(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                MutexRights.FullControl,
                AccessControlType.Allow));
            return sec;
        }

        internal static Mutex OpenGlobalEcMutex()
        {
            const string globalName = @"Global\M-Helper.EcCall";
            MutexSecurity sec = BuildAdminMutexSecurity();
            try
            {
                bool created;
                return new Mutex(false, globalName, out created, sec);
            }
            catch
            {
                try { return Mutex.OpenExisting(globalName); }
                catch
                {
                    bool localCreated;
                    return new Mutex(false, @"Local\M-Helper.EcCall", out localCreated, sec);
                }
            }
        }

        private ManagementScope _scope;
        private ManagementClass _packageClass;
        private ManagementObject _instance;
        private string _acpiClassName;
        private string _pkgClassName;
        private DateTime _nextReconnectUtc = DateTime.MinValue;
        private bool _broken;
        private double _cachedBatteryHealthPct;
        private byte[] _stockAutoCpu;
        private byte[] _stockAutoGpu;
        private bool _disposed;

        public int WmiMajor { get; private set; }
        public int WmiMinor { get; private set; }
        public string EcFirmware { get; private set; }
        public string EcVersion
        {
            get { return EcFirmware != null && EcFirmware.Length >= 12 ? EcFirmware.Substring(0, 12) : (EcFirmware ?? ""); }
        }
        public bool CanWrite { get; private set; }
        /// <summary>This EC firmware's register layout from the Linux msi-ec driver (EcLayouts), or null when msi-ec doesn't list it.</summary>
        public EcLayout Layout { get; private set; }
        /// <summary>The models msi-ec lists for this EC firmware (null when not listed).</summary>
        public string LayoutModels { get; private set; }

        // Older MSI BIOS without MSI_ACPI: EC bytes through MSI's WMI data blocks (MsiWmiV1.cs). Null on every other laptop.
        private WmiV1Channel _v1;
        private WmiV1Profile _v1Profile;
        // Direct EC (PawnIO) for the few bytes the data blocks don't reach; null when PawnIO is missing or the check failed.
        private EcDirect _ecDirect;
        private string _ecDirectProblem;
        // Direct-EC bytes are polled from this cache (refreshed at most every DirectCacheMs): port access competes with
        // Windows' own EC driver, and the refresh tick must not hit it every second. Writes and the checks before them read fresh.
        private const long DirectCacheMs = 30000;
        private const long DirectCacheCoolerBoostMs = 5000;
        private readonly System.Collections.Generic.Dictionary<int, byte> _directCache = new System.Collections.Generic.Dictionary<int, byte>();
        private readonly System.Collections.Generic.Dictionary<int, long> _directCacheAt = new System.Collections.Generic.Dictionary<int, long>();
        // Bit-feature bytes as read when direct EC opened: a bit write needs the other bits to still match this
        // (minus status bits that change on their own), so a stray read can never be written back.
        private readonly System.Collections.Generic.Dictionary<int, byte> _directBaseline = new System.Collections.Generic.Dictionary<int, byte>();

        private static int DirectVolatileBits(int address) { return address == 0xBF ? 0x03 : 0; }   // 0xBF bits 0-1: RECY / RSUS

        /// <summary>
        /// A direct bit-feature byte trusted enough to change one bit of: a stable read whose other bits still match
        /// the open-time baseline (minus status bits). Null = don't touch it.
        /// </summary>
        private byte? ReadDirectBitsLocked(WmiV1Slot slot)
        {
            byte? cur = ReadDirectStableLocked(slot.DirectAddress);
            if (!cur.HasValue) return null;
            byte baseline;
            if (!_directBaseline.TryGetValue(slot.DirectAddress, out baseline)) _directBaseline[slot.DirectAddress] = baseline = cur.Value;   // priming read failed: this stable read becomes the baseline
            int keep = ~(slot.WriteMask | DirectVolatileBits(slot.DirectAddress)) & 0xFF;
            return ((cur.Value ^ baseline) & keep) == 0 ? cur : null;
        }

        /// <summary>Three agreeing direct reads ~15 ms apart (each one already a double read), or null.</summary>
        private byte? ReadDirectStableLocked(int address)
        {
            if (_ecDirect == null) return null;
            // A stray byte breaks the agreement: one more round, ~100 ms later, before giving up.
            byte? v = ReadDirectStableOnceLocked(address);
            if (v.HasValue) return v;
            Thread.Sleep(100);
            return ReadDirectStableOnceLocked(address);
        }

        private byte? ReadDirectStableOnceLocked(int address)
        {
            byte? first = null;
            int good = 0;
            for (int i = 0; i < 8 && good < 3; i++)
            {
                if (i > 0) Thread.Sleep(15);
                byte? v = _ecDirect.Read((byte)address);
                if (!v.HasValue) continue;   // a failed handshake is not a wrong value: try again
                if (first.HasValue && first.Value != v.Value) return null;
                first = v;
                good++;
            }
            if (good < 3) return null;
            _directCache[address] = first.Value;
            _directCacheAt[address] = DirectClock.ElapsedMilliseconds;
            return first;
        }
        private static readonly System.Diagnostics.Stopwatch DirectClock = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>
        /// One direct-EC byte. fresh = read the EC now (else the cache while younger than DirectCacheMs); a failed read
        /// falls back to the last good value unless strict.
        /// </summary>
        private byte? ReadDirectLocked(int address, bool fresh, bool strict)
        {
            if (_ecDirect == null) return null;
            byte cached;
            bool have = _directCache.TryGetValue(address, out cached);
            // Cooler Boost also changes from its own key (handled by the EC), so it is re-read sooner.
            long maxAge = address == 0x98 ? DirectCacheCoolerBoostMs : DirectCacheMs;
            if (!fresh && have && DirectClock.ElapsedMilliseconds - _directCacheAt[address] < maxAge) return cached;
            // Three agreeing reads (caches the value itself): a single read can catch a byte meant for Windows (Alpha 15).
            byte? v = ReadDirectStableOnceLocked(address);
            if (v.HasValue) return v;
            return have && !strict ? (byte?)cached : null;
        }

        /// <summary>Like ReadEcLocked, but a direct-EC byte is read from the EC now (cache only if that read fails).</summary>
        private byte? ReadEcFreshLocked(byte address)
        {
            WmiV1Slot slot;
            if (_v1 != null && _v1Profile.TryGet(address, out slot) && slot.IsDirect)
                return ReadDirectLocked(slot.DirectAddress, true, false);
            return ReadEcLocked(address);
        }

        /// <summary>On the data-block channel: the slot exists and, if it is a direct-EC one, PawnIO is open.</summary>
        private bool V1Reachable(byte reg)
        {
            WmiV1Slot slot;
            return _v1Profile.TryGet(reg, out slot) && (!slot.IsDirect || _ecDirect != null);
        }

        /// <summary>Bit of the mic-key LED in its register.</summary>
        private byte MicLedMask { get { return _v1 != null ? _v1Profile.MicLedMask : (byte)0x02; } }

        /// <summary>True when the EC is reached through MSI's older WMI data blocks (e.g. Alpha 15 B5EE), not MSI_ACPI.</summary>
        public bool IsWmiV1 { get { return _v1 != null; } }

        /// <summary>How M-Helper reaches the EC, for the report.</summary>
        public string Channel
        {
            get
            {
                return _v1 == null ? "MSI_ACPI (" + _acpiClassName + ")"
                    : "WMI data blocks, " + _v1.Describe() + ", map " + _v1Profile.Name + "; " + _v1Profile.Notes
                      + "; direct EC (charge limit, Cooler Boost, Fn/Win): "
                      + (_ecDirect != null ? "PawnIO OK (" + _ecDirect.Stats + ")" : "off (" + (_ecDirectProblem ?? "not tried") + ")");
            }
        }

        /// <summary>False where this laptop's EC can't be reached for the feature (only on the WMI data-block channel).</summary>
        public bool HasChargeLimit { get { return _v1 == null || V1Reachable(RegChargeLimit); } }
        public bool HasCoolerBoost { get { return _v1 == null || V1Reachable(RegCoolerBoost); } }
        public bool HasFnWinSwap { get { return _v1 == null || V1Reachable(RegFnWinSwap); } }
        public bool HasWebcamSwitch { get { return _v1 == null || V1Reachable(RegWebcam); } }
        // Gen-2: only where msi-ec documents the LED at 0x2C bit 1 (or the firmware is not in its list at all).
        public bool HasMicMuteLed
        {
            get
            {
                if (_v1 != null) return V1Reachable(RegMicMuteLed);
                return Layout == null || (Layout.MicMuteLed == RegMicMuteLed && Layout.LedBit == 1);
            }
        }
        // Only for a firmware msi-ec lists: nothing is written on a guess.
        public bool HasSpeakerMuteLed { get { return _v1 == null && Layout != null && Layout.MicMuteLed == RegMicMuteLed && Layout.LedBit == 1; } }
        public bool HasGpuSwitch { get { return _v1 == null || (V1Reachable(RegGpuSwitchRequest) && V1Reachable(RegCapabilities)); } }

        /// <summary>Whether this EC takes the mode (Sport is missing on older layouts, see EcLayout.ShiftModes).</summary>
        public bool SupportsShiftMode(ShiftMode mode)
        {
            if (mode == ShiftMode.Unknown) return false;
            if (_v1 == null) return true;
            return Layout != null && Array.IndexOf(Layout.ShiftModes, (byte)mode) >= 0;
        }

        /// <summary>Highest fan speed (%) written to this EC.</summary>
        public int FanSpeedCapPct { get { return _v1 != null ? _v1Profile.MaxFanSpeedPct : MaxFanSpeedPct; } }

        // Why EC writes are locked: kept as raw data and worded at read time (L.English() in the report keeps it English).
        private enum WriteLockKind { None, WmiVersion, EcFirmware, EcUnreadable, EcSanity, EcLayout, V1Sanity }
        private WriteLockKind _writeLock;
        private byte _sanityCharge;
        private byte _sanityShift;

        public string WriteDisabledReason
        {
            get
            {
                switch (_writeLock)
                {
                    case WriteLockKind.WmiVersion: return L.F("Unsupported WMI version {0}.{1} (only v2.x writes are enabled).", WmiMajor, WmiMinor);
                    case WriteLockKind.EcFirmware: return L.F("Unrecognized EC firmware version '{0}'; writes locked for safety.", EcFirmware ?? "");
                    case WriteLockKind.EcUnreadable: return L.T("Could not read EC registers for safety validation.");
                    case WriteLockKind.EcSanity: return L.F("EC sanity check failed (0xD7=0x{0:X2}, 0xD2=0x{1:X2}); writes locked to protect hardware.", _sanityCharge, _sanityShift);
                    case WriteLockKind.EcLayout: return L.F("This EC keeps its settings at other addresses (msi-ec layout {0}); writes locked until M-Helper supports it.", Layout != null ? Layout.Name : "");
                    case WriteLockKind.V1Sanity: return L.F("EC sanity check failed (mode 0x{0:X2}, fan mode 0x{1:X2}); writes locked to protect hardware.", _sanityShift, _sanityCharge);
                    default: return null;
                }
            }
        }

        private MsiAcpi(ManagementScope scope, ManagementObject instance, ManagementClass packageClass, string acpiClassName, string pkgClassName)
        {
            _scope = scope;
            _instance = instance;
            _packageClass = packageClass;
            _acpiClassName = acpiClassName;
            _pkgClassName = pkgClassName;
            EcFirmware = "";
        }

        public static MsiAcpi TryOpen(out string error)
        {
            string regErr = WmiSchema.EnsureRegistered();
            string acpiClassName = regErr == null ? WmiSchema.AcpiClass : "MSI_ACPI";
            string pkgClassName = regErr == null ? WmiSchema.PackageClass : "Package_32";

            ManagementScope scope;
            ManagementObject inst;
            ManagementClass pkgClass;
            if (!TryBind(acpiClassName, pkgClassName, out scope, out inst, out pkgClass, out error))
            {
                // No MSI_ACPI: older MSI BIOS may still have the WMI data blocks. Only firmware with a known map opens.
                MsiAcpi v1 = TryOpenWmiV1();
                if (v1 != null) error = null;
                return v1;
            }

            var acpi = new MsiAcpi(scope, inst, pkgClass, acpiClassName, pkgClassName);

            byte[] wmi = acpi.Call("Get_WMI", null);
            if (wmi == null || wmi.Length < 3 || wmi[0] != 1)
            {
                acpi.Dispose();
                error = L.N("MSI ACPI-WMI interface did not respond.");
                return null;
            }

            acpi.WmiMajor = wmi[1];
            acpi.WmiMinor = wmi[2];

            byte[] ec = acpi.Call("Get_EC", null);
            if (ec != null && ec.Length >= 30 && ec[0] == 1)
            {
                acpi.EcFirmware = Encoding.ASCII.GetString(ec, 2, 28).TrimEnd('\0', ' ');
            }
            string models;
            acpi.Layout = EcLayouts.Find(acpi.EcFirmware, out models);
            acpi.LayoutModels = models;

            acpi.ValidateWriteSafety();
            if (acpi.CanWrite)
                acpi.RunBatchLocked(delegate { acpi.CaptureStockAutoCurvesIfValidLocked(); return true; }, false);
            acpi._cachedBatteryHealthPct = acpi.QueryBatteryHealthPct();
            error = null;
            return acpi;
        }

        private static MsiAcpi TryOpenWmiV1()
        {
            using (Mutex gate = OpenGlobalEcMutex())
            {
                bool held = false;
                WmiV1Channel ch = null;
                string fw = null;
                try
                {
                    try { held = gate.WaitOne(2000); }
                    catch (AbandonedMutexException) { held = true; }
                    if (!held) return null;

                    string err;
                    ch = WmiV1Channel.TryOpen(out err);
                    if (ch == null) return null;
                    fw = ch.ReadFirmware();
                }
                catch
                {
                    if (ch != null) ch.Dispose();
                    return null;
                }
                finally
                {
                    if (held) { try { gate.ReleaseMutex(); } catch { } }
                }

                WmiV1Profile profile = WmiV1Profiles.Find(fw);
                if (profile == null)
                {
                    ch.Dispose();
                    return null;
                }

                var acpi = new MsiAcpi(null, null, null, null, null);
                acpi._v1 = ch;
                acpi._v1Profile = profile;
                acpi.WmiMajor = 1;
                acpi.WmiMinor = 0;
                acpi.EcFirmware = fw;
                string models;
                acpi.Layout = EcLayouts.Find(fw, out models);
                acpi.LayoutModels = models;
                acpi.OpenDirectEc();
                acpi.ValidateWriteSafety();
                if (acpi.CanWrite)
                    acpi.RunBatchLocked(delegate { acpi.CaptureStockAutoCurvesIfValidLocked(); return true; }, false);
                if (acpi._stockAutoCpu == null || acpi._stockAutoGpu == null)
                    acpi.SetStockFanTable(profile.StockCpuSpeeds, profile.StockGpuSpeeds);
                acpi._cachedBatteryHealthPct = 0;
                return acpi;
            }
        }

        /// <summary>
        /// Opens direct EC (PawnIO) for the profile's direct bytes. Kept only if the EC firmware string read straight from
        /// EC RAM (0xA0..0xAB) matches the one the data blocks gave: proves the ports reach this EC and the reads work.
        /// </summary>
        private void OpenDirectEc()
        {
            string problem;
            EcDirect ec = EcDirect.TryOpen(out problem);
            if (ec == null) { _ecDirectProblem = problem; return; }
            string want = EcFirmware != null && EcFirmware.Length >= 12 ? EcFirmware.Substring(0, 12) : null;
            var got = new StringBuilder();
            bool ok = false;
            // The EC can be busy at start-up (Windows' own EC traffic): up to ~2 s of tries before giving up.
            for (int attempt = 0; attempt < 6 && !ok && want != null; attempt++)
            {
                if (attempt > 0) Thread.Sleep(attempt * 100);
                got.Length = 0;
                ok = RunBatchLocked(delegate
                {
                    for (int i = 0; i < 12; i++)
                    {
                        byte? b = ec.Read((byte)(0xA0 + i));
                        if (!b.HasValue) return false;
                        got.Append((char)b.Value);
                    }
                    return true;
                }, false) && got.ToString() == want;
            }
            if (!ok)
            {
                _ecDirectProblem = (got.Length == 12 ? "EC RAM firmware '" + got + "' does not match" : "EC RAM not readable") + "; " + ec.Stats;
                ec.Dispose();
                return;
            }
            _ecDirect = ec;
            _ecDirectProblem = null;
            RunBatchLocked(delegate
            {
                foreach (byte reg in new[] { RegChargeLimit, RegCoolerBoost, RegFnWinSwap })
                {
                    WmiV1Slot slot;
                    if (!_v1Profile.TryGet(reg, out slot) || !slot.IsDirect) continue;
                    if (slot.WriteMask != 0 && slot.WriteMask != 0xFF)
                    {
                        byte? b = ReadDirectStableLocked(slot.DirectAddress);
                        if (b.HasValue) _directBaseline[slot.DirectAddress] = b.Value;
                    }
                    else ReadDirectLocked(slot.DirectAddress, true, false);
                }
                return true;
            }, false);
        }

        private void CaptureStockAutoCurvesIfValidLocked()
        {
            if (_stockAutoCpu != null && _stockAutoGpu != null) return;
            byte? fm = ReadEcLocked(RegFanMode);
            if (!fm.HasValue || fm.Value != (byte)FanMode.Auto) return;

            var c = new byte[7];
            var g = new byte[7];
            for (int i = 0; i < 7; i++)
            {
                byte? cv = ReadEcLocked((byte)(RegCpuFanSpeedsBase + i));
                byte? gv = ReadEcLocked((byte)(RegGpuFanSpeedsBase + i));
                if (!cv.HasValue || !gv.HasValue) return;
                c[i] = cv.Value;
                g[i] = gv.Value;
            }

            if (c[0] == c[1] && c[1] == c[2] && c[2] == c[3]) return;
            if (!IsPlausibleStockTable(c) || !IsPlausibleStockTable(g)) return;
            // On any other model this exact table is what an earlier fallback restore wrote, not the laptop's own.
            if (!BuiltInTableIsOwn && IsBuiltInTable(c, g)) return;
            _stockAutoCpu = c;
            _stockAutoGpu = g;
        }

        /// <summary>The built-in default tables were read from the Vector A18 (EC 182L...); elsewhere they are only a fallback.</summary>
        private bool BuiltInTableIsOwn
        {
            get { return _v1 == null && EcFirmware != null && EcFirmware.StartsWith("182L", StringComparison.Ordinal); }
        }

        private static bool IsBuiltInTable(byte[] cpu, byte[] gpu)
        {
            for (int i = 0; i < 7; i++)
                if (cpu[i] != DefaultAutoCpuSpeeds[i] || gpu[i] != DefaultAutoGpuSpeeds[i]) return false;
            return true;
        }

        private static bool IsPlausibleStockTable(byte[] speeds)
        {
            foreach (byte b in speeds) if (b > MaxFanSpeedPct) return false;
            return speeds[6] > 0;
        }

        /// <summary>True when going back to Auto/Silent writes this laptop's own fan table, not the built-in fallback.</summary>
        public bool StockFanTableKnown
        {
            get { return (_stockAutoCpu != null && _stockAutoGpu != null) || BuiltInTableIsOwn; }
        }

        /// <summary>The laptop's own Auto fan table, if it has been read (see SetStockFanTable).</summary>
        public bool TryGetStockFanTable(out int[] cpu, out int[] gpu)
        {
            byte[] c = _stockAutoCpu, g = _stockAutoGpu;
            cpu = c == null ? null : Array.ConvertAll(c, delegate(byte b) { return (int)b; });
            gpu = g == null ? null : Array.ConvertAll(g, delegate(byte b) { return (int)b; });
            return cpu != null && gpu != null;
        }

        /// <summary>Uses the Auto fan table saved on an earlier start. Call before anything writes the fans.</summary>
        public bool SetStockFanTable(int[] cpu, int[] gpu)
        {
            if (cpu == null || gpu == null || cpu.Length != 7 || gpu.Length != 7) return false;
            var c = new byte[7];
            var g = new byte[7];
            for (int i = 0; i < 7; i++)
            {
                int cap = FanSpeedCapPct;   // 100 on the data-block channel: a higher saved value would be refused there
                if (cpu[i] < 0 || cpu[i] > cap || gpu[i] < 0 || gpu[i] > cap) return false;
                c[i] = (byte)cpu[i];
                g[i] = (byte)gpu[i];
            }
            if (!IsPlausibleStockTable(c) || !IsPlausibleStockTable(g)) return false;
            _stockAutoCpu = c;
            _stockAutoGpu = g;
            return true;
        }

        private static bool TryBind(string acpiClassName, string pkgClassName, out ManagementScope scope, out ManagementObject inst, out ManagementClass pkgClass, out string error)
        {
            scope = null;
            inst = null;
            pkgClass = null;
            try
            {
                scope = new ManagementScope(@"\\.\root\WMI");
                scope.Connect();

                using (var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM " + acpiClassName)))
                using (ManagementObjectCollection col = searcher.Get())
                {
                    foreach (ManagementBaseObject baseObj in col)
                    {
                        var mo = baseObj as ManagementObject;
                        if (mo != null && inst == null)
                        {
                            inst = mo;
                        }
                        else
                        {
                            baseObj.Dispose();
                        }
                    }
                }

                if (inst == null)
                {
                    error = L.N("MSI ACPI-WMI interface not found on this machine.");
                    return false;
                }

                pkgClass = new ManagementClass(scope, new ManagementPath(pkgClassName), null);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                if (inst != null) { inst.Dispose(); inst = null; }
                if (pkgClass != null) { pkgClass.Dispose(); pkgClass = null; }
                error = AcpiOpenFailedPrefix + ex.Message;
                return false;
            }
        }

        private void ValidateWriteSafety()
        {
            if (_v1 != null)
            {
                ValidateWriteSafetyV1();
                return;
            }

            if (WmiMajor != 2)
            {
                CanWrite = false;
                _writeLock = WriteLockKind.WmiVersion;
                return;
            }

            if (string.IsNullOrEmpty(EcFirmware) || !EcFirmwarePattern.IsMatch(EcFirmware))
            {
                CanWrite = false;
                _writeLock = WriteLockKind.EcFirmware;
                return;
            }

            // msi-ec lists this firmware with a different register map: never write M-Helper's addresses there.
            if (Layout != null && !Layout.MatchesMHelperMap)
            {
                CanWrite = false;
                _writeLock = WriteLockKind.EcLayout;
                return;
            }

            byte? charge = ReadEc(RegChargeLimit);
            byte? shift = ReadEc(RegShiftMode);
            if (!charge.HasValue || !shift.HasValue)
            {
                CanWrite = false;
                _writeLock = WriteLockKind.EcUnreadable;
                return;
            }

            int pct = charge.Value - 0x80;
            // msi-ec (get_end_threshold): bit 7 set + low bits 0 = limit supported but never set. Valid state.
            bool chargeSane = (pct >= 10 && pct <= 100) || charge.Value == 0x80;
            bool shiftSane = shift.Value == 0xC0 || shift.Value == 0xC1 || shift.Value == 0xC2 || shift.Value == 0xC4;

            if (!chargeSane || !shiftSane)
            {
                CanWrite = false;
                _sanityCharge = charge.Value;
                _sanityShift = shift.Value;
                _writeLock = WriteLockKind.EcSanity;
                return;
            }

            CanWrite = true;
            _writeLock = WriteLockKind.None;
        }

        /// <summary>Data-block channel: the firmware must be the one the map was decoded for, msi-ec must agree on the
        /// layout, and mode / fan mode must read back as values that layout uses.</summary>
        private void ValidateWriteSafetyV1()
        {
            CanWrite = false;
            if (string.IsNullOrEmpty(EcFirmware) || !EcFirmwarePattern.IsMatch(EcFirmware)
                || !EcFirmware.StartsWith(_v1Profile.EcPrefix, StringComparison.Ordinal))
            {
                _writeLock = WriteLockKind.EcFirmware;
                return;
            }
            if (Layout == null || Layout.Name != _v1Profile.LayoutName)
            {
                _writeLock = WriteLockKind.EcLayout;
                return;
            }

            byte? shift = ReadEc(RegShiftMode);
            byte? fan = ReadEc(RegFanMode);
            if (!shift.HasValue || !fan.HasValue)
            {
                _writeLock = WriteLockKind.EcUnreadable;
                return;
            }
            bool shiftSane = Array.IndexOf(Layout.ShiftModes, shift.Value) >= 0;
            bool fanSane = fan.Value == (byte)FanMode.Auto || fan.Value == (byte)FanMode.Silent || fan.Value == (byte)FanMode.Advanced;
            if (!shiftSane || !fanSane)
            {
                _sanityShift = shift.Value;
                _sanityCharge = fan.Value;
                _writeLock = WriteLockKind.V1Sanity;
                return;
            }

            CanWrite = true;
            _writeLock = WriteLockKind.None;
        }

        public byte? ReadEc(byte address)
        {
            // Called on user actions / events, not by the refresh tick: a direct-EC byte is read now, not from the cache.
            if (_v1 != null) return RunBatchLocked(() => ReadEcFreshLocked(address), null);
            byte[] input = new byte[PackageSize];
            input[0] = address;
            byte[] output = Call("Get_Data", input);
            if (output == null || output.Length < 2 || output[0] != 1) return null;
            return output[1];
        }

        /// <summary>
        /// Read-only dump of EC RAM 0x00..0xFF for hardware reports. Reads in 16-byte batches so the
        /// machine-wide EC mutex is never held long enough to starve the tray app. Null = unreadable.
        /// </summary>
        public byte?[] DumpEcReadOnly()
        {
            var result = new byte?[256];
            bool direct = _v1 != null && _ecDirect != null;
            if (direct)
            {
                // Direct EC shares the ports with Windows' own EC driver: 256 quick reads took its event bytes (Alpha 15,
                // test 1.0.25.5: 0x90 / 0x03 strays). Only the bytes M-Helper uses, one read each, 25 ms apart (display only:
                // temperatures and fan speeds move, so three agreeing reads would mostly print '--'); '--' for the rest.
                foreach (int a in DirectDumpAddresses)
                {
                    int addr = a;
                    Thread.Sleep(25);
                    result[addr] = RunBatchLocked(delegate { return _ecDirect != null ? _ecDirect.Read((byte)addr) : null; }, (byte?)null);
                }
                return result;
            }
            for (int row = 0; row < 16; row++)
            {
                int baseAddr = row * 16;
                RunBatchLocked(delegate
                {
                    for (int i = 0; i < 16; i++)
                        result[baseAddr + i] = ReadEcLocked((byte)(baseAddr + i));
                    return true;
                }, false);
            }
            return result;
        }

        // Direct-EC report dump (G1_2, Alpha 15): mic / mute LED, webcam, temps, fan duties, Cooler Boost, Fn/Win,
        // EC firmware text, fan RPM, charge limit, mode, fan mode.
        private static readonly int[] DirectDumpAddresses =
        {
            0x2B, 0x2C, 0x2E, 0x68, 0x71, 0x80, 0x89, 0x98, 0xBF,
            0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xAB,
            0xC8, 0xC9, 0xCA, 0xCB, 0xCC, 0xCD, 0xEF, 0xF2, 0xF4,
        };

        /// <summary>What DumpEcReadOnly's addresses mean (only differs on the WMI data-block channel).</summary>
        public string EcDumpSource
        {
            get
            {
                if (_v1 == null) return null;
                return _ecDirect != null ? "real EC addresses, read directly through PawnIO; only the bytes M-Helper uses, '--' = not read"
                    : "M-Helper's register numbers (A18 layout) over MSI's WMI blocks, not real EC addresses; '--' = not mapped";
            }
        }

        public bool WriteEc(byte address, byte value)
        {
            if (!CanWrite) return false;
            if (_v1 != null) return RunBatchLocked(() => WriteEcLocked(address, value), false);
            byte[] input = new byte[PackageSize];
            input[0] = address;
            input[1] = value;
            byte[] output = Call("Set_Data", input);
            return output != null && output.Length >= 1 && output[0] == 1;
        }

        private byte? ReadEcLocked(byte address)
        {
            if (_v1 != null)
            {
                WmiV1Slot slot;
                if (!_v1Profile.TryGet(address, out slot)) return null;
                return ReadV1SlotLocked(slot);
            }
            byte[] input = new byte[PackageSize];
            input[0] = address;
            byte[] output = CallLocked("Get_Data", input);
            if (output == null || output.Length < 2 || output[0] != 1) return null;
            return output[1];
        }

        private bool WriteEcLocked(byte address, byte value)
        {
            if (!CanWrite) return false;
            if (_v1 != null)
            {
                WmiV1Slot slot;
                if (!_v1Profile.TryGet(address, out slot) || !slot.Writable) return false;
                if (!V1ValueAllowed(address, value)) return false;
                if (slot.WriteMask != 0 && slot.WriteMask != 0xFF)
                {
                    // Only the feature's own bit may change: the rest of the byte must stay what the EC has now.
                    byte? cur = slot.IsDirect ? ReadDirectBitsLocked(slot) : ReadV1SlotLocked(slot);
                    if (!cur.HasValue || ((cur.Value ^ value) & ~slot.WriteMask & 0xFF) != 0) return false;
                }
                if (slot.IsDirect)
                {
                    if (_ecDirect == null || !_ecDirect.Write((byte)slot.DirectAddress, value)) return false;
                    _directCache[slot.DirectAddress] = value;
                    _directCacheAt[slot.DirectAddress] = DirectClock.ElapsedMilliseconds;
                    return true;
                }
                if (_v1.Broken && !TryReconnectLocked()) return false;
                return _v1.Write(slot.Block, slot.Index, value);
            }
            byte[] input = new byte[PackageSize];
            input[0] = address;
            input[1] = value;
            byte[] output = CallLocked("Set_Data", input);
            return output != null && output.Length >= 1 && output[0] == 1;
        }

        private byte? ReadV1SlotLocked(WmiV1Slot slot)
        {
            if (slot.IsDirect) return ReadDirectLocked(slot.DirectAddress, false, false);
            if (_v1.Broken && !TryReconnectLocked()) return null;
            return _v1.Read(slot.Block, slot.Index);
        }

        /// <summary>Data-block channel: only values the layout uses for mode / fan mode, fan speeds up to the profile's cap.</summary>
        private bool V1ValueAllowed(byte address, byte value)
        {
            // 0x80 + % (50..100 from SetChargeLimit; 0x80 alone = never set, left as is). Bit-mask slots are checked by the caller.
            if (address == RegChargeLimit) return value >= 0x80 + 50 && value <= 0x80 + 100;
            if (address == RegCoolerBoost || address == RegFnWinSwap || address == RegWebcam || address == RegMicMuteLed) return true;
            if (address == RegShiftMode) return Layout != null && Array.IndexOf(Layout.ShiftModes, value) >= 0;
            if (address == RegFanMode) return value == (byte)FanMode.Auto || value == (byte)FanMode.Silent || value == (byte)FanMode.Advanced;
            bool cpuSpeed = address >= RegCpuFanSpeedsBase && address < RegCpuFanSpeedsBase + 7;
            bool gpuSpeed = address >= RegGpuFanSpeedsBase && address < RegGpuFanSpeedsBase + 7;
            if (cpuSpeed || gpuSpeed) return value <= _v1Profile.MaxFanSpeedPct;
            return false;
        }

        public bool WriteEcBits(byte address, byte mask, byte value, bool force)
        {
            if (!CanWrite) return false;
            return RunBatchLocked(delegate
            {
                WmiV1Slot bitSlot = default(WmiV1Slot);
                bool directBits = _v1 != null && _v1Profile.TryGet(address, out bitSlot) && bitSlot.IsDirect
                    && bitSlot.WriteMask != 0 && bitSlot.WriteMask != 0xFF;
                byte? current = directBits ? ReadDirectBitsLocked(bitSlot) : ReadEcFreshLocked(address);
                if (!current.HasValue) return false;

                byte next = (byte)((current.Value & ~mask) | (value & mask));
                if (next == current.Value && !force) return true;

                return WriteEcLocked(address, next);
            });
        }

        private T RunBatchLocked<T>(Func<T> action, T failDefault = default(T))
        {
            lock (ProcessGate)
            {
                if (_disposed) return failDefault;
                bool owned = false;
                try
                {
                    try { owned = _machineGate.WaitOne(2000); }
                    catch (AbandonedMutexException) { owned = true; }
                    if (!owned) return failDefault;

                    return action();
                }
                catch
                {
                    return failDefault;
                }
                finally
                {
                    if (owned)
                    {
                        try { _machineGate.ReleaseMutex(); } catch { }
                    }
                }
            }
        }

        private static int DecodeRpm(byte? hi, byte? lo)
        {
            if (!hi.HasValue || !lo.HasValue) return 0;
            int raw = (hi.Value << 8) | lo.Value;
            if (raw <= 10 || raw >= 0xFFFF) return 0;
            return 478000 / raw;
        }

        public bool TryReadFanLiveState(out int cpuRpm, out int gpuRpm, out int liveDutyPct, out FanMode fanMode, out bool coolerBoost)
        {
            int c = 0, g = 0, duty = -1;
            FanMode mode = FanMode.Unknown;
            bool cb = false;
            bool ok = RunBatchLocked(delegate
            {
                byte? cHi = ReadEcLocked(RegFan1RpmHi);
                byte? cLo = ReadEcLocked(RegFan1RpmLo);
                byte? gHi = ReadEcLocked(RegFan2RpmHi);
                byte? gLo = ReadEcLocked(RegFan2RpmLo);
                if (!cHi.HasValue || !cLo.HasValue || !gHi.HasValue || !gLo.HasValue) return false;
                c = DecodeRpm(cHi, cLo);
                g = DecodeRpm(gHi, gLo);

                byte? d = ReadEcLocked(RegCpuFanLiveDuty);
                if (d.HasValue)
                    duty = Math.Max(0, Math.Min(MaxFanSpeedPct, (int)d.Value));

                byte? fm = ReadEcLocked(RegFanMode);
                if (fm.HasValue)
                {
                    switch (fm.Value)
                    {
                        case 0x0D: mode = FanMode.Auto; break;
                        case 0x1D: mode = FanMode.Silent; break;
                        case 0x8D: mode = FanMode.Advanced; break;
                        default: mode = FanMode.Unknown; break;
                    }
                }

                byte? cbReg = ReadEcLocked(RegCoolerBoost);
                cb = cbReg.HasValue && ((cbReg.Value & 0x80) != 0);
                return true;
            }, false);

            cpuRpm = c;
            gpuRpm = g;
            liveDutyPct = duty;
            fanMode = mode;
            coolerBoost = cb;
            return ok;
        }

        public bool TryReadFanRpms(out int cpuRpm, out int gpuRpm)
        {
            int duty;
            FanMode mode;
            bool cb;
            return TryReadFanLiveState(out cpuRpm, out gpuRpm, out duty, out mode, out cb);
        }

        public ExtraSwitchState ReadExtraSwitches()
        {
            return RunBatchLocked(delegate
            {
                // A switch this laptop can't reach (older WMI channel, e.g. Fn/Win without PawnIO) reads as off.
                bool hasCam = HasWebcamSwitch, hasSwap = HasFnWinSwap;
                byte? cam = hasCam ? ReadEcLocked(RegWebcam) : (byte?)0;
                byte? swap = hasSwap ? ReadEcLocked(RegFnWinSwap) : (byte?)0;
                if (!cam.HasValue || !swap.HasValue || (!hasCam && !hasSwap))
                    return new ExtraSwitchState { Ok = false };
                return new ExtraSwitchState
                {
                    Ok = true,
                    WebcamEnabled = (cam.Value & 0x02) != 0,
                    FnWinSwapped = (swap.Value & 0x10) != 0
                };
            }, new ExtraSwitchState { Ok = false });
        }

        public EcSnapshot ReadSnapshot(UiCategorySettings filter = null)
        {
            bool readTelemetry = filter == null || filter.ShowLiveTelemetry;
            bool readPerf = filter == null || filter.ShowPerformanceModes;
            bool readFans = filter == null || filter.ShowFansCooling || filter.ShowCustomFanCurves;
            bool readBattery = filter == null || filter.ShowBatteryLimit;
            bool readExtra = filter == null;

            var snap = new EcSnapshot();
            if (readTelemetry || readPerf || readFans || readBattery || readExtra)
            {
                RunBatchLocked(delegate
                {
                    if (readTelemetry)
                    {
                        snap.CpuTempC = ReadEcLocked(RegCpuTemp) ?? 0;
                        snap.GpuTempC = ReadEcLocked(RegGpuTemp) ?? 0;
                        snap.CpuFanRpm = DecodeRpm(ReadEcLocked(RegFan1RpmHi), ReadEcLocked(RegFan1RpmLo));
                        snap.GpuFanRpm = DecodeRpm(ReadEcLocked(RegFan2RpmHi), ReadEcLocked(RegFan2RpmLo));
                    }

                    if (readExtra)
                    {
                        byte? cap = ReadEcLocked(RegCapabilities);
                        snap.GpuSwitchSupportedByEc = cap.HasValue && ((cap.Value & 0x40) != 0);
                    }

                    if (readBattery)
                    {
                        byte? chg = ReadEcLocked(RegChargeLimit);
                        snap.ChargeLimitPct = (chg.HasValue && chg.Value >= 0x8A && chg.Value <= 0xE4) ? (chg.Value - 0x80)
                            : (chg.HasValue && chg.Value == 0x80) ? 100 // never set: the laptop charges to full
                            : -1;
                    }

                    if (readPerf)
                    {
                        byte? sh = ReadEcLocked(RegShiftMode);
                        if (sh.HasValue)
                        {
                            switch (sh.Value)
                            {
                                case 0xC2: snap.ShiftMode = ShiftMode.Eco; break;
                                case 0xC1: snap.ShiftMode = ShiftMode.Balanced; break;
                                case 0xC0: snap.ShiftMode = ShiftMode.Sport; break;
                                case 0xC4: snap.ShiftMode = ShiftMode.Extreme; break;
                                default: snap.ShiftMode = ShiftMode.Unknown; break;
                            }
                        }
                    }

                    if (readFans)
                    {
                        byte? fm = ReadEcLocked(RegFanMode);
                        if (fm.HasValue)
                        {
                            switch (fm.Value)
                            {
                                case 0x0D: snap.FanMode = FanMode.Auto; break;
                                case 0x1D: snap.FanMode = FanMode.Silent; break;
                                case 0x8D: snap.FanMode = FanMode.Advanced; break;
                                default: snap.FanMode = FanMode.Unknown; break;
                            }
                        }

                        byte? cb = ReadEcLocked(RegCoolerBoost);
                        snap.CoolerBoost = cb.HasValue && ((cb.Value & 0x80) != 0);
                    }

                    if (readExtra)
                    {
                        byte? cam = ReadEcLocked(RegWebcam);
                        snap.WebcamEnabled = cam.HasValue && ((cam.Value & 0x02) != 0);

                        byte? swap = ReadEcLocked(RegFnWinSwap);
                        snap.FnWinSwapped = swap.HasValue && ((swap.Value & 0x10) != 0);
                    }
                    return true;
                }, false);
            }

            if (readTelemetry)
            {
                var ps = System.Windows.Forms.SystemInformation.PowerStatus;
                snap.BatteryPercent = (int)Math.Round(ps.BatteryLifePercent * 100.0);
                snap.AcOnline = ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
                snap.BatteryWatts = QueryBatteryWatts();
                snap.BatteryHealthPct = _cachedBatteryHealthPct;
            }
            return snap;
        }

        /// <summary>
        /// Reads all 26 EC fan curve registers atomically. Fails cleanly (returns false)
        /// if any register read fails rather than substituting invented values.
        /// </summary>
        public bool TryReadFanTables(out FanTables tables)
        {
            var result = new FanTables();
            bool ok = RunBatchLocked(delegate
            {
                for (int i = 0; i < 6; i++)
                {
                    byte? ct = ReadEcLocked((byte)(RegCpuFanTempsBase + i));
                    byte? gt = ReadEcLocked((byte)(RegGpuFanTempsBase + i));
                    if (!ct.HasValue || !gt.HasValue) return false;
                    result.CpuTemps[i] = ct.Value;
                    result.GpuTemps[i] = gt.Value;
                }
                for (int i = 0; i < 7; i++)
                {
                    byte? cs = ReadEcLocked((byte)(RegCpuFanSpeedsBase + i));
                    byte? gs = ReadEcLocked((byte)(RegGpuFanSpeedsBase + i));
                    if (!cs.HasValue || !gs.HasValue) return false;
                    result.CpuSpeeds[i] = cs.Value;
                    result.GpuSpeeds[i] = gs.Value;
                }
                return true;
            }, false);

            tables = ok ? result : null;
            return ok;
        }

        /// <summary>
        /// Holds both ProcessGate and the cross-process EC mutex across the entire snapshot,
        /// 14-point curve write, mode switch, verification, and rollback sequence.
        /// </summary>
        public FanApplyResult ApplyCustomFanSpeeds(int[] cpuSpeeds, int[] gpuSpeeds)
        {
            if (!CanWrite)
                return new FanApplyResult { Ok = false, Message = L.T("EC writes are locked.") };
            if (cpuSpeeds == null || gpuSpeeds == null || cpuSpeeds.Length != 7 || gpuSpeeds.Length != 7)
                return new FanApplyResult { Ok = false, Message = L.T("Invalid 7-point fan curve array.") };

            int[] cpu = CapFanSpeeds(SanitizeFanSpeeds(cpuSpeeds));
            int[] gpu = CapFanSpeeds(SanitizeFanSpeeds(gpuSpeeds));

            return RunBatchLocked(delegate
            {
                CaptureStockAutoCurvesIfValidLocked();
                byte[] origCpu = new byte[7];
                byte[] origGpu = new byte[7];
                for (int i = 0; i < 7; i++)
                {
                    byte? c = ReadEcLocked((byte)(RegCpuFanSpeedsBase + i));
                    byte? g = ReadEcLocked((byte)(RegGpuFanSpeedsBase + i));
                    if (!c.HasValue || !g.HasValue)
                    {
                        return new FanApplyResult
                        {
                            Ok = false,
                            Message = L.T("Could not snapshot existing EC fan table; aborted without writing.")
                        };
                    }
                    origCpu[i] = c.Value;
                    origGpu[i] = g.Value;
                }

                byte? origMode = ReadEcLocked(RegFanMode);
                byte? origCb = ReadEcFreshLocked(RegCoolerBoost);
                // No Cooler Boost register on this channel (WMI data blocks): nothing to clear or restore.
                bool cbMissing = !origCb.HasValue && !HasCoolerBoost;
                if (!origMode.HasValue || (!origCb.HasValue && !cbMissing))
                {
                    return new FanApplyResult
                    {
                        Ok = false,
                        Message = L.T("Could not snapshot existing EC fan mode; aborted without writing.")
                    };
                }

                bool ok = true;
                for (int i = 0; i < 7; i++)
                {
                    if (!WriteEcLocked((byte)(RegCpuFanSpeedsBase + i), (byte)cpu[i]) ||
                        !WriteEcLocked((byte)(RegGpuFanSpeedsBase + i), (byte)gpu[i]))
                    {
                        ok = false;
                        break;
                    }
                }

                if (ok && origCb.HasValue && (origCb.Value & 0x80) != 0)
                {
                    ok = WriteEcLocked(RegCoolerBoost, (byte)(origCb.Value & ~0x80));
                }

                if (ok)
                {
                    ok = WriteEcLocked(RegFanMode, (byte)FanMode.Advanced);
                }

                if (ok)
                {
                    byte? verifyMode = ReadEcLocked(RegFanMode);
                    ok = verifyMode.HasValue && verifyMode.Value == (byte)FanMode.Advanced;
                }

                if (!ok)
                {
                    bool rollbackOk = true;
                    for (int i = 0; i < 7; i++)
                    {
                        if (!WriteEcLocked((byte)(RegCpuFanSpeedsBase + i), origCpu[i])) rollbackOk = false;
                        if (!WriteEcLocked((byte)(RegGpuFanSpeedsBase + i), origGpu[i])) rollbackOk = false;
                    }
                    if (origCb.HasValue && !WriteEcLocked(RegCoolerBoost, origCb.Value)) rollbackOk = false;
                    if (!WriteEcLocked(RegFanMode, origMode.Value)) rollbackOk = false;

                    return new FanApplyResult
                    {
                        Ok = false,
                        Message = rollbackOk
                            ? L.T("Failed to apply custom fan curve; original curve & fan mode verified restored.")
                            : L.T("Failed to apply custom fan curve and rollback was incomplete — click 'Switch Back to Auto'.")
                    };
                }

                return new FanApplyResult
                {
                    Ok = true,
                    AppliedCpuSpeeds = cpu,
                    AppliedGpuSpeeds = gpu,
                    Message = L.T("Custom CPU & GPU fan curves applied.")
                };
            }, new FanApplyResult { Ok = false, Message = L.T("Timed out acquiring EC hardware lock.") });
        }

        /// <summary>
        /// Writes only the 14 (sanitized) fan speed slots; Cooler Boost and the fan mode are left alone.
        /// Writes nothing unless the EC is in Advanced mode, so Auto/Silent tables are never replaced by a custom curve.
        /// </summary>
        public bool WriteCustomFanTables(int[] cpuSpeeds, int[] gpuSpeeds) { return WriteCustomFanTables(cpuSpeeds, gpuSpeeds, null); }

        /// <summary>As above; stillWanted (optional) is asked inside the EC lock, right before writing.</summary>
        public bool WriteCustomFanTables(int[] cpuSpeeds, int[] gpuSpeeds, Func<bool> stillWanted)
        {
            if (!CanWrite || cpuSpeeds == null || gpuSpeeds == null || cpuSpeeds.Length != 7 || gpuSpeeds.Length != 7) return false;
            int[] cpu = CapFanSpeeds(SanitizeFanSpeeds(cpuSpeeds));
            int[] gpu = CapFanSpeeds(SanitizeFanSpeeds(gpuSpeeds));
            return RunBatchLocked(delegate
            {
                if (stillWanted != null && !stillWanted()) return false;
                byte? mode = ReadEcLocked(RegFanMode);
                if (!mode.HasValue || mode.Value != (byte)FanMode.Advanced) return false;
                for (int i = 0; i < 7; i++)
                {
                    if (!WriteEcLocked((byte)(RegCpuFanSpeedsBase + i), (byte)cpu[i]) ||
                        !WriteEcLocked((byte)(RegGpuFanSpeedsBase + i), (byte)gpu[i])) return false;
                }
                return true;
            }, false);
        }

        /// <summary>The 7 speeds WriteCustomFanTables / ApplyCustomFanSpeeds really write for these.</summary>
        public int[] FanSpeedsAsWritten(int[] speeds) { return CapFanSpeeds(SanitizeFanSpeeds(speeds)); }

        /// <summary>Clamps to this EC's cap (100 % on the data-block channel, whose scale above that is unknown).</summary>
        private int[] CapFanSpeeds(int[] speeds)
        {
            int cap = FanSpeedCapPct;
            for (int i = 0; i < speeds.Length; i++) if (speeds[i] > cap) speeds[i] = cap;
            return speeds;
        }

        public static int[] SanitizeFanSpeeds(int[] raw)
        {
            int[] res = new int[7];
            int prev = 0;
            for (int i = 0; i < 7; i++)
            {
                int floor = Math.Max(prev, MinSafeFanFloor[i]);
                int v = Math.Max(floor, Math.Min(MaxFanSpeedPct, raw[i]));
                res[i] = v;
                prev = v;
            }
            return res;
        }

        public bool SetChargeLimit(int percent)
        {
            if (!CanWrite) return false;
            if (percent < 50) percent = 50;
            if (percent > 100) percent = 100;
            byte val = (byte)(0x80 + percent);
            return RunBatchLocked(delegate
            {
                if (!WriteEcLocked(RegChargeLimit, val)) return false;
                byte? verify = ReadEcLocked(RegChargeLimit);
                return verify.HasValue && verify.Value == val;
            }, false);
        }

        public bool SetShiftMode(ShiftMode mode)
        {
            if (mode == ShiftMode.Unknown || !CanWrite) return false;
            byte target = (byte)mode;
            return RunBatchLocked(delegate
            {
                if (!WriteEcLocked(RegShiftMode, target)) return false;
                byte? verify = ReadEcLocked(RegShiftMode);
                if (verify.HasValue && verify.Value == target) return true;
                Thread.Sleep(25);
                verify = ReadEcLocked(RegShiftMode);
                return verify.HasValue && verify.Value == target;
            }, false);
        }

        /// <summary>UTC ticks until which the mode watcher ignores what it reads (CyclePerformanceMode is running).</summary>
        public static long ModeCycleQuietUntil;

        /// <summary>
        /// Switches to another performance mode for 1 s and back. The firmware sends its own CPU power limits again on a
        /// mode change, which undoes a power limit M-Helper set (Vector A18 HX A9WHG: 20 W back to stock after a
        /// Balanced round trip; writing the same mode again does nothing). The mode watcher is told to look away meanwhile,
        /// so the round trip doesn't swap the per-mode settings. Blocks ~1.2 s.
        /// </summary>
        private int _cycling;   // 1 while a round trip runs (two at once would leave the wrong mode behind)

        public bool CyclePerformanceMode()
        {
            if (!CanWrite) return false;
            if (Interlocked.CompareExchange(ref _cycling, 1, 0) != 0) return false;
            try { return CycleOnce(); }
            finally { Interlocked.Exchange(ref _cycling, 0); }
        }

        private bool CycleOnce()
        {
            byte? raw = ReadEc(RegShiftMode);
            if (!raw.HasValue) return false;
            ShiftMode now = (ShiftMode)raw.Value;
            if (now != ShiftMode.Eco && now != ShiftMode.Balanced && now != ShiftMode.Sport && now != ShiftMode.Extreme) return false;
            // Another mode this EC accepts (some have no Extreme / Sport).
            ShiftMode away = ShiftMode.Unknown;
            foreach (ShiftMode cand in new[] { ShiftMode.Balanced, ShiftMode.Extreme, ShiftMode.Sport, ShiftMode.Eco })
                if (cand != now && SupportsShiftMode(cand)) { away = cand; break; }
            if (away == ShiftMode.Unknown) return false;
            Interlocked.Exchange(ref ModeCycleQuietUntil, DateTime.UtcNow.AddSeconds(10).Ticks);
            try
            {
                if (!SetShiftMode(away)) { SetShiftMode(now); return false; }
                Thread.Sleep(1000);
                bool back = SetShiftMode(now);
                if (!back) { Thread.Sleep(200); back = SetShiftMode(now); }
                return back;
            }
            finally
            {
                // a read queued during the round trip can still arrive: keep the watcher quiet one poll longer
                Interlocked.Exchange(ref ModeCycleQuietUntil, DateTime.UtcNow.AddSeconds(4).Ticks);
            }
        }

        /// <summary>
        /// Clears Cooler Boost, writes the speed tables, then switches to Auto/Silent. Tables: cpuSpeeds/gpuSpeeds if given
        /// (read from this EC earlier, written as-is), else this laptop's own Auto tables (captured now or saved on an
        /// earlier start, see AppSettings.SyncStockFanTable), else the built-in A18 defaults. That last case is only a
        /// laptop that has never started M-Helper in Auto; skipping the write would leave the custom table live under Auto.
        /// </summary>
        public bool RestoreAutoFanMode(FanMode targetMode = FanMode.Auto, int[] cpuSpeeds = null, int[] gpuSpeeds = null)
        {
            if (!CanWrite) return false;
            if (targetMode != FanMode.Auto && targetMode != FanMode.Silent) return false;
            bool given = cpuSpeeds != null && gpuSpeeds != null;
            if (given && (cpuSpeeds.Length != 7 || gpuSpeeds.Length != 7)) return false;

            return RunBatchLocked(delegate
            {
                byte? cb = ReadEcFreshLocked(RegCoolerBoost);
                if (cb.HasValue && (cb.Value & 0x80) != 0)
                {
                    if (!WriteEcLocked(RegCoolerBoost, (byte)(cb.Value & ~0x80))) return false;
                }

                for (int i = 0; i < 7; i++)
                {
                    int cap = FanSpeedCapPct;
                    byte cpuVal = given ? (byte)Math.Max(0, Math.Min(cap, cpuSpeeds[i])) : _stockAutoCpu != null ? _stockAutoCpu[i] : (byte)DefaultAutoCpuSpeeds[i];
                    byte gpuVal = given ? (byte)Math.Max(0, Math.Min(cap, gpuSpeeds[i])) : _stockAutoGpu != null ? _stockAutoGpu[i] : (byte)DefaultAutoGpuSpeeds[i];
                    if (!WriteEcLocked((byte)(RegCpuFanSpeedsBase + i), cpuVal) ||
                        !WriteEcLocked((byte)(RegGpuFanSpeedsBase + i), gpuVal))
                    {
                        return false;
                    }
                }

                byte target = (byte)targetMode;
                if (!WriteEcLocked(RegFanMode, target)) return false;
                byte? verify = ReadEcLocked(RegFanMode);
                if (verify.HasValue && verify.Value == target) return true;
                Thread.Sleep(25);
                verify = ReadEcLocked(RegFanMode);
                return verify.HasValue && verify.Value == target;
            }, false);
        }

        public bool SetFanMode(FanMode mode)
        {
            if (mode == FanMode.Unknown || !CanWrite) return false;
            byte target = (byte)mode;
            return RunBatchLocked(delegate
            {
                if (!WriteEcLocked(RegFanMode, target)) return false;
                byte? verify = ReadEcLocked(RegFanMode);
                if (verify.HasValue && verify.Value == target) return true;
                Thread.Sleep(25);
                verify = ReadEcLocked(RegFanMode);
                return verify.HasValue && verify.Value == target;
            }, false);
        }

        public bool SetCoolerBoost(bool enabled)
        {
            // No Cooler Boost register on this EC channel: "off" is already true, "on" can't be done.
            if (!HasCoolerBoost) return CanWrite && !enabled;
            return WriteEcBits(RegCoolerBoost, 0x80, enabled ? (byte)0x80 : (byte)0x00, false);
        }

        public bool SetSpeakerMuteLed(bool on)
        {
            return HasSpeakerMuteLed && WriteEcBits(RegSpeakerMuteLed, 0x02, on ? (byte)0x02 : (byte)0x00, false);
        }

        public bool SetMicMuteLed(bool on)
        {
            byte m = MicLedMask;
            return WriteEcBits(RegMicMuteLed, m, on ? m : (byte)0x00, false);
        }

        public bool SetWebcamEnabled(bool enabled)
        {
            return WriteEcBits(RegWebcam, 0x02, enabled ? (byte)0x02 : (byte)0x00, false);
        }

        public bool SetFnWinSwap(bool swapped)
        {
            return WriteEcBits(RegFnWinSwap, 0x10, swapped ? (byte)0x10 : (byte)0x00, false);
        }

        /// <summary>
        /// msi-ec lists a single-colour keyboard backlight at 0xD3 (0x80 + level 0..3) for this EC firmware, and M-Helper can
        /// write over MSI_ACPI. The byte itself is checked separately (ReadKbdBacklightLevel): RGB laptops share these layouts.
        /// </summary>
        public bool HasKbdBacklightRegister
        {
            get
            {
                return _v1 == null && CanWrite && Layout != null && Layout.KbdBacklight == RegKbdBacklight
                    && Layout.KbdBacklightBase == 0x80 && Layout.KbdBacklightMax == KbdBacklightMaxLevel;
            }
        }

        /// <summary>Backlight level 0..3 read now, or null when the byte isn't 0x80..0x83 (not a backlight byte here) or unreadable.</summary>
        public int? ReadKbdBacklightLevel()
        {
            if (!HasKbdBacklightRegister) return null;
            byte? v = ReadEc(RegKbdBacklight);
            return KbdBacklightLevelOf(v);
        }

        private static int? KbdBacklightLevelOf(byte? v)
        {
            if (!v.HasValue || (v.Value & 0xFC) != 0x80) return null;
            return v.Value & 0x03;
        }

        /// <summary>Writes 0x80 | level to 0xD3, only while the byte already holds 0x80..0x83, and reads it back.</summary>
        public bool SetKbdBacklightLevel(int level)
        {
            if (!HasKbdBacklightRegister || level < 0 || level > KbdBacklightMaxLevel) return false;
            byte target = (byte)(0x80 | level);
            return RunBatchLocked(delegate
            {
                if (!KbdBacklightLevelOf(ReadEcLocked(RegKbdBacklight)).HasValue) return false;
                if (!WriteEcLocked(RegKbdBacklight, target)) return false;
                byte? verify = ReadEcLocked(RegKbdBacklight);
                if (verify.HasValue && verify.Value == target) return true;
                Thread.Sleep(25);
                verify = ReadEcLocked(RegKbdBacklight);
                return verify.HasValue && verify.Value == target;
            }, false);
        }

        private static double QueryBatteryWatts()
        {
            try
            {
                double netWatts = 0.0;
                using (var s = new ManagementObjectSearcher(@"\\.\root\WMI", "SELECT Active, ChargeRate, DischargeRate FROM BatteryStatus"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementBaseObject obj in col)
                    {
                        using (obj)
                        {
                            if (obj["Active"] is bool && !(bool)obj["Active"]) continue;
                            long chg = obj["ChargeRate"] != null ? Convert.ToInt64(obj["ChargeRate"]) : 0L;
                            long dis = obj["DischargeRate"] != null ? Convert.ToInt64(obj["DischargeRate"]) : 0L;
                            if (chg > 0 && chg < 500000) netWatts += chg / 1000.0;
                            else if (dis > 0 && dis < 500000) netWatts -= dis / 1000.0;
                        }
                    }
                }
                return netWatts;
            }
            catch
            {
                return 0.0;
            }
        }

        private double QueryBatteryHealthPct()
        {
            try
            {
                double fullMwh = 0;
                using (var s = new ManagementObjectSearcher(@"\\.\root\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementBaseObject obj in col)
                    {
                        using (obj)
                        {
                            if (fullMwh <= 0 && obj["FullChargedCapacity"] != null)
                            {
                                fullMwh = Convert.ToDouble(obj["FullChargedCapacity"]);
                            }
                        }
                    }
                }
                if (fullMwh <= 0) return 0;

                double designMwh = 0;
                byte[] input = new byte[PackageSize];
                input[0] = 1;
                byte[] mb1 = Call("Get_MasterBattery", input);
                if (mb1 != null && mb1.Length >= 5 && mb1[0] == 1)
                {
                    ushort mah = BitConverter.ToUInt16(mb1, 1);
                    ushort mv = BitConverter.ToUInt16(mb1, 3);
                    if (mah > 0 && mv > 0) designMwh = (mah * (double)mv) / 1000.0;
                }
                if (designMwh <= 0) return 0;
                double pct = (fullMwh / designMwh) * 100.0;
                return Math.Min(100.0, Math.Round(pct, 1));
            }
            catch
            {
                return 0;
            }
        }

        private byte[] Call(string method, byte[] input)
        {
            return RunBatchLocked(() => CallLocked(method, input), null);
        }

        private byte[] CallLocked(string method, byte[] input)
        {
            if (_v1 != null) return null;   // no MSI_ACPI methods on the data-block channel
            if (_broken && !TryReconnectLocked())
                return null;

            try
            {
                if (input == null)
                {
                    using (var plain = _instance.InvokeMethod(method, null, null))
                        return Extract(plain);
                }

                using (var inParams = _instance.GetMethodParameters(method))
                using (var pkg = _packageClass.CreateInstance())
                {
                    pkg["Bytes"] = input;
                    inParams["Data"] = pkg;
                    using (var result = _instance.InvokeMethod(method, inParams, null))
                        return Extract(result);
                }
            }
            catch (COMException)
            {
                _broken = true;
                return null;
            }
            catch (ManagementException)
            {
                _broken = true;
                return null;
            }
            catch
            {
                return null;
            }
        }

        private bool TryReconnectLocked()
        {
            if (DateTime.UtcNow < _nextReconnectUtc) return false;
            _nextReconnectUtc = DateTime.UtcNow + ReconnectBackoff;

            if (_v1 != null) return _v1.Reconnect();

            WmiSchema.EnsureRegisteredUnlocked();
            ManagementScope scope;
            ManagementObject inst;
            ManagementClass pkgClass;
            string err;
            if (!TryBind(_acpiClassName, _pkgClassName, out scope, out inst, out pkgClass, out err))
                return false;

            if (_instance != null) _instance.Dispose();
            if (_packageClass != null) _packageClass.Dispose();
            _scope = scope;
            _instance = inst;
            _packageClass = pkgClass;
            _broken = false;
            return true;
        }

        private static byte[] Extract(ManagementBaseObject result)
        {
            if (result == null) return null;
            var data = result["Data"] as ManagementBaseObject;
            if (data == null) return null;
            using (data)
            {
                return data["Bytes"] as byte[];
            }
        }

        public void Dispose()
        {
            lock (ProcessGate)
            {
                if (_disposed) return;
                _disposed = true;
                if (_instance != null) _instance.Dispose();
                if (_packageClass != null) _packageClass.Dispose();
                if (_v1 != null) _v1.Dispose();
                if (_ecDirect != null) _ecDirect.Dispose();
                _machineGate.Dispose();
            }
        }
    }
}
