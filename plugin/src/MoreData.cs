using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections;
using System.Collections.Generic;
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
    /// Achievements and play time from official interfaces with own keys (Konten.json):
    ///  - Steam achievements (Steam Web API): for games your Steam account owns - exact, with date.
    ///  - RetroAchievements: emulator games you played with RA login in the emulator.
    ///  - Play time: IGDB "Time to Beat" (replacement for HowLongToBeat).
    /// Results are stored as JSON in the plugin data folder (achievements\, ttb\) and read by the details view.
    /// </summary>
    internal class MoreData
    {
        // 1.2: API keys travel in URLs - never let an error text echo them into the log
        private static string Redact(string msg) => msg == null ? null : System.Text.RegularExpressions.Regex.Replace(msg, @"(?i)\b(key|y|client_secret|client_id|token|api_key)=[^&\s""]+", "$1=***");

        public class AchItem { public string Name, Desc, Icon; public bool Unlocked; public DateTime When; public double Percent = 100; }
        public class AchSet { public string Source; public DateTime Updated; public List<AchItem> Items = new List<AchItem>(); }
        public class Ttb { public long Hastily, Normally, Completely; public string Source; }

        private static readonly Guid SteamPlugin = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        internal static string DataDir;
        private static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        private readonly IPlayniteAPI api; private readonly Reporter rep; private readonly Accounts acc;

        public MoreData(IPlayniteAPI api, Reporter rep, string dataDir) { this.api = api; this.rep = rep; DataDir = dataDir; acc = Accounts.Load(); }

        public static AchSet ReadAch(Guid id) => Read<AchSet>(Path.Combine(DataDir ?? "", "achievements", id + ".json"));
        public static Ttb ReadTtb(Guid id) => Read<Ttb>(Path.Combine(DataDir ?? "", "ttb", id + ".json"));
        private static T Read<T>(string f) where T : class { try { return File.Exists(f) ? json.Deserialize<T>(File.ReadAllText(f)) : null; } catch { return null; } }
        private static void Write(string sub, Guid id, object o)
        {
            var d = Path.Combine(DataDir, sub); Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, id + ".json"), json.Serialize(o));
        }

        public void Run(CancellationToken stop)
        {
            if (!acc.HasSteam && !acc.HasRa && !acc.HasIgdb) { rep.Line("Steam/RA achievements and IGDB time to beat: no keys in " + Accounts.File + " (local achievements still work)"); return; }
            var games = api.Database.Games.Where(g => g.IsInstalled && !g.Hidden && !(g.Platforms?.Any(p => p.Name == "Apps") ?? false)).ToList();
            int a = 0, t = 0;
            Dictionary<string, Dictionary<string, object>> raGames = acc.HasRa ? RaPlayed() : null;
            string igdbToken = acc.HasIgdb ? IgdbToken() : null;
            foreach (var g in games)
            {
                if (stop.IsCancellationRequested) break;
                try
                {
                    if (acc.HasSteam && SteamAppId(g) is string appid && SteamAch(g, appid)) a++;
                    else if (raGames != null && RaAch(g, raGames)) a++;
                    if (igdbToken != null && (ReadTtb(g.Id) == null) && IgdbTtb(g, igdbToken)) t++;
                }
                catch (Exception e) { rep.Line($"Achievements/time to beat {g.Name}: {Redact(e.Message)}"); }
            }
            rep.Line($"Achievements updated: {a} games, time to beat added: {t} games");
        }

        // ---------- Steam ----------
        private string SteamAppId(Game g)
        {
            if (g.PluginId == SteamPlugin) return g.GameId;
            var cache = Path.Combine(DataDir, "steam-appids.txt");
            if (!File.Exists(cache)) return null;
            foreach (var l in File.ReadAllLines(cache)) { var p = l.Split('|'); if (p.Length == 2 && p[0] == g.Name && p[1] != "0") return p[1]; }
            return null;
        }

        private bool SteamAch(Game g, string appid)
        {
            Thread.Sleep(400);
            Dictionary<string, object> player;
            try { player = J(Get($"https://api.steampowered.com/ISteamUserStats/GetPlayerAchievements/v1/?appid={appid}&key={acc.SteamApiKey}&steamid={acc.SteamId64}&l=german"))?["playerstats"] as Dictionary<string, object>; }
            catch (WebException) { return false; } // game not in the account / no achievements
            if (player == null || !(player.TryGetValue("success", out var ok) && ok is bool b && b)) return false;
            var mine = (player.TryGetValue("achievements", out var x) ? x as IEnumerable : null)?.OfType<Dictionary<string, object>>().ToList();
            if (mine == null || mine.Count == 0) return false;
            var schema = (((J(Get($"https://api.steampowered.com/ISteamUserStats/GetSchemaForGame/v2/?key={acc.SteamApiKey}&appid={appid}&l=german"))?["game"] as Dictionary<string, object>)
                           ?["availableGameStats"] as Dictionary<string, object>)?["achievements"] as IEnumerable)?.OfType<Dictionary<string, object>>()
                           .ToDictionary(s => s["name"] as string, s => s) ?? new Dictionary<string, Dictionary<string, object>>();
            var pct = new Dictionary<string, double>();
            try
            {
                var gp = ((J(Get($"https://api.steampowered.com/ISteamUserStats/GetGlobalAchievementPercentagesForApp/v2/?gameid={appid}"))?["achievementpercentages"] as Dictionary<string, object>)?["achievements"] as IEnumerable)?.OfType<Dictionary<string, object>>();
                if (gp != null) foreach (var p in gp) pct[p["name"] as string] = Convert.ToDouble(p["percent"], System.Globalization.CultureInfo.InvariantCulture);
            }
            catch { }
            var set = new AchSet { Source = "Steam", Updated = DateTime.Now };
            foreach (var m in mine)
            {
                var api = m["apiname"] as string;
                schema.TryGetValue(api, out var s);
                var un = Convert.ToInt32(m["achieved"]) == 1;
                set.Items.Add(new AchItem
                {
                    Name = (s?["displayName"] as string) ?? (m.TryGetValue("name", out var n) ? n as string : api),
                    Desc = (s != null && s.TryGetValue("description", out var d)) ? d as string : "",
                    Icon = s == null ? null : (un ? s["icon"] : s["icongray"]) as string,
                    Unlocked = un, When = un ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(Convert.ToInt64(m["unlocktime"])).ToLocalTime() : DateTime.MinValue,
                    Percent = pct.TryGetValue(api, out var pc) ? pc : 100
                });
            }
            Write("achievements", g.Id, set);
            return true;
        }

        // ---------- RetroAchievements ----------
        private Dictionary<string, Dictionary<string, object>> RaPlayed()
        {
            var res = new Dictionary<string, Dictionary<string, object>>();
            try
            {
                var r = J(Get($"https://retroachievements.org/API/API_GetUserCompletionProgress.php?u={Uri.EscapeDataString(acc.RetroAchievementsUser)}&y={acc.RetroAchievementsApiKey}&c=500"));
                foreach (var x in (r?["Results"] as IEnumerable)?.OfType<Dictionary<string, object>>() ?? Enumerable.Empty<Dictionary<string, object>>())
                    res[Norm(x["Title"] as string)] = x;
            }
            catch (Exception e) { rep.Line("RetroAchievements unreachable: " + Redact(e.Message)); }
            return res;
        }

        private bool RaAch(Game g, Dictionary<string, Dictionary<string, object>> played)
        {
            if (g.GameActions == null || !g.GameActions.Any(x => x.Type == GameActionType.Emulator)) return false;
            var key = Norm(Regex.Replace(g.Name ?? "", @"\s*[\(\[].*$", ""));
            var hit = played.FirstOrDefault(kv => kv.Key == key || kv.Key.StartsWith(key) || key.StartsWith(kv.Key)).Value;
            if (hit == null) return false;
            Thread.Sleep(400);
            var info = J(Get($"https://retroachievements.org/API/API_GetGameInfoAndUserProgress.php?g={hit["GameID"]}&u={Uri.EscapeDataString(acc.RetroAchievementsUser)}&y={acc.RetroAchievementsApiKey}"));
            var achs = (info?["Achievements"] as Dictionary<string, object>)?.Values.OfType<Dictionary<string, object>>().ToList();
            if (achs == null || achs.Count == 0) return false;
            var players = info.TryGetValue("NumDistinctPlayers", out var np) ? Convert.ToDouble(np) : 0;
            var set = new AchSet { Source = "RetroAchievements", Updated = DateTime.Now };
            foreach (var x in achs)
            {
                var earned = (x.TryGetValue("DateEarnedHardcore", out var dh) ? dh as string : null) ?? (x.TryGetValue("DateEarned", out var de) ? de as string : null);
                var un = !string.IsNullOrEmpty(earned) && DateTime.TryParse(earned, out var when);
                DateTime.TryParse(earned ?? "", out when);
                set.Items.Add(new AchItem
                {
                    Name = x["Title"] as string, Desc = x["Description"] as string,
                    Icon = "https://media.retroachievements.org/Badge/" + x["BadgeName"] + (un ? ".png" : "_lock.png"),
                    Unlocked = un, When = when,
                    Percent = players > 0 && x.TryGetValue("NumAwarded", out var na) ? Convert.ToDouble(na) * 100 / players : 100
                });
            }
            Write("achievements", g.Id, set);
            return true;
        }

        // ---------- IGDB Time to Beat ----------
        private string IgdbToken()
        {
            try
            {
                using (var wc = new TimedWebClient())
                {
                    var r = wc.UploadString($"https://id.twitch.tv/oauth2/token?client_id={acc.IgdbClientId}&client_secret={acc.IgdbClientSecret}&grant_type=client_credentials", "");
                    return J(r)?["access_token"] as string;
                }
            }
            catch (Exception e) { rep.Line("IGDB login failed: " + Redact(e.Message)); return null; }
        }

        private string Igdb(string token, string endpoint, string body)
        {
            Thread.Sleep(300); // max. 4 requests/s
            using (var wc = new TimedWebClient { Encoding = Encoding.UTF8 })
            {
                wc.Headers["Client-ID"] = acc.IgdbClientId; wc.Headers["Authorization"] = "Bearer " + token;
                return wc.UploadString("https://api.igdb.com/v4/" + endpoint, body);
            }
        }

        private bool IgdbTtb(Game g, string token)
        {
            var name = Regex.Replace(g.Name ?? "", @"\s*[\(\[].*$", "").Replace("\"", "");
            var games = (json.DeserializeObject(Igdb(token, "games", $"search \"{name}\"; fields id,name; limit 5;")) as IEnumerable)?.OfType<Dictionary<string, object>>().ToList();
            var best = games?.FirstOrDefault(x => Norm(x["name"] as string) == Norm(name)) ?? games?.FirstOrDefault();
            if (best == null) return false;
            var t = (json.DeserializeObject(Igdb(token, "game_time_to_beats", $"fields hastily,normally,completely; where game_id = {best["id"]};")) as IEnumerable)?.OfType<Dictionary<string, object>>().FirstOrDefault();
            if (t == null) return false;
            long V(string k) => t.TryGetValue(k, out var v) && v != null ? Convert.ToInt64(v) : 0;
            var ttb = new Ttb { Hastily = V("hastily"), Normally = V("normally"), Completely = V("completely"), Source = "IGDB" };
            if (ttb.Hastily + ttb.Normally + ttb.Completely == 0) return false;
            Write("ttb", g.Id, ttb);
            return true;
        }

        private static string Norm(string s) => Regex.Replace((s ?? "").ToLowerInvariant().Replace("é", "e"), "[^a-z0-9]", "");
        private static Dictionary<string, object> J(string s) => json.DeserializeObject(s) as Dictionary<string, object>;
        private static string Get(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var wc = new TimedWebClient { Encoding = Encoding.UTF8 }) { wc.Headers[HttpRequestHeader.UserAgent] = "Playnite ConsoleHub"; return wc.DownloadString(url); }
        }
    }
}
