using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace ConsoleHub
{
    internal class FormatRule
    {
        public string[] Folders { get; set; }
        public string[] From { get; set; }
        public string To { get; set; }
        public string Method { get; set; }      // chd-cd, chd-dvd, rvz, cso, zip, wua, move
        public string MoveTo { get; set; }      // only method "move": target folder (relative to the ROM folder)
    }

    internal class FormatsConfig
    {
        public Dictionary<string, string> Tools { get; set; } = new Dictionary<string, string>();
        public List<FormatRule> Rules { get; set; } = new List<FormatRule>();
        public bool Enabled { get; set; } = true;
        public bool DeleteOriginals { get; set; }                       // false: just put originals aside
        public string OriginalsFolder { get; set; } = "_Originale (konvertiert)";
        public int StableSeconds { get; set; } = 45;                     // file unchanged for this long -> copying done
    }

    /// <summary>
    /// Space-saving formats: automatically converts ROMs into the best format the respective emulator supports
    /// (CD systems -> CHD, GameCube/Wii -> RVZ, PSP -> CSO, Wii U -> WUA, cartridges -> ZIP).
    /// Flow per file: convert (low priority) -> verify result -> switch Playnite path (stats are kept)
    /// -> move original to the folder "_Originale (konvertiert)" (delete only with DeleteOriginals=true).
    /// Never runs while a game is running.
    /// </summary>
    internal class RomCompressor
    {
        private readonly IPlayniteAPI api;
        private readonly Reporter rep;
        private readonly FormatsConfig cfg;
        private readonly string romRoot;
        private readonly Func<bool> gameRunning;
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly HashSet<string> failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private Thread thread;
        private long savedBytes;
        private int converted;
        public volatile string Status = "";
        /// <summary>After moving to another system folder (trigger the library maintenance).</summary>
        public event Action Moved;
        /// <summary>true = game folder is being moved/packed right now (pause live detection).</summary>
        public Action<bool> Busy;

        public RomCompressor(IPlayniteAPI api, Reporter rep, FormatsConfig cfg, string romRoot, Func<bool> gameRunning)
        {
            this.api = api; this.rep = rep; this.cfg = cfg; this.romRoot = romRoot; this.gameRunning = gameRunning;
            if (!string.IsNullOrEmpty(romRoot)) RecoverStages();
        }

        public void Start()
        {
            if (!cfg.Enabled || thread != null) return;
            thread = new Thread(Loop) { IsBackground = true, Name = "ConsoleHub-Formate", Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }

        /// <summary>Called by the live detection when something changes in the ROM folder.</summary>
        public void Poke() => wake.Set();

        private void Loop()
        {
            Thread.Sleep(TimeSpan.FromSeconds(60)); // let Playnite start in peace first
            while (true)
            {
                try
                {
                    var job = NextJob();
                    if (job == null)
                    {
                        if (converted > 0)
                        {
                            Notify(L.T($"Formats: {converted} game(s) converted, {savedBytes / 1048576.0 / 1024:0.0} GB saved."));
                            converted = 0; savedBytes = 0;
                        }
                        Status = "";
                        wake.WaitOne(TimeSpan.FromMinutes(10));
                        continue;
                    }
                    while (gameRunning()) Thread.Sleep(TimeSpan.FromSeconds(20));
                    Run(job);
                }
                catch (Exception e) { rep.Line("ERROR formats: " + e); Thread.Sleep(TimeSpan.FromMinutes(1)); }
            }
        }

        private class Job { public FormatRule Rule; public string Input; public string SystemDir; }

        private Job NextJob()
        {
            foreach (var rule in cfg.Rules)
            {
                foreach (var folder in rule.Folders ?? new string[0])
                {
                    var dir = Path.Combine(romRoot, folder);
                    if (!Directory.Exists(dir)) continue;
                    if (rule.Method == "zar")
                    {
                        foreach (var xex in SafeFiles(dir, "default.xex", SearchOption.AllDirectories))
                        {
                            var game = Path.GetDirectoryName(xex);
                            if (Excluded(game) || failed.Contains(game) || !Stable(game)) continue;
                            return new Job { Rule = rule, Input = game, SystemDir = dir };
                        }
                        continue;
                    }
                    if (rule.Method == "wua")
                    {
                        // unpacked Wii U games: folder with code\*.rpx and meta\meta.xml
                        foreach (var meta in SafeFiles(dir, "meta.xml", SearchOption.AllDirectories))
                        {
                            var game = Path.GetDirectoryName(Path.GetDirectoryName(meta));
                            if (Path.GetFileName(Path.GetDirectoryName(meta)) != "meta" || Excluded(game)) continue;
                            if (!Directory.Exists(Path.Combine(game, "code")) || failed.Contains(game)) continue;
                            if (!Stable(game)) continue;
                            return new Job { Rule = rule, Input = game, SystemDir = dir };
                        }
                        continue;
                    }
                    foreach (var f in SafeFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        var ext = Path.GetExtension(f).TrimStart('.').ToLowerInvariant();
                        if (!rule.From.Contains(ext) || Excluded(f) || failed.Contains(f)) continue;
                        if (ext == "bin" && rule.Method.StartsWith("chd") && HasSheet(f)) continue; // .bin belongs to a .cue/.gdi
                        if (!Stable(f)) continue;
                        return new Job { Rule = rule, Input = f, SystemDir = dir };
                    }
                }
            }
            return null;
        }

        private bool Excluded(string path) =>
            path.Split(Path.DirectorySeparatorChar).Any(p => p.StartsWith("_") || p.StartsWith(".")) ||
            path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);

        private static IEnumerable<string> SafeFiles(string dir, string pattern, SearchOption opt)
        {
            try { return Directory.EnumerateFiles(dir, pattern, opt).ToList(); } catch { return new string[0]; }
        }

        private static bool HasSheet(string bin)
        {
            var dir = Path.GetDirectoryName(bin);
            return Directory.EnumerateFiles(dir, "*.cue").Concat(Directory.EnumerateFiles(dir, "*.gdi"))
                            .Any(s => File.ReadAllText(s).IndexOf(Path.GetFileName(bin), StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>File/folder is fully copied (unchanged since StableSeconds and not locked).</summary>
        private bool Stable(string path)
        {
            try
            {
                var last = Directory.Exists(path)
                    ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max()
                    : File.GetLastWriteTimeUtc(path);
                if ((DateTime.UtcNow - last).TotalSeconds < cfg.StableSeconds) return false;
                if (File.Exists(path)) using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                return true;
            }
            catch { return false; }
        }

        // ---------------- Convert ----------------
        private void Run(Job job)
        {
            var rule = job.Rule;
            var input = job.Input;
            var isDir = rule.Method == "wua" || rule.Method == "zar";
            var name = rule.Method == "wua" ? WuaName(input) : rule.Method == "zar" ? Path.GetFileName(input) : Path.GetFileNameWithoutExtension(input);
            var outDir = rule.Method == "move" ? Path.Combine(romRoot, rule.MoveTo) : Path.GetDirectoryName(input);
            Directory.CreateDirectory(outDir);
            var final = rule.Method == "move" ? Path.Combine(outDir, Path.GetFileName(input)) : Path.Combine(outDir, name + "." + rule.To);
            if (File.Exists(final))
            {
                // fully produced by the converter itself, but interrupted before the final steps (e.g. crash) -> resume
                if (Ledger().Contains(final))
                {
                    rep.Line($"Formats: resuming interrupted conversion: {Path.GetFileName(final)}");
                    var orig0 = Originals(input, isDir ? "wua" : rule.Method);
                    UpdateM3u(job.SystemDir, orig0, final);
                    UpdateGames(input, final);
                    Retire(orig0, job.SystemDir);
                    return;
                }
                rep.Line($"Formats: skipped, target already exists: {final}"); failed.Add(input); return;
            }
            // temp file outside the ROM folder (same drive -> just rename at the end): no scanner sees half-finished files
            var work = Path.Combine(Path.GetPathRoot(romRoot), "Emulation", "Temp", "convert");
            Directory.CreateDirectory(work);
            var tmp = Path.Combine(work, name + "." + rule.To);
            Status = rule.Method == "move" ? $"Moving: {Path.GetFileName(input)} -> {rule.MoveTo}" : $"Converting: {Path.GetFileName(input)} -> {(rule.To ?? "").ToUpperInvariant()}";
            rep.Line("Formats: " + Status);
            var sw = Stopwatch.StartNew();
            if (isDir) Busy?.Invoke(true);
            var originals = Originals(input, isDir ? "wua" : rule.Method);
            long before = originals.Sum(SizeOf);
            try
            {
                if (File.Exists(tmp)) File.Delete(tmp);
                switch (rule.Method)
                {
                    case "move":
                        File.Move(input, final); UpdateGames(input, final); rep.Line($"Formats: moved {input} -> {final}");
                        Moved?.Invoke(); // fix platform/emulator to match the new folder
                        return;
                    case "chd-cd": Tool("chdman", $"createcd -i \"{input}\" -o \"{tmp}\" -f"); Tool("chdman", $"verify -i \"{tmp}\""); break;
                    case "chd-dvd": Tool("chdman", $"createdvd -i \"{input}\" -o \"{tmp}\" -f"); Tool("chdman", $"verify -i \"{tmp}\""); break;
                    case "rvz":
                        Tool("dolphintool", $"convert -i \"{input}\" -o \"{tmp}\" -f rvz -c zstd -l 5 -b 131072");
                        Tool("dolphintool", $"header -i \"{tmp}\"");
                        break;
                    case "cso": Tool("maxcso", $"--block=2048 \"{input}\" -o \"{tmp}\""); VerifyCso(input, tmp); break;
                    case "zip": Zip(input, tmp); break;
                    case "wua": Wua(input, tmp); break;
                    case "zar": Tool("zarchive", $"\"{input}\" \"{tmp}\""); break;
                    case "z3ds":
                        Tool("romconverto", $"ctr compress \"{input}\" \"{tmp}\"");
                        VerifyRoundtrip(input, tmp, work);
                        break;
                    default: throw new InvalidOperationException("Unknown method " + rule.Method);
                }
                if (!File.Exists(tmp) || new FileInfo(tmp).Length == 0) throw new IOException("Result file missing");
                File.Move(tmp, final);
                try { File.AppendAllText(LedgerFile, final + Environment.NewLine); } catch { }
            }
            catch (Exception e)
            {
                failed.Add(input);
                if (isDir) Busy?.Invoke(false);
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                rep.Line($"ERROR formats: {Path.GetFileName(input)} -> {rule.To}: {e.Message} (original unchanged)");
                return;
            }
            long after = new FileInfo(final).Length;
            try {
            UpdateM3u(job.SystemDir, originals, final);
            UpdateGames(input, final);
            Retire(originals, job.SystemDir);
            savedBytes += Math.Max(0, before - after); converted++;
            } finally { if (isDir) Busy?.Invoke(false); }
            rep.Line($"Formats: done {Path.GetFileName(final)}  {before / 1048576.0:0} MB -> {after / 1048576.0:0} MB ({(before > 0 ? 100.0 * after / before : 0):0}%), {sw.Elapsed.TotalSeconds:0} s");
        }

        private string LedgerFile => Path.Combine(rep.DataDir, "formate-erzeugt.txt");
        private HashSet<string> Ledger()
        {
            try { return new HashSet<string>(File.Exists(LedgerFile) ? File.ReadAllLines(LedgerFile) : new string[0], StringComparer.OrdinalIgnoreCase); }
            catch { return new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
        }

        private string ToolPath(string key)
        {
            if (!cfg.Tools.TryGetValue(key, out var p) || !File.Exists(p)) throw new FileNotFoundException($"Tool '{key}' missing: {p}");
            return p;
        }

        private void Tool(string key, string args, string workDir = null)
        {
            var psi = new ProcessStartInfo(ToolPath(key), args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = workDir ?? Path.GetDirectoryName(ToolPath(key))
            };
            using (var p = Process.Start(psi))
            {
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                var err = new StringBuilder();
                p.ErrorDataReceived += (s, e) => { if (e.Data != null && err.Length < 4000) err.AppendLine(e.Data); };
                p.OutputDataReceived += (s, e) => { if (e.Data != null && err.Length < 4000 && e.Data.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0) err.AppendLine(e.Data); };
                p.BeginErrorReadLine(); p.BeginOutputReadLine();
                while (!p.WaitForExit(2000))
                {
                    if (gameRunning()) { try { p.Kill(); } catch { } throw new OperationCanceledException("Game started – conversion aborted, will be retried later"); }
                }
                p.WaitForExit();
                if (p.ExitCode != 0) throw new IOException($"{key} code {p.ExitCode}: {err.ToString().Trim()}");
            }
        }

        // ---- ZIP: one entry, best compression, verified via SHA1 ----
        private static void Zip(string input, string tmp)
        {
            using (var fs = new FileStream(tmp, FileMode.Create))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var e = zip.CreateEntry(Path.GetFileName(input), CompressionLevel.Optimal);
                e.LastWriteTime = File.GetLastWriteTime(input);
                using (var src = File.OpenRead(input)) using (var dst = e.Open()) src.CopyTo(dst);
            }
            using (var zip = ZipFile.OpenRead(tmp))
            using (var a = File.OpenRead(input)) using (var b = zip.Entries.Single().Open())
                if (!Hash(a).SequenceEqual(Hash(b))) throw new IOException("ZIP verification failed");
        }

        private static byte[] Hash(Stream s) { using (var h = SHA1.Create()) return h.ComputeHash(s); }

        /// <summary>3DS: convert the compressed file back and compare bit-exactly with the original.</summary>
        private void VerifyRoundtrip(string original, string compressed, string work)
        {
            var back = Path.Combine(work, "pruefung" + Path.GetExtension(original));
            try
            {
                if (File.Exists(back)) File.Delete(back);
                Tool("romconverto", $"ctr decompress \"{compressed}\" \"{back}\"");
                using (var a = File.OpenRead(original)) using (var b = File.OpenRead(back))
                    if (a.Length != b.Length || !Hash(a).SequenceEqual(Hash(b))) throw new IOException("Verification failed: reconverted file differs from the original");
            }
            finally { try { File.Delete(back); } catch { } }
        }

        private static void VerifyCso(string iso, string cso)
        {
            // CSO header: "CISO", then the original size (uint64 from byte 8)
            using (var f = File.OpenRead(cso))
            {
                var head = new byte[24]; f.Read(head, 0, 24);
                if (Encoding.ASCII.GetString(head, 0, 4) != "CISO") throw new IOException("CSO header invalid");
                if (BitConverter.ToInt64(head, 8) != new FileInfo(iso).Length) throw new IOException("CSO size mismatch");
            }
        }

        // ---- Wii U: unpacked game folder -> .wua (Cemu archive) ----
        private string WuaName(string gameDir)
        {
            var n = Path.GetFileName(gameDir);
            n = Regex.Replace(n, @"\s*\[[^\]]*\]", "").Trim();
            return string.IsNullOrEmpty(n) ? Path.GetFileName(gameDir) : n;
        }

        private void Wua(string gameDir, string tmp)
        {
            var meta = XDocument.Load(Path.Combine(gameDir, "meta", "meta.xml"));
            var id = meta.Root.Element("title_id")?.Value?.Trim();
            var ver = meta.Root.Element("title_version")?.Value?.Trim() ?? "0";
            if (string.IsNullOrEmpty(id)) throw new IOException("title_id missing in meta.xml");
            if (int.TryParse(ver, out var v)) ver = v.ToString();
            // Cemu expects "<titleid>_v<version>\code|content|meta" in the archive - rename the folder briefly instead of copying
            // outside the ROM folder (same drive -> rename instead of copy), so no scanner sees the intermediate state
            var stage = Path.Combine(Path.GetPathRoot(gameDir), "Emulation", "Temp", "wua_" + id);
            Directory.CreateDirectory(Path.GetDirectoryName(stage));
            var inner = Path.Combine(stage, id.ToLowerInvariant() + "_v" + ver);
            Directory.CreateDirectory(stage);
            // 1.2: remember where the folder belongs - if Playnite or the PC dies during zarchive, RecoverStages() moves it back
            var marker = stage + ".origin";
            File.WriteAllText(marker, gameDir + "\n" + inner);
            Directory.Move(gameDir, inner);
            try { Tool("zarchive", $"\"{stage}\" \"{tmp}\""); }
            finally
            {
                Directory.Move(inner, gameDir);
                try { File.Delete(marker); } catch { }
                try { Directory.Delete(stage); } catch { }
            }
        }

        /// <summary>1.2: put back Wii U game folders left in Temp by an interrupted conversion (marker file "wua_*.origin").</summary>
        private void RecoverStages()
        {
            try
            {
                var temp = Path.Combine(Path.GetPathRoot(romRoot), "Emulation", "Temp");
                if (!Directory.Exists(temp)) return;
                foreach (var marker in Directory.GetFiles(temp, "wua_*.origin"))
                {
                    try
                    {
                        var lines = File.ReadAllLines(marker);
                        if (lines.Length < 2) continue;
                        string gameDir = lines[0].Trim(), inner = lines[1].Trim();
                        if (Directory.Exists(inner) && !Directory.Exists(gameDir))
                        {
                            Directory.Move(inner, gameDir);
                            rep.Line($"Formats: interrupted Wii U conversion - folder restored: {gameDir}");
                        }
                        else if (Directory.Exists(inner)) { rep.Line($"Formats: Wii U stage left alone (target exists): {inner}"); continue; }
                        File.Delete(marker);
                        try { Directory.Delete(Path.Combine(temp, Path.GetFileNameWithoutExtension(marker))); } catch { }
                    }
                    catch (Exception e) { rep.Line($"Formats: Wii U stage restore failed ({marker}): {e.Message}"); }
                }
            }
            catch { }
        }

        // ---------------- Originals, paths ----------------
        private static List<string> Originals(string input, string method)
        {
            if (method == "wua") return new List<string> { input };
            var list = new List<string> { input };
            var dir = Path.GetDirectoryName(input);
            var ext = Path.GetExtension(input).ToLowerInvariant();
            if (ext == ".cue" || ext == ".gdi" || ext == ".ccd")
            {
                foreach (var line in File.ReadAllLines(input))
                {
                    var m = ext == ".cue" ? Regex.Match(line, "FILE\\s+\"?(.+?)\"?\\s+(BINARY|MOTOROLA|WAVE|MP3|AIFF)", RegexOptions.IgnoreCase)
                          : ext == ".gdi" ? Regex.Match(line, "^\\s*\\d+\\s+\\d+\\s+\\d+\\s+\\d+\\s+\"?(.+?)\"?\\s+-?\\d+\\s*$") : Match.Empty;
                    if (m.Success) { var f = Path.Combine(dir, m.Groups[1].Value); if (File.Exists(f)) list.Add(f); }
                }
                if (ext == ".ccd")
                    foreach (var side in new[] { ".img", ".sub" }) { var f = Path.ChangeExtension(input, side); if (File.Exists(f)) list.Add(f); }
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static long SizeOf(string p) =>
            Directory.Exists(p) ? Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : (File.Exists(p) ? new FileInfo(p).Length : 0);

        private void Retire(List<string> originals, string systemDir)
        {
            foreach (var o in originals)
            {
                try
                {
                    if (cfg.DeleteOriginals)
                    {
                        if (Directory.Exists(o)) Directory.Delete(o, true); else File.Delete(o);
                        continue;
                    }
                    var rel = o.Substring(romRoot.Length).TrimStart(Path.DirectorySeparatorChar);
                    var target = Path.Combine(romRoot, cfg.OriginalsFolder, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    if (Directory.Exists(o)) Directory.Move(o, target); else File.Move(o, target);
                }
                catch (Exception e) { rep.Line($"Formats: original not moved ({o}): {e.Message}"); }
            }
        }

        /// <summary>Rewrite multi-part games (.m3u) to the new file.</summary>
        private void UpdateM3u(string dir, List<string> originals, string final)
        {
            foreach (var m3u in SafeFiles(dir, "*.m3u", SearchOption.AllDirectories))
            {
                var lines = File.ReadAllLines(m3u);
                var changed = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (originals.Any(o => string.Equals(Path.GetFileName(o), Path.GetFileName(lines[i].Trim()), StringComparison.OrdinalIgnoreCase)))
                    { lines[i] = Path.GetFileName(final); changed = true; }
                }
                if (changed) { File.WriteAllLines(m3u, lines); rep.Line("Formats: playlist adjusted " + m3u); }
            }
        }

        /// <summary>Switch games that point to the original to the new file - play time, cover etc. stay.</summary>
        private void UpdateGames(string original, string final)
        {
            api.MainView.UIDispatcher.Invoke(() =>
            {
                foreach (var g in api.Database.Games.Where(x => x.Roms != null && x.Roms.Count > 0).ToList())
                {
                    var changed = false;
                    foreach (var r in g.Roms)
                    {
                        var full = Expand(r.Path, g.InstallDirectory);
                        if (full == null) continue;
                        var hit = string.Equals(full, original, StringComparison.OrdinalIgnoreCase) ||
                                  full.StartsWith(original.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); // Wii U: rpx in the folder
                        if (!hit) continue;
                        var dir = Path.GetDirectoryName(final);
                        g.InstallDirectory = dir;
                        r.Path = "{InstallDir}\\" + Path.GetFileName(final);
                        changed = true;
                    }
                    if (changed)
                    {
                        g.IsInstalled = true;
                        api.Database.Games.Update(g);
                        rep.Line($"Formats: game '{g.Name}' now points to {Path.GetFileName(final)}");
                    }
                }
            });
        }

        private static string Expand(string rom, string installDir)
        {
            if (string.IsNullOrEmpty(rom)) return null;
            var p = rom.Replace("{InstallDir}", installDir ?? "");
            try { return Path.GetFullPath(p); } catch { return null; }
        }

        private void Notify(string text)
        {
            rep.Line(text);
            try { api.Notifications.Add(new NotificationMessage("consolehub-formats", text, NotificationType.Info)); } catch { }
        }
    }
}
