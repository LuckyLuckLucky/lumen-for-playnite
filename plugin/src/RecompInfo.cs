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
    /// 1.3 (L-9): what a recompilation really is, read from its public GitHub repo (no login, cached 30 days):
    /// the original game's name (description "recompilation/port of X", else the project name without recomp words)
    /// and the original console (repo topics). SteamGridDB / IGDB search with that name instead of "MKW Recomp";
    /// the repo description (or the latest release notes) is added to the generic recomp description.
    /// </summary>
    internal static class RecompInfo
    {
        internal class Info { public string Repo { get; set; } public string Checked { get; set; } public string Name { get; set; } public string Console { get; set; } public string About { get; set; }
                              // 1.5-4: latest GitHub release (checked at most every 20 h, conditional request with ETag; kept when offline)
                              public string RelTag { get; set; } public string RelUrl { get; set; } public string RelDate { get; set; } public string RelNotes { get; set; } public string RelEtag { get; set; } public string RelChecked { get; set; } }

        private static Dictionary<string, Info> cache;
        private static string file;
        private static readonly object gate = new object();
        private static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        private static void Load(string dataDir)
        {
            lock (gate)
            {
                if (cache != null) return;
                file = Path.Combine(dataDir, "recomp-github.json");
                try { cache = File.Exists(file) ? json.Deserialize<Dictionary<string, Info>>(File.ReadAllText(file)) : null; } catch { }
                cache = cache ?? new Dictionary<string, Info>();
            }
        }

        /// <summary>Name to search art/metadata with: the original game for a recomp, else the game's own name.</summary>
        internal static string SearchName(Game g)
        {
            if (g == null || !Recompilations.Is(g)) return g?.Name;
            // Quiver already names the game ("The Legend of Zelda: Link's Awakening") - keep that unless it is a project name ("TotK Recomp")
            if ((g.GameId ?? "").StartsWith(Recompilations.Prefix) && StripRecompWords(g.Name) == (g.Name ?? "").Trim()) return g.Name;
            lock (gate)
                if (cache != null && cache.TryGetValue(g.GameId ?? "", out var i) && !string.IsNullOrEmpty(i.Name)) return i.Name;
            var s = StripRecompWords(g.Name);
            return s.Length >= 4 ? s : g.Name;
        }

        private static readonly Regex RecompWords = new Regex(@"(?i)(\s*[-:]\s*)?\b(recomp(iled|ilation)?|decomp(iled|ilation)?|pc[\s-]?port|port|online|launcher|remastered\s+plus)\b|\s*\((longshot)\)|\s*\bnative\b", RegexOptions.Compiled);
        internal static string StripRecompWords(string name)
        {
            var s = Regex.Replace(name ?? "", @"(?i)wiicompiled", "Wii");
            s = RecompWords.Replace(s, "");
            s = Regex.Replace(s, @"[-_]+", " ");
            return Regex.Replace(s, @"\s{2,}", " ").Trim(' ', ':', '-');
        }

        // "recompilation of The Legend of Zelda: Tears of the Kingdom to native Windows", "of the Xbox 360 version of Need for Speed: Most Wanted (2005)",
        // "of Mario Kart 8 Deluxe 4.0.1 for Windows" - the name ends before a platform phrase, a version number or punctuation (":" belongs to names)
        private static readonly Regex OfGame = new Regex(
            @"(?i)\b(?:recomp(?:ilation)?|decomp(?:ilation)?|port|re-?implementation|recreation|reverse[- ]engineering)\s+of\s+(?:the\s+(?:[\w-]+\s+){1,3}version\s+of\s+)?(?:(?:nintendo\s+64|n64|wii\s*u|switch|gamecube|snes|xbox\s*360|nintendo\s+switch)(?:'s)?\s+(?:game\s+)?)?[""“]?(?<g>[A-Z0-9][^.,;()\[\]""”!]{2,70}?)[""”]?(?=\s+(?:for|to|on|into)\s+(?:the\s+)?(?:pc|windows|linux|mac|macos|native|modern|x64|web)\b|\s+(?:that|which|with|using|by|from|as)\b|\s+v?\d+\.\d|\s*[.,;(!]|$)",
            RegexOptions.Compiled);

        private static readonly (string topic, string name)[] Topics =
        {
            ("n64", "Nintendo 64"), ("nintendo-64", "Nintendo 64"), ("gamecube", "GameCube"), ("wiiu", "Wii U"), ("wii-u", "Wii U"), ("wii", "Wii"),
            ("switch2", "Switch 2"), ("nintendo-switch", "Switch"), ("switch", "Switch"), ("snes", "SNES"), ("nes", "NES"), ("gba", "Game Boy Advance"),
            ("nds", "DS"), ("3ds", "3DS"), ("ps1", "PS1"), ("psx", "PS1"), ("ps2", "PS2"), ("ps3", "PS3"), ("xbox360", "Xbox 360"), ("xbox-360", "Xbox 360"), ("dreamcast", "Dreamcast"),
        };

        /// <summary>Pipeline step: refresh repo info (max once per 30 days per repo; GitHub allows 60 anonymous requests per hour).</summary>
        internal static void Refresh(IPlayniteAPI api, Reporter rep, string dataDir, List<Recompilations.App> apps)
        {
            Load(dataDir);
            int asked = 0, named = 0;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            foreach (var a in apps.Where(x => !string.IsNullOrEmpty(x.Repo) && Regex.IsMatch(x.Repo, @"^[\w.-]+/[\w.-]+$")))
            {
                Info old;
                lock (gate) cache.TryGetValue(a.Id, out old);
                if (old != null && old.Repo == a.Repo && DateTime.TryParseExact(old.Checked, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var d) && (DateTime.Now - d).TotalDays < 30) continue;
                if (asked >= 25) break;   // stays well below the anonymous rate limit; the rest follows next run
                var info = new Info { Repo = a.Repo, Checked = DateTime.Now.ToString("yyyyMMdd"), RelTag = old?.RelTag, RelUrl = old?.RelUrl, RelDate = old?.RelDate, RelNotes = old?.RelNotes, RelEtag = old?.RelEtag, RelChecked = old?.RelChecked };   // keep the release check (1.5-4)
                try
                {
                    asked++;
                    var r = json.DeserializeObject(Get("https://api.github.com/repos/" + a.Repo)) as Dictionary<string, object>;
                    var desc = (r != null && r.TryGetValue("description", out var dv) ? dv as string : null)?.Trim();
                    var topics = (r != null && r.TryGetValue("topics", out var tv) ? tv as IEnumerable : null)?.OfType<string>().Select(t => t.ToLowerInvariant()).ToList() ?? new List<string>();
                    info.Console = Topics.FirstOrDefault(t => topics.Contains(t.topic)).name;
                    var m = desc != null ? OfGame.Match(desc) : Match.Empty;
                    if (m.Success) info.Name = Regex.Replace(m.Groups["g"].Value, @"(?i)\s+(game|video game)$", "").Trim();
                    // RecompLauncher ids are project names ("smm2recomp"); a short repo description is often the plain name ("Super Mario Maker 2 Recomp")
                    else if (!a.Id.StartsWith(Recompilations.Prefix) && desc != null && desc.Split(' ').Length <= 6 && RecompWords.IsMatch(desc))
                    { var n = StripRecompWords(desc); if (n.Length >= 4) info.Name = n; }
                    if (string.IsNullOrEmpty(desc))
                    {
                        asked++;
                        try
                        {
                            var rel = json.DeserializeObject(Get("https://api.github.com/repos/" + a.Repo + "/releases/latest")) as Dictionary<string, object>;
                            desc = (rel != null && rel.TryGetValue("body", out var bv) ? bv as string : null)?.Trim();
                            if (desc != null)
                            {
                                // release notes are often only download links / badges - keep real sentences only
                                desc = Regex.Replace(desc, @"<[^>]+>|!?\[[^\]]*\]\([^)]*\)|https?://\S+", " ");
                                desc = string.Join("\n", desc.Split('\n').Select(l => Regex.Replace(l, @"[#*`>_]", "").Trim())
                                                       .Where(l => l.Length > 0 && !Regex.IsMatch(l, @"(?i)download|^!|^[\w-]{8}-[\w-]{4}-")));
                                if (desc.Length < 60) desc = null;
                            }
                            if (desc != null && desc.Length > 600) desc = desc.Substring(0, 600).TrimEnd() + " …";
                        }
                        catch { }
                    }
                    info.About = string.IsNullOrEmpty(desc) ? null : desc;
                }
                catch (Exception e) { rep.Line($"Recompilation info {a.Repo}: {e.Message}"); info.Checked = DateTime.Now.AddDays(-23).ToString("yyyyMMdd"); }   // error: try again in a week
                lock (gate) cache[a.Id] = info;
                if (!string.IsNullOrEmpty(info.Name)) named++;
            }
            lock (gate) try { File.WriteAllText(file, json.Serialize(cache)); } catch { }
            Apply(api, apps);
            if (asked > 0) rep.Line($"Recompilation info: {asked} GitHub requests, {named} original game names found");
            try { Releases(api, rep, apps); } catch (Exception e) { rep.Line("Recompilation releases: " + e.Message); }
        }

        /// <summary>1.5-4: "new version available" for installed ports: latest GitHub release vs the installed version
        /// (Quiver: version.txt, RecompLauncher: its library). Anonymous API, one conditional request per repo and 20 h
        /// (a 304 answer does not count against GitHub's limit); offline / errors keep the last known release. Link only.</summary>
        internal static void Releases(IPlayniteAPI api, Reporter rep, List<Recompilations.App> apps, bool network = true)
        {
            int asked = 0, unchanged = 0, failed = 0;
            var stamp = DateTime.Now.ToString("yyyyMMddHH");
            foreach (var a in apps.Where(x => network && x.Installed && !string.IsNullOrEmpty(x.Repo) && Regex.IsMatch(x.Repo, @"^[\w.-]+/[\w.-]+$")))
            {
                Info i;
                lock (gate) { if (!cache.TryGetValue(a.Id, out i)) { i = new Info { Repo = a.Repo, Checked = DateTime.Now.AddDays(-31).ToString("yyyyMMdd") }; cache[a.Id] = i; } }
                if (DateTime.TryParseExact(i.RelChecked, "yyyyMMddHH", null, System.Globalization.DateTimeStyles.None, out var last) && (DateTime.Now - last).TotalHours < 20) continue;
                if (asked >= 30) break;
                asked++;
                try
                {
                    var body = GetIfChanged("https://api.github.com/repos/" + a.Repo + "/releases/latest", i.RelEtag, out var etag, out var status);
                    if (status == 304) unchanged++;
                    else if (status == 404) { i.RelTag = null; i.RelUrl = null; i.RelNotes = null; i.RelEtag = null; }   // no release (yet)
                    else if (body != null && json.DeserializeObject(body) is Dictionary<string, object> r)
                    {
                        string S(string k) => r.TryGetValue(k, out var v) ? v as string : null;
                        i.RelTag = S("tag_name"); i.RelUrl = S("html_url"); i.RelDate = S("published_at"); i.RelEtag = etag;
                        var notes = Regex.Replace(S("body") ?? "", @"<[^>]+>|!\[[^\]]*\]\([^)]*\)", "");
                        notes = Regex.Replace(notes, @"\[([^\]]*)\]\([^)]*\)", "$1");
                        notes = string.Join("\n", notes.Replace("\r\n", "\n").Split('\n').Select(l => Regex.Replace(l, @"^\s*#+\s*|[*`_]{1,3}", "").TrimEnd()));
                        notes = Regex.Replace(notes, @"\n{3,}", "\n\n").Trim();
                        i.RelNotes = notes.Length == 0 ? null : notes.Length > 4000 ? notes.Substring(0, 4000).TrimEnd() + " …" : notes;
                    }
                    i.RelChecked = stamp;
                }
                catch (Exception e) { failed++; rep.Line($"Recompilation release {a.Repo}: {e.Message}"); }   // keep the stale copy, try again next run
            }
            if (network) lock (gate) try { File.WriteAllText(file, json.Serialize(cache)); } catch { }

            var db = api.Database; var ignored = new HashSet<string>(HubSettings.Current.IgnoredUpdates);
            var found = new Dictionary<Guid, UpdateScanner.Info>();
            foreach (var a in apps.Where(x => x.Installed))
            {
                Info i; lock (gate) cache.TryGetValue(a.Id, out i);
                var latest = i?.RelTag;
                if (!Newer(latest, a.Version) || string.Equals(Norm(a.Skipped), Norm(latest))) continue;   // Quiver's own "skip this update" counts too
                var g = db.Games.FirstOrDefault(x => x.GameId == a.Id && x.PluginId == Guid.Empty)
                     ?? db.Games.FirstOrDefault(x => x.PluginId == Guid.Empty && Recompilations.Is(x) && a.Dir != null && string.Equals(x.InstallDirectory, a.Dir, StringComparison.OrdinalIgnoreCase));
                if (g == null || ignored.Contains(g.Id.ToString())) continue;
                DateTime.TryParse(i.RelDate, null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var pub);
                DateTime inst = DateTime.MinValue; try { inst = File.GetLastWriteTime(a.Exe); } catch { }
                found[g.Id] = new UpdateScanner.Info { Recomp = true, Title = L.T("New version ") + latest, Url = i.RelUrl, PatchDate = pub.ToLocalTime(), Installed = inst, Count = 1,
                                                       InstalledVersion = a.Version, LatestVersion = latest, Notes = i.RelNotes };
            }
            UpdateScanner.SetRecomp(found);
            if (network) rep.Line($"Recompilation releases: {asked} checked ({unchanged} unchanged{(failed > 0 ? $", {failed} failed - last known kept" : "")}), {found.Count} with a newer version"
                     + (found.Count > 0 ? ": " + string.Join(", ", found.Select(kv => db.Games[kv.Key]?.Name + " " + kv.Value.InstalledVersion + " -> " + kv.Value.LatestVersion)) : ""));
        }

        private static string Norm(string v) => (v ?? "").Trim().TrimStart('v', 'V').ToLowerInvariant();

        /// <summary>True only when both versions are known, differ and the release compares higher (numeric parts).</summary>
        internal static bool Newer(string latest, string installed)
        {
            var l = Norm(latest); var c = Norm(installed);
            if (l.Length == 0 || c.Length == 0 || l == c || !Regex.IsMatch(l, @"\d") || !Regex.IsMatch(c, @"\d")) return false;
            return Recompilations.CompareVersions(l, c) > 0;
        }

        /// <summary>GET with If-None-Match; status 304 = unchanged (body null), 404 = none.</summary>
        private static string GetIfChanged(string url, string etag, out string newEtag, out int status)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Lumen-Playnite"; req.Accept = "application/vnd.github+json"; req.Timeout = 15000; req.ReadWriteTimeout = 15000;
            if (!string.IsNullOrEmpty(etag)) req.Headers[HttpRequestHeader.IfNoneMatch] = etag;
            newEtag = etag;
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                { status = (int)resp.StatusCode; newEtag = resp.Headers[HttpResponseHeader.ETag] ?? etag; return sr.ReadToEnd(); }
            }
            catch (WebException e) when (e.Response is HttpWebResponse r && (r.StatusCode == HttpStatusCode.NotModified || r.StatusCode == HttpStatusCode.NotFound))
            { status = (int)r.StatusCode; r.Dispose(); return null; }
        }

        /// <summary>Original console tag + repo text in the description (once, marker comment), for entries that still have Lumen's generic text.</summary>
        private static void Apply(IPlayniteAPI api, List<Recompilations.App> apps)
        {
            var db = api.Database;
            foreach (var a in apps)
            {
                Info i;
                lock (gate) if (!cache.TryGetValue(a.Id, out i)) continue;
                var g = db.Games.FirstOrDefault(x => x.GameId == a.Id && x.PluginId == Guid.Empty);
                if (g == null) continue;
                bool changed = false;
                if (a.Original == null && i.Console != null)
                {
                    var tag = db.Tags.FirstOrDefault(t => t.Name == "Original: " + i.Console) ?? db.Tags.Add("Original: " + i.Console);
                    var tags = (g.TagIds ?? new List<Guid>()).ToList();
                    if (!tags.Contains(tag.Id)) { tags.Add(tag.Id); g.TagIds = tags; changed = true; }
                }
                const string marker = "<!--lumen-repo-->";
                var cur = g.Description ?? "";
                var baseText = cur.Contains(marker) ? cur.Substring(0, cur.IndexOf(marker)) : cur;
                // only real sentences: no bare project names ("Wiicompiled") and no patch notes ("Relatively quiet patch release ...")
                var about = i.About != null && i.About.Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length >= 6
                            && !Regex.IsMatch(i.About, @"(?i)\b(patch|changelog|changes|bug ?fix(es)?|fixed|hotfix|tweaks|setup guide)\b") ? i.About : null;
                var want = string.IsNullOrEmpty(about) ? baseText : baseText + marker + "<p>" + WebUtility.HtmlEncode(about).Replace("\r\n", "\n").Replace("\n\n", "</p><p>").Replace("\n", "<br>") + "</p>";
                if (baseText.Contains("Recompilation/Decompilation") && want != cur)   // repo text refreshed / removed with the repo info
                {
                    g.Description = want;
                    changed = true;
                }
                if (changed) db.Games.Update(g);
            }
        }

        private static string Get(string url)
        {
            using (var wc = new TimedWebClient { Encoding = Encoding.UTF8 })
            {
                wc.Headers[HttpRequestHeader.UserAgent] = "Lumen-Playnite";
                wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                return wc.DownloadString(url);
            }
        }

        /// <summary>For the lookups: load the cache once (called before SteamGridDB / IGDB steps).</summary>
        internal static void Init(string dataDir) => Load(dataDir);
    }
}
