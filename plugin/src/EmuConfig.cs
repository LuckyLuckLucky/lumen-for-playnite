using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace ConsoleHub
{
    /// <summary>
    /// P2b: Lumen's console settings for an emulator (port of scripts\configure-emulators.ps1, without the owner's GPU name):
    /// fullscreen, no exit/update/welcome prompts, controller (Xbox layout / SDL), BIOS folder in the Lumen folder, game folders,
    /// a balanced resolution. Only the keys listed here are set; every file is backed up once as "*.lumen-backup" before Lumen
    /// changes it (Restore puts them back). DuckStation is never configured (its licence counts pre-made settings as a modification).
    /// </summary>
    internal static class EmuConfig
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false);
        public const string BackupExt = ".lumen-backup";

        /// <summary>Emulators Lumen has a preset for (others are only installed).</summary>
        public static readonly string[] Supported = { "RetroArch", "Dolphin", "Cemu", "Azahar", "PCSX2", "RPCS3", "PPSSPP", "Vita3K", "xemu", "Xenia Canary", "Flycast" };
        public static bool Has(string name) => Supported.Contains(name, StringComparer.OrdinalIgnoreCase);

        private static readonly List<string> touched = new List<string>();

        public static void Apply(string name, string dir, Reporter rep)
        {
            if (!Has(name) || !Directory.Exists(dir)) return;
            touched.Clear();
            var bios = LumenPaths.Bios;
            try { EnsureBiosFolders(); } catch (Exception e) { rep?.Line("BIOS folders: " + e.Message); }
            var roms = RomDirs(name);
            string Rom(int i) => roms.Count > i ? roms[i] : "";
            var notes = new List<string>();
            switch (name)
            {
                case "Dolphin":
                {
                    var c = Path.Combine(dir, "User", "Config");
                    Ini(Path.Combine(c, "Dolphin.ini"), "General", D("ISOPaths", roms.Count.ToString(), "ISOPath0", Rom(0), "ISOPath1", Rom(1), "RecursiveISOPaths", "True"));
                    Ini(Path.Combine(c, "Dolphin.ini"), "Interface", D("ConfirmStop", "False", "UsePanicHandlers", "False", "PauseOnFocusLost", "False"));
                    Ini(Path.Combine(c, "Dolphin.ini"), "Display", D("Fullscreen", "True"));
                    Ini(Path.Combine(c, "Dolphin.ini"), "Analytics", D("Enabled", "False", "PermissionAsked", "True"));
                    Ini(Path.Combine(c, "Dolphin.ini"), "AutoUpdate", D("UpdateTrack", ""));
                    Ini(Path.Combine(c, "GFX.ini"), "Settings", D("InternalResolution", "3", "ShaderCompilationMode", "2", "WaitForShadersBeforeStarting", "True"));
                    Ini(Path.Combine(c, "GFX.ini"), "Hardware", D("VSync", "True"));
                    Ini(Path.Combine(c, "GCPadNew.ini"), "GCPad1", D("Device", "XInput/0/Gamepad",
                        "Buttons/A", "`Button A`", "Buttons/B", "`Button B`", "Buttons/X", "`Button X`", "Buttons/Y", "`Button Y`", "Buttons/Z", "`Shoulder R`", "Buttons/Start", "Start",
                        "Main Stick/Up", "`Left Y+`", "Main Stick/Down", "`Left Y-`", "Main Stick/Left", "`Left X-`", "Main Stick/Right", "`Left X+`", "Main Stick/Modifier", "`Thumb L`",
                        "Main Stick/Calibration", "100.00 141.42 100.00 141.42 100.00 141.42 100.00 141.42",
                        "C-Stick/Up", "`Right Y+`", "C-Stick/Down", "`Right Y-`", "C-Stick/Left", "`Right X-`", "C-Stick/Right", "`Right X+`",
                        "C-Stick/Calibration", "100.00 141.42 100.00 141.42 100.00 141.42 100.00 141.42",
                        "Triggers/L", "`Trigger L`", "Triggers/R", "`Trigger R`", "Triggers/L-Analog", "`Trigger L`", "Triggers/R-Analog", "`Trigger R`",
                        "D-Pad/Up", "`Pad N`", "D-Pad/Down", "`Pad S`", "D-Pad/Left", "`Pad W`", "D-Pad/Right", "`Pad E`", "Rumble/Motor", "`Motor L` | `Motor R`"));
                    Ini(Path.Combine(c, "WiimoteNew.ini"), "Wiimote1", D("Source", "1", "Device", "XInput/0/Gamepad", "Extension", "Nunchuk",
                        "Buttons/A", "`Button A`", "Buttons/B", "`Trigger R`", "Buttons/1", "`Button X`", "Buttons/2", "`Button Y`", "Buttons/-", "Back", "Buttons/+", "Start", "Buttons/Home", "`Thumb R`",
                        "D-Pad/Up", "`Pad N`", "D-Pad/Down", "`Pad S`", "D-Pad/Left", "`Pad W`", "D-Pad/Right", "`Pad E`",
                        "IR/Up", "`Right Y+`", "IR/Down", "`Right Y-`", "IR/Left", "`Right X-`", "IR/Right", "`Right X+`",
                        "Shake/X", "`Shoulder R`", "Shake/Y", "`Shoulder R`", "Shake/Z", "`Shoulder R`",
                        "Nunchuk/Buttons/C", "`Shoulder L`", "Nunchuk/Buttons/Z", "`Trigger L`",
                        "Nunchuk/Stick/Up", "`Left Y+`", "Nunchuk/Stick/Down", "`Left Y-`", "Nunchuk/Stick/Left", "`Left X-`", "Nunchuk/Stick/Right", "`Left X+`",
                        "Nunchuk/Shake/X", "`Thumb L`", "Nunchuk/Shake/Y", "`Thumb L`", "Nunchuk/Shake/Z", "`Thumb L`", "Rumble/Motor", "`Motor L` | `Motor R`"));
                    Ini(Path.Combine(c, "WiimoteNew.ini"), "BalanceBoard", D("Source", "0"));
                    break;
                }
                case "PCSX2":   // portable.txt → inis\ next to the exe
                {
                    var f = Path.Combine(dir, "inis", "PCSX2.ini");
                    Ini(f, "UI", D("StartFullscreen", "true", "ConfirmShutdown", "false", "PauseOnFocusLoss", "false", "HideMouseCursor", "true", "SetupWizardIncomplete", "false", "DoubleClickTogglesFullscreen", "false"));
                    Ini(f, "Folders", D("Bios", Path.Combine(bios, "PS2")));
                    Ini(f, "EmuCore/GS", D("Renderer", "-1", "upscale_multiplier", "2"));
                    Ini(f, "AutoUpdater", D("CheckAtStartup", "false"));
                    Ini(f, "InputSources", D("SDL", "true", "XInput", "false", "Keyboard", "true", "Mouse", "true"));
                    Ini(f, "Pad1", D("Type", "DualShock2", "Up", "SDL-0/DPadUp", "Right", "SDL-0/DPadRight", "Down", "SDL-0/DPadDown", "Left", "SDL-0/DPadLeft",
                        "Triangle", "SDL-0/FaceNorth", "Circle", "SDL-0/FaceEast", "Cross", "SDL-0/FaceSouth", "Square", "SDL-0/FaceWest",
                        "Select", "SDL-0/Back", "Start", "SDL-0/Start", "L1", "SDL-0/LeftShoulder", "L2", "SDL-0/+LeftTrigger", "R1", "SDL-0/RightShoulder", "R2", "SDL-0/+RightTrigger",
                        "L3", "SDL-0/LeftStick", "R3", "SDL-0/RightStick", "Analog", "SDL-0/Guide",
                        "LUp", "SDL-0/-LeftY", "LRight", "SDL-0/+LeftX", "LDown", "SDL-0/+LeftY", "LLeft", "SDL-0/-LeftX",
                        "RUp", "SDL-0/-RightY", "RRight", "SDL-0/+RightX", "RDown", "SDL-0/+RightY", "RLeft", "SDL-0/-RightX",
                        "LargeMotor", "SDL-0/LargeMotor", "SmallMotor", "SDL-0/SmallMotor"));
                    break;
                }
                case "RPCS3":
                {
                    var y = Path.Combine(dir, "config", "config.yml");
                    if (File.Exists(y)) { Yaml(y, "Start games in fullscreen mode", "true"); Yaml(y, "Exit RPCS3 when process finishes", "true"); }
                    else { Write(y, "Miscellaneous:\n  Start games in fullscreen mode: true\n  Exit RPCS3 when process finishes: true\n"); }
                    Ini(Path.Combine(dir, "GuiConfigs", "CurrentSettings.ini"), "main_window", D("infoBoxEnabledWelcome", "false", "confirmationBoxExitGame", "false"), "=");
                    Write(Path.Combine(dir, "config", "input_configs", "global", "Default.yml"), RpcsPad);
                    notes.Add("RPCS3: install the PS3 firmware (File → Install Firmware) – free from Sony");
                    break;
                }
                case "Cemu":
                {
                    var p = Path.Combine(dir, "portable"); Directory.CreateDirectory(p);
                    var s = Path.Combine(p, "settings.xml");
                    Backup(s);
                    var x = new XmlDocument();
                    if (File.Exists(s)) x.Load(s); else x.LoadXml("<?xml version=\"1.0\" encoding=\"UTF-8\"?><content/>");
                    var root = x.DocumentElement;
                    XSet(root, "fullscreen", "true"); XSet(root, "check_update", "false");
                    var gp = root.SelectSingleNode("GamePaths") ?? root.AppendChild(x.CreateElement("GamePaths"));
                    gp.RemoveAll();
                    if (Rom(0) != "") { var en = x.CreateElement("Entry"); en.InnerText = Rom(0); gp.AppendChild(en); }
                    x.Save(s);
                    var map = new[] { 1, 13, 2, 12, 3, 15, 4, 14, 5, 8, 6, 9, 7, 42, 8, 43, 9, 4, 10, 5, 11, 0, 12, 1, 13, 2, 14, 3, 15, 6, 16, 7, 17, 39, 18, 45, 19, 44, 20, 38, 21, 41, 22, 47, 23, 46, 24, 40 };
                    var sb = new StringBuilder();
                    for (var i = 0; i < map.Length; i += 2) sb.Append($"            <entry><mapping>{map[i]}</mapping><button>{map[i + 1]}</button></entry>\r\n");
                    Write(Path.Combine(p, "controllerProfiles", "controller0.xml"), CemuPad.Replace("{entries}", sb.ToString().TrimEnd()));
                    break;
                }
                case "Azahar":   // Qt ini: a value counts only with "\default=false"
                {
                    var f = Path.Combine(dir, "user", "config", "qt-config.ini");
                    Qt(f, "UI", D("fullscreen", "true", "confirmClose", "false", "showConsole", "false"));
                    Qt(f, "Miscellaneous", D("check_for_update_on_start", "false"));
                    Qt(f, "Renderer", D("graphics_api", "2", "resolution_factor", "3"));
                    break;
                }
                case "PPSSPP":
                {
                    var f = Path.Combine(dir, "memstick", "PSP", "SYSTEM", "ppsspp.ini");
                    Ini(f, "General", D("CheckForNewVersion", "False", "FirstRun", "False", "PauseOnLostFocus", "False", "CurrentDirectory", Rom(0).Replace('\\', '/')));
                    Ini(f, "Graphics", D("FullScreen", "True", "InternalResolution", "0"));
                    break;
                }
                case "xemu":
                {
                    var f = Path.Combine(dir, "xemu.toml"); var x = Path.Combine(bios, "Xbox");
                    Ini(f, "general", D("show_welcome", "false"));
                    Ini(f, "general.updates", D("check", "false"));
                    Ini(f, "display.window", D("fullscreen_on_startup", "true"));
                    Ini(f, "sys.files", D("bootrom_path", Q(Path.Combine(x, "mcpx_1.0.bin")), "flashrom_path", Q(Path.Combine(x, "Complex_4627.bin")), "hdd_path", Q(Path.Combine(x, "xbox_hdd.qcow2")), "eeprom_path", Q(Path.Combine(dir, "eeprom.bin"))));
                    notes.Add("xemu: put your own Xbox BIOS files into " + x);
                    break;
                }
                case "Xenia Canary":
                    Ini(Path.Combine(dir, "xenia-canary.config.toml"), "Display", D("fullscreen", "true"));
                    break;
                case "Vita3K":
                {
                    var y = Path.Combine(dir, "config.yml");
                    if (File.Exists(y)) { Yaml(y, "boot-apps-full-screen", "true"); Yaml(y, "show-welcome", "false"); Yaml(y, "resolution-multiplier", "2"); }
                    else notes.Add("Vita3K: start it once, then choose “Set up again”");
                    notes.Add("Vita3K: install the Vita firmware (free from Sony) in its first-start wizard");
                    break;
                }
                case "Flycast":
                    Ini(Path.Combine(dir, "emu.cfg"), "window", D("fullscreen", "yes"));
                    if (Rom(0) != "") Ini(Path.Combine(dir, "emu.cfg"), "config", D("Dreamcast.ContentPath", Rom(0)));
                    break;
                case "RetroArch":
                {
                    var sys = Path.Combine(bios, "RetroArch"); Directory.CreateDirectory(sys);
                    Cfg(Path.Combine(dir, "retroarch.cfg"), D("video_fullscreen", "\"true\"", "video_windowed_fullscreen", "\"true\"", "pause_nonactive", "\"false\"", "quit_press_twice", "\"false\"",
                        "input_joypad_driver", "\"sdl2\"", "input_autodetect_enable", "\"true\"", "input_menu_toggle_gamepad_combo", "\"2\"", "confirm_on_exit", "\"false\"",
                        "savestate_auto_index", "\"true\"", "config_save_on_exit", "\"true\"", "system_directory", Q2(sys)));
                    break;
                }
            }
            rep?.Line($"Emulator settings applied: {name} ({touched.Count} files, {roms.Count} game folders{(notes.Count > 0 ? "; " + string.Join("; ", notes) : "")})");
            LastNotes = notes;
        }

        /// <summary>Hints from the last Apply (firmware, BIOS …), shown to the user.</summary>
        public static List<string> LastNotes = new List<string>();

        /// <summary>Puts every "*.lumen-backup" below dir back (Lumen's settings removed).</summary>
        public static int Restore(string dir, Reporter rep)
        {
            var n = 0;
            if (!Directory.Exists(dir)) return 0;
            foreach (var b in Directory.GetFiles(dir, "*" + BackupExt, SearchOption.AllDirectories))
            {
                var f = b.Substring(0, b.Length - BackupExt.Length);
                try { if (new FileInfo(b).Length == 0) File.Delete(f); else File.Copy(b, f, true); File.Delete(b); n++; } catch (Exception e) { rep?.Line("Restore failed: " + e.Message); }
            }
            rep?.Line($"Emulator settings restored: {n} files in {dir}");
            return n;
        }

        // ---------------- folders ----------------
        private static readonly string[][] BiosFolders =
        {
            new[] { "PS1", "PlayStation BIOS (e.g. scph5502.bin)" }, new[] { "PS2", "PS2 BIOS (*.bin)" }, new[] { "PS3", "PS3UPDAT.PUP – official firmware from Sony" },
            new[] { "PS Vita", "PSVUPDAT.PUP + PSP2UPDAT.PUP – official from Sony" }, new[] { "Xbox", "mcpx_1.0.bin, Complex_4627.bin, xbox_hdd.qcow2" },
            new[] { "Saturn", "sega_101.bin / mpr-17933.bin" }, new[] { "Dreamcast", "dc_boot.bin, dc_flash.bin (optional)" }, new[] { "Sega CD", "bios_CD_E.bin, bios_CD_U.bin, bios_CD_J.bin" },
            new[] { "3DO", "panafz10.bin" }, new[] { "RetroArch", "BIOS files for RetroArch cores (system folder)" },
        };
        private static void EnsureBiosFolders()
        {
            var b = LumenPaths.Bios; Directory.CreateDirectory(b);
            foreach (var f in BiosFolders) Directory.CreateDirectory(Path.Combine(b, f[0]));
            var readme = Path.Combine(b, "README.txt");
            if (!File.Exists(readme))
                File.WriteAllText(readme, "BIOS / FIRMWARE – only from your own consoles or officially from the maker. Lumen never downloads or ships these.\r\n\r\n"
                    + string.Join("\r\n", BiosFolders.Select(f => f[0].PadRight(11) + f[1])) + "\r\n", Utf8);
        }

        /// <summary>Game folders of this emulator's systems (emulation.json: RomRoot + system folder).</summary>
        private static List<string> RomDirs(string emulator)
        {
            try
            {
                var cfg = Serialization.FromJson<EmulationConfig>(LumenPaths.ReadConfig("emulation.json"));
                var root = LumenPaths.Expand(cfg.RomRoot ?? "");
                return cfg.Systems.Where(s => string.Equals(s.Emulator, emulator, StringComparison.OrdinalIgnoreCase)).Select(s => Path.Combine(root, s.Folder)).Distinct().ToList();
            }
            catch { return new List<string>(); }
        }

        // ---------------- writers (only the given keys change) ----------------
        private static Dictionary<string, string> D(params string[] kv) { var d = new Dictionary<string, string>(); for (var i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1]; return d; }
        private static string Q(string p) => "'" + p + "'";
        private static string Q2(string p) => "\"" + p + "\"";

        private static void Backup(string f)
        {
            if (touched.Contains(f)) return;
            touched.Add(f);
            var b = f + BackupExt;
            if (File.Exists(b)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            if (File.Exists(f)) File.Copy(f, b); else File.WriteAllText(b, "");   // empty backup = file did not exist before
        }

        private static void Write(string f, string text) { Backup(f); File.WriteAllText(f, text.Replace("\r\n", "\n").Replace("\n", "\r\n"), Utf8); }

        private static void Ini(string f, string section, Dictionary<string, string> values, string sep = " = ")
        {
            Backup(f);
            var lines = File.Exists(f) ? File.ReadAllLines(f).ToList() : new List<string>();
            var hdr = "[" + section + "]";
            var start = lines.FindIndex(l => l.Trim() == hdr);
            if (start < 0) { if (lines.Count > 0 && lines[lines.Count - 1].Trim() != "") lines.Add(""); lines.Add(hdr); start = lines.Count - 1; }
            var end = lines.Count;
            for (var i = start + 1; i < lines.Count; i++) if (lines[i].TrimStart().StartsWith("[")) { end = i; break; }
            foreach (var kv in values)
            {
                var rx = new Regex(@"^\s*" + Regex.Escape(kv.Key) + @"\s*=");
                var at = -1;
                for (var i = start + 1; i < end; i++) if (rx.IsMatch(lines[i])) { at = i; break; }
                var line = kv.Key + sep + kv.Value;
                if (at >= 0) lines[at] = line;
                else { var ins = end; while (ins > start + 1 && lines[ins - 1].Trim() == "") ins--; lines.Insert(ins, line); end++; }
            }
            File.WriteAllLines(f, lines, Utf8);
        }

        private static void Qt(string f, string section, Dictionary<string, string> values)
        {
            var d = new Dictionary<string, string>();
            foreach (var kv in values) { d[kv.Key] = kv.Value; d[kv.Key + "\\default"] = "false"; }
            Ini(f, section, d, "=");
        }

        private static void Yaml(string f, string key, string value)
        {
            Backup(f);
            var t = File.ReadAllText(f);
            var rx = new Regex(@"(?m)^(\s*" + Regex.Escape(key) + @":)[^\r\n]*");
            if (!rx.IsMatch(t)) return;
            File.WriteAllText(f, rx.Replace(t, m => m.Groups[1].Value + " " + value), Utf8);
        }

        /// <summary>RetroArch cfg: key = "value" lines, no sections.</summary>
        private static void Cfg(string f, Dictionary<string, string> values)
        {
            Backup(f);
            var lines = File.Exists(f) ? File.ReadAllLines(f).ToList() : new List<string>();
            foreach (var kv in values)
            {
                var at = lines.FindIndex(l => l.StartsWith(kv.Key + " = "));
                var line = kv.Key + " = " + kv.Value;
                if (at >= 0) lines[at] = line; else lines.Add(line);
            }
            File.WriteAllLines(f, lines, Utf8);
        }

        private static void XSet(XmlElement parent, string name, string val)
        {
            var n = parent.SelectSingleNode(name) ?? parent.AppendChild(parent.OwnerDocument.CreateElement(name));
            n.InnerText = val;
        }

        private const string RpcsPad = @"Player 1 Input:
  Handler: XInput
  Device: XInput Pad #1
  Config:
    Left Stick Left: LS X-
    Left Stick Down: LS Y-
    Left Stick Right: LS X+
    Left Stick Up: LS Y+
    Right Stick Left: RS X-
    Right Stick Down: RS Y-
    Right Stick Right: RS X+
    Right Stick Up: RS Y+
    Start: Start
    Select: Back
    PS Button: Guide
    Square: X
    Cross: A
    Circle: B
    Triangle: Y
    Left: Left
    Down: Down
    Right: Right
    Up: Up
    R1: RB
    R2: RT
    R3: RS
    L1: LB
    L2: LT
    L3: LS
";

        private const string CemuPad = @"<?xml version=""1.0"" encoding=""UTF-8""?>
<emulated_controller>
    <type>Wii U GamePad</type>
    <toggle_display>0</toggle_display>
    <controller>
        <api>XInput</api>
        <uuid>0</uuid>
        <display_name>Controller 1</display_name>
        <rumble>0.5</rumble>
        <axis><deadzone>0.15</deadzone><range>1</range></axis>
        <rotation><deadzone>0.15</deadzone><range>1</range></rotation>
        <trigger><deadzone>0.15</deadzone><range>1</range></trigger>
        <mappings>
{entries}
        </mappings>
    </controller>
</emulated_controller>
";
    }
}
