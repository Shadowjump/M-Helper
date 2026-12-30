using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using MHelper;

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

    public enum KeyboardRgbKind
    {
        None = 0,
        MysticLight = 1,
        /// <summary>SteelSeries per-key controller ("KLC", 1038:1122): Off / Static, plus Breathing / Cycle / Wave through
        /// the keyboard's own effect engine (the commands SteelSeries GG sends).</summary>
        SteelSeriesKlc = 2
    }

    public enum LightbarPattern
    {
        Solid = 0,
        Gradient = 1,
        Rainbow = 2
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
        private readonly string _lightbarPath;
        private readonly AlcSpec _lightbarSpec;
        private bool _disposed;

        public bool IsSupported { get; private set; }
        private string _deviceName; // null = no supported keyboard (worded at read time, so the report stays English)
        public string DeviceName { get { return _deviceName ?? L.T("Not detected"); } }
        public ushort VendorId { get; private set; }
        public ushort ProductId { get; private set; }
        public KeyboardRgbKind Kind { get; private set; }
        /// <summary>Breathing / Cycle / Wave run inside the keyboard.</summary>
        public bool SupportsEffects { get { return Kind == KeyboardRgbKind.MysticLight || (Kind == KeyboardRgbKind.SteelSeriesKlc && KlcEffectsAllowed()); } }

        /// <summary>Effects that may be changed over and over while M-Helper runs (lighting that follows the PC). Not on SteelSeries:
        /// there an effect goes out only when the user picks or changes one, and the keyboard keeps it by itself.</summary>
        public bool SupportsLiveEffects { get { return Kind == KeyboardRgbKind.MysticLight; } }

        // SteelSeries effects only on the laptop they were captured and tested on (Stealth A16 AI+, BIOS E15FL...).
        private static int _klcFxAllowed = -1;
        private static bool KlcEffectsAllowed()
        {
            if (_klcFxAllowed < 0)
            {
                string bios = null;
                try { bios = MsiUpdates.LocalBiosVersion(); } catch { }
                _klcFxAllowed = bios != null && bios.Trim().StartsWith("E15FL", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            }
            return _klcFxAllowed == 1;
        }

        // False until GG's static key table went out in this run, and again after every effect.
        private bool _klcStaticTablesSent;
        /// <summary>The keyboard keeps the lighting itself. False = M-Helper has to send it again after a restart or sleep.</summary>
        public bool SavesToFlash { get { return Kind == KeyboardRgbKind.MysticLight && !IsSingleZonePid(ProductId); } }

        // Optional SteelSeries ALC front lightbar (1038:114B Matrix Lightbar on the Raider GE68HX) or touchpad light (1038:1169).
        public bool HasLightbar { get; private set; }
        public ushort LightbarVendorId { get; private set; }
        public ushort LightbarProductId { get; private set; }
        public int LightbarLedCount { get; private set; }
        private string _lightbarName;
        public string LightbarDeviceName { get { return _lightbarName ?? L.T("Not detected"); } }

        // SteelSeries only: per-channel scale in percent (the LEDs are not white-balanced; 255,255,255 looks bluish).
        private int _wbR = 100, _wbG = 100, _wbB = 100;

        public void SetWhiteBalance(int redPct, int greenPct, int bluePct)
        {
            _wbR = ClampWhiteBalance(redPct);
            _wbG = ClampWhiteBalance(greenPct);
            _wbB = ClampWhiteBalance(bluePct);
        }

        public static int ClampWhiteBalance(int pct) { return Math.Max(10, Math.Min(100, pct)); }

        // SteelSeries only: per-key colours (HID usage code -> 0xRRGGBB) on top of the Static colour. Empty = one colour.
        private Dictionary<byte, int> _keyColors = new Dictionary<byte, int>();

        public void SetKeyColors(IDictionary<byte, int> keyColors)
        {
            var copy = new Dictionary<byte, int>();
            if (keyColors != null)
                foreach (KeyValuePair<byte, int> kv in keyColors)
                    if (IsKlcKey(kv.Key)) copy[kv.Key] = kv.Value & 0xFFFFFF;
            _keyColors = copy;
        }

        /// <summary>The key codes (HID keyboard usages) a SteelSeries per-key report carries, in report order.</summary>
        public static byte[] KlcKeyCodes { get { return (byte[])KlcKeys.Clone(); } }

        public static bool IsKlcKey(byte code) { return Array.IndexOf(KlcKeys, code) >= 0; }

        /// <summary>
        /// MS-1562 / 1563 / 1564 (Alpha 15, Delta 15): one-packet protocol, no zones, no flash.
        /// Layout from Koromix meestic (Delta 15, Wireshark of MSI's tool), written here from the byte map only:
        /// report 2, [2] mode (0 off, 1 static, 2 breathe, 5 cycle), [3] speed 0-2, [4] intensity 0-10,
        /// [5] colour count 1-7, [6..26] RGB triplets. Has no Wave.
        /// </summary>
        public bool IsSingleZoneProtocol { get { return IsSupported && Kind == KeyboardRgbKind.MysticLight && IsSingleZonePid(ProductId); } }
        public bool SupportsWave { get { return SupportsEffects && !IsSingleZonePid(ProductId); } }

        private static bool IsSingleZonePid(ushort pid) { return pid == 0x1562 || pid == 0x1563 || pid == 0x1564; }

        /// <summary>Last packet sent on the single-zone protocol (hex), for the hardware report and tests.</summary>
        public static string LastSingleZonePacket { get; private set; }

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
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetAttributes(SafeFileHandle hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

        [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetProductString(SafeFileHandle hidDeviceObject, StringBuilder buffer, int bufferLength);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_SetFeature(SafeFileHandle hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_SetOutputReport(SafeFileHandle hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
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
                _deviceName = string.IsNullOrEmpty(prodName)
                    ? string.Format("MSI Mystic Light ({0:X4}:{1:X4})", vid, pid)
                    : string.Format("{0} ({1:X4}:{2:X4})", prodName, vid, pid);
                Kind = KeyboardRgbKind.MysticLight;
                IsSupported = true;
            }
            else if ((path = TryFindKlcPath(out pid)) != null)
            {
                _devicePath = path;
                VendorId = KlcVid;
                ProductId = pid;
                _deviceName = string.Format("SteelSeries per-key keyboard ({0:X4}:{1:X4})", KlcVid, pid);
                Kind = KeyboardRgbKind.SteelSeriesKlc;
                IsSupported = true;
            }
            else
            {
                _deviceName = null;
                Kind = KeyboardRgbKind.None;
                IsSupported = false;
            }

            AlcSpec alc;
            string alcPath = TryFindAlcPath(out alc);
            if (alcPath != null)
            {
                _lightbarPath = alcPath;
                _lightbarSpec = alc;
                LightbarVendorId = KlcVid;
                LightbarProductId = alc.Pid;
                LightbarLedCount = alc.LedCount;
                _lightbarName = string.Format("{0} ({1:X4}:{2:X4}, {3} LEDs)", alc.Label, KlcVid, alc.Pid, alc.LedCount);
                HasLightbar = true;
            }
        }

        // ---------------- SteelSeries KLC (1038:1122, 1038:113A) ----------------
        // Protocol from the Linux HID patch "HID: steelseries: Add MSI Raider A18 HX A9WJG RGB support" (v7, 2026-06)
        // and github.com/Askannz/msi-perkeyrgb: Feature SET_REPORT, report ID 0, 524 bytes:
        // [0]=0x0C [1]=0 [2]=0x66 (KLC) [3]=0, then 4-byte entries {key, R, G, B} from offset 4 (HID usage codes).
        // No init, no commit, nothing stored in the keyboard. On Windows the buffer gains a leading report-ID byte (525).
        // Confirmed on a Stealth A16 AI+ A3XWIG (test build 1.0.10.2): all keys take the colour, R,G,B order is right.
        private const ushort KlcVid = 0x1038;
        // 1122 = Stealth A16 / Raider 18 / Titan 18; 113A = Raider GE68HX 13VF (MS-15M2, issue #9 / PR #11: detection, Static, Off,
        // brightness and per-key confirmed on hardware by Dinesh-Saripalli).
        private static readonly ushort[] KlcPids = { 0x1122, 0x113A };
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

        /// <summary>The KLC lighting interface: 1038:1122 / 113A MI_00, vendor usage page, 525-byte feature report. Null if absent.</summary>
        private static string FindKlcPath(out ushort pid)
        {
            pid = 0;
            foreach (ushort candidate in KlcPids)
            foreach (string path in EnumHidPaths(string.Format("vid_1038&pid_{0:x4}", candidate)))
            {
                if (path.ToLowerInvariant().IndexOf("&mi_00") < 0) continue;
                // Zero-access open: only the report layout is read here.
                using (SafeFileHandle h = CreateFile(path, 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
                {
                    if (h == null || h.IsInvalid) continue;
                    IntPtr ppd;
                    if (!HidD_GetPreparsedData(h, out ppd) || ppd == IntPtr.Zero) continue;
                    try
                    {
                        HIDP_CAPS caps;
                        if (HidP_GetCaps(ppd, out caps) >= 0 && caps.UsagePage >= 0xFF00 && caps.FeatureReportByteLength == KlcFeatureLen)
                            { pid = candidate; return path; }
                    }
                    finally { HidD_FreePreparsedData(ppd); }
                }
            }
            return null;
        }

        private static string TryFindKlcPath(out ushort pid)
        {
            pid = 0;
            try { return FindKlcPath(out pid); } catch { return null; }
        }

        // ---------------- SteelSeries ALC lightbar (1038:114B) and touchpad light (1038:1169) ----------------
        // Same 524-byte Feature SET_REPORT (525 with leading 0x00 report ID on Windows):
        // [0]=0x0C [1]=0 [2]=headerCount [3]=0, then 4-byte entries {index, R, G, B} with unused slots set to 0xFF (114B) or all 0x00 (1169).
        // - 1038:114B (Raider GE68HX / GE78HX Matrix Lightbar): verified on hardware — headerCount 0x35 (53 LEDs,
        //   0x00..0x34); 0x36 is rejected by firmware, 0x30 leaves the rightmost 5 segments untouched.
        // - 1038:1161 (Raider 18 HX / A18 HX lightbar): per mainline Linux hid-steelseries.c headerCount 0x06, 4 zones
        //   (0x00..0x03). Not run on hardware yet, so not listed below: test builds only.
        // - 1038:1169 (Titan 18 HX Dragon Edition touchpad light): from a SteelSeries GG capture, headerCount 0x06, 6 entries.
        //   0..4 = touchpad; 5 = the logo on the lid. Confirmed on that laptop (#4).
        private sealed class AlcSpec
        {
            public readonly ushort Pid;
            public readonly byte HeaderCount;
            public readonly int LedCount;
            public readonly double Gamma, ScaleR, ScaleG, ScaleB;
            public readonly string Label;
            public readonly byte Filler;        // index byte of the unused slots
            public AlcSpec(ushort pid, byte headerCount, int ledCount, double gamma, double scaleR, double scaleG, double scaleB, string label, byte filler)
            {
                Filler = filler;
                Pid = pid; HeaderCount = headerCount; LedCount = ledCount;
                Gamma = gamma; ScaleR = scaleR; ScaleG = scaleG; ScaleB = scaleB;
                Label = label;
            }
        }

        public const ushort TouchpadLightPid = 0x1169;
        /// <summary>The "lightbar" found is the Titan 18 touchpad light.</summary>
        public bool LightbarIsTouchpad { get { return HasLightbar && LightbarProductId == TouchpadLightPid; } }
        /// <summary>True when the detected ALC strip has multiple individually addressable front-bar LEDs (e.g. 53-LED Matrix Lightbar).</summary>
        public bool LightbarSupportsMultiColor { get { return HasLightbar && !LightbarIsTouchpad && LightbarLedCount > 1; } }

        private static readonly AlcSpec[] KnownAlcSpecs =
        {
            // Calibrated on MSI Raider GE68HX 13VF: linear PWM strip with brighter Green/Red than Blue.
            new AlcSpec(0x114B, 0x35, 53, 1.5, 0.58, 0.45, 1.00, "SteelSeries Matrix Lightbar", 0xFF),
            // Colours not calibrated (no white balance known).
            new AlcSpec(TouchpadLightPid, 0x06, 6, 1.5, 1.00, 1.00, 1.00, "SteelSeries touchpad light", 0x00)
        };

        private static string FindAlcPath(out AlcSpec matched)
        {
            matched = null;
            foreach (AlcSpec spec in KnownAlcSpecs)
            {
                string filter = string.Format("vid_{0:x4}&pid_{1:x4}", KlcVid, spec.Pid);
                foreach (string path in EnumHidPaths(filter))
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
                            {
                                matched = spec;
                                return path;
                            }
                        }
                        finally { HidD_FreePreparsedData(ppd); }
                    }
                }
            }
            return null;
        }

        private static string TryFindAlcPath(out AlcSpec matched)
        {
            matched = null;
            try { return FindAlcPath(out matched); } catch { return null; }
        }

        /// <summary>SteelSeries ALC lightbar 525-byte feature report: all LEDs set to one colour. Pure (no hardware access).</summary>
        public static byte[] BuildAlcReport(byte headerCount, int ledCount, byte r, byte g, byte b, byte filler)
        {
            var buf = new byte[KlcFeatureLen];
            buf[0] = 0x00;
            buf[1] = 0x0C; buf[2] = 0x00; buf[3] = headerCount; buf[4] = 0x00;
            int maxSlots = (KlcFeatureLen - 5) / 4;
            for (int i = 0; i < maxSlots; i++) buf[5 + i * 4] = filler;
            int n = Math.Max(0, Math.Min(ledCount, maxSlots));
            for (int i = 0; i < n; i++)
            {
                int o = 5 + i * 4;
                buf[o] = (byte)i; buf[o + 1] = r; buf[o + 2] = g; buf[o + 3] = b;
            }
            return buf;
        }

        /// <summary>SteelSeries ALC lightbar 525-byte feature report with one colour per LED (0..N-1 left to right). Pure (no hardware access).</summary>
        public static byte[] BuildAlcReport(byte headerCount, Color[] ledColors, byte filler)
        {
            var buf = new byte[KlcFeatureLen];
            buf[0] = 0x00;
            buf[1] = 0x0C; buf[2] = 0x00; buf[3] = headerCount; buf[4] = 0x00;
            int maxSlots = (KlcFeatureLen - 5) / 4;
            for (int i = 0; i < maxSlots; i++) buf[5 + i * 4] = filler;
            if (ledColors == null) return buf;
            int n = Math.Max(0, Math.Min(ledColors.Length, maxSlots));
            for (int i = 0; i < n; i++)
            {
                int o = 5 + i * 4;
                Color c = ledColors[i];
                buf[o] = (byte)i; buf[o + 1] = c.R; buf[o + 2] = c.G; buf[o + 3] = c.B;
            }
            return buf;
        }

        /// <summary>Compute uncalibrated per-LED RGB colours (left to right) for a static ALC lightbar pattern. Pure.</summary>
        public static Color[] BuildAlcPatternColors(LightbarPattern pattern, Color startColor, Color endColor, int ledCount)
        {
            int n = Math.Max(0, ledCount);
            var cols = new Color[n];
            if (n == 0) return cols;
            for (int i = 0; i < n; i++)
            {
                if (pattern == LightbarPattern.Gradient && n > 1)
                {
                    double t = i / (double)(n - 1);
                    int r = (int)Math.Round(startColor.R + (endColor.R - startColor.R) * t);
                    int g = (int)Math.Round(startColor.G + (endColor.G - startColor.G) * t);
                    int b = (int)Math.Round(startColor.B + (endColor.B - startColor.B) * t);
                    cols[i] = Color.FromArgb(Math.Max(0, Math.Min(255, r)), Math.Max(0, Math.Min(255, g)), Math.Max(0, Math.Min(255, b)));
                }
                else if (pattern == LightbarPattern.Rainbow)
                {
                    double hue = (360.0 * i) / n;
                    cols[i] = HsvToRgb(hue, 1.0, 1.0);
                }
                else
                {
                    cols[i] = startColor;
                }
            }
            return cols;
        }

        private static Color HsvToRgb(double hueDeg, double sat, double val)
        {
            double h = ((hueDeg % 360.0) + 360.0) % 360.0;
            double c = val * sat;
            double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
            double m = val - c;
            double r1, g1, b1;
            if (h < 60.0) { r1 = c; g1 = x; b1 = 0; }
            else if (h < 120.0) { r1 = x; g1 = c; b1 = 0; }
            else if (h < 180.0) { r1 = 0; g1 = c; b1 = x; }
            else if (h < 240.0) { r1 = 0; g1 = x; b1 = c; }
            else if (h < 300.0) { r1 = x; g1 = 0; b1 = c; }
            else { r1 = c; g1 = 0; b1 = x; }
            return Color.FromArgb(
                Math.Max(0, Math.Min(255, (int)Math.Round((r1 + m) * 255.0))),
                Math.Max(0, Math.Min(255, (int)Math.Round((g1 + m) * 255.0))),
                Math.Max(0, Math.Min(255, (int)Math.Round((b1 + m) * 255.0))));
        }

        private static void MapAlcColor(Color color, double brightnessFactor, AlcSpec spec, out byte outR, out byte outG, out byte outB)
        {
            outR = outG = outB = 0;
            if (brightnessFactor <= 0) return;
            int peak = Math.Max(color.R, Math.Max(color.G, color.B));
            if (peak <= 0) return;

            double r = color.R == 0 ? 0.0 : Math.Pow(color.R / 255.0, spec.Gamma) * spec.ScaleR;
            double g = color.G == 0 ? 0.0 : Math.Pow(color.G / 255.0, spec.Gamma) * spec.ScaleG;
            double b = color.B == 0 ? 0.0 : Math.Pow(color.B / 255.0, spec.Gamma) * spec.ScaleB;

            // Preserve peak brightness so warm colours (red/orange/amber) aren't dimmed when balancing for white.
            double maxCh = Math.Max(r, Math.Max(g, b));
            if (maxCh <= 0) return;
            double targetPeak = (peak / 255.0) * brightnessFactor;
            double gain = targetPeak / maxCh;

            outR = color.R == 0 ? (byte)0 : (byte)Math.Max(1, Math.Min(255, (int)Math.Round(r * gain * 255.0)));
            outG = color.G == 0 ? (byte)0 : (byte)Math.Max(1, Math.Min(255, (int)Math.Round(g * gain * 255.0)));
            outB = color.B == 0 ? (byte)0 : (byte)Math.Max(1, Math.Min(255, (int)Math.Round(b * gain * 255.0)));
        }

        public bool ApplyLightbar(bool on, Color color, int brightnessPct, out string error)
        {
            return ApplyLightbar(on, LightbarPattern.Solid, color, color, brightnessPct, out error);
        }

        public bool ApplyLightbar(bool on, LightbarPattern pattern, Color color1, Color color2, int brightnessPct, out string error)
        {
            if (_lightbarSpec == null)
            {
                error = L.T("No supported SteelSeries ALC lightbar detected.");
                return false;
            }
            int bright = Math.Max(0, Math.Min(100, brightnessPct));
            byte[] buf;
            if (!on || bright <= 0)
            {
                buf = BuildAlcReport(_lightbarSpec.HeaderCount, _lightbarSpec.LedCount, 0, 0, 0, _lightbarSpec.Filler);
            }
            else if (pattern == LightbarPattern.Solid || !LightbarSupportsMultiColor)
            {
                byte r, g, b;
                MapAlcColor(color1, bright / 100.0, _lightbarSpec, out r, out g, out b);
                buf = BuildAlcReport(_lightbarSpec.HeaderCount, _lightbarSpec.LedCount, r, g, b, _lightbarSpec.Filler);
            }
            else
            {
                Color[] raw = BuildAlcPatternColors(pattern, color1, color2, _lightbarSpec.LedCount);
                var mapped = new Color[raw.Length];
                double factor = bright / 100.0;
                for (int i = 0; i < raw.Length; i++)
                {
                    byte r, g, b;
                    MapAlcColor(raw[i], factor, _lightbarSpec, out r, out g, out b);
                    mapped[i] = Color.FromArgb(r, g, b);
                }
                buf = BuildAlcReport(_lightbarSpec.HeaderCount, mapped, _lightbarSpec.Filler);
            }
            return RunHidSessionOnPath(_lightbarPath, L.T("No supported SteelSeries ALC lightbar detected."),
                h => HidD_SetFeature(h, buf, buf.Length), out error);
        }

        /// <summary>The one KLC feature report: every key set to the same colour. Pure (no hardware access).</summary>
        public static byte[] BuildKlcReport(byte r, byte g, byte b)
        {
            var buf = new byte[KlcFeatureLen];
            buf[0] = 0x00;            // report ID (none)
            buf[1] = 0x0C; buf[2] = 0x00; buf[3] = 0x66; buf[4] = 0x00;
            for (int i = 0; i < KlcKeys.Length; i++)
            {
                int o = 5 + i * 4;
                buf[o] = KlcKeys[i]; buf[o + 1] = r; buf[o + 2] = g; buf[o + 3] = b;
            }
            return buf;
        }

        /// <summary>The KLC feature report with one colour per key (same order and length as KlcKeyCodes). Pure.</summary>
        public static byte[] BuildKlcReport(Color[] perKey)
        {
            if (perKey == null || perKey.Length != KlcKeys.Length) throw new ArgumentException("perKey");
            var buf = new byte[KlcFeatureLen];
            buf[1] = 0x0C; buf[3] = 0x66;
            for (int i = 0; i < KlcKeys.Length; i++)
            {
                int o = 5 + i * 4;
                buf[o] = KlcKeys[i]; buf[o + 1] = perKey[i].R; buf[o + 2] = perKey[i].G; buf[o + 3] = perKey[i].B;
            }
            return buf;
        }

        /// <summary>Colour actually sent to a KLC keyboard: brightness, then the white-balance scale per channel.</summary>
        public static Color KlcOutputColor(Color color, int brightnessPct, int wbR, int wbG, int wbB)
        {
            double f = Math.Max(0, Math.Min(100, brightnessPct)) / 100.0;
            return Color.FromArgb(
                ScaleChannel(color.R, f * ClampWhiteBalance(wbR) / 100.0),
                ScaleChannel(color.G, f * ClampWhiteBalance(wbG) / 100.0),
                ScaleChannel(color.B, f * ClampWhiteBalance(wbB) / 100.0));
        }

        private bool ApplyKlc(KeyboardRgbMode mode, Color color, int bright, int speedPct, out string error)
        {
            Dictionary<byte, int> keys = _keyColors;
            var perKey = new Color[KlcKeys.Length];
            for (int i = 0; i < perKey.Length; i++)
            {
                if (mode == KeyboardRgbMode.Off) { perKey[i] = Color.Black; continue; }
                int over;
                Color src = keys.TryGetValue(KlcKeys[i], out over)
                    ? Color.FromArgb((over >> 16) & 0xFF, (over >> 8) & 0xFF, over & 0xFF)
                    : color;
                perKey[i] = KlcOutputColor(src, bright, _wbR, _wbG, _wbB);
            }

            byte[] effect = null;
            byte[][] tables = null;
            if (mode != KeyboardRgbMode.Off && mode != KeyboardRgbMode.Static)
            {
                if (!SupportsEffects)
                {
                    error = L.T("This keyboard supports only Off and Static.");
                    return false;
                }
                Color white = KlcOutputColor(Color.White, bright, _wbR, _wbG, _wbB);
                effect = mode == KeyboardRgbMode.Breathing
                    ? BuildKlcBreathing(KlcOutputColor(color, bright, _wbR, _wbG, _wbB), KlcBreathHalfMs(speedPct))
                    : BuildKlcRainbow(white, KlcRainbowStepsMs(speedPct), mode == KeyboardRgbMode.Wave);
                if (KlcEffectIsFlat(effect))
                {
                    effect = null;                 // nothing would move (black / very dim): plain Static instead
                    mode = KeyboardRgbMode.Static;
                }
                else
                {
                    string bad = ValidateKlcEffect(effect) ?? ValidateKlcRange(effect);
                    if (bad != null)
                    {
                        // Never send a malformed effect: one with no transitions has killed this keyboard's backlight for good.
                        error = "Effect not sent (internal check failed: " + bad + ").";
                        return false;
                    }
                    // Painted keys keep their colour over the effect (static entries next to the effect ones, as GG does).
                    var painted = new Dictionary<byte, Color>();
                    foreach (KeyValuePair<byte, int> kv in keys)
                        painted[kv.Key] = KlcOutputColor(Color.FromArgb((kv.Value >> 16) & 0xFF, (kv.Value >> 8) & 0xFF, kv.Value & 0xFF), bright, _wbR, _wbG, _wbB);
                    tables = BuildKlcEffectTables(painted);
                }
            }
            // GG's static table only where effects are enabled; elsewhere Static stays exactly as in v1.0.35 (0x0C alone).
            if (effect == null && !_klcStaticTablesSent && SupportsEffects)
            {
                var lit = new Dictionary<byte, Color>();
                for (int i = 0; i < KlcKeys.Length; i++) lit[KlcKeys[i]] = perKey[i];
                // GG also lights Home / End (0x4A / 0x4D), which the 0x0C key list doesn't carry.
                Color baseOut = mode == KeyboardRgbMode.Off ? Color.Black : KlcOutputColor(color, bright, _wbR, _wbG, _wbB);
                foreach (byte k in new byte[] { 0x4A, 0x4D }) if (!lit.ContainsKey(k)) lit[k] = baseOut;
                tables = BuildKlcStaticTables(lit);
            }

            byte[] direct = effect == null ? BuildKlcReport(perKey) : null;
            string why = null;
            bool ok = RunHidSession(h =>
            {
                int outLen = KlcOutputLength(h);
                if (outLen != KlcOutputLen)
                {
                    // No commit report: effects can't be used; Static / Off still work through 0x0C alone (as before).
                    if (effect != null)
                    {
                        why = string.Format("this keyboard has no {0}-byte output report (reads {1}); nothing was sent", KlcOutputLen - 1, outLen);
                        return false;
                    }
                    if (!HidD_SetFeature(h, direct, direct.Length)) { why = "colours"; return false; }
                    return true;
                }
                if (tables == null)
                    return HidD_SetFeature(h, direct, direct.Length);   // Static after Static: 0x0C alone, as before
                // Same order and spacing as SteelSeries GG: effect, commit, the four key tables, commit.
                if (effect != null)
                {
                    if (!HidD_SetFeature(h, effect, effect.Length)) { why = "effect"; return false; }
                    Thread.Sleep(KlcGapMs);
                    if (!SendKlcCommit(h)) { why = "commit"; return false; }
                    Thread.Sleep(KlcGapMs);
                }
                for (int t = 0; t < tables.Length; t++)
                {
                    if (!HidD_SetFeature(h, tables[t], tables[t].Length)) { why = "key table " + (t + 1); return false; }
                    Thread.Sleep(KlcGapMs);
                }
                if (!SendKlcCommit(h)) { why = "commit"; return false; }
                if (direct != null)
                {
                    Thread.Sleep(KlcGapMs);
                    if (!HidD_SetFeature(h, direct, direct.Length)) { why = "colours"; return false; }
                }
                return true;
            }, out error);
            if (!ok && why != null)
                error = why.StartsWith("this keyboard") ? "Effects: " + why : string.Format("{0} ({1})", error, why);
            if (ok && tables != null) _klcStaticTablesSent = effect == null;
            else if (!ok && effect != null) _klcStaticTablesSent = false;
            return ok;
        }

        // ---------------- SteelSeries KLC effect engine (what SteelSeries GG sends) ----------------
        // Decoded from a GG capture on a Stealth A16 AI+ (2026-12-17); layout: tools/steelseries-capture/PROTOCOL.md.
        // 0x0E key tables (feature, 524 B): per key base RGB, reactive RGB, ms, effect id, mode (1 static, 0 effect).
        // 0x0B effect (feature, 524 B): up to 16 transitions {id/#, 0, dR, dG, dB, 0, ms LE16}, start colour value<<4.
        // 0x0D commit (output, 64 B). Deltas: trunc((target - current) * 16 / ms) per ms, signed byte.
        private const int KlcOutputLen = 65;   // 64 + report-ID byte
        private const int KlcGapMs = 12;       // GG leaves ~13 ms between reports
        private const byte KlcEffectId = 1;

        // GG's four key tables, in GG's order (24 / 36 / 42 / 11 keys).
        private static readonly byte[][] KlcGgTables =
        {
            new byte[] { 0x29, 0x2a, 0x2b, 0x2c, 0x2d, 0x2e, 0x2f, 0x30, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x66, 0xe0, 0xe1, 0xe2, 0xe3, 0xe4, 0xe5, 0xe6, 0xf0 },
            new byte[] { 0x40, 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4a, 0x4b, 0x4c, 0x4d, 0x4e, 0x4f, 0x50, 0x51, 0x52, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5a, 0x5b, 0x5c, 0x5d, 0x5e, 0x5f, 0x60, 0x61, 0x62, 0x63 },
            new byte[] { 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0a, 0x0b, 0x0c, 0x0d, 0x0e, 0x0f, 0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x1b, 0x1c, 0x1d, 0x1e, 0x1f, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x3a, 0x3b, 0x3c, 0x3d, 0x3e, 0x3f },
            new byte[] { 0x28, 0x31, 0x32, 0x64, 0x87, 0x88, 0x89, 0x8a, 0x8b, 0x90, 0x91 }
        };

        /// <summary>Breathing: one way (colour to dark) in ms for a speed of 0 .. 100 %. The ends are the tested Slow and Fast. Pure.</summary>
        public static int KlcBreathHalfMs(int speedPct)
        {
            double t = Math.Max(0, Math.Min(100, speedPct)) / 100.0;
            return (int)Math.Round(1360.0 * Math.Pow(255.0 / 1360.0, t));
        }

        /// <summary>Wave / Cycle: the six rainbow steps in ms for a speed of 0 .. 100 %. The same length each, so every channel
        /// falls as far as it rose. 33 ms (GG's "Disco") is the shortest step for a full 0-255 swing. Pure.</summary>
        public static int[] KlcRainbowStepsMs(int speedPct)
        {
            double t = Math.Max(0, Math.Min(100, speedPct)) / 100.0;
            int ms = Math.Max(33, (int)Math.Round(100.0 * Math.Pow(0.33, t)));
            return new[] { ms, ms, ms, ms, ms, ms };
        }

        /// <summary>True when no transition changes any colour (all deltas 0): the effect would show nothing. Pure.</summary>
        public static bool KlcEffectIsFlat(byte[] effect)
        {
            int count = effect[1 + 0x96];
            for (int k = 0; k < count; k++)
                for (int c = 2; c <= 4; c++)
                    if (effect[1 + 2 + 8 * k + c] != 0) return false;
            return true;
        }

        private static int KlcDelta(int from, int to, int ms)
        {
            int d = (to - from) * 16 / ms;   // C# division truncates toward zero, as GG does
            return Math.Max(-127, Math.Min(127, d));
        }

        /// <summary>0x0B effect report (525 bytes with the report-ID byte): start colour, then fades to each target. Pure.</summary>
        public static byte[] BuildKlcEffectReport(byte effectId, Color start, Color[] targets, int[] stepMs,
            short waveX, short waveY, bool radiate, ushort waveLength, bool inward)
        {
            if (targets == null || stepMs == null || targets.Length != stepMs.Length || targets.Length < 1 || targets.Length > 16)
                throw new ArgumentException("1 to 16 transitions");
            var deltas = new int[targets.Length][];
            Color cur = start;
            for (int k = 0; k < targets.Length; k++)
            {
                int ms = stepMs[k];
                if (ms < 1 || ms > 0xFFFF) throw new ArgumentException("step ms");
                deltas[k] = new[] { KlcDelta(cur.R, targets[k].R, ms), KlcDelta(cur.G, targets[k].G, ms), KlcDelta(cur.B, targets[k].B, ms) };
                cur = targets[k];
            }
            return BuildKlcEffectRaw(effectId, start, deltas, stepMs, waveX, waveY, radiate, waveLength, inward);
        }

        /// <summary>0x0B effect report from ready-made steps (per channel: 1/16 of a colour unit per ms). Pure.</summary>
        private static byte[] BuildKlcEffectRaw(byte effectId, Color start, int[][] deltas, int[] stepMs,
            short waveX, short waveY, bool radiate, ushort waveLength, bool inward)
        {
            if (deltas.Length != stepMs.Length || deltas.Length < 1 || deltas.Length > 16) throw new ArgumentException("1 to 16 transitions");
            var buf = new byte[KlcFeatureLen];
            byte[] d = new byte[KlcFeatureLen - 1];
            d[0] = 0x0B;
            int total = 0;
            for (int k = 0; k < deltas.Length; k++)
            {
                int ms = stepMs[k];
                if (ms < 1 || ms > 0xFFFF) throw new ArgumentException("step ms");
                int o = 2 + 8 * k;
                d[o] = k == 0 ? effectId : (byte)k;
                for (int c = 0; c < 3; c++)
                {
                    if (deltas[k][c] < -127 || deltas[k][c] > 127) throw new ArgumentException("delta");
                    d[o + 2 + c] = (byte)(sbyte)deltas[k][c];
                }
                d[o + 6] = (byte)(ms & 0xFF); d[o + 7] = (byte)(ms >> 8);
                total += ms;
            }
            if (total > 0xFFFF) throw new ArgumentException("total ms");
            PutLe16(d, 0x84, start.R << 4); PutLe16(d, 0x86, start.G << 4); PutLe16(d, 0x88, start.B << 4);
            d[0x8A] = 0xFF;
            PutLe16(d, 0x8C, (ushort)waveX); PutLe16(d, 0x8E, (ushort)waveY);
            PutLe16(d, 0x90, radiate ? 1 : 0); PutLe16(d, 0x92, radiate ? 1 : 0);
            PutLe16(d, 0x94, waveLength);
            d[0x96] = (byte)deltas.Length;
            PutLe16(d, 0x98, total);
            d[0x9A] = (byte)(inward ? 1 : 0);
            Buffer.BlockCopy(d, 0, buf, 1, d.Length);
            return buf;
        }

        /// <summary>
        /// Breathing: colour -> dark -> the same colour, halfMs each way. The keyboard only takes whole steps per ms, so one
        /// straight fade stops early (white at 100/95/60 % stopped at 0/72/68 on Slow). Each way is therefore three shorter
        /// fades, and every channel runs one step faster in some of them, so it ends at 0 or just above (never below). The way
        /// back is the exact mirror: no drift. Six fades in all, as many as GG's own rainbow. Pure.
        /// </summary>
        public static byte[] BuildKlcBreathing(Color c, int halfMs)
        {
            const int minMs = 34;   // GG's shortest step is 33 ms
            int[] v = { c.R * 16, c.G * 16, c.B * 16 };
            int bestA = halfMs / 3, bestB = halfMs / 3, bestErr = int.MaxValue;
            int grid = halfMs > 600 ? 4 : 1;
            for (int a = minMs; a <= halfMs - 2 * minMs && bestErr > 0; a += grid)
                for (int b = minMs; b <= halfMs - a - minMs; b += grid)
                {
                    int worst = 0;
                    for (int ch = 0; ch < 3; ch++)
                    {
                        int left;
                        KlcExtraSteps(v[ch] % halfMs, a, b, halfMs - a - b, out left);
                        if (left > worst) worst = left;
                    }
                    if (worst < bestErr) { bestErr = worst; bestA = a; bestB = b; if (worst == 0) break; }
                }
            int[] ms = { bestA, bestB, halfMs - bestA - bestB };
            var deltas = new int[6][];
            for (int k = 0; k < 6; k++) deltas[k] = new int[3];
            for (int ch = 0; ch < 3; ch++)
            {
                int ignored, faster = KlcExtraSteps(v[ch] % halfMs, ms[0], ms[1], ms[2], out ignored);
                for (int k = 0; k < 3; k++)
                {
                    int step = v[ch] / halfMs + ((faster >> k) & 1);
                    deltas[k][ch] = -step;
                    deltas[5 - k][ch] = step;
                }
            }
            return BuildKlcEffectRaw(KlcEffectId, c, deltas, new[] { ms[0], ms[1], ms[2], ms[2], ms[1], ms[0] }, 0, 0, false, 0, false);
        }

        // Which of the three fades run one step faster so that together they cover as much of "rest" as fits. Bit k = fade k.
        private static int KlcExtraSteps(int rest, int a, int b, int c, out int left)
        {
            int best = 0; left = rest;
            for (int m = 1; m < 8; m++)
            {
                int sum = ((m & 1) != 0 ? a : 0) + ((m & 2) != 0 ? b : 0) + ((m & 4) != 0 ? c : 0);
                if (sum <= rest && rest - sum < left) { left = rest - sum; best = m; }
            }
            return best;
        }

        /// <summary>No channel may leave 0..255 on the way, and each must end where it started. Null = fine. Pure.</summary>
        public static string ValidateKlcRange(byte[] buf)
        {
            int count = buf[1 + 0x96];
            for (int c = 0; c < 3; c++)
            {
                int start = buf[1 + 0x84 + 2 * c] | (buf[1 + 0x85 + 2 * c] << 8), v = start;
                for (int k = 0; k < count; k++)
                {
                    int o = 1 + 2 + 8 * k;
                    v += (sbyte)buf[o + 2 + c] * (buf[o + 6] | (buf[o + 7] << 8));
                    if (v < 0 || v > 0xFF0) return "colour out of range in fade " + k;
                }
                if (v != start) return "colour drifts";
            }
            return null;
        }

        /// <summary>Rainbow red -> yellow -> green -> cyan -> blue -> magenta -> red at amplitude a (per channel).
        /// wave = GG's "Chakra" wave (origin -6 / 1034, wavelength 213, inward); otherwise GG's "Disco" (origin 1500 / 650,
        /// wavelength 30, outward: every key a different colour, all changing). Pure.</summary>
        public static byte[] BuildKlcRainbow(Color a, int[] stepMs, bool wave)
        {
            Color r = Color.FromArgb(a.R, 0, 0);
            Color[] t =
            {
                Color.FromArgb(a.R, a.G, 0), Color.FromArgb(0, a.G, 0), Color.FromArgb(0, a.G, a.B),
                Color.FromArgb(0, 0, a.B), Color.FromArgb(a.R, 0, a.B), r
            };
            return wave
                ? BuildKlcEffectReport(KlcEffectId, r, t, stepMs, -6, 1034, true, 213, true)
                : BuildKlcEffectReport(KlcEffectId, r, t, stepMs, 1500, 650, true, 30, false);
        }

        /// <summary>Checks a built 0x0B report before it is sent. Null = fine, else what is wrong. Pure.</summary>
        public static string ValidateKlcEffect(byte[] buf)
        {
            if (buf == null || buf.Length != KlcFeatureLen) return "size";
            if (buf[0] != 0 || buf[1] != 0x0B) return "header";
            int b = 1;   // offsets below are in the report without the report-ID byte
            int count = buf[b + 0x96];
            if (count < 1 || count > 16) return "transition count " + count;
            int sum = 0;
            for (int k = 0; k < 16; k++)
            {
                int o = b + 2 + 8 * k;
                int ms = buf[o + 6] | (buf[o + 7] << 8);
                if (k < count)
                {
                    if (ms < 1) return "transition " + k + " has 0 ms";
                    if (k > 0 && buf[o] != k) return "transition " + k + " index";
                    sum += ms;
                }
                else
                {
                    for (int i = 0; i < 8; i++) if (buf[o + i] != 0) return "data after the last transition";
                }
            }
            int total = buf[b + 0x98] | (buf[b + 0x99] << 8);
            if (total < 1 || total != sum) return "total " + total + " ms vs " + sum;
            for (int i = 0; i < 3; i++)
                if ((buf[b + 0x84 + 2 * i] | (buf[b + 0x85 + 2 * i] << 8)) > 0xFF0) return "start colour";
            if (buf[b + 0x8A] != 0xFF || buf[b + 0x8B] != 0) return "separator";
            for (int i = b + 0x9B; i < buf.Length; i++) if (buf[i] != 0) return "trailing data";
            return null;
        }

        private static void PutLe16(byte[] d, int o, int v) { d[o] = (byte)(v & 0xFF); d[o + 1] = (byte)((v >> 8) & 0xFF); }

        private static void PutKlcEntry(byte[] buf, int idx, Color baseC, int ms, byte effect, byte mode, byte key)
        {
            int o = 1 + 4 + 12 * idx;
            buf[o] = baseC.R; buf[o + 1] = baseC.G; buf[o + 2] = baseC.B;
            buf[o + 6] = (byte)(ms & 0xFF); buf[o + 7] = (byte)(ms >> 8);
            buf[o + 8] = effect; buf[o + 9] = mode; buf[o + 11] = key;
        }

        private static byte[] NewKlcTable(int t)
        {
            var buf = new byte[KlcFeatureLen];
            buf[1] = 0x0E; buf[3] = (byte)KlcGgTables[t].Length;
            return buf;
        }

        /// <summary>GG's Static key tables: lit keys mode 1 with their colour; keys not given stay dark. Pure.</summary>
        public static byte[][] BuildKlcStaticTables(IDictionary<byte, Color> lit)
        {
            var res = new byte[4][];
            for (int t = 0; t < 4; t++)
            {
                byte[] buf = NewKlcTable(t);
                for (int i = 0; i < KlcGgTables[t].Length; i++)
                {
                    byte key = KlcGgTables[t][i];
                    Color c;
                    if (key == 0x48) PutKlcEntry(buf, i, Color.Black, 0, 6, 0, key);          // as GG sends it
                    else if (lit != null && lit.TryGetValue(key, out c)) PutKlcEntry(buf, i, c, 300, 0, 1, key);
                    else PutKlcEntry(buf, i, Color.Black, 0, 0, 0, key);
                }
                res[t] = buf;
            }
            return res;
        }

        /// <summary>GG's effect key tables: every key runs effect 1; painted keys stay static in their colour. Pure.</summary>
        public static byte[][] BuildKlcEffectTables(IDictionary<byte, Color> painted)
        {
            var res = new byte[4][];
            for (int t = 0; t < 4; t++)
            {
                byte[] buf = NewKlcTable(t);
                for (int i = 0; i < KlcGgTables[t].Length; i++)
                {
                    byte key = KlcGgTables[t][i];
                    Color c;
                    if (key == 0x48) PutKlcEntry(buf, i, Color.Black, 300, 0, 0, key);       // as GG sends it
                    else if (painted != null && painted.TryGetValue(key, out c)) PutKlcEntry(buf, i, c, 300, 0, 1, key);
                    else PutKlcEntry(buf, i, Color.Black, 300, KlcEffectId, 0, key);
                }
                res[t] = buf;
            }
            return res;
        }

        /// <summary>The 0x0D commit as an output report. Pure.</summary>
        public static byte[] BuildKlcCommit()
        {
            var buf = new byte[KlcOutputLen];
            buf[1] = 0x0D; buf[3] = 0x02;
            return buf;
        }

        private static bool SendKlcCommit(SafeFileHandle h)
        {
            byte[] buf = BuildKlcCommit();
            return HidD_SetOutputReport(h, buf, buf.Length);
        }

        private static int KlcOutputLength(SafeFileHandle h)
        {
            IntPtr ppd;
            if (!HidD_GetPreparsedData(h, out ppd) || ppd == IntPtr.Zero) return -1;
            try
            {
                HIDP_CAPS caps;
                return HidP_GetCaps(ppd, out caps) >= 0 ? caps.OutputReportByteLength : -1;
            }
            finally { HidD_FreePreparsedData(ppd); }
        }

        private static bool IsKnownPid(ushort pid)
        {
            for (int i = 0; i < KnownPids.Length; i++)
            {
                if (KnownPids[i] == pid) return true;
            }
            return false;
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
            return RunHidSessionOnPath(IsSupported ? _devicePath : null,
                L.T("No supported MSI Mystic Light HID keyboard detected."), action, out error);
        }

        private bool RunHidSessionOnPath(string path, string missingError, Func<SafeFileHandle, bool> action, out string error)
        {
            if (string.IsNullOrEmpty(path))
            {
                error = missingError;
                return false;
            }

            lock (ProcessGate)
            {
                if (_disposed)
                {
                    error = L.T("Keyboard RGB controller is disposed.");
                    return false;
                }

                bool owned = false;
                try
                {
                    try { owned = _machineGate.WaitOne(1500); }
                    catch (AbandonedMutexException) { owned = true; }
                    if (!owned)
                    {
                        error = L.T("Timed out waiting for keyboard RGB HID lock.");
                        return false;
                    }

                    using (SafeFileHandle h = CreateFile(path, GenericReadWrite, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
                    {
                        if (h == null || h.IsInvalid)
                        {
                            error = L.F("Could not open keyboard HID device (Win32 error {0}).", Marshal.GetLastWin32Error());
                            return false;
                        }

                        if (!action(h))
                        {
                            error = L.F("HID Feature Report write failed (Win32 error {0}).", Marshal.GetLastWin32Error());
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

        public const int DefaultSpeedPct = 50;

        /// <summary>The speed the keyboard really runs at for speedPct: the one-zone keyboards (MS-1562/1563/1564) have three steps.</summary>
        public int EffectiveSpeedPct(int speedPct)
        {
            return IsSingleZoneProtocol ? SingleZoneSpeed(speedPct) * 50 : speedPct;
        }

        private static int SingleZoneSpeed(int speedPct)
        {
            return Math.Max(0, Math.Min(2, (int)Math.Round(speedPct / 50.0)));
        }

        /// <summary>
        /// Effect period in keyboard ticks for a speed of 0 % (slowest) .. 100 % (fastest). The ends are the former
        /// Slow and Fast presets; the scale between them is geometric, so 50 % is close to the former Medium.
        /// </summary>
        public static ushort EffectTicks(KeyboardRgbMode mode, int speedPct)
        {
            double slow, fast;
            switch (mode)
            {
                case KeyboardRgbMode.Breathing: slow = 600; fast = 120; break;
                case KeyboardRgbMode.Cycle: slow = 800; fast = 200; break;
                case KeyboardRgbMode.Wave: slow = 600; fast = 140; break;
                default: return 100;
            }
            double t = Math.Max(0, Math.Min(100, speedPct)) / 100.0;
            return (ushort)Math.Round(slow * Math.Pow(fast / slow, t));
        }

        public bool Apply(KeyboardRgbMode mode, Color color, int brightnessPct, int speedPct, bool saveToFlash, out string error)
        {
            return Apply(mode, color, brightnessPct, speedPct, saveToFlash, null, out error);
        }

        /// <param name="speedPct">Breathing / Cycle / Wave speed, 0 (slowest) .. 100 (fastest).</param>
        /// <param name="effectColors">Wave / Cycle colours; null or empty = rainbow. One colour = that colour fading to dark and back.</param>
        public bool Apply(KeyboardRgbMode mode, Color color, int brightnessPct, int speedPct, bool saveToFlash, Color[] effectColors, out string error)
        {
            int bright = Math.Max(0, Math.Min(100, brightnessPct));
            if (mode == KeyboardRgbMode.Off || bright <= 0)
            {
                mode = KeyboardRgbMode.Off;
            }

            if (Kind == KeyboardRgbKind.SteelSeriesKlc)
                return ApplyKlc(mode, color, bright, speedPct, out error);
            if (IsSingleZoneProtocol)
            {
                byte[] pkt = BuildSingleZonePacket(mode, color, bright, speedPct, effectColors);
                LastSingleZonePacket = BitConverter.ToString(pkt, 0, 27).Replace('-', ' ');
                return RunHidSession(h => HidD_SetFeature(h, pkt, pkt.Length), out error);
            }

            ushort ticks = EffectTicks(mode, speedPct);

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

        internal static byte[] BuildSingleZonePacket(KeyboardRgbMode mode, Color color, int brightPct, int speedPct, Color[] effectColors)
        {
            byte[] p = new byte[ReportSize];
            p[0] = ReportIdWrite;
            if (mode == KeyboardRgbMode.Off || brightPct <= 0)
            {
                p[4] = 10;   // same bytes as the Alpha 15 Linux script's "off": 02 00 00 00 0A 00...
                return p;
            }
            switch (mode)
            {
                case KeyboardRgbMode.Breathing: p[2] = 2; break;
                case KeyboardRgbMode.Cycle:
                case KeyboardRgbMode.Wave: p[2] = 5; break;
                default: p[2] = 1; break;
            }
            p[3] = (byte)SingleZoneSpeed(speedPct);   // 0 slow, 1 medium, 2 fast
            p[4] = (byte)Math.Max(1, Math.Min(10, (int)Math.Round(brightPct / 10.0)));

            Color[] cols;
            if (p[2] == 5)
            {
                cols = effectColors != null && effectColors.Length > 0
                    ? effectColors
                    : new[] { Color.FromArgb(255, 0, 0), Color.FromArgb(255, 255, 0), Color.FromArgb(0, 255, 0),
                              Color.FromArgb(0, 255, 255), Color.FromArgb(0, 0, 255), Color.FromArgb(255, 0, 255) };
            }
            else cols = new[] { color };
            int n = Math.Min(7, cols.Length);
            p[5] = (byte)n;
            for (int i = 0; i < n; i++)
            {
                p[6 + i * 3] = cols[i].R;
                p[7 + i * 3] = cols[i].G;
                p[8 + i * 3] = cols[i].B;
            }
            return p;
        }

        public bool RestoreFlashProfile(out string error)
        {
            if (!SavesToFlash && IsSupported)
            {
                error = L.T("This keyboard does not store lighting.");
                return false;
            }
            if (IsSingleZoneProtocol) { error = L.T("This keyboard does not store lighting."); return false; }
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
