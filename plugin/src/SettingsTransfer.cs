using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    /// <summary>
    /// 1.5-8: Lumen's settings as one JSON file (Settings → More → Export / Import settings), e.g. for a second PC or a reinstall.
    /// Holds only hub-einstellungen.json (look, input, profiles, favourites, folders …) - never Konten.json (secrets) or game data.
    /// Files go to the Configuration folder as Lumen-settings-&lt;date&gt;.json. Import asks first, backs up the current file,
    /// skips folder settings whose folder does not exist on this PC and leaves the dev switches off.
    /// </summary>
    internal static class SettingsTransfer
    {
        private const string Prefix = "Lumen-settings-";
        private static readonly string[] Skip = { "Debug", "DebugUntil", "FpsOverlay", "SetupDone", "SeenVersion" };
        private static string Folder => LumenPaths.Config;

        internal static List<string> Exports() { try { return Directory.Exists(Folder) ? Directory.GetFiles(Folder, Prefix + "*.json").OrderByDescending(f => f).ToList() : new List<string>(); } catch { return new List<string>(); } }

        internal static string Export(Reporter rep)
        {
            var js = new JavaScriptSerializer();
            var all = js.Deserialize<Dictionary<string, object>>(js.Serialize(HubSettings.Current));
            foreach (var k in Skip) all.Remove(k);
            var doc = new Dictionary<string, object> { { "lumenSettings", 1 }, { "version", HubPanels.Version }, { "exported", DateTime.Now.ToString("yyyy-MM-dd HH:mm") }, { "settings", all } };
            Directory.CreateDirectory(Folder);
            var f = Path.Combine(Folder, Prefix + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".json");
            Store.WriteAtomic(f, js.Serialize(doc));
            rep?.Line($"Settings exported: {f} ({all.Count} values)");
            return f;
        }

        /// <summary>Applies an exported file. Returns the number of folder settings skipped (folder missing here), or -1 when the file is not a Lumen export.</summary>
        internal static int Import(string file, Reporter rep)
        {
            var js = new JavaScriptSerializer();
            var doc = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(file));
            if (doc == null || !doc.ContainsKey("lumenSettings") || !(doc.TryGetValue("settings", out var so) && so is Dictionary<string, object> set)) return -1;
            foreach (var k in Skip) set.Remove(k);
            int skipped = 0;
            bool Missing(object v) => v is string p && p.Length > 0 && !Directory.Exists(LumenPaths.Expand(p));
            foreach (var k in new[] { "LumenFolder", "BackupPath" }) if (set.TryGetValue(k, out var v) && Missing(v)) { set.Remove(k); skipped++; }
            if (set.TryGetValue("Folders", out var fo) && fo is Dictionary<string, object> folders)
                foreach (var k in folders.Keys.ToList()) if (Missing(folders[k])) { folders.Remove(k); skipped++; }

            var cur = HubSettings.Current;
            var bak = Path.Combine(HubSettings.Dir, "hub-einstellungen.json.before-import-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            try { File.Copy(Path.Combine(HubSettings.Dir, "hub-einstellungen.json"), bak, true); } catch { }
            // merge onto the current values: properties missing in the file keep what this PC has
            var merged = js.Deserialize<Dictionary<string, object>>(js.Serialize(cur));
            foreach (var kv in set) if (merged.ContainsKey(kv.Key)) merged[kv.Key] = kv.Value;
            var next = js.ConvertToType<HubSettings>(merged);
            foreach (var p in typeof(HubSettings).GetProperties().Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0))
                p.SetValue(cur, p.GetValue(next));
            HubSettings.Save();
            L.Reset();
            rep?.Line($"Settings imported from {Path.GetFileName(file)} ({set.Count} values, {skipped} folder settings skipped; backup {Path.GetFileName(bak)})");
            return skipped;
        }

        // ---------------- UI (Settings → More) ----------------
        internal static void ExportRow(Action back)
        {
            string f = null;
            try { f = Export(HubPanels.Rep); } catch (Exception e) { HubPanels.Rep?.Line("Settings export failed: " + e.Message); }
            Toast.Info(f != null ? L.T("Settings exported") : L.T("Export failed"), f ?? L.T("Details are in the log"), "");
            back?.Invoke();
        }

        internal static void ImportPage(Action back)
        {
            var files = Exports();
            var items = new List<OverlayItem>();
            if (files.Count == 0)
                items.Add(new OverlayItem { Icon = "", Text = L.T("No exported settings found"), Sub = L.T("Put a Lumen-settings-….json into ") + Folder, Invoke = () => HubSound.Play("edge", 0.4) });
            foreach (var f in files)
            {
                var file = f;
                items.Add(new OverlayItem
                {
                    Icon = "", Text = Path.GetFileNameWithoutExtension(file).Substring(Prefix.Length), Value = File.GetLastWriteTime(file).ToString("g", L.Culture), Confirm = true,
                    Sub = L.T("Replaces your Lumen settings; the current file is backed up first. Accounts and game data are not touched."),
                    Invoke = () =>
                    {
                        int n;
                        try { n = Import(file, HubPanels.Rep); } catch (Exception e) { n = -1; HubPanels.Rep?.Line("Settings import failed: " + e.Message); }
                        if (n < 0) Toast.Info(L.T("Import failed"), L.T("This is not a Lumen settings file"), "");
                        else Toast.Info(L.T("Settings imported"), (n > 0 ? L.T($"{n} folders do not exist on this PC and were kept as they are. ") : "") + L.T("Restart Playnite to apply everything."), "");
                        HubOverlay.Close();
                        back?.Invoke();
                    },
                });
            }
            HubOverlay.Show(L.T("Import settings"), items, OverlayLayout.Full, L.T("Exported settings in ") + Folder, files.Count > 0 ? L.T("Ⓐ Select   Ⓑ Back") : L.T("Ⓑ Back"),
                            () => { if (HubOverlay.LastCloseByBack) back?.Invoke(); });
        }
    }
}
