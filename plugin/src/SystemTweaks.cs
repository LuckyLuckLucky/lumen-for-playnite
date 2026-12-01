using Microsoft.Win32;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    // ============================================================================================
    //  D3 – Display (resolution/refresh rate), HDR, audio output
    // ============================================================================================
    internal static class Display
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
            public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string dev, int mode, ref DEVMODE dm);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsEx(string dev, ref DEVMODE dm, IntPtr hwnd, int flags, IntPtr param);
        [DllImport("user32.dll")] private static extern int ChangeDisplaySettings(IntPtr dm, int flags);

        public class ModeInfo { public int W, H, Hz; public override string ToString() => $"{W} × {H} @ {Hz} Hz"; }

        public static ModeInfo Current()
        {
            var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
            return EnumDisplaySettings(null, -1, ref dm) ? new ModeInfo { W = dm.dmPelsWidth, H = dm.dmPelsHeight, Hz = dm.dmDisplayFrequency } : null;
        }

        public static List<ModeInfo> Modes()
        {
            var r = new List<ModeInfo>();
            var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
            for (int i = 0; EnumDisplaySettings(null, i, ref dm); i++)
                if (dm.dmBitsPerPel == 32 && dm.dmPelsWidth >= 1280 && !r.Any(x => x.W == dm.dmPelsWidth && x.H == dm.dmPelsHeight && x.Hz == dm.dmDisplayFrequency))
                    r.Add(new ModeInfo { W = dm.dmPelsWidth, H = dm.dmPelsHeight, Hz = dm.dmDisplayFrequency });
            return r.OrderByDescending(x => x.W * x.H).ThenByDescending(x => x.Hz).ToList();
        }

        /// <summary>Switch temporarily (not saved permanently).</summary>
        public static bool Set(int w, int h, int hz)
        {
            var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
            if (!EnumDisplaySettings(null, -1, ref dm)) return false;
            if (w > 0) { dm.dmPelsWidth = w; dm.dmPelsHeight = h; dm.dmFields |= 0x80000 | 0x100000; }
            if (hz > 0) { dm.dmDisplayFrequency = hz; dm.dmFields |= 0x400000; }
            return ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, 0x4 /*CDS_FULLSCREEN*/, IntPtr.Zero) == 0;
        }

        /// <summary>Back to the values stored in Windows.</summary>
        public static void Reset() => ChangeDisplaySettings(IntPtr.Zero, 0);
    }

    internal static class Hdr
    {
        [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint numPaths, byte[] paths, ref uint numModes, byte[] modes, IntPtr topology);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(byte[] packet);
        [DllImport("user32.dll")] private static extern int DisplayConfigSetDeviceInfo(byte[] packet);

        private static List<Tuple<uint, int, uint>> Targets()
        {
            var r = new List<Tuple<uint, int, uint>>();
            if (GetDisplayConfigBufferSizes(2, out var np, out var nm) != 0) return r;
            var paths = new byte[np * 72]; var modes = new byte[nm * 64];
            if (QueryDisplayConfig(2, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return r;
            for (int i = 0; i < np; i++)
                r.Add(Tuple.Create(BitConverter.ToUInt32(paths, i * 72 + 20), BitConverter.ToInt32(paths, i * 72 + 24), BitConverter.ToUInt32(paths, i * 72 + 28)));
            return r;
        }

        private static byte[] Header(uint type, int size, Tuple<uint, int, uint> t)
        {
            var b = new byte[size];
            BitConverter.GetBytes(type).CopyTo(b, 0); BitConverter.GetBytes((uint)size).CopyTo(b, 4);
            BitConverter.GetBytes(t.Item1).CopyTo(b, 8); BitConverter.GetBytes(t.Item2).CopyTo(b, 12); BitConverter.GetBytes(t.Item3).CopyTo(b, 16);
            return b;
        }

        /// <summary>null = no HDR-capable display.</summary>
        public static bool? Enabled()
        {
            try
            {
                foreach (var t in Targets())
                {
                    var p = Header(9, 32, t);
                    if (DisplayConfigGetDeviceInfo(p) != 0) continue;
                    var v = BitConverter.ToUInt32(p, 20);
                    if ((v & 1) != 0) return (v & 2) != 0;
                }
            }
            catch { }
            return null;
        }

        public static void Set(bool on)
        {
            try
            {
                foreach (var t in Targets())
                {
                    var g = Header(9, 32, t);
                    if (DisplayConfigGetDeviceInfo(g) != 0 || (BitConverter.ToUInt32(g, 20) & 1) == 0) continue;
                    var p = Header(10, 24, t);
                    BitConverter.GetBytes(on ? 1u : 0u).CopyTo(p, 20);
                    DisplayConfigSetDeviceInfo(p);
                }
            }
            catch { }
        }
    }

    internal static class AudioOut
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumeratorCom { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IEnum { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out ICollection c); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDev d); }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICollection { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IDev d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDev { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); [PreserveSig] int OpenPropertyStore(int access, out IProps props); [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); }
        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IProps { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetAt(int i, out PKey k); [PreserveSig] int GetValue(ref PKey k, out PropVar v); }
        [StructLayout(LayoutKind.Sequential)] private struct PKey { public Guid fmtid; public int pid; }
        [StructLayout(LayoutKind.Explicit)] private struct PropVar { [FieldOffset(0)] public short vt; [FieldOffset(8)] public IntPtr p; }
        [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] private class PolicyConfigCom { }
        [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            int a(); int b(); int c(); int d(); int e(); int f(); int g(); int h(); int i(); int j();
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        }

        public class Device { public string Id, Name; }

        public static List<Device> Outputs()
        {
            var r = new List<Device>();
            try
            {
                var en = (IEnum)new MMDeviceEnumeratorCom();
                en.EnumAudioEndpoints(0, 1, out var col); col.GetCount(out var n);
                var key = new PKey { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                for (int i = 0; i < n; i++)
                {
                    col.Item(i, out var d); d.GetId(out var id); d.OpenPropertyStore(0, out var ps);
                    ps.GetValue(ref key, out var v);
                    r.Add(new Device { Id = id, Name = v.vt == 31 ? Marshal.PtrToStringUni(v.p) : id });
                }
            }
            catch { }
            return r;
        }

        public static string DefaultId()
        {
            try { var en = (IEnum)new MMDeviceEnumeratorCom(); en.GetDefaultAudioEndpoint(0, 1, out var d); d.GetId(out var id); return id; } catch { return null; }
        }

        public static void SetDefault(string id)
        {
            try { var pc = (IPolicyConfig)new PolicyConfigCom(); for (int role = 0; role < 3; role++) pc.SetDefaultEndpoint(id, role); } catch { }
        }
    }

    /// <summary>D3 – per-game settings: apply on start, reset on exit.</summary>
    internal static class GameSettings
    {
        public class Entry { public int W, H, Hz; public int Hdr = -1; public string Audio, AudioName; } // Hdr: -1 don't care, 0 off, 1 on
        private static Dictionary<string, Entry> all;
        private static Dictionary<string, Entry> All => all ?? (all = Store.Load<Dictionary<string, Entry>>("spiel-einstellungen.json"));
        private static bool? hdrBefore; private static string audioBefore; private static bool displayChanged;

        public static Entry Get(Game g) => All.TryGetValue(g.Id.ToString(), out var e) ? e : null;
        public static bool HasAny(Game g) { var e = Get(g); return e != null && (e.W > 0 || e.Hz > 0 || e.Hdr >= 0 || e.Audio != null); }

        public static void Apply(Game g)
        {
            var e = Get(g); if (e == null) return;
            try
            {
                // 3.2: write the previous state to disk first (crash protection), then change
                if (e.W > 0 || e.Hz > 0) { CrashGuard.Mark(s => s.Display = true); displayChanged = Display.Set(e.W, e.H, e.Hz); }
                if (e.Hdr >= 0) { hdrBefore = Hdr.Enabled(); if (hdrBefore.HasValue && hdrBefore.Value != (e.Hdr == 1)) { CrashGuard.Mark(s => s.Hdr = hdrBefore.Value ? 1 : 0); Hdr.Set(e.Hdr == 1); } else hdrBefore = null; }
                if (e.Audio != null) { audioBefore = AudioOut.DefaultId(); if (audioBefore != e.Audio) { CrashGuard.Mark(s => s.Audio = audioBefore); AudioOut.SetDefault(e.Audio); } else audioBefore = null; }
            }
            catch (Exception x) { ConsoleHubPlugin.Log.Warn(x, "Apply game settings"); }
        }

        public static void Revert()
        {
            // 3.2: each step on its own - one failure must not prevent the others
            try { if (displayChanged) { Display.Reset(); displayChanged = false; } } catch { }
            try { if (hdrBefore.HasValue) { Hdr.Set(hdrBefore.Value); hdrBefore = null; } } catch { }
            try { if (audioBefore != null) { AudioOut.SetDefault(audioBefore); audioBefore = null; } } catch { }
            CrashGuard.Mark(s => { s.Display = false; s.Hdr = -1; s.Audio = null; });
        }

        public static void Edit(Game g, bool launchRow = false)
        {
            var e = Get(g) ?? new Entry();
            var modes = Display.Modes();
            var outs = AudioOut.Outputs();
            var hdrAvail = Hdr.Enabled().HasValue;
            var items = new List<OverlayItem>();
            int mi = e.W > 0 ? modes.FindIndex(m => m.W == e.W && m.H == e.H && m.Hz == e.Hz) + 1 : 0;
            int ai = e.Audio == null ? 0 : outs.FindIndex(o => o.Id == e.Audio) + 1;
            OverlayItem mode = null, hdr = null, audio = null;
            mode = new OverlayItem
            {
                Icon = "", Text = L.T("Resolution & frame rate"), Value = mi == 0 ? L.T("like Windows") : modes[mi - 1].ToString(),
                Adjust = d => { mi = (mi + d + modes.Count + 1) % (modes.Count + 1); HubOverlay.Update(mode, mi == 0 ? L.T("like Windows") : modes[mi - 1].ToString()); }
            };
            items.Add(mode);
            if (hdrAvail)
            {
                var hv = e.Hdr; string H(int v) => v < 0 ? L.T("like Windows") : v == 1 ? L.T("on") : L.T("off");
                hdr = new OverlayItem { Icon = "", Text = "HDR", Value = H(hv), Adjust = d => { hv = hv == -1 ? 1 : hv == 1 ? 0 : -1; e.Hdr = hv; HubOverlay.Update(hdr, H(hv)); } };
                items.Add(hdr);
            }
            audio = new OverlayItem
            {
                Icon = "", Text = L.T("Audio output"), Value = ai == 0 ? L.T("like Windows") : outs[ai - 1].Name,
                Adjust = d => { ai = (ai + d + outs.Count + 1) % (outs.Count + 1); HubOverlay.Update(audio, ai == 0 ? L.T("like Windows") : outs[ai - 1].Name); }
            };
            items.Add(audio);
            OverlayItem opts = null;   // 1.4-11
            opts = new OverlayItem
            {
                Icon = "\uE756", Text = L.T("Launch options"), Value = LaunchOptions.Get(g) ?? L.T("none"),
                Sub = L.T("NAME=value %command% arguments – saved right away"),
                Invoke = () =>
                {
                    LaunchOptions.Edit(HubPanels.Api, g, v => HubOverlay.Update(opts, v ?? L.T("none")));
                    // the text dialog's Ⓑ also reaches this screen - Ⓑ must go back exactly one level, so reopen it on this row
                    var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
                    t.Tick += (s2, e2) => { t.Stop(); if (!HubOverlay.IsOpen) Edit(g, launchRow: true); };
                    t.Start();
                }
            };
            items.Add(opts);
            items.Add(new OverlayItem
            {
                Icon = "", Text = "Speichern",
                Invoke = () =>
                {
                    if (mi == 0) { e.W = e.H = e.Hz = 0; } else { e.W = modes[mi - 1].W; e.H = modes[mi - 1].H; e.Hz = modes[mi - 1].Hz; }
                    if (ai == 0) { e.Audio = e.AudioName = null; } else { e.Audio = outs[ai - 1].Id; e.AudioName = outs[ai - 1].Name; }
                    All[g.Id.ToString()] = e; Store.Save("spiel-einstellungen.json", All);
                    HubOverlay.Close(); Toast.Info(L.T("Saved"), g.Name + L.T(": applies from the next launch"), "");
                }
            });
            HubOverlay.Show(L.T("Settings for this game"), items, OverlayLayout.Center, g.Name + L.T(" · ◀ ▶ change. Applied at launch and reverted on exit."), select: launchRow ? items.IndexOf(opts) : -1);
        }
    }

    // ============================================================================================
    //  3.1 – Pause the game while the quick menu (or a hub window above it) is open
    // ============================================================================================
    internal static class GamePause
    {
        [DllImport("ntdll.dll")] private static extern int NtSuspendProcess(IntPtr h);
        [DllImport("ntdll.dll")] private static extern int NtResumeProcess(IntPtr h);
        private static readonly List<Process> paused = new List<Process>();
        public static bool Active { get { lock (paused) return paused.Count > 0; } }
        // 1.2: every Resume bumps this; a Pause that started earlier (slow WMI tree query) is dropped instead of freezing a game
        // after it was resumed from elsewhere (game stopped, Playnite exit, watchdog)
        private static int epoch;

        /// <summary>4.0: all descendants (whole process tree), not just direct child processes.</summary>
        private static List<int> Tree(int root)
        {
            var children = new Dictionary<int, List<int>>();
            using (var s = new System.Management.ManagementObjectSearcher("SELECT ProcessId, ParentProcessId FROM Win32_Process"))
            using (var res = s.Get())
                foreach (System.Management.ManagementObject o in res)
                    using (o)
                    {
                        var id = Convert.ToInt32(o["ProcessId"]); var par = Convert.ToInt32(o["ParentProcessId"]);
                        if (id == par) continue;
                        if (!children.TryGetValue(par, out var l)) children[par] = l = new List<int>();
                        l.Add(id);
                    }
            var ids = new List<int> { root }; var seen = new HashSet<int> { root };
            for (int i = 0; i < ids.Count && ids.Count < 256; i++)
                if (children.TryGetValue(ids[i], out var kids)) foreach (var k in kids) if (seen.Add(k)) ids.Add(k);
            return ids;
        }

        /// <summary>Freeze a process and its whole process tree: no input, no further running, no sound.</summary>
        public static void Pause(int pid)
        {
            if (Active || pid <= 0 || pid == Native.OwnPid) return;
            int started; lock (paused) started = epoch;
            try
            {
                try { using (var t = Process.GetProcessById(pid)) if (t.HasExited) { ConsoleHubPlugin.Log.Info($"Pause game: process {pid} has already exited"); return; } }
                catch (ArgumentException) { ConsoleHubPlugin.Log.Info($"Pause game: process {pid} is no longer running"); return; }
                var ids = Tree(pid);
                var self = Native.OwnPid;
                var done = new List<int>();
                lock (paused)
                {
                    if (epoch != started) { ConsoleHubPlugin.Log.Info("Pause game: dropped (resumed meanwhile)"); return; }
                    foreach (var id in ids.Where(x => x != self))
                    {
                        Process p = null;
                        try { p = Process.GetProcessById(id); NtSuspendProcess(p.Handle); paused.Add(p); done.Add(id); }
                        catch (Exception e) { p?.Dispose(); ConsoleHubPlugin.Log.Info($"Pause game: PID {id} skipped ({e.Message})"); }
                    }
                    var marks = paused.Select(p => { try { return p.Id + "|" + p.StartTime.Ticks; } catch { return null; } }).Where(x => x != null).ToList();
                    CrashGuard.Mark(s => s.Paused = marks);
                }
                ConsoleHubPlugin.Log.Info($"Game paused (quick menu): {string.Join(",", done)}");
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Pause game"); }
        }

        public static void Resume()
        {
            lock (paused)
            {
                epoch++;
                foreach (var p in paused)
                {
                    try { NtResumeProcess(p.Handle); } catch (Exception e) { ConsoleHubPlugin.Log.Info("Resume game: PID skipped (" + e.Message + ")"); }
                    p.Dispose();
                }
                if (paused.Count > 0) ConsoleHubPlugin.Log.Info("Game resumed");
                paused.Clear();
            }
            CrashGuard.Mark(s => s.Paused = new List<string>());
        }
    }

    // ============================================================================================
    //  D6 – Do not disturb while playing
    // ============================================================================================
    internal static class DoNotDisturb
    {
        private const string ToastKey = @"Software\Microsoft\Windows\CurrentVersion\PushNotifications";
        private static object toastBefore; private static string schemeBefore; private static bool active;

        public static void On(int pid)
        {
            if (!HubSettings.Current.DoNotDisturb || active) return;
            active = true;
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(ToastKey))
                {
                    toastBefore = k.GetValue("ToastEnabled");
                    var tb = toastBefore is int ti ? ti : -1;   // -1 = value did not exist
                    CrashGuard.Mark(s => { s.Dnd = true; s.Toast = tb; });
                    k.SetValue("ToastEnabled", 0, RegistryValueKind.DWord);
                }
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Do not disturb: notifications off"); }
            try
            {
                var cur = Run("powercfg", "/getactivescheme");
                var m = Regex.Match(cur ?? "", @"([0-9a-f]{8}-[0-9a-f-]{27})", RegexOptions.IgnoreCase);
                if (m.Success && !m.Value.Equals("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", StringComparison.OrdinalIgnoreCase))
                {
                    schemeBefore = m.Value;
                    CrashGuard.Mark(s => s.Scheme = m.Value);
                    Run("powercfg", "/setactive 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"); // high performance (if available)
                }
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Do not disturb: power plan"); }
            try { if (pid > 0) using (var gp = Process.GetProcessById(pid)) gp.PriorityClass = ProcessPriorityClass.AboveNormal; } catch (Exception e) { ConsoleHubPlugin.Log.Info("Do not disturb: priority not set (" + e.Message + ")"); }
        }

        public static void Off()
        {
            if (!active) return;
            active = false;
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(ToastKey))
                {
                    if (toastBefore == null) k.DeleteValue("ToastEnabled", false); else k.SetValue("ToastEnabled", toastBefore, RegistryValueKind.DWord);
                }
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Do not disturb: notifications restored"); }
            if (schemeBefore != null) { Run("powercfg", "/setactive " + schemeBefore); schemeBefore = null; }
            CrashGuard.Mark(s => { s.Dnd = false; s.Toast = -1; s.Scheme = null; });
        }

        /// <summary>After a crash: restore values from lumen-zustand.json.</summary>
        internal static void Restore(int toast, string scheme)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(ToastKey))
                    if (toast < 0) k.DeleteValue("ToastEnabled", false); else k.SetValue("ToastEnabled", toast, RegistryValueKind.DWord);
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Crash guard: notifications restored"); }
            if (!string.IsNullOrEmpty(scheme)) Run("powercfg", "/setactive " + scheme);
        }

        private static string Run(string exe, string args)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
                { var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(5000); return o; }
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Command " + exe + " " + args); return null; }
        }
    }

    // ============================================================================================
    //  D7 – Discord status (local Discord interface, own application ID in Konten.json)
    // ============================================================================================
    internal static class DiscordPresence
    {
        private static NamedPipeClientStream pipe;
        private static readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private static readonly object sync = new object();

        public static void Playing(Game g)
        {
            var id = Accounts.Load().DiscordAppId;
            if (!HubSettings.Current.Discord || string.IsNullOrWhiteSpace(id) || g == null) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                lock (sync)
                {
                    try
                    {
                        if (!Connect(id)) return;
                        string cover = null;
                        if (g.PluginId == Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab")) cover = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{g.GameId}/library_600x900.jpg";
                        else if (LocalAchievements.AppIdOf(g.Id) is string a) cover = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{a}/library_600x900.jpg";
                        var activity = new Dictionary<string, object>
                        {
                            { "details", g.Name }, { "state", L.T("on ") + Duplicates.Console(g) },
                            { "status_display_type", 2 },   // 3.3: in the status "Playing <game name>" (details) instead of just the app name
                            { "timestamps", new Dictionary<string, object> { { "start", DateTimeOffset.UtcNow.ToUnixTimeSeconds() } } },
                        };
                        if (cover != null) activity["assets"] = new Dictionary<string, object> { { "large_image", cover }, { "large_text", g.Name } };
                        Send(1, new Dictionary<string, object> { { "cmd", "SET_ACTIVITY" }, { "nonce", Guid.NewGuid().ToString() }, { "args", new Dictionary<string, object> { { "pid", Native.OwnPid }, { "activity", activity } } } });
                    }
                    catch { Close(); }
                }
            });
        }

        public static void Clear()
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                lock (sync)
                {
                    try { if (pipe != null && pipe.IsConnected) Send(1, new Dictionary<string, object> { { "cmd", "SET_ACTIVITY" }, { "nonce", Guid.NewGuid().ToString() }, { "args", new Dictionary<string, object> { { "pid", Native.OwnPid } } } }); } catch { }
                    Close();
                }
            });
        }

        private static bool Connect(string clientId)
        {
            if (pipe != null && pipe.IsConnected) return true;
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    var p = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut, PipeOptions.None);
                    p.Connect(300);
                    pipe = p;
                    Send(0, new Dictionary<string, object> { { "v", 1 }, { "client_id", clientId } });
                    Read();
                    return true;
                }
                catch { }
            }
            return false;
        }

        private static void Send(int op, object payload)
        {
            var data = Encoding.UTF8.GetBytes(json.Serialize(payload));
            var buf = new byte[8 + data.Length];
            BitConverter.GetBytes(op).CopyTo(buf, 0); BitConverter.GetBytes(data.Length).CopyTo(buf, 4); data.CopyTo(buf, 8);
            pipe.Write(buf, 0, buf.Length); pipe.Flush();
            if (op == 1) Read();
        }

        private static void Read()
        {
            var head = new byte[8]; int n = 0;
            while (n < 8) { var r = pipe.Read(head, n, 8 - n); if (r <= 0) return; n += r; }
            var len = BitConverter.ToInt32(head, 4); var body = new byte[len]; n = 0;
            while (n < len) { var r = pipe.Read(body, n, len - n); if (r <= 0) return; n += r; }
        }

        private static void Close() { try { pipe?.Dispose(); } catch { } pipe = null; }
    }

    // ============================================================================================
    //  D8 – Profiles (own favourites, age-rating filter, play time in the statistics)
    // ============================================================================================
    internal static class Profiles
    {
        internal static IPlayniteAPI Api;

        public static void Choose()
        {
            var s = HubSettings.Current;
            var items = s.Profiles.Select(p =>
            {
                var pp = p;
                return new OverlayItem
                {
                    Icon = "", Text = p.Name, Checked = p.Name == s.ActiveProfile, Value = p.MaxAge > 0 ? L.T($"up to {p.MaxAge} years") : L.T("all games"),
                    Sub = $"{p.Favorites.Count} Favoriten",
                    Invoke = () => { HubOverlay.Close(); Switch(pp.Name); }
                };
            }).ToList();
            items.Add(OverlayItem.H(L.T("Age limit of the active profile")));
            var act = s.ActiveProfileData;
            int[] steps = { 0, 6, 12, 16, 18 };
            OverlayItem age = null;
            age = new OverlayItem
            {
                Icon = "", Text = L.T("Rating ") + act.Name, Value = act.MaxAge > 0 ? L.T($"up to {act.MaxAge}") : L.T("all"),
                Adjust = d => { var i = Array.IndexOf(steps, act.MaxAge); i = (Math.Max(0, i) + d + steps.Length) % steps.Length; act.MaxAge = steps[i]; HubSettings.Save(); HubOverlay.Update(age, act.MaxAge > 0 ? L.T($"up to {act.MaxAge}") : L.T("all")); Library.Apply(); }
            };
            items.Add(age);
            HubOverlay.Show(L.T("Profile"), items, OverlayLayout.Side, L.T("Favorites, age rating and play time separate per profile"));
        }

        public static void Switch(string name)
        {
            var s = HubSettings.Current;
            if (s.ActiveProfile == name) return;
            try
            {
                var db = Api.Database;
                // remember the favourites of the previous profile, set those of the new one
                s.ActiveProfileData.Favorites = db.Games.Where(g => g.Favorite).Select(g => g.Id).ToList();
                s.ActiveProfile = name;
                var fav = new HashSet<Guid>(s.ActiveProfileData.Favorites);
                using (db.BufferedUpdate())
                    foreach (var g in db.Games.ToList())
                        if (g.Favorite != fav.Contains(g.Id)) { g.Favorite = fav.Contains(g.Id); db.Games.Update(g); }
                HubSettings.Save();
                Library.Apply();
                Toast.Info(L.T("Profile switched"), name, "");
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Profile switch"); }
        }
    }
    // ============================================================================================
    //  3.2 – Crash protection: changes to the system (do not disturb, power plan, resolution, HDR, sound, paused game)
    //  are stored in lumen-zustand.json while they apply; at the next start of Lumen they are restored.
    // ============================================================================================
    internal static class CrashGuard
    {
        public class S
        {
            public bool Dnd; public int Toast = -1; public string Scheme; public bool Display; public int Hdr = -1; public string Audio;
            public List<string> Paused = new List<string>();
            public bool Empty => !Dnd && Scheme == null && !Display && Hdr < 0 && Audio == null && (Paused == null || Paused.Count == 0);
        }
        private static S state = new S();
        private static readonly object sync = new object();
        private static string FilePath => Path.Combine(HubSettings.Dir ?? "", "lumen-zustand.json");

        public static void Mark(Action<S> change)
        {
            lock (sync)
            {
                try
                {
                    change(state);
                    if (state.Empty) { if (File.Exists(FilePath)) File.Delete(FilePath); }
                    else { Directory.CreateDirectory(HubSettings.Dir); Store.WriteAtomic(FilePath, new JavaScriptSerializer().Serialize(state)); }
                }
                catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Crash guard"); }
            }
        }

        [DllImport("ntdll.dll")] private static extern int NtResumeProcess(IntPtr h);

        public static void Recover(Reporter rep)
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var old = new JavaScriptSerializer().Deserialize<S>(File.ReadAllText(FilePath));
                File.Delete(FilePath);
                if (old == null || old.Empty) return;
                rep.Line("Crash guard: restoring state of the last session");
                if (old.Dnd || old.Scheme != null) DoNotDisturb.Restore(old.Toast, old.Scheme);
                try { if (old.Display) Display.Reset(); } catch { }
                try { if (old.Hdr >= 0) Hdr.Set(old.Hdr == 1); } catch { }
                try { if (old.Audio != null) AudioOut.SetDefault(old.Audio); } catch { }
                foreach (var e in old.Paused ?? new List<string>())
                {
                    var p = e.Split('|');
                    try
                    {
                        if (p.Length != 2) continue;
                        var proc = Process.GetProcessById(int.Parse(p[0]));
                        if (proc.StartTime.Ticks == long.Parse(p[1])) { NtResumeProcess(proc.Handle); rep.Line("Crash guard: paused game resumed (PID " + p[0] + ")"); }
                    }
                    catch { }
                }
            }
            catch (Exception e) { rep.Line("Crash guard: " + e.Message); }
        }
    }
}
