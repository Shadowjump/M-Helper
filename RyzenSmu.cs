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
        DesktopAm5 = 2   // Granite Ridge / Raphael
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

        public RyzenApplyResult ApplyTuning(int? coAllCore, int? tdpWatts, int? tempLimitC)
        {
            lock (_sync)
            {
                if (!coAllCore.HasValue && !tdpWatts.HasValue && !tempLimitC.HasValue)
                    return new RyzenApplyResult { Ok = false, Summary = L.T("No Ryzen SMU parameter specified.") };

                if (coAllCore.HasValue && (coAllCore.Value < MinCo || coAllCore.Value > MaxCo))
                    return new RyzenApplyResult { Ok = false, Summary = L.F("Curve Optimizer must be between {0} and {1}.", MinCo, MaxCo) };
                if (tdpWatts.HasValue && (tdpWatts.Value < MinTdpW || tdpWatts.Value > MaxTdpW))
                    return new RyzenApplyResult { Ok = false, Summary = L.F("TDP limit must be between {0}W and {1}W.", MinTdpW, MaxTdpW) };
                if (tempLimitC.HasValue && (tempLimitC.Value < MinTempC || tempLimitC.Value > MaxTempC))
                    return new RyzenApplyResult { Ok = false, Summary = L.F("Temperature limit must be between {0}C and {1}C.", MinTempC, MaxTempC) };

                string err;
                if (!EnsureLoaded(out err))
                    return new RyzenApplyResult { Ok = false, Summary = err };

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

                    bool stapmAcceptable = stStapm == 1 || (_cpuKind == RyzenCpuKind.DesktopAm5 && stStapm == 0xFE);
                    bool allTdpOk = stapmAcceptable && stFast == 1 && stSlow == 1 && stPpt == 1;

                    if (allTdpOk)
                    {
                        anyOk = true;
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
            long[] outBuf = new long[1];
            if (!Execute("ioctl_read_smu_register", new long[] { unchecked((long)reg) }, outBuf))
                return false;
            value = unchecked((uint)outBuf[0]);
            return true;
        }

        private bool Write32(uint reg, uint value)
        {
            return Execute("ioctl_write_smu_register", new long[] { unchecked((long)reg), unchecked((long)value) }, new long[0]);
        }

        private bool Execute(string fnName, long[] inArgs, long[] outArgs)
        {
            if (!IsLoaded) return false;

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
            if (!ok) return false;

            if (resp != null && outArgs.Length > 0)
            {
                if (returned < respLen) return false;
                Buffer.BlockCopy(resp, 0, outArgs, 0, outArgs.Length * 8);
            }
            return true;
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
                _disposed = true;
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
