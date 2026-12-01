using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ConsoleHub
{
    /// <summary>
    /// 1.4-10 (RL E1): system health for games - read only, nothing is changed or installed.
    ///  - VC++ 2015–2022 runtime (x64 / x86) present and recent enough (14.40+; older ones crash games built with newer toolsets)
    ///  - Vulkan loader (vulkan-1.dll) present
    ///  - installed PC games that bundle an older msvcp140 / vcruntime140 than the system copy (classic 0xC0000139 "entry point not found")
    ///  - game exit codes 0xC0000139 / 0xC0000135 → a hint toast after the game ends
    /// </summary>
    internal static class HealthCheck
    {
        internal class Finding { public string Icon, Text, Value, Sub; public bool Warn; }

        private static readonly Version MinRuntime = new Version(14, 40);
        private static readonly string[] RuntimeDlls = { "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll" };
        // the plugin is 32-bit: System32 is redirected to SysWOW64, Sysnative reaches the real 64-bit folder
        private static string Sys64 => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.Is64BitProcess ? "System32" : "Sysnative");
        private static string Sys32 => Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);

        internal static List<Finding> Run(IEnumerable<Game> games)
        {
            var r = new List<Finding>();
            var sys = new Dictionary<string, Version>(StringComparer.OrdinalIgnoreCase);   // "x64|msvcp140.dll" -> version
            foreach (var arch in new[] { "x64", "x86" })
            {
                var dir = arch == "x64" ? Sys64 : Sys32;
                if (arch == "x64" && !Environment.Is64BitOperatingSystem) continue;
                var v = FileVersion(Path.Combine(dir, "msvcp140.dll"));
                foreach (var d in RuntimeDlls) { var dv = FileVersion(Path.Combine(dir, d)); if (dv != null) sys[arch + "|" + d] = dv; }
                if (v == null)
                    r.Add(new Finding { Icon = "", Warn = true, Text = L.T($"Visual C++ runtime ({arch}) missing"), Sub = L.T("Many games and emulators need it – install the Visual C++ 2015–2022 Redistributable from Microsoft") });
                else if (v < MinRuntime)
                    r.Add(new Finding { Icon = "", Warn = true, Text = L.T($"Visual C++ runtime ({arch}) is old"), Value = Short(v), Sub = L.T("Newer games can crash at start – update the Visual C++ 2015–2022 Redistributable from Microsoft") });
                else
                    r.Add(new Finding { Icon = "", Text = L.T($"Visual C++ runtime ({arch})"), Value = Short(v) });
            }
            var vk = File.Exists(Path.Combine(Sys64, "vulkan-1.dll")) || File.Exists(Path.Combine(Sys32, "vulkan-1.dll"));
            r.Add(vk ? new Finding { Icon = "", Text = L.T("Vulkan"), Value = L.T("present") }
                     : new Finding { Icon = "", Warn = true, Text = L.T("Vulkan missing"), Sub = L.T("Games and emulators using Vulkan will not start – update the graphics driver") });

            // PC games bundling older runtime DLLs than the system (only a hint: game files are never touched)
            var bundled = new List<string>();
            foreach (var g in games)
            {
                try
                {
                    if (Duplicates.Console(g) != "PC" || string.IsNullOrEmpty(g.InstallDirectory) || !Directory.Exists(g.InstallDirectory)) continue;
                    foreach (var f in Find(g.InstallDirectory, 3))
                    {
                        var arch = Arch(f); if (arch == null) continue;
                        var name = Path.GetFileName(f);
                        if (!sys.TryGetValue(arch + "|" + name, out var sv)) continue;
                        var bv = FileVersion(f);
                        if (bv != null && bv.Major == 14 && bv < sv && bv < MinRuntime) { bundled.Add($"{g.Name}: {name} {Short(bv)} ({arch})"); break; }
                    }
                }
                catch { }
            }
            if (bundled.Count > 0)
                r.Add(new Finding
                {
                    Icon = "", Warn = true, Text = L.T("Games with old bundled runtime DLLs"), Value = bundled.Count.ToString(),
                    Sub = L.T("If one of them does not start (\"entry point not found\"), the old msvcp140/vcruntime140 in its folder is the usual cause: ") + string.Join(" · ", bundled.Take(4)) + (bundled.Count > 4 ? " …" : "")
                });
            Last = r;
            return r;
        }

        internal static List<Finding> Last;

        // ---------- exit codes ----------
        /// <summary>Watch the started process; a Windows loader error code gives a hint toast (the game itself is not touched).</summary>
        internal static void WatchExit(int pid, Game g)
        {
            if (pid <= 0 || g == null) return;
            try
            {
                var p = Process.GetProcessById(pid);
                p.EnableRaisingEvents = true;
                var name = g.Name;
                p.Exited += (s, e) =>
                {
                    int code; try { code = p.ExitCode; } catch { return; } finally { }
                    var hint = Hint(code);
                    try { p.Dispose(); } catch { }
                    if (hint == null) return;
                    HubPanels.Rep?.Line($"Game ended with {Hex(code)}: {name} – {hint}");
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => Toast.Info(L.T("Game did not start"), name + " · " + hint, "")));
                };
            }
            catch { }
        }

        internal static string Hint(int code)
        {
            switch ((uint)code)
            {
                case 0xC0000139: return L.T("entry point not found – usually an old msvcp140/vcruntime140 in the game folder or an old Visual C++ runtime");
                case 0xC0000135: return L.T("a DLL is missing – often the Visual C++ runtime or DirectX");
                case 0xC000007B: return L.T("32/64-bit DLL mix-up – a DLL in the game folder does not match the game");
                default: return null;
            }
        }
        private static string Hex(int code) => "0x" + ((uint)code).ToString("X8");

        // ---------- helpers ----------
        private static IEnumerable<string> Find(string root, int depth)
        {
            var stack = new Stack<Tuple<string, int>>(); stack.Push(Tuple.Create(root, 0));
            var seen = 0;
            while (stack.Count > 0 && seen < 4000)
            {
                var cur = stack.Pop(); seen++;
                string[] files = null, dirs = null;
                try { files = Directory.GetFiles(cur.Item1, "*.dll"); } catch { }
                if (files != null) foreach (var f in files) if (RuntimeDlls.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)) yield return f;
                if (cur.Item2 >= depth) continue;
                try { dirs = Directory.GetDirectories(cur.Item1); } catch { }
                if (dirs != null) foreach (var d in dirs) stack.Push(Tuple.Create(d, cur.Item2 + 1));
            }
        }

        private static Version FileVersion(string f)
        {
            try
            {
                if (!File.Exists(f)) return null;
                var vi = FileVersionInfo.GetVersionInfo(f);
                return new Version(vi.FileMajorPart, vi.FileMinorPart, vi.FileBuildPart, vi.FilePrivatePart);
            }
            catch { return null; }
        }
        private static string Short(Version v) => $"{v.Major}.{v.Minor}.{v.Build}";

        /// <summary>PE machine of a DLL: x64 / x86, null when unreadable.</summary>
        private static string Arch(string f)
        {
            try
            {
                using (var s = File.OpenRead(f)) using (var b = new BinaryReader(s))
                {
                    s.Position = 0x3C; var pe = b.ReadInt32(); if (pe <= 0 || pe > 4096) return null;
                    s.Position = pe; if (b.ReadUInt32() != 0x00004550) return null;
                    var m = b.ReadUInt16();
                    return m == 0x8664 ? "x64" : m == 0x014C ? "x86" : null;
                }
            }
            catch { return null; }
        }
    }
}
