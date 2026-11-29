using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ConsoleHub
{
    public class EmulationConfig
    {
        public string RomRoot { get; set; }
        public List<string> RemoveScannersInDirectories { get; set; } = new List<string>();
        public List<string> ExcludedDirectories { get; set; } = new List<string>();
        public List<EmuCfg> Emulators { get; set; } = new List<EmuCfg>();
        public List<SystemCfg> Systems { get; set; } = new List<SystemCfg>();
    }

    public class EmuCfg
    {
        public string Name { get; set; }
        public string BuiltInId { get; set; }
        public string InstallDir { get; set; }
        public List<ProfileCfg> Profiles { get; set; } = new List<ProfileCfg>();
    }

    public class ProfileCfg
    {
        public string BuiltIn { get; set; }
        public string Custom { get; set; }
        public string Exe { get; set; }
        public string Args { get; set; }
        public string WorkDir { get; set; }
        public List<string> Ext { get; set; }
        public List<string> Platforms { get; set; }
    }

    public class SystemCfg
    {
        public string Folder { get; set; }
        public string Name { get; set; }
        public string Platform { get; set; }
        public string PlatformName { get; set; }
        public string Emulator { get; set; }
        public string Profile { get; set; }
    }

    /// <summary>Gleicht Emulatoren, Profile, Plattformen und Scanner in Playnite mit emulation.json ab (idempotent).</summary>
    internal class EmulationSync
    {
        private readonly IPlayniteAPI api;
        private readonly EmulationConfig cfg;
        private readonly Reporter rep;
        private static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        public EmulationSync(IPlayniteAPI api, EmulationConfig cfg, Reporter rep)
        {
            this.api = api; this.cfg = cfg; this.rep = rep;
        }

        public string RomRoot => cfg.RomRoot;

        /// <returns>true, wenn sich etwas geändert hat (dann sollte ein Scan folgen)</returns>
        public bool Run(string cfgPath, string dataDir)
        {
            var db = api.Database;
            var changed = false;
            var errors = 0;
            using (db.BufferedUpdate())
            {
                // ---- Emulatoren + Profile
                foreach (var ec in cfg.Emulators)
                {
                    var def = api.Emulation.Emulators.FirstOrDefault(d => Eq(d.Id, ec.BuiltInId));
                    if (def == null && ec.Profiles.Any(p => p.BuiltIn != null))
                    {
                        rep.Line($"ERROR: Playnite does not know an emulator definition '{ec.BuiltInId}' for {ec.Name}"); errors++;
                    }
                    var emu = db.Emulators.FirstOrDefault(e => Eq(e.Name, ec.Name));
                    var isNew = emu == null;
                    if (isNew) { emu = new Emulator(ec.Name); changed = true; }
                    if (!Eq(emu.InstallDir, ec.InstallDir)) { emu.InstallDir = ec.InstallDir; changed = true; }
                    emu.BuiltInConfigId = def?.Id;
                    var oldB = emu.BuiltinProfiles ?? new ObservableCollection<BuiltInEmulatorProfile>();
                    var oldC = emu.CustomProfiles ?? new ObservableCollection<CustomEmulatorProfile>();
                    var newB = new ObservableCollection<BuiltInEmulatorProfile>();
                    var newC = new ObservableCollection<CustomEmulatorProfile>();
                    foreach (var pc in ec.Profiles)
                    {
                        if (pc.BuiltIn != null)
                        {
                            if (def != null && !def.Profiles.Any(x => x.Name == pc.BuiltIn))
                            {
                                rep.Line($"ERROR: profile '{pc.BuiltIn}' does not exist in {def.Name}. Available: {string.Join(", ", def.Profiles.Select(x => x.Name))}");
                                errors++; continue;
                            }
                            var bp = oldB.FirstOrDefault(x => x.BuiltInProfileName == pc.BuiltIn);
                            if (bp == null) { bp = new BuiltInEmulatorProfile(); changed = true; }
                            if (string.IsNullOrEmpty(bp.Id)) { bp.Id = "#builtin_" + Guid.NewGuid(); }
                            bp.Name = pc.BuiltIn;
                            bp.BuiltInProfileName = pc.BuiltIn;
                            bp.OverrideDefaultArgs = pc.Args != null;
                            bp.CustomArguments = pc.Args;
                            newB.Add(bp);
                        }
                        else
                        {
                            var cp = oldC.FirstOrDefault(x => x.Name == pc.Custom);
                            if (cp == null) { cp = new CustomEmulatorProfile(); changed = true; }
                            if (string.IsNullOrEmpty(cp.Id)) { cp.Id = "#custom_" + Guid.NewGuid(); }
                            cp.Name = pc.Custom;
                            cp.Executable = pc.Exe;
                            cp.Arguments = pc.Args;
                            cp.WorkingDirectory = pc.WorkDir ?? "{EmulatorDir}";
                            cp.ImageExtensions = pc.Ext?.ToList() ?? new List<string>();
                            cp.Platforms = (pc.Platforms ?? new List<string>()).Select(s => GetPlatform(s, null, ref changed).Id).ToList();
                            newC.Add(cp);
                        }
                    }
                    emu.BuiltinProfiles = newB;
                    emu.CustomProfiles = newC;
                    if (isNew) { db.Emulators.Add(emu); rep.Line("Emulator created: " + ec.Name); }
                    else { db.Emulators.Update(emu); }
                }

                // ---- veraltete Scanner entfernen
                foreach (var sc in db.GameScanners.ToList())
                {
                    if (cfg.RemoveScannersInDirectories.Any(d => Eq(Norm(sc.Directory), Norm(d))))
                    {
                        db.GameScanners.Remove(sc); changed = true;
                        rep.Line("Obsolete scanner removed: " + sc.Name + " (" + sc.Directory + ")");
                    }
                }

                // ---- Scanner je System
                foreach (var sys in cfg.Systems)
                {
                    var emu = db.Emulators.FirstOrDefault(e => Eq(e.Name, sys.Emulator));
                    var prof = emu?.AllProfiles?.FirstOrDefault(p => p.Name == sys.Profile);
                    if (prof == null) { rep.Line($"ERROR: {sys.Folder}: emulator/profile {sys.Emulator}/{sys.Profile} missing"); errors++; continue; }
                    var plat = GetPlatform(sys.Platform, sys.PlatformName, ref changed);
                    var dir = Path.Combine(cfg.RomRoot, sys.Folder);
                    if (LumenPaths.BaseExists || !dir.StartsWith(LumenPaths.Base, StringComparison.OrdinalIgnoreCase)) Directory.CreateDirectory(dir);   // P1: nothing inside a Lumen folder that the setup has not created yet
                    var name = sys.Name ?? sys.Folder;
                    var sc = db.GameScanners.FirstOrDefault(s => Eq(s.Name, name));
                    var isNew = sc == null;
                    if (isNew) { sc = new GameScannerConfig { Name = name }; changed = true; }
                    if (!Eq(sc.Directory, dir) || sc.EmulatorId != emu.Id || sc.EmulatorProfileId != prof.Id || sc.OverridePlatformId != plat.Id) { changed = true; }
                    sc.Directory = dir;
                    sc.EmulatorId = emu.Id;
                    sc.EmulatorProfileId = prof.Id;
                    sc.OverridePlatformId = plat.Id;
                    sc.InGlobalUpdate = true;
                    sc.ScanSubfolders = true;
                    sc.ScanInsideArchives = false;
                    sc.MergeRelatedFiles = true;
                    sc.ImportWithRelativePaths = false;
                    sc.ExcludeOnlineFiles = true;
                    sc.UseSimplifiedOnlineFileScan = false;
                    sc.PlayActionSettings = ScannerConfigPlayActionSettings.ScannerSettings;
                    var excl = new List<string>();
                    foreach (var x in cfg.ExcludedDirectories) { excl.Add(x); excl.Add(Path.Combine(dir, x)); }
                    sc.ExcludedDirectories = excl;
                    if (isNew) db.GameScanners.Add(sc); else db.GameScanners.Update(sc);
                }
            }

            // Konfigurationsänderung erkennen (Hash der emulation.json)
            var hash = Hash(File.ReadAllText(cfgPath));
            var hashFile = Path.Combine(dataDir, "emulation.hash");
            var old = File.Exists(hashFile) ? File.ReadAllText(hashFile) : "";
            if (old != hash) { changed = true; File.WriteAllText(hashFile, hash); }

            rep.Line($"Emulation sync finished: {cfg.Emulators.Count} emulators, {cfg.Systems.Count} systems, errors={errors}, changed={changed}");
            return changed;
        }

        private Platform GetPlatform(string spec, string name, ref bool changed)
        {
            var db = api.Database;
            var p = db.Platforms.FirstOrDefault(x => Eq(x.SpecificationId, spec));
            if (p == null)
            {
                var def = api.Emulation.Platforms.FirstOrDefault(d => Eq(d.Id, spec));
                p = new Platform(name ?? def?.Name ?? spec) { SpecificationId = spec };
                db.Platforms.Add(p);
                changed = true;
                rep.Line("Platform created: " + p.Name + " (" + spec + ")");
            }
            return p;
        }

        private static string Norm(string p) => (p ?? "").TrimEnd('\\', '/');

        private static string Hash(string s)
        {
            using (var sha = SHA1.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "");
            }
        }
    }
}
