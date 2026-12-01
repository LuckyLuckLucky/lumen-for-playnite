using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ConsoleHub
{
    /// <summary>
    /// 1.5-3: per-emulator actions in Settings → More → Emulators → (emulator):
    ///  - "Open patches folder" – the emulator's own patch / mod / graphic-pack folder (shown only if it exists).
    ///  - "Clear shader cache" – moves the emulator's GENERATED shader cache to the Recycle Bin after a confirm.
    ///    Only real caches are listed below; shipped shaders, user post-processing shaders, Cemu's "transferable" cache,
    ///    saves and settings are never touched. Refused while one of the emulator's programs is running.
    /// </summary>
    internal static class EmuTools
    {
        /// <summary>Emulator → patch folder candidates (relative to its folder; first existing wins).</summary>
        private static readonly Dictionary<string, string[]> Patches = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "Dolphin", new[] { @"User\GameSettings" } },
            { "Cemu", new[] { @"portable\graphicPacks", "graphicPacks" } },
            { "RPCS3", new[] { "patches" } },
            { "Vita3K", new[] { "patch" } },
            { "PCSX2", new[] { "patches" } },
            { "Ryujinx", new[] { @"portable\mods" } },
            { "Azahar", new[] { @"user\load\mods" } },
            { "Xenia Canary", new[] { "patches" } },
        };

        /// <summary>Emulator → cache folders (relative, "*" = any one folder). The folder's contents are cleared, the folder itself stays.
        /// "dir|regex" = only files in dir whose name matches regex.</summary>
        private static readonly Dictionary<string, string[]> Caches = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "Dolphin", new[] { @"User\Cache\Shaders" } },
            { "Cemu", new[] { @"portable\shaderCache\precompiled", @"portable\shaderCache\driver", @"shaderCache\precompiled", @"shaderCache\driver" } },
            { "Azahar", new[] { @"user\shaders" } },
            { "PPSSPP", new[] { @"memstick\PSP\SYSTEM\CACHE" } },
            { "Vita3K", new[] { @"cache\shaders" } },
            { "RPCS3", new[] { @"cache\*\shaders_cache" } },
            { "Ryujinx", new[] { @"portable\games\*\cache\shader" } },
            { "Xenia Canary", new[] { @"cache\shaders" } },
            { "PCSX2", new[] { @"cache|shader|pipeline|program" } },
            { "DuckStation", new[] { @"cache|shader|pipeline|program" } },
        };

        internal static string PatchFolder(string emu, string dir)
        {
            if (!Patches.TryGetValue(emu, out var c)) return null;
            return c.Select(r => Path.Combine(dir, r)).FirstOrDefault(Directory.Exists);
        }

        internal class Cache { public List<string> Items = new List<string>(); public int Files; public long Bytes; }

        /// <summary>Top-level entries to recycle (files / sub folders of the cache folders) with total file count and size.</summary>
        internal static Cache CacheOf(string emu, string dir)
        {
            var c = new Cache();
            if (!Caches.TryGetValue(emu, out var specs)) return c;
            foreach (var spec in specs)
            {
                var parts = spec.Split('|');
                Regex filter = parts.Length > 1 ? new Regex(string.Join("|", parts.Skip(1)), RegexOptions.IgnoreCase) : null;
                foreach (var folder in Expand(dir, parts[0]))
                {
                    try
                    {
                        if (filter != null)
                        {
                            foreach (var f in Directory.GetFiles(folder).Where(f => filter.IsMatch(Path.GetFileName(f))))
                            { c.Items.Add(f); c.Files++; c.Bytes += new FileInfo(f).Length; }
                            continue;
                        }
                        foreach (var e in Directory.GetFileSystemEntries(folder))
                        {
                            c.Items.Add(e);
                            if (Directory.Exists(e)) foreach (var f in Directory.GetFiles(e, "*", SearchOption.AllDirectories)) { c.Files++; c.Bytes += new FileInfo(f).Length; }
                            else { c.Files++; c.Bytes += new FileInfo(e).Length; }
                        }
                    }
                    catch (Exception ex) { HubPanels.Rep?.Line($"Shader cache scan ({emu}): {ex.Message}"); }
                }
            }
            return c;
        }

        private static IEnumerable<string> Expand(string dir, string rel)
        {
            IEnumerable<string> cur = new[] { dir };
            foreach (var seg in rel.Split('\\'))
                cur = seg == "*" ? cur.SelectMany(d => { try { return Directory.GetDirectories(d); } catch { return new string[0]; } })
                                 : cur.Select(d => Path.Combine(d, seg)).Where(Directory.Exists);
            return cur.ToList();
        }

        /// <summary>Name of a running program from the emulator's folder, or null.</summary>
        internal static string Running(string dir)
        {
            try
            {
                foreach (var exe in Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly))
                {
                    var n = Path.GetFileNameWithoutExtension(exe);
                    if (Process.GetProcessesByName(n).Length > 0) return n;
                }
            }
            catch { }
            return null;
        }

        /// <summary>Moves the cache entries to the Recycle Bin. Returns the number of entries that could not be moved.</summary>
        internal static int Clear(string emu, Cache c)
        {
            var failed = 0;
            foreach (var e in c.Items)
            {
                try
                {
                    if (Directory.Exists(e)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(e, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    else if (File.Exists(e)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(e, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                }
                catch (Exception ex) { failed++; HubPanels.Rep?.Line($"Shader cache ({emu}): {Path.GetFileName(e)} not moved: {ex.Message}"); }
            }
            HubPanels.Rep?.Line($"Shader cache cleared ({emu}): {c.Files} files, {EmuInstaller.Mb(c.Bytes)} to the Recycle Bin{(failed > 0 ? $", {failed} entries failed" : "")}");
            return failed;
        }
    }
}
