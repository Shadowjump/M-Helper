using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using MHelper;

namespace MHelper.Hardware
{
    public enum FirmwareGpuMode
    {
        Hybrid = 0,
        Discrete = 1,
        Integrated = 2
    }

    public sealed class FirmwareGpuInfo
    {
        public FirmwareGpuMode Current;
        public FirmwareGpuMode Requested;
        public bool SwitchSupported;
        public bool IntegratedSupported;
        public bool DiscreteSupported;
        public byte RawByte5;
        public int VariableLength;
        public uint Attributes;

        /// <summary>
        /// Mode read from EC 0x2E bit 6, only when the variable is unused (byte 5 = 0x00) and EC 0x2F bit 6 says the
        /// laptop has a MUX. Display only: nothing is ever written from it. Null when not read.
        /// Seen on the Alpha 17 C7VG: 0x19 Hybrid / 0x59 Discrete (12-12); the A18 in Discrete has the bit set too.
        /// </summary>
        public FirmwareGpuMode? EcMode;

        public bool SwitchPending { get { return Requested != Current; } }
    }

    /// <summary>
    /// MSI firmware GPU MUX switch via UEFI variable MsiDCVarData + EC handshake (0xD1 / 0xBE).
    /// Polls EC 0xD1 bit 1 for acknowledgement, commits 0xBE via read-modify-write,
    /// and rolls back both EC 0xD1 and MsiDCVarData on timeout or failure.
    /// Requires a full cold-boot shutdown for firmware to reroute the display MUX.
    /// </summary>
    public static class FirmwareGpuSwitch
    {
        private const string VariableName = "MsiDCVarData";
        private const string VariableGuid = "{DD96BAAF-145E-4F56-B1CF-193256298E99}";
        private const int ModeByte = 5;
        private const int ExpectedLength = 20;
        private const int ExpectedLengthLong = 21;   // Katana 15 HX B14WFK (#22): same first 20 bytes + one more, written back as read
        private const uint ExpectedAttributes = 0x00000007;
        private const int ErrorInsufficientBuffer = 122;
        private const int EcAckPollIntervalMs = 100;
        private const int EcAckMaxPolls = 25; // 2.5s timeout

        private static readonly object Gate = new object();
        private static readonly object PrivilegeGate = new object();
        private static bool _privilegeEnabled;

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct TokenPrivileges
        {
            public uint Count;
            public long Luid;
            public uint Attributes;
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool LookupPrivilegeValue(string system, string name, out long luid);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokenPrivileges state, int length, IntPtr previous, IntPtr returnLength);

        [DllImport("kernel32.dll")]
        private static extern void SetLastError(uint dwErrCode);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFirmwareEnvironmentVariableExW(string name, string guid, byte[] buffer, uint size, out uint attributes);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetFirmwareEnvironmentVariableExW(string name, string guid, byte[] value, uint size, uint attributes);

        public static FirmwareGpuInfo Read(out string error)
        {
            uint attrs;
            byte[] data = ReadVariable(out attrs, out error);
            if (data == null) return null;

            byte b = data[ModeByte];
            return new FirmwareGpuInfo
            {
                Current = (FirmwareGpuMode)((b >> 2) & 0x03),
                Requested = (FirmwareGpuMode)(b & 0x03),
                SwitchSupported = (b & 0x10) != 0,
                IntegratedSupported = (b & 0x20) != 0,
                DiscreteSupported = (b & 0x40) == 0,
                RawByte5 = b,
                VariableLength = data.Length,
                Attributes = attrs
            };
        }

        /// <summary>
        /// Fills info.EcMode on laptops whose firmware leaves MsiDCVarData unused (older MSI, e.g. Alpha 17 C7VG).
        /// Read-only. Leaves it null when the variable is in use, the EC has no MUX flag, or a read fails.
        /// </summary>
        public static void ReadEcModeFallback(FirmwareGpuInfo info, MsiAcpi acpi)
        {
            if (info == null || acpi == null || info.SwitchSupported || info.RawByte5 != 0x00) return;
            byte? caps = acpi.ReadEc(MsiAcpi.RegCapabilities);
            if (caps == null || (caps.Value & 0x40) == 0) return;
            byte? state = acpi.ReadEc(MsiAcpi.RegWebcam);   // same byte: bit 1 webcam, bit 6 MUX in discrete
            if (state == null) return;
            info.EcMode = (state.Value & 0x40) != 0 ? FirmwareGpuMode.Discrete : FirmwareGpuMode.Hybrid;
        }

