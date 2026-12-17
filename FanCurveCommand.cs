using System;
using System.IO;
using System.IO.Pipes;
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
    /// The request only names a curve the user already saved; nothing else can be sent.
    /// </summary>
    internal static class FanCurveCommand
    {
        private const string PipeName = "MHelper.Command.v1";
        private const int MaxLineBytes = 512;
        private const string CmdFanCurve = "fancurve";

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
            string err;
            if (!settings.Save(out err))
            {
                message = "Fan curve \"" + p.Name + "\" applied, but saving the settings failed: " + err;
                return ReplyError;
            }
            message = "Fan curve \"" + p.Name + "\" in use (also after a restart).";
            return ReplyOk;
        }

        // ---- client (the --fancurve command) ----

        /// <summary>
        /// Sends the request to a running M-Helper. False when none answers the pipe (reply/message then empty).
        /// </summary>
        internal static bool TrySendToRunning(string name, out string reply, out string message)
        {
            reply = null;
            message = null;
            try
            {
                using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous,
                    TokenImpersonationLevel.Identification))
                {
                    pipe.Connect(1500);
                    WriteLine(pipe, CmdFanCurve + "\t" + name);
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

        // ---- server (inside the running app) ----

        internal sealed class Server : IDisposable
        {
            private readonly Func<string, string> _applyFanCurve;   // called on the pipe thread; returns "CODE\tmessage"
            private volatile bool _stop;
            private volatile NamedPipeServerStream _current;

            internal Server(Func<string, string> applyFanCurve)
            {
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
                        try { pipe.WaitForPipeDrain(); } catch { }
                    }
                    catch
                    {
                        if (_stop) break;
                        if (++failures > 5) break;   // name taken or pipes unavailable: no command channel this run
                        Thread.Sleep(1000);
                    }
                    finally
                    {
                        _current = null;
                        if (pipe != null) { try { pipe.Dispose(); } catch { } }
                    }
                }
            }

            private string Handle(string request)
            {
                if (request == null) return ReplyError + "\tBad request.";
                int tab = request.IndexOf('\t');
                if (tab <= 0 || !string.Equals(request.Substring(0, tab), CmdFanCurve, StringComparison.Ordinal))
                    return ReplyError + "\tUnknown command.";
                string name = AppSettings.CleanFanPresetName(request.Substring(tab + 1));
                if (name.Length == 0) return ReplyError + "\tNo curve name.";
                try { return _applyFanCurve(name); }
                catch (Exception ex) { return ReplyError + "\t" + ex.Message; }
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
