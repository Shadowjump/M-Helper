using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using MHelper.Hardware;

namespace MHelper
{
    /// <summary>
    /// Self-update from the GitHub release. Runs elevated, so nothing is staged in a user-writable place:
    /// the zip is downloaded into memory, only known file names are extracted, and they are written straight
    /// into the exe's own folder (as *.new, then swapped in; the replaced files become *.old and are deleted
    /// on the next start). The tag comes from the /releases/latest redirect, the asset URL is built locally.
    /// </summary>
    internal static class Updater
    {
        private const string RepoUrl = "https://github.com/Shadowjump/M-Helper";
        private const string TagUrlPrefix = RepoUrl + "/releases/tag/";
        private const string ZipName = "M-Helper-win-x64.zip";
        private const long MaxZipBytes = 16L * 1024L * 1024L;
        private const long MaxEntryBytes = 16L * 1024L * 1024L;
        public const string RestartArg = "--after-update";

        private const string ExeName = "M-Helper.exe";
        private static readonly string[] AllowedFiles =
        {
            ExeName, "RyzenSMU.bin", "IntelMSR.bin", "IntelMCHBAR.bin",
            "README.md", "USER_GUIDE.md", "THIRD_PARTY_NOTICES.md", "LICENSE",
            "OFL-orbitron.txt", "OFL-tomorrow.txt"
        };

        /// <summary>Set by Program.Main when this process was started by an update.</summary>
        public static bool JustUpdated;

        public static Version CurrentVersion
        {
            get
            {
                Version v = Assembly.GetExecutingAssembly().GetName().Version;
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }

        /// <summary>The running version as shown in the header and the tray tooltip. A test build has a 4th number: v1.0.49.1.</summary>
        public static string VersionText
        {
            get
            {
                Version v = Assembly.GetExecutingAssembly().GetName().Version;
                return "v" + (v.Revision > 0 ? v.ToString(4) : v.ToString(3));
            }
        }

        private static string AppDir
        {
            get { return Path.GetDirectoryName(Path.GetFullPath(Assembly.GetExecutingAssembly().Location)); }
        }

        private static HttpWebRequest CreateRequest(string url, bool followRedirects)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "M-Helper-Updater";
            req.AllowAutoRedirect = followRedirects;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 20000;
            return req;
        }

        /// <summary>An HTTP error carries an open response: close it, or it holds one of the two connections to the host.</summary>
        private static void DisposeErrorResponse(Exception ex)
        {
            var we = ex as WebException;
            if (we != null && we.Response != null) { try { we.Response.Dispose(); } catch { } }
        }

        /// <summary>Latest release tag (e.g. "v1.0.6") via the /releases/latest redirect: no JSON, no API rate limit.</summary>
        public static bool TryGetLatest(out string tag, out Version version, out string error)
        {
            tag = null;
            version = null;
            error = null;
            try
            {
                HttpWebRequest req = CreateRequest(RepoUrl + "/releases/latest", false);
                req.Method = "HEAD";
                string location;
                using (var resp = (HttpWebResponse)req.GetResponse())
                    location = resp.Headers["Location"];

                if (string.IsNullOrEmpty(location) || !location.StartsWith(TagUrlPrefix, StringComparison.Ordinal))
                {
                    error = L.T("GitHub did not report a latest release.");
                    return false;
                }
                string t = location.Substring(TagUrlPrefix.Length);
                Version v;
                if (!TryParseTag(t, out v))
                {
                    error = L.F("Unexpected release tag '{0}'.", t);
                    return false;
                }
                tag = t;
                version = v;
                return true;
            }
            catch (Exception ex)
            {
                DisposeErrorResponse(ex);
                error = L.F("Could not reach GitHub ({0})", ex.Message);
                return false;
            }
        }

        internal static bool TryParseTag(string tag, out Version version)
        {
            version = null;
            Match m = Regex.Match(tag ?? "", @"^v(\d{1,4})\.(\d{1,4})\.(\d{1,4})$");
            if (!m.Success) return false;
            version = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
            return true;
        }

