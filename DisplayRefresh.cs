using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MHelper
{
    /// <summary>Refresh rate of the laptop's built-in panel (found via QueryDisplayConfig, output technology = internal).</summary>
    internal static class DisplayRefresh
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion;
            public short dmDriverVersion;
            public short dmSize;
            public short dmDriverExtra;
            public int dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public int dmDisplayOrientation;
            public int dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel;
            public int dmPelsWidth;
            public int dmPelsHeight;
            public int dmDisplayFlags;
            public int dmDisplayFrequency;
            public int dmICMMethod;
            public int dmICMIntent;
            public int dmMediaType;
            public int dmDitherType;
            public int dmReserved1;
            public int dmReserved2;
            public int dmPanningWidth;
            public int dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsEx(string deviceName, ref DEVMODE devMode, IntPtr hwnd, int flags, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPaths, out uint numModes);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(uint flags, ref uint numPaths, IntPtr paths, ref uint numModes, IntPtr modes, IntPtr topologyId);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(IntPtr packet);

        private const int ENUM_CURRENT_SETTINGS = -1;
        private const int DM_DISPLAYFREQUENCY = 0x400000;
        private const int CDS_UPDATEREGISTRY = 0x01;
        private const int DISP_CHANGE_SUCCESSFUL = 0;
        private const uint QDC_ONLY_ACTIVE_PATHS = 0x2;
        private const int PathSize = 72, ModeSize = 64;
        private const uint TechInternal = 0x80000000, TechDpEmbedded = 11, TechUdiEmbedded = 13;

        /// <summary>GDI name (\\.\DISPLAYn) of the active built-in panel, or null (lid closed / external only).</summary>
        public static string InternalDisplayName()
        {
            uint np, nm;
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out np, out nm) != 0 || np == 0) return null;
            IntPtr paths = Marshal.AllocHGlobal((int)(np * PathSize));
            IntPtr modes = Marshal.AllocHGlobal((int)(Math.Max(1, nm) * ModeSize));
            try
            {
                if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return null;
                for (int i = 0; i < np; i++)
                {
                    IntPtr p = new IntPtr(paths.ToInt64() + i * PathSize);
                    // sourceInfo: adapterId(8) id(4) modeIdx(4) flags(4) | targetInfo: adapterId(8) id(4) modeIdx(4) outputTechnology(4) ...
                    uint tech = (uint)Marshal.ReadInt32(p, 20 + 16);
                    if (tech != TechInternal && tech != TechDpEmbedded && tech != TechUdiEmbedded) continue;
                    long adapter = Marshal.ReadInt64(p, 0);
                    int sourceId = Marshal.ReadInt32(p, 8);
                    string name = SourceGdiName(adapter, sourceId);
                    if (!string.IsNullOrEmpty(name)) return name;
                }
                return null;
            }
            finally
            {
                Marshal.FreeHGlobal(paths);
                Marshal.FreeHGlobal(modes);
            }
        }

        private static string SourceGdiName(long adapter, int sourceId)
        {
            const int size = 20 + 64;
            IntPtr pkt = Marshal.AllocHGlobal(size);
            try
            {
                for (int i = 0; i < size; i++) Marshal.WriteByte(pkt, i, 0);
                Marshal.WriteInt32(pkt, 0, 1);        // DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME
                Marshal.WriteInt32(pkt, 4, size);
                Marshal.WriteInt64(pkt, 8, adapter);
                Marshal.WriteInt32(pkt, 16, sourceId);
                if (DisplayConfigGetDeviceInfo(pkt) != 0) return null;
                return Marshal.PtrToStringUni(new IntPtr(pkt.ToInt64() + 20));
            }
            finally { Marshal.FreeHGlobal(pkt); }
        }

        private static DEVMODE NewMode()
        {
            var dm = new DEVMODE();
            dm.dmDeviceName = new string('\0', 32);
            dm.dmFormName = new string('\0', 32);
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            return dm;
        }

        public static int CurrentHz(string device)
        {
            if (device == null) return 0;
            DEVMODE cur = NewMode();
            return EnumDisplaySettings(device, ENUM_CURRENT_SETTINGS, ref cur) ? cur.dmDisplayFrequency : 0;
        }

        /// <summary>Refresh rates offered at the current resolution, ascending.</summary>
        public static List<int> AvailableHz(string device)
        {
            var list = new List<int>();
            if (device == null) return list;
            DEVMODE cur = NewMode();
            if (!EnumDisplaySettings(device, ENUM_CURRENT_SETTINGS, ref cur)) return list;
            for (int i = 0; i < 1000; i++)
            {
                DEVMODE m = NewMode();
                if (!EnumDisplaySettings(device, i, ref m)) break;
                if (m.dmPelsWidth == cur.dmPelsWidth && m.dmPelsHeight == cur.dmPelsHeight &&
                    m.dmBitsPerPel == cur.dmBitsPerPel && m.dmDisplayFrequency > 1 && !list.Contains(m.dmDisplayFrequency))
                    list.Add(m.dmDisplayFrequency);
            }
            list.Sort();
            return list;
        }

        /// <summary>Sets the built-in panel to hz (0 = leave, -1 = lowest, -2 = highest). True when it is at the wanted rate.</summary>
        public static bool SetInternal(int hz, out string result) { bool changed; return SetInternal(hz, out result, out changed); }

        /// <param name="changed">The rate was switched by this call (false: it was already right, or it failed).</param>
        public static bool SetInternal(int hz, out string result, out bool changed)
        {
            changed = false;
            result = null;
            if (hz == 0) return true;
            string dev = InternalDisplayName();
            if (dev == null) { result = L.T("built-in screen not active"); return false; }
            List<int> rates = AvailableHz(dev);
            if (rates.Count == 0) { result = L.T("no refresh rates found"); return false; }
            int target = hz == -1 ? rates[0] : hz == -2 ? rates[rates.Count - 1] : Nearest(rates, hz);
            if (Math.Abs(CurrentHz(dev) - target) <= 1) { result = target + " Hz"; return true; }   // 59 and 60 can both mean 59.94
            DEVMODE cur = NewMode();
            if (!EnumDisplaySettings(dev, ENUM_CURRENT_SETTINGS, ref cur)) { result = L.T("could not read display mode"); return false; }
            cur.dmDisplayFrequency = target;
            cur.dmFields = DM_DISPLAYFREQUENCY;
            int rc = ChangeDisplaySettingsEx(dev, ref cur, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
            result = rc == DISP_CHANGE_SUCCESSFUL ? target + " Hz" : L.F("display refused {0} Hz ({1})", target, rc);
            changed = rc == DISP_CHANGE_SUCCESSFUL;
            return changed;
        }

        private const uint QDC_VIRTUAL_MODE_AWARE = 0x10, QDC_VIRTUAL_REFRESH_RATE_AWARE = 0x40;
        private const int PATH_BOOST_REFRESH_RATE = 0x10, TargetTech = 36, PathFlags = 68;

        /// <summary>Windows 11's "Dynamic refresh rate" on the built-in panel; null = can't tell (Windows 10, panel off).</summary>
        public static bool? DynamicRate()
        {
            uint np, nm, q = QDC_ONLY_ACTIVE_PATHS | QDC_VIRTUAL_MODE_AWARE | QDC_VIRTUAL_REFRESH_RATE_AWARE;
            if (GetDisplayConfigBufferSizes(q, out np, out nm) != 0 || np == 0) return null;
            IntPtr paths = Marshal.AllocHGlobal((int)(np * PathSize)), modes = Marshal.AllocHGlobal((int)(Math.Max(1, nm) * ModeSize));
            try
            {
                if (QueryDisplayConfig(q, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return null;
                for (int i = 0; i < np; i++)
                {
                    uint tech = (uint)Marshal.ReadInt32(paths, i * PathSize + TargetTech);
                    if (tech == TechInternal || tech == TechDpEmbedded || tech == TechUdiEmbedded)
                        return (Marshal.ReadInt32(paths, i * PathSize + PathFlags) & PATH_BOOST_REFRESH_RATE) != 0;
                }
                return null;
            }
            finally { Marshal.FreeHGlobal(paths); Marshal.FreeHGlobal(modes); }
        }

        private static int Nearest(List<int> rates, int hz)
        {
            int best = rates[0];
            foreach (int r in rates) if (Math.Abs(r - hz) < Math.Abs(best - hz)) best = r;
            return best;
        }
    }
}
