using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace ConsoleHub
{
    /// <summary>
    /// Trailer (ExtraMetadata\games\&lt;id&gt;\Video*.mp4) im Hintergrund auf 720p / H.264 ~1,8 Mbit/s verkleinern.
    /// Ersetzt wird nur, wenn das Ergebnis mindestens 20 % kleiner ist; jede Datei wird nur einmal versucht (Liste "trailer-geprueft.txt").
    /// ffmpeg: C:\Emulation\Tools\ffmpeg.exe oder das von Free Download Manager.
    /// </summary>
    internal class TrailerCompressor
    {
        private readonly IPlayniteAPI api; private readonly Reporter rep; private readonly string ledger;
        public TrailerCompressor(IPlayniteAPI api, Reporter rep, string dataDir) { this.api = api; this.rep = rep; ledger = Path.Combine(dataDir, "trailer-geprueft.txt"); }

        /// <summary>ffmpeg: bevorzugt das vollständige von Extra Metadata Loader (libx264), sonst Tools-Ordner bzw. Free Download Manager.</summary>
        internal static string Ffmpeg()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            try
            {
                var pn = Path.Combine(local, "Playnite");
                if (Directory.Exists(pn))
                    foreach (var d in Directory.GetDirectories(pn, "ffmpeg*").OrderByDescending(x => x))
                    {
                        var f = Directory.GetFiles(d, "ffmpeg.exe", SearchOption.AllDirectories).FirstOrDefault();
                        if (f != null) return f;
                    }
            }
            catch { }
            foreach (var f in new[] { LumenPaths.Tool("ffmpeg.exe"), LumenPaths.Tool("ffmpeg", "ffmpeg.exe"), @"C:\Program Files\Softdeluxe\Free Download Manager\ffmpeg.exe" })
                if (File.Exists(f)) return f;
            return null;
        }

        /// <summary>Video-Codec-Argumente: libx264 wenn vorhanden, sonst Windows-Encoder (Media Foundation).</summary>
        internal static string VideoArgs(string ff) =>
            ff != null && ff.IndexOf("Free Download Manager", StringComparison.OrdinalIgnoreCase) < 0
                ? "-c:v libx264 -preset veryfast -crf 26 -maxrate 2400k -bufsize 4800k -pix_fmt yuv420p"
                : "-c:v h264_mf -b:v 1800k -maxrate 2400k";

        public void Run(CancellationToken stop)
        {
            var ff = Ffmpeg();
            if (ff == null) { rep.Line("Trailers: ffmpeg not found – no compression"); return; }
            var root = Path.Combine(api.Paths.ConfigurationPath, "ExtraMetadata", "games");
            if (!Directory.Exists(root)) return;
            var done = new HashSet<string>(File.Exists(ledger) ? File.ReadAllLines(ledger) : new string[0], StringComparer.OrdinalIgnoreCase);
            long saved = 0; int n = 0;
            foreach (var f in Directory.EnumerateFiles(root, "Video*.mp4", SearchOption.AllDirectories).ToList())
            {
                if (stop.IsCancellationRequested) break;
                var fi = new FileInfo(f);
                var key = f + "|" + fi.Length;
                if (done.Contains(key) || fi.Length < 8 * 1024 * 1024) continue;
                var tmp = f + ".klein.mp4";
                try
                {
                    var psi = new ProcessStartInfo(ff, $"-hide_banner -loglevel error -y -i \"{f}\" -vf \"scale=-2:'min(720,ih)'\" {VideoArgs(ff)} -c:a aac -b:a 128k -movflags +faststart \"{tmp}\"")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                    using (var p = Process.Start(psi))
                    {
                        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                        var err = p.StandardError.ReadToEndAsync();   // R7: never block forever on a hung ffmpeg
                        if (!p.WaitForExit(20 * 60 * 1000)) { try { p.Kill(); p.WaitForExit(5000); } catch { } try { File.Delete(tmp); } catch { } continue; }
                        if (p.ExitCode == 0 && File.Exists(tmp) && new FileInfo(tmp).Length > 512 * 1024 && new FileInfo(tmp).Length < fi.Length * 0.8)
                        {
                            var newLen = new FileInfo(tmp).Length;
                            File.Replace(tmp, f, null);   // R7: atomic - the original survives a crash
                            saved += fi.Length - newLen; n++;
                            key = f + "|" + newLen;
                        }
                    }
                }
                catch (Exception e) { rep.Line("Trailer skipped: " + Path.GetFileName(Path.GetDirectoryName(f)) + " – " + e.Message); }
                finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
                done.Add(key);
                try { File.WriteAllLines(ledger, done); } catch { }
            }
            if (n > 0) rep.Line($"Trailers compressed: {n} files, {saved / 1048576.0:0} MB saved");
        }
    }
}
