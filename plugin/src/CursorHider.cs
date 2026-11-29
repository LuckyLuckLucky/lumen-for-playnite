using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace ConsoleHub
{
    /// <summary>
    /// 4.0 S5: hides the mouse cursor over Playnite/Lumen windows while the controller is used, shows it again as soon as
    /// the mouse moves. Only Mouse.OverrideCursor of this process - games and other programs are not affected.
    /// </summary>
    internal static class CursorHider
    {
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);

        private static DispatcherTimer timer;
        private static DateTime seenPad = DateTime.MinValue;
        private static POINT lastPos;
        internal static bool Hidden { get; private set; }

        /// <summary>Current screen position of the mouse pointer (packed X/Y; used to tell a real move from a resting pointer).</summary>
        internal static long Pos() { GetCursorPos(out var p); return ((long)p.X << 32) | (uint)p.Y; }

        public static void Start(Func<DateTime> lastPadInput)
        {
            if (timer != null) return;
            GetCursorPos(out lastPos);
            seenPad = lastPadInput();
            timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
            timer.Tick += (s, e) =>
            {
                try
                {
                    GetCursorPos(out var p);
                    var moved = Math.Abs(p.X - lastPos.X) + Math.Abs(p.Y - lastPos.Y) > 2;
                    lastPos = p;
                    var pad = lastPadInput();
                    var newPad = pad > seenPad; seenPad = pad;
                    var allowed = HubSettings.Current.HideCursor;   // 4.0 S5h: Dev tab switch
                    if ((moved || !allowed) && Hidden) Set(false);
                    else if (allowed && newPad && !moved && !Hidden) Set(true);
                }
                catch (Exception ex) { ConsoleHubPlugin.Log.Warn(ex, "CursorHider"); timer.Stop(); }
            };
            timer.Start();
        }

        private static void Set(bool hide)
        {
            Hidden = hide;
            Mouse.OverrideCursor = hide ? Cursors.None : null;
        }
    }
}