        /// <summary>Whole variable as stored, for the hardware report (read-only). Null + error when unreadable.</summary>
        public static byte[] ReadRaw(out uint attributes, out string error)
        {
            return ReadVariable(out attributes, out error);
        }

        /// <summary>Only the variable layouts seen on real laptops may be written.</summary>
        private static bool IsKnownShape(int length, uint attrs)
        {
            return (length == ExpectedLength || length == ExpectedLengthLong) && attrs == ExpectedAttributes;
        }

        public static string RequestMode(FirmwareGpuMode mode, MsiAcpi acpi)
        {
            lock (Gate)
            {
                if (acpi == null || !acpi.CanWrite)
                    return L.T("EC writes are disabled on this system.");
                if (!acpi.HasGpuSwitch)
                    return L.T("Firmware reports GPU MUX switch is not supported.");
                // Only the three known modes: anything else would set unrelated bits of the mode byte.
                if (mode != FirmwareGpuMode.Hybrid && mode != FirmwareGpuMode.Discrete && mode != FirmwareGpuMode.Integrated)
                    return L.T("Firmware reports GPU MUX switch is not supported.");

                uint attrs;
                string err;
                byte[] data = ReadVariable(out attrs, out err);
                if (data == null) return err;

                if (!IsKnownShape(data.Length, attrs))
                    return L.F("Unexpected MsiDCVarData shape (len={0}, attrs=0x{1:X}); refusing write for safety.", data.Length, attrs);

                byte b = data[ModeByte];
                var current = (FirmwareGpuMode)((b >> 2) & 0x03);
                var requested = (FirmwareGpuMode)(b & 0x03);

                if (requested == mode)
                    return null;

                if ((b & 0x10) == 0)
                    return L.T("Firmware reports GPU MUX switch is not supported.");
                if (mode == FirmwareGpuMode.Integrated && (b & 0x20) == 0)
                    return L.T("Integrated-only mode is not supported by this firmware.");
                if (mode == FirmwareGpuMode.Discrete && (b & 0x40) != 0)
                    return L.T("Discrete-only mode is not supported by this firmware.");

                byte[] updated = (byte[])data.Clone();
                updated[ModeByte] = (byte)((b & 0xFC) | (int)mode);

                if (!SetFirmwareEnvironmentVariableExW(VariableName, VariableGuid, updated, (uint)updated.Length, attrs))
                    return L.F("Failed to write MsiDCVarData (Win32 error {0}).", Marshal.GetLastWin32Error());

                uint verifyAttrs;
                string verifyErr;
                byte[] verify = ReadVariable(out verifyAttrs, out verifyErr);
                if (!BytesEqual(verify, updated))
                {
                    bool restored = Restore(data, attrs);
                    return restored
                        ? L.T("Firmware read-back mismatch; restored original setting safely.")
                        : L.T("Firmware read-back mismatch and restore failed. Do not reboot yet.");
                }

                // EC handshake step 1: request MUX switch on 0xD1 bits 0..1 = 0x01
                if (!acpi.WriteEcBits(MsiAcpi.RegGpuSwitchRequest, 0x03, 0x01, true))
                {
                    bool restored = Restore(data, attrs);
                    return restored
                        ? L.T("EC rejected MUX switch request; restored original UEFI variable.")
                        : L.T("EC rejected MUX switch request and UEFI restore failed.");
                }

                // EC handshake step 2: poll 0xD1 bit 1 (0x02) acknowledgement up to 2.5 s
                bool acked = false;
                for (int poll = 0; poll < EcAckMaxPolls; poll++)
                {
                    Thread.Sleep(EcAckPollIntervalMs);
                    byte? ack = acpi.ReadEc(MsiAcpi.RegGpuSwitchRequest);
                    if (ack.HasValue && (ack.Value & 0x02) != 0)
                    {
                        acked = true;
                        break;
                    }
                }

                if (!acked)
                {
                    bool cleared = acpi.WriteEcBits(MsiAcpi.RegGpuSwitchRequest, 0x03, 0x00, true);
                    bool restored = Restore(data, attrs);
                    return restored && cleared
                        ? L.T("EC did not acknowledge GPU MUX switch (0xD1 bit 1 timeout); restored original UEFI variable.")
                        : L.T("EC did not acknowledge GPU MUX switch and UEFI rollback failed. Do not shut down yet.");
                }

                // EC handshake step 3: commit BIOS status 0xBE bits 0..1 = 0x02 (preserving upper bits)
                if (!acpi.WriteEcBits(MsiAcpi.RegBiosStatus, 0x03, 0x02, true))
                {
                    bool cleared = acpi.WriteEcBits(MsiAcpi.RegGpuSwitchRequest, 0x03, 0x00, true);
                    bool restored = Restore(data, attrs);
                    return restored && cleared   // a failed 0xD1 clear leaves the EC request pending: not "restored"
                        ? L.T("EC failed to commit BIOS MUX status (0xBE); restored original UEFI variable.")
                        : L.T("EC failed to commit BIOS MUX status (0xBE) and UEFI rollback failed.");
                }

                return null;
            }
        }

