using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    /// <summary>
    /// Finds a running game for Game mode. A game is the foreground program that draws frames (DXGI presents via the shared
    /// ETW session) for 10 s in a row AND is either on the user's "always" list, installed in a game library folder
    /// (Steam, Epic, GOG, Xbox...), or fullscreen on its monitor. Browsers, video players, chat apps etc. never count,
    /// nor anything on the user's "never" list. The game session lasts until that process exits (alt-tab doesn't end it).
    /// Settings: Game.Enabled, Game.OnlyAc, Game.Always / Game.Never / Game.Seen = exe names (lower case, no .exe) joined by '|'.
    /// </summary>
    internal sealed class GameWatcher : IDisposable
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder sb, ref int size);
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
        private const uint SYNCHRONIZE = 0x00100000, QUERY_LIMITED = 0x1000;

        public const string KeyEnabled = "Game.Enabled", KeyOnlyAc = "Game.OnlyAc",
                            KeyAlways = "Game.Always", KeyNever = "Game.Never", KeySeen = "Game.Seen";
        public const int HoldSeconds = 10;
        private const double MinFps = 10;

        // Programs that draw frames but are not games.
        private static readonly HashSet<string> NotGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "iexplore", "arc", "msedgewebview2",
            "vlc", "mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64", "potplayermini", "potplayermini64", "potplayer", "mpv", "wmplayer",
            "video.ui", "microsoft.media.player", "kodi", "plex", "netflix", "spotify", "itunes", "applemusic",
            "discord", "teams", "ms-teams", "zoom", "slack", "skype", "whatsapp", "telegram", "signal",
            "claude", "chatgpt", "code", "devenv", "rider64", "idea64", "notepad", "notepad++",
            "explorer", "applicationframehost", "dwm", "searchhost", "shellexperiencehost", "startmenuexperiencehost",
            "textinputhost", "lockapp", "systemsettings", "taskmgr", "m-helper",
            "obs64", "obs32", "streamlabs", "powerpnt", "winword", "excel", "outlook", "olk", "acrobat", "acrord32",
            "steam", "steamwebhelper", "epicgameslauncher", "galaxyclient", "battle.net", "eadesktop", "origin", "upc",
            "ubisoftconnect", "riotclientservices", "riotclientux", "xboxpcapp", "gamebar", "nvidia app", "nvidia share",
            "msiafterburner", "rtss", "photoshop", "afterfx", "premiere", "resolve", "blender", "davinci resolve"
        };

        // Install folders of game launchers (lower case, matched anywhere in the exe path).
        private static readonly string[] LibraryParts =
        {
            @"\steamapps\common\", @"\epic games\", @"\gog galaxy\games\", @"\gog games\", @"\xboxgames\",
            @"\riot games\", @"\ubisoft game launcher\games\", @"\ea games\", @"\games\"
        };

        private readonly AppSettings _settings;
        private readonly Action<int, string> _onStart;
        private readonly Action<string> _onEnd;
        private System.Windows.Forms.Timer _timer;
        private int _etwId;
        private readonly Queue<Dictionary<uint, int>> _window = new Queue<Dictionary<uint, int>>();
        private uint _candidate;
        private int _candidateSecs;
        private uint _activePid;
        private string _activeExe;
        private IntPtr _activeHandle;
        private int _goneSecs;
        private readonly Dictionary<uint, KeyValuePair<string, string>> _procInfo = new Dictionary<uint, KeyValuePair<string, string>>();

        public GameWatcher(AppSettings settings, Action<int, string> onStart, Action<string> onEnd)
        {
            _settings = settings; _onStart = onStart; _onEnd = onEnd;
        }

        public bool Running { get { return _timer != null; } }
        public bool GameActive { get { return _activePid != 0; } }
        public string ActiveExe { get { return _activeExe; } }
        public string LastError = "";
        internal Func<IntPtr> ForegroundOverride = null;   // tests only: pretend this window is in front

        /// <summary>Start / stop to match Game.Enabled (UI thread).</summary>
        public void Update()
        {
            bool want = _settings.GetExtraBool(KeyEnabled, false);
            if (want && _timer == null)
            {
                _etwId = OvlEtwFps.Shared.Acquire();
                if (_etwId == 0) { LastError = OvlEtwFps.Shared.Error; return; }
                LastError = "";
                _window.Clear(); _candidate = 0; _candidateSecs = 0;
                _timer = new System.Windows.Forms.Timer { Interval = 1000 };
                _timer.Tick += delegate { Tick(); };
                _timer.Start();
            }
            else if (!want && _timer != null)
            {
                StopTimer();
                if (_activePid != 0) EndSession();
            }
        }

        private void StopTimer()
        {
            _timer.Stop(); _timer.Dispose(); _timer = null;
            OvlEtwFps.Shared.Release(_etwId); _etwId = 0;
        }

        /// <summary>Ends a running game session now (e.g. unplugged with "only when plugged in").</summary>
        public void ForceEnd() { if (_activePid != 0) EndSession(); }

        private static bool OnAc() { return SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Offline; }

        private void Tick()
        {
            try
            {
                _window.Enqueue(OvlEtwFps.Shared.Drain(_etwId));
                while (_window.Count > 3) _window.Dequeue();

                if (_activePid != 0)
                {
                    // No handle (some anti-cheat protected games refuse it): fall back to "is that pid still there",
                    // otherwise the session would end after 3 s and start again in a loop.
                    bool gone = _activeHandle != IntPtr.Zero ? WaitForSingleObject(_activeHandle, 0) == 0 : !PidAlive(_activePid);
                    _goneSecs = gone ? _goneSecs + 1 : 0;
                    if (_goneSecs >= 3 || (_settings.GetExtraBool(KeyOnlyAc, true) && !OnAc()) || ListContains(KeyNever, _activeExe)) EndSession();
                    return;
                }
                if (_settings.GetExtraBool(KeyOnlyAc, true) && !OnAc()) { _candidate = 0; return; }

                IntPtr fw = ForegroundOverride != null ? ForegroundOverride() : GetForegroundWindow();
                uint fg = 0;
                if (fw != IntPtr.Zero) GetWindowThreadProcessId(fw, out fg);
                double fps = 0;
                if (fg != 0) { int n = 0; foreach (var d in _window) { int c; if (d.TryGetValue(fg, out c)) n += c; } fps = n / (double)Math.Max(1, _window.Count); }

                string exe;
                if (fg == 0 || fps < MinFps || !IsGame(fg, fw, out exe)) { _candidate = 0; _candidateSecs = 0; return; }
                if (fg != _candidate) { _candidate = fg; _candidateSecs = 0; }
                if (++_candidateSecs < HoldSeconds) return;
                StartSession(fg, exe);
            }
            catch (Exception ex) { LastError = ex.Message; }
        }

        private void StartSession(uint pid, string exe)
        {
            _activePid = pid; _activeExe = exe; _goneSecs = 0; _candidate = 0;
            _activeHandle = OpenProcess(SYNCHRONIZE, false, pid);
            RememberSeen(exe);
            if (_onStart != null) _onStart((int)pid, exe);
        }

        private void EndSession()
        {
            string exe = _activeExe;
            _activePid = 0; _activeExe = null;
            if (_activeHandle != IntPtr.Zero) { CloseHandle(_activeHandle); _activeHandle = IntPtr.Zero; }
            if (_onEnd != null) _onEnd(exe);
        }

        private bool IsGame(uint pid, IntPtr hwnd, out string exe)
        {
            string path;
            ProcInfo(pid, out exe, out path);
            if (string.IsNullOrEmpty(exe) || ListContains(KeyNever, exe)) return false;
            if (ListContains(KeyAlways, exe)) return true;   // the user's pick beats the built-in list
            if (NotGames.Contains(exe)) return false;
            if (IsLibraryPath(path)) return true;
            return IsFullscreen(hwnd);
        }

        internal static bool IsLibraryPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string p = path.ToLowerInvariant();
            foreach (string part in LibraryParts) if (p.Contains(part)) return true;
            return false;
        }

        internal static bool CoversScreen(Rectangle win, Rectangle screen)
        {
            return win.Left <= screen.Left && win.Top <= screen.Top && win.Right >= screen.Right && win.Bottom >= screen.Bottom;
        }

        private static bool IsFullscreen(IntPtr hwnd)
        {
            RECT r;
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out r)) return false;
            Rectangle win = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
            return CoversScreen(win, Screen.FromHandle(hwnd).Bounds);
        }

        private static bool PidAlive(uint pid)
        {
            try { using (Process p = Process.GetProcessById((int)pid)) return !p.HasExited; }
            catch (ArgumentException) { return false; }   // no such process
            catch { return true; }                        // exists but can't be queried
        }

        private int _procInfoAt;

        private void ProcInfo(uint pid, out string exe, out string path)
        {
            // Windows reuses process ids: forget names after 30 s so a reused id is looked up again.
            int nowTick = Environment.TickCount;
            if (_procInfo.Count == 0 || unchecked((uint)(nowTick - _procInfoAt)) > 30000u) { _procInfo.Clear(); _procInfoAt = nowTick; }
            KeyValuePair<string, string> kv;
            if (_procInfo.TryGetValue(pid, out kv)) { exe = kv.Key; path = kv.Value; return; }
            exe = ""; path = "";
            IntPtr h = OpenProcess(QUERY_LIMITED, false, pid);
            if (h != IntPtr.Zero)
            {
                try
                {
                    var sb = new StringBuilder(1024);
                    int size = sb.Capacity;
                    if (QueryFullProcessImageNameW(h, 0, sb, ref size)) path = sb.ToString(0, size);
                }
                finally { CloseHandle(h); }
            }
            if (path.Length > 0) exe = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            else { try { using (Process p = Process.GetProcessById((int)pid)) exe = p.ProcessName.ToLowerInvariant(); } catch { } }
            if (_procInfo.Count > 256) _procInfo.Clear();
            _procInfo[pid] = new KeyValuePair<string, string>(exe, path);
        }

        // ---- exe lists in the ini ----

        public static List<string> GetList(AppSettings s, string key)
        {
            var l = new List<string>();
            foreach (string x in s.GetExtra(key, "").Split('|'))
            {
                string t = x.Trim().ToLowerInvariant();
                if (t.Length > 0 && !l.Contains(t)) l.Add(t);
            }
            return l;
        }

        public static void SetList(AppSettings s, string key, List<string> items)
        {
            s.SetExtra(key, string.Join("|", items.ToArray()));
        }

        private bool ListContains(string key, string exe) { return GetList(_settings, key).Contains(exe); }

        private void RememberSeen(string exe)
        {
            List<string> seen = GetList(_settings, KeySeen);
            seen.Remove(exe);
            seen.Insert(0, exe);
            while (seen.Count > 20) seen.RemoveAt(seen.Count - 1);
            SetList(_settings, KeySeen, seen);
        }

        /// <summary>Exe name from a file path, as the lists store it.</summary>
        public static string ExeId(string path) { return Path.GetFileNameWithoutExtension(path ?? "").ToLowerInvariant(); }

        public void Dispose()
        {
            if (_timer != null) StopTimer();
            if (_activeHandle != IntPtr.Zero) { CloseHandle(_activeHandle); _activeHandle = IntPtr.Zero; }
        }
    }
}
