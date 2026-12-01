using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    /// <summary>
    /// 3.0 – Recompilations/Decompilations (native PC versions of console games).
    /// 4.0 S4: several sources from plugin\recomps.json – Quiver (apps.json + Apps folder), RecompLauncher (library.json,
    /// update info from its own catalog cache) and Longshot (builds.json). Read only: no network calls, no installs.
    /// One Playnite entry per project (platform "Recompilation", source = launcher), started directly from its exe;
    /// a second action opens the project's launcher. Entries are never marked uninstalled just because a launcher
    /// file disappeared - only when the project folder itself no longer has a game exe.
    /// </summary>
    internal class Recompilations
    {
        public const string Prefix = "quiver:";
        public static readonly string[] Roots = { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"Downloads\QuiverLauncher-win-Portable") };
        private readonly IPlayniteAPI api; private readonly Reporter rep; private readonly string configFile;

        public Recompilations(IPlayniteAPI api, Reporter rep, string configFile = null) { this.api = api; this.rep = rep; this.configFile = configFile; }

        public static bool Is(Game g) => g != null && ((g.GameId ?? "").StartsWith(Prefix) || (g.GameId ?? "").StartsWith("rl:") || (g.GameId ?? "").StartsWith("longshot:")
                                                       || (g.Platforms?.Any(p => p.Name == "Recompilation") ?? false));
        /// <summary>P2: false for an entry whose launcher was switched off in the setup (HubSettings.RecompLaunchers); other entries always true.</summary>
        public static bool LauncherChosen(Game g)
        {
            var chosen = HubSettings.Current.RecompLaunchers; var id = g?.GameId ?? "";
            if (chosen == null) return true;
            var type = id.StartsWith(Prefix) ? "quiver" : id.StartsWith("rl:") ? "recomplauncher" : id.StartsWith("longshot:") ? "longshot" : null;
            return type == null || chosen.Contains(type);
        }
        public static string Root => Roots.FirstOrDefault(r => File.Exists(Path.Combine(r, "apps.json")));

        // original console from tags
        private static readonly (string tag, string name)[] Consoles =
        {
            ("nintendo 64", "Nintendo 64"), ("n64", "Nintendo 64"), ("gamecube", "GameCube"), ("wii u", "Wii U"), ("wiiu", "Wii U"), ("switch", "Switch"),
            ("wii", "Wii"), ("super nintendo", "SNES"), ("snes", "SNES"), ("nes", "NES"), ("game boy advance", "Game Boy Advance"), ("gba", "Game Boy Advance"),
            ("3ds", "3DS"), ("nintendo ds", "DS"), ("playstation 3", "PS3"), ("ps3", "PS3"), ("playstation 2", "PS2"), ("ps2", "PS2"), ("playstation", "PS1"), ("ps1", "PS1"),
            ("xbox 360", "Xbox 360"), ("xbox", "Xbox"), ("dreamcast", "Dreamcast"), ("genesis", "Mega Drive"), ("mega drive", "Mega Drive"), ("ios", "Mobil"), ("android", "Mobil"), ("mobile", "Mobil"),
        };

        public class App
        {
            public string Id, Name, Folder, Dir, Exe, Project, Repo, Icon, Original, Source, Launcher, Version, Latest, Skipped;
            public bool Installed; public List<string> Tags = new List<string>();
            public bool UpdateAvailable => !string.IsNullOrEmpty(Latest) && !string.IsNullOrEmpty(Version) && CompareVersions(Latest, Version) > 0;
        }

        public class SourceCfg { public string type { get; set; } public string name { get; set; } public List<string> paths { get; set; } public string launcher { get; set; } public string title { get; set; } public string original { get; set; } }
        private class Config { public List<SourceCfg> sources { get; set; } }

        private static string Expand(string p) => LumenPaths.Expand(p);

        internal static List<SourceCfg> AllSources(string configFile) { try { return new JavaScriptSerializer().Deserialize<Config>(LumenPaths.ExpandJson(File.ReadAllText(configFile)))?.sources ?? new List<SourceCfg>(); } catch { return new List<SourceCfg>(); } }
        internal static bool Detected(SourceCfg s) => (s.paths ?? new List<string>()).Any(p => Directory.Exists(Expand(p))) || (!string.IsNullOrEmpty(s.launcher) && File.Exists(Expand(s.launcher)));
        private List<SourceCfg> Sources()
        {
            try
            {
                if (configFile != null && File.Exists(configFile))
                {
                    var c = new JavaScriptSerializer().Deserialize<Config>(LumenPaths.ExpandJson(File.ReadAllText(configFile)));
                    var chosen = HubSettings.Current.RecompLaunchers;   // P2: launchers picked in the setup (null = all)
                    if (c?.sources != null && c.sources.Count > 0) return chosen == null ? c.sources : c.sources.Where(x => chosen.Contains(x.type)).ToList();
                }
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "recomps.json"); }
            // fallback = the 3.x behaviour (Quiver only)
            return new List<SourceCfg> { new SourceCfg { type = "quiver", name = "Quiver", paths = Roots.ToList(), launcher = "QuiverLauncher.exe" } };
        }

        public List<App> Read()
        {
            var all = new List<App>();
            foreach (var s in Sources())
            {
                try
                {
                    var found = s.type == "quiver" ? ReadQuiver(s) : s.type == "recomplauncher" ? ReadRecompLauncher(s) : s.type == "longshot" ? ReadLongshot(s) : new List<App>();
                    foreach (var a in found)
                    {
                        // same project from two launchers (same GitHub repo or same folder) -> one entry; an installed copy wins
                        var twin = all.FirstOrDefault(x => (!string.IsNullOrEmpty(a.Repo) && string.Equals(x.Repo, a.Repo, StringComparison.OrdinalIgnoreCase))
                                                          || (!string.IsNullOrEmpty(a.Dir) && string.Equals(x.Dir, a.Dir, StringComparison.OrdinalIgnoreCase)));
                        if (twin == null) { all.Add(a); continue; }
                        if (!twin.Installed && a.Installed) { twin.Dir = a.Dir; twin.Exe = a.Exe; twin.Installed = true; twin.Source = a.Source; twin.Launcher = a.Launcher; }
                        twin.Version = twin.Version ?? a.Version; twin.Latest = twin.Latest ?? a.Latest;
                    }
                }
                catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Recompilations: " + s.name); }
            }
            return all;
        }

        private static List<App> ReadQuiver(SourceCfg s)
        {
            var r = new List<App>();
            var root = (s.paths ?? new List<string>()).Select(Expand).FirstOrDefault(p => File.Exists(Path.Combine(p, "apps.json")));
            if (root == null) return r;
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var d = js.DeserializeObject(File.ReadAllText(Path.Combine(root, "apps.json"))) as Dictionary<string, object>;
            foreach (var a in ((d?["apps"] as IEnumerable)?.OfType<Dictionary<string, object>>() ?? Enumerable.Empty<Dictionary<string, object>>()))
            {
                string S(string k) => a.TryGetValue(k, out var v) ? v as string : null;
                var app = new App { Name = S("name"), Folder = S("folderName"), Project = S("project"), Repo = S("repository"), Icon = S("appIconUrl"), Source = s.name ?? "Quiver",
                                    Launcher = Path.Combine(root, Expand(s.launcher) ?? "QuiverLauncher.exe"), Version = S("preferredVersion"), Skipped = S("skippedUpdateVersion") };
                if (string.IsNullOrEmpty(app.Folder) || string.IsNullOrEmpty(app.Name)) continue;
                app.Id = Prefix + app.Folder;
                app.Tags = ((a.TryGetValue("tags", out var t) ? t as IEnumerable : null)?.OfType<string>() ?? Enumerable.Empty<string>()).Select(x => x.ToLowerInvariant()).ToList();
                app.Original = Consoles.FirstOrDefault(c => app.Tags.Contains(c.tag)).name;
                var install = S("installPath");
                app.Dir = !string.IsNullOrEmpty(install) && Directory.Exists(install) ? install : Path.Combine(root, "Apps", app.Folder);
                app.Exe = Directory.Exists(app.Dir) ? BestExe(app) : null;
                app.Installed = app.Exe != null;
                if (app.Installed) app.Version = VersionFile(app.Dir) ?? app.Version;   // 1.5-4: Quiver writes the installed release tag to version.txt
                r.Add(app);
            }
            return r;
        }

        // 1.5-5: the port's own folders - only names that ports really use, only folders that exist (never guessed paths)
        private static readonly string[] ModNames = { "mods", "mod_config" };
        private static readonly string[] TextureNames = { "textures", "texture_packs", "hires_textures", "upscalers" };
        private static readonly string[] SaveNames = { "saves", "save", "savedata" };

        /// <summary>Portable mode = portable.txt next to the game (N64Recomp/RT64 ports keep saves, mods and settings in their own folder).</summary>
        internal static bool Portable(string dir) { try { return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "portable.txt")); } catch { return false; } }

        /// <summary>Existing mod / texture / save folders of a port: kind ("mods", "textures", "saves") → paths.</summary>
        internal static List<KeyValuePair<string, string>> Folders(string dir)
        {
            var r = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return r;
            string[] subs; try { subs = Directory.GetDirectories(dir); } catch { return r; }
            foreach (var d in subs)
            {
                var n = Path.GetFileName(d).ToLowerInvariant();
                var kind = ModNames.Contains(n) ? "mods" : TextureNames.Contains(n) ? "textures" : SaveNames.Contains(n) || n.EndsWith("_savedata") ? "saves" : null;
                if (kind != null) r.Add(new KeyValuePair<string, string>(kind, d));
            }
            return r;
        }

        /// <summary>Folders the save backup takes for a port: its save + mod folders, and RecompLauncher's own per-game save folder.</summary>
        internal static List<string> BackupDirs(Game g, string configFile)
        {
            var dirs = Folders(g?.InstallDirectory).Where(f => f.Key != "textures").Select(f => f.Value).ToList();
            try
            {
                var id = g?.GameId ?? "";
                if (id.StartsWith("rl:"))
                    foreach (var s in AllSources(configFile).Where(x => x.type == "recomplauncher"))
                        foreach (var p in (s.paths ?? new List<string>()).Select(Expand))
                        { var d = Path.Combine(p, "saves", id.Substring(3)); if (Directory.Exists(d)) dirs.Add(d); }
            }
            catch { }
            return dirs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>First line of version.txt / VERSION.txt in the project folder (the release tag Quiver installed), or null.</summary>
        internal static string VersionFile(string dir)
        {
            try
            {
                var f = Directory.GetFiles(dir, "version.txt").FirstOrDefault();
                var v = f != null ? File.ReadLines(f).FirstOrDefault()?.Trim() : null;
                return string.IsNullOrEmpty(v) || v.Length > 40 ? null : v;
            }
            catch { return null; }
        }

        private static List<App> ReadRecompLauncher(SourceCfg s)
        {
            var r = new List<App>();
            var root = (s.paths ?? new List<string>()).Select(Expand).FirstOrDefault(p => File.Exists(Path.Combine(p, "library.json")));
            if (root == null) return r;
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var lib = js.DeserializeObject(File.ReadAllText(Path.Combine(root, "library.json"))) as Dictionary<string, object>;
            var installed = lib != null && lib.TryGetValue("installed", out var inst) ? inst as Dictionary<string, object> : null;
            if (installed == null) return r;
            // latest versions from the launcher's own catalog cache (no network)
            var latest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var catFile = Path.Combine(root, "cache", "pc-catalog.json");
                if (File.Exists(catFile) && js.DeserializeObject(File.ReadAllText(catFile)) is Dictionary<string, object> cat && cat.TryGetValue("apps", out var ca) && ca is IEnumerable list)
                    foreach (var c in list.OfType<Dictionary<string, object>>())
                        if (c.TryGetValue("id", out var cid) && cid is string id && c.TryGetValue("version", out var cv) && cv is string ver) latest[id] = ver;
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "RecompLauncher-Katalog"); }
            foreach (var kv in installed)
            {
                if (!(kv.Value is Dictionary<string, object> a)) continue;
                string S(string k) => a.TryGetValue(k, out var v) ? v as string : null;
                var app = new App { Id = "rl:" + kv.Key, Name = S("name") ?? kv.Key, Folder = kv.Key, Dir = S("path"), Repo = S("repo"), Version = S("version"), Source = s.name ?? "RecompLauncher",
                                    Launcher = Expand(s.launcher) };
                app.Project = app.Name;
                latest.TryGetValue(kv.Key, out app.Latest);
                var exe = S("exe");
                app.Exe = !string.IsNullOrEmpty(app.Dir) && !string.IsNullOrEmpty(exe) && File.Exists(Path.Combine(app.Dir, exe)) ? Path.Combine(app.Dir, exe) : null;
                app.Installed = app.Exe != null;
                r.Add(app);
            }
            return r;
        }

        private static List<App> ReadLongshot(SourceCfg s)
        {
            var r = new List<App>();
            var root = (s.paths ?? new List<string>()).Select(Expand).FirstOrDefault(p => File.Exists(Path.Combine(p, "builds.json")));
            if (root == null) return r;
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var d = js.DeserializeObject(File.ReadAllText(Path.Combine(root, "builds.json"))) as Dictionary<string, object>;
            var builds = ((d != null && d.TryGetValue("builds", out var b) ? b as IEnumerable : null)?.OfType<Dictionary<string, object>>() ?? Enumerable.Empty<Dictionary<string, object>>()).ToList();
            var def = builds.FirstOrDefault(x => x.TryGetValue("default", out var v) && v is bool bb && bb) ?? builds.LastOrDefault();
            if (def == null) return r;
            string S(string k) => def.TryGetValue(k, out var v) ? v as string : null;
            var dir = S("folder");
            var exe = !string.IsNullOrEmpty(dir) && Directory.Exists(dir) ? Directory.GetFiles(dir, "*.exe").FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals("longshot", StringComparison.OrdinalIgnoreCase))
                                                                            ?? Directory.GetFiles(dir, "*.exe").FirstOrDefault(f => !NotGame.IsMatch(Path.GetFileNameWithoutExtension(f))) : null;
            r.Add(new App { Id = "longshot:default", Name = s.title ?? "Longshot", Project = "Longshot", Folder = "longshot", Dir = dir, Exe = exe, Installed = exe != null, Version = S("version"),
                            Source = s.name ?? "Longshot", Launcher = Expand(s.launcher), Original = s.original });
            return r;
        }

        private static readonly Regex NotGame = new Regex(@"setup|install|unins|update|crash|redist|dxsetup|ffmpeg|7z|vc_|helper|server|elevate|notification|squirrel|createdump|tool", RegexOptions.IgnoreCase);

        /// <summary>Game exe: an .exe directly in the project folder, no installer/tool; name matching the project preferred. Only an installer = not set up yet.</summary>
        private static string BestExe(App a)
        {
            var cands = new List<string>();
            try { cands.AddRange(Directory.GetFiles(a.Dir, "*.exe")); } catch { }
            cands = cands.Where(f => !NotGame.IsMatch(Path.GetFileNameWithoutExtension(f))).ToList();
            if (cands.Count == 0) return null;
            var words = Regex.Split((a.Project ?? "") + " " + a.Folder + " " + a.Name, @"[^A-Za-z0-9]+").Where(w => w.Length >= 3).Select(w => w.ToLowerInvariant()).Distinct().ToList();
            return cands.OrderByDescending(f => words.Count(w => Path.GetFileNameWithoutExtension(f).ToLowerInvariant().Contains(w)))
                        .ThenByDescending(f => new FileInfo(f).Length).First();
        }

        /// <summary>"1.10.0" vs "1.9" -> numeric per part; leading "v" ignored.</summary>
        internal static int CompareVersions(string a, string b)
        {
            int[] P(string v) => Regex.Matches((v ?? "").TrimStart('v', 'V'), @"\d+").Cast<Match>().Select(m => int.TryParse(m.Value, out var n) ? n : 0).ToArray();
            var x = P(a); var y = P(b);
            for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
            {
                var c = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0);
                if (c != 0) return c;
            }
            return 0;
        }

        /// <summary>Create/update the Playnite entries.</summary>
        public void Sync()
        {
            var apps = Read();
            if (apps.Count == 0) return;
            var db = api.Database;
            var plat = db.Platforms.FirstOrDefault(p => p.Name == "Recompilation") ?? db.Platforms.Add("Recompilation");
            var tag = db.Tags.FirstOrDefault(t => t.Name == "Recompilation") ?? db.Tags.Add("Recompilation");
            var updTag = db.Tags.FirstOrDefault(t => t.Name == "Update verfügbar");
            int added = 0, changed = 0;
            using (db.BufferedUpdate())
            {
                foreach (var a in apps)
                {
                    var src = db.Sources.FirstOrDefault(s => s.Name == a.Source) ?? db.Sources.Add(a.Source);
                    // existing entry: own id, or (S4) an entry of another source for the same project folder/exe
                    var g = db.Games.FirstOrDefault(x => x.GameId == a.Id && x.PluginId == Guid.Empty)
                         ?? db.Games.FirstOrDefault(x => x.PluginId == Guid.Empty && Is(x) && a.Dir != null && string.Equals(x.InstallDirectory, a.Dir, StringComparison.OrdinalIgnoreCase));
                    var isNew = g == null;
                    if (isNew)
                    {
                        g = new Game(a.Name) { GameId = a.Id, PluginId = Guid.Empty, Added = DateTime.Now };
                        g.Description = $"<p><b>{a.Project}</b> – native PC-Fassung (Recompilation/Decompilation)" + (a.Original != null ? L.T($" by <b>{a.Original}</b>") : "") + ".</p>" +
                                        L.T("<p>Usually requires your own original game file (ROM/ISO), which the project asks for on first launch.</p>");
                        if (!string.IsNullOrEmpty(a.Repo)) g.Links = new System.Collections.ObjectModel.ObservableCollection<Link> { new Link(L.T("Project"), "https://github.com/" + a.Repo) };
                    }
                    var launcherOk = !string.IsNullOrEmpty(a.Launcher) && File.Exists(a.Launcher);
                    var actions = new System.Collections.ObjectModel.ObservableCollection<GameAction>();
                    if (a.Installed) actions.Add(new GameAction { Name = L.T("Play"), Type = GameActionType.File, Path = a.Exe, WorkingDir = Path.GetDirectoryName(a.Exe), IsPlayAction = true, TrackingMode = TrackingMode.Default });
                    if (launcherOk) actions.Add(new GameAction { Name = a.Installed ? L.T($"Open in {a.Source}") : $"In {a.Source} einrichten", Type = GameActionType.File, Path = a.Launcher, WorkingDir = Path.GetDirectoryName(a.Launcher), IsPlayAction = !a.Installed });
                    var tags = (g.TagIds ?? new List<Guid>()).ToList();
                    if (!tags.Contains(tag.Id)) tags.Add(tag.Id);
                    if (a.Original != null) { var ot = db.Tags.FirstOrDefault(t => t.Name == "Original: " + a.Original) ?? db.Tags.Add("Original: " + a.Original); if (!tags.Contains(ot.Id)) tags.Add(ot.Id); }
                    if (a.UpdateAvailable) { updTag = updTag ?? db.Tags.Add("Update verfügbar"); if (!tags.Contains(updTag.Id)) tags.Add(updTag.Id); }
                    else if (updTag != null) tags.Remove(updTag.Id);
                    var version = a.Version != null ? a.Version.TrimStart('v', 'V') : g.Version;
                    // nothing to change -> don't touch the entry (an update on every sync fired DB events and reset edits)
                    var same = !isNew && g.PlatformIds != null && g.PlatformIds.Count == 1 && g.PlatformIds[0] == plat.Id && g.SourceId == src.Id
                               && g.TagIds != null && tags.Count == g.TagIds.Count && tags.All(g.TagIds.Contains) && g.InstallDirectory == a.Dir && g.IsInstalled == a.Installed
                               && g.Version == version && g.GameActions != null && g.GameActions.Count == actions.Count
                               && g.GameActions.Zip(actions, (x, y) => x.Path == y.Path && x.Name == y.Name).All(v => v);
                    if (same) continue;
                    g.PlatformIds = new List<Guid> { plat.Id };
                    g.SourceId = src.Id;
                    g.TagIds = tags;
                    g.Version = version;
                    // never flip an entry to "uninstalled" only because its launcher file is gone - only the project folder counts
                    g.InstallDirectory = a.Dir;
                    g.IsInstalled = a.Installed;
                    if (actions.Count > 0) g.GameActions = actions;
                    if (isNew) { db.Games.Add(g); added++; Icon(g, a); }
                    else { db.Games.Update(g); changed++; }
                }
            }
            rep.Line($"Recompilations: {apps.Count} projects ({string.Join(", ", apps.GroupBy(x => x.Source).Select(x => x.Key + " " + x.Count()))}), {apps.Count(a => a.Installed)} ready to play, {apps.Count(a => a.UpdateAvailable)} with update, {added} new, {changed} changed");
        }

        private void Icon(Game g, App a)
        {
            if (string.IsNullOrEmpty(a.Icon)) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    var tmp = Path.Combine(Path.GetTempPath(), "quiver_" + g.Id + Path.GetExtension(new Uri(a.Icon).AbsolutePath));
                    using (var wc = new TimedWebClient()) wc.DownloadFile(a.Icon, tmp);
                    var gg = api.Database.Games[g.Id]; if (gg == null) return;
                    gg.Icon = api.Database.AddFile(tmp, gg.Id);
                    api.Database.Games.Update(gg);
                    File.Delete(tmp);
                }
                catch { }
            });
        }
    }
}
