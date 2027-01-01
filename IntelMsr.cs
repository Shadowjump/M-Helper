using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using MHelper;

namespace MHelper.Hardware
{
    /// <summary>
    /// What the CPU's limits were before M-Helper changed them, so an unticked one can go back without a restart. Per limit:
    /// Stock = the last value found that was not ours (the firmware's), Ours = the value we wrote. A register that no longer
    /// holds Ours was changed by someone else since (restart, sleep, the laptop's power mode, another app): its value is then
    /// the new Stock. Kept in the settings, because the limits outlive M-Helper itself.
    /// </summary>
    internal sealed class IntelBaseline
    {
        public const int Pl1 = 0, Pl2 = 1, Temp = 2, UvCore = 3, UvCache = 4;
        private const int Count = 5;
        private readonly long?[] _stock = new long?[Count], _ours = new long?[Count];

        // Power limit fields are 24 bits (watts, enable, clamp, time window); watts + enable say whether it is still ours.
        private static long Id(int item, long value) { return item <= Pl2 ? value & 0xFFFF : value; }

        public bool HasOurs(int item) { return _ours[item].HasValue; }
        public bool KnowsStock(int item) { return _stock[item].HasValue; }
        public bool AnyOurs { get { for (int i = 0; i < Count; i++) if (_ours[i].HasValue) return true; return false; } }

        /// <summary>The limit is still the one M-Helper wrote, and the value to go back to is known.</summary>
        public bool CanRestore(int item, long current, out long stock)
        {
            stock = _stock[item] ?? 0;
            return _ours[item].HasValue && _stock[item].HasValue && _ours[item].Value == Id(item, current);
        }

        /// <summary>Right before a write.</summary>
        public void BeforeWrite(int item, long current, long next)
        {
            if (_ours[item].HasValue && _ours[item].Value == Id(item, current)) return;   // still ours: Stock stays
            // Nothing known yet and it already holds this value: most likely our own from before the last update.
            // (An undervolt still goes back to 0: that is always safe.)
            if (!_ours[item].HasValue && !_stock[item].HasValue && Id(item, current) == Id(item, next))
            {
                if (item >= UvCore) _stock[item] = 0;
                return;
            }
            _stock[item] = current;
        }

        public void Wrote(int item, long value)
        {
            // Without a value to go back to, or when it is that value, there is nothing to undo later.
            _ours[item] = !_stock[item].HasValue || Id(item, _stock[item].Value) == Id(item, value) ? (long?)null : Id(item, value);
        }

        /// <summary>Back to Stock, or already replaced by someone else.</summary>
        public void Forget(int item) { _ours[item] = null; }

        public override string ToString()
        {
            var parts = new string[Count];
            for (int i = 0; i < Count; i++)
                parts[i] = (_stock[i].HasValue ? _stock[i].Value.ToString(CultureInfo.InvariantCulture) : "") + ":" + (_ours[i].HasValue ? _ours[i].Value.ToString(CultureInfo.InvariantCulture) : "");
            return string.Join(",", parts);
        }

