using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    /// <summary>
    /// 4.0 S5c: UI language. Source text is English; <see cref="T"/> returns it unchanged unless the German table is
    /// selected (Settings → Language). The German table (strings.de.json next to the dll) is generated from the
    /// translation map: exact strings, plus patterns for interpolated text ("{0} games" → "{0} Spiele").
    /// </summary>
    internal static class L
    {
        internal static string Dir;
        private static Dictionary<string, string> exact;
        private static List<KeyValuePair<Regex, string>> patterns;
        private static readonly Dictionary<string, string> cache = new Dictionary<string, string>();
        private static readonly object gate = new object();

        /// <summary>True when the German table is active (read once per call site; changes apply to screens built afterwards).</summary>
        internal static bool German => string.Equals(HubSettings.Current.Language, "de", StringComparison.OrdinalIgnoreCase);

        /// <summary>Translate a UI string (English source) into the selected language.</summary>
        internal static string T(string s)
        {
            if (string.IsNullOrEmpty(s) || !German) return s;
            lock (gate)
            {
                Load();
                if (exact.TryGetValue(s, out var d)) return d;
                if (cache.TryGetValue(s, out d)) return d;
                d = s;
                foreach (var p in patterns)
                {
                    var m = p.Key.Match(s);
                    if (!m.Success) continue;
                    var args = new object[m.Groups.Count - 1];
                    for (int i = 1; i < m.Groups.Count; i++) args[i - 1] = exact.TryGetValue(m.Groups[i].Value, out var g) ? g : m.Groups[i].Value;
                    try { d = string.Format(p.Value, args); } catch (FormatException) { d = s; }
                    break;
                }
                if (cache.Count > 2000) cache.Clear();
                cache[s] = d;
                return d;
            }
        }

        // Names that are stored data (Playnite tags, filter presets, list names) and stay German in the database;
        // D() shows them in English when English is selected.
        private static readonly Dictionary<string, string> DataEn = new Dictionary<string, string>
        {
            { "Zuletzt gespielt", "Recently played" }, { "Alle Spiele", "All games" }, { "Favoriten", "Favorites" },
            { "Meistgespielt", "Most played" }, { "Update verfügbar", "Update available" }, { "Lange nicht gespielt", "Not played in a while" },
            { "Ich", "Me" }, { "Gast", "Guest" },
        };

        /// <summary>Display text for a stored (German) data name.</summary>
        internal static string D(string name) => !German && name != null && DataEn.TryGetValue(name, out var en) ? en : name;

        /// <summary>Called when the language setting changes.</summary>
        internal static void Reset() { lock (gate) cache.Clear(); ApplyTheme(); }

        // Lumen's own theme texts (Constants.xaml "Str.*", English there); German overrides them at application level
        private static readonly string[,] ThemeDe =
        {
            { "Str.Select", "Auswählen" }, { "Str.BackToShelf", "Zurück zum Regal" }, { "Str.Favorite", "♥ Favorit" },
            { "Str.Started", "Gestartet" }, { "Str.Rating", "Bewertung" }, { "Str.Back", "Zurück" },
            { "Str.InstalledDot", "● Installiert" }, { "Str.NotInstalledDot", "● Nicht installiert" }, { "Str.InstalledCheck", "✓ Installiert" }, { "Str.NotInstalled", "Nicht installiert" }, { "Str.Installed", "Installiert" },
        };

        internal static void ApplyTheme()
        {
            try
            {
                var res = System.Windows.Application.Current?.Resources;
                if (res == null) return;
                for (int i = 0; i < ThemeDe.GetLength(0); i++)
                {
                    if (German) res[ThemeDe[i, 0]] = ThemeDe[i, 1];
                    else if (res.Contains(ThemeDe[i, 0])) res.Remove(ThemeDe[i, 0]);
                }
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Language: theme texts"); }
        }

        private class Table { public Dictionary<string, string> exact { get; set; } public List<List<string>> patterns { get; set; } }

        private static void Load()
        {
            if (exact != null) return;
            exact = new Dictionary<string, string>();
            patterns = new List<KeyValuePair<Regex, string>>();
            try
            {
                var file = Path.Combine(Dir ?? "", "strings.de.json");
                if (!File.Exists(file)) { ConsoleHubPlugin.Log.Warn("Language: strings.de.json missing - German falls back to English"); return; }
                var t = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Table>(File.ReadAllText(file));
                if (t?.exact != null) exact = t.exact;
                if (t?.patterns != null)
                    foreach (var p in t.patterns)
                        if (p != null && p.Count == 2) patterns.Add(new KeyValuePair<Regex, string>(new Regex(p[0], RegexOptions.CultureInvariant | RegexOptions.Singleline), p[1]));
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Language: strings.de.json"); }
        }
    }
}
