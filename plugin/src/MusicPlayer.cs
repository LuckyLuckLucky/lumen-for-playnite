using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace ConsoleHub
{
    /// <summary>
    /// Hintergrundmusik je Reiter: C:\Emulation\Musik\&lt;Reitername&gt;\ (mp3, m4a, aac, wma, wav, flac).
    /// Reihenfolge: Reiter-Ordner -> "_Allgemein" -> Playnite-Standardmusik.
    /// Je Ordner ein eigener, vorgeladener Player: beim Reiterwechsel wird sofort übergeblendet, beim Zurückwechseln
    /// geht der Titel an derselben Stelle weiter (keine Ladepause, auch bei langen Dateien).
    /// Pause während ein Spiel/eine App/ein Trailer läuft und wenn Playnite nicht im Vordergrund ist.
    /// </summary>
    internal class MusicPlayer
    {
        public static string Root => LumenPaths.Music;
        public static string DefaultTrack; // Playnite-Standardmusik (Default-Theme)
        public static MusicPlayer Current;
        private static readonly string[] Ext = { ".mp3", ".m4a", ".aac", ".wma", ".wav", ".flac" };
        private static readonly Random rnd = new Random();
        private const string DefaultKey = "<standard>";

        private class Channel
        {
            public string Key; public MediaPlayer P; public List<string> Files = new List<string>(); public int Index; public bool Playing; public double Vol;
        }

        private readonly Dictionary<string, Channel> channels = new Dictionary<string, Channel>(StringComparer.OrdinalIgnoreCase);
        private readonly DispatcherTimer fade = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        private Channel active;
        private double volume = 0.35;
        private bool gameRunning, videoPlaying, windowPaused;
        public static bool Disabled;
        private bool Muted => Disabled || gameRunning || videoPlaying || windowPaused;

        public static void Attach(INotifyPropertyChanged vm, Window window, double volume)
        {
            try
            {
                if (Current != null || vm == null) return;
                var m = new MusicPlayer { volume = Math.Max(0, Math.Min(1, volume)) };
                Current = m;
                m.fade.Tick += (s, e) => m.FadeStep();
                vm.PropertyChanged += (s, e) => { if (e.PropertyName == "ActiveFilterPreset") m.TabChanged(vm); };
                if (window != null)
                {
                    window.Activated += (s, e) => { m.windowPaused = false; m.Kick(); };
                    // eigene Hub-Fenster (Hauptmenü, Overlays) zählen nicht als "Playnite verlassen"
                    window.Deactivated += (s, e) => window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (Native.ForegroundPid() == System.Diagnostics.Process.GetCurrentProcess().Id) return;
                        m.windowPaused = true; m.Kick();
                    }), DispatcherPriority.Background);
                }
                m.TabChanged(vm);
                // alle Reiter-Ordner vorladen, damit der erste Wechsel ohne Ladepause klappt
                m.fade.Dispatcher.BeginInvoke(new Action(m.PreloadAll), DispatcherPriority.ApplicationIdle);
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, L.T("Music")); }
        }

        /// <summary>Ordner je Reiter anlegen (Name = Reitername), damit eigene Titel nur hineingelegt werden müssen.</summary>
        public static void EnsureFolders(IEnumerable<string> tabNames)
        {
            try
            {
                if (!LumenPaths.BaseExists) return;   // P1: a fresh install creates nothing before the setup picked the folder
                Directory.CreateDirectory(Path.Combine(Root, "_Allgemein"));
                foreach (var n in tabNames) Directory.CreateDirectory(Path.Combine(Root, Safe(n)));
                var info = Path.Combine(Root, "_LIES MICH - Musik.txt");
                File.WriteAllText(info, "Music per tab: put tracks (mp3, m4a, aac, wma, wav, flac) into the folder named after the tab.\r\n" +
                    "If a tab folder is empty, the music from \"_Allgemein\" plays; if that is empty too, the default Playnite music.\r\n" +
                    "Playback is shuffled, crossfades when switching tabs, and when switching back the track continues at the same position.\r\n" +
                    "Paused during a game or trailer. New tracks are picked up on the next tab switch.\r\n", System.Text.Encoding.UTF8);
            }
            catch { }
        }

        private static string Safe(string n) => string.Concat((n ?? "").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();

        public void SetGameRunning(bool running) { gameRunning = running; Application.Current?.Dispatcher.BeginInvoke(new Action(Kick)); }
        public void SetVideoPlaying(bool playing) { videoPlaying = playing; Application.Current?.Dispatcher.BeginInvoke(new Action(Kick)); }

        private static List<string> Files(string dir)
        {
            try { return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories).Where(f => Ext.Contains(Path.GetExtension(f).ToLowerInvariant())).OrderBy(f => f).ToList() : new List<string>(); }
            catch { return new List<string>(); }
        }

        /// <summary>Ordner/Titel für einen Reiter: eigener Ordner -> _Allgemein -> Standardmusik.</summary>
        /// <summary>3.0: Musik eines bestimmten Kanals (Hauptmenü, Welt, Konsole) – unabhängig vom Filter.</summary>
        public void PlayChannel(string name)
        {
            try { active = Resolve(name); Kick(); } catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Music channel"); }
        }

        private Channel Resolve(string tabName)
        {
            foreach (var dir in new[] { Path.Combine(Root, Safe(tabName ?? "_Allgemein")), Path.Combine(Root, "_Allgemein") })
            {
                var files = Files(dir);
                if (files.Count > 0) return Get(dir, files);
            }
            if (DefaultTrack != null && File.Exists(DefaultTrack)) return Get(DefaultKey, new List<string> { DefaultTrack });
            return null;
        }

        private Channel Get(string key, List<string> files)
        {
            if (!channels.TryGetValue(key, out var c))
            {
                c = new Channel { Key = key, P = new MediaPlayer { Volume = 0 } };
                var cc = c;
                c.P.MediaEnded += (s, e) => NextTrack(cc);
                c.P.MediaFailed += (s, e) => { if (cc.Files.Count > 1) NextTrack(cc); };
                channels[key] = c;
            }
            // Titelliste aktualisieren (neue Dateien), laufenden Titel behalten
            var current = c.Files.Count > 0 ? c.Files[c.Index % c.Files.Count] : null;
            if (!c.Files.OrderBy(f => f).SequenceEqual(files))
            {
                c.Files = files.OrderBy(_ => rnd.Next()).ToList();
                c.Index = current != null && c.Files.Contains(current) ? c.Files.IndexOf(current) : 0;
                if (current == null || !c.Files.Contains(current)) { c.P.Open(new Uri(c.Files[0])); c.P.Volume = 0; }
            }
            return c;
        }

        private void PreloadAll()
        {
            try
            {
                if (!Directory.Exists(Root)) return;
                foreach (var dir in Directory.GetDirectories(Root))
                {
                    var files = Files(dir);
                    if (files.Count > 0) Get(dir, files);
                }
            }
            catch { }
        }

        private void NextTrack(Channel c)
        {
            if (c.Files.Count == 0) return;
            c.Index = (c.Index + 1) % c.Files.Count;
            c.P.Open(new Uri(c.Files[c.Index]));
            if (c.Playing) c.P.Play();
        }

        private void TabChanged(INotifyPropertyChanged vm)
        {
            try
            {
                var preset = vm.GetType().GetProperty("ActiveFilterPreset")?.GetValue(vm) as Playnite.SDK.Models.FilterPreset;
                active = Resolve(preset?.Name);
                Kick();
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Music tab"); }
        }

        private void Kick()
        {
            if (active != null && !Muted && !active.Playing) { active.P.Play(); active.Playing = true; }
            fade.Start();
        }

        /// <summary>Aktiven Kanal ein-, alle anderen ausblenden (~0,4 s); ausgeblendete pausieren und behalten ihre Position.</summary>
        private void FadeStep()
        {
            var step = Math.Max(0.01, volume / 12);
            var busy = false;
            foreach (var c in channels.Values)
            {
                var target = c == active && !Muted ? volume : 0;
                if (Math.Abs(c.Vol - target) > 0.0001)
                {
                    c.Vol = c.Vol < target ? Math.Min(target, c.Vol + step) : Math.Max(target, c.Vol - step);
                    busy = true;
                }
                c.P.Volume = c.Vol;
                if (c.Vol <= 0.0001 && c.Playing && target == 0) { c.P.Pause(); c.Playing = false; }
            }
            if (!busy) fade.Stop();
        }
    }
}
