using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Management;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace MHelper
{
    internal enum BiosState { Unknown, UpToDate, UpdateAvailable, LocalNewer, OtherModel }

    // One downloadable item from MSI's support page (BIOS or driver).
    internal sealed class MsiDownload
    {
        public string Category = "";
        public string Title = "";
        public string Version = "";
        public string Release = "";   // yyyy-mm-dd as MSI gives it
        public string Url = "";
        public string Os = "";
        public long SizeBytes;
    }

    internal sealed class UpdateCheckResult
    {
        public string Model = "";
        public string Slug = "";
        public string LocalBios = "";
        public string SupportUrl = "";
        public MsiDownload Bios;                 // null when MSI lists none
        public BiosState BiosState = BiosState.Unknown;
        public List<MsiDownload> Drivers = new List<MsiDownload>();
        public string DriversError;              // set when only the driver list failed
    }

    // Looks up the newest BIOS and drivers MSI lists for this laptop. Read-only: never downloads or installs.
    internal static class MsiUpdates
    {
        private const string Api = "https://www.msi.com/api/v1/product/support/panel?product=";
        private const string Chrome = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

        public static string LocalModel()
        {
            return WmiString("SELECT Model FROM Win32_ComputerSystem", "Model");
        }

        public static string LocalBiosVersion()
        {
            return WmiString("SELECT SMBIOSBIOSVersion FROM Win32_BIOS", "SMBIOSBIOSVersion");
        }

        private static string WmiString(string query, string prop)
        {
            try
            {
                using (var s = new ManagementObjectSearcher(query))
                using (ManagementObjectCollection col = s.Get())
                    foreach (ManagementBaseObject o in col)
                    {
                        object v = o[prop];
                        o.Dispose();
                        if (v != null) return v.ToString().Trim();
                    }
            }
            catch (Exception) { }
            return "";
        }

        // "Vector A18 HX A9WIG" -> "Vector-A18-HX-A9WIG"
        public static string Slug(string model)
        {
            if (model == null) return "";
            var sb = new StringBuilder();
            bool gap = false;
            foreach (char c in model.Trim())
            {
                if (char.IsWhiteSpace(c)) { gap = true; continue; }
                if (gap && sb.Length > 0) sb.Append('-');
                gap = false;
                if (c < 128 && (char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')) sb.Append(c);
            }
            return sb.ToString();
        }

        public static string SupportUrl(string slug)
        {
            return "https://www.msi.com/Laptop/" + slug + "/support";
        }

        // Network on the calling thread: call from a background thread. The result is never null;
        // error is null on success, otherwise a short message (the result still holds model/local BIOS/support URL).
        public static UpdateCheckResult Check(out string error)
        {
            error = null;
            var r = new UpdateCheckResult();
            r.Model = LocalModel();
            r.LocalBios = LocalBiosVersion();
            r.Slug = Slug(r.Model);
            if (r.Slug.Length == 0)
            {
                error = L.T("Could not read the laptop model.");
                return r;
            }
            r.SupportUrl = SupportUrl(r.Slug);

            string json;
            if (!Fetch(r.Slug, "bios", out json, out error)) return r;
            try
            {
                var biosList = ParseDownloads(json, "BIOS");
                foreach (MsiDownload d in biosList)
                    if (d.Title == "BIOS") { r.Bios = d; break; }
            }
            catch (Exception)
            {
                error = L.T("MSI sent an answer M-Helper could not read.");
                return r;
            }
            if (r.Bios == null)
            {
                error = L.F("MSI lists no BIOS for {0}.", r.Model);
                return r;
            }
            r.BiosState = CompareBios(r.LocalBios, r.Bios.Version);

            string djson, derr;
            if (Fetch(r.Slug, "driver", out djson, out derr))
            {
                try { r.Drivers = ParseDownloads(djson, null); }
                catch (Exception) { r.DriversError = L.T("MSI sent a driver list M-Helper could not read."); }
            }
            else r.DriversError = derr;
            return r;
        }

        // MSI's CDN sometimes refuses one request (HTTP 403) and lets the next one through: one more try after a pause.
        private static bool Fetch(string slug, string type, out string json, out string error)
        {
            int status;
            if (FetchOnce(slug, type, out json, out error, out status)) return true;
            if (status != 403) return false;
            System.Threading.Thread.Sleep(1500);
            return FetchOnce(slug, type, out json, out error, out status);
        }

        private static bool FetchOnce(string slug, string type, out string json, out string error, out int status)
        {
            json = null;
            error = null;
            status = 0;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create(Api + Uri.EscapeDataString(slug) + "&type=" + type);
                req.Method = "GET";
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                req.UserAgent = Chrome;
                req.Accept = "application/json, text/plain, */*";
                req.Headers["Accept-Language"] = "en-US,en;q=0.9";
                req.Referer = SupportUrl(slug);
                // MSI's CDN (Akamai) refuses requests that don't look like a browser; these headers are required.
                req.Headers["Sec-Fetch-Mode"] = "cors";
                req.Headers["Sec-Fetch-Site"] = "same-origin";
                req.Headers["Sec-Fetch-Dest"] = "empty";
                req.Headers["sec-ch-ua-platform"] = "\"Windows\"";
                req.Headers["Accept-Encoding"] = "gzip, deflate";
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    if (resp.ResponseUri == null || resp.ResponseUri.Scheme != Uri.UriSchemeHttps)
                    {
                        error = L.T("Could not reach MSI's website.");
                        return false;
                    }
                    using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        char[] cb = new char[4 * 1024 * 1024 + 1];   // the lists are well under 1 MB
                        int got = 0, n;
                        while (got < cb.Length && (n = rd.Read(cb, got, cb.Length - got)) > 0) got += n;
                        if (got >= cb.Length) { error = L.T("Could not reach MSI's website."); return false; }
                        json = new string(cb, 0, got);
                    }
                }
                return true;
            }
            catch (WebException ex)
            {
                var h = ex.Response as HttpWebResponse;
                if (h != null)
                    using (h)   // an undisposed error response keeps one of the two connections to the host
                    {
                        status = (int)h.StatusCode;
                        error = status == 404 ? L.T("MSI has no support page for this model.")
                              // 403 = MSI's CDN turned this connection away (VPNs, some networks); short: one line in the window
                              : status == 403 ? L.T("MSI blocked this connection (HTTP 403). Using a VPN?")
                              : L.F("MSI's website refused the request (HTTP {0}).", status);
                    }
                else if (ex.Status == WebExceptionStatus.Timeout)
                    error = L.T("MSI's website did not answer in time.");
                else
                    error = L.T("Could not reach MSI's website. Check your internet connection.");
            }
            catch (Exception)
            {
                error = L.T("Could not reach MSI's website.");
            }
            return false;
        }

        // Reads result.downloads.<group>[] items. onlyGroup == null reads every group (drivers).
        private static List<MsiDownload> ParseDownloads(string json, string onlyGroup)
        {
            var list = new List<MsiDownload>();
            var ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 8 * 1024 * 1024;
            var root = ser.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException();
            var result = Get(root, "result") as Dictionary<string, object>;
            if (result == null) throw new InvalidDataException();
            var downloads = Get(result, "downloads") as Dictionary<string, object>;
            if (downloads == null) return list;   // empty list: MSI has nothing for this type
            foreach (KeyValuePair<string, object> g in downloads)
            {
                if (onlyGroup != null && g.Key != onlyGroup) continue;
                var items = g.Value as IEnumerable;
                if (items == null || g.Value is string) continue;
                foreach (object o in items)
                {
                    var d = o as Dictionary<string, object>;
                    if (d == null) continue;
                    var m = new MsiDownload();
                    m.Category = g.Key;
                    m.Title = Str(d, "download_title");
                    m.Version = Str(d, "download_version");
                    m.Release = Str(d, "download_release");
                    m.Url = Str(d, "download_url");
                    m.Os = Str(d, "os");
                    long sz;
                    long.TryParse(Str(d, "download_size"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out sz);
                    m.SizeBytes = sz;
                    if (m.Title.Length > 0) list.Add(m);
                }
            }
            return list;
        }

        private static object Get(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v : null;
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v = Get(d, key);
            return v == null ? "" : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture).Trim();
        }

        // "E182LAMS.11B" vs "E182LAMS.11C": the part before '.' is the model code and must match; the
        // part after is compared as a base-36 number (versions skip letters, so 10A < 10E).
        internal static BiosState CompareBios(string local, string latest)
        {
            if (string.IsNullOrEmpty(local) || string.IsNullOrEmpty(latest)) return BiosState.Unknown;
            local = local.Trim();
            latest = latest.Trim();
            if (string.Equals(local, latest, StringComparison.OrdinalIgnoreCase)) return BiosState.UpToDate;
            int a = local.IndexOf('.'), b = latest.IndexOf('.');
            if (a <= 0 || b <= 0) return BiosState.Unknown;
            if (!string.Equals(local.Substring(0, a), latest.Substring(0, b), StringComparison.OrdinalIgnoreCase))
                return BiosState.OtherModel;
            string ls = local.Substring(a + 1), rs = latest.Substring(b + 1);
            if (ls.Length != rs.Length || ls.Length == 0) return BiosState.Unknown;
            long lv, rv;
            if (!Base36(ls, out lv) || !Base36(rs, out rv)) return BiosState.Unknown;
            if (lv < rv) return BiosState.UpdateAvailable;
            return lv > rv ? BiosState.LocalNewer : BiosState.UpToDate;
        }

        private static bool Base36(string s, out long v)
        {
            v = 0;
            foreach (char c in s.ToUpperInvariant())
            {
                int d;
                if (c >= '0' && c <= '9') d = c - '0';
                else if (c >= 'A' && c <= 'Z') d = 10 + (c - 'A');
                else return false;
                v = v * 36 + d;
            }
            return true;
        }
    }
}
