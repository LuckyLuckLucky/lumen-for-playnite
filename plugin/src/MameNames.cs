using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ConsoleHub
{
    /// <summary>
    /// R4: MAME short name ("sengekis") -> real title ("Sengeki Striker"), read from RetroArch's libretro database
    /// (database\rdb\MAME.rdb, a sequence of MessagePack maps with "rom_name" and "name"). Read-only, loaded once.
    /// </summary>
    internal static class MameNames
    {
        private static Dictionary<string, string> map;
        private static readonly object gate = new object();
        private static readonly Regex ShortName = new Regex("^[a-z0-9_]{2,16}$", RegexOptions.Compiled);

        /// <summary>True when the game looks like an unrenamed MAME set: name == zip stem, lowercase short name.</summary>
        public static bool IsShortName(string name, string romPath)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(romPath)) return false;
            var ext = Path.GetExtension(romPath).ToLowerInvariant();
            if (ext != ".zip" && ext != ".7z") return false;
            return ShortName.IsMatch(name) && string.Equals(name, Path.GetFileNameWithoutExtension(romPath), StringComparison.OrdinalIgnoreCase);
        }

        public static string Title(IPlayniteAPI api, string shortName)
        {
            lock (gate) { if (map == null) map = Load(api); }
            return map.TryGetValue(shortName.ToLowerInvariant(), out var t) ? t : null;
        }

        private static Dictionary<string, string> Load(IPlayniteAPI api)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var dirs = new List<string>();
            try { dirs.AddRange(api.Database.Emulators.Where(e => (e.Name ?? "").IndexOf("RetroArch", StringComparison.OrdinalIgnoreCase) >= 0 && !string.IsNullOrEmpty(e.InstallDir)).Select(e => e.InstallDir)); } catch { }
            dirs.Add(Path.Combine(LumenPaths.Emulators, "RetroArch")); dirs.Add(@"C:\RetroArch-Win64");   // RetroArch default install folder
            foreach (var d in dirs)
            {
                var f = Path.Combine(d, "database", "rdb", "MAME.rdb");
                if (!File.Exists(f)) continue;
                try { Parse(File.ReadAllBytes(f), result); } catch { }
                if (result.Count > 0) break;
            }
            return result;
        }

        /// <summary>Clean libretro title: "Sengeki Striker (Japan)" -> "Sengeki Striker"; "A / B (set 2)" -> "A".</summary>
        internal static string Clean(string t)
        {
            t = Regex.Replace(t, @"\s*[\(\[][^\)\]]*[\)\]]", "");
            var slash = t.IndexOf(" / ", StringComparison.Ordinal);
            if (slash > 0) t = t.Substring(0, slash);
            t = Version.Replace(t, "");
            return Regex.Replace(t, @"\s+", " ").Trim();
        }

        private static readonly Regex Version = new Regex(@"\s+(v|ver\.?\s*)\d+(\.\d+)*[a-z]?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>"Maximum Force v1.05" -> "Maximum Force" (names renamed before the version strip existed); null if unchanged.</summary>
        public static string StripVersion(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var t = Version.Replace(name, "").Trim();
            return t.Length > 0 && t != name ? t : null;
        }

        // --- minimal MessagePack reader (only what libretro .rdb uses) ---
        private static void Parse(byte[] b, Dictionary<string, string> into)
        {
            int p = 16; // "RARCHDB\0" + 8-byte metadata offset
            while (p < b.Length)
            {
                int n = MapLen(b, ref p);
                if (n < 0) break; // nil terminator or metadata
                string rom = null, name = null;
                for (int i = 0; i < n; i++)
                {
                    var k = ReadValue(b, ref p) as string;
                    var v = ReadValue(b, ref p);
                    if (k == "rom_name") rom = v as string;
                    else if (k == "name") name = v as string;
                }
                if (rom == null || name == null) continue;
                var key = Path.GetFileNameWithoutExtension(rom);
                var clean = Clean(name);
                if (key.Length > 0 && clean.Length > 0 && !into.ContainsKey(key)) into[key] = clean;
            }
        }

        private static int MapLen(byte[] b, ref int p)
        {
            byte t = b[p];
            if (t >= 0x80 && t <= 0x8f) { p++; return t & 0x0f; }
            if (t == 0xde) { int n = (b[p + 1] << 8) | b[p + 2]; p += 3; return n; }
            if (t == 0xdf) { int n = (b[p + 1] << 24) | (b[p + 2] << 16) | (b[p + 3] << 8) | b[p + 4]; p += 5; return n; }
            return -1;
        }

        private static object ReadValue(byte[] b, ref int p)
        {
            byte t = b[p++];
            if (t <= 0x7f) return (long)t;
            if (t >= 0xe0) return (long)(sbyte)t;
            if (t >= 0xa0 && t <= 0xbf) return Str(b, ref p, t & 0x1f);
            if (t >= 0x80 && t <= 0x8f) { p--; int n = MapLen(b, ref p); for (int i = 0; i < 2 * n; i++) ReadValue(b, ref p); return null; }
            if (t >= 0x90 && t <= 0x9f) { for (int i = 0; i < (t & 0x0f); i++) ReadValue(b, ref p); return null; }
            switch (t)
            {
                case 0xc0: return null;
                case 0xc2: return false;
                case 0xc3: return true;
                case 0xc4: { int n = b[p]; p += 1 + n; return null; }
                case 0xc5: { int n = (b[p] << 8) | b[p + 1]; p += 2 + n; return null; }
                case 0xc6: { int n = Be32(b, p); p += 4 + n; return null; }
                case 0xcc: case 0xd0: p += 1; return null;
                case 0xcd: case 0xd1: p += 2; return null;
                case 0xce: case 0xd2: case 0xca: p += 4; return null;
                case 0xcf: case 0xd3: case 0xcb: p += 8; return null;
                case 0xd9: { int n = b[p]; p++; return Str(b, ref p, n); }
                case 0xda: { int n = (b[p] << 8) | b[p + 1]; p += 2; return Str(b, ref p, n); }
                case 0xdb: { int n = Be32(b, p); p += 4; return Str(b, ref p, n); }
                case 0xdc: { int n = (b[p] << 8) | b[p + 1]; p += 2; for (int i = 0; i < n; i++) ReadValue(b, ref p); return null; }
                case 0xde: case 0xdf: { p--; int n = MapLen(b, ref p); for (int i = 0; i < 2 * n; i++) ReadValue(b, ref p); return null; }
            }
            throw new InvalidDataException("msgpack type 0x" + t.ToString("x2"));
        }

        private static int Be32(byte[] b, int p) => (b[p] << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3];

        private static string Str(byte[] b, ref int p, int n) { var s = Encoding.UTF8.GetString(b, p, n); p += n; return s; }
    }
}
