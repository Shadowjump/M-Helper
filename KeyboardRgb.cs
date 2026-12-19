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
        /// <summary>SteelSeries per-key controller ("KLC", 1038:1122 / 113A): Off / Static only, nothing saved in the keyboard.</summary>
        SteelSeriesKlc = 2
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
        /// <summary>Breathing / Cycle / Wave run inside the keyboard (Mystic Light only).</summary>
        public bool SupportsEffects { get { return Kind == KeyboardRgbKind.MysticLight; } }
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
        //   0..4 = touchpad; 5 = a second light, not identified. Confirmed on that laptop (#4).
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
            if (_lightbarSpec == null)
            {
                error = L.T("No supported SteelSeries ALC lightbar detected.");
                return false;
            }
            int bright = Math.Max(0, Math.Min(100, brightnessPct));
            byte r = 0, g = 0, b = 0;
            if (on && bright > 0)
                MapAlcColor(color, bright / 100.0, _lightbarSpec, out r, out g, out b);
            byte[] buf = BuildAlcReport(_lightbarSpec.HeaderCount, _lightbarSpec.LedCount, r, g, b, _lightbarSpec.Filler);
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

        private bool ApplyKlc(KeyboardRgbMode mode, Color color, int bright, out string error)
        {
            if (mode != KeyboardRgbMode.Off && mode != KeyboardRgbMode.Static)
            {
                error = L.T("This keyboard supports only Off and Static.");
                return false;
            }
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
            byte[] buf = BuildKlcReport(perKey);
            return RunHidSession(h => HidD_SetFeature(h, buf, buf.Length), out error);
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
                return ApplyKlc(mode, color, bright, out error);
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
