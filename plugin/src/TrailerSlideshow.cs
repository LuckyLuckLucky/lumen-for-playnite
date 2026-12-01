using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ConsoleHub
{
    /// <summary>
    /// Guaranteed trailer for every game without video: a short, silent clip (approx. 12–16 s, 854x480, mostly under 1 MB)
    /// from gameplay screenshot, title image (libretro) as well as cover and background - with slow zoom and cross-fades.
    /// Real trailers (Steam/YouTube) take precedence; an image clip is replaced as soon as a real one is found.
    /// </summary>
    internal class TrailerSlideshow
    {
        private readonly IPlayniteAPI api; private readonly Reporter rep; private readonly CoverFinder covers; private readonly string listFile;
        public TrailerSlideshow(IPlayniteAPI api, Reporter rep, CoverFinder covers, string dataDir)
        { this.api = api; this.rep = rep; this.covers = covers; listFile = Path.Combine(dataDir, "trailer-bilderclip.txt"); }

        /// <summary>Games whose trailer is only an image clip (for later real trailers).</summary>
        public static HashSet<string> Generated(string dataDir)
        {
            var f = Path.Combine(dataDir, "trailer-bilderclip.txt");
            return new HashSet<string>(File.Exists(f) ? File.ReadAllLines(f) : new string[0]);
        }

        /// <summary>1.3 (L-6): the game got a real trailer - drop it from the image-clip list.</summary>
        public static void Forget(string dataDir, string gameId)
        {
            var f = Path.Combine(dataDir, "trailer-bilderclip.txt");
            try { if (File.Exists(f)) File.WriteAllLines(f, File.ReadAllLines(f).Where(l => l.Trim() != gameId)); } catch { }
        }

        internal static bool MoreLeft;

        public void Run(System.Threading.CancellationToken stop = default(System.Threading.CancellationToken))
        {
            var ff = TrailerCompressor.Ffmpeg();
            if (ff == null || ff.IndexOf("Free Download Manager", StringComparison.OrdinalIgnoreCase) >= 0) { rep.Line("Image trailers: ffmpeg with libx264 missing"); return; }
            int n = 0;
            MoreLeft = false;
            var budget = System.Diagnostics.Stopwatch.StartNew();   // 1.3 (L-2): at most 20 min per run, the next run continues
            foreach (var g in api.Database.Games.Where(x => x.IsInstalled && !x.Hidden && !(x.Platforms?.Any(p => p.Name == "Apps") ?? false) && !(x.GameId ?? "").StartsWith(Apps.GameIdPrefix)).ToList())
            {
                if (stop.IsCancellationRequested) break;   // 1.2: Playnite exit
                var dir = Path.Combine(api.Paths.ConfigurationPath, "ExtraMetadata", "games", g.Id.ToString());
                if (File.Exists(Path.Combine(dir, "VideoTrailer.mp4")) || File.Exists(Path.Combine(dir, "VideoMicrotrailer.mp4"))) continue;
                if (budget.Elapsed > TimeSpan.FromMinutes(20)) { MoreLeft = true; break; }
                try { if (Make(g, ff, dir)) { n++; File.AppendAllText(listFile, g.Id + Environment.NewLine); } }
                catch (Exception e) { rep.Line($"Image trailer {g.Name}: {e.Message}"); }
            }
            if (n > 0 || MoreLeft) rep.Line($"Image trailers created: {n} games" + (MoreLeft ? " – time budget used, the rest continues in the next run" : ""));
        }

        private bool Make(Game g, string ff, string dir)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "consolehub_clip_" + g.Id.ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                var imgs = new List<string>();
                // order: title image, gameplay, cover, background (whatever exists)
                if (CoverFinder.SystemOf(g) != null)
                {
                    var t = covers.DownloadTo(g, "Named_Titles", Path.Combine(tmp, "1.png")); if (t != null) imgs.Add(t);
                    var s = covers.DownloadTo(g, "Named_Snaps", Path.Combine(tmp, "2.png")); if (s != null) imgs.Add(s);
                }
                foreach (var p in new[] { g.CoverImage, g.BackgroundImage })
                {
                    if (string.IsNullOrEmpty(p)) continue;
                    string full = null; try { full = api.Database.GetFullFilePath(p); } catch { }
                    if (full != null && File.Exists(full) && !imgs.Contains(full)) imgs.Add(full);
                }
                if (imgs.Count == 0) return false;
                if (imgs.Count == 1) imgs.Add(imgs[0]);

                const double per = 4.0, fade = 0.7; const int fps = 25;
                var args = new StringBuilder("-hide_banner -loglevel error -y ");
                foreach (var i in imgs) args.Append($"-loop 1 -t {per.ToString(CultureInfo.InvariantCulture)} -i \"{i}\" ");
                var f = new StringBuilder();
                for (int i = 0; i < imgs.Count; i++)
                {
                    // small (pixel art) -> scale up sharply; fit, dark border; slow zoom (alternating in/out)
                    var zoom = i % 2 == 0 ? "1+0.0012*on" : "1.11-0.0012*on";
                    f.Append($"[{i}:v]scale=854:480:force_original_aspect_ratio=decrease:flags=neighbor,pad=854:480:(ow-iw)/2:(oh-ih)/2:color=0x0b0b10,setsar=1,format=yuv420p," +
                             $"zoompan=z='{zoom}':x='iw/2-(iw/zoom/2)':y='ih/2-(ih/zoom/2)':d={(int)(per * fps)}:s=854x480:fps={fps}[v{i}];");
                }
                var last = "v0"; double off = per - fade;
                for (int i = 1; i < imgs.Count; i++)
                {
                    var o = i == imgs.Count - 1 ? "out" : "x" + i;
                    f.Append($"[{last}][v{i}]xfade=transition=fade:duration={fade.ToString(CultureInfo.InvariantCulture)}:offset={off.ToString(CultureInfo.InvariantCulture)}[{o}];");
                    last = o; off += per - fade;
                }
                var target = Path.Combine(dir, "VideoTrailer.mp4");
                Directory.CreateDirectory(dir);
                var outTmp = Path.Combine(tmp, "clip.mp4");
                args.Append($"-filter_complex \"{f.ToString().TrimEnd(';')}\" -map \"[out]\" -an -c:v libx264 -preset veryfast -crf 34 -tune stillimage -pix_fmt yuv420p -movflags +faststart \"{outTmp}\"");
                var psi = new ProcessStartInfo(ff, args.ToString()) { UseShellExecute = false, CreateNoWindow = true };
                using (var p = Process.Start(psi))
                {
                    try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                    if (!p.WaitForExit(120000)) { try { p.Kill(); p.WaitForExit(5000); } catch { } return false; }   // 1.2: let ffmpeg release the temp files
                    if (p.ExitCode != 0 || !File.Exists(outTmp) || new FileInfo(outTmp).Length < 20 * 1024) return false;
                }
                // 1.2: a real trailer may have arrived during the encode - never overwrite it
                if (File.Exists(target) || File.Exists(Path.Combine(dir, "VideoMicrotrailer.mp4"))) return false;
                File.Copy(outTmp, target, false);
                rep.Line($"Image trailer created: {g.Name} ({imgs.Count} images, {new FileInfo(target).Length / 1024} KB)");
                return true;
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }
    }
}

