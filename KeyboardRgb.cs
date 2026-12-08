using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace MHelper.Hardware
{
    public enum KeyboardRgbMode
    {
        Off = 0,
        Static = 1,
        Breathing = 2,
        Cycle = 3,
        Wave = 4
    }

    public enum KeyboardRgbSpeed
    {
        Slow = 0,
        Medium = 1,
        Fast = 2
    }

    /// <summary>
    /// Native, driver-free USB HID controller for MSI Mystic Light laptop keyboards
    /// (e.g. 0DB0:1605 MysticLight MS-1605, MS-1603, MS-1565, MS-1801).
    /// Sends only the 4 documented 64-byte Feature Reports (0x01 select, 0x02 effect,
    /// 0xA0 save to flash, 0xB0 reload from flash) directly via Windows hid.dll.
    /// Zero background threads and zero idle HID handles.
    /// </summary>
    public sealed class KeyboardRgbController : IDisposable
    {
        private const int ReportSize = 64;
        private const byte ReportIdWrite = 0x02;
        private const byte ReportIdRead = 0x01;
        private const byte PacketZoneSelect = 0x01;
        private const byte PacketSetEffect = 0x02;
        private const byte PacketSaveFlash = 0xA0;
        private const byte PacketLoadFlash = 0xB0;

        private const uint DigcfPresent = 0x00000002;
        private const uint DigcfDeviceInterface = 0x00000010;
        private const uint GenericReadWrite = 0xC0000000u;
        private const uint FileShareReadWrite = 0x00000003u;
        private const uint OpenExisting = 3u;

        private static readonly ushort[] KnownPids =
        {
            0x1605, 0x1603, 0x1601, 0x1606, 0x1801,
            0x1562, 0x1563, 0x1564, 0x1570, 0x1572
        };

        private static readonly object ProcessGate = new object();

        private readonly Mutex _machineGate = OpenGlobalRgbMutex();
        private readonly string _devicePath;
        private bool _disposed;

        public bool IsSupported { get; private set; }
        public string DeviceName { get; private set; }
        public ushort VendorId { get; private set; }
        public ushort ProductId { get; private set; }

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [DllImport("hid.dll")]
        private static extern void HidD_GetHidGuid(out Guid hidGuid);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetAttributes(SafeFileHandle hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

        [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool HidD_GetProductString(SafeFileHandle hidDeviceObject, StringBuilder buffer, int bufferLength);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_SetFeature(SafeFileHandle hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetFeature(SafeFileHandle hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

        private static Mutex OpenGlobalRgbMutex()
        {
            const string globalName = @"Global\M-Helper.RgbHid";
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
                    return new Mutex(false, @"Local\M-Helper.RgbHid", out localCreated, sec);
                }
            }
        }

        public KeyboardRgbController()
        {
            string path, prodName;
            ushort vid, pid;
            if (FindSupportedDevice(out path, out vid, out pid, out prodName))
            {
                _devicePath = path;
                VendorId = vid;
                ProductId = pid;
                DeviceName = string.IsNullOrEmpty(prodName)
                    ? string.Format("MSI Mystic Light ({0:X4}:{1:X4})", vid, pid)
                    : string.Format("{0} ({1:X4}:{2:X4})", prodName, vid, pid);
                IsSupported = true;
            }
            else
            {
                DeviceName = "Not detected";
                IsSupported = false;
            }
        }

        private static bool IsKnownPid(ushort pid)
        {
            for (int i = 0; i < KnownPids.Length; i++)
            {
                if (KnownPids[i] == pid) return true;
            }
            return false;
        }

        /// <summary>
        /// Read-only: lists every HID interface of MSI / SteelSeries devices with its usage and report sizes.
        /// Opened with zero access rights (no reads or writes to the device), for keyboard support requests.
        /// </summary>
        public static void WriteHidDetails(System.IO.TextWriter w)
        {
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);
            IntPtr infoSet = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
            if (infoSet == IntPtr.Zero || infoSet == new IntPtr(-1)) { w.WriteLine("  (HID enumeration failed)"); return; }
            int found = 0;
            try
            {
                var iface = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA)) };
                int cbOffset = IntPtr.Size == 8 ? 8 : 6;
                for (uint i = 0; SetupDiEnumDeviceInterfaces(infoSet, IntPtr.Zero, ref hidGuid, i, ref iface); i++)
                {
                    uint reqSize = 0;
                    SetupDiGetDeviceInterfaceDetail(infoSet, ref iface, IntPtr.Zero, 0, out reqSize, IntPtr.Zero);
                    if (reqSize <= 4 || reqSize > 4096) continue;
                    IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
                    try
                    {
                        Marshal.WriteInt32(detailBuf, cbOffset);
                        if (!SetupDiGetDeviceInterfaceDetail(infoSet, ref iface, detailBuf, reqSize, out reqSize, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringUni(IntPtr.Add(detailBuf, 4));
                        if (string.IsNullOrEmpty(path)) continue;
                        string lp = path.ToLowerInvariant();
                        if (lp.IndexOf("vid_1038") < 0 && lp.IndexOf("vid_1462") < 0 && lp.IndexOf("vid_0db0") < 0 && lp.IndexOf("vid_048d") < 0) continue;

                        // desiredAccess 0 = query only: attributes, capabilities and strings, never reports.
                        using (SafeFileHandle h = CreateFile(path, 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
                        {
                            string id = ShortHidId(path);
                            if (h == null || h.IsInvalid) { w.WriteLine("  {0}: could not open (in use exclusively)", id); continue; }
                            var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES)) };
                            HidD_GetAttributes(h, ref attrs);
                            var sbProd = new StringBuilder(256);
                            string prod = HidD_GetProductString(h, sbProd, sbProd.Capacity * 2) ? sbProd.ToString().Trim() : "";
                            IntPtr ppd;
                            string capsText = "caps n/a";
                            if (HidD_GetPreparsedData(h, out ppd) && ppd != IntPtr.Zero)
                            {
                                try
                                {
                                    HIDP_CAPS caps;
                                    if (HidP_GetCaps(ppd, out caps) >= 0)
                                        capsText = string.Format("UsagePage 0x{0:X4} Usage 0x{1:X4} | In {2} / Out {3} / Feature {4} bytes | {5} collections",
                                            caps.UsagePage, caps.Usage, caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength, caps.NumberLinkCollectionNodes);
                                }
                                finally { HidD_FreePreparsedData(ppd); }
                            }
                            w.WriteLine("  {0} v{1:X4} \"{2}\" | {3}", id, attrs.VersionNumber, prod, capsText);
                            found++;
                        }
                    }
                    finally { Marshal.FreeHGlobal(detailBuf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(infoSet); }
            if (found == 0) w.WriteLine("  None found.");
        }

        private static string ShortHidId(string path)
        {
            // \\?\hid#vid_1038&pid_1122&mi_00&col01#... -> VID_1038&PID_1122&MI_00&COL01
            string p = path.ToUpperInvariant();
            int a = p.IndexOf("VID_");
            if (a < 0) return path;
            int b = p.IndexOf('#', a);
            return b > a ? p.Substring(a, b - a) : p.Substring(a);
        }

        private static bool FindSupportedDevice(out string devicePath, out ushort vid, out ushort pid, out string productName)
        {
            devicePath = null;
            vid = 0;
            pid = 0;
            productName = null;

            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);
            IntPtr infoSet = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
            if (infoSet == IntPtr.Zero || infoSet == new IntPtr(-1))
                return false;

            try
            {
                var iface = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA)) };
                int cbOffset = IntPtr.Size == 8 ? 8 : 6;

                for (uint i = 0; SetupDiEnumDeviceInterfaces(infoSet, IntPtr.Zero, ref hidGuid, i, ref iface); i++)
                {
                    uint reqSize = 0;
                    SetupDiGetDeviceInterfaceDetail(infoSet, ref iface, IntPtr.Zero, 0, out reqSize, IntPtr.Zero);
                    if (reqSize <= 4 || reqSize > 4096) continue;

                    IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
                    try
                    {
                        Marshal.WriteInt32(detailBuf, cbOffset);
                        if (!SetupDiGetDeviceInterfaceDetail(infoSet, ref iface, detailBuf, reqSize, out reqSize, IntPtr.Zero))
                            continue;

                        string path = Marshal.PtrToStringUni(IntPtr.Add(detailBuf, 4));
                        if (string.IsNullOrEmpty(path)) continue;
                        if (path.IndexOf("vid_0db0", StringComparison.OrdinalIgnoreCase) < 0 &&
                            path.IndexOf("vid_1462", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }

                        using (SafeFileHandle h = CreateFile(path, GenericReadWrite, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
                        {
                            if (h == null || h.IsInvalid) continue;

                            var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES)) };
                            if (!HidD_GetAttributes(h, ref attrs)) continue;
                            if (attrs.VendorID != 0x0DB0 && attrs.VendorID != 0x1462) continue;

                            // Never probe desktop motherboard Mystic Light controllers (MS-7Bxx..MS-7Fxx).
                            if (attrs.ProductID >= 0x7B00 && attrs.ProductID <= 0x7FFF) continue;

                            IntPtr ppd;
                            if (!HidD_GetPreparsedData(h, out ppd) || ppd == IntPtr.Zero) continue;
                            HIDP_CAPS caps;
                            try
                            {
                                if (HidP_GetCaps(ppd, out caps) < 0) continue;
                            }
                            finally
                            {
                                HidD_FreePreparsedData(ppd);
                            }

                            if (caps.UsagePage != 0x00FF || caps.Usage != 0x0001 || caps.FeatureReportByteLength != ReportSize)
                                continue;

                            var sbProd = new StringBuilder(256);
                            string prod = HidD_GetProductString(h, sbProd, sbProd.Capacity * 2) ? sbProd.ToString().Trim() : "";
                            bool nameMatch = prod.IndexOf("MysticLight", StringComparison.OrdinalIgnoreCase) >= 0;
                            if (!nameMatch && !IsKnownPid(attrs.ProductID))
                                continue;

                            devicePath = path;
                            vid = attrs.VendorID;
                            pid = attrs.ProductID;
                            productName = prod;
                            return true;
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detailBuf);
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(infoSet);
            }

            return false;
        }

        private bool RunHidSession(Func<SafeFileHandle, bool> action, out string error)
        {
            if (!IsSupported || string.IsNullOrEmpty(_devicePath))
            {
                error = "No supported MSI Mystic Light HID keyboard detected.";
                return false;
            }

            lock (ProcessGate)
            {
                if (_disposed)
                {
                    error = "Keyboard RGB controller is disposed.";
                    return false;
                }

                bool owned = false;
                try
                {
                    try { owned = _machineGate.WaitOne(1500); }
                    catch (AbandonedMutexException) { owned = true; }
                    if (!owned)
                    {
                        error = "Timed out waiting for keyboard RGB HID lock.";
                        return false;
                    }

                    using (SafeFileHandle h = CreateFile(_devicePath, GenericReadWrite, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
                    {
                        if (h == null || h.IsInvalid)
                        {
                            error = "Could not open keyboard HID device (Win32 error " + Marshal.GetLastWin32Error() + ").";
                            return false;
                        }

                        if (!action(h))
                        {
                            error = "HID Feature Report write failed (Win32 error " + Marshal.GetLastWin32Error() + ").";
                            return false;
                        }

                        error = null;
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    return false;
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

        private static bool SendPacketLocked(SafeFileHandle h, byte packetId, byte[] payload)
        {
            byte[] buf = new byte[ReportSize];
            buf[0] = ReportIdWrite;
            buf[1] = packetId;
            if (payload != null && payload.Length > 0)
            {
                int copy = Math.Min(payload.Length, ReportSize - 2);
                Buffer.BlockCopy(payload, 0, buf, 2, copy);
            }

            if (!HidD_SetFeature(h, buf, buf.Length))
                return false;

            // Optional acknowledgement read matching upstream mystickeys/lightshow protocol.
            byte[] ack = new byte[ReportSize];
            ack[0] = ReportIdRead;
            HidD_GetFeature(h, ack, ack.Length);
            return true;
        }

        private static bool SelectAllZonesLocked(SafeFileHandle h)
        {
            // Wide 4-byte zone mask lights all 24 clusters on MS-1605/MS-1603;
            // 1-byte zone controllers safely ignore bytes 3..5.
            return SendPacketLocked(h, PacketZoneSelect, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });
        }

        private static byte ScaleChannel(byte channel, double factor)
        {
            if (channel == 0) return 0;
            return (byte)Math.Max(1, Math.Min(255, (int)Math.Round(channel * factor)));
        }

        private static void WriteKeyframe(byte[] payload, int slot, byte timePct, byte r, byte g, byte b)
        {
            // payload starts at packet byte 2 -> keyframes occupy payload[8..47] (packet[10..49]).
            int offset = 8 + (slot * 4);
            payload[offset] = timePct;
            payload[offset + 1] = r;
            payload[offset + 2] = g;
            payload[offset + 3] = b;
        }

        public bool Apply(KeyboardRgbMode mode, Color color, int brightnessPct, KeyboardRgbSpeed speed, bool saveToFlash, out string error)
        {
            return Apply(mode, color, brightnessPct, speed, saveToFlash, null, out error);
        }

        /// <param name="effectColors">Wave / Cycle colours; null or empty = rainbow. One colour = that colour fading to dark and back.</param>
        public bool Apply(KeyboardRgbMode mode, Color color, int brightnessPct, KeyboardRgbSpeed speed, bool saveToFlash, Color[] effectColors, out string error)
        {
            int bright = Math.Max(0, Math.Min(100, brightnessPct));
            if (mode == KeyboardRgbMode.Off || bright <= 0)
            {
                mode = KeyboardRgbMode.Off;
            }

            ushort ticks;
            switch (mode)
            {
                case KeyboardRgbMode.Breathing:
                    ticks = speed == KeyboardRgbSpeed.Slow ? (ushort)600 : (speed == KeyboardRgbSpeed.Fast ? (ushort)120 : (ushort)300);
                    break;
                case KeyboardRgbMode.Cycle:
                    ticks = speed == KeyboardRgbSpeed.Slow ? (ushort)800 : (speed == KeyboardRgbSpeed.Fast ? (ushort)200 : (ushort)450);
                    break;
                case KeyboardRgbMode.Wave:
                    ticks = speed == KeyboardRgbSpeed.Slow ? (ushort)600 : (speed == KeyboardRgbSpeed.Fast ? (ushort)140 : (ushort)300);
                    break;
                default:
                    ticks = 100;
                    break;
            }

            byte[] payload = new byte[48];
            payload[0] = (byte)mode;
            payload[1] = (byte)(ticks & 0xFF);
            payload[2] = (byte)((ticks >> 8) & 0xFF);
            payload[3] = 0x00;
            payload[4] = 0x00;
            payload[5] = 0x0F; // OEM constant observed in upstream MS-1565/MS-1801 captures
            payload[6] = 0x01; // OEM constant
            payload[7] = 0x01; // Wave direction LTR

            double factor = bright / 100.0;
            if (mode == KeyboardRgbMode.Off)
            {
                WriteKeyframe(payload, 0, 0, 0, 0, 0);
                WriteKeyframe(payload, 1, 100, 0, 0, 0);
            }
            else if (mode == KeyboardRgbMode.Static)
            {
                byte r = ScaleChannel(color.R, factor);
                byte g = ScaleChannel(color.G, factor);
                byte b = ScaleChannel(color.B, factor);
                WriteKeyframe(payload, 0, 0, r, g, b);
                WriteKeyframe(payload, 1, 100, r, g, b);
            }
            else if (mode == KeyboardRgbMode.Breathing)
            {
                byte r = ScaleChannel(color.R, factor);
                byte g = ScaleChannel(color.G, factor);
                byte b = ScaleChannel(color.B, factor);
                WriteKeyframe(payload, 0, 0, r, g, b);
                WriteKeyframe(payload, 1, 50, 0, 0, 0);
                WriteKeyframe(payload, 2, 100, r, g, b);
            }
            else if (effectColors != null && effectColors.Length > 0)
            {
                // Same keyframe layout as the rainbow: the colours spread evenly over the loop, ending on the first.
                Color[] seq = effectColors.Length == 1
                    ? new[] { effectColors[0], Color.Black }
                    : effectColors;
                int n = Math.Min(6, seq.Length);
                for (int i = 0; i <= n; i++)
                {
                    Color c = seq[i % n];
                    WriteKeyframe(
                        payload,
                        i,
                        (byte)Math.Round(i * 100.0 / n),
                        ScaleChannel(c.R, factor),
                        ScaleChannel(c.G, factor),
                        ScaleChannel(c.B, factor));
                }
            }
            else
            {
                byte[,] rainbow =
                {
                    {   0, 255,   0,   0 },
                    {  17, 255, 255,   0 },
                    {  33,   0, 255,   0 },
                    {  50,   0, 255, 255 },
                    {  67,   0,   0, 255 },
                    {  83, 255,   0, 255 },
                    { 100, 255,   0,   0 }
                };
                for (int i = 0; i < 7; i++)
                {
                    WriteKeyframe(
                        payload,
                        i,
                        rainbow[i, 0],
                        ScaleChannel(rainbow[i, 1], factor),
                        ScaleChannel(rainbow[i, 2], factor),
                        ScaleChannel(rainbow[i, 3], factor));
                }
            }

            return RunHidSession(h =>
            {
                if (!SelectAllZonesLocked(h)) return false;
                if (!SendPacketLocked(h, PacketSetEffect, payload)) return false;
                if (saveToFlash && !SendPacketLocked(h, PacketSaveFlash, null)) return false;
                return true;
            }, out error);
        }

        public bool RestoreFlashProfile(out string error)
        {
            return RunHidSession(h => SendPacketLocked(h, PacketLoadFlash, null), out error);
        }

        public void Dispose()
        {
            lock (ProcessGate)
            {
                if (_disposed) return;
                _disposed = true;
                _machineGate.Dispose();
            }
        }
    }
}
