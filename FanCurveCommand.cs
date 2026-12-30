using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using MHelper.Hardware;

namespace MHelper
{
    /// <summary>
    /// "--fancurve &lt;name&gt;" (GitHub #18): switch to a saved fan curve from the command line (a shortcut, a script,
    /// a scheduled task). While M-Helper runs, the request goes to it over a named pipe that only Administrators and
    /// SYSTEM can open, and the running app applies the curve: it holds the settings in memory and would otherwise
    /// save over a change made behind its back. When M-Helper is not running, the command applies the curve itself.
    /// The request only names a curve the user already saved, or the performance mode "--mode" just set (to remember it);
    /// nothing else can be sent.
    /// </summary>
    internal static class FanCurveCommand
    {
        private const string PipeName = "MHelper.Command.v1";
        private const int MaxLineBytes = 512;
        private const string CmdFanCurve = "fancurve";
        private const string CmdModeSet = "modeset";         // "--mode set this one": the running app remembers it for the next start
        private const string CmdRgbSet = "rgbset";           // "--rgb" updated lighting: keep tray settings & sleep/wake reapply in sync
        private const string CmdLightbarSet = "lightbarset"; // "--lightbar" updated bar: keep tray settings & sleep/wake reapply in sync

        internal const string ReplyOk = "OK";
        internal const string ReplyNotFound = "NOTFOUND";
        internal const string ReplyError = "ERR";

        /// <summary>Applies a saved curve and keeps it as the custom curve in use, like picking it under Saved curves.</summary>
        internal static string Apply(MsiAcpi acpi, AppSettings settings, string name, out string message)
        {
            AppSettings.FanPreset p = settings.FindFanPreset(name);
            if (p == null)
            {
                message = "No saved fan curve named \"" + AppSettings.CleanFanPresetName(name) + "\".";
                return ReplyNotFound;
            }
            if (!settings.GetCategories().ShowCustomFanCurves)
            {
                message = "Custom fan curves are turned off in Settings.";
                return ReplyError;
            }
            if (acpi == null || !acpi.CanWrite)
            {
                message = "EC writes are locked on this laptop.";
                return ReplyError;
            }
            FanApplyResult res = acpi.ApplyCustomFanSpeeds(p.Cpu, p.Gpu);
            if (!res.Ok)
            {
                message = "Could not apply fan curve \"" + p.Name + "\": " + res.Message;
                return ReplyError;
            }
            settings.UpdateCustomFanSettings(true, res.AppliedCpuSpeeds, res.AppliedGpuSpeeds);
            // As loading it under Saved curves: "Same curve for both fans" would copy the CPU half over the GPU half
            // the next time the editor opens.
            if (!SameSpeeds(p.Cpu, p.Gpu) && FanLink.Get(settings, acpi) == FanLinkState.Separate && settings.GetExtraBool(FanLink.KeyCurveLock, false))
                settings.SetExtra(FanLink.KeyCurveLock, false);
            string err;
            if (!settings.Save(out err))
            {
                message = "Fan curve \"" + p.Name + "\" applied, but saving the settings failed: " + err;
                return ReplyError;
            }
            message = "Fan curve \"" + p.Name + "\" in use (also after a restart).";
            return ReplyOk;
        }

        private static bool SameSpeeds(int[] a, int[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        // ---- client (the --fancurve command) ----

        /// <summary>
        /// Sends the request to a running M-Helper. False when none answers the pipe (reply/message then empty).
        /// </summary>
        internal static bool TrySendToRunning(string name, out string reply, out string message)
        {
            return TrySend(CmdFanCurve, name, out reply, out message);
        }

        /// <summary>Tells a running M-Helper which mode --mode set. False when it did not take it.</summary>
        internal static bool TryNoteMode(string mode)
        {
            string reply, message;
            return TrySend(CmdModeSet, mode, out reply, out message) && reply == ReplyOk;
        }

        /// <summary>Tells a running M-Helper what --rgb just applied so tray state and sleep/wake stay in sync.</summary>
        internal static bool TryNoteRgb(KeyboardRgbMode mode, int colorRgb, int brightnessPct, int speedPct)
        {
            string arg = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0};{1:X6};{2};{3}",
                mode, colorRgb & 0xFFFFFF, Math.Max(0, Math.Min(100, brightnessPct)), Math.Max(0, Math.Min(100, speedPct)));
            string reply, message;
            return TrySend(CmdRgbSet, arg, out reply, out message) && reply == ReplyOk;
        }

