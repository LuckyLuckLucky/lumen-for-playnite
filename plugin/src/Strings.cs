using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    /// <summary>
    /// 4.0 S5c / N8: UI language. Source text is English; <see cref="T"/> returns it unchanged for English. Every other
    /// language is a table strings.&lt;code&gt;.json next to the dll: exact strings, patterns for interpolated text
    /// ("{0} games" → "{0} Spiele"), optional "theme" (Constants.xaml Str.* keys) and "data" (stored German names → display).
    /// Adding a language = adding one json file + one line in <see cref="Languages"/>.
    /// </summary>
    internal static class L
    {
        internal static string Dir;
        private static Dictionary<string, string> exact;
        private static List<KeyValuePair<Regex, string>> patterns;
        private static readonly Dictionary<string, string> cache = new Dictionary<string, string>();
        private static readonly object gate = new object();
        private static string loaded;
        private static Dictionary<string, string> theme, data;

        /// <summary>N8: supported languages (code, name in that language, culture for dates).</summary>
        internal static readonly string[][] Languages =
        {
            new[] { "en", "English", "en-GB" }, new[] { "de", "Deutsch", "de-DE" }, new[] { "es", "Español", "es-ES" },
            new[] { "fr", "Français", "fr-FR" }, new[] { "pt-BR", "Português (Brasil)", "pt-BR" }, new[] { "it", "Italiano", "it-IT" },
            new[] { "pl", "Polski", "pl-PL" }, new[] { "ru", "Русский", "ru-RU" }, new[] { "tr", "Türkçe", "tr-TR" },
            new[] { "zh-Hans", "简体中文", "zh-CN" }, new[] { "ja", "日本語", "ja-JP" }, new[] { "ko", "한국어", "ko-KR" },
        };

        /// <summary>Selected language code (unknown codes fall back to English).</summary>
        internal static string Lang
        {
            get { var l = HubSettings.Current.Language ?? "en"; foreach (var x in Languages) if (string.Equals(x[0], l, StringComparison.OrdinalIgnoreCase)) return x[0]; return "en"; }
        }

        /// <summary>Name of a language in that language.</summary>
        internal static string LanguageName(string code) { foreach (var x in Languages) if (x[0] == code) return x[1]; return code; }

        /// <summary>True when the German table is active (read once per call site; changes apply to screens built afterwards).</summary>
        internal static bool German => Lang == "de";
        /// <summary>True when a translation table is active (any language but English).</summary>
        internal static bool Translated => Lang != "en";

        /// <summary>Culture for dates in the UI language.</summary>
        internal static System.Globalization.CultureInfo Culture
        {
            get
            {
                var l = Lang; var c = "en-GB"; foreach (var x in Languages) if (x[0] == l) c = x[2];
                try { return System.Globalization.CultureInfo.GetCultureInfo(c); } catch { return System.Globalization.CultureInfo.InvariantCulture; }
            }
        }

        /// <summary>Translate a UI string (English source) into the selected language.</summary>
        internal static string T(string s)
        {
            if (string.IsNullOrEmpty(s) || !Translated) return s;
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
        internal static string D(string name)
        {
            if (name == null || German) return name;
            if (Translated) { lock (gate) { Load(); if (data != null && data.TryGetValue(name, out var t)) return t; } }
            return DataEn.TryGetValue(name, out var en) ? en : name;
        }

        /// <summary>Called when the language setting changes.</summary>
        internal static void Reset() { lock (gate) { cache.Clear(); exact = null; loaded = null; } ApplyTheme(); Worlds.Invalidate(); }   // N8: cached main menu/stages rebuild in the new language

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
                Dictionary<string, string> t = null;
                if (Translated && !German) lock (gate) { Load(); t = theme; }
                for (int i = 0; i < ThemeDe.GetLength(0); i++)
                {
                    var k = ThemeDe[i, 0];
                    if (German) res[k] = ThemeDe[i, 1];
                    else if (t != null && t.TryGetValue(k, out var v)) res[k] = v;
                    else if (res.Contains(k)) res.Remove(k);
                }
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Language: theme texts"); }
        }

        private class Table
        {
            public Dictionary<string, string> exact { get; set; } public List<List<string>> patterns { get; set; }
            public Dictionary<string, string> theme { get; set; } public Dictionary<string, string> data { get; set; }
        }

        private static void Load()
        {
            var lang = Lang;
            if (exact != null && loaded == lang) return;
            loaded = lang; cache.Clear();
            exact = new Dictionary<string, string>();
            patterns = new List<KeyValuePair<Regex, string>>();
            theme = null; data = null;
            var name = "strings." + lang + ".json";
            try
            {
                var file = Path.Combine(Dir ?? "", name);
                if (!File.Exists(file)) { ConsoleHubPlugin.Log.Warn("Language: " + name + " missing - falls back to English"); return; }
                var t = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Table>(File.ReadAllText(file));
                if (t?.exact != null) exact = t.exact;
                theme = t?.theme; data = t?.data;
                if (t?.patterns != null)
                    foreach (var p in t.patterns)
                        if (p != null && p.Count == 2) patterns.Add(new KeyValuePair<Regex, string>(new Regex(p[0], RegexOptions.CultureInvariant | RegexOptions.Singleline), p[1]));
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Language: " + name); }
        }
    }
}
