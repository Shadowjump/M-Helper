using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using MHelper.Hardware;

namespace MHelper
{
    // Snapshot of the laptop NVIDIA GPU's P0 clock offsets (MHz) and the allowed ranges.
    internal sealed class GpuClockInfo
    {
        public string Name = "";
        public bool Awake;            // false = GPU asleep, the numbers below are defaults (not read from the GPU)
        public bool Editable = true;  // driver allows clock offsets
        public int CoreMhz, MemMhz;   // current offsets (only valid when Awake)
        public int CoreMin, CoreMax;  // allowed UI range: G-Helper limits clamped to the driver range
        public int MemMin, MemMax;
    }

    // NVAPI clock offsets (P0) + max clock limit (nvidia-smi -lgc). P/Invoke only.
    // Never wakes the sleeping dGPU: every pstate call is preceded by GetCurrentPstate (-220 = asleep).
    // Only call from the open window, the explicit Apply, or ApplySaved (use a background thread: may run nvidia-smi).
    internal static class GpuTuning
    {
        public const string AsleepMessage = "GPU is asleep, settings apply when a game starts.";   // English: IsAsleepError compares it
        /// <summary>AsleepMessage for display (same text, translated).</summary>
        public static string AsleepText { get { return L.T("GPU is asleep, settings apply when a game starts."); } }
        public const int LimitMin = 500, LimitMax = 3200;
        private const int KeyDefaultCoreMin = -250, KeyDefaultMemMin = -500, DefaultMemMax = 1500;

        public const string KeyEnabled = "Gpu.Enabled", KeyCore = "Gpu.CoreMhz", KeyMem = "Gpu.MemMhz", KeyLimit = "Gpu.LimitMhz";

