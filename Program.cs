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

        internal const string RelaunchArg = "--relaunch";

        [STAThread]
        private static int Main(string[] args)
        {
            try { SetDefaultDllDirectories(LoadLibrarySearchSystem32); } catch { }
            bool isTrayLaunch = args.Length == 1 && string.Equals(args[0], "--tray", StringComparison.OrdinalIgnoreCase);
            // Started by the self-updater: open the UI once the old instance has exited.
            bool isAfterUpdate = args.Length == 1 && string.Equals(args[0], Updater.RestartArg, StringComparison.OrdinalIgnoreCase);
            // Restarted from Settings after a language change: wait for the old instance like after an update.
            bool isRelaunch = args.Length == 1 && string.Equals(args[0], RelaunchArg, StringComparison.OrdinalIgnoreCase);
            if (args.Length > 0 && !isTrayLaunch && !isAfterUpdate && !isRelaunch)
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
                    try { ownsMutex = singleInstance.WaitOne(isAfterUpdate || isRelaunch ? 20000 : 0, false); }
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

                    CrashLog.Install();   // before any window: background-thread errors otherwise end M-Helper without a trace
                    Updater.JustUpdated = isAfterUpdate;
                    Updater.CleanupLeftovers();

                    using (EventWaitHandle activateEvent = TryCreateActivateEvent())
                    using (var settings = AppSettings.Load())
                    {
                        L.Init(settings.GetExtra(L.SettingKey, L.Auto)); // before any form or static UI text
                        UiFonts.SetLargeText(settings.GetLargeText());
                        Application.EnableVisualStyles();
                        Application.SetCompatibleTextRenderingDefault(false);

                        string acpiError;
                        using (MsiAcpi acpi = MsiAcpi.TryOpen(out acpiError))
                        using (var smu = new RyzenSmuController())
                        using (var intel = new IntelMsrController())
                        using (var rgb = new KeyboardRgbController())
                        {
                            settings.SyncStockFanTable(acpi);   // before MainForm auto-applies a custom curve
                            bool startHidden = isTrayLaunch;
                            Application.Run(new MainForm(acpi, smu, intel, rgb, settings, activateEvent, acpiError, startHidden));
                            CrashLog.MarkCleanExit();   // before the mutex is released: an update / language restart waits on it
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
            writer.WriteLine("  M-Helper.exe --report [<file.txt>]              Save a hardware report .txt (read-only; no file = Save dialog)");
            writer.WriteLine("  M-Helper.exe --battery <50-100>                 Set EC battery charge limit");
            writer.WriteLine("  M-Helper.exe --mode <eco|balanced|extreme>");
            writer.WriteLine("  M-Helper.exe --coolerboost <on|off>");
            writer.WriteLine("  M-Helper.exe --fancurve [<saved curve name>]         Switch to a saved fan curve (no name = list them)");
            writer.WriteLine("  M-Helper.exe --maxclock [<1000..5900|off>] [--ac=1000..5900|off] [--dc=1000..5900|off]");
            writer.WriteLine("      (no arguments = print current max CPU clock limits)");
            writer.WriteLine("  M-Helper.exe --rgb <off|static|breath|cycle|wave> [--color=#RRGGBB] [--brightness=0..100] [--speed=slow|medium|fast|0..100]");
            writer.WriteLine("  M-Helper.exe --kbdlight [<off|low|medium|high>]      Single-colour keyboard backlight (no level = show it)");
            writer.WriteLine("  M-Helper.exe --lightbar <off|static|gradient|rainbow> [--color=#RRGGBB] [--color2=#RRGGBB] [--brightness=0..100]");
            writer.WriteLine("  M-Helper.exe --ryzen [--co=-30..0] [--tdp=15..115] [--temp=65..95]");
            writer.WriteLine("      (Stealth A16 AI+: --co down to -40)");
            writer.WriteLine("  M-Helper.exe --intel [--pl1=15..175] [--pl2=15..200] [--temp=65..105] [--uv=-125..0] [--uv-cache=-125..0]");
        }

        /// <summary>
        /// --mode: M-Helper puts the last picked mode back when it starts, so this one has to be that pick. A running
        /// M-Helper saves it itself (it would overwrite the file); otherwise it goes into the settings file here.
        /// </summary>
        private static bool RememberModeForNextStart(ShiftMode mode)
        {
            try
            {
                using (Mutex singleInstance = CreateOrOpenSingleInstanceMutex())
                {
                    bool owns = false;
                    try { owns = singleInstance.WaitOne(0, false); }
                    catch (AbandonedMutexException) { owns = true; }
                    if (!owns) return FanCurveCommand.TryNoteMode(mode.ToString());
                    try
                    {
                        // Read-only load, as for --fancurve: recovery after a crash is the app's job at its next start.
                        using (var settings = AppSettings.LoadReadOnly())
                        {
                            if (settings.SettingsUnread) return false;
                            if (!settings.LoadedFromFile) return true;   // M-Helper was never started: nothing to put back
                            // Left on by a crash during a game: that recovery sets the mode itself.
                            if (settings.NeedsStartupRecovery) return false;
                            if (settings.GetExtra(AppSettings.KeyLastMode) == mode.ToString()) return true;
                            settings.SetExtra(AppSettings.KeyLastMode, mode.ToString());
                            string err;
                            return settings.Save(out err);
                        }
                    }
                    finally { try { singleInstance.ReleaseMutex(); } catch { } }
                }
            }
            catch { return false; }
        }

        /// <summary>
        /// --fancurve [name] (GitHub #18). A running M-Helper gets the request over its command pipe and applies it
        /// itself (it keeps the settings in memory). Otherwise the curve is applied here while holding the
        /// single-instance lock, so M-Helper cannot start half-way through.
        /// </summary>
        private static int RunFanCurveCli(string[] args)
        {
            if (args.Length == 1)
            {
                using (var settings = AppSettings.LoadReadOnly())
                {
                    var list = settings.GetFanPresets();
                    if (list.Count == 0)
                    {
                        Console.WriteLine("No saved fan curves yet. Save one in Fans + Power -> Saved curves.");
                        return 0;
                    }
                    Console.WriteLine("Saved fan curves:");
                    foreach (AppSettings.FanPreset p in list) Console.WriteLine("  " + p.Name);
                    return 0;
                }
            }
            string name = args.Length == 2 ? AppSettings.CleanFanPresetName(args[1]) : "";
            if (name.Length == 0)
            {
                Console.Error.WriteLine("ERROR: Usage: M-Helper.exe --fancurve \"<saved curve name>\" (quote names with spaces)");
                return 2;
            }

            string reply, message;
            if (!FanCurveCommand.TrySendToRunning(name, out reply, out message))
            {
                using (Mutex singleInstance = CreateOrOpenSingleInstanceMutex())
                {
                    bool owns = false;
                    try { owns = singleInstance.WaitOne(0, false); }
                    catch (AbandonedMutexException) { owns = true; }
                    if (!owns)
                    {
                        Console.Error.WriteLine("ERROR: M-Helper is running but did not take the request (versions before 1.0.37 can't). Exit it and run the command again.");
                        return 1;
                    }
                    try
                    {
                        // Read-only load: no crash-guard / game recovery here, that is the app's job at its next start.
                        using (var settings = AppSettings.LoadReadOnly())
                        {
                            if (settings.NeedsStartupRecovery)
                            {
                                Console.Error.WriteLine("ERROR: M-Helper did not close normally last time. Start M-Helper once, then run the command again.");
                                return 1;
                            }
                            string err;
                            using (MsiAcpi acpi = MsiAcpi.TryOpen(out err))
                            {
                                if (acpi == null)
                                {
                                    Console.Error.WriteLine("ERROR: " + err);
                                    return 1;
                                }
                                settings.SyncStockFanTable(acpi);
                                reply = FanCurveCommand.Apply(acpi, settings, name, out message);
                            }
                        }
                    }
                    finally
                    {
                        try { singleInstance.ReleaseMutex(); } catch { }
                    }
                }
            }

            if (reply == FanCurveCommand.ReplyOk)
            {
                Console.WriteLine(message);
                return 0;
            }
            Console.Error.WriteLine("ERROR: " + message);
            if (reply == FanCurveCommand.ReplyNotFound) Console.Error.WriteLine("Run M-Helper.exe --fancurve to list the saved curves.");
            return 1;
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

            if (cmd == "--fancurve")
            {
                return RunFanCurveCli(args);
            }

            if (cmd == "--lightbar")
            {
                return RunLightbarCli(args);
            }

            if (cmd == "--maxclock")
            {
                return RunMaxClockCli(args);
            }

            string err;
            using (MsiAcpi acpi = MsiAcpi.TryOpen(out err))
            using (var smu = new RyzenSmuController())
            using (var intel = new IntelMsrController())
            using (var rgb = new KeyboardRgbController())
            {
                // --report works even when MSI ACPI-WMI is missing: that is exactly the unsupported-model case.
                if (cmd == "--report")
                {
                    if (args.Length == 2)
                    {
                        try
                        {
                            HardwareReport.SaveToPath(args[1], acpi, err, smu, intel, rgb);
                            Console.WriteLine("Hardware report saved to " + Path.GetFullPath(args[1]));
                            return 0;
                        }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine("ERROR: Could not save report: " + ex.Message);
                            return 1;
                        }
                    }
                    if (args.Length == 1)
                    {
                        Application.EnableVisualStyles();
                        bool saved = HardwareReport.SaveWithDialog(null, acpi, err, smu, intel, rgb);
                        return saved ? 0 : 1;   // 1 = cancelled or not written
                    }
                    Console.Error.WriteLine("ERROR: Usage: M-Helper.exe --report [<file.txt>]");
                    return 2;
                }

                // --intel needs only the CPU + PawnIO, not MSI ACPI-WMI (works on any Intel laptop).
                if (cmd == "--intel")
                {
                    int? pl1 = null, pl2 = null, temp = null, uv = null, uvCache = null;
                    for (int i = 1; i < args.Length; i++)
                    {
                        string a = args[i];
                        int v;
                        if (a.StartsWith("--pl1=", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!int.TryParse(a.Substring(6), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < IntelMsrController.MinPl1W || v > IntelMsrController.MaxPl1W)
                            {
                                Console.Error.WriteLine("ERROR: --pl1 must be an integer between {0} and {1} (Watts).", IntelMsrController.MinPl1W, IntelMsrController.MaxPl1W);
                                return 2;
                            }
                            pl1 = v;
                        }
                        else if (a.StartsWith("--pl2=", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!int.TryParse(a.Substring(6), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < IntelMsrController.MinPl2W || v > IntelMsrController.MaxPl2W)
                            {
                                Console.Error.WriteLine("ERROR: --pl2 must be an integer between {0} and {1} (Watts).", IntelMsrController.MinPl2W, IntelMsrController.MaxPl2W);
                                return 2;
                            }
                            pl2 = v;
                        }
                        else if (a.StartsWith("--temp=", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!int.TryParse(a.Substring(7), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < IntelMsrController.MinTempC || v > IntelMsrController.MaxTempC)
                            {
                                Console.Error.WriteLine("ERROR: --temp must be an integer between {0} and {1} (Celsius).", IntelMsrController.MinTempC, IntelMsrController.MaxTempC);
                                return 2;
                            }
                            temp = v;
                        }
                        else if (a.StartsWith("--uv=", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!int.TryParse(a.Substring(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < IntelMsrController.MinUvMv || v > IntelMsrController.MaxUvMv)
                            {
                                Console.Error.WriteLine("ERROR: --uv must be an integer between {0} and {1} (mV; 0 removes the undervolt).", IntelMsrController.MinUvMv, IntelMsrController.MaxUvMv);
                                return 2;
                            }
                            uv = v;
                        }
                        else if (a.StartsWith("--uv-cache=", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!int.TryParse(a.Substring(11), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < IntelMsrController.MinUvMv || v > IntelMsrController.MaxUvMv)
                            {
                                Console.Error.WriteLine("ERROR: --uv-cache must be an integer between {0} and {1} (mV).", IntelMsrController.MinUvMv, IntelMsrController.MaxUvMv);
                                return 2;
                            }
                            uvCache = v;
                        }
                        else
                        {
                            Console.Error.WriteLine("ERROR: Unrecognized --intel option '" + a + "'.");
                            return 2;
                        }
                    }

                    if (uvCache.HasValue && !uv.HasValue)
                    {
                        Console.Error.WriteLine("ERROR: --uv-cache needs --uv=<core mV> too.");
                        return 2;
                    }
                    if (!pl1.HasValue && !pl2.HasValue && !temp.HasValue && !uv.HasValue)
                    {
                        Console.Error.WriteLine("ERROR: --intel requires at least one of --pl1=<15..175>, --pl2=<15..200>, --temp=<65..105> or --uv=<-125..0>.");
                        return 2;
                    }

                    IntelApplyResult res = intel.ApplyTuning(pl1, pl2, temp, uv, uvCache);
                    if (!res.Ok)
                    {
                        Console.Error.WriteLine("ERROR: " + res.Summary);
                        return 1;
                    }
                    Console.WriteLine("Applied: " + res.Summary);
                    if (res.PowerLimitsChanged) Console.WriteLine("Note: " + IntelApplyResult.HwinfoHint);
                    return 0;
                }

                if (acpi == null && cmd != "--ryzen")   // the CPU limits don't go through MSI's interface
                {
                    Console.Error.WriteLine("ERROR: " + err);
                    return 1;
                }

                if ((cmd == "--status" || cmd == "-s") && args.Length == 1)
                {
                    HardwareReport.WriteStatus(Console.Out, acpi, smu, intel, rgb);
                    return 0;
                }

                if (cmd == "--battery")
                {
                    int pct;
                    if (args.Length != 2 || !int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out pct) || pct < 50 || pct > 100)
                    {
                        Console.Error.WriteLine("ERROR: Battery limit must be an integer between 50 and 100.");
                        return 2;
                    }
                    bool ok = acpi.SetChargeLimit(pct);
                    if (!ok) { Console.Error.WriteLine("ERROR: Failed to set battery charge limit."); return 1; }
                    Console.WriteLine("Battery charge limit set to " + pct + "%.");
                    return 0;
                }

                if (cmd == "--kbdlight")
                {
                    return RunKbdLightCli(args, acpi, rgb);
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
                    if (!RememberModeForNextStart(m)) Console.WriteLine("Note: not remembered for the next start of M-Helper.");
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
                            if (!int.TryParse(a.Substring(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < smu.MinCoForCpu || v > RyzenSmuController.MaxCo)
                            {
                                Console.Error.WriteLine("ERROR: --co must be an integer between {0} and {1}.", smu.MinCoForCpu, RyzenSmuController.MaxCo);
                                return 2;
                            }
                            co = v;
                        }
                        else if (a.StartsWith("--tdp=", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!int.TryParse(a.Substring(6), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < RyzenSmuController.MinTdpW || v > RyzenSmuController.MaxTdpW)
                            {
                                Console.Error.WriteLine("ERROR: --tdp must be an integer between {0} and {1} (Watts).", RyzenSmuController.MinTdpW, RyzenSmuController.MaxTdpW);
                                return 2;
                            }
                            tdp = v;
                        }
                        else if (a.StartsWith("--temp=", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!int.TryParse(a.Substring(7), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < RyzenSmuController.MinTempC || v > RyzenSmuController.MaxTempC)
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
                        Console.Error.WriteLine("ERROR: --ryzen requires at least one of --co=<-30..0, Stealth A16 AI+ -40..0>, --tdp=<15..115>, or --temp=<65..95>.");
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

        /// <summary>
        /// --kbdlight [off|low|medium|high] (GitHub #26): the single-colour EC backlight, on the same laptops as the Keyboard light
        /// window. Written straight to the EC, so it works with and without M-Helper in the tray, like the laptop's own key.
        /// </summary>
        private static int RunKbdLightCli(string[] args, MsiAcpi acpi, KeyboardRgbController rgb)
        {
            string[] names = { "off", "low", "medium", "high" };
            int level = -1;
            if (args.Length == 2)
            {
                string v = args[1].ToLowerInvariant();
                level = v == "med" ? 2 : Array.IndexOf(names, v);
                if (level < 0 && v.Length == 1 && v[0] >= '0' && v[0] <= '3') level = v[0] - '0';
            }
            if (args.Length > 2 || (args.Length == 2 && level < 0))
            {
                Console.Error.WriteLine("ERROR: --kbdlight takes one of: off | low | medium | high (or 0-3).");
                return 2;
            }
            if (rgb != null && rgb.IsSupported)
            {
                Console.Error.WriteLine("ERROR: This laptop has an RGB keyboard (" + rgb.DeviceName + "). Use --rgb.");
                return 1;
            }
            int? now = acpi.ReadKbdBacklightLevel();
            if (!now.HasValue)
            {
                Console.Error.WriteLine("ERROR: No single-colour keyboard backlight known on this laptop.");
                return 1;
            }
            if (level < 0)
            {
                Console.WriteLine("Keyboard backlight: " + names[now.Value] + ".");
                return 0;
            }
            if (!acpi.SetKbdBacklightLevel(level))
            {
                Console.Error.WriteLine("ERROR: Failed to set the keyboard backlight.");
                return 1;
            }
            Console.WriteLine("Keyboard backlight set to " + names[level] + ".");
            using (AppSettings ro = AppSettings.LoadReadOnly())
            {
                if (ro.GetExtraBool(KeyboardLightFollow.KeyOn, false))
                    Console.WriteLine("Note: \"Brightness follows the CPU temperature\" is on, so M-Helper changes it again at the next temperature step.");
            }
            return 0;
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
            int speed = KeyboardRgbController.DefaultSpeedPct;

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
                    if (!int.TryParse(a.Substring(13), NumberStyles.Integer, CultureInfo.InvariantCulture, out brightness) || brightness < 0 || brightness > 100)
                    {
                        Console.Error.WriteLine("ERROR: --brightness must be an integer between 0 and 100.");
                        return 2;
                    }
                }
                else if (a.StartsWith("--speed=", StringComparison.OrdinalIgnoreCase))
                {
                    string sv = a.Substring(8).ToLowerInvariant();
                    switch (sv)
                    {
                        case "slow": speed = 0; break;
                        case "medium": case "med": speed = 50; break;
                        case "fast": speed = 100; break;
                        default:
                            if (!int.TryParse(sv, NumberStyles.Integer, CultureInfo.InvariantCulture, out speed) || speed < 0 || speed > 100)
                            {
                                Console.Error.WriteLine("ERROR: --speed must be slow | medium | fast or an integer between 0 and 100.");
                                return 2;
                            }
                            break;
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
                    Console.Error.WriteLine("ERROR: No supported keyboard detected (MSI Mystic Light or SteelSeries 1038:1122 / 113A).");
                    return 1;
                }
                if (!rgb.SupportsEffects && mode != KeyboardRgbMode.Off && mode != KeyboardRgbMode.Static)
                {
                    Console.Error.WriteLine("ERROR: " + rgb.DeviceName + " supports only: off | static");
                    return 1;
                }
                if (rgb.Kind == KeyboardRgbKind.SteelSeriesKlc)
                {
                    // White balance saved in the Keyboard RGB window. Not stored in the keyboard: lasts until restart / sleep.
                    using (AppSettings ro = AppSettings.LoadReadOnly())
                    {
                        KeyboardRgbSettings saved = ro.GetRgbSettings();
                        rgb.SetWhiteBalance(saved.WhiteR, saved.WhiteG, saved.WhiteB);
                    }
                }
                string err;
                if (!rgb.Apply(mode, color, brightness, speed, true, out err))
                {
                    Console.Error.WriteLine("ERROR: " + err);
                    return 1;
                }
                Console.WriteLine("Keyboard RGB applied: {0} ({1}% brightness) on {2}.", mode, brightness, rgb.DeviceName);
                FanCurveCommand.TryNoteRgb(mode, color.ToArgb() & 0xFFFFFF, brightness, speed);
                return 0;
            }
        }

        private static int RunLightbarCli(string[] args)
        {
            if (args.Length < 2)
            {
                Console.Error.WriteLine("ERROR: --lightbar requires mode: off | static | gradient | rainbow");
                return 2;
            }

            bool on;
            LightbarPattern pattern = LightbarPattern.Solid;
            switch (args[1].ToLowerInvariant())
            {
                case "off": on = false; break;
                case "static": on = true; pattern = LightbarPattern.Solid; break;
                case "gradient": on = true; pattern = LightbarPattern.Gradient; break;
                case "rainbow": on = true; pattern = LightbarPattern.Rainbow; break;
                default:
                    Console.Error.WriteLine("ERROR: Unknown --lightbar mode '" + args[1] + "'. Use: off | static | gradient | rainbow");
                    return 2;
            }

            Color color = Color.FromArgb(0xE1, 0x1D, 0x48);
            Color color2 = Color.FromArgb(0x3B, 0x82, 0xF6);
            int brightness = 100;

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
                else if (a.StartsWith("--color2=", StringComparison.OrdinalIgnoreCase))
                {
                    string hex = a.Substring(9).TrimStart('#');
                    int rgbInt;
                    if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgbInt))
                    {
                        Console.Error.WriteLine("ERROR: --color2 must be a 6-digit hex code like #3B82F6.");
                        return 2;
                    }
                    color2 = Color.FromArgb((rgbInt >> 16) & 0xFF, (rgbInt >> 8) & 0xFF, rgbInt & 0xFF);
                }
                else if (a.StartsWith("--brightness=", StringComparison.OrdinalIgnoreCase))
                {
                    if (!int.TryParse(a.Substring(13), out brightness) || brightness < 0 || brightness > 100)
                    {
                        Console.Error.WriteLine("ERROR: --brightness must be an integer between 0 and 100.");
                        return 2;
                    }
                }
                else
                {
                    Console.Error.WriteLine("ERROR: Unrecognized --lightbar option '" + a + "'.");
                    return 2;
                }
            }

            using (var rgb = new KeyboardRgbController())
            {
                if (!rgb.HasLightbar)
                {
                    Console.Error.WriteLine("ERROR: No supported SteelSeries ALC lightbar or touchpad light detected (1038:114B / 1169).");
                    return 1;
                }
                if (on && pattern != LightbarPattern.Solid && !rgb.LightbarSupportsMultiColor)
                {
                    Console.Error.WriteLine("ERROR: Multi-colour patterns (gradient / rainbow) are not supported on " + rgb.LightbarDeviceName + ".");
                    return 2;
                }
                string err;
                if (!rgb.ApplyLightbar(on, pattern, color, color2, brightness, out err))
                {
                    Console.Error.WriteLine("ERROR: " + err);
                    return 1;
                }
                string label = !on || brightness <= 0 ? "Off"
                    : pattern == LightbarPattern.Gradient ? "Gradient"
                    : pattern == LightbarPattern.Rainbow ? "Rainbow"
                    : "Static";
                Console.WriteLine("Lightbar applied: {0} ({1}% brightness) on {2}.", label, brightness, rgb.LightbarDeviceName);
                FanCurveCommand.TryNoteLightbar(on && brightness > 0, pattern, color.ToArgb() & 0xFFFFFF, color2.ToArgb() & 0xFFFFFF, brightness);
                return 0;
            }
        }

        private static bool TryParseMaxClockArg(string raw, out int mhz)
        {
            mhz = 0;
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s == "0" || s == "off" || s == "none") { mhz = 0; return true; }
            int v;
            if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return false;
            if (v < 1000 || v > 5900) return false;
            mhz = v;
            return true;
        }

        private static int RunMaxClockCli(string[] args)
        {
            if (args.Length == 1)
            {
                Console.WriteLine("Max CPU clock: " + SystemTuning.DescribeMaxCpuMhz() + ".");
                return 0;
            }

            int? ac = null, dc = null;
            for (int i = 1; i < args.Length; i++)
            {
                string a = args[i];
                int v;
                if (a.StartsWith("--ac=", StringComparison.OrdinalIgnoreCase))
                {
                    if (!TryParseMaxClockArg(a.Substring(5), out v))
                    {
                        Console.Error.WriteLine("ERROR: --ac must be 1000..5900 (MHz) or off.");
                        return 2;
                    }
                    ac = v;
                }
                else if (a.StartsWith("--dc=", StringComparison.OrdinalIgnoreCase))
                {
                    if (!TryParseMaxClockArg(a.Substring(5), out v))
                    {
                        Console.Error.WriteLine("ERROR: --dc must be 1000..5900 (MHz) or off.");
                        return 2;
                    }
                    dc = v;
                }
                else if (!a.StartsWith("-", StringComparison.Ordinal) && args.Length == 2)
                {
                    if (!TryParseMaxClockArg(a, out v))
                    {
                        Console.Error.WriteLine("ERROR: --maxclock value must be 1000..5900 (MHz) or off.");
                        return 2;
                    }
                    ac = dc = v;
                }
                else
                {
                    Console.Error.WriteLine("ERROR: Unrecognized --maxclock option '" + a + "'. Use: --maxclock [<1000..5900|off>] [--ac=...] [--dc=...]");
                    return 2;
                }
            }

            if (!SystemTuning.SetMaxCpuMhz(ac, dc))
            {
                Console.Error.WriteLine("ERROR: Failed to set Windows Max CPU clock (PROCFREQMAX).");
                return 1;
            }
            Console.WriteLine("Max CPU clock set: " + SystemTuning.DescribeMaxCpuMhz() + ".");
            return 0;
        }
    }
}
