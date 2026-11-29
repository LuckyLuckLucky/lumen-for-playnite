using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace ConsoleHub
{
    /// <summary>
    /// P2b (owner 2026-11-29): downloads an emulator or tool from its OFFICIAL source (GitHub release / project server) on the
    /// user's PC, after the user confirmed it, unpacks it portable into the Lumen folder and applies Lumen's settings (EmuConfig).
    /// Licence check (notes\PUBLIC-RELEASE.md §9): DuckStation (CC-BY-NC-ND, no pre-configured packages) and Ryujinx stay
    /// "official page only". Never BIOS, firmware or keys. Never elevated, never Program Files. Lumen hosts nothing itself.
    /// </summary>
    internal static class EmuInstaller
    {
        internal class Recipe
        {
            public string Name, Kind, Repo, Pattern, Exe, Licence, Note, SubDir;
            public string[] Portable = new string[0];
            public Func<string> Target;
            public bool Auto => Kind != "page";
        }
        internal class Release { public string Url, Version, File, Sha256; public long Size; }

        // GitHub API shapes (Playnite's Newtonsoft serializer)
        private class GhAsset { public string name { get; set; } public string browser_download_url { get; set; } public long size { get; set; } public string digest { get; set; } public DateTime updated_at { get; set; } }
        private class GhRelease { public string tag_name { get; set; } public List<GhAsset> assets { get; set; } }

        public static bool Busy { get; private set; }
        /// <summary>Raised (any thread) after an emulator was installed – ConsoleHubCore queues a library scan.</summary>
        public static event Action<string> Installed;

        private const string Agent = "Lumen-for-Playnite";
        private static string EmuDir(string name) => Path.Combine(LumenPaths.Emulators, name);

        // name = emulator name in emulation.json (target folder = its InstallDir) or a tool
        internal static readonly List<Recipe> Recipes = new List<Recipe>
        {
            new Recipe { Name = "RetroArch", Kind = "retroarch", Exe = "retroarch.exe", Licence = "GPLv3 (some cores non-commercial)", Note = "Retro systems; cores come from the libretro buildbot" },
            new Recipe { Name = "Dolphin", Kind = "dolphin", Exe = "Dolphin.exe", Portable = new[] { "portable.txt" }, Licence = "GPLv2+" },
            new Recipe { Name = "Cemu", Kind = "github", Repo = "cemu-project/Cemu", Pattern = @"windows-x64\.zip$", Exe = "Cemu.exe", Portable = new[] { @"portable\" }, Licence = "MPL-2.0" },
            new Recipe { Name = "Azahar", Kind = "github", Repo = "azahar-emu/azahar", Pattern = @"^azahar-windows-msvc-[\d.]+\.zip$", Exe = "azahar.exe", Portable = new[] { @"user\" }, Licence = "GPLv2" },
            new Recipe { Name = "Ryujinx", Kind = "page", Licence = "MIT", Note = "Needs keys and firmware from your own Switch" },
            new Recipe { Name = "DuckStation", Kind = "page", Licence = "CC-BY-NC-ND", Note = "Its licence asks for the official download – set it up in DuckStation itself" },
            new Recipe { Name = "PCSX2", Kind = "github", Repo = "PCSX2/pcsx2", Pattern = @"windows-x64-Qt\.7z$", Exe = "pcsx2-qt.exe", Portable = new[] { "portable.txt" }, Licence = "GPLv3", Note = "Needs a BIOS from your own PS2" },
            new Recipe { Name = "RPCS3", Kind = "github", Repo = "RPCS3/rpcs3-binaries-win", Pattern = @"win64_msvc\.7z$", Exe = "rpcs3.exe", Licence = "GPLv2", Note = "Needs the PS3 firmware (free from Sony)" },
            new Recipe { Name = "shadPS4", Kind = "github", Repo = "shadps4-emu/shadPS4", Pattern = @"^shadps4-win64-sdl-.*\.zip$", Exe = "shadPS4.exe", Portable = new[] { @"user\" }, Licence = "GPLv2+", Note = "Young project – many games don't run yet" },
            new Recipe { Name = "PPSSPP", Kind = "github", Repo = "hrydgard/ppsspp", Pattern = @"Windows-x64\.zip$", Exe = "PPSSPPWindows64.exe", Portable = new[] { @"memstick\" }, Licence = "GPLv2+" },
            new Recipe { Name = "Vita3K", Kind = "github", Repo = "Vita3K/Vita3K", Pattern = @"^windows-latest\.zip$", Exe = "Vita3K.exe", Licence = "GPLv2", Note = "Needs the Vita firmware (free from Sony)" },
            new Recipe { Name = "xemu", Kind = "github", Repo = "xemu-project/xemu", Pattern = @"^xemu-[\d.]+-windows-x86_64\.zip$", Exe = "xemu.exe", Portable = new[] { "xemu.toml" }, Licence = "GPLv2", Note = "Needs BIOS files from your own Xbox" },
            new Recipe { Name = "Xenia Canary", Kind = "github", Repo = "xenia-canary/xenia-canary-releases", Pattern = @"^xenia_canary_windows.*\.zip$", Exe = "xenia_canary.exe", Portable = new[] { "portable.txt" }, Licence = "BSD-3-Clause" },
            new Recipe { Name = "Flycast", Kind = "github", Repo = "flyinghead/flycast", Pattern = @"^flycast-win64-.*\.zip$", Exe = "flycast.exe", Licence = "GPLv2", Note = "Dreamcast BIOS optional" },
            new Recipe { Name = "Ludusavi", Kind = "github", Repo = "mtkennerly/ludusavi", Pattern = @"-win64\.zip$", Exe = "ludusavi.exe", Licence = "MIT", Note = "Backs up PC game saves", Target = () => Path.GetDirectoryName(SaveBackup.Ludusavi) },
            new Recipe { Name = "ffmpeg", Kind = "github", Repo = "BtbN/FFmpeg-Builds", Pattern = @"^ffmpeg-master-latest-win64-gpl-shared\.zip$", Exe = "ffmpeg.exe", SubDir = "bin", Licence = "GPLv3 (BtbN build)", Note = "Makes game trailers smaller", Target = () => LumenPaths.Tool("ffmpeg") },
        };

        /// <summary>RetroArch cores for the systems in emulation.json (libretro buildbot, nightly).</summary>
        internal static readonly string[] Cores = { "mesen", "snes9x", "mgba", "gambatte", "genesis_plus_gx", "picodrive", "mupen64plus_next", "mednafen_pce_fast",
            "stella", "prosystem", "fbneo", "mame2003_plus", "mednafen_saturn", "handy", "mednafen_wswan", "mednafen_ngp", "mednafen_vb", "opera", "bluemsx", "fuse",
            "vice_x64sc", "puae", "dosbox_pure", "scummvm", "virtualjaguar", "pokemini", "neocd", "freeintv", "o2em", "melondsds", "sameboy" };

        public static Recipe Of(string name) => Recipes.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Install folder: the emulator's InstallDir from emulation.json, else Emulators\&lt;name&gt;; tools have their own.</summary>
        public static string TargetOf(Recipe r, string installDir = null)
        {
            if (r.Target != null) return r.Target();
            if (!string.IsNullOrWhiteSpace(installDir)) return LumenPaths.Expand(installDir);
            return EmuDir(r.Name);
        }

        public static bool IsInstalled(Recipe r, string dir) => !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, r.Exe ?? "-"));

        private static WebClient Web()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var w = new TimedWebClient { TimeoutMs = 60000 };
            w.Headers[HttpRequestHeader.UserAgent] = Agent;
            return w;
        }

        /// <summary>Finds the latest official build (network, call off the UI thread).</summary>
        public static Release Resolve(Recipe r)
        {
            using (var w = Web())
            {
                if (r.Kind == "github")
                {
                    w.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                    var rel = Serialization.FromJson<GhRelease>(w.DownloadString($"https://api.github.com/repos/{r.Repo}/releases/latest"));
                    var a = rel?.assets?.FirstOrDefault(x => Regex.IsMatch(x.name, r.Pattern, RegexOptions.IgnoreCase));
                    if (a == null) throw new Exception($"no matching file in the latest {r.Repo} release");
                    var rolling = Regex.IsMatch(rel.tag_name ?? "", @"^(latest|continuous|nightly|[0-9a-f]{7,40}|build-.*)$");
                    var sha = a.digest != null && a.digest.StartsWith("sha256:") ? a.digest.Substring(7) : null;
                    return new Release { Url = a.browser_download_url, File = a.name, Size = a.size, Sha256 = sha, Version = rolling ? rel.tag_name + "-" + a.updated_at.ToString("yyyyMMddHHmm") : rel.tag_name };
                }
                if (r.Kind == "dolphin")   // newest monthly release on the official server (dolphin-emu.org has no GitHub releases)
                {
                    for (var i = 0; i < 24; i++)
                    {
                        var v = DateTime.Now.AddMonths(-i).ToString("yyMM");
                        var u = $"https://dl.dolphin-emu.org/releases/{v}/dolphin-{v}-x64.7z";
                        var size = Head(u);
                        if (size >= 0) return new Release { Url = u, File = $"dolphin-{v}-x64.7z", Version = v, Size = size };
                    }
                    throw new Exception("no Dolphin release found");
                }
                if (r.Kind == "retroarch")   // newest stable on the official libretro buildbot
                {
                    var html = w.DownloadString("https://buildbot.libretro.com/stable/");
                    var v = Regex.Matches(html, @"href=""/stable/(\d+\.\d+\.\d+)/""").Cast<Match>().Select(m => m.Groups[1].Value)
                                 .OrderByDescending(x => new Version(x)).FirstOrDefault() ?? throw new Exception("no RetroArch stable version found");
                    var u = $"https://buildbot.libretro.com/stable/{v}/windows/x86_64/RetroArch.7z";
                    return new Release { Url = u, File = "RetroArch.7z", Version = v, Size = Math.Max(0, Head(u)) };
                }
            }
            throw new Exception(r.Name + " is installed from its official page only");
        }

        private static long Head(string url)
        {
            try
            {
                var q = (HttpWebRequest)WebRequest.Create(url); q.Method = "HEAD"; q.UserAgent = Agent; q.Timeout = 15000;
                using (var resp = (HttpWebResponse)q.GetResponse()) return resp.StatusCode == HttpStatusCode.OK ? resp.ContentLength : -1;
            }
            catch { return -1; }
        }

        /// <summary>Downloads, verifies, unpacks and sets up one emulator/tool. progress(text, 0..1 or -1). Blocking – run on a worker.</summary>
        public static void Install(Recipe r, string target, Action<string, double> progress, Reporter rep)
        {
            if (!r.Auto) throw new InvalidOperationException(r.Name + ": official page only");
            Busy = true;
            var temp = Path.Combine(LumenPaths.Emulators, "_downloads");
            try
            {
                progress?.Invoke(L.T("Looking for the latest version …"), -1);
                var rel = Resolve(r);
                Directory.CreateDirectory(temp);
                var file = Path.Combine(temp, rel.File);
                Download(rel.Url, file, rel.Size, p => progress?.Invoke(L.T($"Downloading {r.Name} {rel.Version}"), p));
                if (rel.Sha256 != null)
                {
                    progress?.Invoke(L.T("Checking the download …"), -1);
                    string got; using (var s = File.OpenRead(file)) using (var h = SHA256.Create()) got = BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
                    if (!string.Equals(got, rel.Sha256, StringComparison.OrdinalIgnoreCase)) throw new Exception("download damaged (SHA256 does not match) – try again");
                }
                progress?.Invoke(L.T("Unpacking …"), -1);
                var x = Path.Combine(temp, "x_" + Path.GetFileNameWithoutExtension(rel.File));
                if (Directory.Exists(x)) Directory.Delete(x, true);
                Directory.CreateDirectory(x);
                Extract(file, x);
                var src = x;
                var top = Directory.GetFileSystemEntries(x);
                if (top.Length == 1 && Directory.Exists(top[0])) src = top[0];   // single top folder
                if (r.SubDir != null && Directory.Exists(Path.Combine(src, r.SubDir))) src = Path.Combine(src, r.SubDir);
                CopyOver(src, target);   // overwrites program files only – the user's settings and saves stay
                foreach (var p in r.Portable)
                {
                    var pp = Path.Combine(target, p.TrimEnd('\\'));
                    if (p.EndsWith("\\")) Directory.CreateDirectory(pp); else if (!File.Exists(pp)) File.WriteAllText(pp, "");
                }
                File.WriteAllText(Path.Combine(target, ".installed-version"), rel.Version);
                try { Directory.Delete(x, true); File.Delete(file); } catch { }
                if (!File.Exists(Path.Combine(target, r.Exe))) throw new Exception(r.Exe + " missing after unpacking");
                rep?.Line($"Emulator installed: {r.Name} {rel.Version} -> {target} (from {new Uri(rel.Url).Host}{(rel.Sha256 != null ? ", SHA256 ok" : "")})");
                if (r.Name == "RetroArch") InstallCores(target, progress, rep);
                progress?.Invoke(L.T("Applying Lumen's settings …"), -1);
                EmuConfig.Apply(r.Name, target, rep);
                try { Installed?.Invoke(r.Name); } catch { }
            }
            finally { Busy = false; try { if (Directory.Exists(temp) && !Directory.EnumerateFileSystemEntries(temp).Any()) Directory.Delete(temp); } catch { } }
        }

        private static void InstallCores(string ra, Action<string, double> progress, Reporter rep)
        {
            var dir = Path.Combine(ra, "cores"); Directory.CreateDirectory(dir);
            var ok = 0;
            for (var i = 0; i < Cores.Length; i++)
            {
                var c = Cores[i];
                progress?.Invoke(L.T($"RetroArch cores {i + 1} of {Cores.Length}"), (double)i / Cores.Length);
                if (File.Exists(Path.Combine(dir, c + "_libretro.dll"))) { ok++; continue; }
                var zip = Path.Combine(dir, c + ".zip");
                try
                {
                    Download($"https://buildbot.libretro.com/nightly/windows/x86_64/latest/{c}_libretro.dll.zip", zip, 0, null);
                    using (var z = ZipFile.OpenRead(zip)) foreach (var e in z.Entries.Where(e => e.Name.EndsWith(".dll"))) e.ExtractToFile(Path.Combine(dir, e.Name), true);
                    ok++;
                }
                catch (Exception e) { rep?.Line($"RetroArch core {c} failed: {e.Message}"); }
                finally { try { File.Delete(zip); } catch { } }
            }
            rep?.Line($"RetroArch cores: {ok} of {Cores.Length}");
        }

        private static void Download(string url, string file, long size, Action<double> progress)
        {
            var q = (HttpWebRequest)WebRequest.Create(url);
            q.UserAgent = Agent; q.Timeout = 30000; q.ReadWriteTimeout = 60000; q.AllowAutoRedirect = true;
            using (var resp = q.GetResponse())
            using (var input = resp.GetResponseStream())
            using (var output = File.Create(file))
            {
                var total = resp.ContentLength > 0 ? resp.ContentLength : size;
                var buf = new byte[81920]; long done = 0; int n; var last = DateTime.MinValue;
                while ((n = input.Read(buf, 0, buf.Length)) > 0)
                {
                    output.Write(buf, 0, n); done += n;
                    if (progress != null && total > 0 && (DateTime.Now - last).TotalMilliseconds > 250) { last = DateTime.Now; progress((double)done / total); }
                }
                // N12: a cut connection must not install a truncated archive
                if (resp.ContentLength > 0 && done != resp.ContentLength) throw new IOException($"download incomplete ({done} of {resp.ContentLength} bytes)");
            }
        }

        private static void Extract(string archive, string to)
        {
            if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { ZipFile.ExtractToDirectory(archive, to); return; }
            // .7z: Windows' own tar (libarchive) reads 7-Zip archives – no extra tool
            var tar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
            var p = Process.Start(new ProcessStartInfo(tar, $"-xf \"{archive}\" -C \"{to}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true });
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(600000)) { try { p.Kill(); } catch { } throw new Exception("unpacking timed out"); }   // N12: never hang the worker
            var err = errTask.Result;
            if (p.ExitCode != 0) throw new Exception("unpacking failed: " + err.Trim());
        }

        private static void CopyOver(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var d in Directory.GetDirectories(src, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(dst, d.Substring(src.Length + 1)));
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories)) File.Copy(f, Path.Combine(dst, f.Substring(src.Length + 1)), true);
        }

        public static string Mb(long bytes) => bytes > 0 ? (bytes / 1048576.0).ToString(bytes < 10485760 ? "0.0" : "0") + " MB" : "?";
    }
}