        public static IntelBaseline Parse(string text)
        {
            var b = new IntelBaseline();
            string[] parts = (text ?? "").Split(',');
            if (parts.Length != Count) return b;
            for (int i = 0; i < Count; i++)
            {
                string[] p = parts[i].Split(':');
                long v;
                if (p.Length != 2) return new IntelBaseline();
                if (long.TryParse(p[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v) && Sane(i, v)) b._stock[i] = v;
                if (long.TryParse(p[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v) && Sane(i, v)) b._ours[i] = v;
            }
            return b;
        }

        // The settings file can be edited by hand: never write anything else than a value such a register can hold.
        private static bool Sane(int item, long v)
        {
            if (item <= Pl2) return v >= 0 && v <= 0xFFFFFF;
            if (item == Temp) return v >= 0 && v <= 63;
            return v >= -300 && v <= 0;
        }
    }

    public sealed class IntelApplyResult
    {
        public bool Ok;
        public string Summary;
        public bool PowerLimitsChanged;
        /// <summary>A limit that is not asked for any more could not be put back (locked meanwhile, or not readable).</summary>
        public bool NotPutBack;
        /// <summary>Undervolt was requested but the CPU/BIOS refused it. Not counted as a failure when other options applied.</summary>
        public bool UndervoltBlocked;
        /// <summary>At least one MSR / OC-mailbox write may have changed the hardware (also when Ok is false: partial apply).</summary>
        public bool AnythingApplied;
        /// <summary>PL1/PL2 or the temp limit was refused by the BIOS (not a one-off read error).</summary>
        public bool PowerLimitsBlocked, TempBlocked;
        /// <summary>Some options applied and every failure was a BIOS refusal: the applied ones are safe to auto-apply.</summary>
        public bool PartlyApplied;
        /// <summary>PartlyApplied only: what applied, and what was refused with the unlock hint (both translated).</summary>
        public string AppliedText, RefusedText;
        /// <summary>PL2 in watts actually written and verified (may be higher than requested: PL2 is raised to match PL1). Null when PL2 was not written.</summary>
        public int? EffectivePl2W;

        /// <summary>HWiNFO reads PL1/PL2 "Static" only when it starts, so it keeps showing the old values (verified on an i5-1035G1).
        /// English here; translate where shown: L.T(IntelApplyResult.HwinfoHint).</summary>
        public static readonly string HwinfoHint = L.N("HWiNFO shows new PL1/PL2 values only after you restart it.");
    }

    public sealed class IntelMsrDiagnostics
    {
        public bool Ok;
        public string Error;
        public ulong Raw606;
        public ulong Raw610;
        public ulong Raw614;
        public bool Has614;
        public ulong Raw1A2;
        public double PowerUnitW;
        public double Pl1Watts;
        public bool Pl1Enabled;
        public double Pl2Watts;
        public bool Pl2Enabled;
        public bool PowerLimitLocked;
        public double ThermalSpecWatts;
        public int TjMaxC;
        public int TccOffsetC;
        public int EffectiveTempLimitC;
        public bool TccOffsetLocked;
    }

    /// <summary>
    /// Direct Intel CPU power-limit (PL1/PL2 via MSR 0x610) and temperature-limit
    /// (TCC Activation Offset via MSR 0x1A2) tuning via the WHQL-signed PawnIO driver
    /// + signed IntelMSR.bin module (HVCI / VBS compatible — zero WinRing0).
    /// Always checks BIOS lock bits and reads back registers after writes so locked
    /// firmware states produce clear, actionable guidance instead of silent failures.
    /// </summary>
    public sealed class IntelMsrController : IDisposable
    {
        private const string DevicePathNew = @"\\?\GLOBALROOT\Device\PawnIO";
        private const string DevicePathOld = @"\\.\PawnIO";
        private const uint ShareReadWrite = 0x00000003;
        private const uint GenericReadWrite = 0xC0000000;
        private const uint OpenExisting = 3;

        private const uint DeviceType = 41394u << 16;
        private const uint IoctlLoadBinary = DeviceType | (0x821u << 2);
        private const uint IoctlExecuteFn = DeviceType | (0x841u << 2);
        private const int FunctionNameBytes = 32;

        // Pinned upstream PawnIO.Modules v0.2.12 IntelMSR.bin exact size & SHA-256
        public const int ExpectedModuleSizeBytes = 5452;
        public const string ExpectedModuleSha256 = "30A5A302283DE1E080DFEE99E686ECA91D7E53E911095CB91A320FB961F1CE12";

        // Safe UI + CLI bounds
        public const int MinPl1W = 15;
        public const int MaxPl1W = 175;
        public const int MinPl2W = 15;
        public const int MaxPl2W = 200;
        public const int MinTempC = 65;
        public const int MaxTempC = 105; // also capped at the CPU's own TjMax (MSR 0x1A2) when applied
        public const int MinUvMv = -125;  // CPU core + cache voltage offset (OC mailbox, MSR 0x150)
        public const int MaxUvMv = 0;

        // OC mailbox (MSR 0x150, write-whitelisted in IntelMSR.p 0.2.12). Planes: 0 = CPU core, 2 = cache (ring).
        // Core and cache share one voltage rail on modern Intel CPUs, so both get the same offset.
        private const uint MsrOcMailbox = 0x00000150;
        private const int PlaneCore = 0;
        private const int PlaneCache = 2;
        private static readonly string UvLockedHint = L.N("Undervolting is blocked on this laptop (Intel Undervolt Protection in the BIOS, or not supported by this CPU).");
        // Other undervolt tools use the same OC mailbox; while one runs, our write/read-back can be overwritten.
        private static readonly string UvOtherToolHint = L.N("Undervolt not applied: {0} is running and uses the same CPU setting. Exit it completely (in ThrottleStop also choose \"Do not save voltages\"), restart Windows, then try again.");
        private static readonly string[] OtherUndervoltTools = { "ThrottleStop", "XtuUiLauncher", "PerfTune" };

        /// <summary>Name of a running tool that also writes the OC mailbox, or null.</summary>
        private static string FindOtherUndervoltTool()
        {
            foreach (string name in OtherUndervoltTools)
            {
                try
                {
                    Process[] list = Process.GetProcessesByName(name);
                    bool found = list.Length > 0;
                    foreach (Process p in list) p.Dispose();
                    if (found) return name == "ThrottleStop" ? "ThrottleStop" : "Intel XTU";
                }
                catch { }
            }
            return null;
        }

        // Pinned upstream PawnIO.Modules v0.2.12 IntelMCHBAR.bin (read-only MCHBAR access) exact size & SHA-256
        public const int ExpectedMchbarModuleSizeBytes = 13332;
        public const string ExpectedMchbarModuleSha256 = "3F82B832D99B4AAC37D2A20FDB7C9BAA2A3BC0488612C9019C9484EB0E8A6EAE";
        // MMIO copy of the package power limit (PACKAGE_RAPL_LIMIT, MCHBAR + 0x59A0). The CPU obeys the
        // lower of this and MSR 0x610; laptop firmware / Intel DTT set it per power mode. HWiNFO: "Dynamic".
        private const long MchbarPkgPowerLimit = 0x59A0;

        // Intel MSR addresses (whitelisted in IntelMSR.p)
        private const uint MsrTemperatureTarget = 0x000001A2;
        private const uint MsrRaplPowerUnit = 0x00000606;
        private const uint MsrPkgPowerLimit = 0x00000610;
        private const uint MsrPkgPowerInfo = 0x00000614;

        private static readonly string BiosUnlockHint = L.N("To unlock, open MSI Advanced BIOS (Left Alt + Right Ctrl + Right Shift + F2).");

        private readonly object _sync = new object();
        private readonly bool _isIntelCpu;
        private readonly string _cpuName;
        // Why the CPU is locked: kept as raw data and worded at read time (L.English() in the report keeps it English).
        private enum GuardKind { None, NonIntel, DetectFailed, NoCpu }
        private readonly GuardKind _guardKind;
        private readonly string _guardText;
        private SafeFileHandle _device;
        private bool _disposed;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern IntPtr CreateFile(
            string lpFileName, uint dwDesiredAccess, uint dwShareMode,
            IntPtr lpSecurityAttributes, uint dwCreationDisposition,
            uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(
            SafeFileHandle hDevice, uint dwIoControlCode,
            byte[] lpInBuffer, uint nInBufferSize,
            byte[] lpOutBuffer, uint nOutBufferSize,
            out uint lpBytesReturned, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(
            IntPtr hDevice, uint dwIoControlCode,
            byte[] lpInBuffer, uint nInBufferSize,
            byte[] lpOutBuffer, uint nOutBufferSize,
            out uint lpBytesReturned, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        public IntelMsrController()
        {
            string name;
            _isIntelCpu = DetectIntelCpu(out name, out _guardKind, out _guardText);
            _cpuName = name ?? "";
        }

        public bool IsCpuSupported { get { return _isIntelCpu; } }
        public string CpuName { get { return _cpuName; } }
        public string CpuGuardReason
        {
            get
            {
                switch (_guardKind)
                {
                    case GuardKind.NonIntel: return L.F("Non-Intel processor detected ({0}); Intel MSR disabled.", _guardText);
                    case GuardKind.DetectFailed: return L.F("CPU detection failed ({0}); Intel MSR locked.", _guardText);
                    case GuardKind.NoCpu: return L.T("No CPU detected; Intel MSR locked.");
                    default: return null;
                }
            }
        }

        public static string ModulePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "IntelMSR.bin"); }
        }

        private static bool DetectIntelCpu(out string cpuName, out GuardKind reason, out string text)
        {
            cpuName = "";
            text = null;
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Manufacturer, Name FROM Win32_Processor"))
                using (ManagementObjectCollection col = searcher.Get())
                {
                    foreach (ManagementBaseObject obj in col)
                    {
                        using (obj)
                        {
                            string mfg = (obj["Manufacturer"] as string ?? "").Trim();
                            string name = (obj["Name"] as string ?? "").Trim();
                            cpuName = name;

                            if (mfg.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                reason = GuardKind.None;
                                return true;
                            }

                            reason = GuardKind.NonIntel;
                            text = name;
                            return false;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                reason = GuardKind.DetectFailed;
                text = ex.Message;
                return false;
            }

            reason = GuardKind.NoCpu;
            return false;
        }

        public static string MchbarModulePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "IntelMCHBAR.bin"); }
        }

        internal static byte[] ReadVerifiedModuleBytes(out string status)
        {
            return ReadVerifiedFile(ModulePath, ExpectedModuleSizeBytes, ExpectedModuleSha256, out status);
        }

        internal static byte[] ReadVerifiedMchbarModuleBytes(out string status)
        {
            return ReadVerifiedFile(MchbarModulePath, ExpectedMchbarModuleSizeBytes, ExpectedMchbarModuleSha256, out status);
        }

        private static byte[] ReadVerifiedFile(string modPath, int ExpectedModuleSizeBytes, string ExpectedModuleSha256, out string status)
        {
            if (!File.Exists(modPath))
            {
                status = L.T("Missing");
                return null;
            }
            if (AppSettings.IsReparsePointOrSymlink(modPath))
            {
                status = L.T("REJECTED (Symlink / Reparse Point)");
                return null;
            }
            try
            {
                using (var fs = new FileStream(modPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length != ExpectedModuleSizeBytes)
                    {
                        status = L.T("TAMPERED / SIZE MISMATCH");
                        return null;
                    }
                    byte[] bytes = new byte[ExpectedModuleSizeBytes];
                    int offset = 0;
                    while (offset < ExpectedModuleSizeBytes)
                    {
                        int n = fs.Read(bytes, offset, ExpectedModuleSizeBytes - offset);
                        if (n <= 0) break;
                        offset += n;
                    }
                    if (offset != ExpectedModuleSizeBytes || fs.ReadByte() != -1)
                    {
                        status = L.T("TAMPERED / SIZE MISMATCH");
                        return null;
                    }
                    string hex = RyzenSmuController.ComputeSha256Hex(bytes);
                    if (!string.Equals(hex, ExpectedModuleSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        status = L.T("TAMPERED / SHA-256 MISMATCH");
                        return null;
                    }
                    status = L.T("Verified (SHA-256 OK)");
                    return bytes;
                }
            }
            catch (Exception ex)
            {
                status = L.F("Unreadable ({0})", ex.Message);
                return null;
            }
        }

        public static bool VerifyModuleIntegrity(out string status)
        {
            return ReadVerifiedModuleBytes(out status) != null;
        }

        private bool IsLoaded
        {
            get { return _device != null && !_device.IsInvalid && !_device.IsClosed; }
        }

        private bool EnsureLoadedLocked(out string error)
        {
            if (IsLoaded) { error = null; return true; }
            if (!_isIntelCpu) { error = CpuGuardReason ?? L.T("Unsupported CPU."); return false; }

            string modStatus;
            byte[] moduleBytes = ReadVerifiedModuleBytes(out modStatus);
            if (moduleBytes == null)
            {
                error = L.F("IntelMSR.bin verification failed ({0}); refusing to load into kernel driver.", modStatus);
                return false;
            }

            IntPtr raw = CreateFile(DevicePathNew, GenericReadWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (raw == IntPtr.Zero || raw == new IntPtr(-1))
                raw = CreateFile(DevicePathOld, GenericReadWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);

            if (raw == IntPtr.Zero || raw == new IntPtr(-1))
            {
                error = RyzenSmuController.IsPawnIoInstalled()
                    ? L.T("PawnIO driver installed but device handle could not be opened (try rebooting).")
                    : L.T("PawnIO driver is not installed. Click 'Install PawnIO' first.");
                return false;
            }

            uint returned;
            if (!DeviceIoControl(raw, IoctlLoadBinary, moduleBytes, (uint)moduleBytes.Length, null, 0, out returned, IntPtr.Zero))
            {
                int err = Marshal.GetLastWin32Error();
                CloseHandle(raw);
                error = L.F("PawnIO failed to load IntelMSR.bin (Win32 error {0}).", err);
                return false;
            }

            _device = new SafeFileHandle(raw, true);
            error = null;
            return true;
        }

        private bool ReadMsrLocked(uint msr, out ulong value)
        {
            value = 0;
            long[] outBuf = new long[1];
            if (!ExecuteLocked("ioctl_read_msr", new long[] { unchecked((long)msr) }, outBuf))
                return false;
            value = unchecked((ulong)outBuf[0]);
            return true;
        }

        private bool WriteMsrLocked(uint msr, ulong value)
        {
            return ExecuteLocked("ioctl_write_msr", new long[] { unchecked((long)msr), unchecked((long)value) }, new long[0]);
        }

        private bool ExecuteLocked(string fnName, long[] inArgs, long[] outArgs)
        {
            if (!IsLoaded) return false;
            return ExecuteOn(_device, fnName, inArgs, outArgs);
        }

        // --- Read-only MMIO power limit (IntelMCHBAR.bin on its own PawnIO handle; one module per handle) ---
        private SafeFileHandle _mchbarDevice;
        private string _mchbarError;

        private bool EnsureMchbarLoadedLocked(out string error)
        {
            if (_mchbarDevice != null && !_mchbarDevice.IsInvalid && !_mchbarDevice.IsClosed) { error = null; return true; }
            if (_mchbarError != null) { error = _mchbarError; return false; } // don't retry a failed load every poll
            if (!_isIntelCpu) { error = CpuGuardReason ?? "Unsupported CPU."; return false; }

            string modStatus;
            byte[] moduleBytes = ReadVerifiedMchbarModuleBytes(out modStatus);
            if (moduleBytes == null) { error = _mchbarError = "IntelMCHBAR.bin " + modStatus; return false; }

            IntPtr raw = CreateFile(DevicePathNew, GenericReadWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (raw == IntPtr.Zero || raw == new IntPtr(-1))
                raw = CreateFile(DevicePathOld, GenericReadWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (raw == IntPtr.Zero || raw == new IntPtr(-1)) { error = "PawnIO device could not be opened."; return false; }

            uint returned;
            if (!DeviceIoControl(raw, IoctlLoadBinary, moduleBytes, (uint)moduleBytes.Length, null, 0, out returned, IntPtr.Zero))
            {
                int err = Marshal.GetLastWin32Error();
                CloseHandle(raw);
                error = _mchbarError = "not supported on this CPU (IntelMCHBAR.bin load error " + err + ")";
                return false;
            }
            _mchbarDevice = new SafeFileHandle(raw, true);
            error = null;
            return true;
        }

        /// <summary>
        /// Reads the firmware's MMIO copy of PL1/PL2 (read-only). The CPU obeys the lower of this and MSR 0x610,
        /// so a low value here explains why raising PL1/PL2 in the MSR changes nothing. Watts use the MSR 0x606 unit.
        /// </summary>
        public bool TryReadMmioPowerLimits(out double pl1W, out bool pl1On, out double pl2W, out bool pl2On, out ulong raw, out string error)
        {
            pl1W = pl2W = 0; pl1On = pl2On = false; raw = 0;
            lock (_sync)
            {
                if (_disposed) { error = "disposed"; return false; }
                string loadErr;
                if (!EnsureLoadedLocked(out loadErr)) { error = loadErr; return false; }
                ulong r606;
                if (!ReadMsrLocked(MsrRaplPowerUnit, out r606)) { error = "MSR 0x606 read failed"; return false; }
                if (!EnsureMchbarLoadedLocked(out error)) return false;

                long[] outBuf = new long[1];
                if (!ExecuteOn(_mchbarDevice, "ioctl_read_qword", new long[] { MchbarPkgPowerLimit }, outBuf))
                {
                    error = "MCHBAR read failed";
                    return false;
                }
                raw = unchecked((ulong)outBuf[0]);
                int bits = (int)(r606 & 0x0Fu);
                double unit = bits <= 16 ? (1.0 / (1 << bits)) : 0.125;
                pl1W = Math.Round((raw & 0x7FFFu) * unit, 1);
                pl2W = Math.Round(((raw >> 32) & 0x7FFFu) * unit, 1);
                pl1On = ((raw >> 15) & 1UL) != 0;
                pl2On = ((raw >> 47) & 1UL) != 0;
                error = null;
                return true;
            }
        }

        private static bool ExecuteOn(SafeFileHandle device, string fnName, long[] inArgs, long[] outArgs)
        {
            if (device == null || device.IsInvalid || device.IsClosed) return false;

            byte[] req = new byte[FunctionNameBytes + (inArgs.Length * 8)];
            byte[] nameBytes = Encoding.ASCII.GetBytes(fnName);
            Buffer.BlockCopy(nameBytes, 0, req, 0, Math.Min(FunctionNameBytes - 1, nameBytes.Length));
            if (inArgs.Length > 0)
                Buffer.BlockCopy(inArgs, 0, req, FunctionNameBytes, inArgs.Length * 8);

            byte[] resp = outArgs.Length > 0 ? new byte[outArgs.Length * 8] : null;
            uint respLen = resp != null ? (uint)resp.Length : 0u;
            uint returned;
            bool ok = DeviceIoControl(device, IoctlExecuteFn, req, (uint)req.Length, resp, respLen, out returned, IntPtr.Zero);
            if (!ok) return false;

            if (resp != null && outArgs.Length > 0)
            {
                if (returned < respLen) return false;
                Buffer.BlockCopy(resp, 0, outArgs, 0, outArgs.Length * 8);
            }
            return true;
        }

        public IntelMsrDiagnostics ReadDiagnostics()
        {
            lock (_sync)
            {
                if (_disposed) return new IntelMsrDiagnostics { Ok = false, Error = "Controller disposed." };
                if (!_isIntelCpu) return new IntelMsrDiagnostics { Ok = false, Error = CpuGuardReason ?? "Non-Intel CPU." };

                string loadErr;
                if (!EnsureLoadedLocked(out loadErr))
                    return new IntelMsrDiagnostics { Ok = false, Error = loadErr };

                ulong r606, r610, r1a2;
                if (!ReadMsrLocked(MsrRaplPowerUnit, out r606))
                    return new IntelMsrDiagnostics { Ok = false, Error = "Failed to read MSR 0x606 (RAPL Power Unit)." };
                if (!ReadMsrLocked(MsrPkgPowerLimit, out r610))
                    return new IntelMsrDiagnostics { Ok = false, Error = "Failed to read MSR 0x610 (PKG Power Limit)." };
                if (!ReadMsrLocked(MsrTemperatureTarget, out r1a2))
                    return new IntelMsrDiagnostics { Ok = false, Error = "Failed to read MSR 0x1A2 (Temperature Target)." };

                ulong r614;
                bool has614 = ReadMsrLocked(MsrPkgPowerInfo, out r614);

                int powerUnitBits = (int)(r606 & 0x0Fu);
                double powerUnitW = powerUnitBits <= 16 ? (1.0 / (1 << powerUnitBits)) : 0.125;

                uint pl1Raw = (uint)(r610 & 0x7FFFu);
                uint pl2Raw = (uint)((r610 >> 32) & 0x7FFFu);
                bool pl1En = ((r610 >> 15) & 1UL) != 0;
                bool pl2En = ((r610 >> 47) & 1UL) != 0;
                bool plLocked = ((r610 >> 63) & 1UL) != 0;

                int tjMax = (int)((r1a2 >> 16) & 0xFFu);
                int tccOff = (int)((r1a2 >> 24) & 0x3Fu);
                bool tccLocked = ((r1a2 >> 31) & 1UL) != 0;   // lock bit 31, as Linux intel_tcc checks

                return new IntelMsrDiagnostics
                {
                    Ok = true,
                    Raw606 = r606,
                    Raw610 = r610,
                    Raw614 = has614 ? r614 : 0UL,
                    Has614 = has614,
                    Raw1A2 = r1a2,
                    PowerUnitW = powerUnitW,
                    Pl1Watts = Math.Round(pl1Raw * powerUnitW, 1),
                    Pl1Enabled = pl1En,
                    Pl2Watts = Math.Round(pl2Raw * powerUnitW, 1),
                    Pl2Enabled = pl2En,
                    PowerLimitLocked = plLocked,
                    ThermalSpecWatts = has614 ? Math.Round((r614 & 0x7FFFu) * powerUnitW, 1) : 0.0,
                    TjMaxC = tjMax,
                    TccOffsetC = tccOff,
                    EffectiveTempLimitC = tjMax > 0 ? Math.Max(0, tjMax - tccOff) : 0,
                    TccOffsetLocked = tccLocked
                };
            }
        }

        // --- Live package power (MSR 0x611 energy counter) & throttle reasons (MSR 0x64F). Read-only. ---
        private const uint MsrPkgEnergyStatus = 0x00000611;
        private const uint MsrPerfLimitReasons = 0x0000064F;
        private uint _lastEnergyRaw;
        private long _lastEnergyTicks;
        private bool _haveEnergySample;
        private double _lastPowerW;
        private bool _lastPowerOk;   // _lastPowerW is a valid reading from the current baseline

        /// <summary>
        /// Measures CPU package power from the RAPL energy counter between two calls (call every 1-2 s;
        /// the first call only takes a baseline and returns false). reasonBits = MSR 0x64F low 32 bits
        /// (bits 0-15 = limiting right now, bits 16-31 = sticky log).
        /// </summary>
        public bool TryReadLivePower(out double packageWatts, out uint reasonBits)
        {
            packageWatts = 0;
            reasonBits = 0;
            lock (_sync)
            {
                if (_disposed || !_isIntelCpu) return false;
                string loadErr;
                if (!EnsureLoadedLocked(out loadErr)) return false;

                ulong r606, r611, r64f;
                if (!ReadMsrLocked(MsrRaplPowerUnit, out r606) || !ReadMsrLocked(MsrPkgEnergyStatus, out r611))
                    return false;
                if (ReadMsrLocked(MsrPerfLimitReasons, out r64f))
                    reasonBits = (uint)(r64f & 0xFFFFFFFFUL);

                int esu = (int)((r606 >> 8) & 0x1Fu);
                double energyUnitJ = 1.0 / (1L << esu);
                uint raw = (uint)(r611 & 0xFFFFFFFFUL);
                long now = Stopwatch.GetTimestamp();

                bool ok = false;
                if (_haveEnergySample)
                {
                    double secs = (now - _lastEnergyTicks) / (double)Stopwatch.Frequency;
                    if (secs < 0.2)
                    {
                        // Too soon (another caller just sampled): keep the baseline, give that caller's result.
                        packageWatts = _lastPowerOk ? _lastPowerW : 0;
                        return _lastPowerOk;
                    }
                    // Over 60 s the 32-bit counter may have wrapped more than once: just take a new baseline.
                    if (secs <= 60)
                    {
                        uint delta = unchecked(raw - _lastEnergyRaw); // one 32-bit wrap is handled
                        packageWatts = delta * energyUnitJ / secs;
                        ok = packageWatts >= 0 && packageWatts < 1000;
                        if (!ok) packageWatts = 0;
                    }
                }
                _lastEnergyRaw = raw;
                _lastEnergyTicks = now;
                _haveEnergySample = true;
                _lastPowerW = packageWatts;
                _lastPowerOk = ok;
                return ok;
            }
        }

        /// <summary>Plain-English main reason the CPU is held back right now, or null when it isn't.
        /// Stays English (callers compare it); translate where shown: L.T(reason).</summary>
        public static string DescribeLimitReason(uint reasonBits)
        {
            uint now = reasonBits & 0xFFFFu;
            if ((now & ((1u << 9) | (1u << 10) | (1u << 11))) != 0) return L.N("power limit");
            if ((now & ((1u << 0) | (1u << 1))) != 0) return L.N("temp limit");
            if ((now & ((1u << 6) | (1u << 8))) != 0) return L.N("laptop limit");
            return null;
        }

        /// <summary>Technical names of the set limit-reason bits (for the hardware report).</summary>
        public static string ListLimitReasonBits(uint bits16)
        {
            string[] names = { "PROCHOT", "Thermal", "bit2", "bit3", "Graphics", "Auto-HWP", "VR-Thermal", "bit7",
                               "Current (EDP)", "Core power", "PL1", "PL2", "Multi-core turbo", "Turbo transitions", "bit14", "bit15" };
            var set = new List<string>();
            for (int i = 0; i < 16; i++)
                if ((bits16 & (1u << i)) != 0) set.Add(names[i]);
            return set.Count == 0 ? "none" : string.Join(", ", set.ToArray());
        }

        // --- Voltage offset via the OC mailbox (MSR 0x150) ---

        /// <summary>Sends one OC mailbox command and waits for the busy bit (63) to clear. resp bits 39:32 = status (0 = OK).</summary>
        private bool OcMailboxLocked(ulong cmd, out ulong resp)
        {
            resp = 0;
            if (!WriteMsrLocked(MsrOcMailbox, cmd)) return false;
            for (int i = 0; i < 50; i++)
            {
                if (!ReadMsrLocked(MsrOcMailbox, out resp)) return false;
                if (((resp >> 63) & 1UL) == 0) return true;
                System.Threading.Thread.Sleep(1);
            }
            return false;
        }

        private bool ReadVoltageOffsetLocked(int plane, out int mv)
        {
            mv = 0;
            ulong resp;
            ulong cmd = (1UL << 63) | ((ulong)plane << 40) | (0x10UL << 32); // 0x10 = read voltage settings
            if (!OcMailboxLocked(cmd, out resp)) return false;
            if (((resp >> 32) & 0xFFUL) != 0) return false; // mailbox status error
            int raw = (int)((resp >> 21) & 0x7FFUL);          // 11-bit two's complement, units of 1/1.024 mV
            if (raw >= 0x400) raw -= 0x800;
            mv = (int)Math.Round(raw / 1.024);
            return true;
        }

        private bool WriteVoltageOffsetLocked(int plane, int mv)
        {
            int raw = (int)Math.Round(mv * 1.024);
            ulong cmd = (1UL << 63) | ((ulong)plane << 40) | (0x11UL << 32) | ((ulong)(raw & 0x7FF) << 21); // 0x11 = write
            ulong resp;
            if (!OcMailboxLocked(cmd, out resp)) return false;
            if (((resp >> 32) & 0xFFUL) != 0) return false;
            int rb;
            return ReadVoltageOffsetLocked(plane, out rb) && Math.Abs(rb - mv) <= 2;
        }

        /// <summary>Current core / cache voltage offsets in mV (read-only query of the OC mailbox).</summary>
        public bool TryReadVoltageOffsets(out int coreMv, out int cacheMv, out string error)
        {
            coreMv = cacheMv = 0;
            lock (_sync)
            {
                if (_disposed) { error = "disposed"; return false; }
                if (!EnsureLoadedLocked(out error)) return false;
                if (!ReadVoltageOffsetLocked(PlaneCore, out coreMv) || !ReadVoltageOffsetLocked(PlaneCache, out cacheMv))
                {
                    error = "OC mailbox not available on this CPU";
                    return false;
                }
                error = null;
                return true;
            }
        }

        /// <summary>
        /// Set = a limit that is not asked for goes back to the laptop's own value if it still holds one M-Helper wrote.
        /// Null (command line) = limits that are not asked for are left alone.
        /// </summary>
        internal IntelBaseline Baseline;

        public IntelApplyResult ApplyTuning(int? pl1Watts, int? pl2Watts, int? tempLimitC)
        {
            return ApplyTuning(pl1Watts, pl2Watts, tempLimitC, null);
        }

        public IntelApplyResult ApplyTuning(int? pl1Watts, int? pl2Watts, int? tempLimitC, int? undervoltMv)
        {
            return ApplyTuning(pl1Watts, pl2Watts, tempLimitC, undervoltMv, undervoltMv);
        }

        /// <summary>Core and cache offsets are set together; a missing cache value follows the core value.</summary>
        public IntelApplyResult ApplyTuning(int? pl1Watts, int? pl2Watts, int? tempLimitC, int? undervoltMv, int? cacheUndervoltMv)
        {
            if (undervoltMv.HasValue && !cacheUndervoltMv.HasValue) cacheUndervoltMv = undervoltMv;
            if (!undervoltMv.HasValue && cacheUndervoltMv.HasValue) undervoltMv = cacheUndervoltMv;
            bool nothingAsked = !pl1Watts.HasValue && !pl2Watts.HasValue && !tempLimitC.HasValue && !undervoltMv.HasValue;
            if (nothingAsked && (Baseline == null || !Baseline.AnyOurs))
            {
                StopLimitWatch("stopped: Apply with nothing ticked");
                return new IntelApplyResult { Ok = false, Summary = L.T("Select at least one option (PL1, PL2, Temp or Undervolt) to apply.") };
            }

            lock (_sync)
            {
                if (_disposed) return new IntelApplyResult { Ok = false, Summary = L.T("Intel MSR controller disposed.") };
                if (!_isIntelCpu) return new IntelApplyResult { Ok = false, Summary = CpuGuardReason ?? L.T("Non-Intel CPU.") };

                StopWatchLocked(pl1Watts.HasValue || pl2Watts.HasValue ? "replaced by new Apply" : "stopped: power limit unticked");

                string loadErr;
                if (!EnsureLoadedLocked(out loadErr))
                    return new IntelApplyResult { Ok = false, Summary = loadErr };

                var applied = new List<string>();
                var failures = new List<string>();
                bool plBlocked = false, tempBlocked = false;   // refused by the BIOS: adds the unlock hint once
                bool plChanged = false;
                bool anyWritten = false;    // crash guard: a write went through, even if its read-back then failed
                int? effectivePl2 = null;
                bool notPutBack = false;
                IntelBaseline known = Baseline ?? new IntelBaseline();   // empty: nothing is put back

                // --- 1. PL1 / PL2 Power Limits (MSR 0x610) ---
                if (pl1Watts.HasValue || pl2Watts.HasValue || known.HasOurs(IntelBaseline.Pl1) || known.HasOurs(IntelBaseline.Pl2))
                {
                    ulong r606, r610;
                    if (!ReadMsrLocked(MsrRaplPowerUnit, out r606) || !ReadMsrLocked(MsrPkgPowerLimit, out r610))
                    {
                        failures.Add(L.T("Could not read MSR 0x606/0x610."));
                    }
                    else if (((r610 >> 63) & 1UL) != 0)
                    {
                        if (pl1Watts.HasValue || pl2Watts.HasValue)
                        {
                            failures.Add(L.T("Power limits are locked by the BIOS."));
                            plBlocked = true;
                        }
                        else notPutBack = true;
                    }
                    else
                    {
                        // Not asked for (any more) but still ours: start from the laptop's own value.
                        ulong found610 = r610;
                        long stock = 0;
                        bool back1 = !pl1Watts.HasValue && known.CanRestore(IntelBaseline.Pl1, (long)(r610 & 0xFFFFFFUL), out stock);
                        if (back1) r610 = (r610 & ~0xFFFFFFUL) | (ulong)stock;
                        else if (!pl1Watts.HasValue) known.Forget(IntelBaseline.Pl1);
                        bool back2 = !pl2Watts.HasValue && known.CanRestore(IntelBaseline.Pl2, (long)((r610 >> 32) & 0xFFFFFFUL), out stock);
                        if (back2) r610 = (r610 & ~(0xFFFFFFUL << 32)) | ((ulong)stock << 32);
                        else if (!pl2Watts.HasValue) known.Forget(IntelBaseline.Pl2);

                        int powerUnitBits = (int)(r606 & 0x0Fu);
                        double powerUnitW = powerUnitBits <= 16 ? (1.0 / (1 << powerUnitBits)) : 0.125;

                        int curPl1 = (int)Math.Round((r610 & 0x7FFFu) * powerUnitW);
                        int curPl2 = (int)Math.Round(((r610 >> 32) & 0x7FFFu) * powerUnitW);

                        int targetPl1 = pl1Watts.HasValue ? Math.Max(MinPl1W, Math.Min(MaxPl1W, pl1Watts.Value)) : curPl1;
                        int targetPl2 = pl2Watts.HasValue ? Math.Max(MinPl2W, Math.Min(MaxPl2W, pl2Watts.Value)) : curPl2;

                        // PL2 (burst) must never be below PL1 (sustained): raise PL2 to match, even when only PL1 was set.
                        // Capped at MaxPl2W: an unrequested firmware PL1 (can be 0x7FFF = 4095 W) is not clamped above.
                        // One the firmware left disabled (bit 15 / 47 off) isn't a limit at all: don't lift PL2 to such a
                        // PL1, and don't switch on such a PL2.
                        bool pl1Active = pl1Watts.HasValue || ((r610 >> 15) & 1UL) != 0;
                        bool pl2Active = pl2Watts.HasValue || ((r610 >> 47) & 1UL) != 0;
                        if (pl1Active && pl2Active && targetPl2 < targetPl1)
                        {
                            targetPl2 = Math.Min(targetPl1, MaxPl2W);
                            pl2Watts = targetPl2;
                        }

                        ulong next610 = r610 & ~(1UL << 63); // Never set hardware lock bit
                        if (pl1Watts.HasValue)
                        {
                            ulong rawPl1 = (ulong)Math.Max(1, Math.Min(0x7FFF, (int)Math.Round(targetPl1 / powerUnitW)));
                            next610 = (next610 & ~0x7FFFUL) | rawPl1 | (1UL << 15);
                        }
                        if (pl2Watts.HasValue)
                        {
                            ulong rawPl2 = (ulong)Math.Max(1, Math.Min(0x7FFF, (int)Math.Round(targetPl2 / powerUnitW)));
                            next610 = (next610 & ~(0x7FFFUL << 32)) | (rawPl2 << 32) | (1UL << 47);
                        }

                        if (pl1Watts.HasValue) known.BeforeWrite(IntelBaseline.Pl1, (long)(found610 & 0xFFFFFFUL), (long)(next610 & 0xFFFFFFUL));
                        if (pl2Watts.HasValue) known.BeforeWrite(IntelBaseline.Pl2, (long)((found610 >> 32) & 0xFFFFFFUL), (long)((next610 >> 32) & 0xFFFFFFUL));

                        if (!pl1Watts.HasValue && !pl2Watts.HasValue && !back1 && !back2)
                        {
                            // Someone else already replaced ours: nothing to write.
                        }
                        else if (!WriteMsrLocked(MsrPkgPowerLimit, next610))
                        {
                            failures.Add(L.T("Power limits were rejected by the BIOS."));
                            plBlocked = true;
                        }
                        else
                        {
                            anyWritten = true;
                            ulong verify610;
                            if (!ReadMsrLocked(MsrPkgPowerLimit, out verify610))
                            {
                                failures.Add(L.T("PL1/PL2 written but read-back verification failed."));
                            }
                            else
                            {
                                double rbPl1 = (verify610 & 0x7FFFu) * powerUnitW;
                                double rbPl2 = ((verify610 >> 32) & 0x7FFFu) * powerUnitW;
                                bool pl1Match = !pl1Watts.HasValue || Math.Abs(rbPl1 - targetPl1) <= 1.5;
                                bool pl2Match = !pl2Watts.HasValue || Math.Abs(rbPl2 - targetPl2) <= 1.5;
                                if (back1 && (verify610 & 0xFFFFUL) != (next610 & 0xFFFFUL)) pl1Match = false;
                                if (back2 && ((verify610 >> 32) & 0xFFFFUL) != ((next610 >> 32) & 0xFFFFUL)) pl2Match = false;
                                if (pl1Match && pl2Match)
                                {
                                    if (pl1Watts.HasValue) known.Wrote(IntelBaseline.Pl1, (long)(verify610 & 0xFFFFFFUL));
                                    else if (back1) known.Forget(IntelBaseline.Pl1);
                                    if (pl2Watts.HasValue) known.Wrote(IntelBaseline.Pl2, (long)((verify610 >> 32) & 0xFFFFFFUL));
                                    else if (back2) known.Forget(IntelBaseline.Pl2);
                                    // The CPU obeys the lower of MSR 0x610 and the firmware's MMIO copy: say so when that caps us.
                                    double m1, m2; bool m1On, m2On; ulong mRaw; string mErr;
                                    bool haveMmio = TryReadMmioPowerLimits(out m1, out m1On, out m2, out m2On, out mRaw, out mErr);
                                    if (pl1Watts.HasValue)
                                        applied.Add(haveMmio && m1On && m1 > 0 && m1 + 1.5 < targetPl1
                                            ? L.FI("PL1 {0}W (laptop power mode caps it at {1:F0}W)", targetPl1, m1)
                                            : string.Format(CultureInfo.InvariantCulture, "PL1 {0}W", targetPl1));
                                    if (pl2Watts.HasValue)
                                        applied.Add(haveMmio && m2On && m2 > 0 && m2 + 1.5 < targetPl2
                                            ? L.FI("PL2 {0}W (laptop power mode caps it at {1:F0}W)", targetPl2, m2)
                                            : string.Format(CultureInfo.InvariantCulture, "PL2 {0}W", targetPl2));
                                    if (back1 || (back2 && !pl2Watts.HasValue)) applied.Add(L.T("Power limit: back to the laptop's own"));
                                    plChanged = pl1Watts.HasValue || pl2Watts.HasValue;
                                    if (pl2Watts.HasValue) effectivePl2 = targetPl2;
                                    if (plChanged)
                                        StartLimitWatchLocked(pl1Watts.HasValue ? (int?)targetPl1 : null, pl2Watts.HasValue ? (int?)targetPl2 : null, powerUnitW);
                                }
                                else
                                {
                                    failures.Add(L.T("Power limits were ignored by the BIOS."));
                                    plBlocked = true;
                                }
                            }
                        }
                    }
                }

                // --- 2. CPU Temp Limit / PROCHOT TCC Offset (MSR 0x1A2) ---
                if (tempLimitC.HasValue || known.HasOurs(IntelBaseline.Temp))
                {
                    ulong r1a2;
                    if (!ReadMsrLocked(MsrTemperatureTarget, out r1a2))
                    {
                        failures.Add(L.T("Could not read MSR 0x1A2 (Temperature Target)."));
                    }
                    else
                    {
                        int tjMax = (int)((r1a2 >> 16) & 0xFFu);
                        int curOffset = (int)((r1a2 >> 24) & 0x3Fu);
                        long stockOffset;
                        bool backTemp = known.CanRestore(IntelBaseline.Temp, curOffset, out stockOffset) && !tempLimitC.HasValue;
                        if (!tempLimitC.HasValue && !backTemp)
                        {
                            known.Forget(IntelBaseline.Temp);   // someone else already replaced ours
                        }
                        else if (tjMax < 70 || tjMax > 120)
                        {
                            failures.Add(L.F("Unexpected TjMax ({0}°C) in MSR 0x1A2; temp limit skipped for safety.", tjMax));
                        }
                        else
                        {
                            // No lock-bit pre-check (its position varies by source): a locked MSR rejects the write or
                            // ignores it, and the read-back below reports "locked". Only bits 29:24 change; all other
                            // bits are written back as read, so we never set a lock bit that was not already set.
                            int offset;
                            if (backTemp) offset = (int)stockOffset;
                            else
                            {
                                int reqTemp = Math.Max(MinTempC, Math.Min(tjMax, tempLimitC.Value));
                                offset = Math.Max(0, Math.Min(63, tjMax - reqTemp));
                                known.BeforeWrite(IntelBaseline.Temp, curOffset, offset);
                            }
                            ulong next1a2 = (r1a2 & ~(0x3FUL << 24)) | ((ulong)offset << 24);

                            if (!WriteMsrLocked(MsrTemperatureTarget, next1a2))
                            {
                                failures.Add(L.T("Temp limit was rejected by the BIOS."));
                                tempBlocked = true;
                            }
                            else
                            {
                                anyWritten = true;
                                ulong verify1a2;
                                if (!ReadMsrLocked(MsrTemperatureTarget, out verify1a2))
                                {
                                    failures.Add(L.T("Temp limit written but read-back verification failed."));
                                }
                                else
                                {
                                    int rbOff = (int)((verify1a2 >> 24) & 0x3Fu);
                                    if (rbOff == offset)
                                    {
                                        if (backTemp) known.Forget(IntelBaseline.Temp);
                                        else known.Wrote(IntelBaseline.Temp, offset);
                                        applied.Add(backTemp ? L.F("Temp limit: back to {0}°C", tjMax - offset) : L.FI("Temp {0}°C", tjMax - offset));
                                    }
                                    else
                                    {
                                        failures.Add(L.T("Temp limit is locked by the BIOS."));
                                        tempBlocked = true;
                                    }
                                }
                            }
                        }
                    }
                }

                // --- 3. Core + cache voltage offset (undervolt) via OC mailbox (MSR 0x150) ---
                bool uvBlocked = false;
                string uvFailedPart = null;   // which step failed, for the message: read / core / cache
                bool backUv = false;
                if (!undervoltMv.HasValue && (known.HasOurs(IntelBaseline.UvCore) || known.HasOurs(IntelBaseline.UvCache)))
                {
                    // Unticked: the offsets found before ours (0 unless the BIOS sets its own).
                    int nowCore, nowCache;
                    if (ReadVoltageOffsetLocked(PlaneCore, out nowCore) && ReadVoltageOffsetLocked(PlaneCache, out nowCache))
                    {
                        long stockCore, stockCache;
                        bool c = known.CanRestore(IntelBaseline.UvCore, nowCore, out stockCore), k = known.CanRestore(IntelBaseline.UvCache, nowCache, out stockCache);
                        if (!c) known.Forget(IntelBaseline.UvCore);
                        if (!k) known.Forget(IntelBaseline.UvCache);
                        if (c || k)
                        {
                            backUv = true;
                            undervoltMv = c ? (int)stockCore : nowCore;
                            cacheUndervoltMv = k ? (int)stockCache : nowCache;
                        }
                    }
                    else notPutBack = true;
                }
                if (undervoltMv.HasValue)
                {
                    // The firmware's own offset can be outside our slider's range.
                    int target = backUv ? undervoltMv.Value : Math.Max(MinUvMv, Math.Min(MaxUvMv, undervoltMv.Value));
                    int targetCache = backUv ? cacheUndervoltMv.Value : Math.Max(MinUvMv, Math.Min(MaxUvMv, cacheUndervoltMv.Value));
                    int oldCore, oldCache;
                    if (!ReadVoltageOffsetLocked(PlaneCore, out oldCore) || !ReadVoltageOffsetLocked(PlaneCache, out oldCache))
                    {
                        uvBlocked = true;
                        uvFailedPart = "read";
                    }
                    else
                    {
                        anyWritten = true;   // from here a failed write or a best-effort restore may still have landed
                        if (!backUv)
                        {
                            known.BeforeWrite(IntelBaseline.UvCore, oldCore, target);
                            known.BeforeWrite(IntelBaseline.UvCache, oldCache, targetCache);
                        }
                        if (!WriteVoltageOffsetLocked(PlaneCore, target))
                        {
                            WriteVoltageOffsetLocked(PlaneCore, oldCore); // best-effort restore
                            uvBlocked = true;
                            uvFailedPart = "core";
                        }
                        else if (!WriteVoltageOffsetLocked(PlaneCache, targetCache))
                        {
                            WriteVoltageOffsetLocked(PlaneCore, oldCore); // all or nothing: put core back too
                            WriteVoltageOffsetLocked(PlaneCache, oldCache);
                            uvBlocked = true;
                            uvFailedPart = "cache";
                        }
                        else
                        {
                            if (backUv) { known.Forget(IntelBaseline.UvCore); known.Forget(IntelBaseline.UvCache); }
                            else
                            {
                                int isCore, isCache;   // as read back: the offset is stored in steps of ~1 mV
                                if (ReadVoltageOffsetLocked(PlaneCore, out isCore)) known.Wrote(IntelBaseline.UvCore, isCore);
                                if (ReadVoltageOffsetLocked(PlaneCache, out isCache)) known.Wrote(IntelBaseline.UvCache, isCache);
                            }
                            applied.Add(target == targetCache
                                ? L.FI("Undervolt {0} mV", target)
                                : L.FI("Undervolt core {0} / cache {1} mV", target, targetCache));
                        }
                    }
                }

                // Show the BIOS unlock hint once, even when both power and temp limits are locked.
                string biosHint = plBlocked || tempBlocked ? " " + L.T(BiosUnlockHint) : "";
                // A blocked undervolt is reported but does not fail PL/temp limits that did apply.
                string uvNote = "";
                if (uvBlocked)
                {
                    string otherTool = FindOtherUndervoltTool();
                    if (otherTool != null)
                        uvNote = " " + L.F(UvOtherToolHint, otherTool);
                    else
                    {
                        string part = uvFailedPart == "core" ? L.T("the core offset did not stick")
                                    : uvFailedPart == "cache" ? L.T("the core offset stuck, the cache offset did not (core put back)")
                                    : L.T("the CPU did not answer the voltage query");
                        uvNote = " " + L.T(UvLockedHint) + " (" + part + ")";
                    }
                }
                if (nothingAsked && failures.Count == 0 && applied.Count == 0 && !uvBlocked)
                    return new IntelApplyResult { Ok = true, Summary = "", NotPutBack = notPutBack };   // ours were already gone
                if (failures.Count == 0 && applied.Count > 0)
                    return new IntelApplyResult { Ok = true, Summary = string.Join(", ", applied.ToArray()) + (uvBlocked ? "." : "") + uvNote, PowerLimitsChanged = plChanged, UndervoltBlocked = uvBlocked, AnythingApplied = true, EffectivePl2W = effectivePl2, NotPutBack = notPutBack };
                if (applied.Count > 0)
                {
                    string appliedText = string.Join(", ", applied.ToArray());
                    string refusedText = string.Join(" ", failures.ToArray()) + biosHint + uvNote;
                    // PL1/PL2 and the temp limit each add at most one failure, so equal counts = only BIOS refusals.
                    bool onlyRefusals = failures.Count == (plBlocked ? 1 : 0) + (tempBlocked ? 1 : 0);
                    return new IntelApplyResult { Ok = false, Summary = L.F("Partly applied ({0}). {1}", appliedText, refusedText), PowerLimitsChanged = plChanged, UndervoltBlocked = uvBlocked, AnythingApplied = true, EffectivePl2W = effectivePl2,
                        NotPutBack = notPutBack, PowerLimitsBlocked = plBlocked, TempBlocked = tempBlocked, PartlyApplied = onlyRefusals, AppliedText = appliedText, RefusedText = refusedText };
                }
                return new IntelApplyResult { Ok = false, Summary = (string.Join(" ", failures.ToArray()) + biosHint + uvNote).Trim(), UndervoltBlocked = uvBlocked, AnythingApplied = anyWritten };
            }
        }

        // ---------------- Intel MSR 0x610 power-limit watch (mirrors Ryzen's limit watch) ----------------
        // Intel IPF / laptop firmware can raise MSR 0x610 PL1/PL2 back up after an Apply. While a user-asked PL1/PL2 is
        // active, poll MSR 0x610 once per second and re-enforce ONLY when the firmware raised a limit above what the user
        // asked for (or disabled the enable bit). A lower limit (battery, Eco, thermal throttle) is never raised.
        // Stops automatically on mode switch, sleep, new Apply, BIOS lock bit 63, 3 write refusals, or 30 read failures.
        internal static int WatchPeriodMs = 1000;
        private const int WatchMaxRefusals = 3;
        private const int WatchMaxReadFails = 30;

        private sealed class PowerWatch
        {
            public int? AskedPl1W;
            public int? AskedPl2W;
            public double PowerUnitW;
            public int Reads;
            public int Resends;
            public int LowerIgnored;
            public int ConsecutiveRefusals;
            public int ConsecutiveReadFails;
            public string StopReason;
            public bool Running;
        }

        private PowerWatch _watch;
        private System.Threading.Timer _watchTimer;
        private int _watchBusy;

        /// <summary>
        /// Pure watch decision for MSR 0x610: returns true only when firmware raised PL1/PL2 above asked watts (or cleared
        /// the enable bit). Lower limits are never raised; lock bit 63 is never set.
        /// </summary>
        internal static bool ComputeWatchNext610(ulong cur610, double powerUnitW, int? askedPl1W, int? askedPl2W,
            out ulong next610, out bool locked, out bool raisedPl1, out bool raisedPl2, out bool sawLower)
        {
            next610 = cur610 & ~(1UL << 63);
            locked = ((cur610 >> 63) & 1UL) != 0;
            raisedPl1 = raisedPl2 = sawLower = false;
            if (locked || powerUnitW <= 0) return false;

            if (askedPl1W.HasValue)
            {
                bool on1 = ((cur610 >> 15) & 1UL) != 0;
                double cur1 = (cur610 & 0x7FFFu) * powerUnitW;
                if (!on1 || cur1 > askedPl1W.Value + 0.5)
                {
                    ulong raw1 = (ulong)Math.Max(1, Math.Min(0x7FFF, (int)Math.Round(askedPl1W.Value / powerUnitW)));
                    next610 = (next610 & ~0x7FFFUL) | raw1 | (1UL << 15);
                    raisedPl1 = true;
                }
                else if (cur1 + 1.5 < askedPl1W.Value)
                {
                    sawLower = true;
                }
            }

            if (askedPl2W.HasValue)
            {
                bool on2 = ((cur610 >> 47) & 1UL) != 0;
                double cur2 = ((cur610 >> 32) & 0x7FFFu) * powerUnitW;
                if (!on2 || cur2 > askedPl2W.Value + 0.5)
                {
                    ulong raw2 = (ulong)Math.Max(1, Math.Min(0x7FFF, (int)Math.Round(askedPl2W.Value / powerUnitW)));
                    next610 = (next610 & ~(0x7FFFUL << 32)) | (raw2 << 32) | (1UL << 47);
                    raisedPl2 = true;
                }
                else if (cur2 + 1.5 < askedPl2W.Value)
                {
                    sawLower = true;
                }
            }

            return raisedPl1 || raisedPl2;
        }

        public void StopLimitWatch(string reason)
        {
            lock (_sync) { StopWatchLocked(reason); }
        }

        private void StopWatchLocked(string reason)
        {
            if (_watchTimer != null)
            {
                try { _watchTimer.Dispose(); } catch { }
                _watchTimer = null;
            }
            if (_watch != null && _watch.Running)
            {
                _watch.Running = false;
                _watch.StopReason = reason ?? "stopped";
            }
        }

        private void StartLimitWatchLocked(int? pl1W, int? pl2W, double powerUnitW)
        {
            StopWatchLocked("replaced");
            if (!pl1W.HasValue && !pl2W.HasValue) return;
            var w = new PowerWatch { AskedPl1W = pl1W, AskedPl2W = pl2W, PowerUnitW = powerUnitW, Running = true };
            _watch = w;
            int period = Math.Max(250, WatchPeriodMs);
            _watchTimer = new System.Threading.Timer(delegate { WatchTick(w); }, null, period, period);
        }

        private void WatchTick(PowerWatch w)
        {
            if (System.Threading.Interlocked.CompareExchange(ref _watchBusy, 1, 0) != 0) return;
            try
            {
                lock (_sync)
                {
                    if (_disposed || _watch != w || !w.Running) return;
                    ulong cur610;
                    if (!ReadMsrLocked(MsrPkgPowerLimit, out cur610))
                    {
                        if (++w.ConsecutiveReadFails >= WatchMaxReadFails)
                            StopWatchLocked("stopped: MSR 0x610 unreadable");
                        return;
                    }
                    w.ConsecutiveReadFails = 0;
                    w.Reads++;

                    ulong next610; bool locked, r1, r2, lower;
                    bool needWrite = ComputeWatchNext610(cur610, w.PowerUnitW, w.AskedPl1W, w.AskedPl2W,
                        out next610, out locked, out r1, out r2, out lower);
                    if (locked)
                    {
                        StopWatchLocked("stopped: MSR 0x610 BIOS-locked");
                        return;
                    }
                    if (lower) w.LowerIgnored++;
                    if (!needWrite)
                    {
                        w.ConsecutiveRefusals = 0;
                        return;
                    }

                    if (!WriteMsrLocked(MsrPkgPowerLimit, next610))
                    {
                        if (++w.ConsecutiveRefusals >= WatchMaxRefusals)
                            StopWatchLocked("stopped: BIOS refused re-send");
                        return;
                    }

                    ulong rb610;
                    if (!ReadMsrLocked(MsrPkgPowerLimit, out rb610))
                    {
                        if (++w.ConsecutiveRefusals >= WatchMaxRefusals)
                            StopWatchLocked("stopped: read-back failed");
                        return;
                    }
                    ulong checkNext; bool checkLock, c1, c2, cLow;
                    bool stillHigh = ComputeWatchNext610(rb610, w.PowerUnitW, w.AskedPl1W, w.AskedPl2W,
                        out checkNext, out checkLock, out c1, out c2, out cLow);
                    if (stillHigh || checkLock)
                    {
                        if (++w.ConsecutiveRefusals >= WatchMaxRefusals)
                            StopWatchLocked("stopped: firmware ignored re-send");
                        return;
                    }

                    w.ConsecutiveRefusals = 0;
                    w.Resends++;
                    IntelBaseline known = Baseline;
                    if (known != null)
                    {
                        if (r1) known.Wrote(IntelBaseline.Pl1, (long)(rb610 & 0xFFFFFFUL));
                        if (r2) known.Wrote(IntelBaseline.Pl2, (long)((rb610 >> 32) & 0xFFFFFFUL));
                    }
                }
            }
            finally
            {
                System.Threading.Interlocked.Exchange(ref _watchBusy, 0);
            }
        }

        public string LimitWatchSummary()
        {
            lock (_sync)
            {
                if (_watch == null) return null;
                string target = (_watch.AskedPl1W.HasValue ? "PL1=" + _watch.AskedPl1W.Value + "W" : "")
                    + (_watch.AskedPl1W.HasValue && _watch.AskedPl2W.HasValue ? " / " : "")
                    + (_watch.AskedPl2W.HasValue ? "PL2=" + _watch.AskedPl2W.Value + "W" : "");
                string state = _watch.Running ? "ACTIVE" : (_watch.StopReason ?? "stopped");
                return string.Format(CultureInfo.InvariantCulture, "{0} ({1}; reads={2}, resends={3}, lowerIgnored={4})",
                    state, target, _watch.Reads, _watch.Resends, _watch.LowerIgnored);
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                StopWatchLocked("stopped: disposed");
                _disposed = true;
                if (_device != null) { _device.Dispose(); _device = null; }
                if (_mchbarDevice != null) { _mchbarDevice.Dispose(); _mchbarDevice = null; }
            }
        }
    }
}
