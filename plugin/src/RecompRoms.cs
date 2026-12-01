using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ConsoleHub
{
    /// <summary>
    /// 1.5-10: "which of my files does this port need?" - many ports ask for the original game file on first launch and accept
    /// only one exact dump. Lumen compares the ROMs of your own library (size first, then CRC32) with the known good dump
    /// (No-Intro data, kept here - nothing is downloaded, no ROM is shipped or copied). N64 files in .v64/.n64 byte order are
    /// recognised and reported as such (the ports want .z64).
    /// </summary>
    internal static class RecompRoms
    {
        internal class Need { public string Title, Platform; public long Size; public uint Crc; public string Note; }

        // repo (lower case) → required dump
        private static readonly Dictionary<string, Need> Known = new Dictionary<string, Need>(StringComparer.OrdinalIgnoreCase)
        {
            { "n64hub/super-mario-64-recomp", new Need { Title = "Super Mario 64 (USA)", Platform = "Nintendo 64", Size = 8388608, Crc = 0x3CE60709 } },
            { "harbourmasters/shipwright", new Need { Title = "The Legend of Zelda: Ocarina of Time (USA, v1.0)", Platform = "Nintendo 64", Size = 33554432, Crc = 0xCD16C529, Note = "Ship of Harkinian also accepts some other versions (e.g. GameCube Master Quest); only v1.0 USA is checked here." } },
            { "2ship2harkinian/2ship2harkinian", new Need { Title = "The Legend of Zelda: Majora's Mask (USA)", Platform = "Nintendo 64", Size = 33554432, Crc = 0x5354631C } },
            { "zelda64recomp/zelda64recomp", new Need { Title = "The Legend of Zelda: Majora's Mask (USA)", Platform = "Nintendo 64", Size = 33554432, Crc = 0x5354631C } },
        };

        internal static Need For(Game g)
        {
            if (g == null || !Recompilations.Is(g)) return null;
            var repo = g.Links?.Select(l => l.Url ?? "").Select(u => u.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase) ? u.Substring(19).Trim('/') : null).FirstOrDefault(r => r != null && Known.ContainsKey(r));
            return repo != null ? Known[repo] : null;
        }

        internal class Result { public string Match, Swapped, WrongDump; public int Checked; }

        /// <summary>Looks through the ROM files of your own games on that platform (background thread).</summary>
        internal static Result Check(Need n)
        {
            var r = new Result();
            var files = HubPanels.Api.Database.Games
                .Where(g => g.Platforms?.Any(p => string.Equals(p.Name, n.Platform, StringComparison.OrdinalIgnoreCase)) == true && g.Roms != null)
                .SelectMany(g => g.Roms.Select(rom => { try { return HubPanels.Api.ExpandGameVariables(g, rom.Path); } catch { return rom.Path; } }))
                .Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var f in files)
            {
                try
                {
                    var fi = new FileInfo(f);
                    if (!fi.Exists || fi.Length != n.Size) continue;
                    r.Checked++;
                    var data = File.ReadAllBytes(f);
                    var swapped = ToZ64(data);
                    var crc = Crc32(data);
                    if (crc == n.Crc) { if (swapped) r.Swapped = r.Swapped ?? f; else { r.Match = f; break; } }
                    else r.WrongDump = r.WrongDump ?? f;
                }
                catch { }
            }
            HubPanels.Rep?.Line($"Recomp ROM check ({n.Title}): {files.Count} {n.Platform} files, {r.Checked} with the right size, match={(r.Match ?? "-")}, swapped={(r.Swapped ?? "-")}");
            return r;
        }

        /// <summary>Converts .v64 (byte-swapped) / .n64 (little endian) to .z64 order in place; true if it was not .z64.</summary>
        private static bool ToZ64(byte[] d)
        {
            if (d.Length < 4) return false;
            if (d[0] == 0x37 && d[1] == 0x80) { for (int i = 0; i + 1 < d.Length; i += 2) { var t = d[i]; d[i] = d[i + 1]; d[i + 1] = t; } return true; }
            if (d[0] == 0x40 && d[1] == 0x12) { for (int i = 0; i + 3 < d.Length; i += 4) { var a = d[i]; var b = d[i + 1]; d[i] = d[i + 3]; d[i + 1] = d[i + 2]; d[i + 2] = b; d[i + 3] = a; } return true; }
            return false;
        }

        private static uint[] table;
        internal static uint Crc32(byte[] d)
        {
            if (table == null)
            {
                var t = new uint[256];
                for (uint i = 0; i < 256; i++) { var c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; t[i] = c; }
                table = t;
            }
            uint crc = 0xFFFFFFFF;
            foreach (var b in d) crc = table[(crc ^ b) & 0xFF] ^ (crc >> 8);
            return ~crc;
        }
    }
}
