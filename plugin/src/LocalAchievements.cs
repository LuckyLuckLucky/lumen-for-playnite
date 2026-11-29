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
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    /// <summary>
    /// Erfolge eigenständiger PC-Spiele (ohne Steam-Konto) – liest die Erfolgsdaten, die die Spiele selbst auf diesem PC schreiben,
    /// so wie es SuccessStory mit seiner "lokalen" Quelle macht:
    ///  - Definitionen (Name, Beschreibung, Symbol): steam_settings\achievements.json im Spielordner (bzw. in "... Saves\&lt;AppId&gt;")
    ///  - Fortschritt: GSE/Goldberg-Saves (achievements.json), Steam\CODEX und RUNE (achievements.ini), OnlineFix (Stats\Achievements.ini),
    ///    EMPRESS (remote\...\achievements.json)
    ///  - Seltenheit: öffentliche Steam-Statistik (globaler Anteil, ohne Konto)
    /// AppId: steam_appid.txt / steam_emu.ini / steam_settings im Spielordner, sonst die Steam-Shop-Zuordnung.
    /// </summary>
    internal class LocalAchievements
    {
        private static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        private readonly IPlayniteAPI api; private readonly Reporter rep; private readonly string dataDir;
        private readonly string appdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        private readonly string pub = Environment.GetEnvironmentVariable("PUBLIC") ?? @"C:\Users\Public";

        public LocalAchievements(IPlayniteAPI api, Reporter rep, string dataDir) { this.api = api; this.rep = rep; this.dataDir = dataDir; }

        public void Run()
        {
            int n = 0;
            foreach (var g in api.Database.Games.Where(x => x.IsInstalled && !x.Hidden && x.PluginId == Guid.Empty && !string.IsNullOrEmpty(x.InstallDirectory)).ToList())
            {
                try { if (Build(g)) n++; }
                catch (Exception e) { rep.Line($"Local achievements {g.Name}: {e.Message}"); }
            }
            rep.Line($"Local achievements (standalone games): {n} games detected");
        }

        internal bool Build(Game g)
        {
            string dir; try { dir = api.ExpandGameVariables(g, g.InstallDirectory); } catch { dir = g.InstallDirectory; }
            if (!Directory.Exists(dir) || dir.TrimEnd('\\').Length <= 3) return false;
            string defsFile;
            var appid = FindAppId(g, dir, out defsFile);
            if (appid == null) return false;

            // Definitionen
            var defs = new List<Dictionary<string, object>>();
            var defsDir = defsFile != null ? Path.GetDirectoryName(defsFile) : null;
            foreach (var cand in new[] { defsFile, Path.Combine(appdata, "GSE Saves", appid, "achievements.json"), Path.Combine(appdata, "Goldberg SteamEmu Saves", appid, "achievements.json") })
            {
                if (cand == null || !File.Exists(cand)) continue;
                if (json.DeserializeObject(File.ReadAllText(cand)) is object[] arr) { defs = arr.OfType<Dictionary<string, object>>().ToList(); defsDir = defsDir ?? Path.GetDirectoryName(cand); break; }
            }
            // Fortschritt
            var unlocked = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            var any = false;
            foreach (var f in new[] { Path.Combine(appdata, "GSE Saves", appid, "achievements.json"), Path.Combine(appdata, "GSE Saves", appid, "remote", "achievements.json"),
                                      Path.Combine(appdata, "Goldberg SteamEmu Saves", appid, "achievements.json") }
                              .Concat(SafeFiles(Path.Combine(pub, "Documents", "EMPRESS", appid), "achievements.json")))
            {
                if (!File.Exists(f)) continue;
                if (json.DeserializeObject(File.ReadAllText(f)) is Dictionary<string, object> obj)
                {
                    any = true;
                    foreach (var kv in obj)
                        if (kv.Value is Dictionary<string, object> v && v.TryGetValue("earned", out var e) && e is bool eb && eb)
                            unlocked[kv.Key] = v.TryGetValue("earned_time", out var t) ? Epoch(Convert.ToInt64(t)) : DateTime.MinValue;
                }
            }
            foreach (var f in new[] { Path.Combine(pub, "Documents", "Steam", "CODEX", appid, "achievements.ini"), Path.Combine(pub, "Documents", "Steam", "RUNE", appid, "achievements.ini"),
                                      Path.Combine(appdata, "Steam", "CODEX", appid, "achievements.ini"), Path.Combine(pub, "Documents", "OnlineFix", appid, "Stats", "Achievements.ini") })
            {
                if (!File.Exists(f)) continue;
                any = true;
                foreach (var sec in Ini(f))
                {
                    if (sec.Key.Equals("SteamAchievements", StringComparison.OrdinalIgnoreCase)) continue;
                    var s = sec.Value;
                    var ach = Val(s, "Achieved") ?? Val(s, "achieved");
                    if (ach == "1" || (ach ?? "").Equals("true", StringComparison.OrdinalIgnoreCase))
                    {
                        long.TryParse(Val(s, "UnlockTime") ?? Val(s, "timestamp") ?? "0", out var ts);
                        unlocked[sec.Key] = ts > 0 ? Epoch(ts) : DateTime.MinValue;
                    }
                }
            }
            if (defs.Count == 0 && !any) return false;

            var pct = GlobalPercent(appid);
            var set = new MoreData.AchSet { Source = L.T("Save data on this PC"), Updated = DateTime.Now };
            var schema = Schema(appid);
            if (schema.Count > 0)
            {
                // offizielle Liste (deutsche Namen, Symbole, Seltenheit) – Fortschritt per internem Namen oder Nummer zugeordnet
                foreach (var a in schema)
                {
                    var iname = a.TryGetValue("internal_name", out var nm) ? nm as string : "";
                    var ikey = a.TryGetValue("internal_key", out var ik) ? Convert.ToString(ik) : "";
                    DateTime when;
                    var un = unlocked.TryGetValue(iname, out when) || (ikey.Length > 0 && unlocked.TryGetValue(ikey, out when));
                    double pc = 100; if (a.TryGetValue("player_percent_unlocked", out var pp)) double.TryParse(Convert.ToString(pp, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out pc);
                    var icon = (un ? (a.TryGetValue("icon", out var i1) ? i1 : null) : (a.TryGetValue("icon_gray", out var i2) ? i2 : null)) as string;
                    set.Items.Add(new MoreData.AchItem
                    {
                        Name = (a.TryGetValue("localized_name", out var ln) ? ln as string : null) ?? iname,
                        Desc = a.TryGetValue("localized_desc", out var ld) ? ld as string : "",
                        Icon = string.IsNullOrEmpty(icon) ? null : $"https://cdn.akamai.steamstatic.com/steamcommunity/public/images/apps/{appid}/{icon}",
                        Unlocked = un, When = when, Percent = pc
                    });
                }
            }
            else if (defs.Count > 0)
            {
                foreach (var d in defs)
                {
                    var api = d.TryGetValue("name", out var nm) ? nm as string : null;
                    if (api == null) continue;
                    var un = unlocked.TryGetValue(api, out var when);
                    set.Items.Add(new MoreData.AchItem
                    {
                        Name = Text(d, "displayName") ?? api, Desc = Text(d, "description") ?? "",
                        Icon = IconPath(defsDir, (un ? (d.TryGetValue("icon", out var i1) ? i1 : null) : (d.TryGetValue("icongray", out var i2) ? i2 : null)) as string),
                        Unlocked = un, When = when, Percent = pct.TryGetValue(api, out var p) ? p : 100
                    });
                }
            }
            else
            {
                // keine Definitionen: alle Erfolge aus der öffentlichen Steam-Statistik (Namen = API-Namen), Fortschritt aus dem Spielstand
                foreach (var kv in pct)
                    set.Items.Add(new MoreData.AchItem { Name = Pretty(kv.Key), Desc = "", Unlocked = unlocked.TryGetValue(kv.Key, out var w), When = w, Percent = kv.Value });
                foreach (var kv in unlocked.Where(u => !pct.ContainsKey(u.Key)))
                    set.Items.Add(new MoreData.AchItem { Name = Pretty(kv.Key), Desc = "", Unlocked = true, When = kv.Value });
            }
            if (set.Items.Count == 0) return false;
            var outDir = Path.Combine(dataDir, "achievements"); Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, g.Id + ".json"), json.Serialize(set));
            return true;
        }

        /// <summary>AppId aus Dateien im Spielordner (bis 4 Ebenen), sonst Steam-Shop-Zuordnung über den Namen.</summary>
        private static readonly Dictionary<Guid, Tuple<string, string>> idCache = new Dictionary<Guid, Tuple<string, string>>();
        /// <summary>Steam-AppId eines eigenständigen Spiels (nach dem ersten Erfolgs-Lauf bekannt), sonst null.</summary>
        internal static string AppIdOf(Guid id) { lock (idCache) return idCache.TryGetValue(id, out var t) ? t.Item1 : null; }

        private string FindAppId(Game g, string dir, out string defsFile)
        {
            lock (idCache) if (idCache.TryGetValue(g.Id, out var hit)) { defsFile = hit.Item2; return hit.Item1; }
            var r = FindAppIdUncached(g, dir, out defsFile);
            lock (idCache) idCache[g.Id] = Tuple.Create(r, defsFile);
            return r;
        }

        private string FindAppIdUncached(Game g, string dir, out string defsFile)
        {
            defsFile = null; string id = null;
            foreach (var f in SafeFiles(dir, "*", 4))
            {
                var name = Path.GetFileName(f).ToLowerInvariant();
                if (name == "achievements.json" && Path.GetFileName(Path.GetDirectoryName(f)).Equals("steam_settings", StringComparison.OrdinalIgnoreCase)) defsFile = defsFile ?? f;
                if (id != null) continue;
                try
                {
                    if (name == "steam_appid.txt") { var t = File.ReadAllText(f).Trim(); if (Regex.IsMatch(t, @"^\d{3,9}$")) id = t; }
                    else if (name == "steam_emu.ini" || name == "onlinefix.ini" || name == "cream_api.ini")
                    {
                        var m = Regex.Match(File.ReadAllText(f), @"(?im)^\s*(AppId|RealAppId)\s*=\s*(\d{3,9})");
                        if (m.Success) id = m.Groups[2].Value;
                    }
                }
                catch { }
            }
            if (id != null) return id;
            var cache = Path.Combine(dataDir, "steam-appids.txt");
            if (File.Exists(cache)) foreach (var l in File.ReadAllLines(cache)) { var p = l.Split('|'); if (p.Length == 2 && p[0] == g.Name && p[1] != "0") return p[1]; }
            return null;
        }

        private static IEnumerable<string> SafeFiles(string dir, string pattern, int depth = 3)
        {
            if (!Directory.Exists(dir)) yield break;
            var stack = new Stack<Tuple<string, int>>(); stack.Push(Tuple.Create(dir, 0)); int seen = 0;
            while (stack.Count > 0 && seen < 20000)
            {
                var cur = stack.Pop(); string[] files = new string[0], subs = new string[0];
                try { files = Directory.GetFiles(cur.Item1, pattern); subs = cur.Item2 < depth ? Directory.GetDirectories(cur.Item1) : new string[0]; } catch { }
                foreach (var f in files) { seen++; yield return f; }
                foreach (var s in subs) stack.Push(Tuple.Create(s, cur.Item2 + 1));
            }
        }

        /// <summary>Offizielle Erfolgsliste eines Spiels (öffentliche Steam-Schnittstelle, ohne Konto/Schlüssel), 14 Tage zwischengespeichert.</summary>
        private List<Dictionary<string, object>> Schema(string appid)
        {
            var cacheDir = Path.Combine(dataDir, "achievement-schema"); var cf = Path.Combine(cacheDir, appid + ".json");
            try
            {
                string txt;
                if (File.Exists(cf) && (DateTime.Now - File.GetLastWriteTime(cf)).TotalDays < 14) txt = File.ReadAllText(cf);
                else
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (var wc = new TimedWebClient { Encoding = Encoding.UTF8 }) txt = wc.DownloadString($"https://api.steampowered.com/IPlayerService/GetGameAchievements/v1/?appid={appid}&language=german");
                    Directory.CreateDirectory(cacheDir); File.WriteAllText(cf, txt);
                }
                var list = ((json.DeserializeObject(txt) as Dictionary<string, object>)?["response"] as Dictionary<string, object>)?["achievements"] as IEnumerable;
                return list?.OfType<Dictionary<string, object>>().ToList() ?? new List<Dictionary<string, object>>();
            }
            catch { return new List<Dictionary<string, object>>(); }
        }

        private Dictionary<string, double> GlobalPercent(string appid)
        {
            var res = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var cacheDir = Path.Combine(dataDir, "achievement-global"); var cf = Path.Combine(cacheDir, appid + ".json");
            try
            {
                string txt;
                if (File.Exists(cf) && (DateTime.Now - File.GetLastWriteTime(cf)).TotalDays < 14) txt = File.ReadAllText(cf);
                else
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (var wc = new TimedWebClient { Encoding = Encoding.UTF8 }) txt = wc.DownloadString($"https://api.steampowered.com/ISteamUserStats/GetGlobalAchievementPercentagesForApp/v2/?gameid={appid}");
                    Directory.CreateDirectory(cacheDir); File.WriteAllText(cf, txt);
                }
                var list = ((json.DeserializeObject(txt) as Dictionary<string, object>)?["achievementpercentages"] as Dictionary<string, object>)?["achievements"] as IEnumerable;
                foreach (var a in list?.OfType<Dictionary<string, object>>() ?? Enumerable.Empty<Dictionary<string, object>>())
                    res[a["name"] as string] = Convert.ToDouble(a["percent"], System.Globalization.CultureInfo.InvariantCulture);
            }
            catch { }
            return res;
        }

        private static string Text(Dictionary<string, object> d, string k)
        {
            if (!d.TryGetValue(k, out var v) || v == null) return null;
            if (v is string s) return s.Trim();
            if (v is Dictionary<string, object> lang) return ((lang.TryGetValue("german", out var de) ? de : null) ?? (lang.TryGetValue("english", out var en) ? en : null) ?? lang.Values.FirstOrDefault()) as string;
            return null;
        }

        private static string IconPath(string dir, string rel)
        {
            if (string.IsNullOrEmpty(rel)) return null;
            if (rel.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return rel;
            if (dir == null) return null;
            var p = Path.Combine(dir, rel.Replace('/', '\\'));
            return File.Exists(p) ? p : null;
        }

        private static string Pretty(string api) =>
            System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Regex.Replace(api ?? "", @"^(ACH|ACHIEVEMENT|NEW_ACHIEVEMENT)_+", "", RegexOptions.IgnoreCase).Replace('_', ' ').ToLowerInvariant());

        private static DateTime Epoch(long s) => s <= 0 ? DateTime.MinValue : new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(s).ToLocalTime();

        private static Dictionary<string, Dictionary<string, string>> Ini(string file)
        {
            var res = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> cur = null;
            foreach (var raw in File.ReadAllLines(file))
            {
                var l = raw.Trim();
                if (l.StartsWith("[") && l.EndsWith("]")) { cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); res[l.Substring(1, l.Length - 2)] = cur; continue; }
                var i = l.IndexOf('='); if (cur == null || i <= 0) continue;
                cur[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            }
            return res;
        }
        private static string Val(Dictionary<string, string> s, string k) => s.TryGetValue(k, out var v) ? v : null;
    }
}
