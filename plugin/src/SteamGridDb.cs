using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    /// <summary>
    /// B2 – Logos and hero images from SteamGridDB (own key in Konten.json). Logo -> ExtraMetadata\games\&lt;id&gt;\Logo.png
    /// (used by shelf, Big Art and screensaver); hero image as background if there is none.
    /// </summary>
    internal class SteamGridDb
    {
        private const string SteamPlugin = "cb91dfc9-b977-43bf-8e70-55f46e410fab";
        private readonly IPlayniteAPI api; private readonly Reporter rep; private readonly string ledger;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        private string key;

        public SteamGridDb(IPlayniteAPI api, Reporter rep, string dataDir) { this.api = api; this.rep = rep; ledger = Path.Combine(dataDir, "steamgriddb.txt"); }

        /// <summary>R4: forget the "tried, nothing found" mark (e.g. after a rename) – a non-date entry lifts the 14-day skip.</summary>
        public static void Retry(IPlayniteAPI api, Guid id)
        {
            try { File.AppendAllText(Path.Combine(api.Paths.ExtensionsDataPath, "7c1f2a8e-4d3b-4b6a-9e2f-5a8c3d1e0b47", "steamgriddb.txt"), $"{id}|retry\r\n"); } catch { }
        }

        public void Run(CancellationToken stop)
        {
            key = Accounts.Load().SteamGridDbKey;
            if (string.IsNullOrWhiteSpace(key)) { rep.Line("SteamGridDB: no key in Konten.json – logos/hero images off"); return; }
            var tried = File.Exists(ledger) ? File.ReadAllLines(ledger).Select(l => l.Split('|')).Where(p => p.Length == 2).GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.Last()[1]) : new Dictionary<string, string>();
            int logos = 0, heroes = 0, covers = 0;
            // 1.3 (L-5): misses per kind (logo / hero / cover / no SGDB match), 7 d -> 30 d. Before: one 14-day mark only while the
            // logo was missing - a game with logo but no hero was searched again on every run.
            var kinds = new RetryLedger(Path.GetDirectoryName(ledger), "steamgriddb");
            foreach (var g in api.Database.Games.Where(x => !x.Hidden && !(x.Platforms?.Any(p => p.Name == "Apps") ?? false) && !(x.GameId ?? "").StartsWith(Apps.GameIdPrefix)).ToList())
            {
                if (stop.IsCancellationRequested) break;
                var dir = GameMedia.Dir(g);
                var needLogo = GameMedia.Logo(g) == null;
                var needHero = GameMedia.Background(g) == null;
                var needCover = GameMedia.Full(g.CoverImage) == null;
                if (!needLogo && !needHero && !needCover) continue;
                if (tried.TryGetValue(g.Id.ToString(), out var when) && DateTime.TryParseExact(when, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var d) && (DateTime.Now - d).TotalDays < 14) continue;
                var gid = g.Id.ToString();
                if (tried.TryGetValue(gid, out var mark) && mark == "retry") { kinds.Hit("match:" + gid); kinds.Hit("logo:" + gid); kinds.Hit("hero:" + gid); kinds.Hit("cover:" + gid); }   // R4 rename
                needLogo = needLogo && kinds.Due("logo:" + gid, RecompInfo.SearchName(g));
                needHero = needHero && kinds.Due("hero:" + gid, RecompInfo.SearchName(g));
                needCover = needCover && kinds.Due("cover:" + gid, RecompInfo.SearchName(g));
                if (!needLogo && !needHero && !needCover) continue;
                if (!kinds.Due("match:" + gid, RecompInfo.SearchName(g))) continue;
                try
                {
                    var id = GameId(g);
                    if (id == null) { kinds.Miss("match:" + gid, RecompInfo.SearchName(g)); continue; }
                    kinds.Hit("match:" + gid);
                    if (needLogo)
                    {
                        var url = First($"/logos/game/{id}?types=static&mimes=image/png");
                        if (url != null) { Directory.CreateDirectory(dir); Download(url, Path.Combine(dir, "Logo.png")); logos++; }
                    }
                    if (needHero)
                    {
                        var url = First($"/heroes/game/{id}?types=static");
                        if (url != null)
                        {
                            var tmp = Path.Combine(Path.GetTempPath(), "sgdb_" + g.Id + Path.GetExtension(new Uri(url).AbsolutePath));
                            Download(url, tmp);
                            var gg = api.Database.Games[g.Id];
                            if (gg != null && GameMedia.Background(gg) == null)
                            {
                                gg.BackgroundImage = api.Database.AddFile(tmp, gg.Id);
                                api.Database.Games.Update(gg); heroes++;
                            }
                            try { File.Delete(tmp); } catch { }
                        }
                    }
                    if (needCover)
                    {
                        var url = First($"/grids/game/{id}?dimensions=600x900&types=static");
                        if (url != null)
                        {
                            var tmp = Path.Combine(Path.GetTempPath(), "sgdbc_" + g.Id + Path.GetExtension(new Uri(url).AbsolutePath));
                            Download(url, tmp);
                            var gg = api.Database.Games[g.Id];
                            if (gg != null && GameMedia.Full(gg.CoverImage) == null) { gg.CoverImage = api.Database.AddFile(tmp, gg.Id); api.Database.Games.Update(gg); covers++; }
                            try { File.Delete(tmp); } catch { }
                        }
                    }
                    if (needLogo) { if (GameMedia.Logo(g) == null) kinds.Miss("logo:" + gid, RecompInfo.SearchName(g)); else kinds.Hit("logo:" + gid); }
                    var g2 = api.Database.Games[g.Id] ?? g;
                    if (needHero) { if (GameMedia.Background(g2) == null) kinds.Miss("hero:" + gid, RecompInfo.SearchName(g)); else kinds.Hit("hero:" + gid); }
                    if (needCover) { if (GameMedia.Full(g2.CoverImage) == null) kinds.Miss("cover:" + gid, RecompInfo.SearchName(g)); else kinds.Hit("cover:" + gid); }
                }
                catch (Exception e) { rep.Line($"SteamGridDB {g.Name}: {e.Message}"); }
                Thread.Sleep(350);
            }
            kinds.Save();
            rep.Line($"SteamGridDB: {logos} logos, {heroes} hero images, {covers} covers loaded, {kinds.Skipped} lookups waiting for their retry date");
        }

        private string GameId(Game g)
        {
            if (g.PluginId.ToString() == SteamPlugin && long.TryParse(g.GameId, out _))
            {
                var r = Get($"/games/steam/{g.GameId}");
                var d = r?["data"] as Dictionary<string, object>;
                if (d != null) return Convert.ToString(d["id"]);
            }
            // R4: search without region/revision tags; take the first hit only if its name is close to ours (no wrong logos)
            var q = System.Text.RegularExpressions.Regex.Replace(RecompInfo.SearchName(g) ?? "", @"\s*[\(\[][^\)\]]*[\)\]]", "").Trim();
            if (q.Length == 0) q = g.Name;
            var s = Get("/search/autocomplete/" + Uri.EscapeDataString(q));
            var list = (s?["data"] as IEnumerable)?.OfType<Dictionary<string, object>>().ToList();
            if (list == null || list.Count == 0) return null;
            var mine = Duplicates.Key(q);
            var exact = list.FirstOrDefault(x => Duplicates.Key(x["name"] as string) == mine);
            if (exact == null)
            {
                var k0 = Duplicates.Key(list[0]["name"] as string) ?? "";
                if (mine.Length < 3 || k0.Length < 3 || !(k0.StartsWith(mine) || mine.StartsWith(k0))) return null;
            }
            return Convert.ToString((exact ?? list[0])["id"]);
        }

        private string First(string path)
        {
            var r = Get(path);
            var list = (r?["data"] as IEnumerable)?.OfType<Dictionary<string, object>>().ToList();
            // rating: votes first, no NSFW/humour images
            var best = list?.Where(x => !(x.TryGetValue("nsfw", out var n) && n is bool nb && nb) && !(x.TryGetValue("humor", out var h) && h is bool hb && hb))
                           .OrderByDescending(x => x.TryGetValue("score", out var sc) ? Convert.ToDouble(sc) : 0).FirstOrDefault();
            return best?["url"] as string;
        }

        private Dictionary<string, object> Get(string path)
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var wc = new TimedWebClient { Encoding = System.Text.Encoding.UTF8 })
                {
                    wc.Headers[HttpRequestHeader.Authorization] = "Bearer " + key;
                    wc.Headers[HttpRequestHeader.UserAgent] = "KonsolenHub/2.0";
                    return json.DeserializeObject(wc.DownloadString("https://www.steamgriddb.com/api/v2" + path)) as Dictionary<string, object>;
                }
            }
            catch (WebException e) when ((e.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound) { return null; }
        }

        private static void Download(string url, string target)
        {
            using (var wc = new TimedWebClient()) { wc.Headers[HttpRequestHeader.UserAgent] = "KonsolenHub/2.0"; wc.DownloadFile(url, target + ".part"); }
            if (File.Exists(target)) File.Delete(target);
            File.Move(target + ".part", target);
        }
    }
}
