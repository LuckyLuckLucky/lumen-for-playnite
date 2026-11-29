using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace ConsoleHub
{
    public class LocalGamesConfig
    {
        /// <summary>Folders in which each subfolder is a game.</summary>
        public List<string> Roots { get; set; } = new List<string>();
        /// <summary>Subfolders that never count as a game (e.g. emulation folders).</summary>
        public List<string> ExcludedDirectories { get; set; } = new List<string>();
        /// <summary>Programs that must never be imported (full path).</summary>
        public List<string> BlockedExecutables { get; set; } = new List<string>();
        /// <summary>Collection folder: game folders lying loose in "CollectFrom" are moved here automatically.</summary>
        public string CollectInto { get; set; }
        public string CollectFrom { get; set; }
        /// <summary>P1: games outside the game folders (Xbox app, launchers in AppData) that the library audit adds/repairs when Check exists.</summary>
        public List<ExtraGame> ExtraGames { get; set; } = new List<ExtraGame>();
        internal static LocalGamesConfig Current;   // set at startup (ConsoleHubCore)
    }

    public class ExtraGame
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public string Args { get; set; } = "";
        public string Check { get; set; }
    }

    /// <summary>
    /// Replacement for "AutoImport": detects PC games in game folders automatically and without asking.
    ///  - one game per subfolder, main program chosen by scoring (name, location, size; helper programs excluded)
    ///  - name from the folder name (versions, separators and common folder suffixes removed)
    ///  - if the folder is missing later, the game is marked "not installed" (applies to all local PC games)
    /// </summary>
    internal class LocalGames : IDisposable
    {
        private static readonly Regex HelperExe = new Regex(
            @"^(unins\d*|uninstall.*|setup.*|install.*|.*redist.*|vcredist.*|dxsetup|dxwebsetup|dotnet.*|ndp\d+.*|ue\d?prereqsetup.*|crash.*|.*crashhandler.*|unitycrashhandler.*|crashpad_handler|notification_helper|quicksfv|7z.*|winrar|unrar|steam_?api.*|steamless.*|easyanticheat.*|eac.*|be(service|launcher).*|cefsharp.*|qtwebengineprocess|python.*|pythonw|java.*|javaw|node|directx.*|physx.*|oalinst|touchup|cleanup|activation.*|register.*|.*server.*|.*dedicated.*|zfgamebrowser|vc_?redist.*|dxwebsetup|launcherpatcher|updater|update|patch.*|repair.*|bugreport.*|reportcrash|.*benchmark.*|.*editor.*|.*sdk.*|.*mod(manager|loader).*|.*-cmd|7za|aria2c|ffmpeg|ffprobe|createdump|.*helper.*|.*overlay.*|.*service.*)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Version = new Regex(@"^(v|ver|version)?\d+([._]\d+)+[a-z]?$|^build\d+$|^b\d{4,}$|^(x64|x86|win64|win32|portable|repack|multi\d*|gog)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly IPlayniteAPI api;
        private readonly Reporter rep;
        private readonly LibraryMaintenance maint;
        private readonly LocalGamesConfig cfg;
        private readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        private readonly Timer timer, periodic;
        private int busy;

        public LocalGames(IPlayniteAPI api, Reporter rep, LibraryMaintenance maint, LocalGamesConfig cfg)
        {
            this.api = api; this.rep = rep; this.maint = maint; this.cfg = cfg;
            timer = new Timer(_ => Run(), null, Timeout.Infinite, Timeout.Infinite);
            periodic = new Timer(_ => Run(), null, Timeout.Infinite, Timeout.Infinite);
        }

        public void Start()
        {
            foreach (var r in cfg.Roots.Where(Directory.Exists))
            {
                var w = new FileSystemWatcher(r) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.DirectoryName };
                w.Created += (s, e) => Queue(); w.Deleted += (s, e) => Queue(); w.Renamed += (s, e) => Queue();
                w.EnableRaisingEvents = true;
                watchers.Add(w);
            }
            Enabled = true;
            timer.Change(5000, Timeout.Infinite);
            // check the install state regularly (deleted/newly copied games, even without a folder event)
            periodic.Change(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5));
        }

        /// <summary>Changes are only made after approval (file localgames-aktiv.txt).</summary>
        public bool Enabled { get; private set; }

        // new folders are usually still being copied -> wait generously
        private void Queue() => timer.Change(90000, Timeout.Infinite);

        private bool dry;

        /// <summary>dryRun = only log, change nothing.</summary>
        public void Run(bool dryRun = false, bool force = false)
        {
            if (!dryRun && !Enabled && !force) return;
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            dry = dryRun;
            if (dry) rep.Line("=== DRY RUN PC games (no changes) ===");
            try { Collect(force && !dry); Relocate(); FixOwnImports(); AdoptShortcuts(); Import(); if (!dry) Sweep(); }
            catch (Exception e) { rep.Line("ERROR PC game detection: " + e); }
            finally { dry = false; Interlocked.Exchange(ref busy, 0); }
        }

        private bool IsLocalGame(Game g) =>
            g.GameActions != null && g.GameActions.Any(a => a.IsPlayAction && a.Type == GameActionType.File) &&
            !(g.GameId ?? "").StartsWith(Apps.GameIdPrefix);

        private string Expand(Game g, string p) { try { return Path.GetFullPath(api.ExpandGameVariables(g, p ?? "")); } catch { return p; } }

        // ---------------- Import ----------------
        private void Import()
        {
            var db = api.Database;
            var known = new List<string>();
            foreach (var g in db.Games)
            {
                if (!string.IsNullOrEmpty(g.InstallDirectory)) known.Add(Expand(g, g.InstallDirectory).TrimEnd('\\') + "\\");
                if (g.GameActions != null)
                    foreach (var a in g.GameActions.Where(x => x.Type == GameActionType.File && !string.IsNullOrEmpty(x.Path)))
                    {
                        var p = Expand(g, a.Path);
                        if (Path.IsPathRooted(p)) known.Add(Path.GetDirectoryName(p).TrimEnd('\\') + "\\");
                    }
            }
            // game folders themselves (e.g. "C:\Games\") are no hint of a known game
            var rootKeys = cfg.Roots.Select(r => Path.GetFullPath(r).TrimEnd('\\') + "\\").ToList();
            known = known.Where(k => !rootKeys.Any(r => string.Equals(r, k, StringComparison.OrdinalIgnoreCase)) && k.Length > 4).ToList();
            var pc = db.Platforms.FirstOrDefault(p => p.SpecificationId == "pc_windows");
            var imported = new List<Game>();

            foreach (var root in cfg.Roots.Where(Directory.Exists))
            {
                var dirs = Directory.GetDirectories(root)
                    .Where(d => !cfg.ExcludedDirectories.Any(x => string.Equals(Path.GetFullPath(d).TrimEnd('\\'), Path.GetFullPath(x).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                             && !cfg.Roots.Any(r => string.Equals(Path.GetFullPath(d).TrimEnd('\\'), Path.GetFullPath(r).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                var suffixes = CommonSuffixes(dirs.Select(Path.GetFileName).ToList());
                foreach (var dir in dirs)
                {
                    var key = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
                    // already known: some game lies in this folder (or the folder lies in a game)
                    if (known.Any(k => k.StartsWith(key, StringComparison.OrdinalIgnoreCase) || key.StartsWith(k, StringComparison.OrdinalIgnoreCase))) continue;
                    if (!IsStable(dir)) continue;
                    var exe = BestExe(dir);
                    if (exe == null) continue;
                    var name = CleanName(Path.GetFileName(dir), suffixes);
                    // same game already installed (e.g. via Steam shortcut) -> no duplicate
                    var norm = Norm(name);
                    var existing = db.Games.FirstOrDefault(x => x.IsInstalled && Norm(x.Name) == norm);
                    if (existing != null)
                    {
                        // starts only via a Steam shortcut (former non-Steam sync)? -> real game file as launch command
                        if (AdoptShortcut(existing, dir, exe)) known.Add(key);
                        continue;
                    }
                    // old, not installed entry of the same game -> move it instead of creating a new one (stats are kept)
                    if (TryAdoptTwin(norm, dir)) { known.Add(key); continue; }
                    var meta = new GameMetadata
                    {
                        Name = name, IsInstalled = true, InstallDirectory = dir,
                        Platforms = pc == null ? new HashSet<MetadataProperty> { new MetadataSpecProperty("pc_windows") } : new HashSet<MetadataProperty> { new MetadataIdProperty(pc.Id) },
                        Source = new MetadataNameProperty("Lokal"),
                        GameActions = new List<GameAction> { new GameAction { Type = GameActionType.File, Name = L.T("Play"), IsPlayAction = true, Path = exe, WorkingDir = Path.GetDirectoryName(exe) } }
                    };
                    if (dry) { rep.Line($"[Dry run] would import: {name}  ->  {exe}"); known.Add(key); continue; }
                    var g = db.ImportGame(meta);
                    imported.Add(g);
                    known.Add(key);
                    Track(g.Id, name);
                    rep.Line($"PC game detected: {name}  ->  {exe}");
                }
            }
            if (maint != null) foreach (var g in imported) maint.DownloadMetadata(g);   // R7: Emulation step may have failed
        }

        /// <summary>
        /// Entry starts only via "steam://rungameid/..." (shortcut of the disabled non-Steam sync), but the game file lies
        /// in a game folder -> add a direct launch command and set it as the main action. The Steam action stays as an extra,
        /// play time, cover etc. stay unchanged.
        /// </summary>
        private bool AdoptShortcut(Game g, string dir, string exe)
        {
            var acts = g.GameActions?.ToList() ?? new List<GameAction>();
            var hasFile = acts.Any(a => a.Type == GameActionType.File && !string.IsNullOrEmpty(a.Path) && !IsSteamUrl(a));
            var steamOnly = acts.Count > 0 && acts.All(IsSteamUrl);
            if (hasFile || !steamOnly) return false;
            if (dry) { rep.Line($"[Dry run] would replace Steam shortcut: {g.Name} -> {exe}"); return true; }
            foreach (var a in acts) { a.IsPlayAction = false; if (string.IsNullOrEmpty(a.Name) || a.Name == "Play") a.Name = L.T("Launch via Steam"); }
            acts.Insert(0, new GameAction { Type = GameActionType.File, Name = L.T("Play"), IsPlayAction = true, Path = exe, WorkingDir = Path.GetDirectoryName(exe) });
            g.GameActions = new System.Collections.ObjectModel.ObservableCollection<GameAction>(acts);
            g.InstallDirectory = dir;
            g.IncludeLibraryPluginAction = false;
            api.Database.Games.Update(g);
            rep.Line($"Steam shortcut replaced (stats preserved): {g.Name} -> {exe}");
            return true;
        }

        /// <summary>
        /// Separate pass: games that start only via a Steam shortcut (former non-Steam sync), link them with their folder
        /// in a game folder (name comparison as in the import).
        /// </summary>
        private static bool IsSteamUrl(GameAction a) => (a.Path ?? "").StartsWith("steam://", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Separate pass: games that start only via a Steam shortcut (former non-Steam sync from the other PC), link them with their
        /// folder. Searched in the game folders down to the 2nd level (e.g. "Portal Collection\Portal 2"):
        /// first exact names, then folders whose name parts all occur in the game name.
        /// </summary>
        private void AdoptShortcuts()
        {
            var db = api.Database;
            var candidates = db.Games.Where(g => g.PluginId == Guid.Empty && g.GameActions != null && g.GameActions.Count > 0 && g.GameActions.All(IsSteamUrl)).ToList();
            if (candidates.Count == 0) return;
            var folders = new List<(string dir, string name)>();
            foreach (var root in cfg.Roots.Where(Directory.Exists))
            {
                var dirs = Directory.GetDirectories(root).Where(d => !IsExcludedOrRoot(d)).ToList();
                var suffixes = CommonSuffixes(dirs.Select(Path.GetFileName).ToList());
                foreach (var dir in dirs)
                {
                    folders.Add((dir, CleanName(Path.GetFileName(dir), suffixes)));
                    try { foreach (var sub in Directory.GetDirectories(dir)) if (!Path.GetFileName(sub).StartsWith("_")) folders.Add((sub, CleanName(Path.GetFileName(sub), suffixes))); } catch { }
                }
            }
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // 1. exact names
            foreach (var g in candidates.ToList())
            {
                var f = folders.FirstOrDefault(x => !used.Contains(x.dir) && Norm(x.name) == Norm(g.Name));
                if (f.dir == null) continue;
                var exe = BestExe(f.dir);
                if (exe != null && AdoptShortcut(g, f.dir, exe)) { candidates.Remove(g); used.Add(f.dir); }
            }
            // 2. name parts of the folder are all contained in the game name (at least 2 parts), best match first
            foreach (var g in candidates.ToList())
            {
                var gt = Tokens(g.Name);
                var best = folders.Where(x => !used.Contains(x.dir) && !db.Games.Any(o => o.Id != g.Id && Norm(o.Name) == Norm(x.name)))
                                  .Select(x => new { x.dir, t = Tokens(x.name) })
                                  .Where(x => x.t.Count >= 2 && x.t.All(gt.Contains))
                                  .OrderByDescending(x => x.t.Count).FirstOrDefault();
                if (best == null) continue;
                var exe = BestExe(best.dir);
                if (exe != null && AdoptShortcut(g, best.dir, exe)) { candidates.Remove(g); used.Add(best.dir); }
            }
            foreach (var g in candidates) if (dry) rep.Line($"[Dry run] Steam shortcut without matching folder: {g.Name}");
        }

        private bool IsExcludedOrRoot(string d) =>
            cfg.ExcludedDirectories.Any(x => string.Equals(Path.GetFullPath(d).TrimEnd('\\'), Path.GetFullPath(x).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) ||
            cfg.Roots.Any(r => string.Equals(Path.GetFullPath(d).TrimEnd('\\'), Path.GetFullPath(r).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));

        // ---------------- Collection folders ----------------
        /// <summary>
        /// Game folders (with a program file) lying loose in "CollectFrom" (e.g. C:\Games) -> move to "CollectInto"
        /// (e.g. C:\Games\PC Spiele). Same drive = instant. Afterwards Relocate() adjusts the paths.
        /// </summary>
        private readonly HashSet<string> collectHinted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>3.2: folders are only moved on explicit request (URI localscan, test mode); otherwise just a note in the log.</summary>
        private void Collect(bool move)
        {
            if (string.IsNullOrEmpty(cfg.CollectInto) || string.IsNullOrEmpty(cfg.CollectFrom) || !Directory.Exists(cfg.CollectFrom)) return;
            Directory.CreateDirectory(cfg.CollectInto);
            foreach (var dir in Directory.GetDirectories(cfg.CollectFrom))
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith("_") || name.StartsWith(".") || IsExcludedOrRoot(dir)) continue;
                if (string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), Path.GetFullPath(cfg.CollectInto).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                if (BestExe(dir) == null || !IsStable(dir)) continue;
                var target = Path.Combine(cfg.CollectInto, name);
                if (Directory.Exists(target)) continue;
                if (!move)
                {
                    if (collectHinted.Add(dir)) rep.Line($"Collection folder: \"{name}\" would fit better in {cfg.CollectInto} - not moved automatically (on request only).");
                    continue;
                }
                try
                {
                    Directory.Move(dir, target);
                    rep.Line($"Moved to collection folder: {name} -> {cfg.CollectInto}");
                }
                catch (Exception e) { rep.Line($"Cannot move ({name}): {e.Message}"); }
            }
        }

        // ---------------- Twins / own imports ----------------
        private string TrackFile => Path.Combine(rep.DataDir, "localgames-importiert.txt");

        private void Track(Guid id, string name)
        {
            try { File.AppendAllText(TrackFile, id + "|" + name + Environment.NewLine); } catch { }
        }

        private Dictionary<Guid, string> Tracked()
        {
            var d = new Dictionary<Guid, string>();
            if (!File.Exists(TrackFile)) return d;
            foreach (var l in File.ReadAllLines(TrackFile))
            {
                var p = l.Split(new[] { '|' }, 2);
                if (p.Length == 2 && Guid.TryParse(p[0], out var id)) d[id] = p[1];
            }
            return d;
        }

        /// <summary>Move a not installed entry of the same name to the new folder when the same EXE lies there.</summary>
        private bool TryAdoptTwin(string norm, string dir, Game replaces = null)
        {
            var db = api.Database;
            foreach (var twin in db.Games.Where(x => !x.IsInstalled && IsLocalGame(x) && Norm(x.Name) == norm && (replaces == null || x.Id != replaces.Id)).ToList())
            {
                var act = twin.GameActions.First(a => a.IsPlayAction && a.Type == GameActionType.File);
                var exeName = Path.GetFileName(Expand(twin, act.Path));
                if (string.IsNullOrEmpty(exeName)) continue;
                string found;
                try { found = Directory.EnumerateFiles(dir, exeName, SearchOption.AllDirectories).FirstOrDefault(); } catch { found = null; }
                if (found == null) continue;
                if (dry) { rep.Line($"[Dry run] would take over old entry: {twin.Name} -> {found}"); return true; }
                if (replaces != null)
                {
                    // 4.0 (A9): new entry already exists -> don't remove it ourselves, ask in the duplicate dialog instead
                    Guid tid = twin.Id, rid = replaces.Id; var f = found;
                    Duplicates.Current?.SuggestMerge(twin, replaces, L.T("same program file ") + exeName, () => AdoptTwinNow(tid, rid, f));
                    return true;
                }
                twin.InstallDirectory = Path.GetDirectoryName(found);
                act.Path = found; act.WorkingDir = Path.GetDirectoryName(found);
                twin.IsInstalled = true;
                db.Games.Update(twin);
                rep.Line($"Old entry taken over (stats preserved): {twin.Name} -> {found}");
                return true;
            }
            return false;
        }

        /// <summary>After asking: the old entry takes over the found EXE, the duplicate new entry is removed.</summary>
        private bool AdoptTwinNow(Guid twinId, Guid replacesId, string found)
        {
            var db = api.Database;
            var twin = db.Games[twinId]; var rep2 = db.Games[replacesId];
            var act = twin?.GameActions?.FirstOrDefault(a => a.IsPlayAction && a.Type == GameActionType.File);
            if (twin == null || act == null || !File.Exists(found)) { rep.Line("Take-over skipped: entry or file no longer exists"); return false; }
            twin.InstallDirectory = Path.GetDirectoryName(found);
            act.Path = found; act.WorkingDir = Path.GetDirectoryName(found);
            twin.IsInstalled = true;
            db.Games.Update(twin);
            if (rep2 != null) db.Games.Remove(rep2.Id);
            rep.Line($"Old entry taken over after confirmation (stats preserved): {twin.Name} -> {found}" + (rep2 != null ? $", new entry '{rep2.Name}' removed" : ""));
            return true;
        }

        /// <summary>Improve own imports: adopt the twin or correct names by the improved rules.</summary>
        private readonly HashSet<Guid> dupeLogged = new HashSet<Guid>();

        private void FixOwnImports()
        {
            var db = api.Database;
            foreach (var kv in Tracked())
            {
                var g = db.Games[kv.Key];
                if (g == null || string.IsNullOrEmpty(g.InstallDirectory)) continue;
                if (TryAdoptTwin(Norm(g.Name), g.InstallDirectory, g)) continue;
                // own import without play time, but the same title is already installed as another entry ->
                // 4.0 (A9): no longer removed by itself; the duplicate check asks (same console) or merges them
                var tracked = Tracked();
                var dupe = db.Games.FirstOrDefault(x => x.Id != g.Id && x.IsInstalled && !tracked.ContainsKey(x.Id) && Norm(x.Name) == Norm(g.Name));
                if (dupe != null && g.Playtime == 0 && !dry)
                {
                    if (dupeLogged.Add(g.Id)) rep.Line($"Duplicate import (nothing removed, question in the duplicate dialog): '{g.Name}' (exists as '{dupe.Name}')");
                    continue;
                }
                if (g.Name != kv.Value) continue; // renamed by the user -> don't touch
                var root = cfg.Roots.Select(r => Path.GetFullPath(r).TrimEnd('\\')).Where(r => g.InstallDirectory.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase)).OrderByDescending(r => r.Length).FirstOrDefault();
                if (root == null) continue;
                var siblings = Directory.Exists(root) ? Directory.GetDirectories(root).Select(Path.GetFileName).ToList() : new List<string>();
                var better = CleanName(Path.GetFileName(g.InstallDirectory.Substring(root.Length + 1).Split('\\')[0]), CommonSuffixes(siblings));
                if (better != g.Name && !dry)
                {
                    rep.Line($"Name improved: '{g.Name}' -> '{better}'");
                    g.Name = better; db.Games.Update(g);
                    Track(g.Id, better);
                }
            }
        }

        /// <summary>Folder has not changed in the last 60 s (copy finished).</summary>
        private static bool IsStable(string dir)
        {
            try
            {
                var newest = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Take(4000).Select(f => File.GetLastWriteTime(f)).DefaultIfEmpty(DateTime.MinValue).Max();
                return (DateTime.Now - newest).TotalSeconds > 60;
            }
            catch { return false; }
        }

        private string BestExe(string dir)
        {
            var folderTokens = Tokens(Path.GetFileName(dir));
            var cands = new List<(string path, double score)>();
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.exe", SearchOption.AllDirectories).Take(400).ToList(); } catch { return null; }
            foreach (var f in files)
            {
                if (cfg.BlockedExecutables.Any(b => string.Equals(b, f, StringComparison.OrdinalIgnoreCase))) continue;
                var n = Path.GetFileNameWithoutExtension(f);
                if (HelperExe.IsMatch(n)) continue;
                var rel = f.Substring(dir.Length).Trim('\\');
                var depth = rel.Count(c => c == '\\');
                if (rel.IndexOf("_CommonRedist", StringComparison.OrdinalIgnoreCase) >= 0 || rel.IndexOf("\\redist", StringComparison.OrdinalIgnoreCase) >= 0 || rel.IndexOf("\\Engine\\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                double s = 0;
                var t = Tokens(n);
                var overlap = t.Count(x => folderTokens.Contains(x));
                s += overlap * 30;
                if (overlap > 0 && overlap == t.Count) s += 20;
                s += depth == 0 ? 25 : depth == 1 ? 10 : -8 * depth;
                long size = 0; try { size = new FileInfo(f).Length; } catch { }
                s += Math.Log10(Math.Max(size, 1)) * 4;
                if (n.EndsWith("-Win64-Shipping", StringComparison.OrdinalIgnoreCase)) s += 15;
                if (Regex.IsMatch(n, "launcher", RegexOptions.IgnoreCase)) s -= 6;
                cands.Add((f, s));
            }
            return cands.OrderByDescending(c => c.score).Select(c => c.path).FirstOrDefault();
        }

        private static string Norm(string s) => Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9]", "");

        private static HashSet<string> Tokens(string s) =>
            new HashSet<string>(Regex.Split(s.ToLowerInvariant(), @"[^a-z0-9]+").Where(x => x.Length > 1 && !Version.IsMatch(x)));

        /// <summary>Suffixes many folders share (e.g. source tags) - removed from the name.</summary>
        private static List<string> CommonSuffixes(List<string> names)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in names)
            {
                var parts = Regex.Split(n, @"[-_ ]+").Where(p => p.Length > 0).ToList();
                for (int k = 1; k <= 2 && k < parts.Count; k++)
                {
                    var suf = string.Join(" ", parts.Skip(parts.Count - k));
                    counts[suf] = counts.TryGetValue(suf, out var c) ? c + 1 : 1;
                }
            }
            // known source suffixes always apply (even if only a few folders still carry them)
            foreach (var k in new[] { "AnkerGames", "SteamRIP.com", "SteamRIP", "axekin.com", "FitGirl", "Repack", "GOG" }) counts[k] = 99;
            return counts.Where(kv => kv.Value >= 3 && !Regex.IsMatch(kv.Key, @"^\d+$")).Select(kv => kv.Key).OrderByDescending(s => s.Length).ToList();
        }

        internal static string CleanName(string folder, List<string> suffixes)
        {
            var n = Regex.Replace(folder, @"\s*[\(\[][^\)\]]*[\)\]]", "");
            // remove platform tags like "win32-x86_64" before splitting
            n = Regex.Replace(n, @"(?i)[-_ .]*(x86[-_]64|amd64|win(32|64)|x64|x86)(?=[-_ .]|$)", " ");
            var parts = Regex.Split(n, @"[-_ ]+").Where(p => p.Length > 0).ToList();
            foreach (var suf in suffixes)
            {
                var sp = suf.Split(' ');
                if (parts.Count > sp.Length && parts.Skip(parts.Count - sp.Length).SequenceEqual(sp, StringComparer.OrdinalIgnoreCase)) { parts = parts.Take(parts.Count - sp.Length).ToList(); break; }
            }
            parts = parts.Where(p => !Version.IsMatch(p)).ToList();
            var name = string.Join(" ", parts).Replace(".", " ").Trim();
            name = Regex.Replace(name, @"\s+", " ");
            // "the witness" -> "The Witness"
            if (name == name.ToLowerInvariant()) name = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name);
            return name.Length == 0 ? folder : name;
        }

        // ---------------- Detecting moves ----------------
        /// <summary>
        /// Game missing at the stored location, but lies in another game folder with the same folder structure
        /// (e.g. moved from "C:\Games\PC Spiele\X" to "C:\Games\X") -> adjust paths, stats are kept.
        /// </summary>
        private void Relocate()
        {
            var db = api.Database;
            var roots = cfg.Roots.Where(Directory.Exists).Select(r => Path.GetFullPath(r).TrimEnd('\\')).ToList();
            var changed = new List<Game>();
            foreach (var g in db.Games.Where(x => x.GameActions != null && x.GameActions.Any(a => a.Type == GameActionType.File && !IsSteamUrl(a) && !string.IsNullOrEmpty(a.Path))).ToList())
            {
                if (g.PluginId != Guid.Empty && !IsSimpleLibrary(g.PluginId)) continue;
                if ((g.GameId ?? "").StartsWith(Apps.GameIdPrefix)) continue;
                var act = g.GameActions.Where(a => a.Type == GameActionType.File && !IsSteamUrl(a) && !string.IsNullOrEmpty(a.Path)).OrderByDescending(a => a.IsPlayAction).First();
                var path = Expand(g, act.Path);
                if (!Path.IsPathRooted(path) || File.Exists(path)) continue;
                // take the longest matching game folder as base
                var from = roots.Where(r => path.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase)).OrderByDescending(r => r.Length).FirstOrDefault();
                if (from == null) continue;
                var rel = path.Substring(from.Length + 1);
                foreach (var to in roots.Where(r => !string.Equals(r, from, StringComparison.OrdinalIgnoreCase)))
                {
                    var cand = Path.Combine(to, rel);
                    if (!File.Exists(cand)) continue;
                    if (dry) { rep.Line($"[Dry run] moved: {g.Name}  {from} -> {to}"); break; }
                    string Move(string p) => string.IsNullOrEmpty(p) || !p.StartsWith(from + "\\", StringComparison.OrdinalIgnoreCase) ? p : to + p.Substring(from.Length);
                    g.InstallDirectory = Move(g.InstallDirectory);
                    foreach (var a in g.GameActions.Where(x => x.Type == GameActionType.File))
                    {
                        if (!string.IsNullOrEmpty(a.Path) && !a.Path.Contains("{InstallDir}")) a.Path = Move(a.Path);
                        a.WorkingDir = Move(a.WorkingDir);
                    }
                    g.IsInstalled = true;
                    changed.Add(g);
                    rep.Line($"PC game move detected: {g.Name}  {from} -> {to}");
                    break;
                }
            }
            // 1.2: many games missing at once = drive offline / Steam unreadable -> do not hide them all
            var lost = changed.Count(x => !x.IsInstalled);
            if (lost > 10 && lost * 2 > changed.Count + db.Games.Count(x => x.IsInstalled))
            {
                rep.Line($"Local games: {lost} games would become 'not installed' at once - drive offline? Install state left unchanged");
                foreach (var g in changed.Where(x => !x.IsInstalled)) g.IsInstalled = true;
                changed.RemoveAll(x => x.IsInstalled);
            }
            if (changed.Count > 0) using (db.BufferedUpdate()) foreach (var g in changed) db.Games.Update(g);
        }

        // ---------------- Install state ----------------
        private static readonly Guid SteamPlugin = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");

        /// <summary>
        /// Checks for every game whether it is really startable and sets "installed" accordingly:
        ///  - program file present (own/local games)
        ///  - steam://rungameid/&lt;shortcut&gt;: only if the shortcut exists in this Steam and its program is present
        ///  - steam://rungameid/&lt;AppId&gt; and Steam library games: only if Steam has the game installed (appmanifest)
        ///  - Xbox apps (shell:AppsFolder): install folder present
        /// Emulator games are checked by the library maintenance (ROM file), apps are not touched.
        /// </summary>
        public void Sweep()
        {
            var db = api.Database;
            var steam = SteamInfo.Load();
            var changed = new List<Game>();
            foreach (var g in db.Games.ToList())
            {
                if ((g.GameId ?? "").StartsWith(Apps.GameIdPrefix)) continue;
                bool? exists = null;
                string dir = null;
                if (g.PluginId == SteamPlugin)
                {
                    if (!steam.Complete) continue;
                    if (steam.Installed.TryGetValue(g.GameId ?? "", out dir)) exists = true; else exists = false;
                }
                else if (g.PluginId == Guid.Empty || IsSimpleLibrary(g.PluginId))
                {
                    if (Recompilations.Is(g)) continue; // status is set by the Quiver import (installer only = not set up)
                    if (g.GameActions == null || g.GameActions.Count == 0) continue;
                    if (g.GameActions.Any(a => a.Type == GameActionType.Emulator)) continue;
                    var results = g.GameActions.Select(a => Startable(g, a, steam)).Where(r => r.HasValue).ToList();
                    if (results.Count == 0) continue;
                    exists = results.Any(r => r.Value);
                }
                if (exists == null || g.IsInstalled == exists.Value) continue;
                g.IsInstalled = exists.Value;
                if (dir != null) g.InstallDirectory = dir;
                changed.Add(g);
                rep.Line((exists.Value ? "Game present -> installed: " : "Game missing -> not installed: ") + g.Name);
            }
            if (changed.Count > 0) using (db.BufferedUpdate()) foreach (var g in changed) db.Games.Update(g);
        }

        /// <summary>true/false = startable/not startable, null = cannot be checked.</summary>
        private bool? Startable(Game g, GameAction a, SteamInfo steam)
        {
            var p = a.Path ?? "";
            if (IsSteamUrl(a))
            {
                var m = Regex.Match(p, @"rungameid/(\d+)|run/(\d+)", RegexOptions.IgnoreCase);
                if (!m.Success || !ulong.TryParse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, out var id)) return null;
                if (id >> 32 != 0) return steam.Shortcuts.Contains((uint)(id >> 32)); // Non-Steam shortcut
                return steam.Installed.ContainsKey(id.ToString());
            }
            if (a.Type == GameActionType.URL) return null;
            if (a.Type != GameActionType.File) return null;
            if ((a.Arguments ?? "").IndexOf("shell:AppsFolder", StringComparison.OrdinalIgnoreCase) >= 0)
                return !string.IsNullOrEmpty(g.InstallDirectory) && Directory.Exists(Expand(g, g.InstallDirectory));
            var path = Expand(g, p);
            if (!Path.IsPathRooted(path)) return null;
            return File.Exists(path);
        }

        /// <summary>Steam on this PC: installed AppIds (appmanifest) and valid non-Steam shortcuts (shortcuts.vdf).</summary>
        private class SteamInfo
        {
            public Dictionary<string, string> Installed = new Dictionary<string, string>();
            public HashSet<uint> Shortcuts = new HashSet<uint>();
            public bool Complete;   // 1.2: false = registry/library unreadable or a library drive offline -> Sweep leaves Steam games alone

            public static SteamInfo Load()
            {
                var si = new SteamInfo();
                try
                {
                    var steam = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
                    if (string.IsNullOrEmpty(steam)) return si;
                    steam = steam.Replace('/', '\\');
                    var libs = new List<string> { steam };
                    var lf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
                    if (File.Exists(lf)) libs.AddRange(Regex.Matches(File.ReadAllText(lf), "\"path\"\\s+\"([^\"]+)\"").Cast<Match>().Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
                    var complete = true;
                    foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        var sa = Path.Combine(lib, "steamapps");
                        if (!Directory.Exists(sa)) { complete = false; continue; }
                        foreach (var f in Directory.GetFiles(sa, "appmanifest_*.acf"))
                        {
                            var t = File.ReadAllText(f);
                            var id = Regex.Match(t, "\"appid\"\\s+\"(\\d+)\"").Groups[1].Value;
                            var inst = Regex.Match(t, "\"installdir\"\\s+\"([^\"]+)\"").Groups[1].Value;
                            var dir = Path.Combine(sa, "common", inst);
                            if (id.Length > 0 && inst.Length > 0 && Directory.Exists(dir)) si.Installed[id] = dir;
                        }
                    }
                    si.Complete = complete;
                    var ud = Path.Combine(steam, "userdata");
                    if (Directory.Exists(ud))
                        foreach (var vdf in Directory.GetFiles(ud, "shortcuts.vdf", SearchOption.AllDirectories))
                        {
                            var b = File.ReadAllBytes(vdf);
                            var txt = System.Text.Encoding.GetEncoding(28591).GetString(b);
                            foreach (Match m in Regex.Matches(txt, @"\x02appid\x00(.{4})", RegexOptions.Singleline))
                            {
                                var idb = System.Text.Encoding.GetEncoding(28591).GetBytes(m.Groups[1].Value);
                                var rest = txt.Substring(m.Index, Math.Min(2000, txt.Length - m.Index));
                                var exe = Regex.Match(rest, @"(?i)\x01exe\x00([^\x00]*)").Groups[1].Value.Trim('"');
                                if (exe.Length > 0 && File.Exists(exe)) si.Shortcuts.Add(BitConverter.ToUInt32(idb, 0));
                            }
                        }
                }
                catch { }
                return si;
            }
        }

        private bool IsSimpleLibrary(Guid pluginId)
        {
            var p = api.Addons.Plugins.FirstOrDefault(x => x.Id == pluginId);
            if (p == null) return true; // disabled import plugin (e.g. AutoImport) -> we take over
            var n = p.GetType().Name;
            return n.IndexOf("AutoImport", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("LocalLibrary", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public void Dispose() { foreach (var w in watchers) w.Dispose(); timer.Dispose(); periodic.Dispose(); }
    }
}
