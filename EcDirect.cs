using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace MHelper.Hardware
{
    /// <summary>
    /// Direct EC RAM access over the standard ACPI EC ports (0x66 command / status, 0x62 data) through the PawnIO driver
    /// and its official LpcACPIEC module (embedded, SHA-256 pinned). Used only on the older WMI data-block channel, and
    /// only for the few bytes no ACPI / WMI method reaches there (WmiV1Profile.MapDirect). Every write is read back.
    /// Not thread-safe: MsiAcpi serializes every call under its EC gate; this also takes Global\Access_EC, the mutex
    /// other hardware tools (LibreHardwareMonitor, FanControl, HWiNFO) hold around EC port access.
    /// </summary>
    internal sealed class EcDirect : IDisposable
    {
        private const string ModuleResource = "MHelper.LpcACPIEC.bin";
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
        private const long CmdWriteEc = 0x81;
        private const int StatusObf = 0x01;
        private const int StatusIbf = 0x02;
        private const int WaitMs = 100;
        private const int Attempts = 5;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(IntPtr h, uint code, byte[] inBuf, uint inSize, byte[] outBuf, uint outSize, out uint returned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr h);

        private IntPtr _dev = IntPtr.Zero;
        private Mutex _accessEc;

        /// <summary>Why it couldn't open (for the report), null when open.</summary>
        public string Problem { get; private set; }
        public bool IsOpen { get { return _dev != IntPtr.Zero; } }

        // Diagnostics for the report: why reads fail on a given laptop.
        private int _reads, _readFails, _lockTimeouts, _obfBusy, _obfDrained, _ibfTimeouts, _noReply, _sciPending, _lastStatus = -1;
        // 1.0.25.5 diagnostics: no reply right after our previous read (< 5 ms) vs after a pause; the status byte when a
        // reply never came; how long good replies took; a short probe at open (back-to-back vs spaced reads).
        private int _noReplyQuick, _replies;
        private long _replyMaxTicks, _replyTotalTicks;
        private readonly System.Collections.Generic.SortedDictionary<int, int> _noReplyStatus = new System.Collections.Generic.SortedDictionary<int, int>();
        private readonly Stopwatch _sinceLastRead = new Stopwatch();
        public string ProbeResult { get; set; }
        private const int StatusBurst = 0x10;
        private const int StatusSciEvt = 0x20;

        public string Stats
        {
            get
            {
                return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "reads {0} ({1} failed), EC lock busy {2}, event pending {8}, output byte waiting {3} (cleared {4}), input busy {5}, no reply {6}{7}",
                    _reads, _readFails, _lockTimeouts, _obfBusy, _obfDrained, _ibfTimeouts, _noReply,
                    _lastStatus >= 0 ? ", last status 0x" + _lastStatus.ToString("X2") : "", _sciPending)
                    + Diagnostics;
            }
        }

        private string Diagnostics
        {
            get
            {
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                var sb = new StringBuilder();
                sb.AppendFormat(ci, "; no reply right after a read {0}", _noReplyQuick);
                if (_noReplyStatus.Count > 0)
                {
                    sb.Append(", status at no reply");
                    foreach (var kv in _noReplyStatus) sb.AppendFormat(ci, " 0x{0:X2} x{1}", kv.Key, kv.Value);
                }
                if (_replies > 0)
                    sb.AppendFormat(ci, ", replies {0} (avg {1} us, max {2} us)", _replies,
                        _replyTotalTicks * 1000000L / Stopwatch.Frequency / _replies, _replyMaxTicks * 1000000L / Stopwatch.Frequency);
                if (!string.IsNullOrEmpty(ProbeResult)) sb.Append("; probe ").Append(ProbeResult);
                return sb.ToString();
            }
        }

        /// <summary>Test seam (set by reflection from a harness only): EC address -> value (-1 = failed); write ok.</summary>
        internal static Func<int, int> SimRead = null;
        internal static Func<int, int, bool> SimWrite = null;
        private bool _simulated;

        /// <summary>Opens PawnIO + LpcACPIEC. Null + problem text when PawnIO is missing or refuses the module.</summary>
        public static EcDirect TryOpen(out string problem)
        {
            if (SimRead != null && SimWrite != null) { problem = null; return new EcDirect { _simulated = true, _dev = new IntPtr(1) }; }
            byte[] module = LoadModule(out problem);
            if (module == null) return null;

            IntPtr h = CreateFile(DevicePathNew, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h == IntPtr.Zero || h.ToInt64() == -1) h = CreateFile(DevicePathOld, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h == IntPtr.Zero || h.ToInt64() == -1)
            {
                problem = "PawnIO is not installed or not running";
                return null;
            }
            uint ret;
            if (!DeviceIoControl(h, IoctlLoadBinary, module, (uint)module.Length, null, 0, out ret, IntPtr.Zero))
            {
                problem = "PawnIO refused LpcACPIEC (Win32 error " + Marshal.GetLastWin32Error() + ")";
                CloseHandle(h);
                return null;
            }
            var ec = new EcDirect { _dev = h };
            try { ec._accessEc = new Mutex(false, @"Global\Access_EC"); } catch { ec._accessEc = null; }
            problem = null;
            return ec;
        }

        private static byte[] LoadModule(out string problem)
        {
            problem = null;
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(ModuleResource))
                {
                    if (s == null) { problem = "LpcACPIEC.bin is missing from this build"; return null; }
                    var buf = new byte[s.Length];
                    int off = 0;
                    while (off < buf.Length) { int n = s.Read(buf, off, buf.Length - off); if (n <= 0) break; off += n; }
                    string sha;
                    using (var h = SHA256.Create()) sha = BitConverter.ToString(h.ComputeHash(buf)).Replace("-", "");
                    if (buf.Length != ModuleSize || !string.Equals(sha, ModuleSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        problem = "LpcACPIEC.bin does not match the pinned SHA-256";
                        return null;
                    }
                    return buf;
                }
            }
            catch (Exception ex) { problem = "LpcACPIEC.bin could not be read: " + ex.Message; return null; }
        }

        public byte? Read(byte address)
        {
            if (_simulated) { int v = SimRead(address); return v < 0 ? (byte?)null : (byte)v; }
            if (!IsOpen) return null;
            return WithAccessEc(delegate
            {
                // Single reads again (1.0.25.3/.4 asked for two back-to-back reads that agree and never opened on the
                // Alpha 15). ReadOnce still steps aside for Windows' events and bytes; bit writes use MsiAcpi's
                // stable read (three agreeing reads ~15 ms apart + open-time baseline), so a stray byte is never written back.
                _reads++;
                for (int i = 0; i < Attempts; i++)
                {
                    int? v = ReadOnce(address);
                    if (v.HasValue) return (byte?)(byte)v.Value;
                    Thread.Sleep(5);
                }
                _readFails++;
                return (byte?)null;
            }, null);
        }

        /// <summary>Writes one byte and reads it back; retries a failed handshake or a read-back mismatch.</summary>
        public bool Write(byte address, byte value)
        {
            if (_simulated) return SimWrite(address, value) && SimRead(address) == value;
            if (!IsOpen) return false;
            return WithAccessEc(delegate
            {
                for (int i = 0; i < Attempts; i++)
                {
                    if (WriteOnce(address, value))
                    {
                        Thread.Sleep(2);
                        int? back = ReadOnce(address);
                        if (back.HasValue && back.Value == value) return true;
                    }
                    Thread.Sleep(10);
                }
                return false;
            }, false);
        }

        private T WithAccessEc<T>(Func<T> action, T fail)
        {
            bool held = false;
            try
            {
                if (_accessEc != null)
                {
                    try { held = _accessEc.WaitOne(1000); }
                    catch (AbandonedMutexException) { held = true; }
                    if (!held) { _lockTimeouts++; return fail; }
                }
                return action();
            }
            catch { return fail; }
            finally
            {
                if (held) { try { _accessEc.ReleaseMutex(); } catch { } }
            }
        }

        private int? ReadOnce(byte addr)
        {
            // The EC has an event for Windows: let Windows ask for it first (it sends its own command next).
            if (!WaitStatus(StatusSciEvt, false)) { _sciPending++; return null; }
            // A byte still waiting in the output buffer belongs to someone else (Windows' EC driver, e.g. an event
            // number it asked for): let it collect it. Taking it would hand Windows our data byte as an event number.
            if (!WaitStatus(StatusObf, false))
            {
                _obfBusy++;
                if (!ClearOrphanByte()) return null;
            }
            if (!WaitStatus(StatusIbf, false)) { _ibfTimeouts++; return null; }
            if (!PortOut(PortCmd, CmdReadEc)) return null;
            if (!WaitStatus(StatusIbf, false)) { _ibfTimeouts++; return null; }
            if (!PortOut(PortData, addr)) return null;
            if (!WaitStatus(StatusIbf, false)) { _ibfTimeouts++; return null; }
            bool quick = _sinceLastRead.IsRunning && _sinceLastRead.ElapsedMilliseconds < 5;
            long t0 = Stopwatch.GetTimestamp();
            if (!WaitStatus(StatusObf, true))
            {
                _noReply++;
                if (quick) _noReplyQuick++;
                int? st = PortIn(PortCmd);
                int key = st.HasValue ? st.Value : -1;
                int n;
                _noReplyStatus.TryGetValue(key, out n);
                _noReplyStatus[key] = n + 1;
                _sinceLastRead.Restart();
                return null;
            }
            long took = Stopwatch.GetTimestamp() - t0;
            _replies++;
            _replyTotalTicks += took;
            if (took > _replyMaxTicks) _replyMaxTicks = took;
            int? data = PortIn(PortData);
            _sinceLastRead.Restart();
            return data;
        }

        /// <summary>
        /// Diagnostic only (read-only): one byte read 12 times back-to-back, then 12 times 25 ms apart.
        /// Result like "A0=31: back-to-back 5/12, spaced 11/12, values 31 x16" for the report.
        /// </summary>
        public string Probe(byte address)
        {
            if (_simulated || !IsOpen) return null;
            return WithAccessEc(delegate
            {
                var values = new System.Collections.Generic.SortedDictionary<int, int>();
                int quickOk = 0, spacedOk = 0;
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int i = 0; i < 12; i++)
                    {
                        if (pass == 1) Thread.Sleep(25);
                        int? v = ReadOnce(address);
                        if (!v.HasValue) continue;
                        if (pass == 0) quickOk++; else spacedOk++;
                        int n;
                        values.TryGetValue(v.Value, out n);
                        values[v.Value] = n + 1;
                    }
                }
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                var sb = new StringBuilder();
                sb.AppendFormat(ci, "{0:X2}: back-to-back {1}/12, spaced {2}/12", address, quickOk, spacedOk);
                if (values.Count > 0)
                {
                    sb.Append(", values");
                    foreach (var kv in values) sb.AppendFormat(ci, " {0:X2} x{1}", kv.Key, kv.Value);
                }
                return sb.ToString();
            }, "EC lock busy");
        }

        /// <summary>
        /// The output byte has waited the whole WaitMs and nobody took it. Windows collects its bytes within microseconds,
        /// so with no event pending (SCI_EVT clear) and no burst mode it is a leftover: read it away once.
        /// </summary>
        private bool ClearOrphanByte()
        {
            int? st = PortIn(PortCmd);
            if (!st.HasValue) return false;
            _lastStatus = st.Value;
            if ((st.Value & StatusObf) == 0) return true;
            if ((st.Value & (StatusSciEvt | StatusBurst)) != 0) return false;
            PortIn(PortData);
            _obfDrained++;
            return WaitStatus(StatusObf, false);
        }

        private bool WriteOnce(byte addr, byte value)
        {
            // Don't start while a byte is still waiting for whoever read last (Windows' own EC driver): let it finish.
            if (!WaitStatus(StatusSciEvt, false)) { _sciPending++; return false; }
            if (!WaitStatus(StatusObf, false)) return false;
            if (!WaitStatus(StatusIbf, false)) return false;
            if (!PortOut(PortCmd, CmdWriteEc)) return false;
            if (!WaitStatus(StatusIbf, false)) return false;
            if (!PortOut(PortData, addr)) return false;
            if (!WaitStatus(StatusIbf, false)) return false;
            if (!PortOut(PortData, value)) return false;
            return WaitStatus(StatusIbf, false);
        }

        private bool WaitStatus(int bit, bool set)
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

        private int? PortIn(long port)
        {
            var outArgs = new long[1];
            if (!Execute("ioctl_pio_read", new long[] { port }, outArgs)) return null;
            return (int)(outArgs[0] & 0xFF);
        }

        private bool PortOut(long port, long value)
        {
            return Execute("ioctl_pio_write", new long[] { port, value & 0xFF }, new long[0]);
        }

        private bool Execute(string fn, long[] inArgs, long[] outArgs)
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

        public void Dispose()
        {
            if (_simulated) { _dev = IntPtr.Zero; return; }
            if (_dev != IntPtr.Zero) { CloseHandle(_dev); _dev = IntPtr.Zero; }
            if (_accessEc != null) { _accessEc.Dispose(); _accessEc = null; }
        }
    }
}
