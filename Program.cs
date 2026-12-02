using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    internal static class Program
    {
        private const string SingleInstanceMutexName = @"Global\M-Helper.SingleInstance";
        private const string ActivateEventName = @"Global\M-Helper.Activate";

        private const int StdOutputHandle = -11;
        private const uint LoadLibrarySearchSystem32 = 0x00000800u;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetDefaultDllDirectories(uint directoryFlags);

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        private static Mutex CreateOrOpenSingleInstanceMutex()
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

            try
            {
                bool created;
                return new Mutex(false, SingleInstanceMutexName, out created, sec);
            }
            catch
            {
                try { return Mutex.OpenExisting(SingleInstanceMutexName); }
                catch
                {
                    bool localCreated;
                    return new Mutex(false, @"Local\M-Helper.SingleInstance", out localCreated, sec);
                }
            }
        }

        private static EventWaitHandle TryCreateActivateEvent()
        {
            var evSec = new EventWaitHandleSecurity();
            evSec.SetAccessRuleProtection(true, false);
            evSec.AddAccessRule(new EventWaitHandleAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                EventWaitHandleRights.FullControl,
                AccessControlType.Allow));
            evSec.AddAccessRule(new EventWaitHandleAccessRule(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                EventWaitHandleRights.FullControl,
                AccessControlType.Allow));

            try
            {
                bool created;
                return new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName, out created, evSec);
            }
            catch
            {
                try { return EventWaitHandle.OpenExisting(ActivateEventName); }
                catch { return null; }
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            try { SetDefaultDllDirectories(LoadLibrarySearchSystem32); } catch { }
            bool isTrayLaunch = args.Length == 1 && string.Equals(args[0], "--tray", StringComparison.OrdinalIgnoreCase);
            if (args.Length > 0 && !isTrayLaunch)
            {
                IntPtr stdOut = GetStdHandle(StdOutputHandle);
                if (stdOut == IntPtr.Zero || stdOut == new IntPtr(-1))
                {
                    AttachConsole(-1);
                }
                return RunCli(args);
            }

            using (Mutex singleInstance = CreateOrOpenSingleInstanceMutex())
            {
                bool ownsMutex = false;
                try
                {
                    try { ownsMutex = singleInstance.WaitOne(0, false); }
                    catch (AbandonedMutexException) { ownsMutex = true; }

                    if (!ownsMutex)
                    {
                        try
                        {
                            using (var ev = EventWaitHandle.OpenExisting(ActivateEventName, EventWaitHandleRights.Modify))
                                ev.Set();
                        }
                        catch { }
                        return 0;
                    }

                    using (EventWaitHandle activateEvent = TryCreateActivateEvent())
                    using (var settings = AppSettings.Load())
                    {
                        UiFonts.SetLargeText(settings.GetLargeText());
                        Application.EnableVisualStyles();
                        Application.SetCompatibleTextRenderingDefault(false);

                        string acpiError;
                        using (MsiAcpi acpi = MsiAcpi.TryOpen(out acpiError))
                        using (var smu = new RyzenSmuController())
                        using (var rgb = new KeyboardRgbController())
                        {
                            bool startHidden = isTrayLaunch;
                            Application.Run(new MainForm(acpi, smu, rgb, settings, activateEvent, acpiError, startHidden));
                        }
                    }
                    return 0;
                }
                finally
                {
                    if (ownsMutex)
                    {
                        try { singleInstance.ReleaseMutex(); } catch { }
                    }
                }
            }
        }

        private static void PrintUsage(TextWriter writer)
        {
            writer.WriteLine("Usage:");
            writer.WriteLine("  M-Helper.exe                                    Launch tray UI");
            writer.WriteLine("  M-Helper.exe --tray                             Launch minimized to tray");
            writer.WriteLine("  M-Helper.exe --status                           Print hardware status (read-only)");
            writer.WriteLine("  M-Helper.exe --battery <50-100>                 Set EC battery charge limit");
            writer.WriteLine("  M-Helper.exe --mode <eco|balanced|extreme>");
            writer.WriteLine("  M-Helper.exe --coolerboost <on|off>");
            writer.WriteLine("  M-Helper.exe --rgb <off|static|breath|cycle|wave> [--color=#RRGGBB] [--brightness=0..100] [--speed=slow|medium|fast]");
            writer.WriteLine("  M-Helper.exe --ryzen [--co=-30..0] [--tdp=15..115] [--temp=65..95]");
        }

        private static int RunCli(string[] args)
        {
            string cmd = args[0].ToLowerInvariant();
            if (cmd == "--help" || cmd == "-h" || cmd == "/?")
            {
                PrintUsage(Console.Out);
                return 0;
            }

            if (cmd == "--rgb")
            {
                return RunRgbCli(args);
            }

            string err;
            using (MsiAcpi acpi = MsiAcpi.TryOpen(out err))
            using (var smu = new RyzenSmuController())
            using (var rgb = new KeyboardRgbController())
            {
                if (acpi == null)
                {
                    Console.Error.WriteLine("ERROR: " + err);
                    return 1;
                }

                if ((cmd == "--status" || cmd == "-s") && args.Length == 1)
                {
                    EcSnapshot s = acpi.ReadSnapshot();
                    string gpuErr;
                    FirmwareGpuInfo gpu = FirmwareGpuSwitch.Read(out gpuErr);
                    int msiInstalled;
                    int msiRunning = SystemTuning.CountRunningMsiServices(out msiInstalled);
                    string pawnVer = RyzenSmuController.GetInstalledPawnIoVersion();
                    string modStatus;
                    RyzenSmuController.VerifyModuleIntegrity(out modStatus);

                    Console.WriteLine("M-Helper Status");
                    Console.WriteLine("  WMI Version   : {0}.{1}", acpi.WmiMajor, acpi.WmiMinor);
                    Console.WriteLine("  EC Firmware   : {0}", acpi.EcFirmware);
                    Console.WriteLine("  Write Safety  : {0}", acpi.CanWrite ? "OK" : ("LOCKED (" + acpi.WriteDisabledReason + ")"));
                    Console.WriteLine("  CPU / GPU     : CPU {0}C ({1} RPM) | GPU {2}C ({3} RPM)", s.CpuTempC, s.CpuFanRpm, s.GpuTempC, s.GpuFanRpm);
                    Console.WriteLine("  Battery       : {0}% ({1}) | Rate: {2:F1}W | Health: {3:F1}% | Limit: {4}%",
                        s.BatteryPercent, s.AcOnline ? "AC" : "DC", s.BatteryWatts, s.BatteryHealthPct, s.ChargeLimitPct);
                    Console.WriteLine("  Performance   : {0} | Win Power: {1} | CPU Boost: {2}",
                        s.ShiftMode, SystemTuning.GetWindowsPowerMode(), SystemTuning.GetCpuBoostMode());
                    Console.WriteLine("  Fan / Cooling : {0} | Cooler Boost: {1}", s.FanMode, s.CoolerBoost ? "ON" : "OFF");
                    Console.WriteLine("  Extra (EC)    : Webcam={0} | FnWinSwap={1}",
                        s.WebcamEnabled ? "ON" : "OFF", s.FnWinSwapped ? "SWAPPED" : "DEFAULT");
                    Console.WriteLine("  MSI Services  : {0} running / {1} installed", msiRunning, msiInstalled);
                    Console.WriteLine("  Ryzen SMU     : CPU={0} | PawnIO={1} | RyzenSMU.bin={2}",
                        smu.IsCpuSupported ? ("Supported (" + smu.CpuKind + ")") : ("LOCKED (" + smu.CpuGuardReason + ")"),
                        pawnVer != null ? ("v" + pawnVer) : "Not installed",
                        modStatus);
                    Console.WriteLine("  Keyboard RGB  : {0}", rgb.DeviceName);
                    if (gpu != null)
                    {
                        Console.WriteLine("  GPU MUX Mode  : Active={0}, Requested={1} (MsiDCVarData[5]=0x{2:X2}, Supported={3}, FastStartup={4})",
                            gpu.Current, gpu.Requested, gpu.RawByte5, gpu.SwitchSupported, FirmwareGpuSwitch.IsFastStartupEnabled() ? "ON" : "OFF");
                    }
                    else
                    {
                        Console.WriteLine("  GPU MUX Mode  : Unavailable ({0})", gpuErr);
                    }
                    return 0;
                }

                if (cmd == "--battery")
                {
                    int pct;
                    if (args.Length != 2 || !int.TryParse(args[1], out pct) || pct < 50 || pct > 100)
                    {
                        Console.Error.WriteLine("ERROR: Battery limit must be an integer between 50 and 100.");
                        return 2;
                    }
                    bool ok = acpi.SetChargeLimit(pct);
                    if (!ok) { Console.Error.WriteLine("ERROR: Failed to set battery charge limit."); return 1; }
                    Console.WriteLine("Battery charge limit set to " + pct + "%.");
                    return 0;
                }

                if (cmd == "--mode")
                {
                    if (args.Length != 2)
                    {
                        Console.Error.WriteLine("ERROR: Mode must be: eco | balanced | extreme");
                        return 2;
                    }
                    ShiftMode m = ShiftMode.Unknown;
                    switch (args[1].ToLowerInvariant())
                    {
                        case "eco": m = ShiftMode.Eco; break;
                        case "balanced": m = ShiftMode.Balanced; break;
                        case "extreme": case "turbo": m = ShiftMode.Extreme; break;
                    }
                    if (m == ShiftMode.Unknown)
                    {
                        Console.Error.WriteLine("ERROR: Mode must be: eco | balanced | extreme");
                        return 2;
                    }
                    bool ok = acpi.SetShiftMode(m);
                    if (!ok) { Console.Error.WriteLine("ERROR: Failed to set performance mode."); return 1; }
                    Console.WriteLine("Performance mode set to " + m + ".");
                    return 0;
                }

                if (cmd == "--coolerboost")
                {
                    if (args.Length != 2)
                    {
                        Console.Error.WriteLine("ERROR: --coolerboost requires 'on' or 'off'.");
                        return 2;
                    }
                    string val = args[1].ToLowerInvariant();
                    if (val != "on" && val != "1" && val != "off" && val != "0")
                    {
                        Console.Error.WriteLine("ERROR: --coolerboost value must be 'on' or 'off'.");
                        return 2;
                    }
                    bool on = val == "on" || val == "1";
                    bool ok = acpi.SetCoolerBoost(on);
                    if (!ok) { Console.Error.WriteLine("ERROR: Failed to toggle Cooler Boost."); return 1; }
                    Console.WriteLine("Cooler Boost " + (on ? "ON" : "OFF") + ".");
                    return 0;
                }

                if (cmd == "--ryzen")
                {
                    int? co = null, tdp = null, temp = null;
                    for (int i = 1; i < args.Length; i++)
                    {
                        string a = args[i];
                        int v;
                        if (a.StartsWith("--co=", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!int.TryParse(a.Substring(5), out v) || v < RyzenSmuController.MinCo || v > RyzenSmuController.MaxCo)
                            {
                                Console.Error.WriteLine("ERROR: --co must be an integer between {0} and {1}.", RyzenSmuController.MinCo, RyzenSmuController.MaxCo);
                                return 2;
                            }
                            co = v;
                        }
                        else if (a.StartsWith("--tdp=", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!int.TryParse(a.Substring(6), out v) || v < RyzenSmuController.MinTdpW || v > RyzenSmuController.MaxTdpW)
                            {
                                Console.Error.WriteLine("ERROR: --tdp must be an integer between {0} and {1} (Watts).", RyzenSmuController.MinTdpW, RyzenSmuController.MaxTdpW);
                                return 2;
                            }
                            tdp = v;
                        }
                        else if (a.StartsWith("--temp=", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!int.TryParse(a.Substring(7), out v) || v < RyzenSmuController.MinTempC || v > RyzenSmuController.MaxTempC)
                            {
                                Console.Error.WriteLine("ERROR: --temp must be an integer between {0} and {1} (Celsius).", RyzenSmuController.MinTempC, RyzenSmuController.MaxTempC);
                                return 2;
                            }
                            temp = v;
                        }
                        else
                        {
                            Console.Error.WriteLine("ERROR: Unrecognized --ryzen option '" + a + "'.");
                            return 2;
                        }
                    }

                    if (!co.HasValue && !tdp.HasValue && !temp.HasValue)
                    {
                        Console.Error.WriteLine("ERROR: --ryzen requires at least one of --co=<-30..0>, --tdp=<15..115>, or --temp=<65..95>.");
                        return 2;
                    }

                    RyzenApplyResult res = smu.ApplyTuning(co, tdp, temp);
                    if (!res.Ok)
                    {
                        Console.Error.WriteLine("ERROR: " + res.Summary);
                        return 1;
                    }
                    Console.WriteLine("Applied: " + res.Summary);
                    return 0;
                }

                Console.Error.WriteLine("ERROR: Unknown or incomplete command '" + string.Join(" ", args) + "'.");
                PrintUsage(Console.Error);
                return 2;
            }
        }

        private static int RunRgbCli(string[] args)
        {
            if (args.Length < 2)
            {
                Console.Error.WriteLine("ERROR: --rgb requires mode: off | static | breath | cycle | wave");
                return 2;
            }

            KeyboardRgbMode mode;
            switch (args[1].ToLowerInvariant())
            {
                case "off": mode = KeyboardRgbMode.Off; break;
                case "static": mode = KeyboardRgbMode.Static; break;
                case "breath": case "breathing": mode = KeyboardRgbMode.Breathing; break;
                case "cycle": mode = KeyboardRgbMode.Cycle; break;
                case "wave": mode = KeyboardRgbMode.Wave; break;
                default:
                    Console.Error.WriteLine("ERROR: Unknown --rgb mode '" + args[1] + "'. Use: off | static | breath | cycle | wave");
                    return 2;
            }

            Color color = Color.FromArgb(0xE1, 0x1D, 0x48);
            int brightness = 100;
            KeyboardRgbSpeed speed = KeyboardRgbSpeed.Medium;

            for (int i = 2; i < args.Length; i++)
            {
                string a = args[i];
                if (a.StartsWith("--color=", StringComparison.OrdinalIgnoreCase))
                {
                    string hex = a.Substring(8).TrimStart('#');
                    int rgbInt;
                    if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgbInt))
                    {
                        Console.Error.WriteLine("ERROR: --color must be a 6-digit hex code like #FF0044.");
                        return 2;
                    }
                    color = Color.FromArgb((rgbInt >> 16) & 0xFF, (rgbInt >> 8) & 0xFF, rgbInt & 0xFF);
                }
                else if (a.StartsWith("--brightness=", StringComparison.OrdinalIgnoreCase))
                {
                    if (!int.TryParse(a.Substring(13), out brightness) || brightness < 0 || brightness > 100)
                    {
                        Console.Error.WriteLine("ERROR: --brightness must be an integer between 0 and 100.");
                        return 2;
                    }
                }
                else if (a.StartsWith("--speed=", StringComparison.OrdinalIgnoreCase))
                {
                    switch (a.Substring(8).ToLowerInvariant())
                    {
                        case "slow": speed = KeyboardRgbSpeed.Slow; break;
                        case "medium": case "med": speed = KeyboardRgbSpeed.Medium; break;
                        case "fast": speed = KeyboardRgbSpeed.Fast; break;
                        default:
                            Console.Error.WriteLine("ERROR: --speed must be: slow | medium | fast");
                            return 2;
                    }
                }
                else
                {
                    Console.Error.WriteLine("ERROR: Unrecognized --rgb option '" + a + "'.");
                    return 2;
                }
            }

            using (var rgb = new KeyboardRgbController())
            {
                if (!rgb.IsSupported)
                {
                    Console.Error.WriteLine("ERROR: No supported MSI Mystic Light USB HID keyboard detected.");
                    return 1;
                }
                string err;
                if (!rgb.Apply(mode, color, brightness, speed, true, out err))
                {
                    Console.Error.WriteLine("ERROR: " + err);
                    return 1;
                }
                Console.WriteLine("Keyboard RGB applied: {0} ({1}% brightness) on {2}.", mode, brightness, rgb.DeviceName);
                return 0;
            }
        }
    }
}
