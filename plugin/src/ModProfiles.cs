using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    /// <summary>
    /// E4 – Mod-Profile: den aktuellen Mod-Stand eines Spiels als Profil speichern ("Vanilla", "Voll gemoddet" …) und per Ⓐ wechseln.
    /// Minecraft: Modpacks aus CurseForge und der Modrinth-App werden erkannt; Mods je Modpack an/aus (.jar ↔ .jar.disabled),
    /// Ladereihenfolge-/Konflikt-Hinweise (doppelte Mods, falscher Loader).
    /// </summary>
    internal static class ModProfiles
    {
        internal static IPlayniteAPI Api;
        private static Dictionary<string, Dictionary<string, List<string>>> data;   // Spiel -> Profil -> aktive Mods (Kind|Name)
        private static Dictionary<string, Dictionary<string, List<string>>> Data => data ?? (data = Store.Load<Dictionary<string, Dictionary<string, List<string>>>>("mod-profile.json"));

        public static bool IsMinecraft(Game g) => (g.Name ?? "").IndexOf("Minecraft", StringComparison.OrdinalIgnoreCase) >= 0;
        private static string Key(ModScanner.Mod m) => m.Kind + "|" + m.Name;

        public static void Open(Game g, string installDir)
        {
            if (IsMinecraft(g)) { Modpacks(g); return; }
            var mods = ModScanner.Scan(installDir);
            var gid = g.Id.ToString();
            if (!Data.ContainsKey(gid)) Data[gid] = new Dictionary<string, List<string>>();
            var profiles = Data[gid];
            var items = new List<OverlayItem>();
            items.Add(OverlayItem.H(L.T("Profiles")));
            foreach (var p in profiles.ToList())
            {
                var name = p.Key; var on = new HashSet<string>(p.Value);
                var same = mods.All(m => m.Enabled == on.Contains(Key(m)));
                items.Add(new OverlayItem
                {
                    Icon = "", Text = name, Checked = same, Value = $"{p.Value.Count} Mods",
                    Invoke = () =>
                    {
                        int changed = 0;
                        foreach (var m in ModScanner.Scan(installDir)) if (m.Enabled != on.Contains(Key(m))) { ModScanner.Toggle(m); changed++; }
                        HubOverlay.Close(); Toast.Info(L.T("Mod profile active"), L.T($"{g.Name}: {name} ({changed} changes)"), "");
                    }
                });
            }
            items.Add(new OverlayItem { Icon = "", Text = L.T("Save current state as a new profile"), Sub = L.T($"{mods.Count(m => m.Enabled)} of {mods.Count} mods active"),
                Invoke = () => { var n = Next(profiles); profiles[n] = mods.Where(m => m.Enabled).Select(Key).ToList(); Store.Save("mod-profile.json", Data); HubOverlay.Close(); Open(g, installDir); } });
            if (!profiles.ContainsKey("Vanilla"))
                items.Add(new OverlayItem { Icon = "", Text = L.T("Create “Vanilla” profile (all mods off)"), Invoke = () => { profiles["Vanilla"] = new List<string>(); Store.Save("mod-profile.json", Data); HubOverlay.Close(); Open(g, installDir); } });
            foreach (var p in profiles.Keys.ToList())
            {
                var pn = p;
                items.Add(new OverlayItem { Icon = "", Text = L.T($"Delete profile “{p}”"), Confirm = true, Invoke = () => { profiles.Remove(pn); Store.Save("mod-profile.json", Data); HubOverlay.Close(); Open(g, installDir); } });
            }
            if (mods.Count > 0)
            {
                items.Add(OverlayItem.H($"Mods ({mods.Count})"));
                foreach (var m in mods)
                {
                    var mm = m; OverlayItem it = null;
                    it = new OverlayItem { Icon = "", Text = m.Name, Value = m.Enabled ? L.T("on") : L.T("off"), Sub = m.Kind, Invoke = () => { ModScanner.Toggle(mm); HubOverlay.Update(it, mm.Enabled ? L.T("on") : L.T("off")); } };
                    items.Add(it);
                }
            }
            HubOverlay.Show(L.T("Mod profiles"), items, OverlayLayout.Side, g.Name);
        }

        private static string Next(Dictionary<string, List<string>> p) { var n = 1; while (p.ContainsKey(L.T("Profile ") + n)) n++; return p.Count == 0 ? L.T("Fully modded") : L.T("Profile ") + n; }

        // ---------------- Minecraft ----------------
        public class Pack { public string Name, Dir, Source, Loader, Version, Launcher; }

        public static List<Pack> FindPacks()
        {
            var r = new List<Pack>();
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var cf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"curseforge\minecraft\Instances");
            if (Directory.Exists(cf))
                foreach (var d in Directory.GetDirectories(cf))
                {
                    var p = new Pack { Name = Path.GetFileName(d), Dir = d, Source = "CurseForge", Launcher = Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\Programs\CurseForge Windows\CurseForge.exe") };
                    try
                    {
                        var f = Path.Combine(d, "minecraftinstance.json");
                        if (File.Exists(f) && js.DeserializeObject(File.ReadAllText(f)) is Dictionary<string, object> o)
                        {
                            p.Version = o.TryGetValue("gameVersion", out var v) ? v as string : null;
                            var bml = o.TryGetValue("baseModLoader", out var b) ? b as Dictionary<string, object> : null;
                            p.Loader = bml != null && bml.TryGetValue("name", out var n) ? n as string : null;
                        }
                    }
                    catch { }
                    r.Add(p);
                }
            var mr = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"ModrinthApp\profiles");
            if (Directory.Exists(mr))
                foreach (var d in Directory.GetDirectories(mr))
                    r.Add(new Pack { Name = Path.GetFileName(d), Dir = d, Source = "Modrinth", Launcher = Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\Programs\ModrinthApp\Modrinth App.exe") });
            return r;
        }

        public static void Modpacks(Game g)
        {
            var packs = FindPacks();
            var items = new List<OverlayItem>();
            if (packs.Count == 0) items.Add(new OverlayItem { Icon = "", Text = L.T("No modpacks found"), Sub = L.T("Searched in CurseForge (curseforge\\minecraft\\Instances) and the Modrinth app.") });
            foreach (var src in packs.GroupBy(p => p.Source))
            {
                items.Add(OverlayItem.H(src.Key));
                foreach (var p in src)
                {
                    var pp = p;
                    var mods = Jars(p.Dir);
                    items.Add(new OverlayItem { Icon = "", Text = p.Name, Value = $"{mods.Count(m => m.Item2)}/{mods.Count} Mods", Sub = string.Join(" · ", new[] { p.Loader, p.Version }.Where(x => !string.IsNullOrEmpty(x))), Invoke = () => Pack1(g, pp) });
                }
            }
            HubOverlay.Show(L.T("Minecraft modpacks"), items, OverlayLayout.Side, L.T("Ⓐ opens a modpack – there you toggle mods on/off and launch via the launcher"));
        }

        private static List<Tuple<string, bool>> Jars(string dir)
        {
            var m = Path.Combine(dir, "mods");
            if (!Directory.Exists(m)) return new List<Tuple<string, bool>>();
            return Directory.GetFiles(m).Where(f => f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
                            .Select(f => Tuple.Create(f, f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))).OrderBy(t => Path.GetFileName(t.Item1)).ToList();
        }

        private static string Pretty(string file) => Regex.Replace(Path.GetFileName(file), @"\.jar(\.disabled)?$", "", RegexOptions.IgnoreCase);

        private static void Pack1(Game g, Pack p)
        {
            var items = new List<OverlayItem>();
            if (File.Exists(p.Launcher)) items.Add(new OverlayItem { Icon = "", Text = L.T($"Open {p.Source} (start modpack)"), Invoke = () => { HubOverlay.Close(); try { Process.Start(p.Launcher); } catch { } } });
            items.Add(new OverlayItem { Icon = "", Text = L.T("Open folder"), Invoke = () => { HubOverlay.Close(); Process.Start("explorer.exe", "\"" + p.Dir + "\""); } });
            var jars = Jars(p.Dir);
            // Hinweise: doppelte Mods (gleicher Name, verschiedene Versionen)
            var dupes = jars.Where(j => j.Item2).GroupBy(j => Regex.Replace(Pretty(j.Item1).ToLowerInvariant(), @"[-_+ ]?(mc)?\d[\d.\-+a-z]*$", "")).Where(x => x.Count() > 1).ToList();
            if (dupes.Count > 0)
            {
                items.Add(OverlayItem.H(L.T("Possible conflicts")));
                foreach (var d in dupes) items.Add(new OverlayItem { Icon = "", Text = d.Key + L.T(" is active multiple times"), Sub = string.Join(", ", d.Select(x => Pretty(x.Item1))), ValueBrush = HubOverlay.WarnBrush });
            }
            items.Add(OverlayItem.H(L.T($"Mods ({jars.Count(j => j.Item2)} of {jars.Count} active) – Ⓐ on/off")));
            foreach (var j in jars)
            {
                var path = j.Item1; OverlayItem it = null;
                it = new OverlayItem
                {
                    Icon = "", Text = Pretty(path), Value = j.Item2 ? L.T("on") : L.T("off"),
                    Invoke = () =>
                    {
                        try
                        {
                            var on = path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);
                            var target = on ? path + ".disabled" : path.Substring(0, path.Length - ".disabled".Length);
                            File.Move(path, target); path = target;
                            HubOverlay.Update(it, on ? L.T("off") : L.T("on"));
                        }
                        catch (Exception e) { Toast.Info(L.T("Not possible"), e.Message, ""); }
                    }
                };
                items.Add(it);
            }
            HubOverlay.Show(p.Name, items, OverlayLayout.Side, $"{p.Source} · {p.Loader} {p.Version}".Trim(), L.T("Ⓐ Select   Ⓑ Back"), () => { });
        }
    }
}
