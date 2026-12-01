using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace ConsoleHub
{
    /// <summary>
    /// 1.5-1: BIOS / firmware checklist per system - read only, Lumen never ships, downloads, copies or moves these files.
    ///  - RetroArch systems: the file list, the optional flag and the md5 come from the core's own .info file on disk;
    ///    files are looked up in RetroArch's system_directory.
    ///  - Stand-alone emulators: presence only, in the folder the emulator itself is configured to use.
    /// md5 is only compared with the value the core info already has; a different md5 = "other version" (may still work).
    /// </summary>
    internal static class BiosCheck
    {
        internal enum State { NotNeeded, Ready, Missing, NotInstalled }
        internal class FileRow { public string Name, Where; public bool Optional, Present, OtherVersion, InGroup; }
        internal class Result { public string System, Emulator, Where, Doc, Note; public State State; public bool HasGames; public List<FileRow> Files = new List<FileRow>(); }

        // Playnite built-in RetroArch profile → core file name (custom profiles carry "-L ...\cores\<core>_libretro.dll" in their arguments)
        private static readonly Dictionary<string, string> Cores = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Mesen", "mesen" }, { "Snes9x", "snes9x" }, { "Mupen64Plus-Next", "mupen64plus_next" }, { "mGBA", "mgba" }, { "melonDS DS", "melondsds" },
            { "Beetle VB", "mednafen_vb" }, { "Genesis Plus GX", "genesis_plus_gx" }, { "PicoDrive", "picodrive" }, { "Beetle Saturn", "mednafen_saturn" },
            { "Beetle PCE Fast", "mednafen_pce_fast" }, { "Beetle NeoPop", "mednafen_ngp" }, { "NeoCD", "neocd" }, { "Beetle WonderSwan", "mednafen_wswan" },
            { "Stella", "stella" }, { "ProSystem", "prosystem" }, { "Handy", "handy" }, { "Virtual Jaguar", "virtualjaguar" }, { "Opera", "opera" },
            { "FinalBurn Neo", "fbneo" }, { "Mame 2003 Plus", "mame2003_plus" }, { "blueMSX", "bluemsx" }, { "Fuse", "fuse" }, { "VICE x64sc", "vice_x64sc" },
            { "PUAE", "puae" }, { "ScummVM", "scummvm" }, { "FreeIntv", "freeintv" }, { "SameBoy", "sameboy" }, { "DOS (DOSBox Pure)", "dosbox_pure" },
        };

        // Systems where one of several files is enough (the core info marks them all optional or all required); key = platform id
        private static readonly Dictionary<string, string[][]> AnyOf = new Dictionary<string, string[][]>(StringComparer.OrdinalIgnoreCase)
        {
            { "sega_cd", new[] { new[] { "bios_CD_U.bin", "bios_CD_E.bin", "bios_CD_J.bin" } } },
            { "sega_saturn", new[] { new[] { "sega_101.bin", "mpr-17933.bin" } } },
            { "3do", new[] { new[] { "panafz1.bin", "panafz10.bin", "panafz10-norsa.bin", "panafz10e-anvil.bin", "panafz10e-anvil-norsa.bin", "goldstar.bin", "sanyotry.bin", "panafz1j.bin", "panafz1j-norsa.bin" } } },
            { "snk_neogeo_cd", new[] { new[] { "neocd/neocd_f.rom", "neocd/neocd_sf.rom", "neocd/front-sp1.bin", "neocd/neocd_t.rom", "neocd/neocd_st.rom", "neocd/top-sp1.bin", "neocd/neocd_z.rom", "neocd/neocd_sz.rom", "neocd/uni-bioscd.rom" },
                                       new[] { "neocd/ng-lo.rom", "neocd/000-lo.lo" } } },
            { "commodore_amiga", new[] { new[] { "kick34005.A500", "kick37175.A500", "kick40068.A1200" } } },
            { "magnavox_odyssey_2", new[] { new[] { "o2rom.bin" } } },
        };

        private const string RaDoc = "docs.libretro.com/library/bios";
        private static readonly Dictionary<string, string> Docs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "PCSX2", "pcsx2.net/docs/setup/bios" }, { "RPCS3", "rpcs3.net/quickstart" }, { "xemu", "xemu.app/docs/required-files" }, { "Vita3K", "vita3k.org/quickstart.html" },
        };

        internal static List<Result> Run()
        {
            var list = new List<Result>();
            EmulationConfig cfg;
            try { cfg = Serialization.FromJson<EmulationConfig>(LumenPaths.ReadConfig("emulation.json")); }
            catch (Exception e) { HubPanels.Rep?.Line("BIOS check: emulation.json unreadable: " + e.Message); return list; }
            var root = LumenPaths.Expand(cfg.RomRoot ?? "");
            foreach (var s in cfg.Systems)
            {
                var emu = cfg.Emulators.FirstOrDefault(e => string.Equals(e.Name, s.Emulator, StringComparison.OrdinalIgnoreCase));
                var dir = LumenPaths.Expand(emu?.InstallDir ?? "");
                var r = new Result { System = s.Folder, Emulator = s.Emulator };
                try { var rd = Path.Combine(root, s.Folder); r.HasGames = Directory.Exists(rd) && Directory.EnumerateFileSystemEntries(rd).Any(); } catch { }
                try
                {
                    if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) r.State = State.NotInstalled;
                    else if (string.Equals(s.Emulator, "RetroArch", StringComparison.OrdinalIgnoreCase)) RetroArch(r, s, emu, dir);
                    else Standalone(r, s.Emulator, dir);
                }
                catch (Exception e) { r.Note = e.Message; r.State = State.Missing; }
                if (r.Doc == null && Docs.TryGetValue(s.Emulator ?? "", out var d)) r.Doc = d;
                list.Add(r);
            }
            return list;
        }

        // ---------------- RetroArch ----------------
        private static void RetroArch(Result r, SystemCfg s, EmuCfg emu, string dir)
        {
            var prof = emu.Profiles.FirstOrDefault(p => string.Equals(p.Custom ?? p.BuiltIn, s.Profile, StringComparison.OrdinalIgnoreCase));
            var m = Regex.Match(prof?.Args ?? "", @"cores[\\/](\w+)_libretro\.dll", RegexOptions.IgnoreCase);
            var core = m.Success ? m.Groups[1].Value : Cores.TryGetValue(s.Profile ?? "", out var c) ? c : null;
            r.Doc = RaDoc;
            var sys = SystemDir(dir); r.Where = sys;
            var info = core == null ? null : Path.Combine(dir, "info", core + "_libretro.info");
            if (info == null || !File.Exists(info)) { r.State = State.NotNeeded; r.Note = L.T("No core information on disk – cannot check"); return; }
            var t = File.ReadAllText(info);
            string V(string k) { var x = Regex.Match(t, "^" + Regex.Escape(k) + @"\s*=\s*""?([^""\r\n]*)""?", RegexOptions.Multiline); return x.Success ? x.Groups[1].Value.Trim() : null; }
            int.TryParse(V("firmware_count") ?? "0", out var n);
            var md5 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match x in Regex.Matches(V("notes") ?? "", @"\(!\)\s*([^|]+?)\s*\(md5\):\s*([0-9a-fA-F]{32})")) md5[x.Groups[1].Value.Trim()] = x.Groups[2].Value.ToLowerInvariant();
            AnyOf.TryGetValue(s.Platform ?? "", out var groups);
            for (var i = 0; i < n; i++)
            {
                var path = V($"firmware{i}_path"); if (string.IsNullOrEmpty(path)) continue;
                var f = new FileRow { Name = path, Optional = groups != null || V($"firmware{i}_opt") != "false", InGroup = groups != null && groups.Any(g => g.Contains(path, StringComparer.OrdinalIgnoreCase)) };
                var full = Path.Combine(sys, path.Replace('/', '\\'));
                f.Present = File.Exists(full) || Directory.Exists(full);
                if (f.Present && File.Exists(full) && md5.TryGetValue(path, out var want) && new FileInfo(full).Length < 64L << 20)
                    f.OtherVersion = Md5(full) != want;
                r.Files.Add(f);
            }
            Decide(r, groups);
        }

        private static string SystemDir(string dir)
        {
            var cfg = Path.Combine(dir, "retroarch.cfg"); string v = null;
            if (File.Exists(cfg))
            {
                var x = Regex.Match(File.ReadAllText(cfg), @"^system_directory\s*=\s*""([^""]*)""", RegexOptions.Multiline);
                if (x.Success) v = x.Groups[1].Value;
            }
            if (string.IsNullOrEmpty(v) || v == "default") return Path.Combine(dir, "system");
            if (v.StartsWith(":")) v = dir + v.Substring(1);
            return v;
        }

        /// <summary>Ready = every required file (or one of each any-of group) is there; nothing required at all = not needed.</summary>
        private static void Decide(Result r, string[][] groups)
        {
            var missing = new List<string>();
            if (groups != null)
                foreach (var g in groups)
                {
                    if (r.Files.Any(f => f.Present && g.Contains(f.Name, StringComparer.OrdinalIgnoreCase))) continue;
                    missing.Add(g.Length == 1 ? g[0] : L.T("one of: ") + string.Join(", ", g.Select(Path.GetFileName)));
                }
            missing.AddRange(r.Files.Where(f => !f.Optional && !f.Present).Select(f => f.Name));
            var required = groups != null || r.Files.Any(f => !f.Optional);
            r.State = !required ? State.NotNeeded : missing.Count == 0 ? State.Ready : State.Missing;
            if (missing.Count > 0) r.Note = L.T("Missing: ") + string.Join(" · ", missing);
        }

        // ---------------- stand-alone emulators ----------------
        private static void Standalone(Result r, string emu, string dir)
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            switch (emu)
            {
                case "DuckStation":
                {
                    var ini = File.Exists(Path.Combine(dir, "portable.txt")) ? Path.Combine(dir, "settings.ini")
                            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DuckStation", "settings.ini");
                    var b = IniValue(ini, "BIOS", "SearchDirectory");
                    var where = string.IsNullOrEmpty(b) ? Path.Combine(Path.GetDirectoryName(ini), "bios") : Path.IsPathRooted(b) ? b : Path.Combine(Path.GetDirectoryName(ini), b);
                    BySize(r, where, L.T("PS1 BIOS (any region, 512 KB)"), 512L << 10, 512L << 10);
                    break;
                }
                case "PCSX2":
                {
                    var b = IniValue(Path.Combine(dir, "inis", "PCSX2.ini"), "Folders", "Bios");
                    var where = string.IsNullOrEmpty(b) ? Path.Combine(dir, "bios") : Path.IsPathRooted(b) ? b : Path.Combine(dir, b);
                    BySize(r, where, L.T("PS2 BIOS (any region, 4 MB)"), 4L << 20, 8L << 20);
                    break;
                }
                case "RPCS3":
                    One(r, Path.Combine(dir, "dev_flash"), L.T("PS3 firmware (installed in RPCS3)"), File.Exists(Path.Combine(dir, "dev_flash", "vsh", "module", "vsh.self")));
                    break;
                case "Vita3K":
                {
                    var pref = YamlValue(Path.Combine(dir, "config.yml"), "pref-path");
                    if (string.IsNullOrEmpty(pref)) pref = dir;
                    One(r, pref, L.T("PS Vita firmware (installed in Vita3K)"), File.Exists(Path.Combine(pref, "vs0", "vsh", "shell", "shell.self")));
                    break;
                }
                case "xemu":
                {
                    var toml = Path.Combine(dir, "xemu.toml");
                    foreach (var k in new[] { "bootrom_path", "flashrom_path", "hdd_path" })
                    {
                        var p = TomlValue(toml, k);
                        r.Files.Add(new FileRow { Name = string.IsNullOrEmpty(p) ? k : Path.GetFileName(p), Where = p, Present = !string.IsNullOrEmpty(p) && File.Exists(p) });
                    }
                    r.Where = Path.GetDirectoryName(TomlValue(toml, "bootrom_path") ?? "") ?? dir;
                    Decide(r, null);
                    break;
                }
                case "Ryujinx":   // presence only - the key file is never opened
                {
                    var b = Directory.Exists(Path.Combine(dir, "portable")) ? Path.Combine(dir, "portable") : Path.Combine(appData, "Ryujinx");
                    var reg = Path.Combine(b, "bis", "system", "Contents", "registered");
                    r.Files.Add(new FileRow { Name = L.T("Keys from your own Switch (prod.keys)"), Present = File.Exists(Path.Combine(b, "system", "prod.keys")) });
                    r.Files.Add(new FileRow { Name = L.T("Switch firmware (installed in Ryujinx)"), Present = Directory.Exists(reg) && Directory.EnumerateFileSystemEntries(reg).Any() });
                    r.Where = b;
                    Decide(r, null);
                    break;
                }
                case "Flycast":
                {
                    var data = File.Exists(Path.Combine(dir, "portable.txt")) ? Path.Combine(dir, "data") : Path.Combine(appData, "flycast", "data");
                    r.Files.Add(new FileRow { Name = "dc_boot.bin", Optional = true, Present = File.Exists(Path.Combine(data, "dc_boot.bin")) || File.Exists(Path.Combine(data, "dc", "dc_boot.bin")) });
                    r.Files.Add(new FileRow { Name = "dc_flash.bin", Optional = true, Present = File.Exists(Path.Combine(data, "dc_flash.bin")) || File.Exists(Path.Combine(data, "dc", "dc_flash.bin")) });
                    r.Where = data; r.Note = L.T("Works without a BIOS (built-in replacement)");
                    r.State = State.NotNeeded;
                    break;
                }
                default:
                    r.State = State.NotNeeded;
                    break;
            }
        }

        private static void One(Result r, string where, string name, bool present)
        {
            r.Where = where;
            r.Files.Add(new FileRow { Name = name, Present = present });
            Decide(r, null);
        }

        /// <summary>BIOS dumps are recognised by size (names differ per region and dump).</summary>
        private static void BySize(Result r, string where, string name, long min, long max)
        {
            r.Where = where;
            var hit = Directory.Exists(where) ? Directory.EnumerateFiles(where).FirstOrDefault(f => { var l = new FileInfo(f).Length; return l >= min && l <= max; }) : null;
            r.Files.Add(new FileRow { Name = hit != null ? name + " – " + Path.GetFileName(hit) : name, Present = hit != null });
            Decide(r, null);
        }

        private static string Md5(string f)
        {
            using (var m = MD5.Create()) using (var s = File.OpenRead(f)) return string.Concat(m.ComputeHash(s).Select(b => b.ToString("x2")));
        }

        private static string IniValue(string file, string section, string key)
        {
            if (!File.Exists(file)) return null;
            var inSec = false;
            foreach (var raw in File.ReadLines(file))
            {
                var l = raw.Trim();
                if (l.StartsWith("[")) { inSec = string.Equals(l.Trim('[', ']'), section, StringComparison.OrdinalIgnoreCase); continue; }
                var eq = l.IndexOf('=');
                if (inSec && eq > 0 && string.Equals(l.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase)) return l.Substring(eq + 1).Trim();
            }
            return null;
        }

        private static string YamlValue(string file, string key)
        {
            if (!File.Exists(file)) return null;
            var x = Regex.Match(File.ReadAllText(file), "^" + Regex.Escape(key) + @":\s*(.+?)\s*$", RegexOptions.Multiline);
            return x.Success ? x.Groups[1].Value.Trim('\'', '"') : null;
        }

        private static string TomlValue(string file, string key)
        {
            if (!File.Exists(file)) return null;
            var x = Regex.Match(File.ReadAllText(file), "^" + Regex.Escape(key) + @"\s*=\s*['""]([^'""]*)['""]", RegexOptions.Multiline);
            return x.Success ? x.Groups[1].Value : null;
        }

        // ---------------- UI (Status → BIOS & firmware) ----------------
        internal static string StateText(Result r) =>
            r.State == State.Ready ? L.T("ready") : r.State == State.Missing ? L.T("missing") : r.State == State.NotInstalled ? L.T("emulator not installed") : L.T("not needed");

        /// <summary>One row per system (systems with games first); Ⓐ = the files of that system. back = show the calling page again.</summary>
        internal static void Show(List<Result> all, Action back, string focus = null)
        {
            var items = new List<OverlayItem>();
            foreach (var grp in new[] { true, false })
            {
                var rows = all.Where(r => r.HasGames == grp).OrderBy(r => r.State == State.Missing ? 0 : r.State == State.Ready ? 1 : 2).ThenBy(r => r.System).ToList();
                if (rows.Count == 0) continue;
                items.Add(OverlayItem.H(grp ? L.T("Systems with games") : L.T("Systems without games yet")));
                foreach (var r in rows)
                {
                    var me = r;
                    items.Add(new OverlayItem
                    {
                        Icon = r.State == State.Missing ? "" : r.State == State.Ready ? "" : "",
                        Text = r.System, Value = StateText(r), Sub = r.Emulator + (r.Note != null ? " · " + r.Note : ""),
                        ValueBrush = r.State == State.Missing ? (r.HasGames ? HubOverlay.WarnBrush : HubOverlay.DimBrush) : r.State == State.Ready ? HubOverlay.GoodBrush : HubOverlay.DimBrush,
                        Invoke = () => Files(me, () => Show(all, back, me.System)),
                    });
                }
            }
            HubOverlay.Show(L.T("BIOS & firmware"), items, OverlayLayout.Full, L.T("Only checked – Lumen never includes or downloads BIOS files, firmware or keys"), L.T("Ⓐ Files   Ⓑ Back"),
                            () => { if (HubOverlay.LastCloseByBack) back?.Invoke(); }, focus != null ? items.FindIndex(i => !i.Header && i.Text == focus) : items.FindIndex(i => !i.Header));
        }

        private static void Files(Result r, Action back)
        {
            var items = new List<OverlayItem>();
            if (r.Files.Count == 0) items.Add(new OverlayItem { Icon = "", Text = StateText(r), Sub = r.Note, Invoke = () => HubSound.Play("edge", 0.4) });
            foreach (var f in r.Files.OrderBy(f => f.Optional && !f.InGroup).ThenBy(f => f.Present))
                items.Add(new OverlayItem
                {
                    Icon = f.Present ? "" : "", Text = f.Name,
                    Value = !f.Present ? L.T("missing") : f.OtherVersion ? L.T("other version") : L.T("found"),
                    Sub = (f.InGroup ? L.T("one of these is needed") : f.Optional ? L.T("optional") : L.T("required")) + (f.OtherVersion ? " · " + L.T("checksum differs from the core's list – may still work") : ""),
                    ValueBrush = !f.Present ? (f.Optional && !f.InGroup ? HubOverlay.DimBrush : HubOverlay.WarnBrush) : f.OtherVersion ? HubOverlay.WarnBrush : HubOverlay.GoodBrush,
                    Invoke = () => HubSound.Play("edge", 0.4),
                });
            var sub = string.Join("  ·  ", new[] { r.Emulator, r.Where != null ? L.T("Folder: ") + r.Where : null, r.Doc != null ? L.T("Help: ") + r.Doc : null }.Where(x => x != null));
            HubOverlay.Show(r.System, items, OverlayLayout.Full, sub, L.T("Ⓑ Back"), () => { if (HubOverlay.LastCloseByBack) back?.Invoke(); }, 0);
        }
    }
}
