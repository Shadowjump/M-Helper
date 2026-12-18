// M-Helper EC Dump: a one-shot, read-only diagnostic for MSI laptops that M-Helper cannot talk to
// (no MSI ACPI-WMI interface). It writes one text file for the developer:
//   - system block (no serials / UUIDs / names), ACPI WMI devices, the _WDG GUID blocks from the ACPI tables,
//     the matching root\WMI classes (names, methods; nothing is called),
//   - EC RAM 0x00-0xFF read directly over ports 0x62/0x66 through the PawnIO driver + official LpcACPIEC module,
//   - the ACPI DSDT (gzip + base64).
// EC access here is the ACPI "read byte" command (0x80) only. There is no code path that sends a write command.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Management;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("M-Helper EC Dump")]
[assembly: AssemblyProduct("M-Helper EC Dump")]
[assembly: AssemblyDescription("Read-only hardware dump for M-Helper development")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
// Runs elevated, often from Downloads: native DLLs only from System32, never a planted copy next to the exe.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace MHelperEcDump
{
    internal static class Program
    {

        [STAThread]
        private static int Main(string[] args)
        {
            string outPath = null;
            bool quiet = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--quiet") quiet = true;
                else if (args[i] == "--out" && i + 1 < args.Length) outPath = args[++i];
                else if (args[i] == "--verify-installer")
                {
                    // Developer check: download the pinned PawnIO installer and verify it, without running it.
                    string verr = PawnIoSetup.Install(false);
                    if (verr != null && outPath != null) { try { File.WriteAllText(outPath, verr); } catch { } }
                    return verr == null ? 0 : 4;
                }
            }

            Application.EnableVisualStyles();
            if (!quiet)
            {
                DialogResult r = MessageBox.Show(
                    "This tool collects hardware information for the M-Helper developer.\r\n\r\n" +
                    "It only reads. Nothing on your laptop is changed.\r\n" +
                    "It saves one text file on your Desktop. No serial numbers, computer name or user name are included, and nothing is sent anywhere.\r\n\r\n" +
                    "It takes a few seconds. Continue?",
                    "M-Helper EC Dump", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
                if (r != DialogResult.OK) return 1;

                if (!EcDump.IsDriverReachable())
                {
                    r = MessageBox.Show(
                        "Reading the EC needs the PawnIO driver, which is not installed on this laptop.\r\n\r\n" +
                        "Download and install PawnIO " + PawnIoSetup.Version + " now?\r\n\r\n" +
                        "It is a Microsoft-signed driver (the same one FanControl and LibreHardwareMonitor use), downloaded from its official GitHub page and checked before it runs. " +
                        "It stays installed; you can remove it later under Windows Settings > Apps.\r\n\r\n" +
                        "Yes = install it and continue.\r\nNo = continue without the EC part.",
                        "M-Helper EC Dump", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                    if (r == DialogResult.Cancel) return 1;
                    if (r == DialogResult.Yes)
                    {
                        Cursor.Current = Cursors.WaitCursor;
                        string ierr = PawnIoSetup.Install(true);
                        Cursor.Current = Cursors.Default;
                        if (ierr != null)
                            MessageBox.Show("PawnIO could not be installed:\r\n" + ierr + "\r\n\r\nThe dump continues without the EC part.",
                                "M-Helper EC Dump", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }

            bool ecOk;
            string ecProblem;
            string text;
            Cursor.Current = Cursors.WaitCursor;
            try { text = Report.Build(out ecOk, out ecProblem); }
            catch (Exception ex)
            {
                if (!quiet) MessageBox.Show("The dump failed: " + ex.Message, "M-Helper EC Dump", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 2;
            }
            finally { Cursor.Current = Cursors.Default; }

            if (outPath == null)
            {
                string name = "M-Helper-EC-dump.txt";
                string dir;
                try { dir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); } catch { dir = ""; }
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) dir = AppDomain.CurrentDomain.BaseDirectory;
                outPath = Path.Combine(dir, name);
            }

            try { File.WriteAllText(outPath, text, new UTF8Encoding(false)); }
            catch (Exception ex)
            {
                if (!quiet) MessageBox.Show("Could not save the file:\r\n" + outPath + "\r\n\r\n" + ex.Message, "M-Helper EC Dump", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 2;
            }

            if (!quiet)
            {
                string msg = "Saved:\r\n" + outPath + "\r\n\r\n";
                if (ecOk)
                    msg += "The file opens now. Copy all of its text to pastebin.com and send the link to the developer.";
                else
                    msg += "IMPORTANT: the main part (EC dump) is missing.\r\n" + ecProblem + "\r\n\r\n" +
                           "Run this tool again and answer Yes to install PawnIO, or install it yourself from https://github.com/namazso/PawnIO.Setup/releases/latest\r\n" +
                           "If it still fails, send the file anyway.";
                MessageBox.Show(msg, "M-Helper EC Dump", MessageBoxButtons.OK, ecOk ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                try { Process.Start(Path.Combine(Environment.SystemDirectory, "notepad.exe"), "\"" + outPath + "\""); } catch { }
            }
            return ecOk ? 0 : 3;
        }
    }

    internal static class Report
    {
        public static string Build(out bool ecOk, out string ecProblem)
        {
            var sb = new StringBuilder();
            var w = new StringWriter(sb, CultureInfo.InvariantCulture);

            w.WriteLine("M-Helper EC Dump");
            w.WriteLine("  Tool          : v{0}", Assembly.GetExecutingAssembly().GetName().Version);
            w.WriteLine("  Generated     : {0:yyyy-MM-dd HH:mm} UTC", DateTime.UtcNow);
            w.WriteLine("  PawnIO        : {0}", PawnIoSetup.InstalledVersion() ?? "not installed");
            w.WriteLine("  Read-only. Contains no serial numbers, UUIDs, computer name or user name.");
            w.WriteLine();

            w.WriteLine("[System]");
            Section(w, delegate
            {
                WmiLine(w, "Model         ", "SELECT Manufacturer, Model, SystemFamily, SystemSKUNumber FROM Win32_ComputerSystem",
                    "Manufacturer", "Model", "SystemFamily", "SystemSKUNumber");
                WmiLine(w, "Mainboard     ", "SELECT Manufacturer, Product, Version FROM Win32_BaseBoard", "Manufacturer", "Product", "Version");
                WmiLine(w, "BIOS          ", "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS", "Manufacturer", "SMBIOSBIOSVersion", "ReleaseDate");
                WmiLine(w, "CPU           ", "SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor", "Name", "NumberOfCores", "NumberOfLogicalProcessors");
                WmiLine(w, "GPU           ", "SELECT Name, DriverVersion FROM Win32_VideoController", "Name", "DriverVersion");
                WmiLine(w, "Windows       ", "SELECT Caption, Version, OSArchitecture FROM Win32_OperatingSystem", "Caption", "Version", "OSArchitecture");
            });
            w.WriteLine();

            w.WriteLine("[ACPI devices: WMI (PNP0C14) and EC (PNP0C09)]");
            Section(w, delegate { WriteAcpiDevices(w); });
            w.WriteLine();

            // ACPI tables: read once, used for the _WDG list and the DSDT blob at the end.
            var tables = new List<KeyValuePair<string, byte[]>>();
            string tablesErr = null;
            try { tables = AcpiTables.ReadAll(); } catch (Exception ex) { tablesErr = ex.GetType().Name + ": " + ex.Message; }

            w.WriteLine("[ACPI tables]");
            if (tablesErr != null) w.WriteLine("  (failed: {0})", tablesErr);
            foreach (KeyValuePair<string, byte[]> t in tables)
                w.WriteLine("  {0}  {1} bytes  OEM '{2}' table '{3}'", t.Key, t.Value.Length, Ascii(t.Value, 10, 6), Ascii(t.Value, 16, 8));
            w.WriteLine("  Note: Windows returns only the first table of each signature (one SSDT).");
            w.WriteLine();

            var wdgGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            w.WriteLine("[_WDG blocks found in DSDT / SSDT] (GUID, object id, instances, flags)");
            Section(w, delegate
            {
                int found = 0;
                foreach (KeyValuePair<string, byte[]> t in tables)
                {
                    if (t.Key != "DSDT" && t.Key != "SSDT") continue;
                    found += AcpiTables.WriteWdg(w, t.Key, t.Value, wdgGuids);
                }
                if (found == 0) w.WriteLine("  None found.");
            });
            w.WriteLine();

            w.WriteLine("[root\\WMI bind tests] (query only, no method is called)");
            Section(w, delegate
            {
                foreach (string cls in new[] { "MSI_ACPI", "Package_32", "MHelper_MsiAcpi", "MHelper_MsiPackage32" })
                    WriteBindTest(w, cls);
            });
            w.WriteLine();

            w.WriteLine("[root\\WMI classes backed by the _WDG GUIDs, or named MSI*] (definitions only)");
            Section(w, delegate { WriteWmiClasses(w, wdgGuids); });
            w.WriteLine();

            w.WriteLine("[EC RAM 0x00-0xFF, direct read via PawnIO LpcACPIEC] (read-only, '--' = unreadable)");
            bool ok = false;
            string problem = null;
            Section(w, delegate { ok = EcDump.Write(w, out problem); });
            ecOk = ok;
            ecProblem = problem ?? "";
            w.WriteLine();

            w.WriteLine("[ACPI DSDT, gzip + base64]");
            Section(w, delegate { WriteDsdt(w, tables); });

            w.Flush();
            return sb.ToString();
        }

        private static void Section(TextWriter w, Action body)
        {
            try { body(); }
            catch (Exception ex) { w.WriteLine("  (section failed: {0}: {1})", ex.GetType().Name, ex.Message); }
        }

        private static string Ascii(byte[] b, int off, int len)
        {
            if (b == null || b.Length < off + len) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < len; i++) { char c = (char)b[off + i]; sb.Append(c >= 32 && c < 127 ? c : '.'); }
            return sb.ToString().Trim();
        }

        private static void WmiLine(TextWriter w, string label, string query, params string[] props)
        {
            try
            {
                using (var s = new ManagementObjectSearcher(query))
                using (ManagementObjectCollection col = s.Get())
                {
                    bool any = false;
                    foreach (ManagementBaseObject mo in col)
                    {
                        using (mo)
                        {
                            var parts = new List<string>();
                            foreach (string p in props)
                            {
                                object v = null;
                                try { v = mo[p]; } catch { }
                                parts.Add(v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture).Trim());
                            }
                            w.WriteLine("  {0}: {1}", label, string.Join(" | ", parts.ToArray()));
                            any = true;
                        }
                    }
                    if (!any) w.WriteLine("  {0}: (none)", label);
                }
            }
            catch (Exception ex) { w.WriteLine("  {0}: (failed: {1})", label, ex.Message); }
        }

        private static void WriteAcpiDevices(TextWriter w)
        {
            int n = 0;
            using (var s = new ManagementObjectSearcher("SELECT Name, PNPDeviceID, Status FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'ACPI\\\\PNP0C14%' OR PNPDeviceID LIKE 'ACPI\\\\PNP0C09%'"))
            using (ManagementObjectCollection col = s.Get())
            {
                foreach (ManagementBaseObject mo in col)
                {
                    using (mo)
                    {
                        w.WriteLine("  {0}  ({1}, {2})", mo["PNPDeviceID"], mo["Name"], mo["Status"]);
                        n++;
                    }
                }
            }
            if (n == 0) w.WriteLine("  None found.");
        }

        private static void WriteBindTest(TextWriter w, string cls)
        {
            try
            {
                var scope = new ManagementScope(@"\\.\root\WMI");
                scope.Connect();
                int n = 0;
                var names = new List<string>();
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM " + cls)))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementBaseObject mo in col)
                    {
                        using (mo)
                        {
                            n++;
                            try { names.Add(Convert.ToString(mo["InstanceName"], CultureInfo.InvariantCulture)); } catch { }
                        }
                    }
                }
                w.WriteLine("  {0,-22}: OK, {1} instance(s) {2}", cls, n, string.Join(", ", names.ToArray()));
            }
            catch (ManagementException ex)
            {
                w.WriteLine("  {0,-22}: {1} (ManagementException {2}, 0x{3:X8})", cls, ex.Message.Trim(), ex.ErrorCode, (int)ex.ErrorCode);
            }
            catch (Exception ex)
            {
                w.WriteLine("  {0,-22}: {1} ({2}, 0x{3:X8})", cls, ex.Message.Trim(), ex.GetType().Name, Marshal.GetHRForException(ex));
            }
        }

        private static bool LooksMsi(string name)
        {
            if (name == null) return false;
            if (name.StartsWith("MHelper_", StringComparison.Ordinal)) return true;
            return name.StartsWith("MSI_", StringComparison.Ordinal);   // not MSIde*, MSiSCSI_*, ISR_MSI
        }

        private static void WriteWmiClasses(TextWriter w, HashSet<string> wdgGuids)
        {
            var scope = new ManagementScope(@"\\.\root\WMI");
            scope.Connect();
            int shown = 0, total = 0;
            using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM meta_class")))
            using (ManagementObjectCollection col = s.Get())
            {
                foreach (ManagementBaseObject bo in col)
                {
                    using (bo)
                    {
                        var mc = bo as ManagementClass;
                        if (mc == null) continue;
                        total++;
                        string name = Convert.ToString(mc["__CLASS"], CultureInfo.InvariantCulture);
                        string guid = "";
                        try { guid = Convert.ToString(mc.Qualifiers["guid"].Value, CultureInfo.InvariantCulture).Trim('{', '}'); } catch { }
                        bool match = (guid.Length > 0 && wdgGuids.Contains(guid)) || LooksMsi(name);
                        if (!match) continue;
                        shown++;
                        w.WriteLine("  class {0}  guid {1}", name, guid.Length > 0 ? guid : "(none)");
                        try
                        {
                            foreach (PropertyData p in mc.Properties)
                            {
                                string id = "";
                                try { id = " WmiDataId(" + p.Qualifiers["WmiDataId"].Value + ")"; } catch { }
                                w.WriteLine("      prop   {0} {1}{2}{3}", p.Type, p.Name, p.IsArray ? "[]" : "", id);
                            }
                        }
                        catch (Exception ex) { w.WriteLine("      (properties failed: {0})", ex.Message); }
                        try
                        {
                            foreach (MethodData m in mc.Methods)
                            {
                                string id = "";
                                try { id = " WmiMethodId(" + m.Qualifiers["WmiMethodId"].Value + ")"; } catch { }
                                w.WriteLine("      method {0}{1}  in({2}) out({3})", m.Name, id, ParamList(m.InParameters), ParamList(m.OutParameters));
                            }
                        }
                        catch (Exception ex) { w.WriteLine("      (methods failed: {0})", ex.Message); }
                    }
                }
            }
            w.WriteLine("  {0} of {1} classes shown.", shown, total);
        }

        private static string ParamList(ManagementBaseObject p)
        {
            if (p == null) return "";
            var parts = new List<string>();
            try
            {
                foreach (PropertyData d in p.Properties)
                {
                    string t = d.Type.ToString();
                    try { if (d.Type == CimType.Object) t = Convert.ToString(d.Qualifiers["CIMTYPE"].Value, CultureInfo.InvariantCulture); } catch { }
                    parts.Add(t + " " + d.Name + (d.IsArray ? "[]" : ""));
                }
            }
            catch { }
            return string.Join(", ", parts.ToArray());
        }

        private static void WriteDsdt(TextWriter w, List<KeyValuePair<string, byte[]>> tables)
        {
            byte[] dsdt = null;
            foreach (KeyValuePair<string, byte[]> t in tables) if (t.Key == "DSDT") dsdt = t.Value;
            if (dsdt == null) { w.WriteLine("  Not available."); return; }

            byte[] gz;
            using (var ms = new MemoryStream())
            {
                using (var z = new GZipStream(ms, CompressionMode.Compress, true)) z.Write(dsdt, 0, dsdt.Length);
                gz = ms.ToArray();
            }
            string sha;
            using (var h = SHA256.Create()) sha = BitConverter.ToString(h.ComputeHash(dsdt)).Replace("-", "");
            w.WriteLine("  {0} bytes, gzip {1} bytes, SHA-256 {2}", dsdt.Length, gz.Length, sha);
            w.WriteLine("-----BEGIN DSDT GZIP BASE64-----");
            string b64 = Convert.ToBase64String(gz);
            for (int i = 0; i < b64.Length; i += 100) w.WriteLine(b64.Substring(i, Math.Min(100, b64.Length - i)));
            w.WriteLine("-----END DSDT GZIP BASE64-----");
        }
    }

    internal static class AcpiTables
    {
        private const uint ProviderAcpi = 0x41435049;   // 'ACPI'

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint EnumSystemFirmwareTables(uint provider, byte[] buffer, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetSystemFirmwareTable(uint provider, uint tableId, byte[] buffer, uint size);

        public static List<KeyValuePair<string, byte[]>> ReadAll()
        {
            var list = new List<KeyValuePair<string, byte[]>>();
            uint need = EnumSystemFirmwareTables(ProviderAcpi, null, 0);
            if (need > 65536) need = 0;
            var ids = new byte[need];
            uint got = need == 0 ? 0 : EnumSystemFirmwareTables(ProviderAcpi, ids, need);
            if (got > need) got = need;
            // The DSDT is not in the enumeration (it hangs off the FADT), but it can be asked for by name.
            var sigs = new List<string>();
            sigs.Add("DSDT");
            for (int i = 0; i + 4 <= got; i += 4) sigs.Add(Encoding.ASCII.GetString(ids, i, 4));
            var seen = new HashSet<string>();
            foreach (string sig in sigs)
            {
                if (!seen.Add(sig)) continue;
                uint id = BitConverter.ToUInt32(Encoding.ASCII.GetBytes(sig), 0);
                uint size = GetSystemFirmwareTable(ProviderAcpi, id, null, 0);
                if (size == 0 || size > 8 * 1024 * 1024) continue;
                var buf = new byte[size];
                uint n = GetSystemFirmwareTable(ProviderAcpi, id, buf, size);
                if (n == 0 || n > size) continue;
                if (n < size) Array.Resize(ref buf, (int)n);
                list.Add(new KeyValuePair<string, byte[]>(sig, buf));
            }
            return list;
        }

        /// <summary>Finds Name(_WDG, Buffer(){...}) in AML and prints its 20-byte GUID blocks. Returns how many blocks were printed.</summary>
        public static int WriteWdg(TextWriter w, string table, byte[] aml, HashSet<string> guids)
        {
            int printed = 0;
            for (int i = 1; i + 8 < aml.Length; i++)
            {
                if (aml[i] != 0x5F || aml[i + 1] != 0x57 || aml[i + 2] != 0x44 || aml[i + 3] != 0x47) continue;   // "_WDG"
                if (aml[i - 1] != 0x08) continue;            // NameOp
                int p = i + 4;
                if (aml[p] != 0x11) continue;                // BufferOp
                p++;
                int extra = aml[p] >> 6;                     // PkgLength: lead byte + 0..3 more
                p += 1 + extra;
                if (p >= aml.Length) continue;
                int size;
                if (aml[p] == 0x0A && p + 1 < aml.Length) { size = aml[p + 1]; p += 2; }
                else if (aml[p] == 0x0B && p + 2 < aml.Length) { size = aml[p + 1] | (aml[p + 2] << 8); p += 3; }
                else if (aml[p] == 0x0C && p + 4 < aml.Length) { size = BitConverter.ToInt32(aml, p + 1); p += 5; }
                else continue;
                if (size <= 0 || size > 4096 || p + size > aml.Length) continue;

                w.WriteLine("  {0} @0x{1:X}: {2} block(s)", table, i, size / 20);
                for (int e = 0; e + 20 <= size; e += 20)
                {
                    var g = new byte[16];
                    Buffer.BlockCopy(aml, p + e, g, 0, 16);
                    string guid = new Guid(g).ToString().ToUpperInvariant();
                    byte b16 = aml[p + e + 16], b17 = aml[p + e + 17], inst = aml[p + e + 18], flags = aml[p + e + 19];
                    string kind = (flags & 0x08) != 0 ? "EVENT" : ((flags & 0x02) != 0 ? "METHOD" : "DATA");
                    string id = (flags & 0x08) != 0
                        ? string.Format(CultureInfo.InvariantCulture, "notify 0x{0:X2}", b16)
                        : string.Format(CultureInfo.InvariantCulture, "'{0}{1}'", Printable(b16), Printable(b17));
                    w.WriteLine("    {0}  {1,-13} inst {2}  flags 0x{3:X2} {4}", guid, id, inst, flags, kind);
                    guids.Add(guid);
                    printed++;
                }
            }
            return printed;
        }

        private static char Printable(byte b) { return b >= 32 && b < 127 ? (char)b : '?'; }
    }

    /// <summary>
    /// Installs the official PawnIO driver, the same pinned build M-Helper installs: fixed URL, fixed SHA-256,
    /// the file is held open (no write/rename possible) from the hash check until the installer has finished.
    /// </summary>
    internal static class PawnIoSetup
    {
        public const string Version = "2.2.0";
        private const string Url = "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe";
        private const string Sha256 = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";
        private const int MaxBytes = 16 * 1024 * 1024;

        public static string InstalledVersion()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO"))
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

        /// <summary>Null on success, else the reason. run=false stops after the download was verified.</summary>
        public static string Install(bool run)
        {
            string dir = Path.Combine(Path.GetTempPath(), "mhelper_ecdump_" + Guid.NewGuid().ToString("N"));
            string exe = Path.Combine(dir, "PawnIO_setup.exe");
            try
            {
                byte[] data = Download();
                // Admins + SYSTEM only (no inheritance from the user's %TEMP%): nothing non-elevated can drop a DLL
                // next to the installer before it runs elevated.
                if (Directory.Exists(dir)) return "The temporary folder already exists; nothing was run.";
                var sec = new System.Security.AccessControl.DirectorySecurity();
                sec.SetAccessRuleProtection(true, false);
                var full = System.Security.AccessControl.FileSystemRights.FullControl;
                var inh = System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit;
                foreach (var sid in new[] { System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, System.Security.Principal.WellKnownSidType.LocalSystemSid })
                    sec.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(new System.Security.Principal.SecurityIdentifier(sid, null),
                        full, inh, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
                Directory.CreateDirectory(dir, sec);
                using (var ws = new FileStream(exe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ws.Write(data, 0, data.Length);
                    ws.Flush(true);
                }
                using (var readLock = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    string sha;
                    using (var h = SHA256.Create()) sha = BitConverter.ToString(h.ComputeHash(readLock)).Replace("-", "");
                    if (!string.Equals(sha, Sha256, StringComparison.OrdinalIgnoreCase))
                        return "The downloaded installer does not match the expected SHA-256 (" + sha + "); it was not run.";
                    if (!run) return null;

                    using (Process p = Process.Start(new ProcessStartInfo(exe, "-install -silent") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory }))
                    {
                        if (p == null) return "The installer could not be started.";
                        if (!p.WaitForExit(90000))
                        {
                            try { p.Kill(); p.WaitForExit(2000); } catch { }
                            return "The installer timed out.";
                        }
                        if (p.ExitCode != 0) return "The installer exited with code " + p.ExitCode + ".";
                    }
                }
                for (int i = 0; i < 20 && !EcDump.IsDriverReachable(); i++) Thread.Sleep(250);
                return EcDump.IsDriverReachable() ? null : "The installer finished, but the driver is not running yet. Restart Windows and run this tool again.";
            }
            catch (Exception ex) { return ex.Message; }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }

        private static byte[] Download()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(Url);
            req.Method = "GET";
            req.UserAgent = "M-Helper-EC-Dump/1.1";
            req.Timeout = 20000;
            req.ReadWriteTimeout = 20000;
            req.AllowAutoRedirect = true;
            req.MaximumAutomaticRedirections = 5;
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                if (!string.Equals(resp.ResponseUri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The download was redirected to a non-HTTPS address.");
                string host = resp.ResponseUri.Host.ToLowerInvariant();
                if (host != "github.com" && !host.EndsWith(".githubusercontent.com", StringComparison.Ordinal))
                    throw new InvalidOperationException("The download was redirected away from GitHub.");
                if (resp.ContentLength > MaxBytes) throw new InvalidOperationException("The download is larger than expected.");
                using (Stream st = resp.GetResponseStream())
                using (var ms = new MemoryStream())
                {
                    var buf = new byte[32768];
                    int total = 0, read;
                    while ((read = st.Read(buf, 0, buf.Length)) > 0)
                    {
                        total += read;
                        if (total > MaxBytes) throw new InvalidOperationException("The download is larger than expected.");
                        ms.Write(buf, 0, read);
                    }
                    return ms.ToArray();
                }
            }
        }
    }

    /// <summary>
    /// Reads EC RAM with the standard ACPI EC protocol over ports 0x66 (command/status) and 0x62 (data).
    /// The only command ever sent is 0x80 (RD_EC). The port writes below carry that command byte and the address
    /// to read; nothing here can change an EC register.
    /// </summary>
    internal static class EcDump
    {
        private const string ModuleResource = "MHelperEcDump.LpcACPIEC.bin";
        private const int ModuleSize = 2612;
        private const string ModuleSha256 = "C38FD116E7AFF4D1FDB0A494E296BE0A6708E5A22FC72F14587442FB7F8F7906";   // PawnIO.Modules 0.2.12

        private const string DevicePathNew = @"\\?\GLOBALROOT\Device\PawnIO";
        private const string DevicePathOld = @"\\.\PawnIO";
        private const uint DeviceType = 41394u << 16;
        private const uint IoctlLoadBinary = DeviceType | (0x821u << 2);
        private const uint IoctlExecuteFn = DeviceType | (0x841u << 2);
        private const int FunctionNameBytes = 32;

        private const long PortData = 0x62;
        private const long PortCmd = 0x66;
        private const long CmdReadEc = 0x80;
        private const int StatusObf = 0x01;   // output buffer full: a byte is waiting for us
        private const int StatusIbf = 0x02;   // input buffer full: the EC has not taken our byte yet
        private const int WaitMs = 100;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(IntPtr h, uint code, byte[] inBuf, uint inSize, byte[] outBuf, uint outSize, out uint returned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr h);

        private static IntPtr _dev = IntPtr.Zero;

        /// <summary>True when the PawnIO device can be opened (driver installed and running).</summary>
        public static bool IsDriverReachable()
        {
            IntPtr h = CreateFile(DevicePathNew, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h == IntPtr.Zero || h.ToInt64() == -1) h = CreateFile(DevicePathOld, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h == IntPtr.Zero || h.ToInt64() == -1) return false;
            CloseHandle(h);
            return true;
        }

        public static bool Write(TextWriter w, out string problem)
        {
            problem = null;
            byte[] module = LoadModule(out problem);
            if (module == null) { w.WriteLine("  Skipped: {0}", problem); return false; }

            IntPtr h = CreateFile(DevicePathNew, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h == IntPtr.Zero || h.ToInt64() == -1) h = CreateFile(DevicePathOld, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h == IntPtr.Zero || h.ToInt64() == -1)
            {
                problem = "The PawnIO driver is not installed or not running (Win32 error " + Marshal.GetLastWin32Error() + ").";
                w.WriteLine("  Skipped: {0}", problem);
                return false;
            }

            Mutex mtx = null;
            bool held = false;
            try
            {
                uint ret;
                if (!DeviceIoControl(h, IoctlLoadBinary, module, (uint)module.Length, null, 0, out ret, IntPtr.Zero))
                {
                    problem = "PawnIO refused to load LpcACPIEC.bin (Win32 error " + Marshal.GetLastWin32Error() + ").";
                    w.WriteLine("  Skipped: {0}", problem);
                    return false;
                }
                _dev = h;

                // Same named mutex other monitoring tools (LibreHardwareMonitor, HWiNFO...) take around EC port access.
                // Can't open it (e.g. created by a service with a stricter DACL): don't read unlocked next to that program.
                try { mtx = new Mutex(false, @"Global\Access_EC"); }
                catch (UnauthorizedAccessException) { problem = "Another program holds the EC lock (Global\\Access_EC) and it can't be opened."; w.WriteLine("  Skipped: {0}", problem); return false; }
                catch (Exception ex) { problem = "The EC lock (Global\\Access_EC) can't be opened (" + ex.Message + ")."; w.WriteLine("  Skipped: {0}", problem); return false; }
                if (mtx != null)
                {
                    try { held = mtx.WaitOne(3000); }
                    catch (AbandonedMutexException) { held = true; }
                    if (!held) { problem = "Another program is using the EC (Global\\Access_EC busy)."; w.WriteLine("  Skipped: {0}", problem); return false; }
                }

                int?[] a = ReadAll();
                Thread.Sleep(150);
                int?[] b = ReadAll();

                int readable = 0;
                for (int i = 0; i < 256; i++) if (a[i].HasValue) readable++;
                w.WriteLine("  Readable bytes: {0} of 256", readable);
                w.WriteLine("  EC firmware (0xA0, 12 chars): '{0}'   build date/time (0xAC, 16 chars): '{1}'", Text(a, 0xA0, 12), Text(a, 0xAC, 16));
                w.WriteLine();
                w.WriteLine("  Pass 1:");
                Grid(w, a);
                w.WriteLine();
                var diff = new List<string>();
                for (int i = 0; i < 256; i++)
                    if (a[i] != b[i]) diff.Add(string.Format(CultureInfo.InvariantCulture, "0x{0:X2}: {1}->{2}", i, Hex(a[i]), Hex(b[i])));
                w.WriteLine("  Changed in pass 2 (150 ms later), {0} byte(s): {1}", diff.Count, diff.Count == 0 ? "none" : string.Join(", ", diff.ToArray()));

                if (readable < 128)
                {
                    problem = "The EC answered for only " + readable + " of 256 bytes.";
                    return false;
                }
                return true;
            }
            finally
            {
                if (held) { try { mtx.ReleaseMutex(); } catch { } }
                if (mtx != null) mtx.Dispose();
                _dev = IntPtr.Zero;
                CloseHandle(h);
            }
        }

        private static byte[] LoadModule(out string problem)
        {
            problem = null;
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(ModuleResource))
                {
                    if (s == null) { problem = "LpcACPIEC.bin is missing from this build."; return null; }
                    var buf = new byte[s.Length];
                    int off = 0;
                    while (off < buf.Length) { int n = s.Read(buf, off, buf.Length - off); if (n <= 0) break; off += n; }
                    string sha;
                    using (var h = SHA256.Create()) sha = BitConverter.ToString(h.ComputeHash(buf)).Replace("-", "");
                    if (buf.Length != ModuleSize || !string.Equals(sha, ModuleSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        problem = "LpcACPIEC.bin does not match the pinned SHA-256; not loaded.";
                        return null;
                    }
                    return buf;
                }
            }
            catch (Exception ex) { problem = "LpcACPIEC.bin could not be read: " + ex.Message; return null; }
        }

        private static int?[] ReadAll()
        {
            var r = new int?[256];
            int failsInRow = 0;
            for (int i = 0; i < 256; i++)
            {
                int? v = null;
                for (int attempt = 0; attempt < 3 && !v.HasValue; attempt++) v = ReadByte((byte)i);
                r[i] = v;
                if (v.HasValue) failsInRow = 0;
                else if (++failsInRow >= 8) break;   // EC not answering: stop instead of hammering it
            }
            return r;
        }

        private static bool _readCut;   // our last read gave up after sending its command: its answer may still come

        private static int? ReadByte(byte addr)
        {
            int? v = ReadByteOnce(addr);
            _readCut = !v.HasValue;
            return v;
        }

        private static int? ReadByteOnce(byte addr)
        {
            if (!WaitStatus(StatusIbf, false)) return null;
            // After our own cut-off read, its late answer would be taken as this address's value: read it away first.
            // Only then: at any other time a waiting byte belongs to Windows' own EC driver.
            for (int i = 0; i < 4 && _readCut; i++)
            {
                int? st = PortIn(PortCmd);
                if (!st.HasValue) return null;
                if ((st.Value & StatusObf) == 0) break;
                PortIn(PortData);
            }
            if (!PortOut(PortCmd, CmdReadEc)) return null;      // the only command this tool sends: RD_EC
            if (!WaitStatus(StatusIbf, false)) return null;
            if (!PortOut(PortData, addr)) return null;          // which address to read
            if (!WaitStatus(StatusIbf, false)) return null;
            if (!WaitStatus(StatusObf, true)) return null;
            return PortIn(PortData);
        }

        private static bool WaitStatus(int bit, bool set)
        {
            Stopwatch sw = Stopwatch.StartNew();
            do
            {
                int? st = PortIn(PortCmd);
                if (!st.HasValue) return false;
                if (((st.Value & bit) != 0) == set) return true;
            } while (sw.ElapsedMilliseconds < WaitMs);
            return false;
        }

        private static int? PortIn(long port)
        {
            var outArgs = new long[1];
            if (!Execute("ioctl_pio_read", new long[] { port }, outArgs)) return null;
            return (int)(outArgs[0] & 0xFF);
        }

        private static bool PortOut(long port, long value)
        {
            return Execute("ioctl_pio_write", new long[] { port, value & 0xFF }, new long[0]);
        }

        private static bool Execute(string fn, long[] inArgs, long[] outArgs)
        {
            if (_dev == IntPtr.Zero) return false;
            var req = new byte[FunctionNameBytes + inArgs.Length * 8];
            byte[] nameBytes = Encoding.ASCII.GetBytes(fn);
            Buffer.BlockCopy(nameBytes, 0, req, 0, Math.Min(FunctionNameBytes - 1, nameBytes.Length));
            if (inArgs.Length > 0) Buffer.BlockCopy(inArgs, 0, req, FunctionNameBytes, inArgs.Length * 8);
            byte[] resp = outArgs.Length > 0 ? new byte[outArgs.Length * 8] : null;
            uint respLen = resp != null ? (uint)resp.Length : 0u;
            uint returned;
            if (!DeviceIoControl(_dev, IoctlExecuteFn, req, (uint)req.Length, resp, respLen, out returned, IntPtr.Zero)) return false;
            if (resp != null)
            {
                if (returned < respLen) return false;
                Buffer.BlockCopy(resp, 0, outArgs, 0, resp.Length);
            }
            return true;
        }

        private static string Hex(int? v) { return v.HasValue ? v.Value.ToString("X2", CultureInfo.InvariantCulture) : "--"; }

        private static string Text(int?[] d, int off, int len)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < len; i++)
            {
                int? v = d[off + i];
                sb.Append(v.HasValue && v.Value >= 32 && v.Value < 127 ? (char)v.Value : '.');
            }
            return sb.ToString();
        }

        private static void Grid(TextWriter w, int?[] d)
        {
            w.WriteLine("        00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F");
            for (int row = 0; row < 16; row++)
            {
                var sb = new StringBuilder();
                sb.AppendFormat(CultureInfo.InvariantCulture, "  0x{0:X2}:", row * 16);
                for (int c = 0; c < 16; c++) sb.Append(' ').Append(Hex(d[row * 16 + c]));
                sb.Append("  |").Append(Text(d, row * 16, 16)).Append('|');
                w.WriteLine(sb.ToString());
            }
        }
    }
}
