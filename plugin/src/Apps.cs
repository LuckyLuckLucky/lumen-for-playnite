using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ConsoleHub
{
    internal class AppDef
    {
        public string Id, Name, Url, Icon, Description; public PadMode Mode; public bool AppWindow; public string Profile;
        public string Exe, ExeArgs;   // installed program instead of a web app
        public bool Detached;         // program hands over to a running instance (e.g. Steam) -> do not monitor
        public bool Available => Exe == null || File.Exists(Environment.ExpandEnvironmentVariables(Exe));
        public Color C1, C2;
    }

    /// <summary>
    /// Apps in console look: browser, YouTube (TV interface), Twitch, Discord.
    /// Edge runs with its own profile (logins are kept, separate from the normal Edge).
    /// </summary>
    internal class Apps
    {
        public const string GameIdPrefix = "consolehub-app-";
        // YouTube serves the controller-friendly TV interface only to TV browsers
        private const string TvUserAgent = "Mozilla/5.0 (SMART-TV; Linux; Tizen 6.5) AppleWebKit/537.36 (KHTML, like Gecko) Version/6.5 TV Safari/537.36";

        public static readonly List<AppDef> All = new List<AppDef>
        {
            new AppDef { Id = "browser", Name = "Browser", Url = "https://www.google.com", Icon = "\uE774", Mode = PadMode.Mouse, Profile = "Edge",
                         Description = L.T("Fullscreen browser with controller support: left stick = pointer, A = click, B = back, Y = keyboard, LB/RB = tabs, Menu = enter address."),
                         C1 = Color.FromRgb(0x2B, 0x6C, 0xFF), C2 = Color.FromRgb(0x1C, 0xC8, 0xD8) },
            new AppDef { Id = "youtube", Name = "YouTube", Url = "https://www.youtube.com/tv", Icon = "\uE714", Mode = PadMode.Tv, AppWindow = true, Profile = "EdgeTV",
                         Description = L.T("YouTube in its TV interface – fully controllable with the controller (D-pad, A = OK, B = back)."),
                         C1 = Color.FromRgb(0xE5, 0x2D, 0x27), C2 = Color.FromRgb(0x8E, 0x16, 0x2A) },
            new AppDef { Id = "twitch", Name = "Twitch", Url = "https://www.twitch.tv", Icon = "\uE7F4", Mode = PadMode.Mouse, AppWindow = true, Profile = "Edge",
                         Description = L.T("Twitch in fullscreen – the controller moves the pointer."),
                         C1 = Color.FromRgb(0x91, 0x46, 0xFF), C2 = Color.FromRgb(0x4B, 0x23, 0xA8) },
            new AppDef { Id = "discord", Name = "Discord", Icon = "\uE8BD", Mode = PadMode.Mouse,
                         Description = L.T("Open Discord. In the quick menu (hold View + Menu) you can toggle microphone and sound at any time."),
                         C1 = Color.FromRgb(0x58, 0x65, 0xF2), C2 = Color.FromRgb(0x30, 0x37, 0x9C) },
            // ---- Web apps (own Edge profile, app window, controller = mouse) ----
            new AppDef { Id = "x", Name = "X", Url = "https://x.com", Icon = "\uE8F2", Mode = PadMode.Mouse, AppWindow = true, Profile = "Edge",
                         Description = L.T("X (Twitter) in fullscreen – the controller moves the pointer, Y = keyboard."),
                         C1 = Color.FromRgb(0x24, 0x26, 0x2E), C2 = Color.FromRgb(0x05, 0x05, 0x08) },
            new AppDef { Id = "reddit", Name = "Reddit", Url = "https://www.reddit.com", Icon = "\uE8BD", Mode = PadMode.Mouse, AppWindow = true, Profile = "Edge",
                         Description = L.T("Reddit in fullscreen – the controller moves the pointer, right stick scrolls."),
                         C1 = Color.FromRgb(0xFF, 0x57, 0x00), C2 = Color.FromRgb(0xB0, 0x2E, 0x00) },
            new AppDef { Id = "spotify", Name = "Spotify", Url = "https://open.spotify.com", Icon = "\uE8D6", Mode = PadMode.Mouse, AppWindow = true, Profile = "Edge",
                         Description = L.T("Spotify web player – music keeps playing even when you switch back to Playnite."),
                         C1 = Color.FromRgb(0x1E, 0xD7, 0x60), C2 = Color.FromRgb(0x0B, 0x6B, 0x31) },
            new AppDef { Id = "netflix", Name = "Netflix", Url = "https://www.netflix.com", Icon = "\uE8B2", Mode = PadMode.Mouse, AppWindow = true, Profile = "Edge",
                         Description = L.T("Netflix in fullscreen – the controller moves the pointer."),
                         C1 = Color.FromRgb(0xE5, 0x09, 0x14), C2 = Color.FromRgb(0x5A, 0x03, 0x08) },
            new AppDef { Id = "disney", Name = "Disney+", Url = "https://www.disneyplus.com", Icon = "\uE8B2", Mode = PadMode.Mouse, AppWindow = true, Profile = "Edge",
                         Description = L.T("Disney+ in fullscreen – the controller moves the pointer."),
                         C1 = Color.FromRgb(0x11, 0x3C, 0xCF), C2 = Color.FromRgb(0x0A, 0x1A, 0x5C) },
            new AppDef { Id = "prime", Name = "Prime Video", Url = "https://www.primevideo.com", Icon = "\uE8B2", Mode = PadMode.Mouse, AppWindow = true, Profile = "Edge",
                         Description = L.T("Prime Video in fullscreen – the controller moves the pointer."),
                         C1 = Color.FromRgb(0x00, 0xA8, 0xE1), C2 = Color.FromRgb(0x0F, 0x17, 0x2A) },
            // ---- installed programs ----
            new AppDef { Id = "steambp", Name = "Steam Big Picture", Exe = System.IO.Path.Combine(Native.ProgramFilesX86, @"Steam\steam.exe"), ExeArgs = "steam://open/bigpicture", Detached = true,
                         Icon = "\uE7FC", Mode = PadMode.None, Description = L.T("Steam in controller mode (Big Picture) – store, friends, Steam games."),
                         C1 = Color.FromRgb(0x1B, 0x28, 0x38), C2 = Color.FromRgb(0x2A, 0x47, 0x5E) },
            new AppDef { Id = "epic", Name = "Epic Games", Exe = System.IO.Path.Combine(Native.ProgramFiles64, @"Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe"), Detached = true,
                         Icon = "\uE7FC", Mode = PadMode.Mouse, Description = L.T("Epic Games Launcher – the controller moves the pointer."),
                         C1 = Color.FromRgb(0x31, 0x31, 0x31), C2 = Color.FromRgb(0x12, 0x12, 0x12) },
            new AppDef { Id = "ea", Name = "EA app", Exe = System.IO.Path.Combine(Native.ProgramFiles64, @"Electronic Arts\EA Desktop\EA Desktop\EALauncher.exe"), Detached = true,
                         Icon = "\uE7FC", Mode = PadMode.Mouse, Description = L.T("EA app – the controller moves the pointer."),
                         C1 = Color.FromRgb(0xFF, 0x47, 0x47), C2 = Color.FromRgb(0x7A, 0x12, 0x2E) },
            new AppDef { Id = "curseforge", Name = "CurseForge", Exe = @"%LOCALAPPDATA%\Programs\CurseForge Windows\CurseForge.exe", Detached = true,
                         Icon = "\uE74C", Mode = PadMode.Mouse, Description = L.T("Mods for Minecraft, WoW and more – the controller moves the pointer."),
                         C1 = Color.FromRgb(0xF1, 0x64, 0x36), C2 = Color.FromRgb(0x7A, 0x2A, 0x10) },
            new AppDef { Id = "vortex", Name = "Vortex (Mods)", Exe = System.IO.Path.Combine(Native.ProgramFiles64, @"Black Tree Gaming Ltd\Vortex\Vortex.exe"), Detached = true,
                         Icon = "\uE74C", Mode = PadMode.Mouse, Description = L.T("Nexus Mods manager – install and manage mods. The controller moves the pointer."),
                         C1 = Color.FromRgb(0xDA, 0x8E, 0x35), C2 = Color.FromRgb(0x5E, 0x34, 0x10) },
        };

        private readonly IPlayniteAPI api;
        private readonly Reporter rep;
        private readonly string dataDir;
        public readonly HashSet<int> SessionPids = new HashSet<int>();
        public readonly Dictionary<int, PadMode> PidModes = new Dictionary<int, PadMode>();

        public Apps(IPlayniteAPI api, Reporter rep, string dataDir) { this.api = api; this.rep = rep; this.dataDir = dataDir; }

        public static string EdgePath
        {
            get
            {
                foreach (var p in new[] { System.IO.Path.Combine(Native.ProgramFilesX86, @"Microsoft\Edge\Application\msedge.exe"), System.IO.Path.Combine(Native.ProgramFiles64, @"Microsoft\Edge\Application\msedge.exe") })
                    if (File.Exists(p)) return p;
                return "msedge.exe";
            }
        }

        private string ProfileDir(string name) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConsoleHub", name);

        // ---------------- Entries in Playnite ----------------
        private const string TileStyle = "[lumen-kachel-3.1]";

        public void EnsureEntries()
        {
            var db = api.Database;
            var plat = db.Platforms.FirstOrDefault(p => p.Name == "Apps");
            if (plat == null) { plat = new Platform("Apps"); db.Platforms.Add(plat); }
            foreach (var a in All.Where(x => x.Available && Chosen(x.Id)))
            {
                var gid = GameIdPrefix + a.Id;
                var g = db.Games.FirstOrDefault(x => x.GameId == gid && x.PluginId == Guid.Empty);
                if (g != null)
                {
                    if (!g.IsInstalled) { g.IsInstalled = true; db.Games.Update(g); }
                    var styled = Store.Load<List<string>>("app-kacheln.json");
                    if (!styled.Contains(TileStyle + a.Id))
                    {
                        // 3.1: redraw tiles in the new Lumen style
                        var c1 = RenderTile(a, 600, 900, true); var b1 = RenderTile(a, 1920, 1080, false);
                        if (c1 != null) g.CoverImage = db.AddFile(c1, g.Id);
                        if (b1 != null) g.BackgroundImage = db.AddFile(b1, g.Id);
                        db.Games.Update(g); styled.Add(TileStyle + a.Id); Store.Save("app-kacheln.json", styled);
                        try { File.Delete(c1); File.Delete(b1); } catch { }
                    }
                    continue;
                }
                g = new Game(a.Name)
                {
                    GameId = gid, IsInstalled = true, PlatformIds = new List<Guid> { plat.Id }, Description = a.Description,
                    SortingName = "0 " + a.Name
                };
                db.Games.Add(g);
                var cover = RenderTile(a, 600, 900, true);
                var bg = RenderTile(a, 1920, 1080, false);
                if (cover != null) g.CoverImage = db.AddFile(cover, g.Id);
                if (bg != null) g.BackgroundImage = db.AddFile(bg, g.Id);
                db.Games.Update(g);
                try { File.Delete(cover); File.Delete(bg); } catch { }
                rep.Line("App created: " + a.Name);
            }
        }

        /// <summary>Creates a tile/background image in Lumen style (gradient + symbol + name).</summary>
        private string RenderTile(AppDef a, int w, int h, bool cover)
        {
            try
            {
                string path = null;
                api.MainView.UIDispatcher.Invoke(() =>
                {
                    // Lumen style: dark glass like all hub surfaces, brand colour only as soft light and on the symbol
                    var g = new Grid { Width = w, Height = h };
                    g.Background = new LinearGradientBrush(Color.FromRgb(0x17, 0x1A, 0x24), Color.FromRgb(0x0A, 0x0B, 0x10), 90);
                    var glow = new System.Windows.Shapes.Ellipse { Width = w * 1.3, Height = w * 1.3, Fill = new RadialGradientBrush(Color.FromArgb(0x48, a.C1.R, a.C1.G, a.C1.B), Color.FromArgb(0, a.C1.R, a.C1.G, a.C1.B)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-w, -h * 0.25, -w, 0) };
                    g.Children.Add(glow);
                    g.Children.Add(new Border { BorderBrush = new SolidColorBrush(Tokens.White(0x30)), BorderThickness = new Thickness(cover ? 3 : 0) });
                    var tint = new SolidColorBrush(Color.FromRgb((byte)Math.Min(255, a.C1.R + 60), (byte)Math.Min(255, a.C1.G + 60), (byte)Math.Min(255, a.C1.B + 60)));
                    var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = cover ? HorizontalAlignment.Center : HorizontalAlignment.Right, Margin = cover ? new Thickness(0, 0, 0, 40) : new Thickness(0, 0, 200, 0), Opacity = cover ? 1 : 0.22 };
                    sp.Children.Add(new TextBlock { Text = a.Icon, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = cover ? 170 : 420, Foreground = tint, HorizontalAlignment = HorizontalAlignment.Center,
                                                    Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = a.C1, BlurRadius = 60, ShadowDepth = 0, Opacity = 0.8 } });
                    if (cover) sp.Children.Add(new TextBlock { Text = a.Name, FontFamily = new FontFamily("Segoe UI Variable Display Semibold, Segoe UI Semibold"), FontSize = 64, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 46, 0, 0) });
                    g.Children.Add(sp);
                    g.Measure(new Size(w, h)); g.Arrange(new Rect(0, 0, w, h)); g.UpdateLayout();
                    var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(g);
                    var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
                    path = Path.Combine(Path.GetTempPath(), $"consolehub_{a.Id}_{(cover ? "cover" : "bg")}.png");
                    using (var fs = File.Create(path)) enc.Save(fs);
                });
                return path;
            }
            catch (Exception e) { rep.Line("Tile for " + a.Name + " failed: " + e.Message); return null; }
        }

        // ---------------- Launch ----------------
        /// <summary>P2: app picked in the setup (HubSettings.ChosenApps; null = every app).</summary>
        public static bool Chosen(string id) => HubSettings.Current.ChosenApps == null || HubSettings.Current.ChosenApps.Contains(id);
        public static bool IsChosen(Game g) { var d = ForGame(g); return d == null || Chosen(d.Id); }
        public static AppDef ForGame(Game g) => g?.GameId != null && g.GameId.StartsWith(GameIdPrefix) ? All.FirstOrDefault(a => GameIdPrefix + a.Id == g.GameId) : null;

        /// <summary>Starts an app and returns the process Playnite monitors.</summary>
        public Process Launch(AppDef a)
        {
            Process p;
            if (a.Exe != null)
            {
                var exe = Environment.ExpandEnvironmentVariables(a.Exe);
                var started = Process.Start(new ProcessStartInfo(exe, a.ExeArgs ?? "") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) });
                rep.Line($"App started: {a.Name}");
                if (a.Detached) return null; // hands over to a running instance -> do not block Playnite
                p = started;
            }
            else if (a.Id == "discord")
            {
                var upd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Discord", "Update.exe");
                if (!File.Exists(upd)) throw new FileNotFoundException("Discord is not installed", upd);
                Process.Start(new ProcessStartInfo(upd, "--processStart Discord.exe") { UseShellExecute = false });
                p = WaitFor("Discord", 15);
            }
            else
            {
                var prof = ProfileDir(a.Profile);
                Directory.CreateDirectory(prof);
                var args = $"--user-data-dir=\"{prof}\" --no-first-run --no-default-browser-check --start-fullscreen --disable-features=msEdgeSidebarV2 ";
                if (a.Mode == PadMode.Tv) args += $"--user-agent=\"{TvUserAgent}\" ";
                args += a.AppWindow ? $"--app={a.Url}" : a.Url;
                p = Process.Start(new ProcessStartInfo(EdgePath, args) { UseShellExecute = false });
            }
            if (p != null)
            {
                lock (SessionPids) { SessionPids.Add(p.Id); PidModes[p.Id] = a.Mode; }
                rep.Line($"App started: {a.Name} (PID {p.Id})");
            }
            return p;
        }

        private static Process WaitFor(string name, int seconds)
        {
            for (int i = 0; i < seconds * 4; i++)
            {
                var p = Process.GetProcessesByName(name).FirstOrDefault(x => { try { return x.MainWindowHandle != IntPtr.Zero; } catch { return false; } })
                        ?? Process.GetProcessesByName(name).FirstOrDefault();
                if (p != null) return p;
                System.Threading.Thread.Sleep(250);
            }
            return null;
        }

        public PadMode ModeFor(int pid)
        {
            lock (SessionPids) { if (PidModes.TryGetValue(pid, out var m)) return m; }
            try
            {
                var name = Process.GetProcessById(pid).ProcessName;
                if (name.Equals("Discord", StringComparison.OrdinalIgnoreCase)) return PadMode.Mouse;
                // Edge windows may belong to another process of the same session
                if (name.Equals("msedge", StringComparison.OrdinalIgnoreCase) && SessionPids.Count > 0)
                    lock (SessionPids) return PidModes.Values.LastOrDefault();
            }
            catch { }
            return PadMode.None;
        }

        public bool Active { get { lock (SessionPids) { SessionPids.RemoveWhere(id => { try { return Process.GetProcessById(id).HasExited; } catch { return true; } }); return SessionPids.Count > 0; } } }

        /// <summary>Quits all Edge instances with the console profile (not the normal Edge).</summary>
        public void CloseBrowserSessions()
        {
            try
            {
                var marker = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConsoleHub");
                using (var s = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='msedge.exe'"))
                    foreach (ManagementObject o in s.Get())
                    {
                        var cl = o["CommandLine"] as string;
                        if (cl != null && cl.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0 && cl.IndexOf("--type=", StringComparison.Ordinal) < 0)
                        {
                            try { var p = Process.GetProcessById(Convert.ToInt32(o["ProcessId"])); p.CloseMainWindow(); if (!p.WaitForExit(2500)) p.Kill(); } catch { }
                        }
                    }
            }
            catch (Exception e) { rep.Line("Closing the browser failed: " + e.Message); }
        }
    }

    /// <summary>Launch control for app entries: Playnite sees start/end and returns automatically afterwards.</summary>
    internal class AppPlayController : PlayController
    {
        private readonly Apps apps; private readonly AppDef def;
        public AppPlayController(Game game, Apps apps, AppDef def) : base(game) { this.apps = apps; this.def = def; Name = L.T("Open"); }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        public override void Play(PlayActionArgs args)
        {
            Process p;
            try { p = apps.Launch(def); }
            catch (Exception e)
            {
                ConsoleHubPlugin.Log.Error(e, "App launch failed");
                InvokeOnStopped(new GameStoppedEventArgs { SessionLength = 0 });
                return;
            }
            if (p == null) { InvokeOnStopped(new GameStoppedEventArgs { SessionLength = 0 }); return; }
            InvokeOnStarted(new GameStartedEventArgs { StartedProcessId = p.Id });
            var start = DateTime.Now;
            Task.Run(() =>
            {
                if (def.Id == "discord")
                {
                    // Discord keeps running in the tray -> "ended" as soon as no visible window is left
                    System.Threading.Thread.Sleep(4000);
                    int hidden = 0;
                    while (hidden < 2)
                    {
                        System.Threading.Thread.Sleep(1000);
                        var visible = Process.GetProcessesByName("Discord").Any(x => { try { var h = x.MainWindowHandle; return h != IntPtr.Zero && IsWindowVisible(h) && !IsIconic(h); } catch { return false; } });
                        hidden = visible ? 0 : hidden + 1;
                    }
                }
                else { try { p.WaitForExit(); } catch { } }
                InvokeOnStopped(new GameStoppedEventArgs { SessionLength = (ulong)(DateTime.Now - start).TotalSeconds });
            });
        }
    }
}
