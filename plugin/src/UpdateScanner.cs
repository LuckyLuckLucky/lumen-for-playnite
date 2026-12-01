using Playnite.SDK;
using Playnite.SDK.Controls;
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
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ConsoleHub
{
    /// <summary>
    /// Update scanner for PC games: compares the state of your game files (newest program/game file in the game folder)
    /// with the official patch announcements in the Steam store (public news interface, no account).
    /// If there is a patch newer than your files, the game counts as "update available".
    /// Steam library games are updated by Steam itself - they are skipped.
    /// </summary>
    internal class UpdateScanner
    {
        public class Info { public string Title, Url; public DateTime PatchDate, Installed; public int Count; public bool Exact; public long InstalledBuild, LatestBuild; public string AppId;
                            public bool Recomp; public string InstalledVersion, LatestVersion, Notes; }   // 1.5-4: recomp port vs its latest GitHub release

        private static readonly Guid SteamPlugin = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private static readonly Regex PatchWords = new Regex(@"(?i)\b(patch|update|hotfix|hot-fix|fix(es)?|changelog|patch ?notes|v\d+(\.\d+)+|version \d|build \d|release notes)\b", RegexOptions.Compiled);
        private static readonly Regex Noise = new Regex(@"(?i)(now available|available now|out now|sale|trailer|coming|anniversary|announce|\bII\b|\b2\b.*(release|launch)|dlc|soundtrack|merch|contest|giveaway|stream)", RegexOptions.Compiled);
        private static readonly string[] SkipExt = { ".log", ".ini", ".cfg", ".sav", ".txt", ".json", ".xml", ".dmp", ".tmp", ".lnk", ".url" };
        private static Dictionary<Guid, Info> results = new Dictionary<Guid, Info>();
        public static event Action Changed;
        private static string store;

        private readonly IPlayniteAPI api; private readonly Reporter rep; private readonly string dataDir;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public UpdateScanner(IPlayniteAPI api, Reporter rep, string dataDir)
        {
            this.api = api; this.rep = rep; this.dataDir = dataDir;
            store = Path.Combine(dataDir, "updates.json");
            try
            {
                if (File.Exists(store))
                    results = json.Deserialize<Dictionary<string, Info>>(File.ReadAllText(store)).ToDictionary(kv => Guid.Parse(kv.Key), kv => kv.Value);
            }
            catch { results = new Dictionary<Guid, Info>(); }
        }

        public static Info Get(Guid id) { lock (results) return results.TryGetValue(id, out var i) ? i : recomp.TryGetValue(id, out var r) ? r : null; }

        /// <summary>1.5-4: recomp ports with a newer GitHub release (kept apart from the Steam results, which Run() replaces).</summary>
        private static Dictionary<Guid, Info> recomp = new Dictionary<Guid, Info>();
        public static void SetRecomp(Dictionary<Guid, Info> found) { lock (results) recomp = found; Application.Current?.Dispatcher.BeginInvoke(new Action(() => Changed?.Invoke())); }

        /// <summary>Have it checked again after a game start/update.</summary>
        public static void Forget(Guid id) { lock (results) { results.Remove(id); recomp.Remove(id); } Changed?.Invoke(); }

        public void Run(CancellationToken stop)
        {
            var appids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var cache = Path.Combine(dataDir, "steam-appids.txt");
            if (File.Exists(cache)) foreach (var l in File.ReadAllLines(cache)) { var p = l.Split('|'); if (p.Length == 2 && p[1] != "0" && !p[0].EndsWith("#2")) appids[p[0]] = p[1]; }

            var ignored = new HashSet<string>(HubSettings.Current.IgnoredUpdates);
            var games = api.Database.Games.Where(g => g.IsInstalled && !g.Hidden && g.PluginId != SteamPlugin && appids.ContainsKey(g.Name ?? "") && !ignored.Contains(g.Id.ToString())).ToList();
            var found = new Dictionary<Guid, Info>();
            foreach (var g in games)
            {
                if (stop.IsCancellationRequested) return;
                try
                {
                    var appid = appids[g.Name];
                    // 1) exact: build number of the installed copy (steam_emu.ini / OnlineFix.ini / build_id.txt / *.acf)
                    //    against the current public build number from Steam's product data (same source as SteamDB, via api.steamcmd.net)
                    long latestBuild; DateTime latestTime;
                    Pics(appid, out latestBuild, out latestTime);
                    var installedBuild = InstalledBuild(g);
                    var installed = InstalledStamp(g);
                    if (installedBuild > 0 && latestBuild > 0)
                    {
                        if (latestBuild > installedBuild)
                        {
                            var pn = LatestPatchNote(appid, DateTime.MinValue);
                            found[g.Id] = new Info { Exact = true, InstalledBuild = installedBuild, LatestBuild = latestBuild, PatchDate = latestTime, Installed = installed,
                                                     Title = pn?.Item1 ?? L.T($"New build {latestBuild}"), Url = pn?.Item2, Count = 1 };
                        }
                        continue;
                    }
                    if (installed == DateTime.MinValue) continue;
                    // 2) otherwise: state of the game files against the time of the current build (only if that is clearly newer)
                    if (latestTime != DateTime.MinValue && latestTime <= installed.AddDays(2)) continue;
                    Thread.Sleep(700);
                    var news = Get($"https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid={appids[g.Name]}&count=30&maxlength=1&feeds=steam_community_announcements");
                    var items = ((json.DeserializeObject(news) as Dictionary<string, object>)?["appnews"] as Dictionary<string, object>)?["newsitems"] as IEnumerable;
                    if (items == null) continue;
                    // Steam marks official patch notes with the tag "patchnotes" - if the game uses it, only those count;
                    // otherwise titles with patch words (without announcements like "now available", sale, trailer, sequels)
                    var all = items.OfType<Dictionary<string, object>>()
                        .Select(x => new { title = x["title"] as string, url = x["url"] as string, date = Epoch(Convert.ToInt64(x["date"])),
                                           tagged = x.TryGetValue("tags", out var tg) && tg is IEnumerable te && te.OfType<string>().Contains("patchnotes") }).ToList();
                    var useTags = all.Any(x => x.tagged);
                    var patches = all
                        .Where(x => (useTags ? x.tagged : PatchWords.IsMatch(x.title ?? "") && !Noise.IsMatch(x.title ?? "")) && x.date > installed.AddDays(2))
                        .OrderByDescending(x => x.date).ToList();
                    if (patches.Count == 0) continue;
                    found[g.Id] = new Info { Title = patches[0].title, Url = patches[0].url, PatchDate = patches[0].date, Installed = installed, Count = patches.Count, LatestBuild = latestBuild };
                }
                catch (Exception e) { rep.Line($"Update check {g.Name}: {e.Message}"); }
            }
            foreach (var kv in found) kv.Value.AppId = appids.TryGetValue(api.Database.Games[kv.Key]?.Name ?? "", out var aid) ? aid : null;
            Dictionary<Guid, Info> before; lock (results) { before = results; results = found; }
            // E3: notification on new updates (not on the very first run)
            if (HubSettings.Current.UpdateNotifications && before.Count > 0)
                foreach (var kv in found.Where(kv => !before.TryGetValue(kv.Key, out var old) || old.PatchDate < kv.Value.PatchDate))
                {
                    var name = api.Database.Games[kv.Key]?.Name;
                    try { api.Notifications.Add(new NotificationMessage("upd-" + kv.Key, L.T($"Update for {name}: {kv.Value.Title}"), NotificationType.Info)); } catch { }
                    Application.Current?.Dispatcher.BeginInvoke(new Action(() => Toast.Info(L.D("Update verfügbar"), $"{name}: {kv.Value.Title}", "")));
                }
            try { File.WriteAllText(store, json.Serialize(found.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value))); } catch { }
            rep.Line($"Update scanner: {games.Count} PC games checked, {found.Count} with newer patch" +
                     (found.Count > 0 ? ": " + string.Join(", ", found.Keys.Select(id => api.Database.Games[id]?.Name)) : ""));
            Application.Current?.Dispatcher.BeginInvoke(new Action(() => Changed?.Invoke()));
        }

        /// <summary>Current public build number and its time (Steam product data via api.steamcmd.net, cached for 12 h).</summary>
        private void Pics(string appid, out long build, out DateTime time)
        {
            build = 0; time = DateTime.MinValue;
            try
            {
                var dir = Path.Combine(dataDir, "steam-builds"); Directory.CreateDirectory(dir);
                var f = Path.Combine(dir, appid + ".json");
                string txt;
                if (File.Exists(f) && (DateTime.Now - File.GetLastWriteTime(f)).TotalHours < 12) txt = File.ReadAllText(f);
                else { Thread.Sleep(500); txt = Get("https://api.steamcmd.net/v1/info/" + appid); File.WriteAllText(f, txt); }
                var data = ((json.DeserializeObject(txt) as Dictionary<string, object>)?["data"] as Dictionary<string, object>)?[appid] as Dictionary<string, object>;
                var pub = ((data?["depots"] as Dictionary<string, object>)?["branches"] as Dictionary<string, object>)?["public"] as Dictionary<string, object>;
                if (pub == null) return;
                long.TryParse(Convert.ToString(pub["buildid"]), out build);
                if (pub.TryGetValue("timeupdated", out var tu) && long.TryParse(Convert.ToString(tu), out var ts)) time = Epoch(ts);
            }
            catch { }
        }

        /// <summary>Build number of the installed copy, if the game files carry it (0 = unknown).</summary>
        private long InstalledBuild(Game g)
        {
            string dir = null;
            try { dir = string.IsNullOrEmpty(g.InstallDirectory) ? null : api.ExpandGameVariables(g, g.InstallDirectory); } catch { }
            if (dir == null || !Directory.Exists(dir) || dir.TrimEnd('\\').Length <= 3) return 0;
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Take(8000))
                {
                    var n = Path.GetFileName(f).ToLowerInvariant();
                    if (f.IndexOf("backup", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    string pattern = null;
                    if (n == "build_id.txt" || n == "buildid.txt") pattern = @"^\s*(\d{4,10})\s*$";
                    else if (n.EndsWith(".ini") && (n.Contains("steam_emu") || n.Contains("onlinefix") || n.Contains("coldclient") || n.Contains("configs"))) pattern = @"(?im)^\s*build_?id\s*=\s*(\d{4,10})";
                    else if (n.EndsWith(".acf")) pattern = "\"buildid\"\\s+\"(\\d{4,10})\"";
                    if (pattern == null || new FileInfo(f).Length > 200000) continue;
                    var m = Regex.Match(File.ReadAllText(f), pattern);
                    if (m.Success && long.TryParse(m.Groups[1].Value, out var b) && b > 0) return b;
                }
            }
            catch { }
            return 0;
        }

        public class Note { public string Title, Url, Text; public DateTime Date; }

        /// <summary>E3: patch notes since a date (full text, BBCode removed).</summary>
        public static List<Note> PatchNotes(string appid, DateTime since)
        {
            var r = new List<Note>();
            try
            {
                var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var news = Get($"https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid={appid}&count=25&maxlength=0&feeds=steam_community_announcements");
                var items = (((js.DeserializeObject(news) as Dictionary<string, object>)?["appnews"] as Dictionary<string, object>)?["newsitems"] as IEnumerable)?.OfType<Dictionary<string, object>>().ToList();
                if (items == null) return r;
                var tagged = items.Where(i => i.TryGetValue("tags", out var tg) && tg is IEnumerable te && te.OfType<string>().Contains("patchnotes")).ToList();
                foreach (var x in (tagged.Count > 0 ? tagged : items.Where(i => PatchWords.IsMatch(i["title"] as string ?? "") && !Noise.IsMatch(i["title"] as string ?? ""))))
                {
                    var d = Epoch(Convert.ToInt64(x["date"]));
                    if (d < since) continue;
                    var t = x["contents"] as string ?? "";
                    t = Regex.Replace(t, @"\[img\].*?\[/img\]|\{STEAM_CLAN_IMAGE\}\S*", "", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                    t = Regex.Replace(t, @"\[\*\]", "• ");
                    t = Regex.Replace(t, @"\[/?(h\d|list|olist|b|i|u|p|url[^\]]*|quote|code|table|tr|td|th|strike|spoiler|hr|noparse|previewyoutube[^\]]*)\]", "\n", RegexOptions.IgnoreCase);
                    t = Regex.Replace(System.Net.WebUtility.HtmlDecode(Regex.Replace(t, "<[^>]+>", "\n")), @"\n\s*\n+", "\n").Trim();
                    r.Add(new Note { Title = x["title"] as string, Url = x["url"] as string, Date = d, Text = t });
                }
            }
            catch { }
            return r;
        }

        private Tuple<string, string> LatestPatchNote(string appid, DateTime after)
        {
            try
            {
                var news = Get($"https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid={appid}&count=20&maxlength=1&feeds=steam_community_announcements");
                var items = (((json.DeserializeObject(news) as Dictionary<string, object>)?["appnews"] as Dictionary<string, object>)?["newsitems"] as IEnumerable)?.OfType<Dictionary<string, object>>();
                var x = items?.FirstOrDefault(i => i.TryGetValue("tags", out var tg) && tg is IEnumerable te && te.OfType<string>().Contains("patchnotes"));
                return x == null ? null : Tuple.Create(x["title"] as string, x["url"] as string);
            }
            catch { return null; }
        }

        /// <summary>State of the installed version: newest program/game file (without saves, logs, settings).</summary>
        private DateTime InstalledStamp(Game g)
        {
            string dir = null;
            try { dir = string.IsNullOrEmpty(g.InstallDirectory) ? null : api.ExpandGameVariables(g, g.InstallDirectory); } catch { }
            if (dir == null || !Directory.Exists(dir) || dir.TrimEnd('\\').Length <= 3) return DateTime.MinValue;
            var newest = DateTime.MinValue;
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Take(6000))
                {
                    var lower = f.ToLowerInvariant();
                    if (SkipExt.Contains(Path.GetExtension(lower)) || lower.Contains("\\save") || lower.Contains("\\log") || lower.Contains("\\_redist") || lower.Contains("\\redist")) continue;
                    var t = File.GetLastWriteTime(f);
                    if (t > newest && t < DateTime.Now.AddDays(1)) newest = t;
                }
            }
            catch { }
            return newest;
        }

        private static DateTime Epoch(long s) => new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(s).ToLocalTime();

        private static string Get(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var wc = new TimedWebClient { Encoding = Encoding.UTF8 }) { wc.Headers[HttpRequestHeader.UserAgent] = "Playnite ConsoleHub"; return wc.DownloadString(url); }
        }
    }

    /// <summary>Theme element "ConsoleHub_UpdateBadge": small "update available" pill below the game title, otherwise invisible.</summary>
    public class UpdateBadgeControl : PluginUserControl
    {
        private readonly Border pill;
        private readonly TextBlock text = new TextBlock { FontSize = 15, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x8A)) };
        private Game game;

        public UpdateBadgeControl()
        {
            pill = new Border { CornerRadius = new CornerRadius(Tokens.RadiusM), Padding = new Thickness(10, 2, 10, 3), Background = new SolidColorBrush(Tokens.Alpha(Tokens.Attention, 0x40)), Child = text, Visibility = Visibility.Collapsed };
            Content = pill;
            UpdateScanner.Changed += Refresh;
            Unloaded += (s, e) => UpdateScanner.Changed -= Refresh;
        }

        public override void GameContextChanged(Game oldContext, Game newContext) { game = newContext; Refresh(); }

        private void Refresh()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(Refresh)); return; }
            var i = game == null ? null : UpdateScanner.Get(game.Id);
            pill.Visibility = i == null ? Visibility.Collapsed : Visibility.Visible;
            if (i != null) text.Text = i.Recomp ? L.T("↑ New version ") + i.LatestVersion : (i.Exact ? L.T("↑ Update available (Build ") + i.LatestBuild + ")" : L.T("↑ Update likely (") + i.PatchDate.ToString("dd.MM.yyyy") + ")");
        }
    }
}