        /// <summary>Tells a running M-Helper what --lightbar just applied so tray state and sleep/wake stay in sync.</summary>
        internal static bool TryNoteLightbar(bool on, LightbarPattern pattern, int colorRgb, int color2Rgb, int brightnessPct)
        {
            string arg = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0};{1};{2:X6};{3:X6};{4}",
                on ? "1" : "0", pattern, colorRgb & 0xFFFFFF, color2Rgb & 0xFFFFFF, Math.Max(0, Math.Min(100, brightnessPct)));
            string reply, message;
            return TrySend(CmdLightbarSet, arg, out reply, out message) && reply == ReplyOk;
        }

        private static bool TrySend(string command, string argument, out string reply, out string message)
        {
            reply = null;
            message = null;
            try
            {
                using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous,
                    TokenImpersonationLevel.Identification))
                {
                    pipe.Connect(1500);
                    // Only an elevated M-Helper may answer: a program without admin rights that took the pipe name
                    // first must not get the request or fake a reply.
                    if (!ServerIsAdmin(pipe))
                    {
                        reply = ReplyError;
                        message = "A program without administrator rights answers on M-Helper's command pipe. Restart M-Helper and try again.";
                        return true;
                    }
                    WriteLine(pipe, command + "\t" + argument);
                    string line = ReadLine(pipe, 20000);
                    if (line == null)
                    {
                        reply = ReplyError;
                        message = "M-Helper is running but did not answer.";
                        return true;
                    }
                    int tab = line.IndexOf('\t');
                    reply = tab > 0 ? line.Substring(0, tab) : line;
                    message = tab > 0 ? line.Substring(tab + 1) : "";
                    return true;
                }
            }
            catch (TimeoutException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException)
            {
                reply = ReplyError;
                message = "Could not reach the running M-Helper (run this command as administrator).";
                return true;
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returned);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        /// <summary>True when the process serving the pipe runs with the Administrators group enabled (elevated, or SYSTEM).</summary>
        private static bool ServerIsAdmin(NamedPipeClientStream pipe)
        {
            uint pid;
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out pid)) return false;
            IntPtr proc = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
            if (proc == IntPtr.Zero) return false;
            try
            {
                IntPtr token;
                if (!OpenProcessToken(proc, 0x0008 /* TOKEN_QUERY */, out token)) return false;
                try { return TokenHasEnabledGroup(token, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)); }
                finally { CloseHandle(token); }
            }
            finally { CloseHandle(proc); }
        }

        /// <summary>
        /// Whether the token lists the group as enabled. A filtered (not elevated) admin token lists Administrators
        /// as deny-only, so only an elevated or SYSTEM process passes for Administrators.
        /// </summary>
        internal static bool TokenHasEnabledGroup(IntPtr token, SecurityIdentifier group)
        {
            int need;
            GetTokenInformation(token, 2 /* TokenGroups */, IntPtr.Zero, 0, out need);
            if (need <= 0 || need > 1 << 20) return false;
            IntPtr buf = Marshal.AllocHGlobal(need);
            try
            {
                if (!GetTokenInformation(token, 2, buf, need, out need)) return false;
                int count = Marshal.ReadInt32(buf);
                int entry = IntPtr.Size * 2;   // SID_AND_ATTRIBUTES: PSID + DWORD, padded to pointer size
                for (int i = 0; i < count; i++)
                {
                    IntPtr at = buf + IntPtr.Size + i * entry;   // GroupCount is padded to pointer size too
                    var sid = new SecurityIdentifier(Marshal.ReadIntPtr(at));
                    if (!sid.Equals(group)) continue;
                    int attr = Marshal.ReadInt32(at + IntPtr.Size);
                    return (attr & 0x4 /* SE_GROUP_ENABLED */) != 0 && (attr & 0x10 /* SE_GROUP_USE_FOR_DENY_ONLY */) == 0;
                }
                return false;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        // ---- server (inside the running app) ----

        internal sealed class Server : IDisposable
        {
            private readonly Func<string, string> _applyFanCurve;   // called on the pipe thread; returns "CODE\tmessage"
            private readonly Func<string, string> _noteMode;        // same
            private readonly Func<string, string> _noteRgb;         // optional
            private readonly Func<string, string> _noteLightbar;    // optional
            private volatile bool _stop;
            private volatile NamedPipeServerStream _current;

            internal Server(Func<string, string> applyFanCurve, Func<string, string> noteMode,
                Func<string, string> noteRgb = null, Func<string, string> noteLightbar = null)
            {
                _noteMode = noteMode;
                _noteRgb = noteRgb;
                _noteLightbar = noteLightbar;
                _applyFanCurve = applyFanCurve;
                var t = new Thread(Loop) { IsBackground = true, Name = "M-Helper command pipe" };
                t.Start();
            }

            private static PipeSecurity Security()
            {
                var sec = new PipeSecurity();
                sec.SetAccessRuleProtection(true, false);
                sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                    PipeAccessRights.FullControl, AccessControlType.Allow));
                sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                    PipeAccessRights.FullControl, AccessControlType.Allow));
                return sec;
            }

            private void Loop()
            {
                int failures = 0;
                while (!_stop)
                {
                    NamedPipeServerStream pipe = null;
                    try
                    {
                        pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                            PipeOptions.Asynchronous, MaxLineBytes, MaxLineBytes, Security());
                        _current = pipe;
                        if (_stop) break;
                        pipe.WaitForConnection();
                        failures = 0;
                        string request = ReadLine(pipe, 3000);
                        string reply = Handle(request);
                        WriteLine(pipe, reply);
                        DrainBriefly(pipe);
                    }
                    catch
                    {
                        if (_stop) break;
                        // Name taken (another program got it first, or a client still holds the last instance) or pipes
                        // unavailable: keep trying, slower after a few failures, so the channel comes back once it is free.
                        Thread.Sleep(++failures > 5 ? 30000 : 1000);
                    }
                    finally
                    {
                        _current = null;
                        if (pipe != null) { try { pipe.Dispose(); } catch { } }
                    }
                }
            }

            /// <summary>
            /// Lets the client read the reply before the pipe closes, for up to 2 s: WaitForPipeDrain has no time limit,
            /// and a client that never reads would hold the command thread.
            /// </summary>
            private static void DrainBriefly(NamedPipeServerStream pipe)
            {
                var t = new Thread(() => { try { pipe.WaitForPipeDrain(); } catch { } }) { IsBackground = true, Name = "M-Helper pipe drain" };
                t.Start();
                t.Join(2000);
            }

            private static string Dispatch(Func<string, string> handler, string arg)
            {
                if (handler == null) return ReplyError + "\tUnsupported.";
                try { return handler(arg); }
                catch (Exception ex) { return ReplyError + "\t" + ex.Message; }
            }

            private string Handle(string request)
            {
                if (request == null) return ReplyError + "\tBad request.";
                int tab = request.IndexOf('\t');
                string command = tab > 0 ? request.Substring(0, tab) : "";
                string arg = tab > 0 ? request.Substring(tab + 1) : "";
                if (command == CmdModeSet) return Dispatch(_noteMode, arg);
                if (command == CmdRgbSet) return Dispatch(_noteRgb, arg);
                if (command == CmdLightbarSet) return Dispatch(_noteLightbar, arg);
                if (command != CmdFanCurve) return ReplyError + "\tUnknown command.";
                string name = AppSettings.CleanFanPresetName(arg);
                if (name.Length == 0) return ReplyError + "\tNo curve name.";
                return Dispatch(_applyFanCurve, name);
            }

            public void Dispose()
            {
                _stop = true;
                NamedPipeServerStream p = _current;
                if (p != null) { try { p.Dispose(); } catch { } }
            }
        }

        // ---- one UTF-8 line each way, with a time limit so a silent peer cannot hold the pipe ----

        private static void WriteLine(Stream s, string text)
        {
            byte[] b = Encoding.UTF8.GetBytes((text ?? "").Replace("\r", " ").Replace("\n", " ") + "\n");
            if (b.Length > MaxLineBytes)
            {
                Array.Resize(ref b, MaxLineBytes);
                b[MaxLineBytes - 1] = (byte)'\n';
            }
            s.Write(b, 0, b.Length);
            s.Flush();
        }

        private static string ReadLine(Stream s, int timeoutMs)
        {
            var buf = new byte[MaxLineBytes];
            int n = 0;
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (n < buf.Length)
            {
                int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0) return null;
                IAsyncResult ar = s.BeginRead(buf, n, buf.Length - n, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(left)) return null;   // the caller disposes the pipe, which ends the read
                int got = s.EndRead(ar);
                if (got <= 0) return null;
                n += got;
                int nl = Array.IndexOf(buf, (byte)'\n', 0, n);
                if (nl >= 0) return Encoding.UTF8.GetString(buf, 0, nl).TrimEnd('\r');
            }
            return null;
        }
    }
}
