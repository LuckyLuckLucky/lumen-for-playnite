using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    /// <summary>
    /// 1.5-7: "a newer Lumen is out" - the project's latest public GitHub release vs the installed version.
    /// Anonymous API, at most once per 24 h with an ETag (304 = no new request counted), last answer kept offline.
    /// Toast once per new version (setting "Update notifications") + row on the About page. Link only - nothing is downloaded.
    /// </summary>
    internal static class LumenUpdate
    {
        internal const string Repo = "LuckyLuckLucky/lumen-for-playnite";

        internal class State { public string Tag { get; set; } public string Url { get; set; } public string Date { get; set; } public string Etag { get; set; } public string Checked { get; set; } public string Notified { get; set; } }

        private static State state;
        private static string file;
        private static readonly JavaScriptSerializer json = new JavaScriptSerializer();

        private static State Load(string dataDir)
        {
            if (state != null) return state;
            file = Path.Combine(dataDir ?? MoreData.DataDir ?? "", "lumen-update.json");
            try { state = File.Exists(file) ? json.Deserialize<State>(File.ReadAllText(file)) : null; } catch { }
            return state = state ?? new State();
        }

        /// <summary>Newer public version, or null (from the last check, no network).</summary>
        internal static State Available()
        {
            var s = Load(null);
            return s.Tag != null && Recompilations.CompareVersions(s.Tag, HubPanels.Version) > 0 ? s : null;
        }

        internal static void Check(Reporter rep, string dataDir)
        {
            var s = Load(dataDir);
            if (DateTime.TryParseExact(s.Checked, "yyyyMMddHH", null, System.Globalization.DateTimeStyles.None, out var last) && (DateTime.Now - last).TotalHours < 24) { Notify(rep); return; }
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Repo + "/releases/latest");
                req.UserAgent = "Lumen-Playnite"; req.Accept = "application/vnd.github+json"; req.Timeout = 15000; req.ReadWriteTimeout = 15000;
                if (!string.IsNullOrEmpty(s.Etag)) req.Headers[HttpRequestHeader.IfNoneMatch] = s.Etag;
                try
                {
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        var r = json.DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>;
                        string S(string k) => r != null && r.TryGetValue(k, out var v) ? v as string : null;
                        s.Tag = S("tag_name"); s.Url = S("html_url"); s.Date = S("published_at"); s.Etag = resp.Headers[HttpResponseHeader.ETag];
                    }
                }
                catch (WebException e) when (e.Response is HttpWebResponse r && (r.StatusCode == HttpStatusCode.NotModified || r.StatusCode == HttpStatusCode.NotFound)) { r.Dispose(); }
                s.Checked = DateTime.Now.ToString("yyyyMMddHH");
                rep?.Line($"Lumen update check: latest public release {s.Tag ?? "none"}, installed {HubPanels.Version}");
            }
            catch (Exception e) { rep?.Line("Lumen update check: " + e.Message + " (last known kept)"); }
            Notify(rep);
        }

        private static void Notify(Reporter rep)
        {
            var a = Available();
            if (a != null && a.Notified != a.Tag && HubSettings.Current.UpdateNotifications)
            {
                a.Notified = a.Tag;
                System.Windows.Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
                    Toast.Info(L.T("Lumen update available"), L.T($"Version {a.Tag.TrimStart('v')} – see Settings → About Lumen"), "")));
                rep?.Line("Lumen update notice shown: " + a.Tag);
            }
            try { File.WriteAllText(file, json.Serialize(state)); } catch { }
        }
    }
}
