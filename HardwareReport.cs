using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    /// <summary>
    /// Read-only hardware report used for compatibility requests on other MSI models.
    /// Never writes to the EC / SMU / HID. Deliberately omits serial numbers, UUIDs,
    /// computer name and user name.
    /// </summary>
    internal static class HardwareReport
    {
        public const string PastebinUrl = "https://pastebin.com/";
        public const string IssueUrl ="https://github.com/Shadowjump/M-Helper/issues/new?template=hardware_support.md";

        public static void WriteStatus(TextWriter w, MsiAcpi acpi, RyzenSmuController smu, IntelMsrController intel, KeyboardRgbController rgb, bool header = true)
        {
            EcSnapshot s = acpi.ReadSnapshot();
            string gpuErr;
            FirmwareGpuInfo gpu = FirmwareGpuSwitch.Read(out gpuErr);
            FirmwareGpuSwitch.ReadEcModeFallback(gpu, acpi);
            int msiInstalled;
            int msiRunning = SystemTuning.CountRunningMsiServices(out msiInstalled);
            string pawnVer = RyzenSmuController.GetInstalledPawnIoVersion();
            string modStatus;
            RyzenSmuController.VerifyModuleIntegrity(out modStatus);
            string intelModStatus;
            IntelMsrController.VerifyModuleIntegrity(out intelModStatus);

            if (header) w.WriteLine("M-Helper Status");
            w.WriteLine("  WMI Version   : {0}.{1}", acpi.WmiMajor, acpi.WmiMinor);
            w.WriteLine("  EC Channel    : {0}", acpi.Channel);
            w.WriteLine("  EC Firmware   : {0}", acpi.EcFirmware);
            w.WriteLine("  EC Layout     : {0}", acpi.Layout != null
                ? string.Format("{0} ({1}{2}; {3})", acpi.Layout.Name, acpi.LayoutModels, acpi.Layout.MatchesMHelperMap ? "" : ", other register map", EcLayouts.Source)
                : "not listed (" + EcLayouts.Source + ")");
            w.WriteLine("  Write Safety  : {0}", acpi.CanWrite ? "OK" : ("LOCKED (" + acpi.WriteDisabledReason + ")"));
            w.WriteLine("  CPU / GPU     : CPU {0}C ({1} RPM) | GPU {2}C ({3} RPM)", s.CpuTempC, s.CpuFanRpm, s.GpuTempC, s.GpuFanRpm);
            w.WriteLine("  Battery       : {0}% ({1}) | Rate: {2:F1}W | Health: {3:F1}% | Limit: {4}%",
                s.BatteryPercent, s.AcOnline ? "AC" : "DC", s.BatteryWatts, s.BatteryHealthPct, s.ChargeLimitPct);
            w.WriteLine("  Performance   : {0} | Win Power: {1} | CPU Boost: {2}",
                s.ShiftMode, SystemTuning.GetWindowsPowerMode(), SystemTuning.GetCpuBoostMode());
            w.WriteLine("  Max CPU clock : {0}", SystemTuning.DescribeMaxCpuMhz());
            w.WriteLine("  Mode at start : {0}", DescribeStartupMode());
            w.WriteLine("  Fan / Cooling : {0} | Cooler Boost: {1}", s.FanMode, s.CoolerBoost ? "ON" : "OFF");
            w.WriteLine("  Extra (EC)    : Webcam={0} | FnWinSwap={1}",
                s.WebcamEnabled ? "ON" : "OFF", s.FnWinSwapped ? "SWAPPED" : "DEFAULT");
            w.WriteLine("  MSI Services  : {0} running / {1} installed", msiRunning, msiInstalled);
            w.WriteLine("  Ryzen SMU     : CPU={0} | PawnIO={1} | RyzenSMU.bin={2}",
                (smu == null ? "not available" : smu.IsCpuSupported ? ("Supported (" + smu.CpuKind + ")") : ("LOCKED (" + smu.CpuGuardReason + ")")),
                pawnVer != null ? ("v" + pawnVer) : "Not installed",
                modStatus);
            if (intel != null)
            {
                w.WriteLine("  Intel MSR     : CPU={0} | PawnIO={1} | IntelMSR.bin={2}",
                    intel.IsCpuSupported ? ("Supported (" + intel.CpuName + ")") : ("LOCKED (" + intel.CpuGuardReason + ")"),
                    pawnVer != null ? ("v" + pawnVer) : "Not installed",
                    intelModStatus);
            }
            w.WriteLine("  Keyboard RGB  : {0}", rgb != null ? rgb.DeviceName : "not available");
            if (rgb != null && rgb.HasLightbar)
                w.WriteLine("  Lightbar RGB  : {0}", rgb.LightbarDeviceName);
            w.WriteLine("  Kbd backlight : {0}", DescribeEcBacklight(acpi, rgb));
            w.WriteLine("  Settings file : {0}", AppSettings.DescribeSettingsLocation());
            w.WriteLine("  Last crash    : {0}", DescribeCrash());
            if (gpu != null)
            {
                w.WriteLine("  GPU MUX Mode  : Active={0}, Requested={1} (MsiDCVarData[5]=0x{2:X2}, Supported={3}, FastStartup={4})",
                    gpu.Current, gpu.Requested, gpu.RawByte5, gpu.SwitchSupported, FirmwareGpuSwitch.IsFastStartupEnabled() ? "ON" : "OFF");
                if (gpu.EcMode.HasValue)
                    w.WriteLine("  GPU MUX (EC)  : {0} (EC 0x2E bit 6; MsiDCVarData unused, display only)", gpu.EcMode.Value);
            }
            else
            {
                w.WriteLine("  GPU MUX Mode  : Unavailable ({0})", gpuErr);
            }
        }

        /// <summary>Single-colour EC backlight (msi-ec kbd_bl): the raw byte and whether the Keyboard light window is offered.</summary>
        private static string DescribeEcBacklight(MsiAcpi acpi, KeyboardRgbController rgb)
        {
            if (acpi.Layout == null || acpi.Layout.KbdBacklight < 0) return "none listed for this EC firmware";
            byte? raw = acpi.ReadEc((byte)acpi.Layout.KbdBacklight);
            string val = string.Format(CultureInfo.InvariantCulture, "EC 0x{0:X2} = {1}", acpi.Layout.KbdBacklight,
                raw.HasValue ? "0x" + raw.Value.ToString("X2", CultureInfo.InvariantCulture) : "--");
            string why;
            if (acpi.IsWmiV1) why = "not on the data-block channel";
            else if (!acpi.CanWrite) why = "EC writes locked";
            else if (!acpi.HasKbdBacklightRegister) why = "layout not 0xD3 = 0x80 + 0-3";
            else if (rgb != null && rgb.IsSupported) why = "USB RGB keyboard found";
            else if (!raw.HasValue || (raw.Value & 0xFC) != 0x80) why = "byte is not 0x80-0x83";
            else return val + " (level " + (raw.Value & 0x03) + ") | Keyboard light window shown";
            return val + " | hidden: " + why;
        }

        public static string Build(MsiAcpi acpi, string acpiError, RyzenSmuController smu, IntelMsrController intel, KeyboardRgbController rgb)
        {
            // The report is for the developer: always English, whatever the UI language (every L.T / L.F inside
            // the hardware classes returns English on this thread while the scope is open).
            using (L.English())
                return BuildEnglish(acpi, acpiError, smu, intel, rgb);
        }

        private static string BuildEnglish(MsiAcpi acpi, string acpiError, RyzenSmuController smu, IntelMsrController intel, KeyboardRgbController rgb)
        {
            var sb = new StringBuilder();
            var w = new StringWriter(sb, CultureInfo.InvariantCulture);

            w.WriteLine("M-Helper Hardware Report");
            w.WriteLine("  M-Helper      : v{0}", Assembly.GetExecutingAssembly().GetName().Version);
            w.WriteLine("  Generated     : {0:yyyy-MM-dd HH:mm} UTC", DateTime.UtcNow);
            w.WriteLine("  Read-only report. Contains no serial numbers, UUIDs, computer name or user name.");
            w.WriteLine();

            w.WriteLine("[System]");
            Section(w, () =>
            {
                WmiLine(w, "Model         ", "SELECT Manufacturer, Model, SystemFamily, SystemSKUNumber FROM Win32_ComputerSystem",
                    "Manufacturer", "Model", "SystemFamily", "SystemSKUNumber");
                WmiLine(w, "Mainboard     ", "SELECT Manufacturer, Product, Version FROM Win32_BaseBoard",
                    "Manufacturer", "Product", "Version");
                WmiLine(w, "BIOS          ", "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS",
                    "Manufacturer", "SMBIOSBIOSVersion", "ReleaseDate");
                WmiLine(w, "CPU           ", "SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor",
                    "Name", "NumberOfCores", "NumberOfLogicalProcessors");
                WmiLine(w, "GPU           ", "SELECT Name, DriverVersion FROM Win32_VideoController",
                    "Name", "DriverVersion");
                WmiLine(w, "Windows       ", "SELECT Caption, Version, OSArchitecture FROM Win32_OperatingSystem",
                    "Caption", "Version", "OSArchitecture");
            });
            w.WriteLine();

            w.WriteLine("[M-Helper Status]");
            if (acpi == null)
            {
                w.WriteLine("  MSI ACPI-WMI  : NOT AVAILABLE ({0})", acpiError ?? "unknown error");
                Section(w, () =>
                {
                    w.WriteLine("  Ryzen SMU     : {0}", (smu == null ? "not available" : smu.IsCpuSupported ? ("Supported (" + smu.CpuKind + ")") : ("LOCKED (" + smu.CpuGuardReason + ")")));
                    if (intel != null)
                        w.WriteLine("  Intel MSR     : {0}", intel.IsCpuSupported ? ("Supported (" + intel.CpuName + ")") : ("LOCKED (" + intel.CpuGuardReason + ")"));
                    w.WriteLine("  Keyboard RGB  : {0}", rgb != null ? rgb.DeviceName : "not available");
                    if (rgb != null && rgb.HasLightbar)
                        w.WriteLine("  Lightbar RGB  : {0}", rgb.LightbarDeviceName);
                    w.WriteLine("  Settings file : {0}", AppSettings.DescribeSettingsLocation());
                    w.WriteLine("  Last crash    : {0}", DescribeCrash());
                });
            }
            else
            {
                Section(w, () => WriteStatus(w, acpi, smu, intel, rgb, false));
            }
            w.WriteLine();

            // Whole variable, not just byte 5: on some models (Alpha 17 C7VG) byte 5 stays 0x00 in every mode.
            w.WriteLine("[GPU MUX firmware variable MsiDCVarData] (read-only)");
            Section(w, () =>
            {
                uint muxAttrs;
                string muxErr;
                byte[] mux = FirmwareGpuSwitch.ReadRaw(out muxAttrs, out muxErr);
                if (mux == null)
                {
                    w.WriteLine("  Unavailable   : {0}", muxErr);
                    return;
                }
                w.WriteLine("  Length        : {0} | Attributes: 0x{1:X}", mux.Length, muxAttrs);
                int shown = Math.Min(mux.Length, 256);
                for (int i = 0; i < shown; i += 16)
                    w.WriteLine("  0x{0:X2}: {1}", i, BitConverter.ToString(mux, i, Math.Min(16, shown - i)).Replace('-', ' '));
                if (shown < mux.Length)
                    w.WriteLine("  ... {0} more bytes not shown", mux.Length - shown);
            });
            w.WriteLine();

            if (intel != null && intel.IsCpuSupported)
            {
                w.WriteLine("[Intel MSR Diagnostics (read-only)]");
                Section(w, () => WriteIntelDiagnostics(w, intel));
                w.WriteLine();
            }

            if (smu != null && smu.CpuKind != RyzenCpuKind.Unsupported)
            {
                w.WriteLine("[AMD CPU power table + limit watch]");
                if (!RyzenSmuController.IsPawnIoInstalled())
                    w.WriteLine("  Skipped: PawnIO driver not installed (Fans + Power -> Install PawnIO, then save this report again).");
                else
                    Section(w, () => smu.WriteDiagnostics(w));
                w.WriteLine();
            }

            w.WriteLine("[Keyboard RGB device]");
            w.WriteLine("  Detected      : {0}", rgb != null && rgb.IsSupported
                ? string.Format(CultureInfo.InvariantCulture, "VID_{0:X4} PID_{1:X4} ({2})", rgb.VendorId, rgb.ProductId, rgb.DeviceName)
                : "None (no known MSI Mystic Light or SteelSeries 1038:1122 / 113A keyboard)");
            if (rgb != null && rgb.IsSupported && rgb.Kind == KeyboardRgbKind.MysticLight)
            {
                w.WriteLine("  Protocol      : {0}", rgb.IsSingleZoneProtocol ? "single-zone (MS-1562/1563/1564, one packet, no Wave)" : "zones + effects (MS-1605 family)");
                if (rgb.IsSingleZoneProtocol)
                    w.WriteLine("  Last packet   : {0}", KeyboardRgbController.LastSingleZonePacket ?? "none sent in this M-Helper process");
            }
            if (rgb != null && rgb.HasLightbar)
                w.WriteLine("  Lightbar      : {0}", string.Format(CultureInfo.InvariantCulture, "VID_{0:X4} PID_{1:X4} ({2})",
                    rgb.LightbarVendorId, rgb.LightbarProductId, rgb.LightbarDeviceName));
            w.WriteLine();

            w.WriteLine("[Refresh rate: battery / plugged in]");
            Section(w, () =>
            {
                string dev = DisplayRefresh.InternalDisplayName();
                bool? dyn = DisplayRefresh.DynamicRate();
                w.WriteLine("  Built-in      : {0}", dev == null ? "not active" : string.Format(CultureInfo.InvariantCulture, "{0} Hz now, offers {1}",
                    DisplayRefresh.CurrentHz(dev), string.Join(" / ", DisplayRefresh.AvailableHz(dev))));
                w.WriteLine("  Dynamic rate  : {0}", dyn == null ? "can't tell" : dyn.Value ? "ON (Windows picks the rate)" : "off");
                string[] log = RefreshRateRule.Log();
                w.WriteLine("  Events        : {0}", log.Length > 0 ? "" : "none in this M-Helper process");
                foreach (string l in log) w.WriteLine("    " + l);
            });
            w.WriteLine();

            // #20: which graphics DLLs the overlay saw in the game, and every CPU usage source side by side.
            w.WriteLine("[In-game overlay]");
            Section(w, () =>
            {
                string game = OvlApiDetector.LastDiag, cpuGame = OvlSampler.GameCpuDiag;
                w.WriteLine("  Last game     : {0}", game.Length > 0 ? game : "none seen by this M-Helper process");
                w.WriteLine("  CPU in game   : {0}", cpuGame.Length > 0
                    ? string.Format(CultureInfo.InvariantCulture, "{0} ({1:0} s ago)", cpuGame, (DateTime.Now - OvlSampler.GameCpuAt).TotalSeconds)
                    : "no game in front with the overlay on, in this M-Helper process");
                byte[] cores = null;
                OvlCpuMeter.PerCore(ref cores);
                OvlCpuMeter m = new OvlCpuMeter { WantMhz = true };
                m.Read();   // starts the clock counters
                try { System.Threading.Thread.Sleep(1000); m.Read(); }
                finally { m.Close(); }
                w.WriteLine("  CPU now (1 s) : {0}", OvlCpuMeter.LastDiag);
                w.WriteLine("  Per thread    : {0}", OvlCpuMeter.PerCore(ref cores));
                w.WriteLine("  CPU clock     : {0}", m.MhzDiag);
            });
            w.WriteLine();

            string crashEntry;
            CrashLog.DescribeLast(out crashEntry);
            if (crashEntry != null)
            {
                w.WriteLine("[Last crash log entry] (" + CrashLog.FileName + ", next to the settings file)");
                Section(w, () =>
                {
                    string[] lines = crashEntry.Replace("\r", "").Split('\n');
                    int max = Math.Min(lines.Length, 40);
                    for (int i = 0; i < max; i++) w.WriteLine("  " + lines[i]);
                    if (lines.Length > max) w.WriteLine("  ... ({0} more lines in the file)", lines.Length - max);
                });
                w.WriteLine();
            }

            w.WriteLine("[OLED care: pixel shift]");
            Section(w, () => OledCare.Shared.WriteReport(w, null));
            w.WriteLine();

            w.WriteLine("[MSI / SteelSeries USB + HID devices]");
            Section(w, () => WriteMsiDevices(w));
            w.WriteLine();

            w.WriteLine("[EC RAM dump 0x00-0xFF] (read-only, '--' = unreadable)");
            if (acpi == null)
            {
                w.WriteLine("  Skipped: MSI ACPI-WMI interface not available.");
            }
            else
            {
                if (acpi.EcDumpSource != null) w.WriteLine("  Addresses: " + acpi.EcDumpSource);
                Section(w, () => WriteEcDump(w, acpi.DumpEcReadOnly()));
            }

            w.Flush();
            return sb.ToString();
        }

        /// <summary>Shows a Save dialog, writes the report, then offers to open the GitHub issue form. False if cancelled or not written.</summary>
        public static bool SaveWithDialog(IWin32Window owner, MsiAcpi acpi, string acpiError, RyzenSmuController smu, IntelMsrController intel, KeyboardRgbController rgb)
        {
            string model = SafeFileToken(QueryFirst("SELECT Model FROM Win32_ComputerSystem", "Model"));
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = L.T("Save M-Helper hardware report");
                dlg.Filter = L.T("Text file") + " (*.txt)|*.txt";
                dlg.FileName = "M-Helper-report" + (model.Length > 0 ? "-" + model : "") + ".txt";
                dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                dlg.OverwritePrompt = true;
                if (dlg.ShowDialog(owner) != DialogResult.OK) return false;

                string text;
                Cursor old = Cursor.Current;
                Cursor.Current = Cursors.WaitCursor;
                try { text = Build(acpi, acpiError, smu, intel, rgb); }
                finally { Cursor.Current = old; }

                try
                {
                    File.WriteAllText(dlg.FileName, text, new UTF8Encoding(false));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(owner, L.F("Could not save the report:\n{0}", ex.Message), "M-Helper",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }

                bool copied = false;
                try { Clipboard.SetText(text); copied = true; } catch { }

                DialogResult open = MessageBox.Show(owner,
                    L.F("Report saved to:\n{0}", dlg.FileName) + "\n\n" +
                    (copied ? L.T("The report is also copied to your clipboard.") + "\n\n" : "") +
                    L.T("To help add support for your laptop, send it to the developer (u/Shadowjump on Reddit):\n  • Easiest: paste it on pastebin.com, click \"Create New Paste\" and send the link\n    in a Reddit comment or chat.\n  • Or attach the .txt to a GitHub issue.") + "\n\n" +
                    L.T("Yes = open pastebin.com     No = open GitHub issue     Cancel = close"),
                    L.T("M-Helper hardware report"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
                string url = open == DialogResult.Yes ? PastebinUrl : open == DialogResult.No ? IssueUrl : null;
                if (url != null)
                {
                    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                    catch { }
                }
                return true;
            }
        }

        /// <summary>Writes the report straight to a path (CLI: --report &lt;file&gt;).</summary>
        public static void SaveToPath(string path, MsiAcpi acpi, string acpiError, RyzenSmuController smu, IntelMsrController intel, KeyboardRgbController rgb)
        {
            File.WriteAllText(path, Build(acpi, acpiError, smu, intel, rgb), new UTF8Encoding(false));
        }

        /// <summary>
        /// Test build (#6): runs the report's reads one at a time with pauses, while Windows' own energy meter logs the CPU
        /// package power twice a second. Shows which read makes the power drop. Read-only, like the report.
        /// </summary>
        public static void PowerTrace(string path)
        {
            const int BaseSec = 10, AfterSec = 20;
            var log = new StringBuilder();
            var gate = new object();
            Stopwatch clock = Stopwatch.StartNew();
            var samples = new List<KeyValuePair<double, double>>();
            bool stop = false;
            var meter = new OvlCpuMeter();
            var th = new System.Threading.Thread(delegate()
            {
                while (!System.Threading.Volatile.Read(ref stop))
                {
                    System.Threading.Thread.Sleep(500);
                    meter.Read();
                    double? p = meter.PowerW;
                    if (p.HasValue) lock (gate) samples.Add(new KeyValuePair<double, double>(clock.Elapsed.TotalSeconds, p.Value));
                }
            }) { IsBackground = true };
            th.Start();

            MsiAcpi acpi = null; string acpiErr = null;
            RyzenSmuController smu = null; IntelMsrController intel = null; KeyboardRgbController rgb = null;
            var steps = new List<KeyValuePair<string, Action>>();
            Action<string, Action> add = (n, a) => steps.Add(new KeyValuePair<string, Action>(n, a));
            add("nothing (control)", () => { });
            add("open MSI ACPI (EC)", () => { acpi = MsiAcpi.TryOpen(out acpiErr); });
            add("open CPU + keyboard classes", () => { smu = new RyzenSmuController(); intel = new IntelMsrController(); rgb = new KeyboardRgbController(); });
            add("Windows WMI system queries", () =>
            {
                QueryFirst("SELECT Model FROM Win32_ComputerSystem", "Model");
                QueryFirst("SELECT Product FROM Win32_BaseBoard", "Product");
                QueryFirst("SELECT SMBIOSBIOSVersion FROM Win32_BIOS", "SMBIOSBIOSVersion");
                QueryFirst("SELECT Name FROM Win32_Processor", "Name");
                QueryFirst("SELECT Name FROM Win32_VideoController", "Name");
                QueryFirst("SELECT Caption FROM Win32_OperatingSystem", "Caption");
            });
            add("EC status snapshot", () => { if (acpi != null) acpi.ReadSnapshot(); });
            add("GPU mode firmware variable", () => { string e; FirmwareGpuSwitch.Read(out e); uint at; FirmwareGpuSwitch.ReadRaw(out at, out e); });
            add("Intel MSR limits (0x606 0x610 0x614 0x1A2)", () => { if (intel != null && intel.IsCpuSupported) intel.ReadDiagnostics(); });
            add("Intel MMIO limits (0x59A0)", () => { double a, c; bool x, y; ulong r; string e; if (intel != null && intel.IsCpuSupported) intel.TryReadMmioPowerLimits(out a, out x, out c, out y, out r, out e); });
            add("Intel voltage offset (0x150)", () => { int a, c; string e; if (intel != null && intel.IsCpuSupported) intel.TryReadVoltageOffsets(out a, out c, out e); });
            add("Intel power + limit reasons (0x611 0x64F)", () => { double a; uint r; if (intel != null && intel.IsCpuSupported) { intel.TryReadLivePower(out a, out r); System.Threading.Thread.Sleep(1000); intel.TryReadLivePower(out a, out r); } });
            add("MSI / SteelSeries USB devices", () => { using (var sw = new StringWriter()) WriteMsiDevices(sw); });
            add("EC dump (256 bytes)", () => { if (acpi != null) acpi.DumpEcReadOnly(); });
            add("the whole report", () => Build(acpi, acpiErr, smu, intel, rgb));

            log.AppendLine("M-Helper report power trace v" + Assembly.GetExecutingAssembly().GetName().Version + " (read-only)");
            log.AppendLine("CPU: " + QueryFirst("SELECT Name FROM Win32_Processor", "Name"));
            log.AppendLine();
            log.AppendLine("before = mean W in the 5 s before the read, lowest = lowest 2 s mean in the " + AfterSec + " s after it");
            log.AppendLine();
            var marks = new List<string>();
            System.Threading.Thread.Sleep(BaseSec * 1000);
            foreach (KeyValuePair<string, Action> st in steps)
            {
                double t0 = clock.Elapsed.TotalSeconds;
                string err = "";
                try { st.Value(); } catch (Exception ex) { err = " | " + ex.GetType().Name + ": " + ex.Message; }
                double t1 = clock.Elapsed.TotalSeconds;
                System.Threading.Thread.Sleep(AfterSec * 1000);
                List<KeyValuePair<double, double>> s;
                lock (gate) s = new List<KeyValuePair<double, double>>(samples);
                double sum = 0; int n = 0; double low = double.MaxValue, lowAt = 0;
                foreach (var p in s) if (p.Key >= t0 - 5 && p.Key < t0) { sum += p.Value; n++; }
                for (int i = 0; i + 3 < s.Count; i++)
                    if (s[i].Key >= t0)
                    {
                        double m = (s[i].Value + s[i + 1].Value + s[i + 2].Value + s[i + 3].Value) / 4;
                        if (m < low) { low = m; lowAt = s[i].Key - t0; }
                    }
                string line = string.Format(CultureInfo.InvariantCulture, "{0,-44} before {1,6:F1} W | lowest {2,6:F1} W at +{3:F1} s | took {4:F2} s{5}",
                    st.Key, n > 0 ? sum / n : 0, low == double.MaxValue ? 0 : low, lowAt, t1 - t0, err);
                Console.WriteLine(line);
                log.AppendLine(line);
                marks.Add(string.Format(CultureInfo.InvariantCulture, "{0:F1} s: {1}", t0, st.Key));
            }
            System.Threading.Volatile.Write(ref stop, true);
            th.Join(2000);
            meter.Close();
            log.AppendLine();
            log.AppendLine("Reads started at:");
            foreach (string m in marks) log.AppendLine("  " + m);
            log.AppendLine();
            log.AppendLine("Power log (s: W):");
            foreach (var p in samples) log.AppendLine(string.Format(CultureInfo.InvariantCulture, "  {0:F1}: {1:F1}", p.Key, p.Value));
            if (samples.Count == 0) log.AppendLine("  none: Windows' energy meter counter gives no value on this PC");
            File.WriteAllText(path, log.ToString(), new UTF8Encoding(false));
            if (rgb != null) rgb.Dispose();
            if (intel != null) intel.Dispose();
            if (smu != null) smu.Dispose();
            if (acpi != null) acpi.Dispose();
        }

        private static void WriteIntelDiagnostics(TextWriter w, IntelMsrController intel)
        {
            if (!RyzenSmuController.IsPawnIoInstalled())
            {
                w.WriteLine("  Skipped: PawnIO driver not installed (install PawnIO in Fans + Power to inspect Intel MSR power/temp locks).");
                return;
            }
            IntelMsrDiagnostics d = intel.ReadDiagnostics();
            if (!d.Ok)
            {
                w.WriteLine("  Unavailable: {0}", d.Error ?? "unknown error");
                return;
            }
            w.WriteLine("  MSR 0x606 (Power Unit)  : 0x{0:X16} ({1:F4} W/unit)", d.Raw606, d.PowerUnitW);
            w.WriteLine("  MSR 0x610 (PL1 / PL2)   : 0x{0:X16} | PL1={1:F1}W ({2}) | PL2={3:F1}W ({4}) | BIOS Lock={5}",
                d.Raw610, d.Pl1Watts, d.Pl1Enabled ? "ON" : "OFF", d.Pl2Watts, d.Pl2Enabled ? "ON" : "OFF",
                d.PowerLimitLocked ? "LOCKED" : "UNLOCKED");
            if (d.Has614)
                w.WriteLine("  MSR 0x614 (Power Info)  : 0x{0:X16} | Thermal Spec={1:F1}W", d.Raw614, d.ThermalSpecWatts);
            w.WriteLine("  MSR 0x1A2 (Temp Target) : 0x{0:X16} | TjMax={1}C | TCC Offset={2}C (Limit={3}C) | BIOS Lock={4}",
                d.Raw1A2, d.TjMaxC, d.TccOffsetC, d.EffectiveTempLimitC, d.TccOffsetLocked ? "LOCKED" : "UNLOCKED");

            // Firmware MMIO copy of PL1/PL2: the CPU obeys the lower of this and MSR 0x610 (HWiNFO "Dynamic").
            double m1, m2; bool m1On, m2On; ulong mRaw; string mErr;
            if (intel.TryReadMmioPowerLimits(out m1, out m1On, out m2, out m2On, out mRaw, out mErr))
                w.WriteLine("  MMIO 0x59A0 (PL1 / PL2) : 0x{0:X16} | PL1={1:F1}W ({2}) | PL2={3:F1}W ({4}) | Lock={5}",
                    mRaw, m1, m1On ? "ON" : "OFF", m2, m2On ? "ON" : "OFF", ((mRaw >> 63) & 1UL) != 0 ? "LOCKED" : "UNLOCKED");
            else
                w.WriteLine("  MMIO 0x59A0 (PL1 / PL2) : unavailable ({0})", mErr ?? "unknown");

            int uvCore, uvCache; string uvErr;
            if (intel.TryReadVoltageOffsets(out uvCore, out uvCache, out uvErr))
                w.WriteLine("  Voltage offset (0x150)  : core {0} mV | cache {1} mV", uvCore, uvCache);
            else
                w.WriteLine("  Voltage offset (0x150)  : unavailable ({0})", uvErr ?? "unknown");

            // What M-Helper was asked to keep vs what the registers hold now: a mismatch means something reset them.
            try
            {
                IntelSnapshotSettings s;
                using (AppSettings cfg = AppSettings.LoadReadOnly()) s = cfg.GetIntelSnapshot();   // no crash-guard recovery, no save
                w.WriteLine("  M-Helper saved settings : PL1={0} | PL2={1} | Temp={2} | Undervolt={3} | Auto-apply={4}",
                    s.Pl1Enabled ? s.Pl1Watts + "W" : "off", s.Pl2Enabled ? s.Pl2Watts + "W" : "off",
                    s.TempEnabled ? s.TempLimitC + "C" : "off", s.UvEnabled ? (s.UvLinked ? s.UvMv + "mV" : s.UvMv + "/" + s.UvCacheMv + "mV") : "off",
                    s.AutoApplyOnStartup ? "ON" : "OFF");
            }
            catch (Exception ex) { w.WriteLine("  M-Helper saved settings : unreadable ({0})", ex.Message); }
            w.WriteLine("  Other tuning software   : {0}", DescribeOtherTuningSoftware());

            // Measured package power over 1 s (MSR 0x611) + what limits the CPU (MSR 0x64F), read-only
            double watts; uint bits;
            intel.TryReadLivePower(out watts, out bits); // baseline
            System.Threading.Thread.Sleep(1000);
            if (intel.TryReadLivePower(out watts, out bits))
            {
                w.WriteLine("  CPU power now (1 s)     : {0:F1} W", watts);
                w.WriteLine("  Limited right now by    : {0}", IntelMsrController.ListLimitReasonBits(bits & 0xFFFFu));
                w.WriteLine("  Limited earlier (log)   : {0}", IntelMsrController.ListLimitReasonBits(bits >> 16));
            }
            else
            {
                w.WriteLine("  CPU power now (1 s)     : unavailable (MSR 0x611 read failed)");
            }
        }

        /// <summary>Running programs/services that also write CPU power or temp limits (they can undo M-Helper's).</summary>
        private static string DescribeOtherTuningSoftware()
        {
            var found = new System.Collections.Generic.List<string>();
            string[][] procs = {
                new[] { "ThrottleStop", "ThrottleStop" },
                new[] { "XtuService", "Intel XTU" }, new[] { "PerfTune", "Intel XTU" },
                new[] { "MSI.CentralServer", "MSI Center" }, new[] { "MSI Center", "MSI Center" },
            };
            foreach (string[] p in procs)
            {
                try
                {
                    Process[] list = Process.GetProcessesByName(p[0]);
                    if (list.Length > 0 && !found.Contains(p[1])) found.Add(p[1]);
                    foreach (Process x in list) x.Dispose();
                }
                catch { }
            }
            string[][] services = {
                new[] { "esifsvc", "Intel DTT (esifsvc)" },
                new[] { "ipfsvc", "Intel IPF (ipfsvc)" },
                new[] { "XTU3SERVICE", "Intel XTU" },
            };
            foreach (string[] s in services)
            {
                try
                {
                    using (var sc = new System.ServiceProcess.ServiceController(s[0]))
                    {
                        if (sc.Status == System.ServiceProcess.ServiceControllerStatus.Running && !found.Contains(s[1]))
                            found.Add(s[1] + " running");
                    }
                }
                catch { } // not installed
            }
            return found.Count == 0 ? "none found" : string.Join(", ", found.ToArray());
        }

        /// <summary>The mode M-Helper puts back when it starts (MainForm.RestoreModeAtStartup).</summary>
        private static string DescribeStartupMode()
        {
            try
            {
                using (AppSettings cfg = AppSettings.LoadReadOnly())
                {
                    string s = "last picked: " + cfg.GetExtra(AppSettings.KeyLastMode, "none yet");
                    if (cfg.GetExtraBool(MainForm.KeyAutoEnabled, false))
                        s += string.Format(" | battery / plugged-in rule: {0} / {1}", cfg.GetExtra(MainForm.KeyAutoBatMode, "None"), cfg.GetExtra(MainForm.KeyAutoAcMode, "None"));
                    return s;
                }
            }
            catch (Exception ex) { return "unreadable (" + ex.Message + ")"; }
        }

        private static string DescribeCrash()
        {
            string ignored;
            try { return CrashLog.DescribeLast(out ignored); }
            catch (Exception ex) { return "unreadable (" + ex.Message + ")"; }
        }

        private static void Section(TextWriter w, Action body)
        {
            try { body(); }
            catch (Exception ex) { w.WriteLine("  (error reading this section: {0})", ex.Message); }
        }

        private static void WmiLine(TextWriter w, string label, string wql, params string[] props)
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher(wql))
                using (ManagementObjectCollection col = searcher.Get())
                {
                    bool any = false;
                    foreach (ManagementBaseObject mo in col)
                    {
                        using (mo)
                        {
                            var parts = new StringBuilder();
                            foreach (string p in props)
                            {
                                object v = mo[p];
                                string sv = v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture).Trim();
                                if (sv.Length == 0) continue;
                                if (parts.Length > 0) parts.Append(" | ");
                                parts.Append(sv);
                            }
                            w.WriteLine("  {0}: {1}", label, parts.Length > 0 ? parts.ToString() : "(empty)");
                            any = true;
                        }
                    }
                    if (!any) w.WriteLine("  {0}: (not reported)", label);
                }
            }
            catch (Exception ex)
            {
                w.WriteLine("  {0}: (error: {1})", label, ex.Message);
            }
        }

        private static string QueryFirst(string wql, string prop)
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher(wql))
                using (ManagementObjectCollection col = searcher.Get())
                {
                    foreach (ManagementBaseObject mo in col)
                    {
                        using (mo)
                        {
                            object v = mo[prop];
                            if (v != null) return Convert.ToString(v, CultureInfo.InvariantCulture).Trim();
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        private static string SafeFileToken(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "")
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(c);
                else if (c == ' ' && sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
                if (sb.Length >= 40) break;
            }
            return sb.ToString().Trim('-');
        }

        private static void WriteMsiDevices(TextWriter w)
        {
            // VID_1462 = MSI, VID_0DB0 = MSI (Mystic Light keyboards), VID_1038 = SteelSeries (older MSI keyboards).
            const string wql = "SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE " +
                               "PNPDeviceID LIKE '%VID_1462%' OR PNPDeviceID LIKE '%VID_0DB0%' OR PNPDeviceID LIKE '%VID_1038%'";
            int count = 0;
            using (var searcher = new ManagementObjectSearcher(wql))
            using (ManagementObjectCollection col = searcher.Get())
            {
                foreach (ManagementBaseObject mo in col)
                {
                    using (mo)
                    {
                        string id = Convert.ToString(mo["PNPDeviceID"], CultureInfo.InvariantCulture) ?? "";
                        // Drop the per-machine instance suffix after the last backslash; keep the hardware ID.
                        int cut = id.LastIndexOf('\\');
                        if (cut > 0) id = id.Substring(0, cut);
                        string name = Convert.ToString(mo["Name"], CultureInfo.InvariantCulture) ?? "";
                        w.WriteLine("  {0}  ({1})", id, name);
                        count++;
                    }
                }
            }
            if (count == 0) w.WriteLine("  None found.");
        }

        private static void WriteEcDump(TextWriter w, byte?[] ec)
        {
            w.WriteLine("        00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F");
            for (int row = 0; row < 16; row++)
            {
                var line = new StringBuilder();
                line.AppendFormat(CultureInfo.InvariantCulture, "  0x{0:X2}:", row * 16);
                for (int i = 0; i < 16; i++)
                {
                    byte? b = ec[row * 16 + i];
                    line.Append(' ');
                    line.Append(b.HasValue ? b.Value.ToString("X2", CultureInfo.InvariantCulture) : "--");
                }
                w.WriteLine(line.ToString());
            }
        }
    }
}
