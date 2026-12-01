using System;

namespace ConsoleHub
{
    /// <summary>
    /// 1.5-9: safe start - hold View + Menu while Playnite starts or during the boot screen. For this session Lumen uses its
    /// built-in 3D shapes instead of your own model files and plays no music (recovery when a model or track breaks the start).
    /// During the boot screen the combo does nothing else (the quick menu is not opened). Ends with the next Playnite start.
    /// </summary>
    internal static class SafeMode
    {
        internal static bool Active { get; private set; }
        /// <summary>True while the startup boot screen is shown (set by the plugin start, not by "Replay start animation").</summary>
        internal static volatile bool Booting;

        /// <summary>Boot screen starts; cleared by the hand-over to the main menu, at the latest after 30 s (a failed boot screen never blocks the quick menu).</summary>
        internal static void BeginBoot()
        {
            Booting = true;
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            t.Tick += (s, e) => { t.Stop(); Booting = false; };
            t.Start();
        }

        internal static bool Held() { const ushort combo = Native.BACK | Native.START; return (Gamepad.HeldNow() & combo) == combo; }

        /// <summary>Boot screen handed over. After a safe start the combo is often still held while the boot window closes; Windows then
        /// leaves the foreground on the hidden Lumen window and the controller reaches nothing. Once the buttons are up (max 20 s), give
        /// the foreground back to Playnite - only when a hidden window of our own process holds it (never taken from another program).</summary>
        internal static void BootDone()
        {
            Booting = false;
            if (!Active) return;
            var until = DateTime.Now.AddSeconds(20);
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            t.Tick += (s, e) =>
            {
                if (DateTime.Now > until) { t.Stop(); return; }
                if ((Gamepad.HeldNow() & (Native.BACK | Native.START)) != 0) return;
                t.Stop();
                var fg = Native.GetForegroundWindow();
                if (Native.ForegroundPid() != Native.OwnPid || Native.IsVisible(fg) || HubOverlay.IsOpen) return;
                ConsoleHubPlugin.Log.Info("Safe start: foreground was on a hidden Lumen window - back to Playnite");
                HubOverlay.RestoreFocus(true);
            };
            t.Start();
        }

        internal static void Enter(Reporter rep, string how)
        {
            if (Active) return;
            Active = true;
            MusicPlayer.Disabled = true;
            try { MusicPlayer.Current?.SetVideoPlaying(true); } catch { }   // silences a track that already started
            rep?.Line("Safe start: own 3D models and music off for this session (" + how + ")");
            System.Windows.Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
            {
                HubSound.Play("notify", 0.5);
                Toast.Info(L.T("Safe start"), L.T("Your own 3D models and music are off until Playnite starts again"), "");
            }));
        }
    }
}
