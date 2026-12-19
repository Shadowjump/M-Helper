// GPU Curve Lab launcher: find, download (on the user's click) and start the separate GPU Curve Lab app, and show
// what it has applied. M-Helper never writes the lab's curve and never changes the lab's files: it only reads
// %ProgramData%\GpuCurveLab\gpu-curve.txt (the same read-only contract as GpuTuning.CurveLabInUse).
//
// Download: the latest release of github.com/Shadowjump/GpuCurveLab, checked the way the lab's own updater checks its
// updates (GitHub hosts only, size, SHA-256 from GitHub's asset digest or the release notes, assembly name), saved as
// <M-Helper folder>\GpuCurveLab\GpuCurveLab.exe. M-Helper's own updater only touches its own file names, so it leaves
// that folder alone, and the lab updates itself in place from there.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using MHelper.Hardware;

namespace MHelper
{
    /// <summary>What the lab saved after its last Apply (gpu-curve.txt). Mv = 0: no lab curve applied; MemMhz can be set
    /// without one (memory overclock only).</summary>
    internal sealed class CurveLabState
    {
        public int Mv, Mhz, MemMhz;
        public bool Auto;   // the lab reapplies it at startup / wake
        public bool Applied { get { return Mv > 0 || MemMhz != 0; } }
    }

    internal sealed class CurveLabRelease
    {
        public Version Version;
        public string AssetUrl, Sha256;   // Sha256: lower-case hex
        public long Size;
    }

    internal static class CurveLabLink
    {
        public const string Repo = "Shadowjump/GpuCurveLab";
        public const string PageUrl = "https://github.com/" + Repo;
        private const string ExeName = "GpuCurveLab.exe";
        private const string AsmName = "GpuCurveLab";
        private const string TaskName = "GpuCurveLab Reapply";   // the lab's "Reapply at startup / wake" task

        private static string AppDir
        {
            get { return Path.GetDirectoryName(Path.GetFullPath(Assembly.GetExecutingAssembly().Location)); }
        }

        /// <summary>Where M-Helper puts a lab it downloads.</summary>
        public static string OwnCopyPath { get { return Path.Combine(AppDir, "GpuCurveLab", ExeName); } }

        // ---------- what the lab applied ----------