        public static bool IsFastStartupEnabled()
        {
            try
            {
                int hibEnabled = 0;
                int hiberboot = 0;
                using (var kPower = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power"))
                {
                    object v = kPower != null ? (kPower.GetValue("HibernateEnabled") ?? kPower.GetValue("HibernateEnabledDefault")) : null;
                    if (v != null)
                        hibEnabled = Convert.ToInt32(v);
                }
                using (var kSession = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power"))
                {
                    if (kSession != null && kSession.GetValue("HiberbootEnabled") != null)
                        hiberboot = Convert.ToInt32(kSession.GetValue("HiberbootEnabled"));
                }
                return hibEnabled != 0 && hiberboot != 0;
            }
            catch
            {
                return false;
            }
        }

        public static void ShutDownToApply()
        {
            // shutdown.exe /s /t 0 performs a full cold shutdown (bypasses hybrid Fast Startup)
            using (Process.Start(new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "shutdown.exe"),
                "/s /t 0")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = Environment.SystemDirectory
            }))
            {
            }
        }

        private static bool Restore(byte[] original, uint attrs)
        {
            if (!SetFirmwareEnvironmentVariableExW(VariableName, VariableGuid, original, (uint)original.Length, attrs))
                return false;
            uint a;
            string e;
            return BytesEqual(ReadVariable(out a, out e), original);
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private static byte[] ReadVariable(out uint attrs, out string error)
        {
            attrs = 0;
            if (!EnsurePrivilege())
            {
                error = L.T("Administrator privilege (SeSystemEnvironmentPrivilege) required.");
                return null;
            }

            for (int capacity = 64; capacity <= 4096; capacity *= 4)
            {
                byte[] buffer = new byte[capacity];
                uint size = GetFirmwareEnvironmentVariableExW(VariableName, VariableGuid, buffer, (uint)buffer.Length, out attrs);
                int err = Marshal.GetLastWin32Error();
                if (size == 0 && err == ErrorInsufficientBuffer)
                    continue;

                if (size <= ModeByte)
                {
                    error = size == 0
                        ? L.F("MsiDCVarData UEFI variable not found (error {0}).", err)
                        : L.T("MsiDCVarData is shorter than expected.");
                    return null;
                }

                byte[] exact = new byte[size];
                Array.Copy(buffer, exact, size);
                error = null;
                return exact;
            }

            error = L.T("MsiDCVarData is unexpectedly large.");
            return null;
        }

        private static bool EnsurePrivilege()
        {
            lock (PrivilegeGate)
            {
                if (_privilegeEnabled) return true;
                IntPtr token;
                if (!OpenProcessToken(GetCurrentProcess(), 0x20 | 0x08, out token))
                    return false;
                try
                {
                    long luid;
                    if (!LookupPrivilegeValue(null, "SeSystemEnvironmentPrivilege", out luid))
                        return false;
                    var tp = new TokenPrivileges { Count = 1, Luid = luid, Attributes = 2 };
                    SetLastError(0);
                    bool ok = AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero)
                        && Marshal.GetLastWin32Error() == 0;
                    if (ok) _privilegeEnabled = true;
                    return ok;
                }
                finally
                {
                    CloseHandle(token);
                }
            }
        }
    }
}
