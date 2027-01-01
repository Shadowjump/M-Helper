using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MHelper
{
    // What an MSI Fn hotkey does once M-Helper handles it (MSI Center normally does this).
    public enum HotkeyAction
    {
        None = 0,
        MicMute = 1,
        CyclePerformanceMode = 2,
        CoolerBoost = 3,
        OpenMHelper = 4,
        BluetoothSettings = 5,
        DisplayOff = 6,
        WebcamToggle = 7,
        ShowFanMode = 8,
        NextKeyboardEffect = 9,
        WindowsKeyToggle = 10
    }

    internal static class HotkeyCatalog
    {
        public const int MaxKeys = 16;

        public static readonly HotkeyAction[] ActionOrder =
        {
            HotkeyAction.None, HotkeyAction.MicMute, HotkeyAction.CyclePerformanceMode, HotkeyAction.CoolerBoost,
            HotkeyAction.OpenMHelper, HotkeyAction.BluetoothSettings, HotkeyAction.DisplayOff, HotkeyAction.WebcamToggle,
            HotkeyAction.ShowFanMode, HotkeyAction.NextKeyboardEffect, HotkeyAction.WindowsKeyToggle
        };

        public static string ActionLabel(HotkeyAction a)
        {
            switch (a)
            {
                case HotkeyAction.MicMute: return L.T("Mute / unmute microphone");
                case HotkeyAction.CyclePerformanceMode: return L.T("Switch performance mode");
                case HotkeyAction.CoolerBoost: return L.T("Toggle Cooler Boost");
                case HotkeyAction.OpenMHelper: return L.T("Open M-Helper");
                case HotkeyAction.BluetoothSettings: return L.T("Open Bluetooth settings");
                case HotkeyAction.DisplayOff: return L.T("Turn display off");
                case HotkeyAction.WebcamToggle: return L.T("Turn webcam on / off");
                case HotkeyAction.ShowFanMode: return L.T("Show fan mode (laptop switches it)");
                case HotkeyAction.NextKeyboardEffect: return L.T("Next keyboard lighting effect");
                case HotkeyAction.WindowsKeyToggle: return L.T("Windows key on / off");
                default: return L.T("Do nothing");
            }
        }

        // Scan codes measured on an MSI Vector A18 HX AI with MSI Center removed. Other MSI models
        // may differ: the Hotkeys window has "Add a key" so users can map whatever their keys send.
        public static Dictionary<string, HotkeyAction> Defaults()
        {
            var d = new Dictionary<string, HotkeyAction>(StringComparer.Ordinal);
            if (IsGf63Thin11())
            {
                d["E00A"] = HotkeyAction.CyclePerformanceMode;   // the G key; this keyboard has none of the keys below
                return d;
            }
            d["E071"] = HotkeyAction.MicMute;
            d["E03D"] = HotkeyAction.ShowFanMode;      // the laptop itself toggles Auto / Cooler Boost
            d["E011"] = HotkeyAction.CyclePerformanceMode;   // MSI Center key: Eco -> Balanced -> Extreme
            d["E057"] = HotkeyAction.BluetoothSettings;
            d["E026"] = HotkeyAction.None;            // icon meaning unconfirmed; users can pick "Turn display off"
            d["E073"] = HotkeyAction.None;
            return d;
        }

        /// <summary>The Fn key by itself, on laptops that send it as a key of its own before every Fn combination (GF63 Thin 11SC).</summary>
        public const string FnAlone = "075";

        // Key codes measured on this board only (GF63 Thin 11SC, MSI Center stopped).
        private static bool IsGf63Thin11()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
                    return k != null && string.Equals(k.GetValue("BaseBoardProduct") as string, "MS-16R6", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static string KeyLabel(string id)
        {
            switch (id)
            {
                case "E071": return L.T("Mic key");
                case "E03D": return L.T("Fan key (Fn + Up)");
                case "E011": return L.T("MSI Center key");
                case "E00A": return L.T("MSI Center key") + " (Fn + F7)";
                case "E057": return L.T("Bluetooth key");
                case "E026": return L.T("Screen key (Fn + Right)");
                case "E073": return L.T("Crosshair key (Fn + Down)");
                case "E075": return L.T("Fn Lock (Esc)");
                default: return L.F("Key {0}", id);
            }
        }

        public static bool IsValidKeyId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length < 2 || id.Length > 4) return false;
            int start = 0;
            if (id[0] == 'E' && id.Length == 4) start = 1;
            else if (id.Length != 3 && id.Length != 2) return false;
            for (int i = start; i < id.Length; i++)
            {
                char c = id[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F');
                if (!hex) return false;
            }
            return true;
        }

        public static string FormatMap(Dictionary<string, HotkeyAction> map)
        {
            var parts = new List<string>();
            foreach (KeyValuePair<string, HotkeyAction> kv in map)
                parts.Add(kv.Key + ":" + kv.Value);
            return string.Join(",", parts.ToArray());
        }

        public static Dictionary<string, HotkeyAction> ParseMap(string v)
        {
            var map = new Dictionary<string, HotkeyAction>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(v)) return map;
            foreach (string part in v.Split(','))
            {
                if (map.Count >= MaxKeys) break;
                int colon = part.IndexOf(':');
                if (colon <= 0) continue;
                string id = part.Substring(0, colon).Trim().ToUpperInvariant();
                string act = part.Substring(colon + 1).Trim();
                if (!IsValidKeyId(id)) continue;
                HotkeyAction a;
                if (!Enum.TryParse(act, false, out a) || !Enum.IsDefined(typeof(HotkeyAction), a)) continue;
                map[id] = a;
            }
            return map;
        }
    }

    // Global low-level keyboard hook that only reacts to keys Windows itself does not map
    // (virtual-key 0xFF): the MSI Fn keys that MSI Center normally handles. Every key is passed
    // on unchanged, except the Windows keys while BlockWinKeys is on; nothing is logged or stored.
    internal sealed class HotkeyService : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
        private const int LLKHF_EXTENDED = 0x01, LLKHF_INJECTED = 0x10;

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")]
        private static extern int GetMessage(out NativeMsg msg, IntPtr hWnd, uint min, uint max);
        [DllImport("user32.dll")]
        private static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeMsg
        {
            public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public int x; public int y;
        }

        private const int VK_LWIN = 0x5B, VK_RWIN = 0x5C;
        private static readonly IntPtr Swallow = new IntPtr(1);

        // Extra window, "Disable Windows Key": swallow both Windows keys (and with them every Win + key shortcut).
        public volatile bool BlockWinKeys;
        // Hook thread only, [0] = left, [1] = right. A press is let through or swallowed as a whole, down to up: a switch
        // while the key is held would otherwise leave Windows with a key that never comes up.
        private readonly bool[] _winPassed = new bool[2], _winSwallowed = new bool[2];
        private readonly int[] _winTick = new int[2];

        private const uint WM_QUIT = 0x0012;
        [DllImport("user32.dll")] private static extern bool PeekMessage(out NativeMsg msg, IntPtr hwnd, uint min, uint max, uint remove);

        private readonly Control _owner;
        private readonly LowLevelKeyboardProc _proc;
        // Key id -> TickCount of its last down event (hook thread only). A key-up lost to the secure desktop (UAC, lock
        // screen, sleep) would leave it "held" forever: a down event 1.5 s after the last one counts as a new press.
        private readonly Dictionary<string, int> _down = new Dictionary<string, int>(StringComparer.Ordinal);
        private IntPtr _hook = IntPtr.Zero;
        private System.Threading.Thread _thread;
        private uint _threadId;

        // Raised on the UI thread for every MSI key press (once per press, not on auto-repeat).
        public event Action<string> KeyPressed;

        public HotkeyService(Control owner)
        {
            _owner = owner;
            _proc = HookProc;
        }

        public bool IsInstalled { get { return _thread != null; } }

        // The hook lives on its own thread with its own message loop, so a busy UI thread can never
        // stall system-wide typing (Windows would silently drop a slow hook).
        public bool Install()
        {
            if (_thread != null) return true;
            var ready = new System.Threading.ManualResetEvent(false);
            object gate = new object();
            bool ok = false, gaveUp = false;
            var t = new System.Threading.Thread(() =>
            {
                IntPtr h = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
                lock (gate)
                {
                    // Install() already timed out and closed the event: remove the late hook and exit.
                    if (gaveUp) { if (h != IntPtr.Zero) UnhookWindowsHookEx(h); return; }
                    _threadId = GetCurrentThreadId();
                    _hook = h;
                    ok = h != IntPtr.Zero;
                    // Creates this thread's message queue now, so an Uninstall right after Install can post WM_QUIT.
                    NativeMsg peek;
                    PeekMessage(out peek, IntPtr.Zero, 0, 0, 0);   // PM_NOREMOVE
                    ready.Set();
                }
                if (!ok) return;
                NativeMsg msg;
                while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }
                UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
                _down.Clear();
                Array.Clear(_winPassed, 0, 2);
                Array.Clear(_winSwallowed, 0, 2);
            });
            t.IsBackground = true;
            t.Name = "M-Helper hotkeys";
            t.Start();
            ready.WaitOne(3000);
            lock (gate) { gaveUp = !ok; }   // after this the thread never touches 'ready' again
            ready.Close();
            if (!ok) return false;
            _thread = t;
            return true;
        }

        public void Uninstall()
        {
            System.Threading.Thread t = _thread;
            if (t == null) return;
            _thread = null;
            PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            t.Join(1000);
        }

        private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                try
                {
                    int msg = wParam.ToInt32();
                    int vk = Marshal.ReadInt32(lParam);
                    int sc = Marshal.ReadInt32(lParam, 4);
                    int flags = Marshal.ReadInt32(lParam, 8);
                    if ((vk == VK_LWIN || vk == VK_RWIN) && (flags & LLKHF_INJECTED) == 0 && SwallowWinKey(vk == VK_RWIN ? 1 : 0, msg))
                        return Swallow;
                    if (vk == 0xFF && (flags & LLKHF_INJECTED) == 0 && sc > 0 && sc < 0x100)
                    {
                        string id = ((flags & LLKHF_EXTENDED) != 0 ? "E0" : "") + sc.ToString("X2", CultureInfo.InvariantCulture);
                        if (id.Length == 2) id = "0" + id;      // "0xx" for non-extended keys
                        if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                        {
                            int now = Environment.TickCount, last;
                            bool held = _down.TryGetValue(id, out last) && unchecked((uint)(now - last)) < 1500u;
                            _down[id] = now;   // auto-repeat keeps refreshing it
                            if (!held) Post(id);
                        }
                        else if (msg == WM_KEYUP || msg == WM_SYSKEYUP)
                        {
                            _down.Remove(id);
                        }
                    }
                }
                catch { }
            }
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        private bool SwallowWinKey(int i, int msg)
        {
            if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
            {
                // Same rule as _down: 1.5 s without a repeat is a new press (its key-up went to the secure desktop).
                int now = Environment.TickCount;
                bool held = (_winPassed[i] || _winSwallowed[i]) && unchecked((uint)(now - _winTick[i])) < 1500u;
                _winTick[i] = now;
                if (!held) { _winSwallowed[i] = BlockWinKeys; _winPassed[i] = !_winSwallowed[i]; }
                return _winSwallowed[i];
            }
            bool swallow = _winSwallowed[i];
            _winSwallowed[i] = _winPassed[i] = false;
            return swallow;
        }

        private void Post(string id)
        {
            if (_owner == null || _owner.IsDisposed || !_owner.IsHandleCreated) return;
            try
            {
                _owner.BeginInvoke((Action)delegate
                {
                    Action<string> h = KeyPressed;
                    if (h != null) h(id);
                });
            }
            catch { }
        }

        public void Dispose()
        {
            Uninstall();
        }
    }

    // Microphone mute through the Windows Core Audio API (all active recording devices together).
    internal static class MicMute
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolumeCallback
        {
            [PreserveSig] int OnNotify(IntPtr data);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out int count);
            [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(int channel, float levelDb, ref Guid ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(int channel, float level, ref Guid ctx);
            [PreserveSig] int GetChannelVolumeLevel(int channel, out float levelDb);
            [PreserveSig] int GetChannelVolumeLevelScalar(int channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        private const int eRender = 0, eCapture = 1, eConsole = 0, DEVICE_STATE_ACTIVE = 1, CLSCTX_ALL = 23;

        private static IAudioEndpointVolume GetVolume(IMMDevice dev)
        {
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            object o;
            if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o) != 0) return null;
            return o as IAudioEndpointVolume;
        }

        /// <summary>
        /// Tells when the default speakers are muted or unmuted, by any key or program (for the mute key's light).
        /// Windows calls back on a change; the 3 s check only catches another default device.
        /// </summary>
        internal sealed class SpeakerWatch : IDisposable
        {
            private sealed class Callback : IAudioEndpointVolumeCallback
            {
                private readonly System.Threading.AutoResetEvent _wake;
                public Callback(System.Threading.AutoResetEvent wake) { _wake = wake; }
                public int OnNotify(IntPtr data) { try { _wake.Set(); } catch { } return 0; }
            }

            private readonly Func<bool, bool> _changed;   // on the watch thread; false = not shown, ask again in 3 s
            private readonly System.Threading.AutoResetEvent _wake = new System.Threading.AutoResetEvent(false);
            private readonly System.Threading.Thread _thread;
            private volatile bool _stop, _resend;

            public SpeakerWatch(Func<bool, bool> changed)
            {
                _changed = changed;
                _thread = new System.Threading.Thread(Run) { IsBackground = true, Name = "M-Helper speaker mute" };
                _thread.SetApartmentState(System.Threading.ApartmentState.MTA);
                _thread.Start();
            }

            /// <summary>Report the state again even if it did not change (after sleep the light may be off).</summary>
            public void Resend() { _resend = true; _wake.Set(); }

            // The thread ends by itself; the event is left to the garbage collector, a late callback may still set it.
            public void Dispose() { _stop = true; _wake.Set(); }

            private void Run()
            {
                var cb = new Callback(_wake);
                IntPtr cbPtr = Marshal.GetComInterfaceForObject(cb, typeof(IAudioEndpointVolumeCallback));
                IMMDeviceEnumerator en = null;
                IAudioEndpointVolume vol = null;
                string id = null;
                bool? last = null;
                try
                {
                    while (!_stop)
                    {
                        try
                        {
                            if (en == null) en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                            IMMDevice dev;
                            string now = null;
                            if (en.GetDefaultAudioEndpoint(eRender, eConsole, out dev) == 0 && dev != null)
                            {
                                try
                                {
                                    if (dev.GetId(out now) != 0) now = null;
                                    if (now != id || vol == null)
                                    {
                                        Release(ref vol, cbPtr);
                                        vol = GetVolume(dev);
                                        if (vol != null) vol.RegisterControlChangeNotify(cbPtr);
                                    }
                                }
                                finally { Marshal.ReleaseComObject(dev); }
                            }
                            else Release(ref vol, cbPtr);
                            id = now;

                            bool muted = false;
                            if (vol != null && vol.GetMute(out muted) != 0) { Release(ref vol, cbPtr); muted = false; }
                            bool again = _resend;
                            _resend = false;
                            if (!_stop && (again || last != muted)) last = _changed(muted) ? (bool?)muted : null;
                        }
                        catch { Release(ref vol, cbPtr); id = null; }
                        _wake.WaitOne(3000);
                    }
                }
                finally
                {
                    Release(ref vol, cbPtr);
                    if (en != null) Marshal.ReleaseComObject(en);
                    Marshal.Release(cbPtr);
                    GC.KeepAlive(cb);
                }
            }

            private static void Release(ref IAudioEndpointVolume vol, IntPtr cbPtr)
            {
                if (vol == null) return;
                try { vol.UnregisterControlChangeNotify(cbPtr); } catch { }
                try { Marshal.ReleaseComObject(vol); } catch { }
                vol = null;
            }
        }

        // Current mute state of the default microphone, or null when there is none.
        public static bool? IsMuted()
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            try
            {
                IMMDevice def;
                if (en.GetDefaultAudioEndpoint(eCapture, eConsole, out def) != 0 || def == null) return null;
                try
                {
                    IAudioEndpointVolume v = GetVolume(def);
                    if (v == null) return null;
                    try
                    {
                        bool cur;
                        return v.GetMute(out cur) == 0 ? (bool?)cur : null;
                    }
                    finally { Marshal.ReleaseComObject(v); }
                }
                finally { Marshal.ReleaseComObject(def); }
            }
            finally { Marshal.ReleaseComObject(en); }
        }

        // Returns the new state (true = muted), or null when there is no microphone.
        public static bool? Toggle()
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            try
            {
                bool target = true;
                IMMDevice def;
                if (en.GetDefaultAudioEndpoint(eCapture, eConsole, out def) == 0 && def != null)
                {
                    IAudioEndpointVolume v = GetVolume(def);
                    bool cur;
                    if (v != null && v.GetMute(out cur) == 0) target = !cur;
                    if (v != null) Marshal.ReleaseComObject(v);
                    Marshal.ReleaseComObject(def);
                }

                IMMDeviceCollection col;
                if (en.EnumAudioEndpoints(eCapture, DEVICE_STATE_ACTIVE, out col) != 0 || col == null) return null;
                int count, done = 0;
                col.GetCount(out count);
                Guid ctx = Guid.Empty;
                for (int i = 0; i < count; i++)
                {
                    IMMDevice d;
                    if (col.Item(i, out d) != 0 || d == null) continue;
                    IAudioEndpointVolume v = GetVolume(d);
                    if (v != null)
                    {
                        if (v.SetMute(target, ref ctx) == 0) done++;
                        Marshal.ReleaseComObject(v);
                    }
                    Marshal.ReleaseComObject(d);
                }
                Marshal.ReleaseComObject(col);
                return done > 0 ? (bool?)target : null;
            }
            finally
            {
                Marshal.ReleaseComObject(en);
            }
        }
    }

    internal static class DisplayPower
    {
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        // Same as the screen-off key on many laptops: monitors sleep, any input wakes them.
        public static void TurnOff()
        {
            PostMessage(new IntPtr(0xFFFF), 0x0112 /*WM_SYSCOMMAND*/, new IntPtr(0xF170) /*SC_MONITORPOWER*/, new IntPtr(2));
        }

        public static void OpenBluetoothSettings()
        {
            Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true });
        }
    }

    // Small click-through popup at the bottom of the screen, like the MSI Center one.
    internal sealed class HotkeyOsd : Form
    {
        private readonly Timer _hide = new Timer { Interval = 1600 };
        private string _text = "";
        private Color _accent = Color.FromArgb(59, 130, 246);
        private readonly float _dpi;

        public HotkeyOsd()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Color.FromArgb(24, 26, 31);
            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this) / UiFonts.TextScale;
            DoubleBuffered = true;
            _hide.Tick += delegate { _hide.Stop(); Hide(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 /*NOACTIVATE*/ | 0x00000080 /*TOOLWINDOW*/ | 0x00000008 /*TOPMOST*/ | 0x00000020 /*TRANSPARENT*/;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiChrome.ApplyRoundedDarkBorder(Handle, Color.FromArgb(56, 62, 74));
        }

        public void ShowMessage(string text, Color accent)
        {
            _text = text ?? "";
            _accent = accent;
            int s = (int)Math.Round(16 * _dpi);
            using (var f = L.UiFont("Segoe UI Semibold", 11f, FontStyle.Regular))
            {
                Size sz = TextRenderer.MeasureText(_text, f);
                Size = new Size(sz.Width + s * 3, sz.Height + s * 2);
            }
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Bottom - Height - (int)Math.Round(72 * _dpi));
            Invalidate();
            if (!Visible) Show();
            _hide.Stop();
            _hide.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int bar = Math.Max(3, (int)Math.Round(4 * _dpi));
            using (var b = new SolidBrush(_accent))
                e.Graphics.FillRectangle(b, 0, 0, bar, Height);
            using (var f = L.UiFont("Segoe UI Semibold", 11f, FontStyle.Regular))
                TextRenderer.DrawText(e.Graphics, _text, f, new Rectangle(bar, 0, Width - bar, Height), Color.FromArgb(242, 244, 248),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _hide.Dispose();
            base.Dispose(disposing);
        }
    }
}
