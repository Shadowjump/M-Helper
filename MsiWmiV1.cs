using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace MHelper.Hardware
{
    /// <summary>
    /// MSI's older ACPI-WMI interface, for laptops whose BIOS has no MSI_ACPI method block (GUID ABBC0F6E).
    /// The BIOS exposes WMI data blocks instead: each instance index of a block reads / writes one EC byte
    /// (ACPI WQxx / WSxx methods, served by Windows' wmiacpi.sys, no driver). Which index is which byte differs
    /// per BIOS, so only profiles decoded from a real DSDT are used (WmiV1Profiles); unknown firmware stays unsupported.
    /// </summary>
    internal sealed class WmiV1Block
    {
        public readonly string Key;        // _WDG object id, e.g. "AH"
        public readonly string Guid;
        public readonly string OwnClass;   // registered by M-Helper (WmiV1Schema)
        public readonly string MsiClass;   // registered by MSI software, used if ours can't be registered
        public readonly string MsiProp;
        public readonly int MinInstances;

        public WmiV1Block(string key, string guid, string ownClass, string msiClass, string msiProp, int minInstances)
        {
            Key = key; Guid = guid; OwnClass = ownClass; MsiClass = msiClass; MsiProp = msiProp; MinInstances = minInstances;
        }

        public static readonly WmiV1Block Software = new WmiV1Block("AA", "24418D6A-0A79-524C-9AB1-18B78CA68CE7", "MHelper_MsiV1Software", "MSI_Software", "Software", 34);
        public static readonly WmiV1Block Cpu = new WmiV1Block("AF", "BD2A216F-2FB9-A640-B807-DDDBAD656891", "MHelper_MsiV1Cpu", "MSI_CPU", "CPU", 18);
        public static readonly WmiV1Block Vga = new WmiV1Block("AG", "1EC3EC7A-1E9B-E74A-9026-CF122B0BBD21", "MHelper_MsiV1Vga", "MSI_VGA", "VGA", 18);
        public static readonly WmiV1Block System = new WmiV1Block("AH", "A1753D7B-B621-DE4A-B41A-55716A0ECE7A", "MHelper_MsiV1System", "MSI_System", "System", 10);
        public static readonly WmiV1Block Ap = new WmiV1Block("AI", "A1753D7C-B621-DE4A-B41A-55716A0ECE7A", "MHelper_MsiV1Ap", "MSI_AP", "AP", 8);
        public static readonly WmiV1Block Device = new WmiV1Block("AB", "4AFBD56B-9F91-8F49-81F5-995BA73822AF", "MHelper_MsiV1Device", "MSI_Device", "Device", 4);

        public static readonly WmiV1Block[] All = { Software, Cpu, Vga, System, Ap, Device };
    }

    /// <summary>
    /// One EC byte: through a data block (Block + Index), or, where no ACPI method reaches it, directly through PawnIO
    /// (Block null, DirectAddress). Writable only where M-Helper writes. WriteMask != 0: only those bits may change
    /// (the rest of the byte is read first and must stay as it is).
    /// </summary>
    internal struct WmiV1Slot
    {
        public readonly WmiV1Block Block;
        public readonly int Index;
        public readonly bool Writable;
        public readonly int DirectAddress;
        public readonly byte WriteMask;
        public bool IsDirect { get { return Block == null; } }
        public WmiV1Slot(WmiV1Block block, int index, bool writable, byte writeMask)
        {
            Block = block; Index = index; Writable = writable; DirectAddress = -1; WriteMask = writeMask;
        }
        public WmiV1Slot(int directAddress, byte writeMask)
        {
            Block = null; Index = -1; Writable = true; DirectAddress = directAddress; WriteMask = writeMask;
        }
    }

    /// <summary>
    /// Index maps decoded from a real DSDT, keyed by M-Helper's own register numbers (MsiAcpi.Reg*).
    /// Anything not listed reads null and never writes (charge limit, Cooler Boost, Fn/Win, webcam, MUX).
    /// </summary>
    internal sealed class WmiV1Profile
    {
        public readonly string Name;
        public readonly string EcPrefix;       // EC firmware prefix this map was decoded for
        public readonly string LayoutName;     // msi-ec layout the firmware must also match
        public readonly int MaxFanSpeedPct;
        public readonly int[] StockCpuSpeeds;  // Auto table from the EC dump (fallback when it can't be read at start)
        public readonly int[] StockGpuSpeeds;
        public readonly string Notes;
        private readonly Dictionary<byte, WmiV1Slot> _map = new Dictionary<byte, WmiV1Slot>();

        public WmiV1Profile(string name, string ecPrefix, string layoutName, int maxFan, int[] stockCpu, int[] stockGpu, string notes)
        {
            Name = name; EcPrefix = ecPrefix; LayoutName = layoutName; MaxFanSpeedPct = maxFan;
            StockCpuSpeeds = stockCpu; StockGpuSpeeds = stockGpu; Notes = notes;
        }

        public void Map(byte mhelperReg, WmiV1Block block, int index, bool writable, byte writeMask = 0)
        {
            _map[mhelperReg] = new WmiV1Slot(block, index, writable, writeMask);
        }

        /// <summary>A byte no ACPI / WMI method reaches: written straight to EC RAM through PawnIO (needs PawnIO).</summary>
        public void MapDirect(byte mhelperReg, int ecAddress, byte writeMask)
        {
            _map[mhelperReg] = new WmiV1Slot(ecAddress, writeMask);
        }

        /// <summary>Mic-key LED bit on this EC (M-Helper's own map uses 0x02).</summary>
        public byte MicLedMask = 0x02;

        public bool TryGet(byte mhelperReg, out WmiV1Slot slot) { return _map.TryGetValue(mhelperReg, out slot); }
        public bool Has(byte mhelperReg) { return _map.ContainsKey(mhelperReg); }
    }

    internal static class WmiV1Profiles
    {
        /// <summary>Software block indexes 6..33 = EC 0xA0..0xBB: firmware version (12 chars) + build date / time.</summary>
        public const int FirmwareFirstIndex = 6;
        public const int FirmwareLength = 28;

        /// <summary>
        /// Alpha 15 B5EE / B5EEK (MS-158L, EC 158LEMS1.1xx, BIOS E158LAMS.108). Decoded from the DSDT in a tester's
        /// EC dump (12-11) by field offset, not by field name (TDBE / TDBF really sit at 0xBC / 0xBD).
        /// Confirmed on the laptop (12-13): System[7] Eco / Extreme writes change CPU power and fans both ways.
        /// MSI_AP[1] is never used: its read stores a constant into EC 0xCE.
        /// </summary>
        public static readonly WmiV1Profile Alpha15 = Build158L();

        private static WmiV1Profile Build158L()
        {
            var p = new WmiV1Profile("158L", "158LEMS1.", "G1_2", 100,
                new[] { 38, 43, 48, 54, 60, 70, 85 }, new[] { 0, 43, 48, 54, 60, 70, 85 },
                "CPU fan RPM from EC 0xCC/0xCD (unconfirmed)");
            WmiV1Block cpu = WmiV1Block.Cpu, vga = WmiV1Block.Vga, sys = WmiV1Block.System, ap = WmiV1Block.Ap;

            p.Map(MsiAcpi.RegShiftMode, sys, 7, true);           // EC 0xF2 (C4 Extreme / C1 Balanced / C2 Eco)
            p.Map(MsiAcpi.RegFanMode, sys, 9, true);             // EC 0xF4 (0D Auto / 1D Silent / 8D Advanced)

            p.Map(MsiAcpi.RegCpuTemp, cpu, 1, false);            // EC 0x68
            p.Map(MsiAcpi.RegCpuFanLiveDuty, cpu, 2, false);     // EC 0x71
            for (int i = 0; i < 6; i++) p.Map((byte)(MsiAcpi.RegCpuFanTempsBase + i), cpu, 5 + i, false);   // EC 0x6A..0x6F
            for (int i = 0; i < 7; i++) p.Map((byte)(MsiAcpi.RegCpuFanSpeedsBase + i), cpu, 11 + i, true);  // EC 0x72..0x78

            p.Map(MsiAcpi.RegGpuTemp, vga, 1, false);            // EC 0x80
            p.Map(MsiAcpi.RegGpuFanLiveDuty, vga, 2, false);     // EC 0x89
            for (int i = 0; i < 6; i++) p.Map((byte)(MsiAcpi.RegGpuFanTempsBase + i), vga, 5 + i, false);   // EC 0x82..0x87
            for (int i = 0; i < 7; i++) p.Map((byte)(MsiAcpi.RegGpuFanSpeedsBase + i), vga, 11 + i, true);  // EC 0x8A..0x90

            // Fan RPM (read only). GPU fan = EC 0xCA/0xCB (tester: 0 at GPU duty 0, live at 43 %).
            // CPU fan: EC 0xCC/0xCD (live in both reads); 0xC8/0xC9 read 2 at 70 % CPU duty. Not certain.
            p.Map(MsiAcpi.RegFan1RpmHi, ap, 3, false);           // EC 0xCC
            p.Map(MsiAcpi.RegFan1RpmLo, ap, 2, false);           // EC 0xCD
            p.Map(MsiAcpi.RegFan2RpmHi, ap, 5, false);           // EC 0xCA
            p.Map(MsiAcpi.RegFan2RpmLo, ap, 4, false);           // EC 0xCB

            // msi-ec G1_2 (agrees with the dump): webcam 0x2E bit 1, mic-key LED 0x2B bit 2. Both in MSI_Device
            // (WSAB 0 / 2 are plain stores); only that bit is ever changed.
            WmiV1Block dev = WmiV1Block.Device;
            p.Map(MsiAcpi.RegWebcam, dev, 0, true, 0x02);        // EC 0x2E
            p.Map(MsiAcpi.RegMicMuteLed, dev, 2, true, 0x04);    // EC 0x2B (M-Helper's 0x2C bit 1 on the A18)
            p.MicLedMask = 0x04;

            // Not in any ACPI method of this DSDT (0x98 / 0xEF have no field at all; 0xBF only names bits 0-1):
            // direct EC through PawnIO. Charge limit = 0x80 + % (0x80 = never set), Cooler Boost bit 7,
            // Fn/Win bit 4 (msi-ec invert = true, same as the A18: bit set = swapped).
            p.MapDirect(MsiAcpi.RegChargeLimit, 0xEF, 0xFF);
            p.MapDirect(MsiAcpi.RegCoolerBoost, 0x98, 0x80);
            p.MapDirect(MsiAcpi.RegFnWinSwap, 0xBF, 0x10);
            return p;
        }

        public static WmiV1Profile Find(string ecFirmware)
        {
            if (string.IsNullOrEmpty(ecFirmware)) return null;
            if (ecFirmware.StartsWith(Alpha15.EcPrefix, StringComparison.Ordinal)) return Alpha15;
            return null;
        }
    }

    /// <summary>M-Helper's own MOF classes for the v1 data blocks, so MSI software doesn't have to be installed.</summary>
    internal static class WmiV1Schema
    {
        public const string Prop = "Value";
        private const string Version = "MHelper MSI WMI v1 blocks 2";

        private static string BuildMof()
        {
            var sb = new StringBuilder();
            sb.Append("#pragma namespace(\"\\\\\\\\.\\\\root\\\\WMI\")\r\n\r\n");
            foreach (WmiV1Block b in WmiV1Block.All)
            {
                sb.Append("[WMI, dynamic: ToInstance, provider(\"WmiProv\"), Locale(\"MS\\\\0x409\"), Description(\"")
                  .Append(Version).Append("\"), guid(\"{").Append(b.Guid).Append("}\")]\r\n")
                  .Append("class ").Append(b.OwnClass).Append("\r\n{\r\n")
                  .Append("    [key, read] string InstanceName;\r\n")
                  .Append("    [read] boolean Active;\r\n")
                  .Append("    [WmiDataId(1), read, write] uint8 ").Append(Prop).Append(";\r\n")
                  .Append("};\r\n\r\n");
            }
            return sb.ToString();
        }

        public static bool IsRegistered()
        {
            foreach (WmiV1Block b in WmiV1Block.All)
            {
                try
                {
                    using (var cls = new ManagementClass(@"root\WMI", b.OwnClass, null))
                    {
                        cls.Get();
                        if (!string.Equals(cls.Qualifiers["Description"].Value as string, Version, StringComparison.Ordinal)) return false;
                    }
                }
                catch { return false; }
            }
            return true;
        }

        /// <summary>Caller holds the machine-wide EC mutex or runs before anything else touches WMI.</summary>
        public static string EnsureRegisteredUnlocked()
        {
            if (IsRegistered()) return null;
            string mof = BuildMof();
            string err = WmiSchema.Compile(mof);
            if (err != null)
            {
                Remove();
                err = WmiSchema.Compile(mof);
            }
            return err;
        }

        public static void Remove()
        {
            foreach (WmiV1Block b in WmiV1Block.All)
            {
                try
                {
                    using (var cls = new ManagementClass(@"root\WMI", b.OwnClass, null))
                        cls.Delete();
                }
                catch { }
            }
        }
    }

    /// <summary>Reads / writes single EC bytes through the v1 data blocks. Not thread-safe: MsiAcpi serializes every call.</summary>
    internal sealed class WmiV1Channel : IDisposable
    {
        private sealed class Bound
        {
            public string ClassName;
            public string Prop;
            public string InstancePrefix;   // e.g. "ACPI\PNP0C14\0_"; instance i = prefix + i
            public int Count;
        }

        private ManagementScope _scope;
        private readonly Dictionary<WmiV1Block, Bound> _bound = new Dictionary<WmiV1Block, Bound>();
        private bool _useOwnClasses;
        private bool _simulated;
        public bool Broken { get; private set; }

        /// <summary>"own classes" or "MSI's classes", for the report.</summary>
        public string ClassSource { get { return _useOwnClasses ? "M-Helper classes" : "MSI's classes"; } }

        /// <summary>
        /// Test seam (set by reflection from a harness only): when set, no WMI is touched and every read / write goes to
        /// these delegates (block key, index[, value]); a read returning -1 = failed.
        /// </summary>
        internal static Func<string, int, int> SimRead = null;
        internal static Func<string, int, int, bool> SimWrite = null;

        public static WmiV1Channel TryOpen(out string error)
        {
            if (SimRead != null && SimWrite != null)
            {
                error = null;
                return new WmiV1Channel { _useOwnClasses = true, _simulated = true };
            }
            var ch = new WmiV1Channel();
            ch._useOwnClasses = WmiV1Schema.EnsureRegisteredUnlocked() == null;
            if (ch.Bind(out error)) return ch;
            if (ch._useOwnClasses)
            {
                // Our classes compiled but didn't bind: try MSI's, in case MSI software is installed.
                ch._useOwnClasses = false;
                string err2;
                if (ch.Bind(out err2)) { error = null; return ch; }
            }
            ch.Dispose();
            return null;
        }

        public bool Reconnect()
        {
            if (_simulated) { Broken = false; return true; }
            string err;
            if (_useOwnClasses) WmiV1Schema.EnsureRegisteredUnlocked();
            bool ok = Bind(out err);
            Broken = !ok;
            return ok;
        }

        private bool Bind(out string error)
        {
            _bound.Clear();
            try
            {
                var scope = new ManagementScope(@"\\.\root\WMI");
                scope.Connect();
                _scope = scope;

                // Only the System block is enumerated (every index there is a plain read). Enumerating MSI_AP would run
                // its index 1, which writes EC 0xCE. All blocks of one PNP0C14 device share the instance-name prefix.
                string sysCls = _useOwnClasses ? WmiV1Block.System.OwnClass : WmiV1Block.System.MsiClass;
                string prefix = null;
                int sysCount = 0;
                using (var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT InstanceName FROM " + sysCls)))
                using (ManagementObjectCollection col = searcher.Get())
                {
                    foreach (ManagementBaseObject o in col)
                    {
                        using (o)
                        {
                            sysCount++;
                            string name = o["InstanceName"] as string;
                            if (name != null && name.EndsWith("_0", StringComparison.Ordinal) && prefix == null)
                                prefix = name.Substring(0, name.Length - 1);
                        }
                    }
                }
                if (prefix == null || sysCount < WmiV1Block.System.MinInstances)
                {
                    _scope = null;
                    error = string.Format("{0}: {1} instance(s), need {2}", sysCls, sysCount, WmiV1Block.System.MinInstances);
                    return false;
                }

                foreach (WmiV1Block b in WmiV1Block.All)
                {
                    string cls = _useOwnClasses ? b.OwnClass : b.MsiClass;
                    string prop = _useOwnClasses ? WmiV1Schema.Prop : b.MsiProp;
                    _bound[b] = new Bound { ClassName = cls, Prop = prop, InstancePrefix = prefix, Count = b == WmiV1Block.System ? sysCount : b.MinInstances };
                    // Index 0 and the last index this code uses must both exist (MSI_AP: 0 and 7, never 1).
                    using (ManagementObject first = Open(b, 0))
                    using (ManagementObject last = Open(b, b.MinInstances - 1))
                    {
                        if (first == null || last == null || first[prop] == null || last[prop] == null)
                        {
                            _bound.Clear();
                            _scope = null;
                            error = cls + ": instances missing";
                            return false;
                        }
                    }
                }
                Broken = false;
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                _bound.Clear();
                _scope = null;
                error = ex.Message;
                return false;
            }
        }

        private ManagementObject Open(WmiV1Block block, int index)
        {
            Bound b;
            if (_scope == null || !_bound.TryGetValue(block, out b) || index < 0 || index >= b.Count) return null;
            string inst = b.InstancePrefix + index.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
            string path = b.ClassName + ".InstanceName=\"" + inst.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            var mo = new ManagementObject(_scope, new ManagementPath(path), null);
            mo.Get();
            return mo;
        }

        public byte? Read(WmiV1Block block, int index)
        {
            if (_simulated)
            {
                int v = SimRead(block.Key, index);
                return v < 0 ? (byte?)null : (byte)v;
            }
            if (Broken) return null;
            try
            {
                using (ManagementObject mo = Open(block, index))
                {
                    if (mo == null) return null;
                    object v = mo[_bound[block].Prop];
                    if (v == null) return null;
                    return Convert.ToByte(v, global::System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            catch (COMException) { Broken = true; return null; }
            catch (ManagementException) { Broken = true; return null; }
            catch { return null; }
        }

        public bool Write(WmiV1Block block, int index, byte value)
        {
            if (_simulated) return SimWrite(block.Key, index, value);
            if (Broken) return false;
            try
            {
                using (ManagementObject mo = Open(block, index))
                {
                    if (mo == null) return false;
                    mo[_bound[block].Prop] = value;
                    mo.Put();
                    return true;
                }
            }
            catch (COMException) { Broken = true; return false; }
            catch (ManagementException) { Broken = true; return false; }
            catch { return false; }
        }

        /// <summary>EC firmware string from Software[6..33] (EC 0xA0..0xBB), same shape as Get_EC's 28 chars.</summary>
        public string ReadFirmware()
        {
            var bytes = new byte[WmiV1Profiles.FirmwareLength];
            for (int i = 0; i < bytes.Length; i++)
            {
                byte? b = Read(WmiV1Block.Software, WmiV1Profiles.FirmwareFirstIndex + i);
                if (!b.HasValue) return i >= 12 ? Encoding.ASCII.GetString(bytes, 0, i).TrimEnd('\0', ' ') : null;
                bytes[i] = b.Value;
            }
            return Encoding.ASCII.GetString(bytes).TrimEnd('\0', ' ');
        }

        public string Describe()
        {
            Bound b;
            return _bound.TryGetValue(WmiV1Block.System, out b) ? b.ClassName + " (" + ClassSource + ")" : "unbound";
        }

        public void Dispose()
        {
            _bound.Clear();
            _scope = null;
        }
    }
}
