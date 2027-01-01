using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using MHelper;

namespace MHelper.Hardware
{
    public sealed class RyzenApplyResult
    {
        public bool Ok;
        public string Summary;
        /// <summary>At least one SMU command may have changed the hardware (also when Ok is false: partial apply).</summary>
        public bool AnythingApplied;
    }

    public enum RyzenCpuKind
    {
        Unsupported = 0,
        MobileHxAm5 = 1, // Fire Range / Dragon Range (e.g. Ryzen 9 9955HX, 7945HX)
        DesktopAm5 = 2,  // Granite Ridge / Raphael
        StrixPoint = 3   // Ryzen AI 300 (e.g. Ryzen AI 9 HX 370), Family 26 Model 32 / 36
    }

    /// <summary>
    /// Direct AMD Ryzen SMU tuning via the WHQL-signed PawnIO driver + RyzenSMU.bin module
    /// (HVCI / VBS compatible — zero WinRing0).
    /// Validates CPU family/model, verifies RyzenSMU.bin SHA-256 in memory before loading,
    /// stages PawnIO setup in an Admin/SYSTEM-only directory with exclusive read-lock + pinned SHA-256 + pinned signer cert,
    /// and requires Global\Access_PCI synchronization before touching PCI/SMU registers.
    /// </summary>
    public sealed class RyzenSmuController : IDisposable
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

        // Pinned upstream hashes, exact sizes & signer identity
        public const int ExpectedModuleSizeBytes = 50764;
        public const string ExpectedModuleSha256 = "301D9CA397108E09F31BFBD5AC4C9BB4F352A5DE68532C32DB3BA7DDCDE93450";
        private const string PinnedPawnIoUrl = "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe";
        private const int MaxInstallerBytes = 16 * 1024 * 1024;
        private const string ExpectedPawnIoSetupSha256 = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";
        private const string ExpectedPawnIoCertThumbprint = "F380DCC9F706E2756A5047B832FFE719E1BC35F5";
        private const string ExpectedPawnIoSubjectToken = "CN=namazso.eu";

        // Safe UI + CLI bounds
        public const int MinCo = -30;
        public const int StrixMinCo = -40;  // Stealth A16 AI+ (HX 370): deeper on a tester's request; nothing below -30 was tried
        public const int MaxCo = 0;
        public const int MinTdpW = 15;
        public const int MaxTdpW = 115;
        public const int MinTempC = 65;
        public const int MaxTempC = 95;

        // Socket AM5 V1 / Fire Range (Ryzen 9 9955HX, Family 26 Model 68)
        private const uint Mp1AddrMsg = 0x3B10530;
        private const uint Mp1AddrRsp = 0x3B1057C;
        private const uint Mp1AddrArg = 0x3B109C4;

        private const uint RsmuAddrMsg = 0x03B10524;
        private const uint RsmuAddrRsp = 0x03B10570;
        private const uint RsmuAddrArg = 0x03B10A40;

        // Fire Range / Dragon Range / AM5 V1 SMU opcodes (verified from UXTU Socket_AM5_V1)
        private const uint CmdMp1StapmLimit = 0x4F;
        private const uint CmdMp1FastLimit = 0x3E; // also ppt-limit
        private const uint CmdMp1SlowLimit = 0x5F;
        private const uint CmdMp1TctlTemp = 0x3F;
        private const uint CmdMp1SetCoAll = 0x36;  // ONLY listed for desktop Granite Ridge / Raphael

        private const uint CmdRsmuPptLimit = 0x56;
        private const uint CmdRsmuChtcTemp = 0x59;
        private const uint CmdRsmuSetCoAll = 0x07;

        // Strix Point (Ryzen AI 300): MP1 mailbox set 3 + opcodes from RyzenAdj (lib/nb_smu_ops.c, lib/api.c).
        // Values in mW / degC like the AM5 path. STAPM falls back to PSMU 0x31 (set 1) as RyzenAdj does.
        private const uint StrixMp1Msg = 0x3B10928;
        private const uint StrixMp1Rsp = 0x3B10978;
        private const uint StrixMp1Arg = 0x3B10998;
        private const uint StrixPsmuMsg = 0x3B10A20;
        private const uint StrixPsmuRsp = 0x3B10A80;
        private const uint StrixPsmuArg = 0x3B10A88;
        private const uint StrixCmdStapm = 0x14;
        private const uint StrixCmdFast = 0x15;
        private const uint StrixCmdSlow = 0x16;
        private const uint StrixCmdTctl = 0x19;
        private const uint StrixCmdCoAll = 0x4C;
        private const uint StrixPsmuCmdStapm = 0x31;
        private const uint StrixPsmuCmdTransferTable = 0x65; // RyzenAdj request_transfer_table, arg0 = 0
        private const uint SmuTestMsg = 0x1;
        public const int StrixMaxTdpW = 75;     // MSI stock limit in Extreme on a Stealth A16 AI+ (PM table), above AMD's 54 W cTDP

        /// <summary>Deepest all-core Curve Optimizer the UI / CLI allow for this CPU.</summary>
        public int MinCoForCpu { get { return _cpuKind == RyzenCpuKind.StrixPoint ? StrixMinCo : MinCo; } }

        /// <summary>
        /// Saved values this CPU accepts: settings that came from another laptop can be outside its range, and ApplyTuning
        /// then refuses everything, the other limits too.
        /// </summary>
        public int ClampCo(int co) { return Math.Max(MinCoForCpu, Math.Min(MaxCo, co)); }
        public int ClampTdp(int watts) { return Math.Max(MinTdpW, Math.Min(MaxTdpForCpu, watts)); }

        /// <summary>Highest TDP the UI / CLI allow for this CPU.</summary>
        public int MaxTdpForCpu { get { return _cpuKind == RyzenCpuKind.StrixPoint ? StrixMaxTdpW : MaxTdpW; } }

        // Test hooks (null in normal use): replace SMU register access with a recorder so the command
        // sequence can be checked without hardware.
        internal static Func<uint, uint?> TestRead = null;
        internal static Func<uint, uint, bool> TestWrite = null;

        private const ushort PollLimit = 8192;
        private const string PciMutexName = @"Global\Access_PCI";

        private readonly object _sync = new object();
        private readonly RyzenCpuKind _cpuKind;
        // Why the CPU is locked: kept as raw data and worded at read time (L.English() in the report keeps it English).
        private enum GuardKind { None, NonAmd, ParseFailed, UnsupportedModel, DetectFailed, NoCpu }
        private readonly GuardKind _guardKind;
        private readonly string _guardText;
        private readonly int _guardFam;
        private readonly int _guardMod;
        private SafeFileHandle _device;
        private Mutex _pciMutex;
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

        public RyzenSmuController()
        {
            _cpuKind = DetectSupportedCpu(out _guardKind, out _guardText, out _guardFam, out _guardMod);
        }

        public bool IsCpuSupported { get { return _cpuKind != RyzenCpuKind.Unsupported; } }
        public RyzenCpuKind CpuKind { get { return _cpuKind; } }
        public string CpuGuardReason
        {
            get
            {
                switch (_guardKind)
                {
                    case GuardKind.NonAmd: return L.F("Non-AMD processor detected ({0}); Ryzen SMU disabled.", _guardText);
                    case GuardKind.ParseFailed: return L.F("Could not parse CPU Family/Model from '{0}'; Ryzen SMU locked for safety.", _guardText);
                    case GuardKind.UnsupportedModel: return L.F("Unsupported AMD CPU Family {0} Model {1} ({2}); SMU writes locked for safety.", _guardFam, _guardMod, _guardText);
                    case GuardKind.DetectFailed: return L.F("CPU detection failed ({0}); SMU writes locked.", _guardText);
                    case GuardKind.NoCpu: return L.T("No CPU detected; SMU writes locked.");
                    default: return null;
                }
            }
        }

