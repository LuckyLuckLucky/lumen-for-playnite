using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ConsoleHub
{
    /// <summary>
    /// 1.3 (A-3): RetroAchievements-compatible ROM fingerprints for cartridge systems, so an emulated game is matched to its RA set
    /// exactly (region tags, translations, odd file names no longer matter). Follows the documented RA hashing rules:
    /// plain MD5 of the ROM, minus an iNES/FDS/copier/Lynx/7800 header where RA ignores it, N64 converted to big-endian (.z64),
    /// arcade = MD5 of the file name. Disc systems and DS (special multi-part hash) are not hashed - they use the title match.
    /// Hashes are cached per file (path, size, date) in the plugin data folder; a file is read once.
    /// </summary>
    internal static class RomHash
    {
        // RA console ids that use a whole-file hash (some with a header rule below)
        private static readonly HashSet<int> Hashable = new HashSet<int> { 1, 2, 3, 4, 5, 6, 7, 8, 10, 11, 13, 14, 15, 17, 18, 24, 25, 27, 28, 29, 33, 44, 45, 46, 51, 53, 78 };   // 18/78 = DS/DSi (A-9: own hash)
        private const long MaxBytes = 96L * 1024 * 1024;   // 32-bit process: never load anything bigger
        private static Dictionary<string, string> cache;
        private static readonly object gate = new object();

        public static bool Supports(int console) => Hashable.Contains(console);

        /// <summary>MD5 (lower-case hex) or null when the file cannot be hashed.</summary>
        public static string Of(string path, int console, string dataDir)
        {
            if (!Supports(console) || string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            if (console == 27) return Md5(Encoding.UTF8.GetBytes(Path.GetFileNameWithoutExtension(path)));   // arcade: file name
            var fi = new FileInfo(path);
            var key = path.ToLowerInvariant() + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
            var file = Path.Combine(dataDir, "ra-hashes.txt");
            lock (gate)
            {
                if (cache == null)
                {
                    cache = new Dictionary<string, string>();
                    try { if (File.Exists(file)) foreach (var l in File.ReadAllLines(file)) { var i = l.LastIndexOf('|'); if (i > 0) cache[l.Substring(0, i)] = l.Substring(i + 1); } } catch { }
                }
                if (cache.TryGetValue(key, out var known)) return known.Length == 0 ? null : known;
            }
            string h = null;
            try
            {
                if (console == 18 || console == 78) h = DsHash(path);
                else { var data = Read(path); if (data != null) h = Md5(Strip(data, console)); }
            }
            catch { }
            lock (gate)
            {
                cache[key] = h ?? "";
                try { File.AppendAllText(file, key + "|" + (h ?? "") + Environment.NewLine); } catch { }
            }
            return h;
        }

        /// <summary>The ROM bytes - from a .zip the largest entry (the game; readmes are small). Other archives: not supported.</summary>
        private static byte[] Read(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".7z" || ext == ".rar") return null;
            if (ext != ".zip") { if (new FileInfo(path).Length > MaxBytes) return null; return File.ReadAllBytes(path); }
            using (var z = ZipFile.OpenRead(path))
            {
                var e = z.Entries.Where(x => x.Length > 0 && !x.FullName.EndsWith("/")).OrderByDescending(x => x.Length).FirstOrDefault();
                if (e == null || e.Length > MaxBytes) return null;
                using (var s = e.Open()) using (var ms = new MemoryStream((int)e.Length)) { s.CopyTo(ms); return ms.ToArray(); }
            }
        }

        /// <summary>1.3 (A-9): RA's Nintendo DS hash = MD5 over the 0x160-byte header, the ARM9 and ARM7 code and the 0xA00-byte icon/title block
        /// (offsets from the header; a 0x200-byte SuperCard header is skipped). Reads only those parts - DS ROMs are up to 512 MB, zipped or not.</summary>
        private static string DsHash(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".7z" || ext == ".rar") return null;
            ZipArchive zip = null;
            Func<Stream> open;
            if (ext == ".zip")
            {
                zip = ZipFile.OpenRead(path);
                var e = zip.Entries.Where(x => x.Length > 0 && !x.FullName.EndsWith("/")).OrderByDescending(x => x.Length).FirstOrDefault();
                if (e == null) { zip.Dispose(); return null; }
                open = e.Open;
            }
            else open = () => File.OpenRead(path);
            try
            {
                using (var r = new ForwardReader(open))
                {
                    var first = r.Read(0, 0x200);
                    if (first == null || first.Length < 0x160) return null;
                    long off = first[0] == 0x2E && first[1] == 0 && first[2] == 0 && first[3] == 0xEA && first[0xB0] == 0x44 && first[0xB1] == 0x46 && first[0xB2] == 0x96 && first[0xB3] == 0 ? 0x200 : 0;
                    var hd = r.Read(off, 0x160);
                    if (hd == null || hd.Length < 0x160) return null;
                    uint U(int i) => BitConverter.ToUInt32(hd, i);
                    long a9 = U(0x20), s9 = U(0x2C), a7 = U(0x30), s7 = U(0x3C), ic = U(0x68);
                    if (s9 + s7 > 16 * 1024 * 1024) return null;
                    var parts = new[] { (a9, s9), (a7, s7), (ic, 0xA00L) };
                    using (var m = MD5.Create())
                    {
                        m.TransformBlock(hd, 0, hd.Length, null, 0);
                        foreach (var (addr, len) in parts)
                        {
                            var b = r.Read(off + addr, (int)len);
                            if (b == null) return null;
                            m.TransformBlock(b, 0, b.Length, null, 0);
                        }
                        m.TransformFinalBlock(new byte[0], 0, 0);
                        return string.Concat(m.Hash.Select(x => x.ToString("x2")));
                    }
                }
            }
            finally { zip?.Dispose(); }
        }

        /// <summary>Reads byte ranges from a stream that may not seek (zip entry): moves forward by skipping, reopens to go back.
        /// A range past the end returns what is there (rcheevos hashes the bytes it could read).</summary>
        private sealed class ForwardReader : IDisposable
        {
            private readonly Func<Stream> open; private Stream s; private long pos;
            public ForwardReader(Func<Stream> open) { this.open = open; }
            public byte[] Read(long at, int len)
            {
                if (s == null || at < pos) { s?.Dispose(); s = open(); pos = 0; }
                if (s.CanSeek) { s.Position = at; pos = at; }
                var skip = new byte[81920];
                while (pos < at) { int n = s.Read(skip, 0, (int)Math.Min(skip.Length, at - pos)); if (n <= 0) return null; pos += n; }
                var buf = new byte[len]; int got = 0;
                while (got < len) { int n = s.Read(buf, got, len - got); if (n <= 0) break; got += n; }
                pos += got;
                if (got < len) Array.Resize(ref buf, got);
                return buf;
            }
            public void Dispose() { s?.Dispose(); }
        }

        private static byte[] Strip(byte[] d, int console)
        {
            int skip = 0;
            switch (console)
            {
                case 7:   // NES/FDS: iNES "NES\x1A" or fwNES "FDS\x1A" header (16 bytes)
                    if (d.Length > 16 && ((d[0] == 'N' && d[1] == 'E' && d[2] == 'S') || (d[0] == 'F' && d[1] == 'D' && d[2] == 'S')) && d[3] == 0x1A) skip = 16;
                    break;
                case 3:   // SNES: 512-byte copier header
                    if (d.Length % 8192 == 512) skip = 512;
                    break;
                case 8:   // PC Engine: 512-byte header over a multiple of 128 KB
                    if (d.Length % 131072 == 512) skip = 512;
                    break;
                case 13:  // Lynx: "LYNX\0" 64-byte header
                    if (d.Length > 64 && d[0] == 'L' && d[1] == 'Y' && d[2] == 'N' && d[3] == 'X' && d[4] == 0) skip = 64;
                    break;
                case 51:  // Atari 7800: "\x01ATARI7800" 128-byte header
                    if (d.Length > 128 && d[0] == 1 && Encoding.ASCII.GetString(d, 1, 9) == "ATARI7800") skip = 128;
                    break;
                case 2:   // N64: hash the big-endian (.z64) byte order
                    if (d.Length >= 4)
                    {
                        if (d[0] == 0x37 && d[1] == 0x80) for (int i = 0; i + 1 < d.Length; i += 2) { var t = d[i]; d[i] = d[i + 1]; d[i + 1] = t; }   // .v64: 16-bit swapped
                        else if (d[0] == 0x40 && d[1] == 0x12) for (int i = 0; i + 3 < d.Length; i += 4) { var a = d[i]; var b = d[i + 1]; d[i] = d[i + 3]; d[i + 1] = d[i + 2]; d[i + 2] = b; d[i + 3] = a; }   // .n64: 32-bit little-endian
                    }
                    break;
            }
            if (skip == 0) return d;
            var r = new byte[d.Length - skip]; Buffer.BlockCopy(d, skip, r, 0, r.Length); return r;
        }

        private static string Md5(byte[] b)
        {
            using (var m = MD5.Create()) return string.Concat(m.ComputeHash(b).Select(x => x.ToString("x2")));
        }
    }
}
