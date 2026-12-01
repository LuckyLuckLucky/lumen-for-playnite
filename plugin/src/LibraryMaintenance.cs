using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ConsoleHub
{
    /// <summary>
    /// Maintains the emulated games:
    ///  1. merges old entries (file missing) with newly scanned entries of the same file
    ///     -> play time, cover, achievements stay, duplicates disappear
    ///  2. makes sure every game starts with the emulator/profile configured for its folder
    ///  3. marks games without an existing file as "not installed" (and back again)
    ///  4. corrects names (Wii U titles from meta.xml, "Legend of Zelda, The" -> "The Legend of Zelda")
    ///     and reloads cover/background/description via IGDB when needed
    /// </summary>
    internal class LibraryMaintenance
    {
        private static readonly Guid IgdbId = Guid.Parse("000001db-dbd1-46c6-b5d0-b1ba559d10e4");
        private static readonly Regex Article = new Regex(@"^(?<a>.+?), (?<art>The|A|An)(?<rest>(\s*[-:].*)?)$", RegexOptions.Compiled);
        private static readonly Regex TitleId = new Regex(@"\[(0005[0-9a-fA-F]{12})\]", RegexOptions.Compiled);
        private readonly IPlayniteAPI api;
        private readonly EmulationConfig cfg;
        private readonly Reporter rep;
        private readonly object runLock = new object();

        private const string BiosSetsFile = "arcade-bios-hidden.json";
        /// <summary>MAME / FBNeo BIOS and device sets (boards, sound chips, MCUs) - needed by other sets, not playable on their own.</summary>
        private static readonly HashSet<string> BiosSets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "atarisy1", "bsmt2000", "coh1000a", "coh1000c", "coh1000t", "coh1001l", "coh1002e", "coh1002l", "coh1002m", "coh1002t", "coh1002v", "coh3002c", "coh3002t",
            "crysbios", "decocass", "iteagle", "konamigv", "konamigx", "namco50", "namco51", "namco52", "namco53", "namco54", "namco62", "namcoc69", "namcoc70", "namcoc75", "namcoc76",
            "neogeo", "pgm", "playch10", "qsound", "skns", "taitotz", "tms32031", "ym2608", "isgsm", "nmk004", "cchip", "bubsys", "midssio", "naomi", "naomi2", "awbios", "stvbios",
            "cpzn1", "cpzn2", "megaplay", "megatech", "sys246", "sys256", "hng64", "chihiro", "triforce", "segasp", "hikaru", "galgbios", "alg_bios", "ar_bios", "aleck64",
        };

        public LibraryMaintenance(IPlayniteAPI api, EmulationConfig cfg, Reporter rep)
        {
            this.api = api; this.cfg = cfg; this.rep = rep;
        }

        private class Entry { public Game Game; public string Path; public bool Exists; }

        public void Run()
        {
            lock (runLock)
            {
                try { RunInternal(); }
                catch (Exception e) { rep.Line("ERROR in library maintenance: " + e); }
            }
        }

        private void RunInternal()
        {
            var db = api.Database;
            var entries = db.Games
                .Where(g => g.Roms != null && g.Roms.Count > 0 && g.GameActions != null && g.GameActions.Any(a => a.Type == GameActionType.Emulator))
                .Select(g =>
                {
                    var p = SafeExpand(g, g.Roms[0].Path);
                    return new Entry { Game = g, Path = p, Exists = !string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p)) };
                }).ToList();

            var update = new HashSet<Game>();
            var needMeta = new List<Game>();
            var stale = entries.Where(e => !e.Exists).ToList();

            // 1) Merge - 4.0 (A9): only propose; executed only after asking in the duplicate dialog
            foreach (var n in entries.Where(e => e.Exists && UnderRoot(e.Path)).ToList())
            {
                var o = stale.FirstOrDefault(s => SameRom(s.Path, n.Path));
                if (o == null) continue;
                stale.Remove(o);
                Guid oid = o.Game.Id, nid = n.Game.Id;
                Duplicates.Current?.SuggestMerge(o.Game, n.Game, L.T("same file ") + Path.GetFileName(n.Path), () => MergeNow(oid, nid));
            }

            // 1b) 1.2.1: two live entries for the very same file (fallback import + Playnite's scanner both imported a folder,
            // e.g. all DS games twice) -> keep the richest entry, carry play data over, remove the copy. The file is never touched.
            var removed = new HashSet<Guid>();
            foreach (var grp in entries.Where(e => e.Exists && UnderRoot(e.Path)).GroupBy(e => Clean(e.Path), StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1).ToList())
            {
                var list = grp.Select(x => x.Game).OrderByDescending(x => x.Playtime).ThenByDescending(x => x.LastActivity ?? DateTime.MinValue)
                    .ThenByDescending(x => x.Favorite).ThenByDescending(x => !string.IsNullOrEmpty(x.CoverImage)).ThenBy(x => x.Added ?? DateTime.MaxValue).ToList();
                var keep = list[0];
                foreach (var dup in list.Skip(1))
                {
                    keep.Playtime += dup.Playtime; keep.PlayCount += dup.PlayCount;
                    if ((dup.LastActivity ?? DateTime.MinValue) > (keep.LastActivity ?? DateTime.MinValue)) keep.LastActivity = dup.LastActivity;
                    keep.Favorite |= dup.Favorite;
                    if (dup.TagIds != null) { keep.TagIds = keep.TagIds ?? new List<Guid>(); foreach (var t in dup.TagIds) if (!keep.TagIds.Contains(t)) keep.TagIds.Add(t); }
                    if (string.IsNullOrEmpty(keep.CoverImage) && !string.IsNullOrEmpty(dup.CoverImage)) keep.CoverImage = CopyFile(dup.CoverImage, keep.Id);
                    if (string.IsNullOrEmpty(keep.BackgroundImage) && !string.IsNullOrEmpty(dup.BackgroundImage)) keep.BackgroundImage = CopyFile(dup.BackgroundImage, keep.Id);
                    if (string.IsNullOrEmpty(keep.Description) && !string.IsNullOrEmpty(dup.Description)) keep.Description = dup.Description;
                    removed.Add(dup.Id);
                }
                update.Add(keep);
            }
            if (removed.Count > 0)
            {
                using (db.BufferedUpdate()) foreach (var g in update) db.Games.Update(g);
                using (db.BufferedUpdate()) foreach (var id in removed) db.Games.Remove(id);
                rep.Line($"Library: {removed.Count} duplicate entries of the same game file removed (play data kept)");
                entries.RemoveAll(e => removed.Contains(e.Game.Id));
            }

            // 1c) 1.5 (owner 2026-11-30): MAME BIOS / device sets are no games - hide them once (files stay: other sets need them).
            // Unhidden by the owner later = stays visible (ledger).
            try
            {
                var done = ConsoleHub.Store.Load<List<string>>(BiosSetsFile);
                var hide = entries.Where(e => !e.Game.Hidden && !done.Contains(e.Game.Id.ToString()) && BiosSets.Contains(Path.GetFileNameWithoutExtension(e.Path ?? ""))
                                              && (Path.GetExtension(e.Path ?? "").Equals(".zip", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(e.Path ?? "").Equals(".7z", StringComparison.OrdinalIgnoreCase))).ToList();
                if (hide.Count > 0)
                {
                    using (db.BufferedUpdate()) foreach (var e in hide) { e.Game.Hidden = true; db.Games.Update(e.Game); done.Add(e.Game.Id.ToString()); }
                    ConsoleHub.Store.Save(BiosSetsFile, done);
                    rep.Line($"Library: {hide.Count} arcade BIOS/device sets hidden (no games; files kept): " + string.Join(", ", hide.Select(e => Path.GetFileNameWithoutExtension(e.Path))));
                }
            }
            catch (Exception ex) { rep.Line("BIOS sets: " + ex.Message); }

            // 2) + 4) check emulator/profile/platform/name
            foreach (var e in entries.Where(x => x.Exists && UnderRoot(x.Path)))
            {
                var g = e.Game;
                var sc = BestScanner(e.Path);
                if (sc != null)
                {
                    var act = g.GameActions.FirstOrDefault(a => a.Type == GameActionType.Emulator && a.IsPlayAction) ?? g.GameActions.First(a => a.Type == GameActionType.Emulator);
                    if (act.EmulatorId != sc.EmulatorId || act.EmulatorProfileId != sc.EmulatorProfileId || act.OverrideDefaultArgs)
                    {
                        act.EmulatorId = sc.EmulatorId; act.EmulatorProfileId = sc.EmulatorProfileId;
                        act.OverrideDefaultArgs = false; act.AdditionalArguments = null; act.Arguments = null;
                        update.Add(g);
                        rep.Line($"Launch command corrected: {g.Name} -> {db.Emulators[sc.EmulatorId]?.Name}");
                    }
                    if (sc.OverridePlatformId != Guid.Empty && (g.PlatformIds == null || g.PlatformIds.Count != 1 || g.PlatformIds[0] != sc.OverridePlatformId))
                    {
                        g.PlatformIds = new List<Guid> { sc.OverridePlatformId };
                        update.Add(g);
                    }
                }
                var newName = BetterName(g.Name, e.Path);
                // R4: MAME sets imported under their short name ("sengekis") -> title from RetroArch's MAME.rdb
                if (newName == null && MameNames.IsShortName(g.Name, e.Path) && IsArcade(g)) newName = MameNames.Title(api, g.Name);
                else if (newName == null && IsArcade(g)) newName = MameNames.StripVersion(g.Name);
                if (newName != null && newName != g.Name)
                {
                    rep.Line($"Name corrected: '{g.Name}' -> '{newName}'");
                    g.Name = newName;
                    update.Add(g);
                    if (string.IsNullOrEmpty(g.CoverImage)) needMeta.Add(g);
                    SteamGridDb.Retry(api, g.Id); // new name -> new SteamGridDB match chance (ignore the 14-day ledger)
                }
                if (string.IsNullOrEmpty(g.CoverImage) && !needMeta.Contains(g) && MetaDue(g)) needMeta.Add(g);
            }

            // 3) install state
            // N12: many files missing at once = drive/NAS offline -> leave the install state alone instead of hiding a whole library
            var missing = entries.Count(x => !x.Exists && x.Game.IsInstalled);
            var offline = missing > 10 && missing * 2 > entries.Count;
            if (offline) rep.Line($"Library check: {missing} of {entries.Count} game files missing - drive offline? Install state left unchanged");
            foreach (var e in entries)
            {
                if (offline) break;
                if (e.Game.IsInstalled != e.Exists)
                {
                    e.Game.IsInstalled = e.Exists;
                    update.Add(e.Game);
                    rep.Line((e.Exists ? "Available again: " : "File missing -> not installed: ") + e.Game.Name);
                }
            }

            if (update.Count > 0)
            {
                using (db.BufferedUpdate())
                {
                    foreach (var g in update) db.Games.Update(g);
                }
                rep.Line($"Library maintenance: {update.Count} updated");
            }

            foreach (var g in needMeta) DownloadMetadata(g);
        }

        /// <summary>Merge after asking: the old entry takes over the file/launch command of the new one, the new one is removed.</summary>
        private bool MergeNow(Guid oldId, Guid newId)
        {
            lock (runLock)
            {
                var db = api.Database;
                var og = db.Games[oldId]; var ng = db.Games[newId];
                if (og == null || ng == null || ng.Roms == null || ng.Roms.Count == 0) { rep.Line("Merge skipped: entry no longer exists"); return false; }
                og.Roms = new ObservableCollection<GameRom>(ng.Roms.Select(r => new GameRom(r.Name, Clean(SafeExpand(ng, r.Path)))));
                og.InstallDirectory = ng.InstallDirectory;
                og.GameActions = new ObservableCollection<GameAction>((ng.GameActions ?? new ObservableCollection<GameAction>()).Select(CopyAction));
                og.PlatformIds = ng.PlatformIds?.ToList();
                og.IsInstalled = true;
                if (string.IsNullOrEmpty(og.CoverImage) && !string.IsNullOrEmpty(ng.CoverImage)) og.CoverImage = CopyFile(ng.CoverImage, og.Id);
                if (string.IsNullOrEmpty(og.BackgroundImage) && !string.IsNullOrEmpty(ng.BackgroundImage)) og.BackgroundImage = CopyFile(ng.BackgroundImage, og.Id);
                if (string.IsNullOrEmpty(og.Icon) && !string.IsNullOrEmpty(ng.Icon)) og.Icon = CopyFile(ng.Icon, og.Id);
                using (db.BufferedUpdate()) { db.Games.Update(og); db.Games.Remove(ng.Id); }
                rep.Line($"Merged: '{og.Name}' takes over {og.Roms[0].Path} (duplicate '{ng.Name}' removed)");
                return true;
            }
        }

        // ---------------- Helpers ----------------

        private string SafeExpand(Game g, string path)
        {
            try { return Clean(api.ExpandGameVariables(g, path ?? "")); } catch { return path; }
        }

        private static string Clean(string p)
        {
            if (string.IsNullOrEmpty(p)) return p;
            try { return Path.GetFullPath(p); } catch { return p; }
        }

        private RetryLedger metaLedger;
        private string AttemptFile => Path.Combine(rep.DataDir, "metadata-versucht.txt");

        /// <summary>1.3 (L-3): a game without cover gets a metadata download again after 7 days, then every 30 days (was: once ever).
        /// The old "once ever" list is taken over as first misses (retry in 7 days); a renamed game is retried at once.</summary>
        private bool MetaDue(Game g)
        {
            if (metaLedger == null)
            {
                var fresh = !File.Exists(Path.Combine(rep.DataDir, "metadata-misses.txt"));
                metaLedger = new RetryLedger(rep.DataDir, "metadata");
                if (fresh && File.Exists(AttemptFile))
                {
                    foreach (var l in File.ReadAllLines(AttemptFile)) if (Guid.TryParse(l, out var id)) metaLedger.Miss(id.ToString(), api.Database.Games[id]?.Name ?? "");
                    metaLedger.Save();
                }
            }
            if (!metaLedger.Due(g.Id.ToString(), g.Name)) return false;
            metaLedger.Miss(g.Id.ToString(), g.Name);   // the download runs in Playnite; a found cover ends the retries (no cover -> no need)
            metaLedger.Save();
            return true;
        }

        private bool UnderRoot(string p) => p != null && p.StartsWith(cfg.RomRoot.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

        private static bool SameRom(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            var ta = TitleId.Match(a); var tb = TitleId.Match(b);
            if (ta.Success && tb.Success) return string.Equals(ta.Groups[1].Value, tb.Groups[1].Value, StringComparison.OrdinalIgnoreCase)
                                                && string.Equals(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
            return string.Equals(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
        }

        private GameScannerConfig BestScanner(string path)
        {
            var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            var cands = api.Database.GameScanners.Where(s => !string.IsNullOrEmpty(s.Directory) &&
                path.StartsWith(s.Directory.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)).ToList();
            if (cands.Count <= 1) return cands.FirstOrDefault();
            return cands.FirstOrDefault(s => EmuInfo.ProfileExtensions(api, s).Contains(ext)) ?? cands.First();
        }

        private static GameAction CopyAction(GameAction a)
        {
            return new GameAction
            {
                Type = a.Type, Name = a.Name, IsPlayAction = a.IsPlayAction, EmulatorId = a.EmulatorId, EmulatorProfileId = a.EmulatorProfileId,
                OverrideDefaultArgs = a.OverrideDefaultArgs, Arguments = a.Arguments, AdditionalArguments = a.AdditionalArguments,
                Path = a.Path, WorkingDir = a.WorkingDir, TrackingMode = a.TrackingMode, TrackingPath = a.TrackingPath,
                InitialTrackingDelay = a.InitialTrackingDelay, TrackingFrequency = a.TrackingFrequency, Script = a.Script
            };
        }

        private string CopyFile(string dbFile, Guid target)
        {
            try
            {
                var full = api.Database.GetFullFilePath(dbFile);
                return File.Exists(full) ? api.Database.AddFile(full, target) : null;
            }
            catch { return null; }
        }

        private bool IsArcade(Game g) =>
            g.PlatformIds != null && g.PlatformIds.Any(id => { var n = api.Database.Platforms[id]?.Name ?? ""; return n.IndexOf("Arcade", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("MAME", StringComparison.OrdinalIgnoreCase) >= 0; });

        /// <summary>Returns a better name or null.</summary>
        internal static string BetterName(string name, string romPath)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            if (romPath != null && romPath.EndsWith(".rpx", StringComparison.OrdinalIgnoreCase)
                && string.Equals(name, Path.GetFileNameWithoutExtension(romPath), StringComparison.OrdinalIgnoreCase))
            {
                var meta = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(romPath), "..", "meta", "meta.xml"));
                if (File.Exists(meta))
                {
                    try
                    {
                        var x = XDocument.Load(meta);
                        var ln = x.Root?.Element("longname_de")?.Value;
                        if (string.IsNullOrWhiteSpace(ln)) ln = x.Root?.Element("longname_en")?.Value;
                        if (!string.IsNullOrWhiteSpace(ln))
                        {
                            ln = Regex.Replace(ln, @"\s+", " ").Trim();
                            // "THE LEGEND OF ZELDA The Wind Waker HD" -> smooth capital-letter prefix
                            return Regex.Replace(ln, @"\b([A-Z]{2,})\b", m => m.Value.Length <= 3 && m.Value != "THE" ? m.Value : m.Value.Substring(0, 1) + m.Value.Substring(1).ToLowerInvariant());
                        }
                    }
                    catch { }
                }
                // fallback: folder name without [..] tags
                var folder = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(romPath)) ?? "");
                folder = Regex.Replace(folder, @"\s*\[[^\]]*\]", "").Trim();
                if (!string.IsNullOrEmpty(folder)) return folder;
            }
            var m2 = Article.Match(name);
            if (m2.Success) return (m2.Groups["art"].Value + " " + m2.Groups["a"].Value + m2.Groups["rest"].Value).Trim();
            return null;
        }

        /// <summary>Load cover, background, description and date via the built-in IGDB plugin.</summary>
        public void DownloadMetadata(Game g)
        {
            try
            {
                var plugin = api.Addons.Plugins.OfType<MetadataPlugin>().FirstOrDefault(p => p.Id == IgdbId);
                if (plugin == null) { rep.Line("IGDB plugin not found"); return; }
                using (var prov = plugin.GetMetadataProvider(new MetadataRequestOptions(g, true)))
                {
                    var args = new GetMetadataFieldArgs();
                    var fields = prov.AvailableFields ?? new List<MetadataField>();
                    if (string.IsNullOrEmpty(g.CoverImage) && fields.Contains(MetadataField.CoverImage)) g.CoverImage = Store(prov.GetCoverImage(args), g.Id);
                    if (string.IsNullOrEmpty(g.BackgroundImage) && fields.Contains(MetadataField.BackgroundImage)) g.BackgroundImage = Store(prov.GetBackgroundImage(args), g.Id);
                    if (string.IsNullOrEmpty(g.Description) && fields.Contains(MetadataField.Description)) g.Description = prov.GetDescription(args);
                    if (g.ReleaseDate == null && fields.Contains(MetadataField.ReleaseDate)) g.ReleaseDate = prov.GetReleaseDate(args);
                }
                api.Database.Games.Update(g);
                rep.Line($"Metadata reloaded: {g.Name} (cover={!string.IsNullOrEmpty(g.CoverImage)})");
            }
            catch (Exception e) { rep.Line("Metadata for " + g.Name + " failed: " + e.Message); }
        }

        private string Store(MetadataFile f, Guid gameId)
        {
            if (f == null) return null;
            var tmp = Path.Combine(Path.GetTempPath(), "consolehub_" + Guid.NewGuid() + Path.GetExtension(f.FileName ?? f.Path ?? ".jpg"));
            try
            {
                if (f.HasImageData && f.Content != null) File.WriteAllBytes(tmp, f.Content);
                else if (!string.IsNullOrEmpty(f.Path) && f.Path.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (var wc = new TimedWebClient()) wc.DownloadFile(f.Path, tmp);
                }
                else if (!string.IsNullOrEmpty(f.Path) && File.Exists(f.Path)) tmp = f.Path;
                else return null;
                return api.Database.AddFile(tmp, gameId);
            }
            catch { return null; }
            finally { try { if (tmp.Contains("consolehub_") && File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }
    }
}
