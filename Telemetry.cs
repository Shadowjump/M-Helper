using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace MHelper
{
    // Data sources for the in-game overlay. Everything here is started only while the overlay is visible.
    // GPU rule: NVML is touched ONLY while a game is detected AND the dGPU PnP power state says D0 (never wakes a sleeping dGPU).

    internal sealed class OvlSnapshot
    {
        public double? CpuPercent;
        public int? GpuTempC;
        public double? GpuPowerW;
        public double? VramGB;
        public double? CpuPowerW;
        public double? Fps;
        public string Api = "";
        public int GamePid;
        public double? RamUsedGB, RamPercent;
        public bool GpuAsleep;   // NVIDIA dGPU present but sleeping (desktop overlay shows "asleep" instead of waking it)
    }

    // ---- Real-time ETW on Microsoft-Windows-DxgKrnl, Present_Info (id 184): presents per process ----
    internal sealed class OvlEtwFps
    {
        private const string SessionName = "MHelperFpsSession";
        private static readonly Guid DxgKrnl = new Guid("802EC45A-1E99-4B83-9920-87C98277BA9D");
        private const int TotalSize = 120 + 1024 + 1024, NameOff = 120;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint StartTraceW(out ulong handle, string name, IntPtr props);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ControlTraceW(ulong handle, string name, IntPtr props, uint code);
        [DllImport("advapi32.dll")]
        private static extern uint EnableTraceEx2(ulong handle, ref Guid provider, uint ctrl, byte level, ulong matchAny, ulong matchAll, uint timeout, IntPtr enableParams);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern ulong OpenTraceW(IntPtr logfile);
        [DllImport("advapi32.dll")]
        private static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
        [DllImport("advapi32.dll")]
        private static extern uint CloseTrace(ulong handle);

        private delegate void EventRecordCallback(IntPtr rec);
        private static EventRecordCallback _cb;   // kept alive for the native side

        /// <summary>One ETW session for the whole app (overlay + game mode). Use Acquire / Drain(id) / Release(id).</summary>
        public static readonly OvlEtwFps Shared = new OvlEtwFps();

        private readonly object _lk = new object();
        private readonly Dictionary<int, Dictionary<uint, int>> _consumers = new Dictionary<int, Dictionary<uint, int>>();
        private int _nextId;
        private readonly object _refLk = new object();

        /// <summary>Registers a consumer (starts the session if needed). Returns its id, or 0 when ETW can't start.</summary>
        public int Acquire()
        {
            lock (_refLk)
            {
                int id;
                lock (_lk) { id = ++_nextId; _consumers[id] = new Dictionary<uint, int>(); }
                if (!_running && !Start()) { lock (_lk) _consumers.Remove(id); return 0; }
                return id;
            }
        }

        /// <summary>Unregisters a consumer; the session stops when nobody uses it.</summary>
        public void Release(int id)
        {
            if (id == 0) return;
            lock (_refLk)
            {
                int left;
                lock (_lk) { _consumers.Remove(id); left = _consumers.Count; }
                if (left == 0) Stop();
            }
        }
        private ulong _session;
        private ulong _trace;
        private Thread _thread;
        private IntPtr _logfile, _nameW, _filterEv, _filterDesc, _filterParams;
        private bool _running;
        private EventHandler _exitHandler;

        public string Error = "";
        public bool IsRunning { get { return _running; } }

        private static IntPtr MakeProps()
        {
            IntPtr p = Marshal.AllocHGlobal(TotalSize);
            for (int i = 0; i < TotalSize; i += 8) Marshal.WriteInt64(p, i, 0);
            Marshal.WriteInt32(p, 0, TotalSize);              // WNODE_HEADER.BufferSize
            Marshal.WriteInt32(p, 44, 0x00020000);            // WNODE_FLAG_TRACED_GUID
            Marshal.WriteInt32(p, 40, 1);                     // ClientContext = QPC
            Marshal.WriteInt32(p, 64, 0x100 | 0x10000000 | 0x10);   // REAL_TIME | NO_PER_PROCESSOR_BUFFERING | USE_MS_FLUSH_TIMER
            Marshal.WriteInt32(p, 68, 200);                   // FlushTimer: 200 ms batches instead of the ~1 s default
            Marshal.WriteInt32(p, 116, NameOff);              // LoggerNameOffset
            return p;
        }

        private static uint StopByName()
        {
            IntPtr p = MakeProps();
            try { return ControlTraceW(0, SessionName, p, 1); }
            finally { Marshal.FreeHGlobal(p); }
        }

        private void OnEvent(IntPtr r)
        {
            try
            {
                if ((ushort)Marshal.ReadInt16(r, 40) != 184) return;
                uint pid = (uint)Marshal.ReadInt32(r, 12);
                lock (_lk)
                {
                    foreach (Dictionary<uint, int> d in _consumers.Values)
                    {
                        int c;
                        d.TryGetValue(pid, out c);
                        d[pid] = c + 1;
                    }
                }
            }
            catch { }
        }

        public bool Start()
        {
            if (_running) return true;
            Error = "";
            try
            {
                StopByName();   // stale session of a crashed run
                IntPtr props = MakeProps();
                uint rc;
                try
                {
                    rc = StartTraceW(out _session, SessionName, props);
                    if (rc == 183) { StopByName(); rc = StartTraceW(out _session, SessionName, props); }
                    if (rc == 87)   // ms flush timer rejected: fall back to the default flush
                    {
                        Marshal.WriteInt32(props, 64, 0x100 | 0x10000000);
                        Marshal.WriteInt32(props, 68, 0);
                        rc = StartTraceW(out _session, SessionName, props);
                    }
                }
                finally { Marshal.FreeHGlobal(props); }
                if (rc != 0) { Error = rc == 5 ? L.F("ETW session failed ({0}): run as administrator", rc) : L.F("ETW session failed ({0})", rc); return false; }

                // event-id filter: only id 184
                _filterEv = Marshal.AllocHGlobal(6);
                Marshal.WriteByte(_filterEv, 0, 1);
                Marshal.WriteByte(_filterEv, 1, 0);
                Marshal.WriteInt16(_filterEv, 2, 1);
                Marshal.WriteInt16(_filterEv, 4, 184);
                _filterDesc = Marshal.AllocHGlobal(16);
                Marshal.WriteInt64(_filterDesc, 0, _filterEv.ToInt64());
                Marshal.WriteInt32(_filterDesc, 8, 6);
                Marshal.WriteInt32(_filterDesc, 12, unchecked((int)0x80000200));
                _filterParams = Marshal.AllocHGlobal(48);
                for (int i = 0; i < 48; i += 8) Marshal.WriteInt64(_filterParams, i, 0);
                Marshal.WriteInt32(_filterParams, 0, 2);
                Marshal.WriteInt64(_filterParams, 32, _filterDesc.ToInt64());
                Marshal.WriteInt32(_filterParams, 40, 1);

                Guid g = DxgKrnl;
                rc = EnableTraceEx2(_session, ref g, 1, 4, 0x8000000UL, 0, 0, _filterParams);
                if (rc != 0) { Error = L.F("ETW enable failed ({0})", rc); Cleanup(false); return false; }

                _cb = new EventRecordCallback(OnEvent);
                _logfile = Marshal.AllocHGlobal(448);   // EVENT_TRACE_LOGFILEW x64
                for (int i = 0; i < 448; i += 8) Marshal.WriteInt64(_logfile, i, 0);
                _nameW = Marshal.StringToHGlobalUni(SessionName);
                Marshal.WriteIntPtr(_logfile, 8, _nameW);
                Marshal.WriteInt32(_logfile, 28, 0x100 | 0x10000000);
                Marshal.WriteIntPtr(_logfile, 424, Marshal.GetFunctionPointerForDelegate(_cb));
                _trace = OpenTraceW(_logfile);
                if (_trace == ulong.MaxValue) { Error = L.T("ETW open failed"); Cleanup(false); return false; }

                ulong th = _trace;
                _thread = new Thread(delegate () { try { ProcessTrace(new ulong[] { th }, 1, IntPtr.Zero, IntPtr.Zero); } catch { } });
                _thread.IsBackground = true;
                _thread.Name = "MHelper-OverlayEtw";
                _thread.Start();

                _exitHandler = delegate { Stop(); };
                AppDomain.CurrentDomain.ProcessExit += _exitHandler;
                lock (_lk) { foreach (Dictionary<uint, int> d in _consumers.Values) d.Clear(); }
                _running = true;
                return true;
            }
            catch (Exception ex)
            {
                Error = L.F("ETW: {0}", ex.Message);
                try { Cleanup(false); } catch { }
                return false;
            }
        }

        /// <summary>Presents per pid since this consumer's last Drain.</summary>
        public Dictionary<uint, int> Drain(int id)
        {
            // Someone stopped our session from outside (e.g. a second copy of the app): start it again.
            Thread t = _thread;
            if (_running && t != null && !t.IsAlive)
            {
                lock (_refLk)
                {
                    t = _thread;
                    if (_running && t != null && !t.IsAlive) { Cleanup(false); Start(); }
                }
            }
            lock (_lk)
            {
                Dictionary<uint, int> d;
                if (!_consumers.TryGetValue(id, out d)) return new Dictionary<uint, int>();
                _consumers[id] = new Dictionary<uint, int>();
                return d;
            }
        }

        public void Stop()
        {
            if (!_running && _trace == 0 && _session == 0) return;
            Cleanup(true);
        }

        private void Cleanup(bool joinThread)
        {
            _running = false;
            if (_exitHandler != null)
            {
                try { AppDomain.CurrentDomain.ProcessExit -= _exitHandler; } catch { }
                _exitHandler = null;
            }
            try { StopByName(); } catch { }   // makes ProcessTrace return
            bool stopped = true;
            if (_thread != null)
            {
                if (joinThread && !_thread.Join(3000))
                {
                    // Still inside ProcessTrace: closing the trace handle also makes it return.
                    if (_trace != 0 && _trace != ulong.MaxValue) { try { CloseTrace(_trace); } catch { } _trace = 0; }
                    stopped = _thread.Join(2000);
                }
                _thread = null;
            }
            if (_trace != 0 && _trace != ulong.MaxValue) { try { CloseTrace(_trace); } catch { } }
            _trace = 0;
            _session = 0;
            // A thread that never left ProcessTrace may still read these: leak them rather than free memory in use.
            if (stopped) { Free(ref _logfile); Free(ref _nameW); Free(ref _filterEv); Free(ref _filterDesc); Free(ref _filterParams); }
            else { _logfile = _nameW = _filterEv = _filterDesc = _filterParams = IntPtr.Zero; }
        }

        private static void Free(ref IntPtr p)
        {
            if (p != IntPtr.Zero) { Marshal.FreeHGlobal(p); p = IntPtr.Zero; }
        }
    }

    // ---- Total CPU usage: PDH "% Processor Time" (busy time, like RivaTuner / Afterburner), GetSystemTimes fallback ----
    // Not "% Processor Utility": that one is scaled by clock / base clock, so a boosting CPU reads ~2x its busy time
    // (A18 9955HX in a game 12-16: Utility 85-97 % while the cores were ~40 % busy, Performance counter 213 %).
    internal sealed class OvlCpuMeter
    {
        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQueryW(string src, IntPtr ud, out IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounterW(IntPtr q, string path, IntPtr ud, out IntPtr c);
        [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr q);
        [StructLayout(LayoutKind.Sequential)] private struct FMT { public uint status; public double v; }
        [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterValue(IntPtr c, uint fmt, out uint type, out FMT val);

        private IntPtr _q, _c, _pw;
        private bool _pwOk;

        /// <summary>CPU package power from Windows' built-in energy meter (RAPL, works on AMD and Intel), or null.</summary>
        public double? PowerW;
        private bool _pdhOk;
        private long _i0, _k0, _u0;

        public OvlCpuMeter()
        {
            try
            {
                if (PdhOpenQueryW(null, IntPtr.Zero, out _q) == 0)
                {
                    if (PdhAddEnglishCounterW(_q, @"\Processor Information(_Total)\% Processor Time", IntPtr.Zero, out _c) == 0)
                    {
                        _pdhOk = true;
                        _pwOk = PdhAddEnglishCounterW(_q, @"\Energy Meter(RAPL_Package0_PKG)\Power", IntPtr.Zero, out _pw) == 0;
                        PdhCollectQueryData(_q);
                    }
                    else { PdhCloseQuery(_q); _q = IntPtr.Zero; }
                }
            }
            catch { _pdhOk = false; }
            GetSystemTimes(out _i0, out _k0, out _u0);
        }

        public double? Read()
        {
            double? v = null;
            if (_pdhOk)
            {
                try
                {
                    PdhCollectQueryData(_q);
                    uint ty; FMT f;
                    uint rc = PdhGetFormattedCounterValue(_c, 0x200, out ty, out f);
                    if (rc == 0 && (f.status == 0 || f.status == 1) && !double.IsNaN(f.v)) v = f.v;
                    PowerW = null;
                    if (_pwOk && PdhGetFormattedCounterValue(_pw, 0x200, out ty, out f) == 0 && (f.status == 0 || f.status == 1) && f.v > 0 && f.v < 1000000)
                        PowerW = f.v / 1000.0;   // milliwatts
                }
                catch { }
            }
            long i1, k1, u1;
            GetSystemTimes(out i1, out k1, out u1);
            if (v == null)
            {
                double tot = (k1 - _k0) + (u1 - _u0), idle = i1 - _i0;
                if (tot > 0) v = (tot - idle) * 100.0 / tot;
            }
            _i0 = i1; _k0 = k1; _u0 = u1;
            if (v == null) return null;
            return Math.Max(0.0, Math.Min(100.0, v.Value));
        }

        public void Close()
        {
            if (_q != IntPtr.Zero) { try { PdhCloseQuery(_q); } catch { } _q = IntPtr.Zero; }
            _pdhOk = false;
        }
    }

    // ---- NVIDIA dGPU: PnP power state (no wake) + NVML (only when D0) ----
    internal sealed class OvlGpuProbe
    {
        [StructLayout(LayoutKind.Sequential)] private struct DEVPROPKEY { public Guid fmtid; public uint pid; }
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_List_SizeW(out uint len, string filter, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_ListW(string filter, byte[] buf, uint len, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNodeW(out uint inst, string id, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_DevNode_PropertyW(uint inst, ref DEVPROPKEY k, out uint type, byte[] buf, ref uint size, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_DevNode_Registry_PropertyW(uint inst, uint prop, out uint type, byte[] buf, ref uint len, uint flags);
        [DllImport("cfgmgr32.dll")] private static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint inst, uint flags);
        private static readonly DEVPROPKEY PowerData = new DEVPROPKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 32 };

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryW(string path);
        [DllImport("nvml.dll")] private static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] private static extern int nvmlShutdown();
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr h);
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetTemperature(IntPtr h, int sensor, out uint t);
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetPowerUsage(IntPtr h, out uint mW);
        [StructLayout(LayoutKind.Sequential)] private struct NvMem { public ulong total, free, used; }
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetMemoryInfo(IntPtr h, out NvMem m);

        private uint _inst;
        private bool _haveInst;
        private bool _nvmlLoaded, _nvmlMissing;
        private bool _inited;
        private IntPtr _h;
        private DateTime _retryAt = DateTime.MinValue;

        public bool NvmlActive { get { return _inited; } }

        private int _locateAt;          // Environment.TickCount of the last failed Locate
        private bool _locateFailed;

        private bool Locate()
        {
            // No NVIDIA display device (Integrated mode, AMD / Intel only): look again every 20 s, not every tick.
            if (_locateFailed && unchecked((uint)(Environment.TickCount - _locateAt)) < 20000u) return false;
            bool ok = LocateNow();
            _locateFailed = !ok;
            if (!ok) _locateAt = Environment.TickCount;
            return ok;
        }

        private bool LocateNow()
        {
            const uint Flags = 0x1 | 0x100;   // CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT (no phantom devices)
            uint len;
            if (CM_Get_Device_ID_List_SizeW(out len, "PCI", Flags) != 0 || len < 2) return false;
            byte[] b = new byte[len * 2];
            if (CM_Get_Device_ID_ListW("PCI", b, len, Flags) != 0) return false;
            foreach (string s in Encoding.Unicode.GetString(b).Split('\0'))
            {
                if (s.IndexOf("VEN_10DE", StringComparison.OrdinalIgnoreCase) < 0) continue;
                uint inst;
                if (CM_Locate_DevNodeW(out inst, s, 0) != 0) continue;
                byte[] cb = new byte[128]; uint cl = 128, ct;
                if (CM_Get_DevNode_Registry_PropertyW(inst, 0x08 /*CM_DRP_CLASS*/, out ct, cb, ref cl, 0) != 0) continue;
                string cls = Encoding.Unicode.GetString(cb, 0, (int)Math.Min(cl, 128)).TrimEnd('\0');
                if (!string.Equals(cls, "Display", StringComparison.OrdinalIgnoreCase)) continue;
                uint st, pr;
                if (CM_Get_DevNode_Status(out st, out pr, inst, 0) != 0 || (st & 0x8) == 0) continue;   // not started
                _inst = inst; _haveInst = true;
                return true;
            }
            return false;
        }

        // DEVICE_POWER_STATE: 1 = D0 awake ... 4 = D3 asleep; -1 unknown; -2 no NVIDIA display device / not started
        public int PowerState()
        {
            try
            {
                if (!_haveInst && !Locate()) return -2;
                uint st, pr;
                if (CM_Get_DevNode_Status(out st, out pr, _inst, 0) != 0 || (st & 0x8) == 0) { _haveInst = false; return -2; }
                byte[] d = new byte[256]; uint sz = 256, ty;
                DEVPROPKEY k = PowerData;
                if (CM_Get_DevNode_PropertyW(_inst, ref k, out ty, d, ref sz, 0) != 0) { _haveInst = false; return -1; }
                if (sz < 8) return -1;
                return BitConverter.ToInt32(d, 4);
            }
            catch { return -1; }
        }

        // Call only when the dGPU is in D0. Returns false when NVML is unavailable.
        public bool Read(out int? tempC, out double? powerW, out double? vramGB)
        {
            tempC = null; powerW = null; vramGB = null;
            try
            {
                if (!EnsureInit()) return false;
                uint t, mw; NvMem m;
                if (nvmlDeviceGetTemperature(_h, 0, out t) == 0) tempC = (int)t;
                if (nvmlDeviceGetPowerUsage(_h, out mw) == 0) powerW = mw / 1000.0;
                if (nvmlDeviceGetMemoryInfo(_h, out m) == 0) vramGB = m.used / 1073741824.0;
                if (tempC == null && powerW == null && vramGB == null)
                {
                    // Every query failed (driver reset / update, GPU lost): open NVML again later, the handle is stale.
                    // Only called while the card is awake (D0), so closing here does not wake it.
                    Shutdown();
                    _retryAt = DateTime.UtcNow.AddSeconds(10);
                    return false;
                }
                return true;
            }
            catch { Shutdown(); _nvmlMissing = true; return false; }
        }

        private bool EnsureInit()
        {
            if (_inited) return true;
            if (_nvmlMissing || DateTime.UtcNow < _retryAt) return false;
            if (!_nvmlLoaded)
            {
                string p = Path.Combine(Environment.SystemDirectory, "nvml.dll");
                if (!File.Exists(p) || LoadLibraryW(p) == IntPtr.Zero) { _nvmlMissing = true; return false; }
                _nvmlLoaded = true;
            }
            if (nvmlInit_v2() != 0) { _retryAt = DateTime.UtcNow.AddSeconds(10); return false; }
            if (nvmlDeviceGetHandleByIndex_v2(0, out _h) != 0) { nvmlShutdown(); _retryAt = DateTime.UtcNow.AddSeconds(10); return false; }
            _inited = true;
            return true;
        }

        public void Shutdown()
        {
            if (!_inited) return;
            _inited = false;
            try { nvmlShutdown(); } catch { }
        }
    }

    // ---- Graphics API of a process from its loaded modules, cached per pid ----
    internal sealed class OvlApiDetector
    {
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("psapi.dll", SetLastError = true)] private static extern bool EnumProcessModulesEx(IntPtr h, IntPtr[] mods, int cb, out int needed, uint filter);
        [DllImport("psapi.dll", CharSet = CharSet.Unicode)] private static extern uint GetModuleBaseNameW(IntPtr h, IntPtr mod, StringBuilder sb, uint size);

        private sealed class Entry { public string Api; public DateTime Next; }
        private readonly Dictionary<uint, Entry> _cache = new Dictionary<uint, Entry>();
        private int _cacheAt;

        public string Get(uint pid)
        {
            // Windows reuses process ids: forget results after 30 s (same as GameWatcher).
            int nowTick = Environment.TickCount;
            if (_cache.Count == 0 || unchecked(nowTick - _cacheAt) > 30000) { _cache.Clear(); _cacheAt = nowTick; }
            Entry e;
            DateTime now = DateTime.UtcNow;
            if (_cache.TryGetValue(pid, out e) && (e.Api.Length > 0 || now < e.Next)) return e.Api;
            string api = Detect(pid);
            if (_cache.Count > 64) _cache.Clear();
            _cache[pid] = new Entry { Api = api, Next = now.AddSeconds(4) };   // empty result is retried (modules load late / access denied)
            return api;
        }

        private static string Detect(uint pid)
        {
            IntPtr h = IntPtr.Zero;
            try
            {
                h = OpenProcess(0x0410, false, pid);   // QUERY_INFORMATION | VM_READ
                if (h == IntPtr.Zero) return "";
                IntPtr[] mods = new IntPtr[1024];
                int needed;
                if (!EnumProcessModulesEx(h, mods, mods.Length * IntPtr.Size, out needed, 0x03)) return "";   // LIST_MODULES_ALL
                int n = Math.Min(mods.Length, needed / IntPtr.Size);
                bool d12 = false, vk = false, d11 = false, d9 = false, gl = false;
                StringBuilder sb = new StringBuilder(260);
                for (int i = 0; i < n; i++)
                {
                    sb.Length = 0;
                    if (GetModuleBaseNameW(h, mods[i], sb, 260) == 0) continue;
                    string nm = sb.ToString().ToLowerInvariant();
                    if (nm == "d3d12.dll") d12 = true;
                    else if (nm == "vulkan-1.dll") vk = true;
                    else if (nm == "d3d11.dll") d11 = true;
                    else if (nm == "d3d9.dll") d9 = true;
                    else if (nm == "opengl32.dll") gl = true;
                }
                if (d12) return "DX12";
                if (vk) return "Vulkan";
                if (d11) return "DX11";
                if (d9) return "DX9";
                if (gl) return "OpenGL";
                return "";
            }
            catch { return ""; }
            finally { if (h != IntPtr.Zero) CloseHandle(h); }
        }
    }

    // ---- Ties it together: one Sample() per overlay tick ----
    internal sealed class OvlSampler : IDisposable
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        private const double MinFps = 5.0;

        private sealed class Win { public double Dt; public Dictionary<uint, int> Counts; }

        private readonly OvlEtwFps _etw = OvlEtwFps.Shared;
        private int _etwId;
        // One probe for the whole process: nvmlInit / nvmlShutdown are reference-counted inside nvml.dll, and a sampler
        // stopped while the dGPU sleeps leaves NVML open (closing would wake it); the next sampler reuses that session.
        private static readonly OvlGpuProbe _gpu = new OvlGpuProbe();
        private const double GpuAwakeHoldSec = 5.0;   // dGPU awake this long in a row before NVML is touched (see Sample)
        private double _gpuD0Since = -1;
        private readonly OvlApiDetector _api = new OvlApiDetector();
        private readonly Queue<Win> _win = new Queue<Win>();
        private readonly Dictionary<uint, string> _names = new Dictionary<uint, string>();
        private int _namesAt;
        private OvlCpuMeter _cpu;
        private Stopwatch _sw;
        private double _last;
        private bool _started;
        private readonly uint _self = (uint)Process.GetCurrentProcess().Id;
        private bool _wantFps = true;

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMSTAT { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirt, AvailVirt, AvailExt; }
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMSTAT m);

        /// <summary>Desktop overlay wants GPU values without a game in front (read only while the dGPU is awake, never wakes it).</summary>
        public bool DeskGpu;
        /// <summary>The in-game overlay shows a GPU item. Off: no NVML at all while gaming with only CPU / RAM / FPS rows.</summary>
        public bool GameGpu = true;

        public bool Started { get { return _started; } }
        public string EtwError { get { return _etw.Error; } }
        public bool EtwRunning { get { return _etw.IsRunning; } }

        /// <summary>FPS / game detection (ETW) only while the in-game overlay runs.</summary>
        public void SetWantFps(bool want)
        {
            if (want == _wantFps) return;
            _wantFps = want;
            if (!_started) return;
            if (want) { _etwId = _etw.Acquire(); _win.Clear(); }
            else { _etw.Release(_etwId); _etwId = 0; _win.Clear(); }
        }

        public void Start()
        {
            if (_started) return;
            _started = true;
            _cpu = new OvlCpuMeter();
            _win.Clear();
            _etwId = _wantFps ? _etw.Acquire() : 0;
            _sw = Stopwatch.StartNew();
            _last = 0;
        }

        public void Stop()
        {
            if (!_started) return;
            _started = false;
            _etw.Release(_etwId);
            _etwId = 0;
            if (_gpu.NvmlActive && _gpu.PowerState() == 1) _gpu.Shutdown();   // asleep: stays open for the next Start (closing would wake it)
            _gpuD0Since = -1;
            if (_cpu != null) { _cpu.Close(); _cpu = null; }
            _win.Clear();
            _names.Clear();
        }

        public void Dispose() { Stop(); }

        private string NameOf(uint pid)
        {
            // Windows reuses process ids: forget names after 30 s (same as GameWatcher).
            int nowTick = Environment.TickCount;
            if (_names.Count == 0 || unchecked(nowTick - _namesAt) > 30000) { _names.Clear(); _namesAt = nowTick; }
            string n;
            if (_names.TryGetValue(pid, out n)) return n;
            n = "";
            try { using (Process p = Process.GetProcessById((int)pid)) n = p.ProcessName.ToLowerInvariant(); } catch { }
            if (_names.Count > 128) _names.Clear();
            _names[pid] = n;
            return n;
        }

        // Windows' own shell draws frames too (tray / Start / search flyouts animate): never treat it as a game.
        private static readonly string[] ShellProcs =
        {
            "dwm", "explorer", "shellexperiencehost", "startmenuexperiencehost", "searchhost", "searchapp", "textinputhost",
            "lockapp", "shellhost", "widgets", "widgetboard", "systemsettings", "applicationframehost", "screenclippinghost", "snippingtool"
        };

        private bool IsIgnored(uint pid) { return pid == _self || Array.IndexOf(ShellProcs, NameOf(pid)) >= 0; }

        public OvlSnapshot Sample()
        {
            OvlSnapshot s = new OvlSnapshot();
            if (!_started) return s;

            double now = _sw.Elapsed.TotalSeconds;
            // Sleep / resume or a long UI stall since the last tick: the dGPU awake time can't be trusted, start it over.
            if (now - _last > 3.0) _gpuD0Since = -1;
            double dt = Math.Max(0.05, now - _last);
            _last = now;
            try
            {
                MEMSTAT m = new MEMSTAT { Length = (uint)Marshal.SizeOf(typeof(MEMSTAT)) };
                if (GlobalMemoryStatusEx(ref m) && m.TotalPhys > 0)
                {
                    double used = m.TotalPhys - m.AvailPhys;
                    s.RamUsedGB = used / 1073741824.0;
                    s.RamPercent = used * 100.0 / m.TotalPhys;
                }
            }
            catch { }
            _win.Enqueue(new Win { Dt = dt, Counts = _etwId != 0 ? _etw.Drain(_etwId) : new Dictionary<uint, int>() });
            double span = 0;
            foreach (Win w in _win) span += w.Dt;
            // ~2 s window: one late/early ETW batch moves the reading by ~10%, not to 0 or double
            while (_win.Count > 1 && span - _win.Peek().Dt >= 1.95) span -= _win.Dequeue().Dt;
            Dictionary<uint, int> tot = new Dictionary<uint, int>();
            foreach (Win w in _win)
                foreach (KeyValuePair<uint, int> kv in w.Counts)
                {
                    int c; tot.TryGetValue(kv.Key, out c);
                    tot[kv.Key] = c + kv.Value;
                }

            // game = foreground process if it presents >= 5/s, else the busiest non-DWM, non-self presenter
            uint game = 0; double fps = 0;
            uint fg = 0;
            try { IntPtr fw = GetForegroundWindow(); if (fw != IntPtr.Zero) GetWindowThreadProcessId(fw, out fg); } catch { }
            int fc;
            if (fg != 0 && tot.TryGetValue(fg, out fc) && fc / span >= MinFps && !IsIgnored(fg))
            {
                game = fg; fps = fc / span;
            }
            else
            {
                foreach (KeyValuePair<uint, int> kv in tot)
                {
                    double r = kv.Value / span;
                    if (r < MinFps || r <= fps) continue;
                    if (IsIgnored(kv.Key)) continue;
                    game = kv.Key; fps = r;
                }
            }

            if (game != 0)
            {
                s.GamePid = (int)game;
                s.Fps = fps;
                s.Api = _api.Get(game);
            }

            if (_cpu != null) { s.CpuPercent = _cpu.Read(); s.CpuPowerW = _cpu.PowerW; }

            // GPU: only with a game in front (the in-game overlay draws nothing for a background presenter) or for the
            // desktop overlay, and only while the dGPU is awake (D0). A18 Hybrid 12-16: the idle card wakes by itself for
            // 1-3 s now and then; nvmlInit on a sleeping card and nvmlShutdown while it is D3 both wake it, so "read
            // whenever D0" + "shut down when not" kept it awake in a loop. Reads while D0 do not hold it awake (D3 ~1 s
            // after a read), so NVML is only ever closed while the card is awake.
            // Opening NVML waits for GpuAwakeHoldSec of D0 in a row (a "game" can be a video on the iGPU, so a game in
            // front is no proof the card is busy); already open: read at once. The power state is a cfgmgr read (never
            // wakes the card) polled every tick, so a card drawing a game is long past the hold when the row is wanted.
            // 12-16: it was polled only while wanted, so every game start / alt-tab back hid the GPU row ~5 s.
            bool inGame = game != 0 && game == fg;
            bool wantGpu = (inGame && GameGpu) || DeskGpu;
            int ps = _gpu.PowerState();
            if (ps == 1) { if (_gpuD0Since < 0) _gpuD0Since = now; }
            else _gpuD0Since = -1;
            if (wantGpu && ps == 1 && (_gpu.NvmlActive || now - _gpuD0Since >= GpuAwakeHoldSec))
            {
                int? t; double? p, v;
                if (_gpu.Read(out t, out p, out v)) { s.GpuTempC = t; s.GpuPowerW = p; s.VramGB = v; }
            }
            else
            {
                if (ps == 1 && !wantGpu) _gpu.Shutdown();
                s.GpuAsleep = wantGpu && ps >= 1;   // D1-D3, or a short wake of an idle card; -1 / -2 = unknown or no NVIDIA GPU
            }
            return s;
        }
    }
}
