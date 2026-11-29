using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace ConsoleHub
{
    /// <summary>
    /// Überwacht den Spiele-Ordner live:
    ///  - neue/umbenannte Dateien  -> Playnites eigener Emulations-Scan nur für das betroffene System
    ///  - gelöschte Dateien        -> Spiel wird als "nicht installiert" markiert (Statistiken bleiben erhalten)
    /// Während ein Spiel läuft, wird nichts gescannt (kein Fokus-Klau), sondern danach nachgeholt.
    /// </summary>
    internal class LibraryWatcher : IDisposable
    {
        private static readonly string[] IgnoredExt = { ".part", ".crdownload", ".tmp", ".!qb", ".download", ".partial", ".txt", ".ini", ".srm", ".sav", ".state", ".png", ".jpg" };
        private readonly IPlayniteAPI api;
        private readonly EmulationConfig cfg;
        private readonly Reporter rep;
        private readonly Func<bool> gameRunning;
        private FileSystemWatcher watcher;
        private readonly Timer timer;
        private readonly object sync = new object();
        private readonly HashSet<Guid> pendingScanners = new HashSet<Guid>();
        private bool pendingFull;
        private string pendingFullReason;
        private bool pendingSweep;
        private DateTime lastEvent = DateTime.MinValue;
        private int running;
        private const int QuietMs = 8000;
        /// <summary>Etwas im ROM-Ordner hat sich geändert (z. B. für die Format-Umwandlung).</summary>
        public event Action Activity;
        /// <summary>Vorübergehend keine Scans/Markierungen (z. B. während ein Spielordner gepackt wird).</summary>
        public volatile bool Paused;

        private readonly LibraryMaintenance maintenance;
        private readonly FallbackImporter fallback;

        public LibraryWatcher(IPlayniteAPI api, EmulationConfig cfg, LibraryMaintenance maintenance, Reporter rep, Func<bool> gameRunning)
        {
            this.api = api; this.cfg = cfg; this.rep = rep; this.gameRunning = gameRunning; this.maintenance = maintenance;
            fallback = new FallbackImporter(api, cfg, rep, maintenance);
            timer = new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
        }

        public void Start()
        {
            if (!Directory.Exists(cfg.RomRoot)) { rep.Line("Games folder missing: " + cfg.RomRoot); return; }
            watcher = new FileSystemWatcher(cfg.RomRoot)
            {
                IncludeSubdirectories = true,
                InternalBufferSize = 64 * 1024,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite
            };
            watcher.Created += (s, e) => Changed(e.FullPath);
            watcher.Changed += (s, e) => Changed(e.FullPath);
            watcher.Renamed += (s, e) => { Removed(e.OldFullPath); Changed(e.FullPath); };
            watcher.Deleted += (s, e) => Removed(e.FullPath);
            watcher.Error += (s, e) => { rep.Line("Watcher buffer overflowed -> full scan"); QueueFullScan("Watcher overflow"); };
            watcher.EnableRaisingEvents = true;
            rep.Line("Live monitoring active: " + cfg.RomRoot);
        }

        private bool Ignored(string path)
        {
            var name = Path.GetFileName(path);
            if (name.StartsWith("_LIES MICH", StringComparison.OrdinalIgnoreCase)) return true;
            if (IgnoredExt.Contains(Path.GetExtension(path).ToLowerInvariant())) return true;
            return cfg.ExcludedDirectories.Any(x => path.IndexOf("\\" + x + "\\", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private IEnumerable<GameScannerConfig> ScannersFor(string path)
        {
            return api.Database.GameScanners.Where(s => !string.IsNullOrEmpty(s.Directory) &&
                (path.StartsWith(s.Directory.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(path.TrimEnd('\\'), s.Directory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)));
        }

        private void Changed(string path)
        {
            if (Ignored(path)) return;
            try { Activity?.Invoke(); } catch { }
            var sc = ScannersFor(path).ToList();
            if (sc.Count == 0) return;
            lock (sync)
            {
                foreach (var s in sc) pendingScanners.Add(s.Id);
                pendingSweep = true;
                lastEvent = DateTime.Now;
            }
            timer.Change(QuietMs, Timeout.Infinite);
        }

        private void Removed(string path)
        {
            if (Ignored(path)) return;
            lock (sync) { pendingSweep = true; lastEvent = DateTime.Now; }
            timer.Change(QuietMs, Timeout.Infinite);
        }

        public void QueueFullScan(string reason)
        {
            lock (sync) { pendingFull = true; pendingFullReason = reason; pendingSweep = true; }
            timer.Change(2000, Timeout.Infinite);
        }

        public void FlushPending() => timer.Change(3000, Timeout.Infinite);

        /// <summary>Beim Start: hängt Playnites eigenes Start-Update (z. B. wartet ein anderes Plugin auf Eingabe),
        /// werden neue ROMs trotzdem über den eigenen Scan aufgenommen.</summary>
        private Timer startupTimer;

        public void StartupSafetyNet()
        {
            startupTimer = new Timer(_ =>
            {
                if (gameRunning() || !PlayniteInternals.IsBlocked(api)) return;
                if (Interlocked.Exchange(ref running, 1) == 1) return;
                try
                {
                    var n = fallback.Import(api.Database.GameScanners.Where(s => s.InGlobalUpdate).ToList());
                    rep.Line($"Playnite startup update is stuck -> own scan: {n} new games");
                    maintenance.Run();
                }
                catch (Exception e) { rep.Line("ERROR in startup scan: " + e.Message); }
                finally { Interlocked.Exchange(ref running, 0); }
            }, null, 90000, Timeout.Infinite);
        }

        public void AfterLibraryUpdate()
        {
            Task.Run(() => SweepMissing());
        }

        private void Tick()
        {
            if (Interlocked.Exchange(ref running, 1) == 1) { timer.Change(5000, Timeout.Infinite); return; }
            try
            {
                if (gameRunning()) { return; } // nach Spielende über FlushPending
                if (Paused) { timer.Change(10000, Timeout.Infinite); return; }
                List<Guid> scanners; bool full; bool sweep; string reason;
                lock (sync)
                {
                    if ((DateTime.Now - lastEvent).TotalMilliseconds < QuietMs - 500) { timer.Change(QuietMs, Timeout.Infinite); return; }
                    scanners = pendingScanners.ToList(); pendingScanners.Clear();
                    full = pendingFull; pendingFull = false; reason = pendingFullReason;
                    sweep = pendingSweep; pendingSweep = false;
                }
                if (full || scanners.Count > 4)
                {
                    rep.Line("Starting emulation scan (all systems): " + (reason ?? "many changes"));
                    if (!PlayniteInternals.UpdateEmulationLibrary(api, null, rep))
                    {
                        var n = fallback.Import(api.Database.GameScanners.Where(s => s.InGlobalUpdate).ToList());
                        rep.Line($"Playnite update blocked -> own scan: {n} new games");
                    }
                }
                else
                {
                    foreach (var id in scanners)
                    {
                        var sc = api.Database.GameScanners[id];
                        if (sc == null) continue;
                        rep.Line("New files detected -> scan: " + sc.Name);
                        if (!PlayniteInternals.UpdateEmulationLibrary(api, sc, rep))
                        {
                            var n = fallback.Import(new[] { sc });
                            rep.Line($"Playnite update blocked -> own scan ({sc.Name}): {n} new games");
                        }
                    }
                }
                if (sweep || full || scanners.Count > 0) SweepMissing();
            }
            catch (Exception e) { rep.Line("ERROR in scan: " + e); }
            finally { Interlocked.Exchange(ref running, 0); }
        }

        /// <summary>Zusammenführen, Startbefehle prüfen, fehlende Dateien als nicht installiert markieren.</summary>
        public void SweepMissing() => maintenance.Run();

        public void Dispose()
        {
            watcher?.Dispose();
            timer.Dispose();
        }
    }

    /// <summary>Zugriff auf Playnites internen Emulations-Scan (identisch zu "Bibliothek aktualisieren").</summary>
    internal static class PlayniteInternals
    {
        /// <summary>true = Playnites Scan wurde ausgeführt; false = Playnite blockiert gerade neue Spiele.</summary>
        public static bool IsBlocked(IPlayniteAPI api)
        {
            try
            {
                var appType = Type.GetType("Playnite.PlayniteApplication, Playnite", true);
                var app = appType.GetProperty("Current", BindingFlags.Public | BindingFlags.Static).GetValue(null);
                var model = appType.GetProperty("MainModelBase").GetValue(app);
                var allowed = model?.GetType().GetProperty("GameAdditionAllowed");
                return allowed != null && !(bool)api.MainView.UIDispatcher.Invoke(new Func<object>(() => allowed.GetValue(model)));
            }
            catch { return false; }
        }

        public static bool UpdateEmulationLibrary(IPlayniteAPI api, GameScannerConfig config, Reporter rep)
        {
            var appType = Type.GetType("Playnite.PlayniteApplication, Playnite", true);
            var app = appType.GetProperty("Current", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            var model = appType.GetProperty("MainModelBase").GetValue(app);
            if (model == null) throw new InvalidOperationException("MainModel not available");
            var mt = model.GetType();
            var disp = api.MainView.UIDispatcher;
            // nicht parallel zu einem laufenden Update starten (max. 60 s warten)
            var progress = mt.GetProperty("ProgressActive");
            var allowed = mt.GetProperty("GameAdditionAllowed");
            int waited = 0;
            while (waited < 20 && progress != null && (bool)disp.Invoke(new Func<object>(() => progress.GetValue(model)))) { Thread.Sleep(1000); waited++; }
            var add = allowed == null || (bool)disp.Invoke(new Func<object>(() => allowed.GetValue(model)));
            if (!add) { rep.Line($"  Playnite library update blocked (waited {waited}s)"); return false; }
            MethodInfo mi = config == null
                ? mt.GetMethod("UpdateEmulationLibrary", Type.EmptyTypes)
                : mt.GetMethod("UpdateEmulationLibrary", new[] { typeof(GameScannerConfig) });
            var task = (Task)disp.Invoke(new Func<object>(() => mi.Invoke(model, config == null ? null : new object[] { config })));
            if (task == null) { rep.Line("  Scan call returned no task"); return true; }
            var done = task.Wait(TimeSpan.FromMinutes(10));
            rep.Line($"  Playnite scan finished: done={done}, status={task.Status}" + (task.Exception != null ? ", error=" + task.Exception.GetBaseException().Message : ""));
            return true;
        }
    }
}
