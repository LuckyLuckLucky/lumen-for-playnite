using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ConsoleHub
{
    /// <summary>
    /// 1.5-6: save backups into a folder that a sync app already syncs (OneDrive, Dropbox, Google Drive, Syncthing, iCloud).
    /// Lumen only writes the ZIPs there - the sync app does the rest (no accounts, no cloud API). Only folders that exist are offered.
    /// After a backup the game's backup folder is checked for copies the sync app made on a conflict → warning in the log + toast.
    /// </summary>
    internal static class SyncFolders
    {
        internal class Place { public string Name, Root; public string Target => Path.Combine(Root, "Lumen", "Saves"); }

        /// <summary>Sync folders present on this PC (each root once).</summary>
        internal static List<Place> Detect()
        {
            var r = new List<Place>();
            void Add(string name, string root)
            {
                try { if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root) && !r.Any(p => string.Equals(p.Root.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) r.Add(new Place { Name = name, Root = root }); } catch { }
            }
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            Add("OneDrive", Environment.GetEnvironmentVariable("OneDriveConsumer"));
            Add("OneDrive", Environment.GetEnvironmentVariable("OneDrive"));
            try   // Dropbox writes its folder to info.json
            {
                var info = Path.Combine(local, "Dropbox", "info.json");
                if (File.Exists(info))
                    foreach (Match m in Regex.Matches(File.ReadAllText(info), @"""path""\s*:\s*""((?:[^""\\]|\\.)*)"""))
                        Add("Dropbox", Regex.Unescape(m.Groups[1].Value));
            }
            catch { }
            Add("Dropbox", Path.Combine(home, "Dropbox"));
            try { foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.VolumeLabel == "Google Drive")) Add("Google Drive", Path.Combine(d.RootDirectory.FullName, "My Drive")); } catch { }
            Add("Google Drive", Path.Combine(home, "Google Drive"));
            try   // Syncthing: shared folders from its config
            {
                var cfg = Path.Combine(local, "Syncthing", "config.xml");
                if (File.Exists(cfg))
                    foreach (Match m in Regex.Matches(File.ReadAllText(cfg), @"<folder\b[^>]*\bpath=""([^""]+)"""))
                        Add("Syncthing", Environment.ExpandEnvironmentVariables(m.Groups[1].Value.Replace("~", home)));
            }
            catch { }
            Add("iCloud", Path.Combine(home, "iCloudDrive"));
            return r;
        }

        /// <summary>Name of the sync app whose folder contains path, or null.</summary>
        internal static string ProviderOf(string path, List<Place> places = null)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var full = path.TrimEnd('\\') + "\\";
            return (places ?? Detect()).FirstOrDefault(p => full.StartsWith(p.Root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))?.Name;
        }

        // Dropbox "(… conflicted copy …)", Syncthing ".sync-conflict-", OneDrive "name-PCNAME.zip", Google Drive "name (1).zip"
        private static readonly Regex ConflictName = new Regex(@"conflicted copy|\.sync-conflict-|\s\(\d+\)\.zip$", RegexOptions.IgnoreCase);

        /// <summary>Conflict copies in one backup folder.</summary>
        internal static List<string> Conflicts(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return new List<string>();
                var pc = "-" + Environment.MachineName;
                return Directory.GetFiles(dir).Where(f => ConflictName.IsMatch(Path.GetFileName(f))
                                                        || Path.GetFileNameWithoutExtension(f).EndsWith(pc, StringComparison.OrdinalIgnoreCase)).ToList();
            }
            catch { return new List<string>(); }
        }

        private static readonly HashSet<string> warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>After a backup: log + one toast per folder and session when the sync app left conflict copies.</summary>
        internal static void Check(string dir, string game, Reporter rep)
        {
            var c = Conflicts(dir);
            if (c.Count == 0) return;
            rep?.Line($"Save backup: {c.Count} sync conflict copies in {dir} ({string.Join(", ", c.Select(Path.GetFileName).Take(3))})");
            lock (warned) if (!warned.Add(dir)) return;
            System.Windows.Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
                Toast.Info(L.T("Sync conflict in save backups"), L.T($"{game}: your sync app kept {c.Count} conflicting copies – check the backup folder"), "")));
        }
    }
}