        [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr QueryInterface(uint id);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int D_Init();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int D_Enum([Out] IntPtr[] handles, out int count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int D_Name(IntPtr h, StringBuilder name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int D_Int(IntPtr h, out int v);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int D_Buf(IntPtr h, IntPtr buf);

        private const uint ID_Initialize = 0x0150E828, ID_Enum = 0xE5AC921F, ID_Name = 0xCEEE8E9F,
                           ID_SysType = 0xBAAABFCC, ID_CurPstate = 0x927DA4F6, ID_GetP20 = 0x6FF81213, ID_SetP20 = 0x0F4DAE6B,
                           ID_VoltStatus = 0x465F9BCF;
        private const int SizeV1 = 7316, SizeV3 = 7416, VerV1 = 0x00011C94, VerV3 = 0x00031CF8;
        private const int Hdr = 20, PstateSize = 456, ClkBase = 8, ClkSize = 44;
        private const int NotPowered = -220, NeedsAdmin = -137, NotSupported = -104;

        public const string KeyLimitActive = "Gpu.LimitActive";   // a clock limit M-Helper set may still be in the driver

        // GPU Curve Lab (a separate app) edits the GPU's voltage/frequency curve. The offsets written here go through a
        // call that wipes that curve, so while the lab is in use M-Helper leaves the GPU clocks alone: Apply,
        // SetClockLimit and ApplySaved all refuse. "In use" = a curve or a memory clock was applied from the lab (its Reset
        // to stock ends both) or one of its scans is running. Read-only contract with the lab:
        //   %ProgramData%\GpuCurveLab\gpu-curve.txt  lines "mv=", "mhz=" (mv > 0 = a lab curve is applied) and "memmhz="
        //                                            (not 0 = a lab memory offset is applied, with or without a curve)
        //   mutex Global\GpuCurveLab.Scan             held while a scan runs
        public static bool CurveLabInUse(out string detail)
        {
            detail = null;
            try
            {
                System.Threading.Mutex m;
                if (System.Threading.Mutex.TryOpenExisting(@"Global\GpuCurveLab.Scan", out m))
                    using (m)
                    {
                        bool got;
                        try { got = m.WaitOne(0); } catch (System.Threading.AbandonedMutexException) { got = true; }
                        if (got) m.ReleaseMutex();
                        else { detail = L.T("GPU Curve Lab is running a scan."); return true; }
                    }
            }
            catch { }
            try
            {
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"GpuCurveLab\gpu-curve.txt");
                if (!File.Exists(f)) return false;
                string text = null;
                // The lab may be rewriting the file right now: share everything, retry briefly, and if it still can't be
                // read, count the lab as in use (fail closed) rather than write over its curve.
                for (int attempt = 0; text == null; attempt++)
                {
                    try
                    {
                        using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            if (fs.Length > 65536) break;
                            using (var sr = new StreamReader(fs)) text = sr.ReadToEnd();
                        }
                    }
                    catch (FileNotFoundException) { return false; }
                    catch (DirectoryNotFoundException) { return false; }
                    catch (IOException) { if (attempt >= 4) break; System.Threading.Thread.Sleep(50); }
                }
                if (text == null) { detail = L.T("GPU Curve Lab is saving its settings."); return true; }
                detail = CurveLabDetail(CurveLabLink.Parse(text));
                return detail != null;
            }
            catch (UnauthorizedAccessException) { detail = L.T("GPU Curve Lab is saving its settings."); return true; }
            catch { return false; }
        }

        /// <summary>What the lab has applied, as a sentence for the user; null = nothing (curve and memory on stock).</summary>
        private static string CurveLabDetail(CurveLabState s)
        {
            if (s.Mv > 0) return L.F("GPU Curve Lab has a curve applied ({0} MHz at {1} mV). Press \"Reset to stock\" there to use M-Helper's GPU tuning again.", s.Mhz, s.Mv);
            if (s.MemMhz != 0) return L.F("GPU Curve Lab has a memory clock applied ({0}{1} MHz). Press \"Reset to stock\" there to use M-Helper's GPU tuning again.", s.MemMhz > 0 ? "+" : "", s.MemMhz);
            return null;
        }

        /// <summary>The full sentence shown to the user when the lab is in use; null when it is not.</summary>
        public static string CurveLabNotice()
        {
            string d;
            return CurveLabInUse(out d) ? L.T("M-Helper's GPU tuning is off while GPU Curve Lab controls the GPU.") + " " + d : null;
        }

        private static readonly object Gate = new object();
        private static bool _inited;
        private static int _initTick;                 // Environment.TickCount of the last init attempt
        private const int InitRetryMs = 30000;        // failed / lost NVAPI setup is retried at most this often
        private static IntPtr _gpu;
        private static string _name = "";
        private static bool _limitActive;             // -lgc sent this session and not yet reset

        /// <summary>A clock limit M-Helper set (-lgc) may still be in the driver (persisted as KeyLimitActive).</summary>
        public static bool LimitActive { get { lock (Gate) { return _limitActive; } } }

        private static T Fn<T>(uint id) where T : class
        {
            IntPtr p = QueryInterface(id);
            if (p == IntPtr.Zero) throw new InvalidOperationException(L.T("NVAPI function missing."));
            return Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
        }

        private static string Sys32(string file)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), file);
        }

        // Lazy init: finds the laptop NVIDIA GPU. Does not touch pstates, so it does not wake the GPU.
        // A failed (or, after a driver error, lost) setup is retried at most every InitRetryMs.
        private static bool EnsureInit()
        {
            if (_gpu != IntPtr.Zero) return true;
            if (_inited && unchecked((uint)(Environment.TickCount - _initTick)) < (uint)InitRetryMs) return false;   // uint: right across the 24.9-day TickCount wrap
            _inited = true;
            _initTick = Environment.TickCount;
            try
            {
                if (!File.Exists(Sys32("nvapi64.dll"))) return false;
                if (Fn<D_Init>(ID_Initialize)() != 0) return false;
                IntPtr[] gpus = new IntPtr[64];
                int n;
                if (Fn<D_Enum>(ID_Enum)(gpus, out n) != 0) return false;
                for (int i = 0; i < n; i++)
                {
                    int sys;
                    if (Fn<D_Int>(ID_SysType)(gpus[i], out sys) != 0 || sys != 1) continue;
                    var sb = new StringBuilder(64);
                    Fn<D_Name>(ID_Name)(gpus[i], sb);
                    _gpu = gpus[i];
                    _name = sb.ToString();
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static bool IsAvailable
        {
            get { lock (Gate) { return EnsureInit(); } }
        }

        public static string GpuName
        {
            get { lock (Gate) { return EnsureInit() ? _name : ""; } }
        }

        /// <summary>
        /// Live GPU core voltage in mV (private NVAPI voltage rail status, the same reading GPU Curve Lab uses), null = not
        /// reported. Call only while the GPU is awake (overlay). Never waits: null when another GPU call is running.
        /// </summary>
        public static int? ReadVoltageMv()
        {
            if (!System.Threading.Monitor.TryEnter(Gate)) return null;
            IntPtr b = IntPtr.Zero;
            try
            {
                if (!EnsureInit()) return null;
                const int Size = 76;
                b = Marshal.AllocHGlobal(Size);
                for (int i = 0; i < Size; i += 4) Marshal.WriteInt32(b, i, 0);
                Marshal.WriteInt32(b, 0, 0x00010000 | Size);
                int rc = Fn<D_Buf>(ID_VoltStatus)(_gpu, b);
                if (LostHandle(rc)) { _gpu = IntPtr.Zero; return null; }
                if (rc != 0) return null;
                int mv = (int)Math.Round(Marshal.ReadInt32(b, 0x28) / 1000.0);
                return mv > 0 && mv < 2000 ? (int?)mv : null;
            }
            catch { return null; }
            finally
            {
                if (b != IntPtr.Zero) Marshal.FreeHGlobal(b);
                System.Threading.Monitor.Exit(Gate);
            }
        }

        public static bool IsAsleepError(string error)
        {
            return error == AsleepMessage;
        }

        // API not initialized / device not found / invalid or invalidated handle / not a GPU handle.
        private static bool LostHandle(int rc) { return rc == -4 || rc == -6 || rc == -8 || rc == -10 || rc == -101; }

        private static bool Awake(out int rc)
        {
            int ps;
            rc = Fn<D_Int>(ID_CurPstate)(_gpu, out ps);
            // Driver update etc.: drop the handle so EnsureInit sets NVAPI up again (rate-limited).
            // Returns false then (callers check _gpu == IntPtr.Zero to tell "handle lost" from "asleep").
            if (LostHandle(rc)) { _gpu = IntPtr.Zero; return false; }
            return rc != NotPowered;
        }

        private static string Err(int rc)
        {
            if (rc == NotPowered) return AsleepMessage;
            if (rc == NeedsAdmin) return L.T("Needs administrator rights.");
            if (rc == NotSupported) return L.T("This GPU/driver does not allow clock offsets.");
            return L.F("NVIDIA driver error {0}.", rc);
        }

        private static void Defaults(string name, GpuClockInfo i)
        {
            int coreMax = 250, memMax = DefaultMemMax;
            if (name.Contains("5080") || name.Contains("5090")) coreMax = 400;
            else if (name.Contains("5070 Ti") || name.Contains("4080") || name.Contains("4090")) coreMax = 300;
            i.CoreMin = KeyDefaultCoreMin; i.CoreMax = coreMax;
            i.MemMin = KeyDefaultMemMin; i.MemMax = memMax;
        }

        // Default UI ranges for a GPU name (no hardware access).
        public static GpuClockInfo DefaultInfo(string name)
        {
            var i = new GpuClockInfo { Name = name ?? "" };
            Defaults(i.Name, i);
            return i;
        }

        // Reads P0 offsets. Asleep GPU: returns info with Awake=false and error=null (nothing woken).
        public static GpuClockInfo Read(out string error)
        {
            return Read(false, out error);
        }

        // wakeIfAsleep=true: explicit user request ("Read now"), wakes the GPU.
        public static GpuClockInfo Read(bool wakeIfAsleep, out string error)
        {
            error = null;
            lock (Gate)
            {
                if (!EnsureInit()) { error = L.T("No laptop NVIDIA GPU found."); return null; }
                var info = new GpuClockInfo { Name = _name };
                Defaults(_name, info);
                try
                {
                    int rc;
                    if (!Awake(out rc))
                    {
                        if (_gpu == IntPtr.Zero) { error = Err(rc); return info; }
                        if (!wakeIfAsleep) return info;
                    }
                    IntPtr buf = Marshal.AllocHGlobal(SizeV3);
                    try
                    {
                        rc = GetP20(buf);
                        if (rc != 0) { error = Err(rc); return info; }
                        info.Awake = true;
                        info.Editable = (Marshal.ReadInt32(buf, 4) & 1) != 0;
                        int po = FindP0(buf);
                        if (po < 0) { error = L.T("P0 state not reported."); return info; }
                        int nC = Marshal.ReadInt32(buf, 12);
                        for (int c = 0; c < nC && c < 8; c++)
                        {
                            int co = po + ClkBase + c * ClkSize;
                            int dom = Marshal.ReadInt32(buf, co);
                            if (dom != 0 && dom != 4) continue;
                            int d = Marshal.ReadInt32(buf, co + 12) / 1000;
                            int lo = Marshal.ReadInt32(buf, co + 16) / 1000, hi = Marshal.ReadInt32(buf, co + 20) / 1000;
                            if (dom == 0)
                            {
                                info.CoreMhz = d;
                                if (hi > lo) { info.CoreMin = Math.Max(info.CoreMin, lo); info.CoreMax = Math.Min(info.CoreMax, hi); }
                            }
                            else
                            {
                                info.MemMhz = d;
                                if (hi > lo) { info.MemMin = Math.Max(info.MemMin, lo); info.MemMax = Math.Min(info.MemMax, hi); }
                            }
                            if ((Marshal.ReadInt32(buf, co + 8) & 1) == 0) info.Editable = false;
                        }
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
                catch (Exception ex) { error = ex.Message; }
                return info;
            }
        }

        // Fills buf with Pstates20 (tries V3, falls back to V1).
        private static int GetP20(IntPtr buf)
        {
            var get = Fn<D_Buf>(ID_GetP20);
            int rc = 0;
            for (int k = 0; k < 2; k++)
            {
                int size = k == 0 ? SizeV3 : SizeV1, ver = k == 0 ? VerV3 : VerV1;
                for (int i = 0; i < size; i++) Marshal.WriteByte(buf, i, 0);
                Marshal.WriteInt32(buf, 0, ver);
                rc = get(_gpu, buf);
                if (rc == 0 || rc == NotPowered || rc == NeedsAdmin) return rc;
            }
            return rc;
        }

        private static int FindP0(IntPtr buf)
        {
            int nP = Marshal.ReadInt32(buf, 8);
            for (int p = 0; p < nP && p < 16; p++)
            {
                int po = Hdr + p * PstateSize;
                if (Marshal.ReadInt32(buf, po) == 0) return po;
            }
            return -1;
        }

        // Writes P0 core/memory offsets (MHz), clamped to the driver range, then reads back to verify.
        // Asleep GPU: returns false with error == AsleepMessage (nothing woken, nothing written).
        public static bool Apply(int coreMhz, int memMhz, out string error)
        {
            lock (Gate)
            {
                // Checked inside the lock: a call that waited here behind a slow nvidia-smi sees a lab that started meanwhile.
                error = CurveLabNotice();
                if (error != null) return false;
                if (!EnsureInit()) { error = L.T("No laptop NVIDIA GPU found."); return false; }
                try
                {
                    int rc;
                    if (!Awake(out rc)) { error = _gpu == IntPtr.Zero ? Err(rc) : AsleepMessage; return false; }
                    string e;
                    GpuClockInfo info = Read(false, out e);
                    if (info == null || !info.Awake) { error = e ?? AsleepMessage; return false; }
                    if (!info.Editable) { error = Err(NotSupported); return false; }
                    coreMhz = Math.Max(info.CoreMin, Math.Min(info.CoreMax, coreMhz));
                    memMhz = Math.Max(info.MemMin, Math.Min(info.MemMax, memMhz));

                    IntPtr buf = Marshal.AllocHGlobal(SizeV1);
                    try
                    {
                        for (int i = 0; i < SizeV1; i++) Marshal.WriteByte(buf, i, 0);
                        Marshal.WriteInt32(buf, 0, VerV1);
                        Marshal.WriteInt32(buf, 8, 1);   // numPstates
                        Marshal.WriteInt32(buf, 12, 2);  // numClocks
                        Marshal.WriteInt32(buf, 16, 0);  // numBaseVoltages
                        int po = Hdr;                    // pstateId 0 (P0), editable bit not needed
                        WriteClock(buf, po + ClkBase, 0, coreMhz);
                        WriteClock(buf, po + ClkBase + ClkSize, 4, memMhz);
                        rc = Fn<D_Buf>(ID_SetP20)(_gpu, buf);
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                    if (rc != 0) { error = Err(rc); return false; }

                    GpuClockInfo after = Read(false, out e);
                    if (after != null && after.Awake &&
                        (Math.Abs(after.CoreMhz - coreMhz) > 5 || Math.Abs(after.MemMhz - memMhz) > 5))
                    {
                        error = L.F("The driver did not accept the values (read back {0}/{1} MHz).", after.CoreMhz, after.MemMhz);
                        return false;
                    }
                    return true;
                }
                catch (Exception ex) { error = ex.Message; return false; }
            }
        }

        private static void WriteClock(IntPtr buf, int co, int domain, int mhz)
        {
            Marshal.WriteInt32(buf, co, domain);
            Marshal.WriteInt32(buf, co + 4, 0);            // typeId: single
            Marshal.WriteInt32(buf, co + 12, mhz * 1000);  // delta kHz; min/max stay 0
        }

        // maxMhz null/0 = reset (nvidia-smi -rgc), else nvidia-smi -lgc 0,maxMhz. Skipped (asleep error) if the GPU is
        // asleep, because nvidia-smi would wake it.
        public static bool SetClockLimit(int? maxMhz, out string error)
        {
            lock (Gate)
            {
                error = CurveLabNotice();
                if (error != null) return false;
                if (!EnsureInit()) { error = L.T("No laptop NVIDIA GPU found."); return false; }
                try
                {
                    int rc;
                    if (!Awake(out rc)) { error = _gpu == IntPtr.Zero ? Err(rc) : AsleepMessage; return false; }
                    string exe = FindSmi();
                    if (exe == null) { error = L.T("nvidia-smi not found."); return false; }
                    string args;
                    bool setLimit = maxMhz.HasValue && maxMhz.Value > 0;
                    if (setLimit)
                    {
                        int v = Math.Max(LimitMin, Math.Min(LimitMax, maxMhz.Value));
                        args = "-lgc 0," + v.ToString(CultureInfo.InvariantCulture);
                    }
                    else args = "-rgc";
                    var psi = new ProcessStartInfo(exe, args)
                    {
                        CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden,
                        RedirectStandardOutput = true, RedirectStandardError = true
                    };
                    bool wasActive = _limitActive;
                    using (Process p = Process.Start(psi))
                    {
                        if (setLimit) _limitActive = true;   // a timed-out -lgc may still have set the limit
                        // Both pipes are drained in the background, so the timeout below is real and a full pipe cannot block.
                        System.Threading.Tasks.Task<string> so = p.StandardOutput.ReadToEndAsync();
                        System.Threading.Tasks.Task<string> se = p.StandardError.ReadToEndAsync();
                        if (!p.WaitForExit(20000)) { try { p.Kill(); } catch { } error = L.T("nvidia-smi timed out."); return false; }
                        if (p.ExitCode != 0)
                        {
                            string o = "";
                            if (System.Threading.Tasks.Task.WaitAll(new System.Threading.Tasks.Task[] { so, se }, 2000))
                                o = (so.Result + se.Result).Trim();
                            error = o.Length > 0 ? L.F("nvidia-smi failed: {0}", o.Split('\n')[0].Trim()) : L.T("nvidia-smi failed.");
                            if (setLimit) _limitActive = wasActive;   // -lgc refused: nothing new was set
                            return false;
                        }
                    }
                    if (!setLimit) _limitActive = false;
                    return true;
                }
                catch (Exception ex) { error = ex.Message; return false; }
            }
        }

        private static string FindSmi()
        {
            string a = Sys32("nvidia-smi.exe");
            if (File.Exists(a)) return a;
            string b = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NVIDIA Corporation\NVSMI\nvidia-smi.exe");
            return File.Exists(b) ? b : null;
        }

        /// <summary>
        /// Whether ApplySaved has something to do: the saved tuning ("Apply on startup"), or only a clock limit that was
        /// removed while the GPU slept and may still be in the driver.
        /// </summary>
        public static bool HasSavedWork(AppSettings settings)
        {
            return settings.GetExtraBool(KeyEnabled, false) || OnlyLimitReset(settings);
        }

        private static bool OnlyLimitReset(AppSettings settings)
        {
            return !settings.GetExtraBool(KeyEnabled, false)
                && settings.GetExtraBool(KeyLimitActive, false) && settings.GetExtraInt(KeyLimit, 0) <= 0;
        }

        // For MainForm: startup, after a performance-mode change, and once a sleeping GPU woke up. Quiet no-op unless
        // enabled and the GPU is awake. May take a few seconds (nvidia-smi): call on a background thread.
        // False = the GPU is asleep, so it is still to do (MainForm waits for the GPU then).
        public static bool ApplySaved(AppSettings settings)
        {
            try
            {
                if (settings == null || !HasSavedWork(settings)) return true;
                string lab;
                if (CurveLabInUse(out lab)) return true;   // the lab owns the GPU clocks: write nothing, change no setting
                lock (Gate)
                {
                    if (!EnsureInit()) return true;
                    int rc;
                    if (!Awake(out rc)) return _gpu == IntPtr.Zero;   // zero = the driver lost it, not asleep
                }
                string err;
                if (!OnlyLimitReset(settings)
                    && !Apply(settings.GetExtraInt(KeyCore, 0), settings.GetExtraInt(KeyMem, 0), out err)
                    && IsAsleepError(err)) return false;   // fell asleep in between
                int limit = settings.GetExtraInt(KeyLimit, 0);
                bool wasActive = settings.GetExtraBool(KeyLimitActive, false);
                bool active;
                lock (Gate)
                {
                    if (wasActive) _limitActive = true;   // set by an earlier session, not reset yet
                    active = _limitActive;
                }
                if (limit > 0) SetClockLimit(limit, out err);
                else if (active) SetClockLimit(null, out err);   // the limit was removed: -rgc (only when one was set)
                else err = null;
                bool asleep = IsAsleepError(err);
                lock (Gate) { active = _limitActive; }
                if (active != wasActive)
                {
                    settings.SetExtra(KeyLimitActive, active ? "True" : null);
                    settings.Save(out err);
                }
                return !asleep;
            }
            catch { return true; }
        }
    }
}
