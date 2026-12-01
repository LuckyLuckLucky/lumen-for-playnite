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
        public class AchSet { public string Source; public DateTime Updated; public List<AchItem> Items = new List<AchItem>(); public int RaId; public string AppId; }   // 1.3: ids for the live refresh during play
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
            int steam = 0, steamList = 0, ra = 0, cached = 0, noMatch = 0, failed = 0, t = 0, emu = 0, ttbNew = 0, empty = 0;
            string igdbToken = acc.HasIgdb ? IgdbToken() : null;
            var cat = acc.HasRa ? new RaCatalogue(this) : null;
            var ttbMiss = new RetryLedger(DataDir, "ttb");
            var artMiss = new RetryLedger(DataDir, "igdb-art");   // 1.3 (L-5): background from IGDB artworks/screenshots
            var descMiss = new RetryLedger(DataDir, "igdb-desc"); // 1.3 (L-7): description from IGDB summary/storyline
            int desc = 0;
            int art = 0;
            var artAdded = new List<string>();
            UndoPortraitBackgrounds();
            var none = new List<string>();   // 1.3 (L-1): games where every source answered "no achievements" (Status: unavailable)   // 1.3 (L-3): games IGDB had no time to beat for wait 7 d → 30 d
            if (RetroArchLoggedIn(api) == false) rep.Line("RetroArch is not logged in to RetroAchievements (no user/token in retroarch.cfg) - unlocks are not recorded while playing; log in once: RetroArch → Settings → Achievements");
            foreach (var g in games)
            {
                if (stop.IsCancellationRequested) break;
                try
                {
                    var isEmu = g.GameActions != null && g.GameActions.Any(x => x.Type == GameActionType.Emulator);
                    if (isEmu) emu++;
                    // 1.3 (A-6): results are cached - refresh only after the game was played, when the list is a month old, or never fetched
                    var old = ReadAch(g.Id);
                    if (old != null && old.Items.Count > 0 && (old.Source == "Steam" || old.Source == SteamListSource || old.Source == "RetroAchievements")
                        && (g.LastActivity ?? DateTime.MinValue) <= old.Updated && (DateTime.Now - old.Updated).TotalDays < 30)
                    {
                        cached++;
                        // 1.3: lists from before the live refresh have no id yet - fill it in without a web request
                        if (old.Source == "RetroAchievements" && old.RaId == 0 && cat != null) { var rid = cat.Find(g); if (rid > 0) { old.RaId = rid; Write("achievements", g.Id, old); } }
                        else if (old.Source == "Steam" && string.IsNullOrEmpty(old.AppId) && SteamAppId(g) is string aid) { old.AppId = aid; Write("achievements", g.Id, old); }
                    }
                    else if (acc.HasSteam && !isEmu && SteamAppId(g) is string appid)
                    {
                        var r = SteamAch(g, appid, old);
                        if (r == 1) steam++; else if (r == 2) steamList++; else { empty++; none.Add(g.Id + "|" + g.Name); }   // 0 = game has no achievements (not an error)
                    }
                    else if (cat != null && isEmu)
                    {
                        var id = cat.Find(g);
                        if (id <= 0) { noMatch++; none.Add(g.Id + "|" + g.Name); }
                        else if (RaAch(g, id)) ra++; else { empty++; none.Add(g.Id + "|" + g.Name); }
                    }
                    if (igdbToken != null && GameMedia.Background(g) == null && artMiss.Due(g.Id.ToString(), RecompInfo.SearchName(g)))
                    {
                        if (IgdbBackground(g, igdbToken)) { art++; artMiss.Hit(g.Id.ToString()); artAdded.Add(g.Id + "|" + api.Database.Games[g.Id]?.BackgroundImage); } else artMiss.Miss(g.Id.ToString(), RecompInfo.SearchName(g));
                    }
                    if (igdbToken != null && string.IsNullOrWhiteSpace(g.Description) && descMiss.Due(g.Id.ToString(), RecompInfo.SearchName(g)))
                    {
                        if (IgdbDescription(g, igdbToken)) { desc++; descMiss.Hit(g.Id.ToString()); } else descMiss.Miss(g.Id.ToString(), RecompInfo.SearchName(g));
                    }
                    if (igdbToken != null && ReadTtb(g.Id) == null && ttbMiss.Due(g.Id.ToString(), RecompInfo.SearchName(g)))
                    {
                        if (IgdbTtb(g, igdbToken)) { t++; ttbMiss.Hit(g.Id.ToString()); }
                        else { ttbMiss.Miss(g.Id.ToString(), RecompInfo.SearchName(g)); if (++ttbNew % 50 == 0) ttbMiss.Save(); }
                    }
                }
                catch (Exception e) { failed++; rep.Line($"Achievements/time to beat {g.Name}: {Redact(e.Message)} ({e.TargetSite?.Name})"); }
            }
            ttbMiss.Save(); artMiss.Save(); descMiss.Save();
            if (art > 0) rep.Line($"IGDB backgrounds loaded: {art} games");
            rep.Line($"IGDB descriptions added: {desc} games, {descMiss.Skipped} waiting for their retry date");
            try { File.AppendAllLines(Path.Combine(DataDir, "igdb-backgrounds.txt"), artAdded); } catch { }
            if (!stop.IsCancellationRequested) try { File.WriteAllLines(Path.Combine(DataDir, "achievements-none.txt"), none); } catch { }
            // 1.3 (A-6): lists of games that no longer exist (removed duplicates, deleted games) go
            int stale = 0;
            try
            {
                foreach (var f in Directory.EnumerateFiles(Path.Combine(DataDir, "achievements"), "*.json").ToList())
                    if (Guid.TryParse(Path.GetFileNameWithoutExtension(f), out var id) && api.Database.Games[id] == null) { File.Delete(f); stale++; }
            }
            catch { }
            if (stale > 0) rep.Line($"Achievements: {stale} lists of removed games deleted");
            // 1.3 (A-10): the local pass wrote games without a progress source - drop those that got an online list (Steam schema) here
            try
            {
                var mf = Path.Combine(DataDir, "achievements-missing.tsv");
                if (File.Exists(mf))
                    File.WriteAllLines(mf, File.ReadAllLines(mf).Where(l => { var p = l.Split('\t'); return l.StartsWith("#") || p.Length < 2 || !Guid.TryParse(p[1], out var mid) || ReadAch(mid) == null; }).ToList());
            }
            catch { }
            rep.Line($"Achievements updated: Steam {steam} with progress + {steamList} list only, RetroAchievements {ra} (emulated {emu}, matched by ROM hash {cat?.ByHash ?? 0} / title {cat?.ByName ?? 0}, no RA set/match {noMatch}), {cached} unchanged (cached), {empty} without achievements, {failed} failed; time to beat added: {t} games ({ttbNew} without a time to beat on IGDB, {ttbMiss.Skipped} skipped until retry; IGDB ids cached: {igdbIds?.Count ?? 0})");
        }

        internal const string SteamListSource = "Steam (list)";

        /// <summary>1.3 (A-7): refresh one game's online list while it runs (RetroAchievements, or Steam when the account owns it).
        /// true = the list was rewritten. Called by the AchievementWatcher on a background thread, at most once a minute.</summary>
        internal bool RefreshOne(Game g)
        {
            var old = ReadAch(g.Id);
            if (old == null) return false;
            if (old.Source == "RetroAchievements" && old.RaId > 0 && acc.HasRa) return RaAch(g, old.RaId);
            if (old.Source == "Steam" && !string.IsNullOrEmpty(old.AppId) && acc.HasSteam) return SteamAch(g, old.AppId, old) == 1;
            return false;
        }

        /// <summary>1.3 (A-1): is RetroArch logged in to RetroAchievements (token or password in retroarch.cfg)? null = RetroArch not found.
        /// Lumen never writes the password - the owner logs in once inside RetroArch.</summary>
        internal static bool? RetroArchLoggedIn(IPlayniteAPI api)
        {
            try
            {
                var emu = api.Database.Emulators.FirstOrDefault(e => (e.Name ?? "").IndexOf("RetroArch", StringComparison.OrdinalIgnoreCase) >= 0 && !string.IsNullOrEmpty(e.InstallDir));
                var cfg = emu == null ? null : Path.Combine(emu.InstallDir, "retroarch.cfg");
                if (cfg == null || !File.Exists(cfg)) return null;
                var text = File.ReadAllText(cfg);
                string V(string k) { var m = Regex.Match(text, "(?m)^" + k + "\\s*=\\s*\"([^\"]*)\""); return m.Success ? m.Groups[1].Value : ""; }
                return V("cheevos_enable") == "true" && V("cheevos_username").Length > 0 && (V("cheevos_token").Length > 0 || V("cheevos_password").Length > 0);
            }
            catch { return null; }
        }

        // ---------- Steam ----------
        private string SteamAppId(Game g)
        {
            if (g.PluginId == SteamPlugin) return g.GameId;
            var cache = Path.Combine(DataDir, "steam-appids.txt");
            if (File.Exists(cache)) foreach (var l in File.ReadAllLines(cache)) { var p = l.Split('|'); if (p.Length == 2 && p[0] == g.Name && p[1] != "0") return p[1]; }
            return LocalAchievements.KnownAppId(g.Id);   // 1.3 (A-4): id from the game folder (steam_appid.txt ...) when the name search found none
        }

        /// <summary>1 = list with progress from the Steam account, 2 = list only (game not in the Steam account), 0 = nothing.
        /// 1.3 (A-4): a game that is not owned on the Steam account still shows its full list (all locked) - unless local save data already
        /// provides real progress (LocalAchievements runs first; its file is kept).</summary>
        /// <summary>Safe JSON read: value of key or null (never KeyNotFound).</summary>
        private static object V(object d, string key) => d is Dictionary<string, object> m && m.TryGetValue(key, out var v) ? v : null;

        private int SteamAch(Game g, string appid, AchSet old)
        {
            Thread.Sleep(400);
            List<Dictionary<string, object>> mine = null;
            try
            {
                var player = V(J(Get($"https://api.steampowered.com/ISteamUserStats/GetPlayerAchievements/v1/?appid={appid}&key={acc.SteamApiKey}&steamid={acc.SteamId64}&l=german")), "playerstats") as Dictionary<string, object>;
                if (player != null && player.TryGetValue("success", out var ok) && ok is bool b && b)
                    mine = (player.TryGetValue("achievements", out var x) ? x as IEnumerable : null)?.OfType<Dictionary<string, object>>().ToList();
            }
            catch (WebException) { }   // not in the account (403/400) -> list only below
            var listOnly = mine == null || mine.Count == 0;
            if (listOnly && old != null && old.Items.Count > 0 && old.Source != "Steam" && old.Source != SteamListSource) return 0;   // local progress wins
            // games without achievements answer {"game":{}} - read every level safely
            var schemaList = (V(V(V(J(Get($"https://api.steampowered.com/ISteamUserStats/GetSchemaForGame/v2/?key={acc.SteamApiKey}&appid={appid}&l=german")), "game"),
                           "availableGameStats"), "achievements") as IEnumerable)?.OfType<Dictionary<string, object>>().ToList() ?? new List<Dictionary<string, object>>();
            var schema = new Dictionary<string, Dictionary<string, object>>();
            foreach (var s in schemaList) if (s.TryGetValue("name", out var n) && n is string ns) schema[ns] = s;
            if (listOnly && schema.Count == 0) return 0;   // game has no achievements on Steam
            var pct = new Dictionary<string, double>();
            try
            {
                var gp = (V(V(J(Get($"https://api.steampowered.com/ISteamUserStats/GetGlobalAchievementPercentagesForApp/v2/?gameid={appid}")), "achievementpercentages"), "achievements") as IEnumerable)?.OfType<Dictionary<string, object>>();
                if (gp != null) foreach (var p in gp) pct[p["name"] as string] = Convert.ToDouble(p["percent"], System.Globalization.CultureInfo.InvariantCulture);
            }
            catch { }
            var set = new AchSet { Source = listOnly ? SteamListSource : "Steam", Updated = DateTime.Now, AppId = appid };
            if (listOnly) mine = schema.Keys.Select(k => new Dictionary<string, object> { { "apiname", k }, { "achieved", 0 }, { "unlocktime", 0 } }).ToList();
            foreach (var m in mine)
            {
                var api = V(m, "apiname") as string;
                if (api == null) continue;
                schema.TryGetValue(api, out var s);
                var un = m.TryGetValue("achieved", out var ach) && Convert.ToInt32(ach) == 1;
                set.Items.Add(new AchItem
                {
                    Name = (s != null && s.TryGetValue("displayName", out var dn) ? dn as string : null) ?? (m.TryGetValue("name", out var n) ? n as string : api),
                    Desc = (s != null && s.TryGetValue("description", out var d)) ? d as string : "",
                    Icon = s != null && s.TryGetValue(un ? "icon" : "icongray", out var ic) ? ic as string : null,
                    Unlocked = un, When = un && m.TryGetValue("unlocktime", out var ut) ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(Convert.ToInt64(ut)).ToLocalTime() : DateTime.MinValue,
                    Percent = pct.TryGetValue(api, out var pc) ? pc : 100
                });
            }
            Write("achievements", g.Id, set);
            return listOnly ? 2 : 1;
        }

        // ---------- RetroAchievements ----------
        /// <summary>1.3 (A-2): the full RA game list per console (games with a set; cached 7 days) instead of only the first 500 titles
        /// the user has played -> every emulated game with an RA set gets its list, even before it was played.
        /// Matching by normalized title (all " | " alternatives); hacks/homebrew/subsets are skipped. Hash matching = A-3 (later).</summary>
        private class RaCatalogue
        {
            private readonly MoreData m;
            private readonly Dictionary<int, Dictionary<string, int>> lists = new Dictionary<int, Dictionary<string, int>>();
            private readonly Dictionary<int, Dictionary<string, int>> hashes = new Dictionary<int, Dictionary<string, int>>();   // A-3: md5 -> RA game id
            public int ByHash, ByName;
            public RaCatalogue(MoreData m) { this.m = m; }

            // Playnite platform specification id -> RetroAchievements console id
            private static readonly Dictionary<string, int> Consoles = new Dictionary<string, int>
            {
                { "sega_genesis", 1 }, { "nintendo_64", 2 }, { "nintendo_super_nes", 3 }, { "nintendo_gameboy", 4 }, { "nintendo_gameboyadvance", 5 },
                { "nintendo_gameboycolor", 6 }, { "nintendo_nes", 7 }, { "nec_turbografx_16", 8 }, { "nec_supergrafx", 8 }, { "sega_cd", 9 }, { "sega_32x", 10 },
                { "sega_mastersystem", 11 }, { "sony_playstation", 12 }, { "atari_lynx", 13 }, { "snk_neogeopocket", 14 }, { "snk_neogeopocket_color", 14 },
                { "sega_gamegear", 15 }, { "nintendo_gamecube", 16 }, { "atari_jaguar", 17 }, { "nintendo_ds", 18 }, { "sony_playstation2", 21 },
                { "magnavox_odyssey_2", 23 }, { "pokemon_mini", 24 }, { "atari_2600", 25 }, { "arcade", 27 }, { "nintendo_virtualboy", 28 },
                { "microsoft_msx", 29 }, { "microsoft_msx2", 29 }, { "sega_sg1000", 33 }, { "amstrad_cpc", 37 }, { "apple_2", 38 }, { "sega_saturn", 39 },
                { "sega_dreamcast", 40 }, { "sony_psp", 41 }, { "3do", 43 }, { "coleco_vision", 44 }, { "mattel_intellivision", 45 }, { "vectrex", 46 },
                { "nec_pcfx", 49 }, { "atari_7800", 51 }, { "bandai_wonderswan", 53 }, { "bandai_wonderswan_color", 53 }, { "snk_neogeo_cd", 56 },
                { "nec_turbografx_cd", 76 }, { "nintendo_dsi", 78 },
            };

            public int Find(Game g)
            {
                var spec = g.Platforms?.Select(p => p.SpecificationId).FirstOrDefault(s => s != null && Consoles.ContainsKey(s));
                if (spec == null) return 0;
                var console = Consoles[spec];
                var list = List(console);
                if (list == null) return 0;
                // A-3: exact ROM fingerprint first (cartridge systems), then the title
                if (RomHash.Supports(console) && hashes.TryGetValue(console, out var hl) && hl.Count > 0 && g.Roms != null && g.Roms.Count > 0)
                {
                    string path; try { path = m.api.ExpandGameVariables(g, g.Roms[0].Path); } catch { path = null; }
                    var h = RomHash.Of(path, console, DataDir);
                    if (h != null && hl.TryGetValue(h, out var hid)) { ByHash++; return hid; }
                }
                foreach (var k in Keys(g.Name)) if (list.TryGetValue(k, out var id)) { ByName++; return id; }
                return 0;
            }

            private Dictionary<string, int> List(int console)
            {
                if (lists.TryGetValue(console, out var l)) return l;
                var dir = Path.Combine(DataDir, "ra-games"); Directory.CreateDirectory(dir);
                var f = Path.Combine(dir, console + ".h.json");   // A-3: lists with hashes (h=1)
                string text = null;
                if (File.Exists(f) && (DateTime.Now - File.GetLastWriteTime(f)).TotalDays < 7) text = File.ReadAllText(f);
                else
                {
                    try
                    {
                        Thread.Sleep(400);
                        text = Get($"https://retroachievements.org/API/API_GetGameList.php?i={console}&f=1&h=1&y={m.acc.RetroAchievementsApiKey}");
                        File.WriteAllText(f, text);
                    }
                    catch (Exception e) { m.rep.Line($"RetroAchievements game list {console}: {Redact(e.Message)}"); if (File.Exists(f)) text = File.ReadAllText(f); }
                }
                l = new Dictionary<string, int>(); var hl = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                if (text != null)
                    foreach (var x in (json.DeserializeObject(text) as IEnumerable)?.OfType<Dictionary<string, object>>() ?? Enumerable.Empty<Dictionary<string, object>>())
                    {
                        var title = x.TryGetValue("Title", out var tt) ? tt as string : null;
                        if (string.IsNullOrEmpty(title) || title.StartsWith("~") || title.Contains("[Subset")) continue;
                        var id = Convert.ToInt32(x["ID"]);
                        if (x.TryGetValue("Hashes", out var hs) && hs is IEnumerable he) foreach (var hv in he) if (hv is string hstr && hstr.Length == 32 && !hl.ContainsKey(hstr)) hl[hstr] = id;
                        foreach (var alt in title.Split('|'))
                            foreach (var k in Keys(alt)) if (!l.ContainsKey(k)) l[k] = id;
                    }
                lists[console] = l; hashes[console] = hl;
                return l;
            }

            /// <summary>Normalized keys, most exact first: full title, then without a leading/trailing article and without the subtitle.</summary>
            internal static IEnumerable<string> Keys(string name)
            {
                var s = Regex.Replace(name ?? "", @"\s*[\(\[].*?[\)\]]", " ").Trim();
                s = s.Normalize(NormalizationForm.FormD); s = new string(s.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
                s = s.Replace("&", " and ");
                var art = Regex.Match(s, @"^(?<a>.+?), (?<art>The|A|An)\b(?<rest>.*)$");
                if (art.Success) s = art.Groups["art"].Value + " " + art.Groups["a"].Value + art.Groups["rest"].Value;
                var full = Norm(s);
                if (full.Length > 0) yield return full;
                var noArt = Norm(Regex.Replace(s, @"^(The|A|An)\s+", "", RegexOptions.IgnoreCase));
                if (noArt.Length > 0 && noArt != full) yield return noArt;
                // 1.3 (A-9): "Final Fantasy III" = "Final Fantasy 3" (II..IX as whole words; X stays - "Mega Man X").
                // Keys are exact, so a different sequel number never matches.
                var arabic = Regex.Replace(s, @"\b(II|III|IV|V|VI|VII|VIII|IX)\b", m => Roman[m.Value]);
                if (arabic != s)
                {
                    var k1 = Norm(arabic); if (k1.Length > 0 && k1 != full && k1 != noArt) yield return k1;
                    var k2 = Norm(Regex.Replace(arabic, @"^(The|A|An)\s+", "", RegexOptions.IgnoreCase)); if (k2.Length > 0 && k2 != k1) yield return k2;
                }
            }
            private static readonly Dictionary<string, string> Roman = new Dictionary<string, string> { { "II", "2" }, { "III", "3" }, { "IV", "4" }, { "V", "5" }, { "VI", "6" }, { "VII", "7" }, { "VIII", "8" }, { "IX", "9" } };
        }

        private bool RaAch(Game g, int gameId)
        {
            Thread.Sleep(400);
            var info = J(Get($"https://retroachievements.org/API/API_GetGameInfoAndUserProgress.php?g={gameId}&u={Uri.EscapeDataString(acc.RetroAchievementsUser)}&y={acc.RetroAchievementsApiKey}"));
            var achs = (info?["Achievements"] as Dictionary<string, object>)?.Values.OfType<Dictionary<string, object>>().ToList();
            if (achs == null || achs.Count == 0) return false;
            var players = info.TryGetValue("NumDistinctPlayers", out var np) ? Convert.ToDouble(np) : 0;
            var set = new AchSet { Source = "RetroAchievements", Updated = DateTime.Now, RaId = gameId };
            foreach (var x in achs.OrderBy(a => a.TryGetValue("DisplayOrder", out var o) ? Convert.ToInt32(o) : 0))
            {
                var earned = (x.TryGetValue("DateEarnedHardcore", out var dh) ? dh as string : null) ?? (x.TryGetValue("DateEarned", out var de) ? de as string : null);
                var un = !string.IsNullOrEmpty(earned) && DateTime.TryParse(earned, out _);
                DateTime.TryParse(earned ?? "", out var when);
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
            var id = IgdbId(g, token);
            if (id <= 0) return false;
            var t = (json.DeserializeObject(Igdb(token, "game_time_to_beats", $"fields hastily,normally,completely; where game_id = {id};")) as IEnumerable)?.OfType<Dictionary<string, object>>().FirstOrDefault();
            if (t == null) return false;
            long V(string k) => t.TryGetValue(k, out var v) && v != null ? Convert.ToInt64(v) : 0;
            var ttb = new Ttb { Hastily = V("hastily"), Normally = V("normally"), Completely = V("completely"), Source = "IGDB" };
            if (ttb.Hastily + ttb.Normally + ttb.Completely == 0) return false;
            Write("ttb", g.Id, ttb);
            return true;
        }

        /// <summary>1.3 (L-5), one-shot: the first IGDB background run (2026-11-30 11:57-12:11) also took portrait screenshots.
        /// Those backgrounds are removed again (only files of that run that are still the game's background) so the game is retried landscape-only.</summary>
        private void UndoPortraitBackgrounds()
        {
            var marker = Path.Combine(DataDir, "igdb-portrait-undo.done");
            if (File.Exists(marker)) return;
            int n = 0;
            DateTime from = new DateTime(2026, 11, 30, 11, 56, 0), to = new DateTime(2026, 11, 30, 12, 11, 0);
            foreach (var g in api.Database.Games.Where(x => !string.IsNullOrEmpty(x.BackgroundImage)).ToList())
            {
                try
                {
                    var f = api.Database.GetFullFilePath(g.BackgroundImage);
                    if (!File.Exists(f) || !f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)) continue;
                    var t = File.GetCreationTime(f);
                    if (t < from || t > to) continue;
                    int w, h;
                    using (var fs = File.OpenRead(f)) { var fr = System.Windows.Media.Imaging.BitmapFrame.Create(fs, System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation, System.Windows.Media.Imaging.BitmapCacheOption.None); w = fr.PixelWidth; h = fr.PixelHeight; }
                    if (w >= h * 1.2) continue;
                    var old = g.BackgroundImage;
                    g.BackgroundImage = null;
                    api.Database.Games.Update(g);
                    try { api.Database.RemoveFile(old); } catch { }
                    n++;
                }
                catch { }
            }
            try { File.WriteAllText(marker, DateTime.Now.ToString("o") + " removed " + n); } catch { }
            rep.Line($"IGDB backgrounds: {n} portrait images of the first run removed (retried landscape-only)");
        }

        /// <summary>1.3 (L-5): background image from IGDB (artwork first, else a screenshot, 1080p) via the cached IGDB id.</summary>
        private bool IgdbBackground(Game g, string token)
        {
            var id = IgdbId(g, token);
            if (id <= 0) return false;
            string imageId = null;
            foreach (var ep in new[] { "artworks", "screenshots" })
            {
                var list = (json.DeserializeObject(Igdb(token, ep, $"fields image_id,width,height; where game = {id}; limit 10;")) as IEnumerable)?.OfType<Dictionary<string, object>>().ToList();
                int W(Dictionary<string, object> x, string k) { try { return V(x, k) is object v ? Convert.ToInt32(v) : 0; } catch { return 0; } }
                // landscape only (portrait arcade / DS dual-screen shots look wrong as a 16:9 background)
                imageId = list?.Where(x => W(x, "width") >= W(x, "height") * 1.2 && W(x, "height") > 0).OrderByDescending(x => W(x, "width"))
                              .Select(x => V(x, "image_id") as string).FirstOrDefault(x => !string.IsNullOrEmpty(x));
                if (imageId != null) break;
            }
            if (imageId == null || !Regex.IsMatch(imageId, "^[A-Za-z0-9_]+$")) return false;
            var tmp = Path.Combine(Path.GetTempPath(), "igdbbg_" + g.Id + ".jpg");
            try
            {
                using (var wc = new TimedWebClient()) { wc.Headers[HttpRequestHeader.UserAgent] = "Playnite ConsoleHub"; wc.DownloadFile($"https://images.igdb.com/igdb/image/upload/t_1080p/{imageId}.jpg", tmp); }
                if (new FileInfo(tmp).Length < 10 * 1024) return false;
                var gg = api.Database.Games[g.Id];
                if (gg == null || GameMedia.Background(gg) != null) return false;
                gg.BackgroundImage = api.Database.AddFile(tmp, gg.Id);
                api.Database.Games.Update(gg);
                return true;
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        /// <summary>1.3 (L-7): description from IGDB (summary, then storyline as a second paragraph) via the cached IGDB id.
        /// Only fills an empty description; plain text is HTML-encoded with line breaks kept.</summary>
        private bool IgdbDescription(Game g, string token)
        {
            var id = IgdbId(g, token);
            if (id <= 0) return false;
            var d = (json.DeserializeObject(Igdb(token, "games", $"fields summary,storyline; where id = {id};")) as IEnumerable)?.OfType<Dictionary<string, object>>().FirstOrDefault();
            if (d == null) return false;
            string P(string k) { var t = (V(d, k) as string ?? "").Trim(); return t.Length == 0 ? null : "<p>" + System.Net.WebUtility.HtmlEncode(t).Replace("\r\n", "\n").Replace("\n\n", "</p><p>").Replace("\n", "<br>") + "</p>"; }
            var text = string.Concat(P("summary"), P("storyline"));
            if (string.IsNullOrEmpty(text)) return false;
            var gg = api.Database.Games[g.Id];
            if (gg == null || !string.IsNullOrWhiteSpace(gg.Description)) return false;
            gg.Description = text;
            api.Database.Games.Update(gg);
            return true;
        }

        /// <summary>1.3 (L-6): exact YouTube id of the game's trailer from IGDB game_videos (via the cached IGDB id).
        /// Prefers a video named "trailer"; null when IGDB keys are missing or IGDB lists no video.</summary>
        internal string IgdbVideoId(Game g)
        {
            if (!acc.HasIgdb) return null;
            try
            {
                if (videoToken == null || DateTime.Now > videoTokenUntil) { videoToken = IgdbToken(); videoTokenUntil = DateTime.Now.AddHours(12); }
                if (videoToken == null) return null;
                var id = IgdbId(g, videoToken);
                if (id <= 0) return null;
                var list = (json.DeserializeObject(Igdb(videoToken, "game_videos", $"fields name,video_id; where game = {id}; limit 20;")) as IEnumerable)?.OfType<Dictionary<string, object>>().ToList();
                if (list == null) return null;
                var ok = list.Where(x => x.TryGetValue("video_id", out var v) && v is string vs && Regex.IsMatch(vs, "^[A-Za-z0-9_-]{11}$")).ToList();
                string Name(Dictionary<string, object> x) => (x.TryGetValue("name", out var n) ? n as string : null) ?? "";
                var best = ok.FirstOrDefault(x => Regex.IsMatch(Name(x), @"(?i)\btrailer\b") && !Regex.IsMatch(Name(x), @"(?i)\b(review|gameplay|walkthrough|longplay)\b"))
                           ?? ok.FirstOrDefault(x => !Regex.IsMatch(Name(x), @"(?i)\b(review|walkthrough|longplay)\b"));
                return best?["video_id"] as string;
            }
            catch { return null; }
        }
        private string videoToken; private DateTime videoTokenUntil;

        // ---------- 1.3 (L-4): IGDB matching ----------
        private static Dictionary<string, string> igdbIds;
        private static readonly object igdbGate = new object();
        private string IgdbIdFile => Path.Combine(DataDir, "igdb-ids.txt");

        /// <summary>IGDB game id for a Playnite game, cached per game (gameId|igdbId|name; a rename searches again).
        /// The search compares the name and IGDB's alternative names with the same normalized keys as RetroAchievements
        /// (article, roman numerals, punctuation); a hit on the title without the subtitle needs the same release year.
        /// Platform and year only rank among real name matches - the first search hit is never taken blindly (was before 1.3).</summary>
        internal int IgdbId(Game g, string token)
        {
            lock (igdbGate)
            {
                if (igdbIds == null)
                {
                    igdbIds = new Dictionary<string, string>();
                    try { if (File.Exists(IgdbIdFile)) foreach (var l in File.ReadAllLines(IgdbIdFile)) { var p = l.Split('|'); if (p.Length >= 3) igdbIds[p[0]] = p[1] + "|" + p[2]; } } catch { }
                }
                if (igdbIds.TryGetValue(g.Id.ToString(), out var hit)) { var p = hit.Split('|'); if (p.Length == 2 && p[1] == Clean(RecompInfo.SearchName(g)) && int.TryParse(p[0], out var cid)) return cid; }
            }
            var name = Regex.Replace(RecompInfo.SearchName(g) ?? "", @"\s*[\(\[].*$", "").Replace("\"", "").Trim();
            var want = new HashSet<string>(RaCatalogue.Keys(name));
            var main = Regex.Split(name, @"\s+-\s+|:\s+")[0].Trim();
            var wantMain = main.Length >= 3 && main != name ? new HashSet<string>(RaCatalogue.Keys(main)) : new HashSet<string>();
            var year = g.ReleaseDate?.Year ?? 0;
            var plats = new HashSet<int>((g.Platforms ?? new List<Platform>()).Select(p => p.SpecificationId).Where(x => x != null && IgdbPlatforms.ContainsKey(x)).Select(x => IgdbPlatforms[x]));
            int best = 0, bestScore = 0;
            foreach (var q in new[] { name, main }.Distinct())
            {
                if (q.Length < 2) continue;
                var list = (json.DeserializeObject(Igdb(token, "games", $"search \"{q}\"; fields id,name,alternative_names.name,first_release_date,platforms; limit 10;")) as IEnumerable)?.OfType<Dictionary<string, object>>().ToList();
                foreach (var c in list ?? new List<Dictionary<string, object>>())
                {
                    var names = new List<string>();
                    if (V(c, "name") is string cn) names.Add(cn);
                    if (V(c, "alternative_names") is IEnumerable alts) foreach (var a in alts.OfType<Dictionary<string, object>>()) if (V(a, "name") is string an) names.Add(an);
                    var keys = new HashSet<string>(names.SelectMany(RaCatalogue.Keys));
                    int cy = 0; if (V(c, "first_release_date") is object fr) try { cy = new DateTime(1970, 1, 1).AddSeconds(Convert.ToInt64(fr)).Year; } catch { }
                    int score = 0;
                    if (keys.Overlaps(want)) score = 100;
                    else if (wantMain.Count > 0 && keys.Overlaps(wantMain) && year > 0 && cy == year) score = 60;
                    if (score == 0) continue;
                    if (year > 0 && cy == year) score += 5;
                    if (plats.Count > 0 && V(c, "platforms") is IEnumerable cp && cp.Cast<object>().Any(x => { try { return plats.Contains(Convert.ToInt32(x)); } catch { return false; } })) score += 10;
                    if (score > bestScore && V(c, "id") is object cid2) { bestScore = score; best = Convert.ToInt32(cid2); }
                }
                if (bestScore >= 100) break;
            }
            if (best > 0)
                lock (igdbGate)
                {
                    igdbIds[g.Id.ToString()] = best + "|" + Clean(RecompInfo.SearchName(g));
                    try { File.WriteAllLines(IgdbIdFile, igdbIds.Select(kv => kv.Key + "|" + kv.Value)); } catch { }
                }
            return best;
        }
        private static string Clean(string n) => (n ?? "").Replace("|", " ");

        // Playnite platform specification id -> IGDB platform id (ranking only)
        private static readonly Dictionary<string, int> IgdbPlatforms = new Dictionary<string, int>
        {
            { "pc_windows", 6 }, { "pc_dos", 13 }, { "nintendo_nes", 18 }, { "nintendo_super_nes", 19 }, { "nintendo_64", 4 }, { "nintendo_gameboy", 33 },
            { "nintendo_gameboycolor", 22 }, { "nintendo_gameboyadvance", 24 }, { "nintendo_ds", 20 }, { "nintendo_3ds", 37 }, { "nintendo_gamecube", 21 },
            { "nintendo_wii", 5 }, { "nintendo_wiiu", 41 }, { "nintendo_switch", 130 }, { "nintendo_virtualboy", 87 }, { "sony_playstation", 7 },
            { "sony_playstation2", 8 }, { "sony_playstation3", 9 }, { "sony_psp", 38 }, { "sony_vita", 46 }, { "sega_genesis", 29 }, { "sega_mastersystem", 64 },
            { "sega_gamegear", 35 }, { "sega_saturn", 32 }, { "sega_dreamcast", 23 }, { "sega_cd", 78 }, { "sega_32x", 30 }, { "xbox", 11 }, { "xbox360", 12 },
            { "atari_2600", 59 }, { "atari_lynx", 61 }, { "atari_jaguar", 62 }, { "nec_turbografx_16", 86 }, { "bandai_wonderswan", 57 }, { "microsoft_msx", 27 },
            { "mattel_intellivision", 67 }, { "commodore_64", 15 }, { "commodore_amiga", 16 }, { "arcade", 52 },
        };

        private static string Norm(string s) => Regex.Replace((s ?? "").ToLowerInvariant().Replace("é", "e"), "[^a-z0-9]", "");
        private static Dictionary<string, object> J(string s) => json.DeserializeObject(s) as Dictionary<string, object>;
        private static string Get(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var wc = new TimedWebClient { Encoding = Encoding.UTF8 }) { wc.Headers[HttpRequestHeader.UserAgent] = "Playnite ConsoleHub"; return wc.DownloadString(url); }
        }
    }
}
