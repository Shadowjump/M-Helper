using System;
using System.Collections.Generic;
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

        // ---------------- SteelSeries KLC (1038:1122) — test build only ----------------
        // Protocol from the Linux HID patch "HID: steelseries: Add MSI Raider A18 HX A9WJG RGB support" (v7, 2026-06):
        // Feature SET_REPORT, report ID 0, 524 bytes: [0]=0x0C [1]=0 [2]=0x66 (KLC) [3]=0, then 4-byte entries
        // {key, R, G, B} from offset 4. No init/commit. On Windows the buffer gains a leading report-ID byte (525).
        private const int KlcFeatureLen = 525;
        private static readonly byte[] KlcKeys =
        {
            0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0a, 0x0b,
            0x0c, 0x0d, 0x0e, 0x0f, 0x10, 0x11, 0x12, 0x13,
            0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x1b,
            0x1c, 0x1d, 0x1e, 0x1f, 0x20, 0x21, 0x22, 0x23,
            0x24, 0x25, 0x26, 0x27, 0x28, 0x29, 0x2a, 0x2b,
            0x2c, 0x2d, 0x2e, 0x2f, 0x30, 0x31, 0x33, 0x34,
            0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x3b, 0x3c,
            0x3d, 0x3e, 0x3f, 0x40, 0x41, 0x42, 0x43, 0x44,
            0x45, 0x46, 0x47, 0x49, 0x4b, 0x4c, 0x4e, 0x4f,
            0x50, 0x51, 0x52, 0x53, 0x54, 0x55, 0x56, 0x57,
            0x58, 0x59, 0x5a, 0x5b, 0x5c, 0x5d, 0x5e, 0x5f,
            0x60, 0x61, 0x62, 0x63, 0x64, 0x66, 0xe0, 0xe1,
            0xe2, 0xe3, 0xe4, 0xe5, 0xe6, 0xf0
        };

        private const int HidpInput = 0, HidpOutput = 1, HidpFeature = 2;
        private const int HidpCapsSize = 72; // sizeof(HIDP_VALUE_CAPS) == sizeof(HIDP_BUTTON_CAPS) on x64

        [DllImport("hid.dll")]
        private static extern int HidP_GetValueCaps(int reportType, [Out] byte[] valueCaps, ref ushort valueCapsLength, IntPtr preparsedData);

        [DllImport("hid.dll")]
        private static extern int HidP_GetButtonCaps(int reportType, [Out] byte[] buttonCaps, ref ushort buttonCapsLength, IntPtr preparsedData);

        private static List<string> EnumHidPaths(string lowerVidPid)
        {
            var list = new List<string>();
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);
            IntPtr infoSet = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
            if (infoSet == IntPtr.Zero || infoSet == new IntPtr(-1)) return list;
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
                        if (!string.IsNullOrEmpty(path) && path.ToLowerInvariant().IndexOf(lowerVidPid) >= 0) list.Add(path);
                    }
                    finally { Marshal.FreeHGlobal(detailBuf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(infoSet); }
            return list;
        }

        /// <summary>The KLC lighting interface: 1038:1122 MI_00, vendor usage page, 525-byte feature report. Null if absent.</summary>
        private static string FindKlcPath()
        {
            foreach (string path in EnumHidPaths("vid_1038&pid_1122"))
            {
                if (path.ToLowerInvariant().IndexOf("&mi_00") < 0) continue;
                using (SafeFileHandle h = CreateFile(path, 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
                {
                    if (h == null || h.IsInvalid) continue;
                    IntPtr ppd;
                    if (!HidD_GetPreparsedData(h, out ppd) || ppd == IntPtr.Zero) continue;
                    try
                    {
                        HIDP_CAPS caps;
                        if (HidP_GetCaps(ppd, out caps) >= 0 && caps.UsagePage >= 0xFF00 && caps.FeatureReportByteLength == KlcFeatureLen)
                            return path;
                    }
                    finally { HidD_FreePreparsedData(ppd); }
                }
            }
            return null;
        }

        public static bool IsKlcPresent()
        {
            try { return FindKlcPath() != null; } catch { return false; }
        }

        /// <summary>Test build: sets every key of a SteelSeries KLC keyboard to one colour (one feature report, nothing saved).</summary>
        public static bool KlcSetAll(byte r, byte g, byte b, out string message)
        {
            message = null;
            try
            {
                string path = FindKlcPath();
                if (path == null) { message = "SteelSeries KLC keyboard (1038:1122) not found."; return false; }
                var buf = new byte[KlcFeatureLen];
                buf[0] = 0x00;            // report ID (none)
                buf[1] = 0x0C; buf[2] = 0x00; buf[3] = 0x66; buf[4] = 0x00;
                for (int i = 0; i < KlcKeys.Length; i++)
                {
                    int o = 5 + i * 4;
                    buf[o] = KlcKeys[i]; buf[o + 1] = r; buf[o + 2] = g; buf[o + 3] = b;
                }
                using (SafeFileHandle h = CreateFile(path, GenericReadWrite, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
                {
                    if (h == null || h.IsInvalid) { message = "Could not open the keyboard (error " + Marshal.GetLastWin32Error() + ")."; return false; }
                    if (!HidD_SetFeature(h, buf, buf.Length)) { message = "Keyboard refused the command (error " + Marshal.GetLastWin32Error() + ")."; return false; }
                }
                message = "Command sent.";
                return true;
            }
            catch (Exception ex) { message = ex.Message; return false; }
        }

        /// <summary>Read-only: report layout (value/button caps) and GET_FEATURE contents of every SteelSeries vendor-page interface.</summary>
        public static void WriteSteelSeriesDump(System.IO.TextWriter w)
        {
            int found = 0;
            foreach (string path in EnumHidPaths("vid_1038"))
            {
                string lp = path.ToLowerInvariant();
                if (lp.IndexOf("pid_1122") < 0 && lp.IndexOf("pid_2052") < 0) continue; // MSI laptop KLC + keyboard only
                string id = ShortHidId(path);
                SafeFileHandle h = CreateFile(path, GenericReadWrite, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                string access = "read/write";
                if (h == null || h.IsInvalid)
                {
                    if (h != null) h.Dispose();
                    h = CreateFile(path, 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                    access = "query only";
                }
                using (h)
                {
                    if (h == null || h.IsInvalid) { w.WriteLine("  {0}: could not open", id); continue; }
                    IntPtr ppd;
                    if (!HidD_GetPreparsedData(h, out ppd) || ppd == IntPtr.Zero) { w.WriteLine("  {0}: no preparsed data", id); continue; }
                    var featureIds = new SortedSet<byte>();
                    try
                    {
                        HIDP_CAPS caps;
                        if (HidP_GetCaps(ppd, out caps) < 0 || caps.UsagePage < 0xFF00) continue; // vendor pages only
                        found++;
                        w.WriteLine("  {0} ({1}) UsagePage 0x{2:X4} Usage 0x{3:X4} | In {4} / Out {5} / Feature {6}",
                            id, access, caps.UsagePage, caps.Usage, caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength);
                        WriteCaps(w, ppd, HidpInput, "In", caps.NumberInputValueCaps, caps.NumberInputButtonCaps, null);
                        WriteCaps(w, ppd, HidpOutput, "Out", caps.NumberOutputValueCaps, caps.NumberOutputButtonCaps, null);
                        WriteCaps(w, ppd, HidpFeature, "Feature", caps.NumberFeatureValueCaps, caps.NumberFeatureButtonCaps, featureIds);
                        if (caps.FeatureReportByteLength > 0 && featureIds.Count == 0) featureIds.Add(0);
                        foreach (byte rid in featureIds)
                        {
                            var buf = new byte[caps.FeatureReportByteLength];
                            buf[0] = rid;
                            if (!HidD_GetFeature(h, buf, buf.Length))
                            {
                                w.WriteLine("    GET_FEATURE id 0x{0:X2}: failed (error {1})", rid, Marshal.GetLastWin32Error());
                                continue;
                            }
                            int last = buf.Length - 1;
                            while (last > 0 && buf[last] == 0) last--;
                            w.WriteLine("    GET_FEATURE id 0x{0:X2}: {1} bytes, data up to offset {2}", rid, buf.Length, last);
                            for (int o = 0; o <= last; o += 32)
                            {
                                var sb = new StringBuilder();
                                sb.AppendFormat("      {0:X3}:", o);
                                for (int k = o; k < Math.Min(o + 32, last + 1); k++) sb.AppendFormat(" {0:X2}", buf[k]);
                                w.WriteLine(sb.ToString());
                            }
                        }
                    }
                    finally { HidD_FreePreparsedData(ppd); }
                }
            }
            if (found == 0) w.WriteLine("  None found.");
        }

        private static void WriteCaps(System.IO.TextWriter w, IntPtr ppd, int type, string name, ushort nValue, ushort nButton, SortedSet<byte> ids)
        {
            if (nValue > 0)
            {
                ushort n = nValue;
                var raw = new byte[HidpCapsSize * n];
                if (HidP_GetValueCaps(type, raw, ref n, ppd) >= 0)
                    for (int i = 0; i < n; i++)
                    {
                        int o = i * HidpCapsSize;
                        byte rid = raw[o + 2];
                        if (ids != null) ids.Add(rid);
                        w.WriteLine("    {0} value: id 0x{1:X2} page 0x{2:X4} usage 0x{3:X4} | {4} bits x {5}",
                            name, rid, BitConverter.ToUInt16(raw, o), BitConverter.ToUInt16(raw, o + 56),
                            BitConverter.ToUInt16(raw, o + 18), BitConverter.ToUInt16(raw, o + 20));
                    }
            }
            if (nButton > 0)
            {
                ushort n = nButton;
                var raw = new byte[HidpCapsSize * n];
                if (HidP_GetButtonCaps(type, raw, ref n, ppd) >= 0)
                    for (int i = 0; i < n; i++)
                    {
                        int o = i * HidpCapsSize;
                        byte rid = raw[o + 2];
                        if (ids != null) ids.Add(rid);
                        w.WriteLine("    {0} button: id 0x{1:X2} page 0x{2:X4} usage 0x{3:X4}",
                            name, rid, BitConverter.ToUInt16(raw, o), BitConverter.ToUInt16(raw, o + 56));
                    }
            }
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
