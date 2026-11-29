using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace ConsoleHub
{
    /// <summary>
    /// Verwaltet die Reiter (Filter-Voreinstellungen) oben im Vollbild:
    /// Zuletzt gespielt | Alle Spiele | PC | je Konsole (nach Marke, neueste zuerst) | Apps | Favoriten
    /// Konsolen-Reiter gibt es nur für Konsolen mit installierten Spielen – neue Konsolen erscheinen automatisch.
    /// Die früheren Sammel-Reiter (Nintendo, PlayStation, Xbox, Retro) werden nur ausgeblendet, nicht gelöscht.
    /// </summary>
    internal class ConsoleTabs
    {
        public static readonly Guid RecentId = Guid.Parse("1c21afe3-9ab5-449e-82a7-8d121db1daf4");
        private static readonly Guid MostPlayedId = Guid.Parse("661eca15-4068-4016-ad4e-8b549a521c3b");
        private static readonly Guid FavoritesId = Guid.Parse("6e15fa04-d9b2-4e23-bdf0-2e5c330e25d9");
        private static readonly Guid AllId = Guid.Parse("ffb8ab2f-ce7e-4e06-b2b4-7e9dec4df982");
        private static readonly string[] OldGroups = { "Nintendo", "PlayStation", "Xbox", "Retro" };

        private readonly IPlayniteAPI api;
        private readonly Reporter rep;

        /// <summary>Auswahl im Dropdown "Konsole" (2.0): Alle, PC, je Konsole, Apps – nur mit installierten Spielen.</summary>
        public class Choice { public Guid Id; public string Name; public FilterPresetSettings Settings; public int Count; public string Short; }
        public static List<Choice> Choices = new List<Choice>();
        public static event Action ChoicesChanged;

        public ConsoleTabs(IPlayniteAPI api, Reporter rep) { this.api = api; this.rep = rep; }

        private static Guid TabId(string key)
        {
            using (var md5 = MD5.Create()) return new Guid(md5.ComputeHash(Encoding.UTF8.GetBytes("consolehub-tab:" + key)));
        }

        private static bool Ignored(Platform p)
        {
            var spec = p.SpecificationId ?? "";
            return spec == "pc_linux" || spec == "macintosh" || (spec.StartsWith("pc_") && spec != "pc_windows" && spec != "pc_dos");
        }

        public void Sync()
        {
            try
            {
                var db = api.Database;
                var installed = db.Games.Where(g => g.IsInstalled && !g.Hidden).ToList();
                int CountFor(ICollection<Guid> ids) => installed.Count(g => g.PlatformIds != null && g.PlatformIds.Any(ids.Contains));
                // Konsolen-Reiter: nur Spiele aus Playnites eigener Bibliothek (Emulation). PC-Spiele von Steam & Co. führen in ihren
                // Metadaten oft zusätzlich Konsolen (z. B. "Switch 2, PS5") – die sollen keine Konsolen-Reiter erzeugen. Gezählt wird nur,
                // was über einen Emulator startet.
                int CountConsole(ICollection<Guid> ids) => installed.Count(g => g.PluginId == Guid.Empty && g.PlatformIds != null && g.PlatformIds.Any(ids.Contains) &&
                                                                               g.GameActions != null && g.GameActions.Any(x => x.Type == GameActionType.Emulator));

                var byInfo = db.Platforms.Where(p => !Ignored(p))
                                         .Select(p => new { p, info = PlatformInfo.Of(p) })
                                         .GroupBy(x => x.info.Key)
                                         .Select(g => new { info = g.First().info, ids = g.Select(x => x.p.Id).ToList() })
                                         .ToList();
                var pcIds = byInfo.Where(x => x.info == PlatformInfo.Pc).SelectMany(x => x.ids).ToList();
                var pcNoPlatform = installed.Any(g => g.PlatformIds == null || g.PlatformIds.Count == 0);
                var order = new List<Guid> { RecentId, AllId };
                var choices = new List<Choice>();

                using (db.BufferedUpdate())
                {
                    Upsert(RecentId, "Zuletzt gespielt", true, new FilterPresetSettings { IsInstalled = true }, SortOrder.LastActivity, SortOrderDirection.Descending);
                    Upsert(AllId, "Alle Spiele", true, new FilterPresetSettings { IsInstalled = true }, SortOrder.Name, SortOrderDirection.Ascending);
                    choices.Add(new Choice { Id = AllId, Name = "Alle Spiele", Short = L.T("All"), Settings = new FilterPresetSettings { IsInstalled = true }, Count = installed.Count });

                    var pcVisible = CountFor(pcIds) > 0 || pcNoPlatform;
                    var pc = UpsertByName("PC", pcVisible, Platforms(pcIds), SortOrder.Name, SortOrderDirection.Ascending);
                    order.Add(pc);
                    if (pcVisible) choices.Add(new Choice { Id = pc, Name = "PC", Short = "PC", Settings = Platforms(pcIds), Count = CountFor(pcIds) });

                    // Konsolen einzeln, nach Marke und Generation
                    foreach (var c in byInfo.Where(x => x.info != PlatformInfo.Pc && x.info != PlatformInfo.Apps && x.info.Short != null)
                                            .OrderBy(x => x.info.Order).ThenBy(x => x.info.Short))
                    {
                        var id = TabId(c.info.Key);
                        var visible = CountConsole(c.ids) > 0;
                        if (!visible && db.FilterPresets[id] == null) continue; // nie benutzte Konsolen gar nicht erst anlegen
                        var cs = Platforms(c.ids);
                        cs.Library = new IdItemFilterItemProperties(new List<Guid> { Guid.Empty });
                        Upsert(id, c.info.Short, visible, cs, SortOrder.Name, SortOrderDirection.Ascending);
                        order.Add(id);
                        if (visible) choices.Add(new Choice { Id = id, Name = c.info.Short, Short = c.info.Short, Settings = cs, Count = CountConsole(c.ids) });
                    }

                    // frühere Sammel-Reiter ausblenden (bleiben erhalten -> umkehrbar)
                    foreach (var name in OldGroups)
                    {
                        var old = db.FilterPresets.FirstOrDefault(x => x.Name == name);
                        if (old != null && old.ShowInFullscreeQuickSelection)
                        {
                            old.ShowInFullscreeQuickSelection = false;
                            db.FilterPresets.Update(old);
                            rep.Line($"Tab '{name}' hidden (replaced by individual consoles)");
                        }
                    }

                    var appsPlat = db.Platforms.FirstOrDefault(p => p.Name == "Apps");
                    if (appsPlat != null)
                    {
                        var aps = new FilterPresetSettings { Platform = new IdItemFilterItemProperties(new List<Guid> { appsPlat.Id }) };
                        var appsId = UpsertByName("Apps", true, aps, SortOrder.Name, SortOrderDirection.Ascending);
                        order.Add(appsId);
                        choices.Add(new Choice { Id = appsId, Name = "Apps", Short = "Apps", Settings = aps, Count = db.Games.Count(g => g.PlatformIds != null && g.PlatformIds.Contains(appsPlat.Id)) });
                    }
                    var favs = installed.Any(g => g.Favorite);
                    Upsert(FavoritesId, "Favoriten", favs, new FilterPresetSettings { Favorite = true }, SortOrder.Name, SortOrderDirection.Ascending);
                    order.Add(FavoritesId);
                    Upsert(MostPlayedId, "Meistgespielt", false, new FilterPresetSettings { IsInstalled = true }, SortOrder.Playtime, SortOrderDirection.Descending);
                    order.Add(MostPlayedId);
                }
                // alle übrigen Voreinstellungen ebenfalls aus der Schnellauswahl (LB/RB gehören jetzt den Dropdowns)
                foreach (var other in db.FilterPresets.Where(x => x.ShowInFullscreeQuickSelection).ToList())
                { other.ShowInFullscreeQuickSelection = false; db.FilterPresets.Update(other); }
                SetOrder(order);
                Choices = choices;
                try { ChoicesChanged?.Invoke(); } catch { }
                MusicPlayer.EnsureFolders(choices.Select(c => c.Name).Concat(new[] { "Hauptmenü", "Recompilation" }).ToList());
            }
            catch (Exception e) { rep.Line("ERROR in tabs: " + e.Message); }
        }

        private static FilterPresetSettings Platforms(List<Guid> ids) =>
            new FilterPresetSettings { IsInstalled = true, Platform = new IdItemFilterItemProperties(ids.Count > 0 ? ids : new List<Guid> { Guid.NewGuid() }) };

        /// <summary>Reihenfolge der Reiter in Playnites (interner) Einstellung setzen; übrige Voreinstellungen bleiben dahinter.</summary>
        private void SetOrder(List<Guid> wanted)
        {
            try
            {
                var appType = Type.GetType("Playnite.PlayniteApplication, Playnite", true);
                var app = appType.GetProperty("Current", BindingFlags.Public | BindingFlags.Static).GetValue(null);
                var model = appType.GetProperty("MainModelBase").GetValue(app);
                var db = model.GetType().GetProperty("Database").GetValue(model);
                var get = db.GetType().GetMethod("GetFilterPresetsSettings");
                var set = db.GetType().GetMethod("SetFilterPresetsSettings");
                var settings = get.Invoke(db, null);
                var prop = settings.GetType().GetProperty("SortingOrder");
                var current = (prop.GetValue(settings) as List<Guid>) ?? new List<Guid>();
                var rest = current.Where(id => !wanted.Contains(id)).ToList();
                var next = wanted.Concat(rest).ToList();
                if (next.SequenceEqual(current)) return;
                prop.SetValue(settings, next);
                set.Invoke(db, new[] { settings });
                rep.Line("Reiter-Reihenfolge aktualisiert");
            }
            catch (Exception e) { rep.Line("Tab order not set: " + e.Message); }
        }

        private Guid Upsert(Guid id, string name, bool quick, FilterPresetSettings s, SortOrder sort, SortOrderDirection dir)
        {
            var db = api.Database;
            var p = db.FilterPresets[id];
            var isNew = p == null;
            if (isNew) p = new FilterPreset { Id = id };
            Apply(p, name, quick, s, sort, dir, isNew);
            return id;
        }

        private Guid UpsertByName(string name, bool quick, FilterPresetSettings s, SortOrder sort, SortOrderDirection dir)
        {
            var p = api.Database.FilterPresets.FirstOrDefault(x => x.Name == name);
            var isNew = p == null;
            if (isNew) p = new FilterPreset { Id = Guid.NewGuid() };
            Apply(p, name, quick, s, sort, dir, isNew);
            return p.Id;
        }

        private void Apply(FilterPreset p, string name, bool quick, FilterPresetSettings s, SortOrder sort, SortOrderDirection dir, bool isNew)
        {
            var db = api.Database;
            quick = false; // 2.0: Auswahl über die Dropdowns "Konsole"/"Liste" statt Reiter
            var changed = isNew || p.Name != name || p.ShowInFullscreeQuickSelection != quick || p.SortingOrder != sort ||
                          p.SortingOrderDirection != dir || !SameSettings(p.Settings, s);
            if (!changed) return;
            p.Name = name; p.ShowInFullscreeQuickSelection = quick; p.Settings = s; p.SortingOrder = sort; p.SortingOrderDirection = dir;
            p.GroupingOrder = GroupableField.None;
            if (isNew) db.FilterPresets.Add(p); else db.FilterPresets.Update(p);
            rep.Line($"Tab '{name}' {(isNew ? "created" : "updated")} (visible={quick})");
        }

        private static bool SameSettings(FilterPresetSettings a, FilterPresetSettings b)
        {
            if (a == null || b == null) return false;
            var pa = a.Platform?.Ids ?? new List<Guid>(); var pb = b.Platform?.Ids ?? new List<Guid>();
            var la = a.Library?.Ids ?? new List<Guid>(); var lb = b.Library?.Ids ?? new List<Guid>();
            return a.IsInstalled == b.IsInstalled && a.Favorite == b.Favorite && pa.Count == pb.Count && !pa.Except(pb).Any() &&
                   la.Count == lb.Count && !la.Except(lb).Any();
        }
    }
}
