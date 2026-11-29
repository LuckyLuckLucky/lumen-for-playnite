using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    /// <summary>
    /// Ergänzt PC-Spiele aus dem öffentlichen Steam-Shop (kein Konto nötig):
    /// Beschreibung, Genres, Entwickler, Publisher, Features, Erscheinungsdatum, Wertung, Steam-Link,
    /// Hochformat-Cover (wenn fehlend/defekt), Hintergrund, Logo und Trailer (HLS -> 720p MP4 per ffmpeg).
    /// Nur leere Felder werden gefüllt. AppId-Zuordnung über den Namen (gecacht in steam-appids.txt).
    /// </summary>
    internal class SteamEnricher
    {
        private static readonly Guid SteamPlugin = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private const string Cdn = "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/";
        private readonly IPlayniteAPI api; private readonly Reporter rep; private readonly string cacheFile, trailerLedger;
        private readonly Dictionary<string, string> cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public SteamEnricher(IPlayniteAPI api, Reporter rep, string dataDir)
        {
            this.api = api; this.rep = rep;
            cacheFile = Path.Combine(dataDir, "steam-appids.txt");
            trailerLedger = Path.Combine(dataDir, "trailer-geprueft.txt");
            if (File.Exists(cacheFile))
                foreach (var l in File.ReadAllLines(cacheFile)) { var p = l.Split('|'); if (p.Length == 2) cache[p[0]] = p[1]; }
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        private static bool IsPc(Game g) => g.Platforms == null || g.Platforms.Count == 0 || g.Platforms.Any(p => (p.SpecificationId ?? "") == "pc_windows" || (p.Name ?? "").StartsWith("PC"));

        public void Run(CancellationToken stop)
        {
            var games = api.Database.Games.Where(g => !g.Hidden && g.IsInstalled && IsPc(g) && !(g.GameId ?? "").StartsWith(Apps.GameIdPrefix) &&
                                                       !(g.Platforms?.Any(p => p.Name == "Apps") ?? false) &&
                                                       (g.PluginId == Guid.Empty || g.PluginId == SteamPlugin)).ToList();
            int n = 0, trailers = 0;
            foreach (var g in games)
            {
                if (stop.IsCancellationRequested) break;
                try
                {
                    var appid = AppId(g);
                    if (appid == null) continue;
                    var res = Enrich(g, appid, ref trailers);
                    if (res.Count > 0) { n++; rep.Line($"Steam data added: {g.Name} ({appid}): {string.Join(", ", res)}"); }
                }
                catch (Exception e) { rep.Line($"Steam data for {g.Name} failed: {e.Message}"); }
            }
            rep.Line($"Steam sync finished: {games.Count} PC games checked, {n} updated, {trailers} trailers loaded");
            YouTubeTrailers(stop);
        }

        /// <summary>Node.js als JavaScript-Laufzeit für yt-dlp (sonst fehlen viele YouTube-Formate).</summary>
        private static string JsRuntime()
        {
            var node = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe");
            return File.Exists(node) ? "--js-runtimes \"node:" + node + "\" " : "";
        }

        // ---------- Trailer von YouTube (Konsolenspiele u. a., über yt-dlp von Extra Metadata Loader) ----------
        private void YouTubeTrailers(CancellationToken stop)
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var ytdlp = Path.Combine(local, "Playnite", "yt-dlp.exe");
            var ff = TrailerCompressor.Ffmpeg();
            if (!File.Exists(ytdlp) || ff == null || ff.IndexOf("Free Download Manager", StringComparison.OrdinalIgnoreCase) >= 0) { rep.Line("YouTube trailers: yt-dlp/ffmpeg not found"); return; }
            var ledger = Path.Combine(Path.GetDirectoryName(cacheFile), "youtube-versucht.txt");
            // Versuch merken (Id|Datum); ohne Erfolg nach 7 Tagen erneut versuchen (YouTube ändert sich ständig)
            var tried = new HashSet<string>((File.Exists(ledger) ? File.ReadAllLines(ledger) : new string[0])
                .Select(l => l.Split('|')).Where(p => p.Length >= 2 && (DateTime.TryParseExact(p[1], "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var d) && (DateTime.Now - d).TotalDays < 7))
                .Select(p => p[0]));
            var slideshows = TrailerSlideshow.Generated(Path.GetDirectoryName(cacheFile));
            var games = api.Database.Games.Where(g => !g.Hidden && g.IsInstalled && !(g.GameId ?? "").StartsWith(Apps.GameIdPrefix) &&
                                                       !(g.Platforms?.Any(p => p.Name == "Apps") ?? false) && (!HasTrailer(g) || slideshows.Contains(g.Id.ToString())) && !tried.Contains(g.Id.ToString())).ToList();
            int ok = 0;
            foreach (var g in games)
            {
                if (stop.IsCancellationRequested) break;
                var plat = IsPc(g) ? "PC" : (g.Platforms?.FirstOrDefault()?.Name ?? "");
                var q = (Clean(g.Name) + " " + plat + " official trailer").Replace("\"", "");
                var dir = Path.Combine(api.Paths.ConfigurationPath, "ExtraMetadata", "games", g.Id.ToString());
                Directory.CreateDirectory(dir);
                var tmpBase = Path.Combine(dir, "_yt");
                try
                {
                    var args = "\"ytsearch6:" + q + "\" --match-filter \"duration < 330 & duration > 25\" --max-downloads 1 " +
                               "-f \"bv*[height<=720][fps<=30][vcodec^=avc1]+ba[ext=m4a]/b[height<=720][vcodec^=avc1]/18\" --http-chunk-size 10M --retries 3 --merge-output-format mp4 " + JsRuntime() +
                               "--ffmpeg-location \"" + Path.GetDirectoryName(ff) + "\" -o \"" + tmpBase + ".%(ext)s\" --no-playlist --no-progress --quiet --no-warnings";
                    var psi = new ProcessStartInfo(ytdlp, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = false, RedirectStandardOutput = false };
                    using (var p = Process.Start(psi))
                    {
                        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                        // keine Ausgabe umleiten: sonst kann ein hängender Kindprozess das Lesen endlos blockieren
                        if (!p.WaitForExit(150000)) { try { Process.Start(new ProcessStartInfo("taskkill", "/T /F /PID " + p.Id) { CreateNoWindow = true, UseShellExecute = false }); } catch { } p.WaitForExit(10000); }
                    }
                    var got = tmpBase + ".mp4";
                    if (File.Exists(got) && new FileInfo(got).Length > 300 * 1024)
                    {
                        var target = Path.Combine(dir, "VideoTrailer.mp4");
                        if (File.Exists(target)) File.Delete(target); // Bilder-Clip durch echten Trailer ersetzen
                        File.Move(got, target);
                        try { File.AppendAllText(trailerLedger, target + "|" + new FileInfo(target).Length + Environment.NewLine); } catch { }
                        ok++;
                        rep.Line($"Trailer (YouTube) loaded: {g.Name}");
                    }
                    else rep.Line($"No matching trailer found: {g.Name}");
                }
                catch (Exception e) { rep.Line($"Trailer for {g.Name} failed: {e.Message}"); }
                finally { foreach (var f in Directory.GetFiles(dir, "_yt*")) try { File.Delete(f); } catch { } }
                try { File.AppendAllText(ledger, g.Id + "|" + DateTime.Now.ToString("yyyyMMdd") + Environment.NewLine); } catch { }
                Thread.Sleep(2000);
            }
            rep.Line($"YouTube trailers: {ok} of {games.Count} loaded");
        }

        // ---------- AppId ----------
        private string AppId(Game g)
        {
            if (g.PluginId == SteamPlugin && Regex.IsMatch(g.GameId ?? "", @"^\d+$")) return g.GameId;
            if (cache.TryGetValue(g.Name, out var c) && c != "0") return c;
            if (c == "0" && cache.ContainsKey(g.Name + "#2")) return null; // zweiter Versuch schon erfolglos
            string found = null;
            try
            {
                Thread.Sleep(1200);
                var r = Get("https://store.steampowered.com/api/storesearch/?term=" + Uri.EscapeDataString(Clean(g.Name)) + "&l=english&cc=DE");
                var items = (json.DeserializeObject(r) as Dictionary<string, object>)?["items"] as IEnumerable;
                var want = Norm(Clean(g.Name));
                foreach (var it in items?.OfType<Dictionary<string, object>>() ?? Enumerable.Empty<Dictionary<string, object>>())
                {
                    var name = it["name"] as string;
                    var nn = Norm(Clean(name));
                    if (nn == want || Similar(want, nn) || Contains(Clean(g.Name), Clean(name))) { found = Convert.ToString(it["id"], CultureInfo.InvariantCulture); break; }
                }
            }
            catch (Exception e) { rep.Line($"Steam search for {g.Name} failed: {e.Message}"); return null; }
            cache[g.Name] = found ?? "0";
            if (found == null && c == "0") cache[g.Name + "#2"] = "0";
            try { File.WriteAllLines(cacheFile, cache.Select(kv => kv.Key.Replace("|", " ") + "|" + kv.Value)); } catch { }
            return found;
        }

        private static string Clean(string s)
        {
            s = Regex.Replace(s ?? "", @"[™®©]", "");
            s = Regex.Replace(s, @"\s*[\(\[][^\)\]]*[\)\]]", "");
            s = Regex.Replace(s, @"(?i)\b(KAMPAGNE|MULTIPLAYER|Demo|Playtest)\b", "");
            return s.Trim();
        }

        private static readonly Regex Junk = new Regex(@"(?i)\b(soundtrack|ost|dlc|pack|demo|donation|artbook|season pass|bundle|upgrade|playtest|server)\b", RegexOptions.Compiled);
        private static List<string> Words(string s) => Regex.Split((s ?? "").ToLowerInvariant().Replace("&", " and "), "[^a-z0-9]+").Where(w => w.Length > 0 && w != "the" && w != "a" && w != "of").ToList();

        /// <summary>
        /// Teilübereinstimmung: alle Wörter des einen Namens stecken im anderen (z. B. "TOEM" ~ "TOEM: A Photo Adventure",
        /// "Portal 2 Stories: Mel" ~ "Portal Stories: Mel"). Zahlen müssen passen (keine Fortsetzung), keine DLC/Soundtracks.
        /// </summary>
        private static bool Contains(string game, string result)
        {
            if (Junk.IsMatch(result)) return false;
            var gw = Words(game); var rw = Words(result);
            if (gw.Count == 0 || rw.Count == 0) return false;
            bool Num(string w) => w.All(char.IsDigit);
            if (rw.Where(Num).Any(n => !gw.Contains(n))) return false;          // Ergebnis hat eine Zahl, die das Spiel nicht hat
            var rWords = rw.Where(w => !Num(w)).ToList(); var gWords = gw.Where(w => !Num(w)).ToList();
            if (rWords.Count >= 2 && rWords.All(gw.Contains)) return true;    // Ergebnis-Name steckt im Spielnamen
            if (gWords.Count >= 1 && gw.All(rw.Contains) && rw.Count <= gw.Count + 4) return true; // Spielname steckt im Ergebnis
            return false;
        }

        private static readonly Regex Edition = new Regex(@"(definitive|anniversary|remastered|goty|gameoftheyear|complete|deluxe|ultradeluxe|redux|systemredux|edition|blackedition|enhanced|directorscut)", RegexOptions.Compiled);
        private static string Norm(string s) => Regex.Replace((s ?? "").ToLowerInvariant().Replace("&", "and"), "[^a-z0-9]", "");
        private static bool Similar(string a, string b)
        {
            var x = Edition.Replace(a, ""); var y = Edition.Replace(b, "");
            return x.Length >= 4 && x == y;
        }

        // ---------- Daten ----------
        private List<string> Enrich(Game g, string appid, ref int trailers)
        {
            var done = new List<string>();
            var db = api.Database;
            Dictionary<string, object> d = null;
            bool NeedDetails() => string.IsNullOrEmpty(g.Description) || Empty(g.GenreIds) || Empty(g.DeveloperIds) || Empty(g.PublisherIds) ||
                                  Empty(g.FeatureIds) || g.ReleaseDate == null || !HasTrailer(g);
            if (NeedDetails())
            {
                Thread.Sleep(1500);
                var r = Get($"https://store.steampowered.com/api/appdetails?appids={appid}&l=german&cc=DE");
                var root = json.DeserializeObject(r) as Dictionary<string, object>;
                var entry = root?[appid] as Dictionary<string, object>;
                if (entry != null && entry["success"] is bool ok && ok) d = entry["data"] as Dictionary<string, object>;
            }
            if (d != null)
            {
                if (string.IsNullOrEmpty(g.Description) && Str(d, "detailed_description") is string desc && desc.Length > 0) { g.Description = desc; done.Add(L.T("Description")); }
                if (Empty(g.GenreIds)) { var ids = Names(d, "genres").Select(x => db.Genres.Add(x).Id).Distinct().ToList(); if (ids.Count > 0) { g.GenreIds = ids; done.Add("Genre"); } }
                if (Empty(g.DeveloperIds)) { var ids = Strings(d, "developers").Select(x => db.Companies.Add(x).Id).Distinct().ToList(); if (ids.Count > 0) { g.DeveloperIds = ids; done.Add(L.T("Developer")); } }
                if (Empty(g.PublisherIds)) { var ids = Strings(d, "publishers").Select(x => db.Companies.Add(x).Id).Distinct().ToList(); if (ids.Count > 0) { g.PublisherIds = ids; done.Add("Publisher"); } }
                if (Empty(g.FeatureIds)) { var ids = Names(d, "categories").Take(8).Select(x => db.Features.Add(x).Id).Distinct().ToList(); if (ids.Count > 0) { g.FeatureIds = ids; done.Add("Features"); } }
                if (g.ReleaseDate == null && d.TryGetValue("release_date", out var rd) && rd is Dictionary<string, object> rdd && Str(rdd, "date") is string ds &&
                    (DateTime.TryParse(ds, new CultureInfo("de-DE"), DateTimeStyles.None, out var dt) || DateTime.TryParse(ds, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)))
                { g.ReleaseDate = new ReleaseDate(dt); done.Add("Date"); }
                if (g.CriticScore == null && d.TryGetValue("metacritic", out var mc) && mc is Dictionary<string, object> mcd && mcd.TryGetValue("score", out var sc)) g.CriticScore = Convert.ToInt32(sc);
            }
            var store = "https://store.steampowered.com/app/" + appid;
            if (g.Links == null || !g.Links.Any(l => (l.Url ?? "").Contains("store.steampowered.com/app/")))
            {
                var links = g.Links?.ToList() ?? new List<Link>();
                links.Insert(0, new Link(L.T("Steam store"), store));
                g.Links = new ObservableCollection<Link>(links); done.Add("Link");
            }
            // Cover: fehlend oder Datei kaputt -> Steam-Hochformat
            if (!FileOk(g.CoverImage))
            {
                var f = Download(Cdn + appid + "/library_600x900_2x.jpg", g.Id) ?? Download(Cdn + appid + "/library_600x900.jpg", g.Id);
                if (f != null) { g.CoverImage = f; done.Add("Cover"); }
            }
            if (!FileOk(g.BackgroundImage))
            {
                var f = Download(Cdn + appid + "/library_hero.jpg", g.Id);
                if (f != null) { g.BackgroundImage = f; done.Add(L.T("Background")); }
            }
            db.Games.Update(g);
            // Logo für die Detailansicht
            var extra = Path.Combine(api.Paths.ConfigurationPath, "ExtraMetadata", "games", g.Id.ToString());
            var logo = Path.Combine(extra, "Logo.png");
            if (!File.Exists(logo))
            {
                try { Directory.CreateDirectory(extra); using (var wc = new TimedWebClient()) wc.DownloadFile(Cdn + appid + "/logo.png", logo); done.Add("Logo"); }
                catch { try { File.Delete(logo); } catch { } }
            }
            // Trailer
            if (!HasTrailer(g) && d != null && LoadTrailer(d, Path.Combine(extra, "VideoTrailer.mp4"))) { trailers++; done.Add("Trailer"); }
            return done;
        }

        private bool HasTrailer(Game g)
        {
            var dir = Path.Combine(api.Paths.ConfigurationPath, "ExtraMetadata", "games", g.Id.ToString());
            return File.Exists(Path.Combine(dir, "VideoTrailer.mp4")) || File.Exists(Path.Combine(dir, "VideoMicrotrailer.mp4"));
        }

        private bool LoadTrailer(Dictionary<string, object> d, string target)
        {
            var ff = TrailerCompressor.Ffmpeg();
            if (ff == null || !d.TryGetValue("movies", out var mv) || !(mv is IEnumerable movies)) return false;
            var list = movies.OfType<Dictionary<string, object>>().ToList();
            var m = list.FirstOrDefault(x => x.TryGetValue("highlight", out var h) && h is bool hb && hb) ?? list.FirstOrDefault();
            if (m == null) return false;
            var src = Str(m, "hls_h264") ?? Str(m, "dash_h264");
            if (src == null && m.TryGetValue("mp4", out var mp4) && mp4 is Dictionary<string, object> mp) src = Str(mp, "max") ?? Str(mp, "480");
            if (src == null) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            var tmp = Path.Combine(Path.GetDirectoryName(target), "_laden.mp4");
            try
            {
                var psi = new ProcessStartInfo(ff, $"-hide_banner -loglevel error -y -i \"{src}\" -t 150 -vf \"scale=-2:'min(720,ih)'\" {TrailerCompressor.VideoArgs(ff)} -c:a aac -b:a 128k -movflags +faststart \"{tmp}\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                    p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(600000)) { try { p.Kill(); } catch { } return false; }
                    if (p.ExitCode != 0 || !File.Exists(tmp) || new FileInfo(tmp).Length < 300 * 1024) return false;
                }
                File.Move(tmp, target);
                try { File.AppendAllText(trailerLedger, target + "|" + new FileInfo(target).Length + Environment.NewLine); } catch { }
                return true;
            }
            catch { return false; }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }

        // ---------- Hilfen ----------
        private bool FileOk(string dbPath)
        {
            if (string.IsNullOrEmpty(dbPath)) return false;
            if (dbPath.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return true;
            try { return File.Exists(api.Database.GetFullFilePath(dbPath)); } catch { return false; }
        }

        private string Download(string url, Guid gameId)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "consolehub_" + Guid.NewGuid() + Path.GetExtension(url));
            try
            {
                using (var wc = new TimedWebClient()) wc.DownloadFile(url, tmp);
                if (new FileInfo(tmp).Length < 2048) return null;
                return api.Database.AddFile(tmp, gameId);
            }
            catch { return null; }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }

        private static string Get(string url)
        {
            using (var wc = new TimedWebClient { Encoding = Encoding.UTF8 })
            {
                wc.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Playnite";
                wc.Headers[HttpRequestHeader.AcceptLanguage] = "de-DE,de;q=0.9";
                return wc.DownloadString(url);
            }
        }

        private static bool Empty(ICollection<Guid> ids) => ids == null || ids.Count == 0;
        private static string Str(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) ? v as string : null;
        private static IEnumerable<string> Strings(Dictionary<string, object> d, string k) =>
            d.TryGetValue(k, out var v) && v is IEnumerable e ? e.OfType<string>().Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()) : Enumerable.Empty<string>();
        private static IEnumerable<string> Names(Dictionary<string, object> d, string k) =>
            d.TryGetValue(k, out var v) && v is IEnumerable e ? e.OfType<Dictionary<string, object>>().Select(x => Str(x, "description")).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()) : Enumerable.Empty<string>();
    }
}
