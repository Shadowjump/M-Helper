// Crash log: why did M-Helper vanish from the tray?
//
// An exception on a background thread ends a .NET Framework app at once, with no window: the tray icon just goes.
// This writes such errors (and UI-thread errors, which still show the usual Continue / Quit dialog) to
// M-Helper-crash.log next to the settings file in use, and the hardware report shows the last one.
// A run that ended without closing normally and without a .NET error (killed, power loss, a native crash, a Windows
// crash) is noted at the next start through a small marker file that a normal exit removes.
//
// The log sits where m-helper.ini sits: the admin-only C:\Program Files\M-Helper, or the portable folder the user
// chose. It is only written when that folder is admin-only (or is the portable folder) and neither the folder nor
// the file is a link, since M-Helper runs as administrator. User name, profile path and computer name are replaced
// before writing, like in the hardware report. Size is capped (oldest entries dropped).
using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    internal static class CrashLog
    {
        public const string FileName = "M-Helper-crash.log";
        private const string MarkerName = "M-Helper.running";
        private const int MaxBytes = 64 * 1024;
        private const string EntryStart = "=== ";

        private const int MaxReadBytes = 256 * 1024;   // a bigger file was not written by us: not read, started over

        private static int _installed;
        [ThreadStatic] private static bool _writing;   // per thread: an error while logging an error; other threads wait on Gate
        private static readonly object Gate = new object();
        // The marker this run wrote. Portable mode can be switched on or off while running, which moves LogDirectory():
        // the clean exit must remove this file, not one in the new folder.
        private static string _markerPath;
        private static bool _markerPortable;

        /// <summary>
        /// GUI process only, before the first window is created: catches UI-thread and background-thread errors,
        /// notes an earlier run that ended without closing, and marks this run as running.
        /// </summary>
        public static void Install()
        {
            if (Interlocked.Exchange(ref _installed, 1) != 0) return;
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += OnThreadException;
            }
            catch { }   // a window already exists: UI errors keep the default dialog, still not logged
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            try { CheckPreviousRun(); } catch { }
        }

        /// <summary>A normal exit (Quit, update / language restart, Windows shutdown): the next start finds no marker.</summary>
        public static void MarkCleanExit()
        {
            try
            {
                string marker = _markerPath;
                bool portable = _markerPortable;
                if (marker == null)
                {
                    string dir = LogDirectory();
                    if (dir == null) return;
                    marker = Path.Combine(dir, MarkerName);
                    portable = IsPortableFolder;
                }
                if (File.Exists(marker) && !IsUnsafeFile(marker, portable)) File.Delete(marker);
                _markerPath = null;
            }
            catch { }
        }

        /// <summary>Another program closed M-Helper's window (taskkill without /F, an installer): a normal exit, but not the user's.</summary>
        public static void NoteClosedFromOutside()
        {
            try
            {
                AppendEntry("closed by another program",
                    "Windows asked M-Helper to close (taskkill without /F, Task Manager's End task on the window, an installer " +
                    "or another tool), not the Quit button, an update or a Windows shutdown.");
            }
            catch { }
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            Write("UI thread (M-Helper asked to continue or quit)", e.Exception);
            // The dialog WinForms shows without a handler: Continue keeps running, Quit closes M-Helper.
            try
            {
                using (var dlg = new ThreadExceptionDialog(e.Exception))
                {
                    if (dlg.ShowDialog() == DialogResult.Abort)
                    {
                        MarkCleanExit();
                        Application.Exit();
                    }
                }
            }
            catch { }
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            Write(e.IsTerminating ? "background thread (M-Helper closed)" : "background thread", e.ExceptionObject as Exception);
            if (e.IsTerminating) MarkCleanExit();   // logged here: the next start must not report it a second time
        }

        // ---- the previous run ----

        private static void CheckPreviousRun()
        {
            string dir = LogDirectory();
            if (dir == null) return;
            string marker = Path.Combine(dir, MarkerName);
            if (File.Exists(marker) && !IsUnsafeFile(marker))
            {
                string started = "";
                try { started = (ReadCapped(marker, 4096) ?? "").Trim(); } catch { }
                if (started.Length > 80) started = started.Substring(0, 80);
                AppendEntry("previous run did not close normally",
                    "M-Helper " + (started.Length > 0 ? "(" + started + ") " : "") +
                    "ended without closing normally and without a .NET error: ended from Task Manager or another program, " +
                    "power loss, a Windows crash or a native crash.");
            }
            WriteSmallFile(marker, "started " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) +
                ", v" + Version());
            _markerPortable = IsPortableFolder;
            _markerPath = marker;
        }

        // ---- writing ----

        public static void Write(string where, Exception ex)
        {
            if (_writing) return;   // an error while logging an error on this thread
            _writing = true;
            try
            {
                string text = ex != null ? ex.ToString() : "(no exception object)";
                AppendEntry(where + " | thread: " + ThreadLabel(), text);
            }
            catch { }
            finally { _writing = false; }
        }

        private static void AppendEntry(string where, string body)
        {
            string dir = LogDirectory();
            if (dir == null) return;
            string path = Path.Combine(dir, FileName);
            var sb = new StringBuilder();
            sb.Append(EntryStart).Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
              .Append(" | M-Helper ").Append(Version())
              .Append(" | Windows ").Append(WindowsBuild()).AppendLine();
            sb.Append("Where: ").AppendLine(where);
            sb.AppendLine(body);
            sb.AppendLine();
            string entry = Redact(sb.ToString());

            lock (Gate)
            {
                string old = "";
                try { if (File.Exists(path)) old = ReadCapped(path, MaxReadBytes) ?? ""; } catch { old = ""; }
                string all = old + entry;
                if (Encoding.UTF8.GetByteCount(all) > MaxBytes)
                {
                    // Keep the newest entries that fit in half the cap (whole entries only).
                    int cut = all.Length - MaxBytes / 2;
                    int next = cut > 0 ? all.IndexOf("\n" + EntryStart, cut, StringComparison.Ordinal) : -1;
                    while (next >= 0 && !IsHeaderAt(all, next + 1))
                        next = all.IndexOf("\n" + EntryStart, next + 1, StringComparison.Ordinal);
                    all = next >= 0 ? all.Substring(next + 1) : entry;
                }
                WriteSmallFile(path, all);
            }
        }

        private static void WriteSmallFile(string path, string text)
        {
            if (File.Exists(path) && IsUnsafeFile(path)) return;
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        /// <summary>
        /// A link we must not write through. In a portable folder only real links count (cloud-synced files carry
        /// the reparse flag too); in Program Files any reparse point does, like for m-helper.ini.
        /// </summary>
        private static bool IsUnsafeFile(string path) { return IsUnsafeFile(path, IsPortableFolder); }

        private static bool IsUnsafeFile(string path, bool portable)
        {
            return portable ? AppSettings.IsLinkReparsePoint(path) : AppSettings.IsReparsePointOrSymlink(path);
        }

        /// <summary>The file's text; null when it is a link we must not follow or bigger than maxBytes.</summary>
        private static string ReadCapped(string path, int maxBytes)
        {
            if (IsUnsafeFile(path)) return null;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (fs.Length > maxBytes) return null;
                using (var r = new StreamReader(fs, Encoding.UTF8)) return r.ReadToEnd();
            }
        }

        private static bool IsPortableFolder
        {
            get { return AppSettings.PortableFilePresent && !AppSettings.RunsFromProtectedDir; }
        }

        /// <summary>The settings folder in use, when it is safe for an admin process to write there; else null.</summary>
        internal static string LogDirectory()
        {
            try
            {
                string dir = Path.GetDirectoryName(AppSettings.ActiveSettingsPath);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
                if (IsPortableFolder)
                    return AppSettings.IsLinkReparsePoint(dir) ? null : dir;   // the folder the user chose for portable mode
                if (AppSettings.IsReparsePointOrSymlink(dir)) return null;
                return StartupTask.IsDirectoryAdminOnlyWritable(dir) ? dir : null;
            }
            catch { return null; }
        }

        // ---- reading (hardware report) ----

        /// <summary>One line for the report: when and what the newest entry was, or why there is none.</summary>
        public static string DescribeLast(out string lastEntry)
        {
            lastEntry = null;
            string dir = LogDirectory();
            if (dir == null) return "not kept (settings folder missing or not protected)";
            string path = Path.Combine(dir, FileName);
            if (!File.Exists(path)) return "none";
            string all;
            try { all = ReadCapped(path, MaxReadBytes); }
            catch (Exception ex) { return "unreadable (" + ex.Message + ")"; }
            if (all == null) return "not read (a link, or bigger than " + (MaxReadBytes / 1024) + " KB)";
            // "=== " inside an exception message is not an entry header.
            int start = -1, count = 0;
            for (int i = all.IndexOf(EntryStart, StringComparison.Ordinal); i >= 0; i = all.IndexOf(EntryStart, i + 1, StringComparison.Ordinal))
                if (IsHeaderAt(all, i)) { count++; start = i; }
            if (start < 0) return "none";
            lastEntry = all.Substring(start).TrimEnd();
            string[] lines = lastEntry.Split('\n');
            string head = lines[0].Substring(EntryStart.Length).Trim();
            string what = lines.Length > 2 ? lines[2].Trim() : "";
            if (what.Length > 160) what = what.Substring(0, 160) + "...";
            return head + " | " + what + " (" + count + (count == 1 ? " entry" : " entries") + " in " + FileName + ")";
        }

        // ---- helpers ----

        /// <summary>An entry header: "=== yyyy-MM-dd HH:mm:ss | M-Helper " at the start of a line.</summary>
        private static bool IsHeaderAt(string all, int i)
        {
            if (i < 0 || (i > 0 && all[i - 1] != '\n')) return false;
            const string Stamp = "yyyy-MM-dd HH:mm:ss";
            int p = i + EntryStart.Length;
            if (p + Stamp.Length + 12 > all.Length) return false;
            DateTime ignored;
            return DateTime.TryParseExact(all.Substring(p, Stamp.Length), Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out ignored)
                && string.CompareOrdinal(all, p + Stamp.Length, " | M-Helper ", 0, 12) == 0;
        }

        private static string ThreadLabel()
        {
            Thread t = Thread.CurrentThread;
            string name = string.IsNullOrEmpty(t.Name) ? "unnamed" : t.Name;
            return name + " #" + t.ManagedThreadId + (t.IsThreadPoolThread ? " (pool)" : "") + (t.IsBackground ? " (background)" : "");
        }

        /// <summary>"10.0.26100.4652" from the registry (Environment.OSVersion can report 6.2 without an OS manifest).</summary>
        private static string WindowsBuild()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        object build = k.GetValue("CurrentBuildNumber"), ubr = k.GetValue("UBR");
                        if (build != null) return "10.0." + build + (ubr != null ? "." + ubr : "");
                    }
                }
            }
            catch { }
            return Environment.OSVersion.Version.ToString();
        }

        private static string Version()
        {
            try { return typeof(CrashLog).Assembly.GetName().Version.ToString(); }
            catch { return "?"; }
        }

        /// <summary>Removes the user name, profile path and computer name (stack traces and messages can hold paths).</summary>
        internal static string Redact(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            try
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(profile)) s = ReplaceIgnoreCase(s, profile, "%USERPROFILE%");
                string user = Environment.UserName;
                if (!string.IsNullOrEmpty(user) && user.Length >= 3) s = ReplaceIgnoreCase(s, user, "<user>");
                string pc = Environment.MachineName;
                if (!string.IsNullOrEmpty(pc) && pc.Length >= 3) s = ReplaceIgnoreCase(s, pc, "<computer>");
            }
            catch { }
            return s;
        }

        private static string ReplaceIgnoreCase(string s, string find, string with)
        {
            var sb = new StringBuilder();
            int pos = 0;
            while (true)
            {
                int i = s.IndexOf(find, pos, StringComparison.OrdinalIgnoreCase);
                if (i < 0) break;
                sb.Append(s, pos, i - pos).Append(with);
                pos = i + find.Length;
            }
            return sb.Append(s, pos, s.Length - pos).ToString();
        }
    }
}
