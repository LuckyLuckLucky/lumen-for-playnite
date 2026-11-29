using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace ConsoleHub
{
    /// <summary>
    /// Prüft und vervollständigt die Spieldaten:
    /// - genau eine passende Plattform (PC-Spiele: PC; emulierte: die Konsole des Scanners; Programme: Apps)
    /// - Quelle setzen (Emulation / Lokal / Apps), "Windows" aus Steam-Verknüpfungen -> "PC (Windows)"
    /// - leere bzw. offensichtliche Fehleinträge ausblenden (nicht löschen)
    /// - fehlende Metadaten (Genre, Entwickler, Publisher, Features, Jahr, Beschreibung, Cover, Hintergrund, Wertung) über IGDB ergänzen,
    ///   ohne vorhandene Angaben zu überschreiben
    /// - Abschluss-Status auf Deutsch
    /// </summary>
    internal class LibraryAudit
    {
        private static readonly Guid IgdbId = Guid.Parse("000001db-dbd1-46c6-b5d0-b1ba559d10e4");
        private static readonly string[] Junk = { "gamelaunchhelper", "witness_d3d11", "SPEED2", "60SecondsReatomized", "LH B8880841~AG", "New Game" };
        private static readonly string[] Tools = { "Modrinth App", "Lossless Scaling" };
        private readonly IPlayniteAPI api;
        private readonly Reporter rep;
        private bool dry;

        public LibraryAudit(IPlayniteAPI api, Reporter rep) { this.api = api; this.rep = rep; }

        private string AttemptFile => Path.Combine(rep.DataDir, "metadata-v2-versucht.txt");

        public void Run(bool dryRun)
        {
            dry = dryRun;
            var db = api.Database;
            rep.Line(dry ? "=== DRY RUN data check ===" : "=== Data check ===");
            var pc = db.Platforms.FirstOrDefault(p => p.SpecificationId == "pc_windows");
            var apps = db.Platforms.FirstOrDefault(p => p.Name == "Apps");
            var winAlias = db.Platforms.Where(p => p.Name == "Windows" && p.SpecificationId != "pc_windows").Select(p => p.Id).ToList();
            var srcEmu = Source("Emulation"); var srcLocal = Source("Lokal"); var srcApps = Source("Apps");
            int changed = 0, hidden = 0;
            var toFill = new List<Game>();

            using (dry ? null : db.BufferedUpdate())
            {
                foreach (var g in db.Games.ToList())
                {
                    var notes = new List<string>();
                    var isApp = (g.GameId ?? "").StartsWith(Apps.GameIdPrefix) || Tools.Contains(g.Name);
                    var emulated = g.GameActions?.Any(a => a.Type == GameActionType.Emulator) == true || (g.Roms?.Count > 0 && g.PluginId == Guid.Empty && !isApp);
                    var recomp = Recompilations.Is(g);   // 3.0: eigene Welt – Plattform/Quelle setzt der Quiver-Import
                    var pcGame = !isApp && !emulated && !recomp;

                    // ---- Fehleinträge ausblenden ----
                    if (!g.Hidden && Junk.Any(j => string.Equals(g.Name, j, StringComparison.OrdinalIgnoreCase)) && g.Playtime < 600)
                    {
                        notes.Add("hidden (bogus entry)"); if (!dry) g.Hidden = true; hidden++;
                    }

                    // ---- Plattform ----
                    var plats = g.PlatformIds?.ToList() ?? new List<Guid>();
                    List<Guid> want = null;
                    if (isApp && apps != null) want = new List<Guid> { apps.Id };
                    else if (pcGame && pc != null) want = new List<Guid> { pc.Id };
                    else if (emulated && plats.Count > 1)
                    {
                        // Konsole des ROM-Ordners: Plattform, deren Infos zum Ordnernamen passen, sonst die "älteste" (erste) Konsole
                        var dir = (g.InstallDirectory ?? "").ToLowerInvariant();
                        var hit = plats.Select(id => db.Platforms[id]).Where(p => p != null)
                                       .FirstOrDefault(p => dir.Contains((p.Name ?? "").ToLowerInvariant().Replace("nintendo ", "").Trim()));
                        want = new List<Guid> { (hit ?? db.Platforms[plats[0]])?.Id ?? plats[0] };
                    }
                    if (want != null && !(plats.Count == want.Count && !plats.Except(want).Any()))
                    {
                        notes.Add("Platform: [" + string.Join(", ", plats.Select(id => db.Platforms[id]?.Name)) + "] -> " + string.Join(", ", want.Select(id => db.Platforms[id]?.Name)));
                        if (!dry) g.PlatformIds = want;
                    }
                    else if (winAlias.Count > 0 && plats.Any(winAlias.Contains) && pc != null)
                    {
                        notes.Add("Platform: Windows -> PC (Windows)");
                        if (!dry) g.PlatformIds = plats.Select(id => winAlias.Contains(id) ? pc.Id : id).Distinct().ToList();
                    }

                    // ---- Quelle ----
                    var srcName = g.SourceId == Guid.Empty ? null : db.Sources[g.SourceId]?.Name;
                    Guid? wantSrc = null;
                    if (isApp && srcName != "Apps") wantSrc = srcApps;
                    else if (emulated && string.IsNullOrEmpty(srcName)) wantSrc = srcEmu;
                    else if (pcGame && g.PluginId == Guid.Empty && (string.IsNullOrEmpty(srcName) || srcName == "AutoImport")) wantSrc = srcLocal;
                    if (wantSrc != null) { notes.Add($"Source: {srcName ?? "-"} -> {db.Sources[wantSrc.Value]?.Name ?? "new"}"); if (!dry) g.SourceId = wantSrc.Value; }

                    if (notes.Count > 0)
                    {
                        changed++;
                        rep.Line($"{(dry ? "[Dry run] " : "")}{g.Name}: {string.Join("; ", notes)}");
                        if (!dry) db.Games.Update(g);
                    }

                    if (!g.Hidden && !isApp && MissingSomething(g)) toFill.Add(g);
                }
                if (!dry) LocalizeCompletionStatuses();
                EnsureExtraGames(pc, srcLocal);
            }
            rep.Line($"Data check: {changed} games corrected, {hidden} hidden, {toFill.Count} with missing details");

            // ---- fehlende Metadaten ergänzen (je Spiel nur ein Versuch) ----
            if (dry) { foreach (var g in toFill) rep.Line($"[Dry run] would add metadata: {g.Name} ({string.Join(", ", Missing(g))})"); return; }
            var tried = new HashSet<string>(File.Exists(AttemptFile) ? File.ReadAllLines(AttemptFile) : new string[0]);
            foreach (var g in toFill.Where(x => !tried.Contains(x.Id.ToString())))
            {
                Fill(g);
                try { File.AppendAllText(AttemptFile, g.Id + Environment.NewLine); } catch { }
            }
        }

        /// <summary>Spiele außerhalb der Spiele-Ordner (Xbox-App, Launcher in AppData), die sonst fehlen würden.</summary>
        private void EnsureExtraGames(Platform pc, Guid? src)
        {
            // P1: the list lives in localgames.json "ExtraGames" (was hard-coded with the owner's games)
            var extras = (LocalGamesConfig.Current?.ExtraGames ?? new List<ExtraGame>())
                .Where(e => !string.IsNullOrWhiteSpace(e?.Name) && !string.IsNullOrWhiteSpace(e.Path) && !string.IsNullOrWhiteSpace(e.Check))
                .Select(e => new { e.Name, Path = LumenPaths.Expand(e.Path), Args = e.Args ?? "", Check = LumenPaths.Expand(e.Check) }).ToList();
            foreach (var x in extras)
            {
                if (!File.Exists(x.Check) && !Directory.Exists(x.Check)) continue;
                var old = api.Database.Games.FirstOrDefault(g => string.Equals(g.Name, x.Name, StringComparison.OrdinalIgnoreCase));
                if (old != null)
                {
                    // vorhandener Eintrag zeigt auf einen Ort, an dem das Spiel nicht (mehr) liegt -> auf die echte Installation umstellen
                    var play = old.GameActions?.FirstOrDefault(a => a.IsPlayAction) ?? old.GameActions?.FirstOrDefault();
                    var ok = old.IsInstalled && play != null && (play.Path == x.Path || (System.IO.Path.IsPathRooted(play.Path ?? "") && File.Exists(play.Path)));
                    if (ok) continue;
                    if (dry) { rep.Line("[Dry run] would switch entry: " + x.Name); continue; }
                    old.GameActions = new System.Collections.ObjectModel.ObservableCollection<GameAction> { new GameAction { Type = GameActionType.File, Name = L.T("Play"), IsPlayAction = true, Path = x.Path, Arguments = x.Args } };
                    old.InstallDirectory = Directory.Exists(x.Check) ? x.Check : System.IO.Path.GetDirectoryName(x.Check);
                    old.IsInstalled = true; old.IncludeLibraryPluginAction = false;
                    api.Database.Games.Update(old);
                    rep.Line("Entry switched to real installation: " + x.Name + " -> " + x.Path);
                    continue;
                }
                if (dry) { rep.Line("[Dry run] would add game: " + x.Name); continue; }
                var meta = new GameMetadata
                {
                    Name = x.Name, IsInstalled = true, InstallDirectory = Directory.Exists(x.Check) ? x.Check : System.IO.Path.GetDirectoryName(x.Check),
                    Platforms = pc == null ? new HashSet<MetadataProperty> { new MetadataSpecProperty("pc_windows") } : new HashSet<MetadataProperty> { new MetadataIdProperty(pc.Id) },
                    Source = new MetadataNameProperty("Lokal"),
                    GameActions = new List<GameAction> { new GameAction { Type = GameActionType.File, Name = L.T("Play"), IsPlayAction = true, Path = x.Path, Arguments = x.Args } }
                };
                api.Database.ImportGame(meta);
                rep.Line("Game added: " + x.Name);
            }
        }

        private Guid? Source(string name)
        {
            var s = api.Database.Sources.FirstOrDefault(x => x.Name == name);
            if (s == null && !dry) s = api.Database.Sources.Add(name);
            return s?.Id;
        }

        private static bool MissingSomething(Game g) => Missing(g).Count > 0;

        private static List<string> Missing(Game g)
        {
            var m = new List<string>();
            if (g.GenreIds == null || g.GenreIds.Count == 0) m.Add("Genre");
            if (g.DeveloperIds == null || g.DeveloperIds.Count == 0) m.Add(L.T("Developer"));
            if (g.ReleaseDate == null) m.Add("Year");
            if (string.IsNullOrEmpty(g.Description)) m.Add(L.T("Description"));
            if (string.IsNullOrEmpty(g.CoverImage)) m.Add("Cover");
            if (string.IsNullOrEmpty(g.BackgroundImage)) m.Add(L.T("Background"));
            if (g.FeatureIds == null || g.FeatureIds.Count == 0) m.Add("Features");
            return m;
        }

        /// <summary>Nur leere Felder füllen – vorhandene Angaben bleiben unangetastet.</summary>
        private void Fill(Game g)
        {
            try
            {
                var plugin = api.Addons.Plugins.OfType<MetadataPlugin>().FirstOrDefault(p => p.Id == IgdbId);
                if (plugin == null) return;
                var filled = new List<string>();
                foreach (var probeName in SearchNames(g.Name))
                {
                var probe = probeName == g.Name ? g : new Game(probeName) { PlatformIds = g.PlatformIds, ReleaseDate = g.ReleaseDate };
                using (var prov = plugin.GetMetadataProvider(new MetadataRequestOptions(probe, true)))
                {
                    var a = new GetMetadataFieldArgs();
                    var f = prov.AvailableFields ?? new List<MetadataField>();
                    var db = api.Database;
                    if ((g.GenreIds == null || g.GenreIds.Count == 0) && f.Contains(MetadataField.Genres)) { var ids = Ids(prov.GetGenres(a), n => db.Genres.Add(n).Id); if (ids.Count > 0) { g.GenreIds = ids; filled.Add("Genre"); } }
                    if ((g.DeveloperIds == null || g.DeveloperIds.Count == 0) && f.Contains(MetadataField.Developers)) { var ids = Ids(prov.GetDevelopers(a), n => db.Companies.Add(n).Id); if (ids.Count > 0) { g.DeveloperIds = ids; filled.Add(L.T("Developer")); } }
                    if ((g.PublisherIds == null || g.PublisherIds.Count == 0) && f.Contains(MetadataField.Publishers)) { var ids = Ids(prov.GetPublishers(a), n => db.Companies.Add(n).Id); if (ids.Count > 0) { g.PublisherIds = ids; filled.Add("Publisher"); } }
                    if ((g.FeatureIds == null || g.FeatureIds.Count == 0) && f.Contains(MetadataField.Features)) { var ids = Ids(prov.GetFeatures(a), n => db.Features.Add(n).Id); if (ids.Count > 0) { g.FeatureIds = ids; filled.Add("Features"); } }
                    if ((g.TagIds == null || g.TagIds.Count == 0) && f.Contains(MetadataField.Tags)) { var ids = Ids(prov.GetTags(a), n => db.Tags.Add(n).Id); if (ids.Count > 0) { g.TagIds = ids; filled.Add("Tags"); } }
                    if ((g.SeriesIds == null || g.SeriesIds.Count == 0) && f.Contains(MetadataField.Series)) { var ids = Ids(prov.GetSeries(a), n => db.Series.Add(n).Id); if (ids.Count > 0) { g.SeriesIds = ids; filled.Add("Series"); } }
                    if (g.ReleaseDate == null && f.Contains(MetadataField.ReleaseDate)) { g.ReleaseDate = prov.GetReleaseDate(a); if (g.ReleaseDate != null) filled.Add("Year"); }
                    if (string.IsNullOrEmpty(g.Description) && f.Contains(MetadataField.Description)) { g.Description = prov.GetDescription(a); if (!string.IsNullOrEmpty(g.Description)) filled.Add(L.T("Description")); }
                    if (g.CriticScore == null && f.Contains(MetadataField.CriticScore)) g.CriticScore = prov.GetCriticScore(a);
                    if (g.CommunityScore == null && f.Contains(MetadataField.CommunityScore)) g.CommunityScore = prov.GetCommunityScore(a);
                    if (string.IsNullOrEmpty(g.CoverImage) && f.Contains(MetadataField.CoverImage)) { g.CoverImage = Store(prov.GetCoverImage(a), g.Id); if (!string.IsNullOrEmpty(g.CoverImage)) filled.Add("Cover"); }
                    if (string.IsNullOrEmpty(g.BackgroundImage) && f.Contains(MetadataField.BackgroundImage)) { g.BackgroundImage = Store(prov.GetBackgroundImage(a), g.Id); if (!string.IsNullOrEmpty(g.BackgroundImage)) filled.Add(L.T("Background")); }
                    if ((g.Links == null || g.Links.Count == 0) && f.Contains(MetadataField.Links)) { var l = prov.GetLinks(a)?.ToList(); if (l != null && l.Count > 0) g.Links = new ObservableCollection<Link>(l); }
                }
                if (filled.Count > 0) break;
                }
                api.Database.Games.Update(g);
                rep.Line($"Metadata added: {g.Name}: {(filled.Count > 0 ? string.Join(", ", filled) : "nothing found")}");
            }
            catch (Exception e) { rep.Line($"Metadata for {g.Name} failed: {e.Message}"); }
        }

        /// <summary>
        /// Suchnamen: Originalname, dann No-Intro-Schreibweisen umgebaut ("Pokemon - Gold Version" -> "Pokémon Gold Version",
        /// "Legend of Zelda, The - X" -> "The Legend of Zelda: X").
        /// </summary>
        private static IEnumerable<string> SearchNames(string name)
        {
            var list = new List<string> { name ?? "" };
            var n = System.Text.RegularExpressions.Regex.Replace(name ?? "", @"\s*[\(\[].*$", "").Trim();
            var m = System.Text.RegularExpressions.Regex.Match(n, @"^(.*), (The|A|An|Der|Die|Das)( - .*)?$");
            if (m.Success) n = m.Groups[2].Value + " " + m.Groups[1].Value + m.Groups[3].Value;
            list.Add(n);
            list.Add(n.Replace(" - ", ": "));
            list.Add(n.Replace(" - ", " "));
            if (n.IndexOf("Pokemon", StringComparison.OrdinalIgnoreCase) >= 0)
                foreach (var x in list.ToList()) list.Add(System.Text.RegularExpressions.Regex.Replace(x, "(?i)pokemon", "Pokémon"));
            return list.Where(x => x.Length > 0).Distinct().Take(6);
        }

        private static List<Guid> Ids(IEnumerable<MetadataProperty> props, Func<string, Guid> add)
        {
            var res = new List<Guid>();
            if (props == null) return res;
            foreach (var p in props)
            {
                if (p is MetadataNameProperty n && !string.IsNullOrWhiteSpace(n.Name)) res.Add(add(n.Name.Trim()));
                else if (p is MetadataIdProperty i) res.Add(i.Id);
            }
            return res.Distinct().ToList();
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
                    System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                    using (var wc = new TimedWebClient()) wc.DownloadFile(f.Path, tmp);
                }
                else return null;
                return api.Database.AddFile(tmp, gameId);
            }
            catch { return null; }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }

        /// <summary>4.0 S5c: Playnite's completion status names follow Lumen's language (German table or Playnite's English names).</summary>
        private void LocalizeCompletionStatuses()
        {
            var map = new Dictionary<string, string>
            {
                { "Not Played", "Nicht gespielt" }, { "Played", "Angespielt" }, { "Beaten", "Durchgespielt" }, { "Completed", "100 % geschafft" },
                { "Playing", "Spiele gerade" }, { "Abandoned", "Abgebrochen" }, { "On Hold", "Pausiert" }, { "Plan to Play", "Geplant" }
            };
            var german = L.German;
            foreach (var s in api.Database.CompletionStatuses.ToList())
            {
                string to = null;
                if (german) map.TryGetValue(s.Name ?? "", out to);
                else foreach (var kv in map) if (kv.Value == s.Name) { to = kv.Key; break; }
                if (to != null && to != s.Name) { s.Name = to; api.Database.CompletionStatuses.Update(s); }
            }
        }
    }
}