        private static byte[] ReadAllCapped(Stream s, long cap)
        {
            using (var ms = new MemoryStream())
            {
                byte[] buf = new byte[32768];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    if (ms.Length + n > cap) throw new InvalidDataException(L.T("Download is larger than expected."));
                    ms.Write(buf, 0, n);
                }
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Downloads the release zip for <paramref name="tag"/> and swaps its files into the app folder.
        /// Returns null on success (the new exe is in place and ready to start), else an error message.
        /// </summary>
        public static string DownloadAndInstall(string tag, out string newExePath)
        {
            newExePath = null;
            Version target;
            if (!TryParseTag(tag, out target)) return L.T("Invalid release tag.");
            if (target <= CurrentVersion) return L.T("Already up to date.");

            string dir = AppDir;
            if (AppSettings.IsReparsePointOrSymlink(dir)) return L.T("Refusing to update inside a junction / symlink folder.");

            // 1. Download into memory.
            byte[] zipBytes;
            try
            {
                HttpWebRequest req = CreateRequest(RepoUrl + "/releases/download/" + tag + "/" + ZipName, true);
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    // GitHub redirects to its download host: never accept a hop that ends on plain http.
                    if (resp.ResponseUri == null || resp.ResponseUri.Scheme != Uri.UriSchemeHttps)
                        throw new InvalidDataException(L.T("The download link is not secure (not HTTPS)."));
                    // ...and that stays on GitHub (github.com or its *.githubusercontent.com download hosts).
                    string host = resp.ResponseUri.Host.ToLowerInvariant();
                    if (host != "github.com" && !host.EndsWith(".githubusercontent.com", StringComparison.Ordinal))
                        throw new InvalidDataException(L.T("The download was redirected away from GitHub."));
                    using (Stream rs = resp.GetResponseStream())
                        zipBytes = ReadAllCapped(rs, MaxZipBytes);
                }
            }
            catch (Exception ex)
            {
                DisposeErrorResponse(ex);
                return L.F("Download failed ({0})", ex.Message);
            }

            // 2. Extract only known flat file names, in memory.
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var ms = new MemoryStream(zipBytes))
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry e in zip.Entries)
                    {
                        string name = e.FullName;
                        if (name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0) continue;
                        if (Array.IndexOf(AllowedFiles, name) < 0) continue;
                        if (e.Length > MaxEntryBytes) return L.F("Release file {0} is too large.", name);
                        using (Stream es = e.Open())
                            files[name] = ReadAllCapped(es, MaxEntryBytes);
                    }
                }
            }
            catch (Exception ex)
            {
                return L.F("Downloaded zip is damaged ({0})", ex.Message);
            }
            if (!files.ContainsKey(ExeName)) return L.T("The release zip has no M-Helper.exe.");

            bool protectedDir = StartupTask.IsDirectoryAdminOnlyWritable(dir);
            var staged = new List<string>();
            try
            {
                // 3. Stage as *.new (admin-only ACL in a protected folder), then check the new exe's version.
                foreach (KeyValuePair<string, byte[]> f in files)
                {
                    string newPath = Path.Combine(dir, f.Key + ".new");
                    if (AppSettings.IsReparsePointOrSymlink(newPath) || AppSettings.IsReparsePointOrSymlink(Path.Combine(dir, f.Key)))
                        throw new IOException(L.F("Refusing to write over a symlink ({0}).", f.Key));
                    if (File.Exists(newPath)) File.Delete(newPath);
                    File.WriteAllBytes(newPath, f.Value);
                    staged.Add(f.Key);
                    if (protectedDir) StartupTask.ApplyProtectedFileAcl(newPath);
                }

                FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(Path.Combine(dir, ExeName + ".new"));
                var newVer = new Version(fvi.FileMajorPart, fvi.FileMinorPart, fvi.FileBuildPart);
                if (newVer != target)
                    throw new InvalidDataException(L.F("Downloaded M-Helper.exe is v{0}, expected {1}.", newVer, tag));
                if (!string.Equals(System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(dir, ExeName + ".new")).Name, "M-Helper", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(L.T("The downloaded file is not M-Helper."));
            }
            catch (Exception ex)
            {
                DeleteStaged(dir, staged);
                return L.F("Update not installed: {0}", ex.Message);
            }

            // 4. Swap: current -> *.old (a running exe may be renamed), *.new -> current. Roll back on failure.
            var swapped = new List<string>();   // files moved to *.old in this run (rolled back even if *.new -> cur then failed)
            try
            {
                foreach (string name in staged)
                {
                    string cur = Path.Combine(dir, name);
                    string old = cur + ".old";
                    if (AppSettings.IsReparsePointOrSymlink(old)) throw new IOException(L.F("Refusing to write over a symlink ({0}).", name + ".old"));
                    if (File.Exists(old)) File.Delete(old);
                    if (File.Exists(cur)) { File.Move(cur, old); swapped.Add(name); }
                    File.Move(cur + ".new", cur);
                }
            }
            catch (Exception ex)
            {
                foreach (string name in swapped)
                {
                    string cur = Path.Combine(dir, name);
                    try
                    {
                        if (File.Exists(cur + ".old"))
                        {
                            File.Delete(cur);
                            File.Move(cur + ".old", cur);
                        }
                    }
                    catch { }
                }
                try
                {
                    string curExe = Path.Combine(dir, ExeName);
                    if (!File.Exists(curExe) && File.Exists(curExe + ".old")) File.Move(curExe + ".old", curExe);
                }
                catch { }
                DeleteStaged(dir, staged);
                return L.F("Update not installed: {0}", ex.Message);
            }

            newExePath = Path.Combine(dir, ExeName);
            return null;
        }

        private static void DeleteStaged(string dir, List<string> names)
        {
            foreach (string name in names)
            {
                try { File.Delete(Path.Combine(dir, name + ".new")); } catch { }
            }
        }

        /// <summary>Deletes *.old / leftover *.new files from a previous update (best effort).</summary>
        public static void CleanupLeftovers()
        {
            try
            {
                string dir = AppDir;
                foreach (string name in AllowedFiles)
                {
                    foreach (string ext in new[] { ".old", ".new" })
                    {
                        string p = Path.Combine(dir, name + ext);
                        try { if (File.Exists(p) && !AppSettings.IsReparsePointOrSymlink(p)) File.Delete(p); } catch { }
                    }
                }
            }
            catch { }
        }
    }
}