        public static string ModulePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "RyzenSMU.bin"); }
        }

        private static RyzenCpuKind DetectSupportedCpu(out GuardKind reason, out string text, out int famOut, out int modOut)
        {
            text = null;
            famOut = modOut = 0;
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Manufacturer, Caption, Name FROM Win32_Processor"))
                using (ManagementObjectCollection col = searcher.Get())
                {
                    foreach (ManagementBaseObject obj in col)
                    {
                        using (obj)
                        {
                            string mfg = (obj["Manufacturer"] as string ?? "").Trim();
                            string cap = (obj["Caption"] as string ?? "").Trim();
                            string name = (obj["Name"] as string ?? "").Trim();

                            if (mfg.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) < 0)
                            {
                                reason = GuardKind.NonAmd;
                                text = name;
                                return RyzenCpuKind.Unsupported;
                            }

                            Match m = Regex.Match(cap, @"Family\s+(\d+)\s+Model\s+(\d+)", RegexOptions.IgnoreCase);
                            if (!m.Success)
                            {
                                reason = GuardKind.ParseFailed;
                                text = cap;
                                return RyzenCpuKind.Unsupported;
                            }

                            int fam = int.Parse(m.Groups[1].Value);
                            int mod = int.Parse(m.Groups[2].Value);

                            // Socket AM5 V1:
                            //   Family 26 (0x1A) Model 64..79 (0x40..0x4F): Granite Ridge / Fire Range (e.g. Ryzen 9 9955HX = Fam 26 Mod 68)
                            //   Family 25 (0x19) Model 96..111 (0x60..0x6F): Raphael / Dragon Range (e.g. Ryzen 9 7945HX)
                            bool isFireOrGranite = (fam == 26 && mod >= 64 && mod <= 79);
                            bool isDragonOrRaphael = (fam == 25 && mod >= 96 && mod <= 111);

                            // Strix Point (Ryzen AI 300): Family 26 Model 32 / 36 (0x20 / 0x24), the exact models the
                            // signed RyzenSMU.bin maps to CPU_StrixPoint. Krackan / Strix Halo stay locked.
                            // Only on the Stealth A16 AI+: the 75 W cap and the power table offsets come from that laptop,
                            // and another model with this CPU could have a lower limit of its own.
                            if (fam == 26 && (mod == 32 || mod == 36) && IsStrixBoard(MsiUpdates.LocalBiosVersion()))
                            {
                                reason = GuardKind.None;
                                return RyzenCpuKind.StrixPoint;
                            }

                            if (isFireOrGranite || isDragonOrRaphael)
                            {
                                reason = GuardKind.None;
                                bool isMobileHx = Regex.IsMatch(name, @"\b\d{4}HX(3D)?\b", RegexOptions.IgnoreCase);
                                return isMobileHx ? RyzenCpuKind.MobileHxAm5 : RyzenCpuKind.DesktopAm5;
                            }

                            reason = GuardKind.UnsupportedModel;
                            text = name;
                            famOut = fam;
                            modOut = mod;
                            return RyzenCpuKind.Unsupported;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                reason = GuardKind.DetectFailed;
                text = ex.Message;
                return RyzenCpuKind.Unsupported;
            }

            reason = GuardKind.NoCpu;
            return RyzenCpuKind.Unsupported;
        }

        /// <summary>Laptops the Ryzen AI 300 tuning was tested on: Stealth A16 AI+ (MS-15FL, BIOS E15FL...).</summary>
        internal static bool IsStrixBoard(string bios)
        {
            return bios != null && bios.Trim().StartsWith("E15FL", StringComparison.OrdinalIgnoreCase);
        }

        public static string GetInstalledPawnIoVersion()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO"))
                {
                    if (key != null)
                    {
                        var ver = key.GetValue("DisplayVersion") as string;
                        if (!string.IsNullOrWhiteSpace(ver)) return ver;
                    }
                }
            }
            catch { }
            return null;
        }

        public static bool IsPawnIoInstalled()
        {
            return GetInstalledPawnIoVersion() != null;
        }

        public static bool HasModuleFile()
        {
            return File.Exists(ModulePath);
        }

        internal static byte[] ReadVerifiedModuleBytes(out string status)
        {
            string modPath = ModulePath;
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
                    string hex = ComputeSha256Hex(bytes);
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

        internal static string ComputeSha256Hex(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(data);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                    sb.Append(hash[i].ToString("X2"));
                return sb.ToString();
            }
        }

        internal static string ComputeSha256Hex(Stream stream)
        {
            stream.Position = 0;
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(stream);
                stream.Position = 0;
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                    sb.Append(hash[i].ToString("X2"));
                return sb.ToString();
            }
        }

        private static DirectorySecurity BuildStrictAdminDirAcl()
        {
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
            return sec;
        }

        private static byte[] DownloadBoundedHttps(string url, int maxBytes)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "M-Helper/1.0";
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;
            req.AllowAutoRedirect = true;
            req.MaximumAutomaticRedirections = 5;

            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                if (!string.Equals(resp.ResponseUri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(L.T("Refusing non-HTTPS redirect during download."));
                if (resp.ContentLength > maxBytes)
                    throw new InvalidOperationException(L.T("Remote file exceeds maximum allowed size."));

                using (Stream s = resp.GetResponseStream())
                using (var ms = new MemoryStream())
                {
                    byte[] buf = new byte[32768];
                    int total = 0;
                    int read;
                    while ((read = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        total += read;
                        if (total > maxBytes)
                            throw new InvalidOperationException(L.T("Downloaded stream exceeded maximum allowed size."));
                        ms.Write(buf, 0, read);
                    }
                    return ms.ToArray();
                }
            }
        }

        public static string InstallPawnIo(Action<string> onProgress)
        {
            // Stage under %ProgramFiles%\M-Helper\_stage_<guid> with an explicit Admin+SYSTEM-only DACL
            // so no non-admin process can create, replace, or modify the staged installer.
            string pfRoot = AppSettings.ProtectedConfigDir;
            string stagingDir = Path.Combine(pfRoot, "_pawnio_stage_" + Guid.NewGuid().ToString("N"));
            string stagedExe = Path.Combine(stagingDir, "PawnIO_setup.exe");

            try
            {
                AppSettings.EnsureProtectedConfigDirectory(pfRoot);

                // Sweep any stale staging folders older than 10 minutes
                try
                {
                    foreach (string oldDir in Directory.GetDirectories(pfRoot, "_pawnio_stage_*"))
                    {
                        if (!AppSettings.IsReparsePointOrSymlink(oldDir) &&
                            (DateTime.UtcNow - Directory.GetCreationTimeUtc(oldDir)).TotalMinutes > 10)
                        {
                            try { Directory.Delete(oldDir, true); } catch { }
                        }
                    }
                }
                catch { }

                DirectorySecurity stageAcl = BuildStrictAdminDirAcl();
                Directory.CreateDirectory(stagingDir, stageAcl);

                if (onProgress != null) onProgress(L.T("Downloading PawnIO v2.2.0 from GitHub..."));
                byte[] downloaded = DownloadBoundedHttps(PinnedPawnIoUrl, MaxInstallerBytes);

                // Write exclusively (FileShare.None) and flush to disk
                using (var writeStream = new FileStream(stagedExe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    writeStream.Write(downloaded, 0, downloaded.Length);
                    writeStream.Flush(true);
                }

                // Immediately acquire a FileShare.Read handle and hold it across SHA-256, WinVerifyTrust,
                // certificate pinning, and Process.Start so zero writes/renames are possible (zero TOCTOU).
                using (var readLock = new FileStream(stagedExe, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (onProgress != null) onProgress(L.T("Verifying SHA-256 & Authenticode certificate..."));
                    string actualSha = ComputeSha256Hex(readLock);
                    if (!string.Equals(actualSha, ExpectedPawnIoSetupSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        return L.F("Refusing to run PawnIO_setup.exe: SHA-256 mismatch ({0}).", actualSha);
                    }

                    string trustErr = AuthenticodeVerifier.VerifySignedBinary(
                        stagedExe,
                        readLock.SafeFileHandle.DangerousGetHandle(),
                        ExpectedPawnIoCertThumbprint,
                        ExpectedPawnIoSubjectToken);
                    if (trustErr != null)
                    {
                        return L.F("Refusing to run PawnIO_setup.exe: {0}", trustErr);
                    }

                    if (onProgress != null) onProgress(L.T("Installing WHQL-signed PawnIO v2.2.0 driver..."));
                    using (var p = Process.Start(new ProcessStartInfo(stagedExe, "-install -silent")
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false,
                        WorkingDirectory = stagingDir
                    }))
                    {
                        if (p == null) return L.T("Failed to launch PawnIO_setup.exe.");
                        if (!p.WaitForExit(60000))
                        {
                            try { p.Kill(); p.WaitForExit(2000); } catch { }
                            return L.T("PawnIO installer timed out.");
                        }
                        if (p.ExitCode != 0) return L.F("PawnIO installer exited with code {0}.", p.ExitCode);
                    }
                }

                return GetInstalledPawnIoVersion() != null
                    ? null
                    : L.T("Installer finished, but PawnIO was not detected yet. Try reopening Fans + Power.");
            }
            catch (Exception ex)
            {
                return L.F("PawnIO install failed: {0}", ex.Message);
            }
            finally
            {
                try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true); } catch { }
            }
        }

        public bool IsLoaded
        {
            get { return _device != null && !_device.IsInvalid && !_device.IsClosed; }
        }

        public bool EnsureLoaded(out string error)
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    error = L.T("SMU controller disposed.");
                    return false;
                }

                if (!IsCpuSupported)
                {
                    error = CpuGuardReason;
                    return false;
                }

                if (IsLoaded)
                {
                    if (_pciMutex == null) _pciMutex = OpenPciMutex();
                    if (_pciMutex == null)
                    {
                        error = L.T("Could not acquire Global\\Access_PCI synchronization mutex.");
                        return false;
                    }
                    error = null;
                    return true;
                }

                string modStatus;
                byte[] moduleBytes = ReadVerifiedModuleBytes(out modStatus);
                if (moduleBytes == null)
                {
                    error = L.F("RyzenSMU.bin verification failed ({0}); refusing to load into kernel driver.", modStatus);
                    return false;
                }

                if (_pciMutex == null) _pciMutex = OpenPciMutex();
                if (_pciMutex == null)
                {
                    error = L.T("Could not acquire Global\\Access_PCI synchronization mutex; SMU access aborted.");
                    return false;
                }

                IntPtr raw = CreateFile(DevicePathNew, GenericReadWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                if (raw == IntPtr.Zero || raw.ToInt64() == -1)
                {
                    raw = CreateFile(DevicePathOld, GenericReadWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                    if (raw == IntPtr.Zero || raw.ToInt64() == -1)
                    {
                        error = L.T("PawnIO driver not installed/running. Click 'Install PawnIO' to enable Ryzen CO & TDP tuning.");
                        return false;
                    }
                }

                uint returned;
                bool ok = DeviceIoControl(raw, IoctlLoadBinary, moduleBytes, (uint)moduleBytes.Length, null, 0, out returned, IntPtr.Zero);
                if (!ok)
                {
                    int err = Marshal.GetLastWin32Error();
                    CloseHandle(raw);
                    error = L.F("PawnIO failed to load RyzenSMU.bin (Win32 error {0}).", err);
                    return false;
                }

                _device = new SafeFileHandle(raw, true);
                error = null;
                return true;
            }
        }

        /// <summary>
        /// AMD's maximum operating temperature (Tjmax): 100 C on the mobile HX parts, 95 C on desktop AM5. Strix Point: 95 C,
        /// the firmware's own limit in every power table from a Stealth A16 AI+ (100 would raise it). Unticking the
        /// temperature limit sends this, since the limit otherwise stays until a restart: a mode switch doesn't reset it and
        /// the firmware's own value can't be read (the SMN HTC register doesn't show it).
        /// </summary>
        public int StockTempC { get { return _cpuKind == RyzenCpuKind.DesktopAm5 || _cpuKind == RyzenCpuKind.StrixPoint ? 95 : 100; } }

        public RyzenApplyResult ApplyTuning(int? coAllCore, int? tdpWatts, int? tempLimitC)
        {
            lock (_sync)
            {
                if (!coAllCore.HasValue && !tdpWatts.HasValue && !tempLimitC.HasValue)
                    return new RyzenApplyResult { Ok = false, Summary = L.T("No Ryzen SMU parameter specified.") };

                if (coAllCore.HasValue && (coAllCore.Value < MinCoForCpu || coAllCore.Value > MaxCo))
                    return new RyzenApplyResult { Ok = false, Summary = L.F("Curve Optimizer must be between {0} and {1}.", MinCoForCpu, MaxCo) };
                if (tdpWatts.HasValue && (tdpWatts.Value < MinTdpW || tdpWatts.Value > MaxTdpForCpu))
                    return new RyzenApplyResult { Ok = false, Summary = L.F("TDP limit must be between {0}W and {1}W.", MinTdpW, MaxTdpForCpu) };
                if (tempLimitC.HasValue && (tempLimitC.Value < MinTempC || tempLimitC.Value > MaxTempC) && tempLimitC.Value != StockTempC)
                    return new RyzenApplyResult { Ok = false, Summary = L.F("Temperature limit must be between {0}C and {1}C.", MinTempC, MaxTempC) };

                string err;
                if (TestWrite == null && !EnsureLoaded(out err))
                    return new RyzenApplyResult { Ok = false, Summary = err };

                if (_cpuKind == RyzenCpuKind.StrixPoint)
                    return ApplyStrixLocked(coAllCore, tdpWatts, tempLimitC);
                // Power table before any command (the table refresh is the only extra SMU message), then per-command status, then a 30 s trace for the report.
                var trace = new HxTrace { Started = DateTime.Now, Asked = DescribeAsk(coAllCore, tdpWatts, tempLimitC) };
                trace.Samples.Add(SamplePmTable(0));
                StopWatchLocked("stopped: a new Apply");
                bool tdpAccepted = false;

                var notes = new StringBuilder();
                bool anyOk = false;
                bool anyFail = false;
                bool anyWritten = false;   // crash guard: also counts single commands of a failed group

                if (coAllCore.HasValue)
                {
                    int co = coAllCore.Value;
                    uint arg = co < 0 ? (uint)(0x100000 + co) : (uint)co;
                    byte st = SendCommandLocked(RsmuAddrMsg, RsmuAddrRsp, RsmuAddrArg, CmdRsmuSetCoAll, arg);
                    // Only desktop Granite Ridge / Raphael list MP1 0x36 set-coall; Fire Range / Dragon Range HX do not.
                    if (st == 0xFE && _cpuKind == RyzenCpuKind.DesktopAm5)
                    {
                        st = SendCommandLocked(Mp1AddrMsg, Mp1AddrRsp, Mp1AddrArg, CmdMp1SetCoAll, arg);
                    }
                    if (MayHaveApplied(st)) anyWritten = true;
                    trace.Status.AppendFormat("CO 0x{0:X2}  ", st);

                    if (st == 1)
                    {
                        anyOk = true;
                        notes.AppendFormat("CO={0} ", co);
                    }
                    else
                    {
                        anyFail = true;
                        notes.AppendFormat("CO=ERR(0x{0:X2}) ", st);
                    }
                }

                if (tdpWatts.HasValue)
                {
                    uint mw = (uint)(tdpWatts.Value * 1000);
                    byte stStapm = SendCommandLocked(Mp1AddrMsg, Mp1AddrRsp, Mp1AddrArg, CmdMp1StapmLimit, mw);
                    byte stFast = SendCommandLocked(Mp1AddrMsg, Mp1AddrRsp, Mp1AddrArg, CmdMp1FastLimit, mw);
                    byte stSlow = SendCommandLocked(Mp1AddrMsg, Mp1AddrRsp, Mp1AddrArg, CmdMp1SlowLimit, mw);
                    byte stPpt = SendCommandLocked(RsmuAddrMsg, RsmuAddrRsp, RsmuAddrArg, CmdRsmuPptLimit, mw);
                    if (MayHaveApplied(stStapm) || MayHaveApplied(stFast) || MayHaveApplied(stSlow) || MayHaveApplied(stPpt)) anyWritten = true;
                    trace.Status.AppendFormat("STAPM 0x{0:X2}  Fast 0x{1:X2}  Slow 0x{2:X2}  PPT(RSMU) 0x{3:X2}  ", stStapm, stFast, stSlow, stPpt);

                    bool stapmAcceptable = stStapm == 1 || (_cpuKind == RyzenCpuKind.DesktopAm5 && stStapm == 0xFE);
                    bool allTdpOk = stapmAcceptable && stFast == 1 && stSlow == 1 && stPpt == 1;

                    if (allTdpOk)
                    {
                        anyOk = true;
                        tdpAccepted = true;
                        notes.AppendFormat("TDP={0}W ", tdpWatts.Value);
                    }
                    else
                    {
                        anyFail = true;
                        notes.AppendFormat("TDP=ERR(STAPM:0x{0:X2},Fast:0x{1:X2},Slow:0x{2:X2},PPT:0x{3:X2}) ", stStapm, stFast, stSlow, stPpt);
                    }
                }

                if (tempLimitC.HasValue)
                {
                    uint tc = (uint)tempLimitC.Value;
                    byte stTctl = SendCommandLocked(Mp1AddrMsg, Mp1AddrRsp, Mp1AddrArg, CmdMp1TctlTemp, tc);
                    byte stChtc = SendCommandLocked(RsmuAddrMsg, RsmuAddrRsp, RsmuAddrArg, CmdRsmuChtcTemp, tc);
                    if (MayHaveApplied(stTctl) || MayHaveApplied(stChtc)) anyWritten = true;
                    trace.Status.AppendFormat("Tctl 0x{0:X2}  cHTC(RSMU) 0x{1:X2}", stTctl, stChtc);

                    if (stTctl == 1 && stChtc == 1)
                    {
                        anyOk = true;
                        notes.AppendFormat("Temp={0}C ", tempLimitC.Value);
                    }
                    else
                    {
                        anyFail = true;
                        notes.AppendFormat("Temp=ERR(Tctl:0x{0:X2},cHTC:0x{1:X2}) ", stTctl, stChtc);
                    }
                }

                trace.Samples.Add(SamplePmTable(0));
                StartTrace(trace);
                if (tdpWatts.HasValue) StartLimitWatch(tdpWatts.Value, tdpAccepted, trace.Samples[trace.Samples.Count - 1]);

                return new RyzenApplyResult
                {
                    Ok = anyOk && !anyFail,
                    Summary = notes.ToString().Trim(),
                    AnythingApplied = anyWritten || anyOk
                };
            }
        }

        // 1 = accepted; 0xFF = failed or no answer (a timed-out command may still run). 0xFC-0xFE = rejected, nothing changed.
        private static bool MayHaveApplied(byte st)
        {
            return st == 1 || st == 0xFF;
        }

        // Report section: what the last Strix apply of this run did (null = none yet).
        private string _lastStrixApply;
        internal static Func<float[]> TestLimits = null; // test hook: STAPM, fast, slow, Tctl

        private RyzenApplyResult ApplyStrixLocked(int? coAllCore, int? tdpWatts, int? tempLimitC)
        {
            if (_pciMutex == null) _pciMutex = OpenPciMutex();
            bool locked = false;
            try
            {
                try { locked = _pciMutex != null && _pciMutex.WaitOne(1000); }
                catch (AbandonedMutexException) { locked = true; }
                if (!locked)
                    return new RyzenApplyResult { Ok = false, Summary = L.T("Another tool is using the CPU interface, so nothing was changed. Try again.") };
                return ApplyStrixGuarded(coAllCore, tdpWatts, tempLimitC);
            }
            finally
            {
                if (locked) { try { _pciMutex.ReleaseMutex(); } catch { } }
            }
        }

        private RyzenApplyResult ApplyStrixGuarded(int? coAllCore, int? tdpWatts, int? tempLimitC)
        {
            var log = new StringBuilder();
            log.AppendFormat("{0:HH:mm:ss} UTC asked: CO={1} TDP={2} Temp={3}", DateTime.UtcNow,
                coAllCore.HasValue ? coAllCore.Value.ToString() : "-", tdpWatts.HasValue ? tdpWatts.Value + "W" : "-", tempLimitC.HasValue ? tempLimitC.Value + "C" : "-");

            // Safety: the MP1 mailbox must pass RyzenAdj's service test before any tuning command is sent.
            if (!SmuSelfTestLocked(StrixMp1Msg, StrixMp1Rsp, StrixMp1Arg))
            {
                _lastStrixApply = log.Append(" | mailbox test FAILED, nothing sent").ToString();
                return new RyzenApplyResult { Ok = false, Summary = L.T("The CPU's tuning mailbox didn't pass the safety test, so nothing was changed.") };
            }

            StopStrixWatchLocked("new apply");
            float[] before = ReadStrixLimitsLocked();
            var notes = new StringBuilder();
            bool anyOk = false, anyFail = false, anyWritten = false;
            bool tdpAccepted = false, tempAccepted = false;

            if (tdpWatts.HasValue)
            {
                uint mw = (uint)(tdpWatts.Value * 1000);
                byte stStapm = SendCommandLocked(StrixMp1Msg, StrixMp1Rsp, StrixMp1Arg, StrixCmdStapm, mw);
                log.AppendFormat(" | STAPM 0x{0:X2}", stStapm);
                if (stStapm != 1)
                {
                    if (MayHaveApplied(stStapm)) anyWritten = true;
                    stStapm = SendCommandLocked(StrixPsmuMsg, StrixPsmuRsp, StrixPsmuArg, StrixPsmuCmdStapm, mw);
                    log.AppendFormat(" (PSMU 0x{0:X2})", stStapm);
                }
                byte stFast = SendCommandLocked(StrixMp1Msg, StrixMp1Rsp, StrixMp1Arg, StrixCmdFast, mw);
                byte stSlow = SendCommandLocked(StrixMp1Msg, StrixMp1Rsp, StrixMp1Arg, StrixCmdSlow, mw);
                log.AppendFormat(" fast 0x{0:X2} slow 0x{1:X2}", stFast, stSlow);
                if (MayHaveApplied(stStapm) || MayHaveApplied(stFast) || MayHaveApplied(stSlow)) anyWritten = true;
                if (stStapm == 1 && stFast == 1 && stSlow == 1) { anyOk = true; tdpAccepted = true; notes.AppendFormat("TDP={0}W ", tdpWatts.Value); }
                else { anyFail = true; notes.AppendFormat("TDP=ERR(STAPM:0x{0:X2},Fast:0x{1:X2},Slow:0x{2:X2}) ", stStapm, stFast, stSlow); }
            }

            if (tempLimitC.HasValue)
            {
                byte st = SendCommandLocked(StrixMp1Msg, StrixMp1Rsp, StrixMp1Arg, StrixCmdTctl, (uint)tempLimitC.Value);
                log.AppendFormat(" | Tctl 0x{0:X2}", st);
                if (MayHaveApplied(st)) anyWritten = true;
                if (st == 1) { anyOk = true; tempAccepted = true; notes.AppendFormat("Temp={0}C ", tempLimitC.Value); }
                else { anyFail = true; notes.AppendFormat("Temp=ERR(0x{0:X2}) ", st); }
            }

            if (coAllCore.HasValue)
            {
                int co = coAllCore.Value;
                uint arg = co < 0 ? (uint)(0x100000 + co) : (uint)co;
                byte st = SendCommandLocked(StrixMp1Msg, StrixMp1Rsp, StrixMp1Arg, StrixCmdCoAll, arg);
                log.AppendFormat(" | CO 0x{0:X2}", st);
                if (MayHaveApplied(st)) anyWritten = true;
                if (st == 1) { anyOk = true; notes.AppendFormat("CO={0} ", co); }
                else { anyFail = true; notes.AppendFormat("CO=ERR(0x{0:X2}) ", st); }
            }

            // Read the limits back: "accepted" isn't the same as "landed". CO can't be read back.
            float[] after = null;
            bool landed = true;
            if (anyWritten && (tdpWatts.HasValue || tempLimitC.HasValue))
            {
                for (int t = 0; t < 3; t++)
                {
                    Thread.Sleep(100);
                    float[] now = ReadStrixLimitsLocked();
                    if (now == null) continue;
                    after = now;
                    landed = (!tdpWatts.HasValue || (Near(now[0], tdpWatts.Value) && Near(now[1], tdpWatts.Value) && Near(now[2], tdpWatts.Value)))
                        && (!tempLimitC.HasValue || Near(now[3], tempLimitC.Value));
                    if (landed || anyFail) break;
                }
                if (after != null && !landed && !anyFail)
                {
                    anyFail = true;
                    notes.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "— CPU reports {0:0.#}/{1:0.#}/{2:0.#} W, {3:0.#}C ", after[0], after[1], after[2], after[3]);
                }
                else if (after == null && !anyFail) notes.Append("(not read back) ");
            }

            log.Append(" | limits before: ").Append(FormatLimits(before)).Append(" | after: ").Append(FormatLimits(after));
            _lastStrixApply = log.ToString();

            // The normal temperature (box unticked, Game mode end) needs no watch: the firmware puts back the same value.
            if (tempAccepted && tempLimitC.Value >= StockTempC) tempAccepted = false;
            if (tdpAccepted || tempAccepted)
                StartWatchLocked(tdpAccepted ? tdpWatts : null, tempAccepted ? tempLimitC : null, after ?? before);

            return new RyzenApplyResult { Ok = anyOk && !anyFail, Summary = notes.ToString().Trim(), AnythingApplied = anyWritten || anyOk };
        }

        private static bool Near(float a, int b) { return Math.Abs(a - b) < 0.6f; }

        // ---- Strix limit watch ----
        // On a Stealth A16 AI+ the stock limits came back within minutes of an accepted 35 W. After each accepted
        // power / temp limit the PM table is read every 250 ms; when a limit is HIGHER than the one asked
        // for, it is sent again. A lower limit (battery, Eco, firmware protection) is only logged, never raised.
        // CO is never re-sent. Every Strix apply replaces the watch; StopLimitWatch ends it.
        internal static int StrixWatchPeriodMs = 250;   // 1.0.16.2 used 5 s: the firmware puts 75 W back every few seconds, so 75 W ran up to 5 s each time
        private const int WatchMaxLog = 40;
        private const int WatchKeepFirst = 10;      // the first reset is the line that matters: never roll it out
        private const int WatchMaxReadFails = 120;  // about 30 s of unreadable tables: give up
        private const int WatchMaxMisses = 40;     // re-sent and still high right after, this many times in a row (~10 s): give up
        private Timer _watchTimer;
        private int? _watchTdp, _watchTemp;
        private DateTime _watchStartUtc;
        private int _watchChecks, _watchResends, _watchReadFails, _watchMisses, _watchStale, _watchAtLimit, _watchGood;
        private DateTime _watchLastReadUtc;
        private float[] _watchLast;
        private string _watchState;   // null = never started
        private readonly System.Collections.Generic.List<string> _watchLog = new System.Collections.Generic.List<string>();

        private void StopStrixWatchLocked(string why)
        {
            if (_watchTimer == null) return;
            _watchTimer.Dispose();
            _watchTimer = null;
            WatchNoteLocked("stopped: " + why);
            _watchState = "stopped (" + why + ")";
        }

        private void StartWatchLocked(int? tdp, int? temp, float[] now)
        {
            if (_disposed) return;
            _watchTdp = tdp;
            _watchTemp = temp;
            _watchStartUtc = DateTime.UtcNow;
            _watchChecks = _watchResends = _watchReadFails = _watchMisses = _watchStale = _watchAtLimit = _watchGood = 0;
            _watchLastReadUtc = DateTime.MinValue;
            _watchLast = now;
            _watchLog.Clear();
            _watchState = "active";
            WatchNoteLocked(string.Format("started, keeping {0}{1}; limits now {2}",
                tdp.HasValue ? tdp.Value + " W" : "", temp.HasValue ? (tdp.HasValue ? ", " : "") + temp.Value + " C" : "", FormatLimits(now)));
            _watchTimer = new Timer(WatchTick, null, StrixWatchPeriodMs, Timeout.Infinite);
        }

        private void WatchNoteLocked(string text)
        {
            if (_watchLog.Count >= WatchMaxLog) _watchLog.RemoveAt(WatchKeepFirst);
            TimeSpan t = DateTime.UtcNow - _watchStartUtc;
            _watchLog.Add(string.Format("{0:HH:mm:ss} (+{1}:{2:00}) {3}", DateTime.UtcNow, (int)t.TotalMinutes, t.Seconds, text));
        }

        private static bool IsStale(float[] a, float[] b)
        {
            return a != null && b != null && a.Length >= 7 && b.Length >= 7 && a[4] == b[4] && a[5] == b[5] && a[6] == b[6];
        }

        private static string Draw(float[] v)
        {
            return v == null || v.Length < 7 ? "" : string.Format(System.Globalization.CultureInfo.InvariantCulture, ", drawing {0:0.#} / {1:0.#} / {2:0.#} W", v[4], v[5], v[6]);
        }

        private static bool SameLimits(float[] a, float[] b)
        {
            if (a == null || b == null) return a == b;
            for (int i = 0; i < 4; i++) if (Math.Abs(a[i] - b[i]) >= 0.6f) return false;
            return true;
        }

        private void WatchTick(object state)
        {
            try
            {
                lock (_sync)
                {
                    if (_disposed || _watchTimer == null) return;
                    if (_pciMutex == null) _pciMutex = OpenPciMutex();
                    bool locked = false;
                    try
                    {
                        try { locked = _pciMutex != null && _pciMutex.WaitOne(1000); }
                        catch (AbandonedMutexException) { locked = true; }
                        if (!locked) return;   // another tool is busy: try at the next tick
                        WatchCheckLocked();
                    }
                    finally
                    {
                        if (locked) { try { _pciMutex.ReleaseMutex(); } catch { } }
                        if (_watchTimer != null) { try { _watchTimer.Change(StrixWatchPeriodMs, Timeout.Infinite); } catch (ObjectDisposedException) { } }
                    }
                }
            }
            catch { }
        }

        private void WatchCheckLocked()
        {
            _watchChecks++;
            float[] now = ReadStrixLimitsLocked();
            bool stale = now != null && IsStale(now, _watchLast);
            if (stale)
            {
                // A report on this laptop once got an old table from a "successful" refresh: the measured watts
                // never repeat bit for bit in a fresh one. Don't act on it.
                _watchStale++;
                if (_watchStale == 1) WatchNoteLocked("power table did not change since the last read (old data?)");
                now = null;
            }
            if (now == null)
            {
                _watchReadFails++;
                if (_watchReadFails == 1 && !stale) WatchNoteLocked("power table not readable");
                if (_watchReadFails >= WatchMaxReadFails) StopStrixWatchLocked(stale ? "power table gives old data" : "power table not readable");
                return;
            }
            _watchReadFails = 0;
            _watchLastReadUtc = DateTime.UtcNow;
            if (!SameLimits(now, _watchLast)) WatchNoteLocked("limits changed to " + FormatLimits(now) + Draw(now));
            _watchLast = now;

            _watchGood++;
            bool tdpHigh = _watchTdp.HasValue && (now[0] > _watchTdp.Value + 0.6f || now[1] > _watchTdp.Value + 0.6f || now[2] > _watchTdp.Value + 0.6f);
            bool tempHigh = _watchTemp.HasValue && now[3] > _watchTemp.Value + 0.6f;
            if (!tdpHigh && !tempHigh) { _watchAtLimit++; return; }

            if (!SmuSelfTestLocked(StrixMp1Msg, StrixMp1Rsp, StrixMp1Arg))
            {
                WatchNoteLocked("mailbox test FAILED, nothing sent");
                if (++_watchMisses >= WatchMaxMisses) StopStrixWatchLocked("mailbox test fails");
                return;
            }
            var sb = new StringBuilder("sent again:");
            if (tdpHigh)
            {
                uint mw = (uint)(_watchTdp.Value * 1000);
                byte s1 = SendCommandLocked(StrixMp1Msg, StrixMp1Rsp, StrixMp1Arg, StrixCmdStapm, mw);
                if (s1 != 1) s1 = SendCommandLocked(StrixPsmuMsg, StrixPsmuRsp, StrixPsmuArg, StrixPsmuCmdStapm, mw);
                byte s2 = SendCommandLocked(StrixMp1Msg, StrixMp1Rsp, StrixMp1Arg, StrixCmdFast, mw);
                byte s3 = SendCommandLocked(StrixMp1Msg, StrixMp1Rsp, StrixMp1Arg, StrixCmdSlow, mw);
                sb.AppendFormat(" {0} W (0x{1:X2} 0x{2:X2} 0x{3:X2})", _watchTdp.Value, s1, s2, s3);
            }
            if (tempHigh)
            {
                byte st = SendCommandLocked(StrixMp1Msg, StrixMp1Rsp, StrixMp1Arg, StrixCmdTctl, (uint)_watchTemp.Value);
                sb.AppendFormat(" {0} C (0x{1:X2})", _watchTemp.Value, st);
            }
            _watchResends++;
            Thread.Sleep(100);
            float[] back = ReadStrixLimitsLocked();
            if (back != null && IsStale(back, now)) { _watchStale++; sb.Append(" -> old table, not checked"); back = null; }
            else if (back != null) { _watchLast = back; sb.Append(" -> ").Append(FormatLimits(back)).Append(Draw(back)); }
            WatchNoteLocked(sb.ToString());
            bool stillHigh = back != null && ((_watchTdp.HasValue && (back[0] > _watchTdp.Value + 0.6f || back[1] > _watchTdp.Value + 0.6f || back[2] > _watchTdp.Value + 0.6f))
                || (_watchTemp.HasValue && back[3] > _watchTemp.Value + 0.6f));
            _watchMisses = stillHigh ? _watchMisses + 1 : 0;
            if (_watchMisses >= WatchMaxMisses) StopStrixWatchLocked("limits do not take");
        }

        private void WriteWatchReport(TextWriter w)
        {
            if (_watchState == null) { w.WriteLine("  Limit watch      : not started since M-Helper started"); return; }
            TimeSpan ran = DateTime.UtcNow - _watchStartUtc;
            w.WriteLine("  Limit watch      : {0}, keeping {1}{2} | checks {3}, sent again {4} times, old tables {5}, every {6} ms, running {7} s",
                _watchState, _watchTdp.HasValue ? _watchTdp.Value + " W" : "-", _watchTemp.HasValue ? " / " + _watchTemp.Value + " C" : "",
                _watchChecks, _watchResends, _watchStale, StrixWatchPeriodMs, (int)ran.TotalSeconds);
            w.WriteLine("  Limit watch held : at the asked limit in {0} of {1} good reads ({2:0} %)",
                _watchAtLimit, _watchGood, _watchGood == 0 ? 0.0 : 100.0 * _watchAtLimit / _watchGood);
            w.WriteLine("  Limit watch last : {0}{1}{2}", _watchLastReadUtc == DateTime.MinValue ? "no good read yet" : _watchLastReadUtc.ToString("HH:mm:ss") + " UTC ",
                _watchLastReadUtc == DateTime.MinValue ? "" : FormatLimits(_watchLast), _watchLastReadUtc == DateTime.MinValue ? "" : Draw(_watchLast));
            foreach (string line in _watchLog) w.WriteLine("    {0}", line);
        }

        private static string FormatLimits(float[] v)
        {
            return v == null ? "not read" : string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.#}/{1:0.#}/{2:0.#} W, {3:0.#} C", v[0], v[1], v[2], v[3]);
        }

        /// <summary>STAPM / fast / slow limits (W) and Tctl limit (C) from the PM table, then the measured STAPM / fast / slow W;
        /// null when it can't be read fresh.
        /// Only for tables 0x5D0009 and 0x5D000B (BIOS E15FLAMS.103 / .10C of a Stealth A16 AI+): both have
        /// 75 / 75 / 75 W and 95 C at 0x00 / 0x08 / 0x10 / 0x40 in real reports.</summary>
        private float[] ReadStrixLimitsLocked()
        {
            if (TestLimits != null) return TestLimits();
            long[] two = new long[2];
            if (!Execute("ioctl_resolve_pm_table", new long[0], two)) return null;
            uint ver = unchecked((uint)two[0]);
            if (ver != 0x005D0009u && ver != 0x005D000Bu) return null;
            bool fresh = false;
            int[] waitMs = { 10, 100, 0 };  // the first refresh often answers "busy" (Win32 1359)
            for (int t = 0; t < waitMs.Length && !fresh; t++)
            {
                fresh = Execute("ioctl_update_pm_table", new long[0], new long[0]);
                if (!fresh && waitMs[t] > 0) Thread.Sleep(waitMs[t]);
            }
            if (!fresh) return null;
            Thread.Sleep(20);
            long[] q = new long[512];
            if (!Execute("ioctl_read_pm_table", new long[0], q)) return null;
            byte[] raw = new byte[q.Length * 8];
            Buffer.BlockCopy(q, 0, raw, 0, raw.Length);
            float[] r = { BitConverter.ToSingle(raw, 0x00), BitConverter.ToSingle(raw, 0x08), BitConverter.ToSingle(raw, 0x10), BitConverter.ToSingle(raw, 0x40),
                BitConverter.ToSingle(raw, 0x04), BitConverter.ToSingle(raw, 0x0C), BitConverter.ToSingle(raw, 0x14) };   // + STAPM / fast / slow measured W
            for (int i = 0; i < 4; i++)
                if (float.IsNaN(r[i]) || r[i] < 1f || r[i] > 250f) return null;
            return r;
        }

        /// <summary>
        /// Read-only SMU diagnostics for the hardware report: module code name, SMU firmware version and the
        /// full PM table (the same table monitoring tools read: current power limits, temps, clocks).
        /// </summary>
        private void WriteStrixDiagnostics(TextWriter w)
        {
            lock (_sync)
            {
                string err;
                if (!EnsureLoaded(out err)) { w.WriteLine("  Unavailable: " + err); return; }
                if (_pciMutex == null) _pciMutex = OpenPciMutex();
                bool locked = false;
                try
                {
                    try { locked = _pciMutex != null && _pciMutex.WaitOne(1000); }
                    catch (AbandonedMutexException) { locked = true; }
                    if (!locked) { w.WriteLine("  Unavailable: another tool is using the CPU interface (Access_PCI busy)."); return; }

                    long[] one = new long[1];
                    if (Execute("ioctl_get_code_name", new long[0], one))
                    {
                        int idx = (int)one[0];
                        w.WriteLine("  Module code name : {0} ({1})", idx >= 0 && idx < ModuleCodeNames.Length ? ModuleCodeNames[idx] : "Undefined", idx);
                    }
                    else w.WriteLine("  Module code name : failed ({0})", _lastExecError);
                    w.WriteLine("  M-Helper CPU kind: {0}", _cpuKind);
                    if (Execute("ioctl_get_smu_version", new long[0], one))
                    {
                        uint v = unchecked((uint)one[0]);
                        w.WriteLine("  SMU firmware     : {0}.{1}.{2} (0x{3:X8})", (v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF, v);
                    }
                    else w.WriteLine("  SMU firmware     : failed ({0})", _lastExecError);

                    if (_cpuKind == RyzenCpuKind.StrixPoint)
                    {
                        w.WriteLine("  Last CPU tuning  : {0}", _lastStrixApply ?? "none since M-Helper started");
                        WriteWatchReport(w);
                    }

                    // Read-only peek at the mailbox registers (no command is sent).
                    var regs = new[] {
                        new { Name = "MP1 (Ryzen AI) rsp", Addr = StrixMp1Rsp }, new { Name = "MP1 (Ryzen AI) arg0", Addr = StrixMp1Arg },
                        new { Name = "PSMU (Ryzen AI) rsp", Addr = StrixPsmuRsp }, new { Name = "PSMU (Ryzen AI) arg0", Addr = StrixPsmuArg },
                        new { Name = "MP1 (Zen4 HX) rsp", Addr = Mp1AddrRsp }, new { Name = "RSMU (Zen4 HX) rsp", Addr = RsmuAddrRsp } };
                    foreach (var r in regs)
                    {
                        uint val;
                        if (Read32(r.Addr, out val)) w.WriteLine("  {0,-20}: 0x{1:X8}  (@0x{2:X})", r.Name, val, r.Addr);
                        else w.WriteLine("  {0,-20}: read failed ({1})", r.Name, _lastExecError);
                    }

                    // The check the tuning path runs before any command (RyzenAdj smu_service_test):
                    // arg0 scratch write + test message 0x1. Changes no CPU setting.
                    if (_cpuKind == RyzenCpuKind.StrixPoint)
                        w.WriteLine("  MP1 (Ryzen AI) test : {0}", SmuSelfTestLocked(StrixMp1Msg, StrixMp1Rsp, StrixMp1Arg) ? "OK" : "FAILED");

                    long[] two = new long[2];
                    if (!Execute("ioctl_resolve_pm_table", new long[0], two))
                    {
                        w.WriteLine("  PM table         : could not be located ({0})", _lastExecError);
                        return;
                    }
                    w.WriteLine("  PM table version : 0x{0:X8} (base 0x{1:X})", unchecked((uint)two[0]), two[1]);
                    bool fresh = false;
                    int[] moduleWaitMs = { 10, 100, 0 };
                    for (int t = 0; t < moduleWaitMs.Length && !fresh; t++)
                    {
                        fresh = Execute("ioctl_update_pm_table", new long[0], new long[0]);
                        if (!fresh)
                        {
                            w.WriteLine("  PM table refresh : module try {0} failed ({1})", t + 1, _lastExecError);
                            if (moduleWaitMs[t] > 0) Thread.Sleep(moduleWaitMs[t]);
                        }
                    }
                    if (!fresh)
                    {
                        // The module sends PSMU 0x65 with arg0 = 3; a Stealth A16 AI+ (SMU 93.4.0) answered
                        // 0xFD (Win32 1359). RyzenAdj sends arg0 = 0 on Strix Point and retries a 0xFD after
                        // 10 ms and 100 ms. Same here, with the raw SMU status of every attempt in the report.
                        if (_cpuKind == RyzenCpuKind.StrixPoint)
                        {
                            int[] waitMs = { 10, 100, 0 };
                            for (int t = 0; t < waitMs.Length && !fresh; t++)
                            {
                                byte st = SendCommandLocked(StrixPsmuMsg, StrixPsmuRsp, StrixPsmuArg, StrixPsmuCmdTransferTable, 0);
                                w.WriteLine("  PM table refresh : PSMU 0x65 arg0=0 try {0} -> 0x{1:X2}", t + 1, st);
                                fresh = st == 1;
                                if (!fresh && st != 0xFD) break;
                                if (!fresh && waitMs[t] > 0) Thread.Sleep(waitMs[t]);
                            }
                        }
                    }
                    Thread.Sleep(100);
                    if (!fresh) w.WriteLine("  PM table         : NOT refreshed; the values below may be old or empty");
                    long[] table = new long[512]; // 4 KB, the module maps one page
                    if (!Execute("ioctl_read_pm_table", new long[0], table))
                    {
                        w.WriteLine("  PM table         : read failed ({0})", _lastExecError);
                        return;
                    }
                    int last = table.Length - 1;
                    while (last > 0 && table[last] == 0) last--;
                    w.WriteLine("  PM table floats (offset: values; first {0} bytes, trailing zeros cut):", (last + 1) * 8);
                    for (int q = 0; q <= last; q += 4)
                    {
                        var sb = new StringBuilder();
                        sb.AppendFormat("    0x{0:X3}:", q * 8);
                        for (int k = q; k < q + 4 && k <= last; k++)
                        {
                            long qw = table[k];
                            float lo = BitConverter.ToSingle(BitConverter.GetBytes(unchecked((int)(qw & 0xFFFFFFFF))), 0);
                            float hi = BitConverter.ToSingle(BitConverter.GetBytes(unchecked((int)((qw >> 32) & 0xFFFFFFFF))), 0);
                            sb.Append(' ').Append(FormatPm(lo)).Append(' ').Append(FormatPm(hi));
                        }
                        w.WriteLine(sb.ToString());
                    }
                }
                finally
                {
                    if (locked) { try { _pciMutex.ReleaseMutex(); } catch { } }
                }
            }
        }

        /// <summary>RyzenAdj smu_service_test: arg0 must be writable/readable and test message 0x1 must answer OK (1).</summary>
        private bool SmuSelfTestLocked(uint msgAddr, uint rspAddr, uint argAddr)
        {
            uint back;
            if (!Write32(argAddr, 0x47) || !Read32(argAddr, out back) || back != 0x47) return false;
            return SendCommandLocked(msgAddr, rspAddr, argAddr, SmuTestMsg, 0x47) == 1;
        }

        private byte SendCommandLocked(uint msgAddr, uint rspAddr, uint argAddr, uint cmd, uint arg0)
        {
            if (_pciMutex == null) _pciMutex = OpenPciMutex();
            if (_pciMutex == null) return 0xFF;

            bool locked = false;
            try
            {
                try { locked = _pciMutex.WaitOne(500); }
                catch (AbandonedMutexException) { locked = true; }
                if (!locked) return 0xFF;

                // Best-effort drain in case a previous command was mid-flight.
                uint rsp;
                if (!Read32(rspAddr, out rsp)) return 0xFF;
                if (rsp == 0)
                {
                    WaitForResponse(rspAddr, out rsp);
                }

                if (!Write32(rspAddr, 0)) return 0xFF;

                for (uint i = 0; i < 6; i++)
                {
                    if (!Write32(argAddr + (i * 4), i == 0 ? arg0 : 0u)) return 0xFF;
                }

                if (!Write32(msgAddr, cmd)) return 0xFF;
                if (!WaitForResponse(rspAddr, out rsp)) return 0xFF;
                return rsp <= 0xFF ? (byte)rsp : (byte)0xFF;
            }
            catch
            {
                return 0xFF;
            }
            finally
            {
                if (locked && _pciMutex != null)
                {
                    try { _pciMutex.ReleaseMutex(); } catch { }
                }
            }
        }

        private bool WaitForResponse(uint rspReg, out uint value)
        {
            value = 0;
            for (ushort i = 0; i < PollLimit; i++)
            {
                if (Read32(rspReg, out value) && value != 0)
                    return true;
            }
            return false;
        }

        private bool Read32(uint reg, out uint value)
        {
            value = 0;
            if (TestRead != null) { uint? v = TestRead(reg); value = v ?? 0; return v.HasValue; }
            long[] outBuf = new long[1];
            if (!Execute("ioctl_read_smu_register", new long[] { unchecked((long)reg) }, outBuf))
                return false;
            value = unchecked((uint)outBuf[0]);
            return true;
        }

        private bool Write32(uint reg, uint value)
        {
            if (TestWrite != null) return TestWrite(reg, value);
            return Execute("ioctl_write_smu_register", new long[] { unchecked((long)reg), unchecked((long)value) }, new long[0]);
        }

        private string _lastExecError;

        private bool Execute(string fnName, long[] inArgs, long[] outArgs)
        {
            _lastExecError = null;
            if (!IsLoaded) { _lastExecError = "driver not loaded"; return false; }

            byte[] req = new byte[FunctionNameBytes + (inArgs.Length * 8)];
            byte[] nameBytes = Encoding.ASCII.GetBytes(fnName);
            Buffer.BlockCopy(nameBytes, 0, req, 0, Math.Min(FunctionNameBytes - 1, nameBytes.Length));
            if (inArgs.Length > 0)
                Buffer.BlockCopy(inArgs, 0, req, FunctionNameBytes, inArgs.Length * 8);

            // RyzenSMU.p declares DEFINE_IOCTL_SIZED(ioctl_write_smu_register, 2, 0),
            // which requires nOutBufferSize == 0 in kernel mode.
            byte[] resp = outArgs.Length > 0 ? new byte[outArgs.Length * 8] : null;
            uint respLen = resp != null ? (uint)resp.Length : 0u;
            uint returned;
            bool ok = DeviceIoControl(_device, IoctlExecuteFn, req, (uint)req.Length, resp, respLen, out returned, IntPtr.Zero);
            if (!ok) { _lastExecError = "Win32 error " + Marshal.GetLastWin32Error(); return false; }

            if (resp != null && outArgs.Length > 0)
            {
                if (returned < respLen) { _lastExecError = "short reply " + returned + "/" + respLen + " bytes"; return false; }
                Buffer.BlockCopy(resp, 0, outArgs, 0, outArgs.Length * 8);
            }
            return true;
        }

        // ---------------- Power table trace for the hardware report (read-only; from test build 1.0.27.1) ----------------
        // Crosshair A16 HX (8940HX): every command answers but HWiNFO shows the stock limits. This records
        // the PM table before Apply, right after it and once a second for 30 s, so the report shows
        // whether the limits never change, change and come back, or change and are not obeyed.

        private sealed class HxSample
        {
            public double Sec;
            public uint Version;
            public float[] T;
            public string Note;
        }

        private sealed class HxTrace
        {
            public DateTime Started;
            public string Asked;
            public readonly Stopwatch Clock = Stopwatch.StartNew();
            public readonly StringBuilder Status = new StringBuilder();
            public readonly System.Collections.Generic.List<HxSample> Samples = new System.Collections.Generic.List<HxSample>();
            public bool Done;
        }

        private const int TraceSeconds = 30;
        private const int TraceGridFloats = 96; // first 0x180 bytes: the limits sit at the start of every known AMD table
        private HxTrace _trace;
        private int _traceGen;

        private static string DescribeAsk(int? co, int? tdp, int? temp)
        {
            var sb = new StringBuilder();
            if (co.HasValue) sb.AppendFormat("CO {0}  ", co.Value);
            if (tdp.HasValue) sb.AppendFormat("TDP {0} W  ", tdp.Value);
            if (temp.HasValue) sb.AppendFormat("Temp {0} C", temp.Value);
            return sb.ToString().Trim();
        }

        /// <summary>Reads the PM table (caller holds _sync). Never sends a tuning command.</summary>
        private HxSample SamplePmTable(double sec)
        {
            var s = new HxSample { Sec = sec };
            if (!IsLoaded) { s.Note = "driver not loaded"; return s; }
            if (_pciMutex == null) _pciMutex = OpenPciMutex();
            bool locked = false;
            try
            {
                try { locked = _pciMutex != null && _pciMutex.WaitOne(1000); }
                catch (AbandonedMutexException) { locked = true; }
                if (!locked) { s.Note = "Access_PCI busy"; return s; }

                long[] two = new long[2];
                if (!Execute("ioctl_resolve_pm_table", new long[0], two)) { s.Note = "table not located (" + _lastExecError + ")"; return s; }
                s.Version = unchecked((uint)two[0]);
                bool fresh = false;
                int[] waitMs = { 10, 100, 0 };
                string refreshErr = null;
                for (int t = 0; t < waitMs.Length && !fresh; t++)
                {
                    fresh = Execute("ioctl_update_pm_table", new long[0], new long[0]);
                    if (!fresh)
                    {
                        refreshErr = _lastExecError;
                        if (waitMs[t] > 0)
                        {
                            // Don't hold the machine-wide PCI lock while waiting (HWiNFO and others need it too).
                            _pciMutex.ReleaseMutex(); locked = false;
                            Thread.Sleep(waitMs[t]);
                            try { locked = _pciMutex.WaitOne(1000); } catch (AbandonedMutexException) { locked = true; }
                            if (!locked) { s.Note = "Access_PCI busy"; return s; }
                        }
                    }
                }
                if (!fresh) s.Note = "NOT refreshed (" + refreshErr + "), values may be old";
                long[] q = new long[512]; // 4 KB, the module maps one page
                if (!Execute("ioctl_read_pm_table", new long[0], q)) { s.Note = "read failed (" + _lastExecError + ")"; return s; }
                var f = new float[q.Length * 2];
                for (int i = 0; i < q.Length; i++)
                {
                    f[2 * i] = BitConverter.ToSingle(BitConverter.GetBytes(unchecked((int)(q[i] & 0xFFFFFFFF))), 0);
                    f[2 * i + 1] = BitConverter.ToSingle(BitConverter.GetBytes(unchecked((int)((q[i] >> 32) & 0xFFFFFFFF))), 0);
                }
                s.T = f;
                return s;
            }
            catch (Exception ex)
            {
                s.Note = "error: " + ex.Message;
                return s;
            }
            finally
            {
                if (locked) { try { _pciMutex.ReleaseMutex(); } catch { } }
            }
        }

        private void StartTrace(HxTrace trace)
        {
            trace.Samples[0].Sec = 0;
            trace.Samples[trace.Samples.Count - 1].Sec = trace.Clock.Elapsed.TotalSeconds;
            _trace = trace;
            int gen = ++_traceGen;
            var th = new Thread(() =>
            {
                for (int i = 1; i <= TraceSeconds; i++)
                {
                    Thread.Sleep(1000);
                    lock (_sync)
                    {
                        if (_disposed || gen != _traceGen) return;
                        trace.Samples.Add(SamplePmTable(trace.Clock.Elapsed.TotalSeconds));
                    }
                }
                lock (_sync) { trace.Done = true; }
            });
            th.IsBackground = true;
            th.Name = "HX power table trace";
            th.Start();
        }

        // ---------------- Limit watch: re-sends the power limit when the firmware puts its own back (issue #7) ----------------
        // 1.0.27.1 showed on the Crosshair A16 HX (8940HX) that STAPM / fast / slow (table 0x000 / 0x008 / 0x010) take
        // the asked value, then go back to stock within 1-2 s (1.0.27.3: again and again, every ~2 s). Until stopped this reads the table every 250 ms,
        // sends the same four TDP commands again when a limit is above the asked value, and logs how long each one held.
        // Lower limits (battery, Eco) are left alone. Temperature and CO are never sent again.

        private sealed class HxWatch
        {
            public DateTime Started;
            public int AskedW;
            public readonly Stopwatch Clock = Stopwatch.StartNew();
            public float[] ResetSet;
            public int Used, AtLimit, Above, Below, Unread, Stale, Resends, ResendFails;
            public double LastSendSec;
            public readonly System.Collections.Generic.List<double> Held = new System.Collections.Generic.List<double>();
            public readonly System.Collections.Generic.List<string> Head = new System.Collections.Generic.List<string>();
            public readonly System.Collections.Generic.Queue<string> Tail = new System.Collections.Generic.Queue<string>();
            public int TailDropped;
            public string NotStarted;
            public string StopReason;
            public double StoppedAt;
        }

        private const int WatchPeriodMs = 250;
        private const int WatchUnreadableSec = 30;
        private const int WatchHeldKeep = 100000;
        private const int WatchLogHead = 30;
        private const int WatchLogTail = 15;
        private HxWatch _watch;
        private int _watchGen;

        private static void WatchLog(HxWatch w, string line)
        {
            if (w.Head.Count < WatchLogHead) { w.Head.Add(line); return; }
            w.Tail.Enqueue(line);
            if (w.Tail.Count > WatchLogTail) { w.Tail.Dequeue(); w.TailDropped++; }
        }

        /// <summary>Stops the limit watch (mode switch, "nothing ticked" Apply). Safe to call any time.</summary>
        public void StopLimitWatch(string reason)
        {
            lock (_sync) { StopWatchLocked(reason); StopStrixWatchLocked(reason); }
        }

        private void StopWatchLocked(string reason)
        {
            _watchGen++;
            HxWatch w = _watch;
            if (w != null && w.StopReason == null) { w.StopReason = reason; w.StoppedAt = w.Clock.Elapsed.TotalSeconds; }
        }

        private static bool Near(float v, float target) { return Math.Abs(v - target) <= 0.5f; }

        private void StartLimitWatch(int askedW, bool accepted, HxSample after)
        {
            var w = new HxWatch { Started = DateTime.Now, AskedW = askedW };
            _watch = w;
            float a = askedW;
            if (!accepted) w.NotStarted = "the TDP commands were not all accepted";
            else if (after == null || after.T == null || after.Note != null) w.NotStarted = "the table could not be read right after Apply";
            else if (!Near(after.T[0], a) || !Near(after.T[2], a) || !Near(after.T[4], a))
                w.NotStarted = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "the table right after Apply does not show {0} W at 0x000 / 0x008 / 0x010 ({1:0.#} / {2:0.#} / {3:0.#})", askedW, after.T[0], after.T[2], after.T[4]);
            if (w.NotStarted != null) { w.StopReason = "not started: " + w.NotStarted; return; }

            int gen = ++_watchGen;
            var th = new Thread(() => RunLimitWatch(w, gen));
            th.IsBackground = true;
            th.Name = "HX limit watch";
            th.Start();
        }

        private void RunLimitWatch(HxWatch w, int gen)
        {
            float asked = w.AskedW;
            uint mw = (uint)(w.AskedW * 1000);
            float[] prev = null;
            int failRow = 0;
            double badSince = -1, lastTick = 0;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            while (true)
            {
                Thread.Sleep(WatchPeriodMs);
                lock (_sync)
                {
                    if (gen != _watchGen) return; // StopWatchLocked already set the reason (new Apply, mode switch, Dispose)
                    double t = w.Clock.Elapsed.TotalSeconds;
                    if (t - lastTick > 5) WatchLog(w, string.Format(inv, "{0,7:0.00} s  no check for {1:0} s (sleep?)", t, t - lastTick));
                    lastTick = t;

                    HxSample s = SamplePmTable(t);
                    if (s.T == null || s.Note != null)
                    {
                        w.Unread++;
                        if (badSince < 0) badSince = t;
                        if (t - badSince >= WatchUnreadableSec) { w.StopReason = "stopped: table unreadable for " + WatchUnreadableSec + " s (" + (s.Note ?? "?") + ")"; w.StoppedAt = t; return; }
                        continue;
                    }
                    badSince = -1;
                    // Same measured power values bit for bit as last time = an old table: don't act on it.
                    if (prev != null && prev[1] == s.T[1] && prev[3] == s.T[3] && prev[5] == s.T[5]) { w.Stale++; continue; }
                    prev = s.T;
                    w.Used++;

                    float st = s.T[0], fa = s.T[2], sl = s.T[4];
                    bool above = st > asked + 0.5f || fa > asked + 0.5f || sl > asked + 0.5f;
                    if (!above)
                    {
                        if (st < asked - 0.5f || fa < asked - 0.5f || sl < asked - 0.5f) w.Below++; else w.AtLimit++;
                        continue;
                    }
                    w.Above++;

                    // Per limit: a read can catch the firmware half way (50 / 35 / 35), or one re-send may not take.
                    // A limit above ours is stored the first time; only a later one far from its own stored value means another mode.
                    if (w.ResetSet == null) w.ResetSet = new[] { float.NaN, float.NaN, float.NaN };
                    float[] cur = { st, fa, sl };
                    bool otherSet = false;
                    for (int k = 0; k < 3; k++)
                    {
                        if (cur[k] <= asked + 0.5f) continue;
                        if (float.IsNaN(w.ResetSet[k])) w.ResetSet[k] = cur[k];
                        else if (Math.Abs(cur[k] - w.ResetSet[k]) > 3f) otherSet = true;
                    }
                    if (otherSet)
                    {
                        WatchLog(w, string.Format(inv, "{0,7:0.00} s  limits now {1:0.#} / {2:0.#} / {3:0.#} W, not the {4:0.#} / {5:0.#} / {6:0.#} W seen before: not sent again",
                            t, st, fa, sl, w.ResetSet[0], w.ResetSet[1], w.ResetSet[2]));
                        w.StopReason = "stopped: the limits went to another set (mode switch?)"; w.StoppedAt = t; return;
                    }

                    double held = t - w.LastSendSec;
                    if (w.Held.Count < WatchHeldKeep) w.Held.Add(held);
                    byte b1 = SendCommandLocked(Mp1AddrMsg, Mp1AddrRsp, Mp1AddrArg, CmdMp1StapmLimit, mw);
                    byte b2 = SendCommandLocked(Mp1AddrMsg, Mp1AddrRsp, Mp1AddrArg, CmdMp1FastLimit, mw);
                    byte b3 = SendCommandLocked(Mp1AddrMsg, Mp1AddrRsp, Mp1AddrArg, CmdMp1SlowLimit, mw);
                    byte b4 = SendCommandLocked(RsmuAddrMsg, RsmuAddrRsp, RsmuAddrArg, CmdRsmuPptLimit, mw);
                    w.LastSendSec = w.Clock.Elapsed.TotalSeconds;
                    w.Resends++;
                    // Same rule as ApplyTuning: desktop AM5 answers 0xFE to the STAPM command and that is fine.
                    bool ok = (b1 == 1 || (_cpuKind == RyzenCpuKind.DesktopAm5 && b1 == 0xFE)) && b2 == 1 && b3 == 1 && b4 == 1;
                    WatchLog(w, string.Format(inv, "{0,7:0.00} s  back to {1:0.#} / {2:0.#} / {3:0.#} W after {4:0.00} s; sent again: {5:X2} {6:X2} {7:X2} {8:X2}",
                        t, st, fa, sl, held, b1, b2, b3, b4));
                    if (!ok)
                    {
                        w.ResendFails++;
                        if (++failRow >= 3) { w.StopReason = "stopped: sending again was refused 3 times in a row"; w.StoppedAt = w.LastSendSec; return; }
                    }
                    else failRow = 0;
                }
            }
        }

        private void WriteWatch(TextWriter tw)
        {
            HxWatch w = _watch;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            tw.WriteLine();
            if (w == null) { tw.WriteLine("  Limit watch      : no Apply with a TDP limit since M-Helper started"); return; }
            string state = w.StopReason ?? string.Format(inv, "running for {0:0} s", w.Clock.Elapsed.TotalSeconds);
            string at = w.StopReason != null && w.NotStarted == null ? string.Format(inv, " at {0:0.0} s", w.StoppedAt) : "";
            tw.WriteLine("  Limit watch      : {0:HH:mm:ss}  TDP {1} W, table every {2} ms until stopped; {3}{4}", w.Started, w.AskedW, WatchPeriodMs, state, at);
            if (w.NotStarted != null) return;
            int seen = w.AtLimit + w.Above + w.Below;
            tw.WriteLine("  Table reads      : {0} used: at {1} W {2} ({3}), above = reset {4}, below {5}; unreadable {6}, unchanged (skipped) {7}",
                w.Used, w.AskedW, w.AtLimit, seen > 0 ? (100.0 * w.AtLimit / seen).ToString("0", inv) + " %" : "-", w.Above, w.Below, w.Unread, w.Stale);
            if (w.ResetSet != null)
                tw.WriteLine("  Reset to         : {0} / {1} / {2} W (0x000 / 0x008 / 0x010; - = never above {3} W)",
                    float.IsNaN(w.ResetSet[0]) ? "-" : w.ResetSet[0].ToString("0.#", inv), float.IsNaN(w.ResetSet[1]) ? "-" : w.ResetSet[1].ToString("0.#", inv),
                    float.IsNaN(w.ResetSet[2]) ? "-" : w.ResetSet[2].ToString("0.#", inv), w.AskedW);
            if (w.Held.Count > 0)
            {
                var h = new System.Collections.Generic.List<double>(w.Held);
                h.Sort();
                double sum = 0;
                foreach (double d in h) sum += d;
                tw.WriteLine("  Resets           : {0} (sending again refused {1}); held min {2:0.00} s, median {3:0.00} s, average {4:0.00} s, max {5:0.00} s",
                    w.Held.Count, w.ResendFails, h[0], h[h.Count / 2], sum / h.Count, h[h.Count - 1]);
            }
            else tw.WriteLine("  Resets           : none seen");
            if (w.Head.Count > 0)
            {
                tw.WriteLine("  Watch log (seconds after Apply):");
                foreach (string l in w.Head) tw.WriteLine("    " + l);
                if (w.TailDropped > 0) tw.WriteLine("    ... {0} lines left out ...", w.TailDropped);
                foreach (string l in w.Tail) tw.WriteLine("    " + l);
            }
        }

        private static readonly string[] ModuleCodeNames = {
            "Colfax", "Renoir", "Picasso", "Matisse", "Threadripper", "CastlePeak", "RavenRidge", "RavenRidge2", "SummitRidge",
            "PinnacleRidge", "Rembrandt", "Vermeer", "Vangogh", "Cezanne", "Milan", "Dali", "Raphael", "GraniteRidge", "Naples",
            "FireFlight", "Rome", "Chagall", "Lucienne", "Phoenix", "Phoenix2", "Mendocino", "Genoa", "StormPeak", "DragonRange",
            "Mero", "HawkPoint", "StrixPoint", "StrixHalo", "KrackanPoint", "KrackanPoint2", "Turin", "TurinD", "Bergamo",
            "ShimadaPeak", "Carrizo", "BristolRidge", "StoneyRidge" };

        private static string FormatPm(float f)
        {
            if (float.IsNaN(f) || float.IsInfinity(f) || Math.Abs(f) > 1e7f) return "     n/a";
            return f.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture).PadLeft(8);
        }

        private static bool SameTable(float[] a, float[] b)
        {
            if (a == null || b == null) return false;
            for (int i = 0; i < a.Length; i++) if (BitConverter.ToInt32(BitConverter.GetBytes(a[i]), 0) != BitConverter.ToInt32(BitConverter.GetBytes(b[i]), 0)) return false;
            return true;
        }

        private static void WriteTable(TextWriter w, float[] t)
        {
            int last = t.Length - 1;
            while (last > 0 && t[last] == 0f) last--;
            for (int i = 0; i <= last; i += 8)
            {
                var sb = new StringBuilder();
                sb.AppendFormat("    0x{0:X3}:", i * 4);
                for (int k = i; k < i + 8 && k <= last; k++) sb.Append(' ').Append(FormatPm(t[k]));
                w.WriteLine(sb.ToString());
            }
        }

        /// <summary>Read-only report section: module code name, SMU firmware, the power table now, and the last Apply's trace.</summary>
        public void WriteDiagnostics(TextWriter w)
        {
            lock (_sync)
            {
                if (_cpuKind == RyzenCpuKind.StrixPoint) { WriteStrixDiagnostics(w); return; }   // own table layout, mailbox and watch
                string err;
                if (!EnsureLoaded(out err)) { w.WriteLine("  Unavailable: " + err); return; }

                long[] one = new long[1];
                if (Execute("ioctl_get_code_name", new long[0], one))
                {
                    int idx = (int)one[0];
                    w.WriteLine("  Module code name : {0} ({1})", idx >= 0 && idx < ModuleCodeNames.Length ? ModuleCodeNames[idx] : "Undefined", idx);
                }
                else w.WriteLine("  Module code name : failed ({0})", _lastExecError);
                w.WriteLine("  M-Helper CPU kind: {0}", _cpuKind);
                if (Execute("ioctl_get_smu_version", new long[0], one))
                {
                    uint v = unchecked((uint)one[0]);
                    w.WriteLine("  SMU firmware     : {0}.{1}.{2} (0x{3:X8})", (v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF, v);
                }
                else w.WriteLine("  SMU firmware     : failed ({0})", _lastExecError);

                HxSample now = SamplePmTable(0);
                w.WriteLine("  PM table version : 0x{0:X8}{1}", now.Version, now.Note != null ? "  (" + now.Note + ")" : "");

                HxTrace tr = _trace;
                w.WriteLine();
                if (tr == null)
                {
                    w.WriteLine("  Last Apply       : none since M-Helper started");
                }
                else
                {
                    w.WriteLine("  Last Apply       : {0:HH:mm:ss}  asked: {1}", tr.Started, tr.Asked);
                    w.WriteLine("  SMU answers      : {0}  (0x01 = accepted)", tr.Status.ToString().Trim());
                    w.WriteLine("  Samples          : {0}{1}", tr.Samples.Count, tr.Done ? "" : " (trace still running)");
                    for (int i = 0; i < tr.Samples.Count; i++)
                    {
                        HxSample s = tr.Samples[i];
                        string note = s.Note;
                        if (i > 0 && SameTable(s.T, tr.Samples[i - 1].T)) note = (note != null ? note + "; " : "") + "identical to the previous sample";
                        if (note != null) w.WriteLine("    sample {0} at {1:0.0} s: {2}", i, s.Sec, note);
                    }

                    // Grid: before, right after, then about +1, 2, 3, 5, 10, 20, 30 s.
                    int[] want = { 0, 1, 2, 3, 4, 6, 11, 21, 31 };
                    var cols = new System.Collections.Generic.List<HxSample>();
                    foreach (int k in want) if (k < tr.Samples.Count && tr.Samples[k].T != null) cols.Add(tr.Samples[k]);
                    bool haveBefore = tr.Samples.Count > 0 && tr.Samples[0].T != null;
                    if (cols.Count > 0)
                    {
                        w.WriteLine("  Power table over time (first {0} values; columns = seconds after Apply started):", TraceGridFloats);
                        var hdr = new StringBuilder("    offset ");
                        for (int c = 0; c < cols.Count; c++) hdr.Append(c == 0 && haveBefore ? "  before" : ("  " + cols[c].Sec.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "s").PadLeft(8));
                        w.WriteLine(hdr.ToString());
                        for (int i = 0; i < TraceGridFloats; i++)
                        {
                            var sb = new StringBuilder();
                            sb.AppendFormat("    0x{0:X3}  ", i * 4);
                            foreach (HxSample s in cols) sb.Append(' ').Append(FormatPm(s.T[i]));
                            w.WriteLine(sb.ToString());
                        }
                        if (haveBefore)
                        {
                            w.WriteLine("  Full table before Apply:");
                            WriteTable(w, cols[0].T);
                        }
                        else w.WriteLine("  (no table before Apply)");
                    }
                }

                WriteWatch(w);

                if (now.T != null)
                {
                    w.WriteLine("  Full table now (report time):");
                    WriteTable(w, now.T);
                }
            }
        }

        private static Mutex OpenPciMutex()
        {
            try
            {
                return Mutex.OpenExisting(PciMutexName);
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                try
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
                    bool created;
                    return new Mutex(false, PciMutexName, out created, sec);
                }
                catch
                {
                    try { return Mutex.OpenExisting(PciMutexName); }
                    catch { return null; }
                }
            }
            catch
            {
                return null;
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                if (_watchTimer != null) { _watchTimer.Dispose(); _watchTimer = null; }
                _disposed = true;
                _traceGen++;
                StopWatchLocked("stopped: M-Helper closed");
                if (_device != null) { _device.Dispose(); _device = null; }
                if (_pciMutex != null) { _pciMutex.Close(); _pciMutex = null; }
            }
        }
    }

    internal static class AuthenticodeVerifier
    {
        private static readonly Guid WintrustActionGenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WinTrustFileInfo
        {
            public uint cbStruct;
            public IntPtr pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WinTrustData
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, ref WinTrustData pWVTData);

        public static string VerifySignedBinary(string filePath, IntPtr openFileHandle, string expectedThumbprint, string expectedSubjectToken)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                return L.T("Installer binary is missing.");

            IntPtr pathPtr = Marshal.StringToCoTaskMemUni(filePath);
            IntPtr fileInfoPtr = IntPtr.Zero;
            try
            {
                var fileInfo = new WinTrustFileInfo
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WinTrustFileInfo)),
                    pcwszFilePath = pathPtr,
                    hFile = openFileHandle,
                    pgKnownSubject = IntPtr.Zero
                };

                fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(WinTrustFileInfo)));
                Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

                var data = new WinTrustData
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WinTrustData)),
                    dwUIChoice = 2,          // WTD_UI_NONE
                    fdwRevocationChecks = 0, // WTD_REVOKE_NONE
                    dwUnionChoice = 1,       // WTD_CHOICE_FILE
                    pFile = fileInfoPtr,
                    dwStateAction = 1,       // WTD_STATEACTION_VERIFY
                    dwProvFlags = 0x00000010 // WTD_REVOCATION_CHECK_NONE
                };

                int hr;
                try
                {
                    hr = WinVerifyTrust(new IntPtr(-1), WintrustActionGenericVerifyV2, ref data);
                }
                finally
                {
                    data.dwStateAction = 2;  // WTD_STATEACTION_CLOSE
                    WinVerifyTrust(new IntPtr(-1), WintrustActionGenericVerifyV2, ref data);
                }

                if (hr != 0)
                    return L.F("Authenticode WinVerifyTrust failed (0x{0:X8}).", hr);

                X509Certificate rawCert = X509Certificate.CreateFromSignedFile(filePath);
                try
                {
                    var cert2 = new X509Certificate2(rawCert);
                    try
                    {
                        string thumb = (cert2.Thumbprint ?? "").Trim();
                        string subj = cert2.Subject ?? "";
                        if (!string.Equals(thumb, expectedThumbprint, StringComparison.OrdinalIgnoreCase))
                            return L.F("Unexpected signer certificate thumbprint ({0}).", thumb);
                        if (subj.IndexOf(expectedSubjectToken, StringComparison.OrdinalIgnoreCase) < 0)
                            return L.F("Unexpected signer subject ({0}).", subj);
                    }
                    finally
                    {
                        cert2.Reset();
                    }
                }
                finally
                {
                    rawCert.Reset();
                }

                return null;
            }
            catch (Exception ex)
            {
                return L.F("Signature verification error: {0}", ex.Message);
            }
            finally
            {
                if (fileInfoPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fileInfoPtr);
                if (pathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(pathPtr);
            }
        }
    }
}