        public static CurveLabState ReadState()
        {
            try
            {
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"GpuCurveLab\gpu-curve.txt");
                if (!File.Exists(f)) return new CurveLabState();
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs)) return Parse(sr.ReadToEnd());
            }
            catch { return new CurveLabState(); }
        }

        /// <summary>The text of gpu-curve.txt; also what GpuTuning.CurveLabInUse decides by.</summary>
        public static CurveLabState Parse(string text)
        {
            var s = new CurveLabState();
            foreach (string line in text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                int i = line.IndexOf('=');
                if (i <= 0) continue;
                string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                bool b;
                if (k == "mv") int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.Mv);
                else if (k == "mhz") int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.Mhz);
                else if (k == "memmhz") int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.MemMhz);
                else if (k == "auto" && bool.TryParse(v, out b)) s.Auto = b;
            }
            if (s.Mv < 0) s.Mv = 0;
            return s;
        }

        /// <summary>One line for the card: what the lab saved after its last Apply, or that nothing is. From the file
        /// only, not read back from the GPU (after a restart with "reapplied" off, the GPU is back on stock).</summary>
        public static string StateText(CurveLabState s)
        {
            if (s == null || !s.Applied) return L.T("No lab curve applied. The GPU runs its stock curve.");
            string plus = s.MemMhz > 0 ? "+" : "";
            string t = s.Mv > 0 ? L.F("Lab curve: {0} MHz at {1} mV", s.Mhz, s.Mv) : L.F("Lab memory clock: {0}{1} MHz", plus, s.MemMhz);
            if (s.Mv > 0 && s.MemMhz != 0) t += " · " + L.F("memory {0}{1} MHz", plus, s.MemMhz);
            t += " · " + (s.Auto ? L.T("reapplied at startup") : L.T("not reapplied at startup"));
            return t;
        }

        // ---------- finding the lab ----------

        /// <summary>The lab exe to start: M-Helper's own copy (GpuCurveLab subfolder), else one put right next to
        /// M-Helper.exe by hand, else the one the lab's (admin-made) startup task points at.
        /// Null = not found. A running process's file is never used as a path to start: M-Helper runs elevated, and any
        /// unelevated program could be named GpuCurveLab. Every candidate must be a real GpuCurveLab assembly.</summary>
        public static string FindExe()
        {
            // In order, and the startup-task lookup (runs schtasks) only when the first two are missing.
            if (IsLab(OwnCopyPath)) return OwnCopyPath;
            string next = Path.Combine(AppDir, ExeName);
            if (IsLab(next)) return next;
            string task = TaskExe();
            return IsLab(task) && TaskTargetIsAdminOnly(task) ? task : null;
        }

        // M-Helper runs elevated: a path read from a scheduled task is only started when nobody but admins can change
        // the file or its folder (anyone can register a task with this name and point it at their own exe).
        private static bool TaskTargetIsAdminOnly(string exe)
        {
            try
            {
                if (!StartupTask.IsDirectoryAdminOnlyWritable(Path.GetDirectoryName(exe))) return false;
                return StartupTask.HasOnlyAdminWriteAces(File.GetAccessControl(exe));
            }
            catch { return false; }
        }

        private static bool IsLab(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
                if (!string.Equals(Path.GetFileName(path), ExeName, StringComparison.OrdinalIgnoreCase)) return false;
                if (AppSettings.IsReparsePointOrSymlink(path)) return false;
                return string.Equals(AssemblyName.GetAssemblyName(path).Name, AsmName, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static Version FileVersion(string path)
        {
            try { return AssemblyName.GetAssemblyName(path).Version; } catch { return null; }
        }

        private static string TaskExe()
        {
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/Query /TN \"" + TaskName + "\" /XML")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    // Both pipes drained in the background, so the 10 s timeout is real and a full pipe cannot block.
                    System.Threading.Tasks.Task<string> so = p.StandardOutput.ReadToEndAsync();
                    System.Threading.Tasks.Task<string> se = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(10000)) { try { p.Kill(); } catch { } return null; }
                    if (p.ExitCode != 0 || !so.Wait(2000)) return null;
                    string xml = so.Result;
                    // The lab registers it to run elevated; a task that doesn't is not the lab's.
                    if (xml.IndexOf("<RunLevel>HighestAvailable</RunLevel>", StringComparison.OrdinalIgnoreCase) < 0) return null;
                    int a = xml.IndexOf("<Command>", StringComparison.OrdinalIgnoreCase), b = xml.IndexOf("</Command>", StringComparison.OrdinalIgnoreCase);
                    if (a < 0 || b < a) return null;
                    return xml.Substring(a + 9, b - a - 9).Replace("&amp;", "&").Replace("&quot;", "\"").Replace("&apos;", "'")
                              .Replace("&lt;", "<").Replace("&gt;", ">").Trim().Trim('"');
                }
            }
            catch { return null; }
        }

        /// <summary>"Run on Startup" copies M-Helper into Program Files: bring the lab from the release zip along
        /// (sourceDir\GpuCurveLab\GpuCurveLab.exe -> targetDir\GpuCurveLab\), unless the target already has the same
        /// or a newer lab (it updates itself there). Best effort: a running or missing lab is simply skipped.</summary>
        public static void CopyBundledTo(string sourceDir, string targetDir, Action<string> protect)
        {
            try
            {
                string src = Path.Combine(sourceDir, "GpuCurveLab", ExeName);
                string dstDir = Path.Combine(targetDir, "GpuCurveLab"), dst = Path.Combine(dstDir, ExeName);
                if (string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) return;
                if (!IsLab(src)) return;
                if (AppSettings.IsReparsePointOrSymlink(dstDir) || AppSettings.IsReparsePointOrSymlink(dst)) return;
                Version have = File.Exists(dst) ? FileVersion(dst) : null, bring = FileVersion(src);
                if (have != null && bring != null && have >= bring) return;
                Directory.CreateDirectory(dstDir);
                File.Copy(src, dst, true);
                if (protect != null) protect(dst);
            }
            catch { }
        }

        // ---------- starting it ----------

        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);

        /// <summary>Brings an open lab window to the front (only focuses it, never starts its file), else starts exe,
        /// which must come from FindExe or Download. Throws with a readable message.</summary>
        public static void Open(string exe)
        {
            foreach (Process p in Process.GetProcessesByName(AsmName))
                using (p)
                {
                    IntPtr h = p.MainWindowHandle;
                    if (h == IntPtr.Zero) continue;   // a startup / wake reapply run has no window
                    if (IsIconic(h)) ShowWindow(h, 9);   // SW_RESTORE
                    SetForegroundWindow(h);
                    return;
                }
            // Checked again right before starting it elevated: the file may have changed since FindExe / Download.
            if (!IsLab(exe)) throw new InvalidOperationException(L.T("the file is not GPU Curve Lab"));
            using (Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = false })) { }
        }

        // ---------- downloading it ----------

        private static HttpWebRequest Request(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "M-Helper-CurveLab";
            r.Accept = "application/vnd.github+json";
            r.Timeout = 15000; r.ReadWriteTimeout = 30000;
            return r;
        }

        /// <summary>The latest release with an exe we can verify; null if there is none. Throws on network errors.</summary>
        public static CurveLabRelease Latest()
        {
            string json;
            using (WebResponse resp = Request("https://api.github.com/repos/" + Repo + "/releases/latest").GetResponse())
            {
                Uri ru = resp.ResponseUri;
                if (ru == null || ru.Scheme != Uri.UriSchemeHttps || !string.Equals(ru.Host, "api.github.com", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(L.T("the release check was redirected away from GitHub"));
                using (var sr = new StreamReader(resp.GetResponseStream()))
                {
                    char[] cb = new char[1024 * 1024 + 1];   // a release JSON is a few KB: cap it at 1 MB
                    int got = 0, n;
                    while (got < cb.Length && (n = sr.Read(cb, got, cb.Length - got)) > 0) got += n;
                    if (got >= cb.Length) throw new InvalidOperationException(L.T("the release information is too large"));
                    json = new string(cb, 0, got);
                }
            }
            var rel = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            if (rel == null || Bool(rel, "draft") || Bool(rel, "prerelease")) return null;
            Version v;
            string tag = Str(rel, "tag_name");
            if (string.IsNullOrEmpty(tag) || !Version.TryParse(tag.TrimStart('v', 'V'), out v)) return null;
            var info = new CurveLabRelease { Version = Norm(v) };
            var assets = rel.ContainsKey("assets") ? rel["assets"] as IEnumerable : null;
            if (assets != null)
                foreach (object o in assets)
                {
                    var a = o as Dictionary<string, object>;
                    if (a == null || !string.Equals(Str(a, "name"), ExeName, StringComparison.OrdinalIgnoreCase)) continue;
                    string au = Str(a, "browser_download_url");
                    info.AssetUrl = SafeUrl(au) ? au : null;
                    object size; if (a.TryGetValue("size", out size)) info.Size = Convert.ToInt64(size, CultureInfo.InvariantCulture);
                    string d = Str(a, "digest");   // "sha256:<hex>" on assets GitHub hashed itself
                    if (d != null && d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) info.Sha256 = d.Substring(7).ToLowerInvariant();
                }
            if (info.Sha256 == null)
            {
                Match m = Regex.Match(Str(rel, "body") ?? "", @"SHA-?256[^\n]*?\b([0-9A-Fa-f]{64})\b");
                if (m.Success) info.Sha256 = m.Groups[1].Value.ToLowerInvariant();
            }
            return info.AssetUrl == null || info.Sha256 == null ? null : info;
        }

        /// <summary>Downloads, verifies and puts the exe at OwnCopyPath. progress(0..100) on the calling thread.
        /// Returns the exe path; throws with a readable message and leaves no partial file.</summary>
        public static string Download(CurveLabRelease r, Action<int> progress)
        {
            string exe = OwnCopyPath, dir = Path.GetDirectoryName(exe), tmp = exe + ".download";
            if (Directory.Exists(dir) && AppSettings.IsReparsePointOrSymlink(dir)) throw new InvalidOperationException(L.T("the GpuCurveLab folder is a link"));
            Directory.CreateDirectory(dir);
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            try
            {
                HttpWebRequest req = Request(r.AssetUrl); req.Accept = "application/octet-stream";
                using (WebResponse resp = req.GetResponse())
                {
                    // GitHub sends the file from its CDN: the final address must still be GitHub's.
                    if (!SafeUrl(resp.ResponseUri.AbsoluteUri)) throw new InvalidOperationException(L.T("the download was redirected away from GitHub"));
                    using (Stream src = resp.GetResponseStream())
                    using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        long total = r.Size > 0 ? r.Size : resp.ContentLength, done = 0;
                        byte[] buf = new byte[65536]; int n, last = -1;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            dst.Write(buf, 0, n); done += n;
                            if (done > 64L * 1024 * 1024) throw new InvalidOperationException(L.T("the download is far larger than the app"));
                            int pct = total > 0 ? (int)Math.Min(100, done * 100 / total) : 0;
                            if (pct != last) { last = pct; if (progress != null) progress(pct); }
                        }
                    }
                }
                if (r.Size > 0 && new FileInfo(tmp).Length != r.Size) throw new InvalidOperationException(L.T("the download is incomplete"));
                string hash;
                using (SHA256 sha = SHA256.Create()) using (FileStream f = File.OpenRead(tmp))
                    hash = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                if (hash != r.Sha256) throw new InvalidOperationException(L.T("the download does not match the release's SHA-256"));
                AssemblyName an = AssemblyName.GetAssemblyName(tmp);
                if (!string.Equals(an.Name, AsmName, StringComparison.OrdinalIgnoreCase) || Norm(an.Version) != r.Version)
                    throw new InvalidOperationException(L.T("the downloaded file is not GPU Curve Lab"));
                if (AppSettings.IsReparsePointOrSymlink(exe) || AppSettings.IsReparsePointOrSymlink(tmp))
                    throw new InvalidOperationException(L.T("the GpuCurveLab folder is a link"));
                // Replace an older copy of ours (the lab may have been running from it: then it can only be renamed).
                // The old copy is deleted only after the new one is in place, and put back if that fails.
                string old = null;
                if (File.Exists(exe))
                {
                    old = exe + ".old";
                    try { if (File.Exists(old)) File.Delete(old); } catch { old = exe + "." + DateTime.Now.Ticks + ".old"; }
                    File.Move(exe, old);
                }
                try { File.Move(tmp, exe); }
                catch
                {
                    if (old != null) try { if (!File.Exists(exe)) File.Move(old, exe); } catch { }
                    throw;
                }
                if (old != null) try { File.Delete(old); } catch { }
                // M-Helper in Program Files (Run on Startup): keep the lab there admin-only too.
                try { if (StartupTask.IsDirectoryAdminOnlyWritable(dir)) StartupTask.ApplyProtectedFileAcl(exe); } catch { }
                return exe;
            }
            catch { try { File.Delete(tmp); } catch { } throw; }
        }

        private static Version Norm(Version v)
        {
            return v == null ? new Version(0, 0, 0, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
        }

        /// <summary>https on github.com or its githubusercontent.com download hosts; nothing odd in the string.</summary>
        private static bool SafeUrl(string url)
        {
            Uri u;
            if (string.IsNullOrEmpty(url) || url.Length > 2000 || !Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            foreach (char c in url) if (c <= ' ' || c == '"' || c == '\\' || c == '<' || c == '>' || c == '^' || c == '|' || c == '`' || c == 127) return false;
            if (u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || !string.IsNullOrEmpty(u.UserInfo)) return false;
            string h = u.Host.ToLowerInvariant();
            return h == "github.com" || h.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
        }

        private static string Str(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) ? o as string : null; }
        private static bool Bool(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) && o is bool && (bool)o; }
    }
}
