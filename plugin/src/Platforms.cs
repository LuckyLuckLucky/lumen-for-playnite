using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace ConsoleHub
{
    internal enum CaseForm { Keep, Jewel, Cart, Tile }

    /// <summary>Aussehen einer Hülle bzw. eines Moduls (Maße in Welt-Einheiten, Breite ~1).</summary>
    internal class CaseStyle
    {
        public string Key;
        public CaseForm Form;
        public double W = 1.0, H = 1.40, D = 0.10;
        public Color Body = Rgb(0x22, 0x24, 0x2C);       // Kunststoff der Hülle / des Moduls
        public Color SpineText = Colors.White;
        public bool SpineTitle = true;                     // Titel hochkant auf dem Rücken
        public double Rim = 0.022;                         // sichtbarer Hüllenrand um das Cover (Anteil der Breite)
        public string Banner;                              // z. B. "PC" – Leiste oben auf dem Cover
        public Color BannerBg = Rgb(0x0C, 0x0C, 0x0F), BannerFg = Colors.White; // Farben der Leiste (wie die Original-Hülle)
        public Rect Label = new Rect(0, 0, 1, 1);          // Module: Etikett (relativ)
        public int Ridges;                                 // Module: Griffrillen
        public bool RidgesTop;
        public double Gloss = 1.0;                         // Glanz (Module matter)
        public double CoverAlignY = 0.5;                   // Cover-Zuschnitt: 0 = oben ausrichten (Titel/Logo bleiben sichtbar)

        public static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);
        public bool LightBody => Body.R * 0.299 + Body.G * 0.587 + Body.B * 0.114 > 150;

        // ---- Vorlagen ----
        public static CaseStyle Keep(string key, Color body, double w = 1.0, double h = 1.40, double d = 0.10, double rim = 0.022) =>
            new CaseStyle { Key = key, Form = CaseForm.Keep, Body = body, W = w, H = h, D = d, Rim = rim, SpineText = TextOn(body) };
        public static CaseStyle Jewel(string key, Color tray) =>
            new CaseStyle { Key = key, Form = CaseForm.Jewel, Body = tray, W = 1.12, H = 0.99, D = 0.075, Rim = 0.012, SpineText = TextOn(tray) };
        public static CaseStyle Cart(string key, Color body, double w, double h, double d, Rect label, int ridges, bool ridgesTop = false) =>
            new CaseStyle { Key = key, Form = CaseForm.Cart, Body = body, W = w, H = h, D = d, Label = label, Ridges = ridges, RidgesTop = ridgesTop,
                            SpineTitle = false, Gloss = 0.45, Rim = 0 };
        /// <summary>Konsolen-Leiste oben auf der Hülle (Maße/Farben nach den Original-Hüllen, wie bei Boxshelf).</summary>
        public CaseStyle Band(string label, Color bg, Color fg) { Banner = label; BannerBg = bg; BannerFg = fg; return this; }
        private static Color TextOn(Color c) => c.R * 0.299 + c.G * 0.587 + c.B * 0.114 > 150 ? Rgb(0x2A, 0x2C, 0x34) : Colors.White;
    }

    /// <summary>
    /// Eine Tabelle für alles Plattform-Spezifische: Kurzname (Reiter), Marke (Farbpunkt), Reihenfolge und Hüllenform.
    /// </summary>
    internal class PlatformInfo
    {
        public string Key, Short, Brand;
        public int Order;
        public CaseStyle Case;

        private static readonly List<Tuple<string[], string[], PlatformInfo>> table = new List<Tuple<string[], string[], PlatformInfo>>();
        private static readonly Dictionary<string, PlatformInfo> cache = new Dictionary<string, PlatformInfo>();
        private static readonly object sync = new object();
        public static readonly PlatformInfo Pc, Apps, Unknown;

        private static PlatformInfo Add(string[] specs, string[] names, string key, string shortName, string brand, int order, CaseStyle cs)
        {
            cs.Key = key;
            var p = new PlatformInfo { Key = key, Short = shortName, Brand = brand, Order = order, Case = cs };
            table.Add(Tuple.Create(specs, names, p));
            return p;
        }

        static PlatformInfo()
        {
            Func<byte, byte, byte, Color> c = CaseStyle.Rgb;
            // ---- Nintendo (neueste zuerst, Handhelds danach) ----
            Add(new[] { "nintendo_switch" }, new[] { "switch" }, "switch", "Switch", "Nintendo", 100, CaseStyle.Keep(null, c(0xE6, 0x00, 0x12), 1.0, 1.634, 0.096, 0.03).Band("SWITCH", c(0xD8, 0x10, 0x1F), Colors.White));
            Add(new[] { "nintendo_wiiu" }, new[] { "wii u" }, "wiiu", "Wii U", "Nintendo", 101, CaseStyle.Keep(null, c(0x1D, 0x8F, 0xD1), 1.0, 1.406, 0.104).Band("Wii U", c(0x1D, 0x8F, 0xD1), Colors.White));
            Add(new[] { "nintendo_wii" }, new[] { "wii" }, "wii", "Wii", "Nintendo", 102, CaseStyle.Keep(null, c(0xF2, 0xF3, 0xF5), 1.0, 1.406, 0.104).Band("Wii", Colors.White, c(0x8E, 0x94, 0x9E)));
            Add(new[] { "nintendo_gamecube" }, new[] { "gamecube" }, "gc", "GameCube", "Nintendo", 103, CaseStyle.Keep(null, c(0x16, 0x16, 0x1B), 1.0, 1.404, 0.105).Band("GAMECUBE", c(0x26, 0x26, 0x2E), c(0xC3, 0xC3, 0xCF)));
            Add(new[] { "nintendo_64" }, new[] { "nintendo 64", "n64" }, "n64", "N64", "Nintendo", 104,
                CaseStyle.Cart(null, c(0x8C, 0x8F, 0x95), 1.15, 0.80, 0.20, new Rect(0.14, 0.09, 0.72, 0.56), 6));
            Add(new[] { "nintendo_super_nes", "nintendo_snes" }, new[] { "snes", "super nintendo", "super nes", "super famicom" }, "snes", "SNES", "Nintendo", 105,
                CaseStyle.Cart(null, c(0xB4, 0xB5, 0xBB), 1.15, 0.82, 0.18, new Rect(0.12, 0.08, 0.76, 0.58), 4));
            Add(new[] { "nintendo_nes" }, new[] { "nintendo entertainment system", "famicom", "nintendo nes" }, "nes", "NES", "Nintendo", 106,
                CaseStyle.Cart(null, c(0x8A, 0x8B, 0x90), 1.0, 1.10, 0.16, new Rect(0.10, 0.07, 0.80, 0.50), 8));
            Add(new[] { "nintendo_3ds" }, new[] { "3ds" }, "3ds", "3DS", "Nintendo", 110, CaseStyle.Keep(null, c(0xF4, 0xF4, 0xF6), 1.06, 1.18, 0.12, 0.03).Band("NINTENDO 3DS", Colors.White, c(0xD4, 0x0F, 0x2A)));
            Add(new[] { "nintendo_ds" }, new[] { "nintendo ds" }, "ds", "DS", "Nintendo", 111, CaseStyle.Keep(null, c(0x2E, 0x2F, 0x35), 1.06, 1.18, 0.12, 0.03));
            Add(new[] { "nintendo_gameboyadvance" }, new[] { "game boy advance", "gba" }, "gba", "GBA", "Nintendo", 112,
                CaseStyle.Cart(null, c(0x3C, 0x3D, 0x45), 1.15, 0.72, 0.13, new Rect(0.15, 0.12, 0.70, 0.62), 0));
            Add(new[] { "nintendo_gameboycolor" }, new[] { "game boy color" }, "gbc", "Game Boy Color", "Nintendo", 113,
                CaseStyle.Cart(null, c(0x2B, 0x2C, 0x32), 1.0, 1.12, 0.15, new Rect(0.12, 0.30, 0.76, 0.58), 3, true));
            Add(new[] { "nintendo_gameboy" }, new[] { "game boy" }, "gb", "Game Boy", "Nintendo", 114,
                CaseStyle.Cart(null, c(0xB9, 0xB9, 0xBE), 1.0, 1.12, 0.15, new Rect(0.12, 0.30, 0.76, 0.58), 3, true));
            Add(new[] { "nintendo_virtualboy" }, new[] { "virtual boy" }, "vb", "Virtual Boy", "Nintendo", 115,
                CaseStyle.Cart(null, c(0x2A, 0x2B, 0x30), 1.0, 1.10, 0.16, new Rect(0.12, 0.10, 0.76, 0.56), 0));
            // ---- PlayStation ----
            Add(new[] { "sony_playstation5" }, new[] { "playstation 5" }, "ps5", "PS5", "PlayStation", 200, CaseStyle.Keep(null, c(0x2B, 0x62, 0xD9), 1.0, 1.27, 0.089, 0.02).Band("PS5", Colors.White, c(0x11, 0x13, 0x18)));
            Add(new[] { "sony_playstation4" }, new[] { "playstation 4" }, "ps4", "PS4", "PlayStation", 201, CaseStyle.Keep(null, c(0x1D, 0x4E, 0xD8), 1.0, 1.27, 0.089, 0.02).Band("PS4", c(0x1D, 0x4E, 0xD8), Colors.White));
            Add(new[] { "sony_playstation3" }, new[] { "playstation 3" }, "ps3", "PS3", "PlayStation", 202, CaseStyle.Keep(null, c(0x20, 0x35, 0x53), 1.0, 1.27, 0.10, 0.02).Band("PS3", c(0x0C, 0x0D, 0x10), Colors.White));
            Add(new[] { "sony_playstation2" }, new[] { "playstation 2" }, "ps2", "PS2", "PlayStation", 203, CaseStyle.Keep(null, c(0x0F, 0x1D, 0x55), 1.0, 1.406, 0.104).Band("PS2", c(0x0F, 0x1D, 0x55), c(0xDF, 0xE6, 0xFF)));
            Add(new[] { "sony_playstation" }, new[] { "playstation" }, "ps1", "PS1", "PlayStation", 204, CaseStyle.Jewel(null, c(0x14, 0x14, 0x18)));
            Add(new[] { "sony_psp" }, new[] { "psp", "playstation portable" }, "psp", "PSP", "PlayStation", 210, CaseStyle.Keep(null, c(0x10, 0x10, 0x14), 1.0, 1.698, 0.14, 0.03).Band("PSP", c(0x0A, 0x0A, 0x0D), Colors.White));
            Add(new[] { "sony_vita" }, new[] { "vita" }, "vita", "PS Vita", "PlayStation", 211, CaseStyle.Keep(null, c(0x26, 0x32, 0x4D), 0.95, 1.22, 0.08, 0.03));
            // ---- Xbox ----
            Add(new[] { "xbox_series" }, new[] { "xbox series" }, "xsx", "Xbox Series", "Xbox", 300, CaseStyle.Keep(null, c(0x10, 0x7C, 0x10), 1.0, 1.24, 0.085, 0.02));
            Add(new[] { "xbox_one" }, new[] { "xbox one" }, "xone", "Xbox One", "Xbox", 301, CaseStyle.Keep(null, c(0x10, 0x7C, 0x10), 1.0, 1.24, 0.085, 0.02));
            Add(new[] { "xbox360" }, new[] { "xbox 360" }, "x360", "Xbox 360", "Xbox", 302, CaseStyle.Keep(null, c(0x1A, 0x7F, 0x1A), 1.0, 1.406, 0.104, 0.018).Band("XBOX 360", c(0x10, 0x7C, 0x10), Colors.White));
            Add(new[] { "xbox" }, new[] { "xbox" }, "xbox", "Xbox", "Xbox", 303, CaseStyle.Keep(null, c(0x14, 0x15, 0x18)));
            // ---- Sega ----
            Add(new[] { "sega_dreamcast" }, new[] { "dreamcast" }, "dc", "Dreamcast", "Sega", 400, CaseStyle.Jewel(null, c(0x14, 0x14, 0x18)));
            Add(new[] { "sega_saturn" }, new[] { "saturn" }, "saturn", "Saturn", "Sega", 401, CaseStyle.Jewel(null, c(0x14, 0x14, 0x18)));
            Add(new[] { "sega_cd" }, new[] { "sega cd", "mega-cd", "mega cd" }, "segacd", "Mega-CD", "Sega", 402, CaseStyle.Jewel(null, c(0x14, 0x14, 0x18)));
            Add(new[] { "sega_32x" }, new[] { "32x" }, "32x", "32X", "Sega", 403,
                CaseStyle.Cart(null, c(0x1A, 0x1A, 0x1D), 1.05, 1.12, 0.17, new Rect(0.10, 0.18, 0.80, 0.62), 0));
            Add(new[] { "sega_genesis", "sega_megadrive" }, new[] { "genesis", "mega drive", "megadrive" }, "md", "Mega Drive", "Sega", 404,
                CaseStyle.Cart(null, c(0x1A, 0x1A, 0x1D), 1.05, 1.12, 0.17, new Rect(0.10, 0.18, 0.80, 0.62), 0));
            Add(new[] { "sega_mastersystem" }, new[] { "master system" }, "sms", "Master System", "Sega", 405,
                CaseStyle.Cart(null, c(0x1A, 0x1A, 0x1D), 1.1, 0.95, 0.15, new Rect(0.10, 0.10, 0.80, 0.62), 0));
            Add(new[] { "sega_gamegear" }, new[] { "game gear" }, "gg", "Game Gear", "Sega", 406,
                CaseStyle.Cart(null, c(0x1A, 0x1A, 0x1D), 1.1, 0.80, 0.13, new Rect(0.12, 0.12, 0.76, 0.62), 0));
            // ---- Recompilation (3.0, eigene Welt) ----
            Add(new[] { "recompilation" }, new[] { "recompilation" }, "recomp", "Recompilation", "Recompilation", 850,
                CaseStyle.Keep(null, c(0x10, 0x12, 0x18)).Band("RECOMP", c(0x0E, 0xB8, 0xA6), Colors.White));
            // ---- PC ----
            var pc = CaseStyle.Keep(null, c(0x14, 0x15, 0x19)); pc.Banner = "PC";
            Pc = Add(new[] { "pc_windows" }, new[] { "pc (windows)", "windows" }, "pc", "PC", "PC", 0, pc);
            Add(new[] { "pc_dos" }, new[] { "dos" }, "dos", "DOS", "Retro", 500, CaseStyle.Jewel(null, c(0x14, 0x14, 0x18)));
            Apps = new PlatformInfo { Key = "apps", Short = "Apps", Brand = "Apps", Order = 900,
                                      Case = new CaseStyle { Key = "apps", Form = CaseForm.Tile, W = 1.0, H = 1.40, D = 0.035, Rim = 0, Body = c(0x1C, 0x1E, 0x28), SpineTitle = false } };
            Unknown = new PlatformInfo { Key = "other", Short = null, Brand = "Retro", Order = 600,
                                         Case = CaseStyle.Cart("other", c(0x2A, 0x2B, 0x31), 1.1, 0.95, 0.16, new Rect(0.10, 0.10, 0.80, 0.60), 0) };
        }

        public static PlatformInfo Of(Platform p)
        {
            if (p == null) return Pc; // Spiele ohne Plattform sind fast immer PC-Importe
            var key = (p.SpecificationId ?? "") + "|" + p.Name;
            lock (sync)
            {
                if (cache.TryGetValue(key, out var hit)) return hit;
                var spec = (p.SpecificationId ?? "").ToLowerInvariant();
                var name = (p.Name ?? "").ToLowerInvariant();
                PlatformInfo found = null;
                if (name == "apps") found = Apps;
                if (found == null && spec.Length > 0) found = table.FirstOrDefault(t => t.Item1.Contains(spec))?.Item3;
                if (found == null) found = table.FirstOrDefault(t => t.Item2.Any(n => name.Contains(n)))?.Item3;
                if (found == null)
                {
                    // unbekannte Plattform: eigener Reiter mit ihrem Namen, generisches Modul
                    found = new PlatformInfo { Key = "p:" + p.Id, Short = p.Name, Brand = "Retro", Order = 600, Case = Unknown.Case };
                }
                cache[key] = found;
                return found;
            }
        }

        public static PlatformInfo Of(Game g) => Of(g?.Platforms?.FirstOrDefault());

        /// <summary>Plattform über ihren Schlüssel (z. B. "n64") – für die Modell-Ordner.</summary>
        public static PlatformInfo ByKey(string key)
        {
            if (key == Apps.Key) return Apps;
            return table.Select(t => t.Item3).FirstOrDefault(p => p.Key == key);
        }
    }
}
