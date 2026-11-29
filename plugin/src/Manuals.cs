using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ConsoleHub
{
    /// <summary>
    /// B5 – Spielanleitungen: vorhandene PDFs im Spielordner werden gefunden; fehlende lädt der Hub bei neuen Spielen einmal von
    /// ScreenScraper (eigenes Konto + Entwicklerzugang in Konten.json) und legt sie in den Spielordner bzw. neben die ROM.
    /// Gelesen wird offline im Vollbild (Seiten werden einmal als Bilder vorbereitet).
    /// </summary>
    internal class Manuals
    {
        private readonly IPlayniteAPI api; private readonly Reporter rep; private readonly string ledger;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public static Manuals Current;

        public Manuals(IPlayniteAPI api, Reporter rep, string dataDir) { this.api = api; this.rep = rep; ledger = Path.Combine(dataDir, "anleitungen.txt"); Current = this; }

        // ScreenScraper-System-IDs
        private static readonly Dictionary<string, int> Systems = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "NES", 3 }, { "SNES", 4 }, { "N64", 14 }, { "GameCube", 13 }, { "GC", 13 }, { "Wii", 16 }, { "Wii U", 18 }, { "Switch", 225 }, { "GB", 9 }, { "GBC", 10 }, { "GBA", 12 },
            { "DS", 15 }, { "NDS", 15 }, { "3DS", 17 }, { "PS1", 57 }, { "PS2", 58 }, { "PS3", 59 }, { "PSP", 61 }, { "Vita", 62 }, { "PS Vita", 62 }, { "Mega Drive", 1 }, { "Genesis", 1 },
            { "Master System", 2 }, { "Game Gear", 21 }, { "Saturn", 22 }, { "Dreamcast", 23 }, { "Xbox", 32 }, { "Xbox 360", 33 }, { "PC Engine", 31 }, { "Neo Geo", 142 },
        };

        public string Find(Game g)
        {
            try
            {
                var cands = new List<string>();
                foreach (var rom in g.Roms ?? new System.Collections.ObjectModel.ObservableCollection<GameRom>())
                {
                    string p = rom.Path; try { p = api.ExpandGameVariables(g, rom.Path); } catch { }
                    if (string.IsNullOrEmpty(p)) continue;
                    var dir = Path.GetDirectoryName(p); var bn = Path.GetFileNameWithoutExtension(p);
                    if (Directory.Exists(dir)) cands.AddRange(Directory.GetFiles(dir, bn + "*.pdf"));
                }
                if (cands.Count == 0 && !string.IsNullOrEmpty(g.InstallDirectory) && !(g.GameActions?.Any(a => a.Type == GameActionType.Emulator) ?? false))
                {
                    string dir = g.InstallDirectory; try { dir = api.ExpandGameVariables(g, dir); } catch { }
                    if (Directory.Exists(dir) && dir.TrimEnd('\\').Length > 3)
                        cands.AddRange(SafeFiles(dir, 3).Where(f => !Regex.IsMatch(Path.GetFileName(f), "eula|license|lizenz|readme|credits|changelog", RegexOptions.IgnoreCase)));
                }
                return cands.OrderByDescending(f => Regex.IsMatch(f, "deutsch|german|_de\\b|\\(de\\)", RegexOptions.IgnoreCase) ? 3 : Regex.IsMatch(f, "english|_en\\b|\\(en\\)", RegexOptions.IgnoreCase) ? 2 : 0)
                            .ThenByDescending(f => Regex.IsMatch(Path.GetFileName(f), "manual|anleitung|handbuch", RegexOptions.IgnoreCase))
                            .FirstOrDefault();
            }
            catch { return null; }
        }

        private static IEnumerable<string> SafeFiles(string dir, int depth)
        {
            IEnumerable<string> files = new string[0];
            try { files = Directory.GetFiles(dir, "*.pdf"); } catch { }
            foreach (var f in files) yield return f;
            if (depth <= 0) yield break;
            string[] subs = new string[0]; try { subs = Directory.GetDirectories(dir); } catch { }
            foreach (var s in subs) foreach (var f in SafeFiles(s, depth - 1)) yield return f;
        }

        /// <summary>Fehlende Anleitungen von ScreenScraper laden (nur Emulator-Spiele, einmal pro Spiel; erneuter Versuch nach 30 Tagen).</summary>
        public void Run(CancellationToken stop)
        {
            var acc = Accounts.Load();
            if (!acc.HasScreenScraper) { rep.Line("Manuals: no ScreenScraper account in Konten.json – only PDFs from the game folders"); return; }
            if (string.IsNullOrWhiteSpace(acc.ScreenScraperDevId)) { rep.Line("Manuals: ScreenScraper developer access missing (ScreenScraperDevId/-DevPassword) – download off"); return; }
            var tried = File.Exists(ledger) ? File.ReadAllLines(ledger).Select(l => l.Split('|')).Where(p => p.Length >= 2).GroupBy(p => p[0]).ToDictionary(x => x.Key, x => x.Last()[1]) : new Dictionary<string, string>();
            int n = 0;
            foreach (var g in api.Database.Games.Where(x => x.IsInstalled && !x.Hidden && (x.GameActions?.Any(a => a.Type == GameActionType.Emulator) ?? false)).ToList())
            {
                if (stop.IsCancellationRequested) break;
                if (Find(g) != null) continue;
                if (tried.TryGetValue(g.Id.ToString(), out var d) && DateTime.TryParseExact(d, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var dt) && (DateTime.Now - dt).TotalDays < 30) continue;
                try { if (Download(g, acc)) n++; }
                catch (Exception e) { rep.Line($"Manual {g.Name}: {e.Message}"); if (e is WebException we && (we.Response as HttpWebResponse)?.StatusCode == (HttpStatusCode)403) break; }
                File.AppendAllText(ledger, $"{g.Id}|{DateTime.Now:yyyyMMdd}\r\n");
                Thread.Sleep(1200);
            }
            if (n > 0) rep.Line($"Manuals loaded: {n}");
        }

        private bool Download(Game g, Accounts acc)
        {
            var rom = g.Roms?.FirstOrDefault(); if (rom == null) return false;
            string path = rom.Path; try { path = api.ExpandGameVariables(g, rom.Path); } catch { }
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            var sys = Systems.FirstOrDefault(s => s.Key.Equals(Duplicates.Console(g), StringComparison.OrdinalIgnoreCase)).Value;
            if (sys == 0) return false;
            var url = "https://api.screenscraper.fr/api2/jeuInfos.php?output=json&softname=KonsolenHub" +
                      $"&devid={Uri.EscapeDataString(acc.ScreenScraperDevId)}&devpassword={Uri.EscapeDataString(acc.ScreenScraperDevPassword ?? "")}" +
                      $"&ssid={Uri.EscapeDataString(acc.ScreenScraperUser)}&sspassword={Uri.EscapeDataString(acc.ScreenScraperPassword)}" +
                      $"&systemeid={sys}&romtype=rom&romnom={Uri.EscapeDataString(Path.GetFileName(path))}&romtaille={new FileInfo(path).Length}";
            string txt;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var wc = new TimedWebClient { Encoding = System.Text.Encoding.UTF8 }) txt = wc.DownloadString(url);
            var jeu = ((json.DeserializeObject(txt) as Dictionary<string, object>)?["response"] as Dictionary<string, object>)?["jeu"] as Dictionary<string, object>;
            var medias = (jeu?["medias"] as IEnumerable)?.OfType<Dictionary<string, object>>().Where(m => (m["type"] as string) == "manuel").ToList();
            if (medias == null || medias.Count == 0) return false;
            var best = medias.OrderByDescending(m => (m.TryGetValue("region", out var r) ? r as string : "") == "de" ? 3 : (m.TryGetValue("region", out var r2) ? r2 as string : "") == "eu" ? 2 : (m.TryGetValue("region", out var r3) ? r3 as string : "") == "wor" ? 1 : 0).First();
            var target = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + " - Anleitung.pdf");
            using (var wc = new TimedWebClient()) wc.DownloadFile(best["url"] as string, target + ".part");
            if (new FileInfo(target + ".part").Length < 10240) { File.Delete(target + ".part"); return false; }
            File.Move(target + ".part", target);
            rep.Line($"Manual loaded: {g.Name} -> {target}");
            return true;
        }

        // ======================= Leser =======================
        private static List<string> pages; private static int page; private static Image img; private static TextBlock pageNo; private static ScrollViewer sv; private static bool zoom;

        public void Open(Game g)
        {
            var pdf = Find(g);
            if (pdf == null) { HubOverlay.Show(L.T("Manual"), new[] { new OverlayItem { Icon = "", Text = L.T("No manual found"), Sub = L.T("Put a PDF in the game folder (or next to the ROM) – it will then appear here.") } }, OverlayLayout.Center); return; }
            var cache = Path.Combine(GameMedia.Dir(g), "anleitung-seiten");
            var stamp = Path.Combine(cache, "quelle.txt");
            var ok = File.Exists(stamp) && File.ReadAllText(stamp) == pdf + "|" + File.GetLastWriteTimeUtc(pdf).Ticks;
            if (!ok)
            {
                HubOverlay.Show(L.T("Preparing manual …"), new[] { new OverlayItem { Icon = "", Text = Path.GetFileName(pdf), Sub = L.T("The pages are saved once as images.") } }, OverlayLayout.Center);
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        if (Directory.Exists(cache)) Directory.Delete(cache, true);
                        var ps = new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{Path.Combine(HubSound.AssetDir, "pdf2png.ps1")}\" -Pdf \"{pdf}\" -Out \"{cache}\"") { CreateNoWindow = true, UseShellExecute = false };
                        using (var p = Process.Start(ps)) p.WaitForExit(180000);
                        if (Directory.GetFiles(cache, "*.png").Length > 0) File.WriteAllText(stamp, pdf + "|" + File.GetLastWriteTimeUtc(pdf).Ticks);
                    }
                    catch (Exception e) { rep.Line("Preparing manual: " + e.Message); }
                    Application.Current.Dispatcher.BeginInvoke(new Action(() => { if (File.Exists(stamp)) Show(g, cache); else HubOverlay.Close(); }));
                });
                return;
            }
            Show(g, cache);
        }

        private static void Show(Game g, string cache)
        {
            pages = Directory.GetFiles(cache, "*.png").OrderBy(f => f).ToList();
            if (pages.Count == 0) return;
            page = 0; zoom = false;
            var root = new Grid { Background = new SolidColorBrush(Color.FromRgb(0x10, 0x11, 0x16)) };
            img = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            sv = new ScrollViewer { Content = img, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 30, 0, 70) };
            root.Children.Add(sv);
            var bar = new DockPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(60, 0, 60, 22) };
            pageNo = HubOverlay.T("", 20, HubOverlay.TextBrush); DockPanel.SetDock(pageNo, Dock.Right);
            bar.Children.Add(pageNo);
            // 4.0 S3R/F9: shared key-cap hint bar
            bar.Children.Add(Hints.Bar(new[] { new Hint(null, L.T($"{g.Name} – Manual")), new Hint("◀▶", L.T("Browse")), new Hint("LB RB", L.T("5 pages")),
                new Hint("Y", "Zoom"), new Hint("▲▼", L.T("Scroll")), new Hint("B", L.T("Back")) }, false));
            root.Children.Add(bar);
            HubOverlay.ShowContent(root, OverlayLayout.Full, Pad);
            Render();
        }

        private static void Render()
        {
            img.Source = GameMedia.Bitmap(pages[page]);
            img.Stretch = zoom ? Stretch.UniformToFill : Stretch.Uniform;
            img.Width = zoom ? SystemParameters.PrimaryScreenWidth * 0.9 : double.NaN;
            img.Height = zoom ? double.NaN : SystemParameters.PrimaryScreenHeight - 110;
            sv.ScrollToTop();
            pageNo.Text = L.T($"Page {page + 1} / {pages.Count}");
        }

        private static bool Pad(PadButton b)
        {
            switch (b)
            {
                case PadButton.Right: if (page < pages.Count - 1) { page++; Render(); HubSound.Play("tick", 0.25); } return true;
                case PadButton.Left: if (page > 0) { page--; Render(); HubSound.Play("tick", 0.25); } return true;
                case PadButton.RB: page = Math.Min(pages.Count - 1, page + 5); Render(); return true;
                case PadButton.LB: page = Math.Max(0, page - 5); Render(); return true;
                case PadButton.Y: zoom = !zoom; Render(); return true;
                case PadButton.Down: sv.ScrollToVerticalOffset(sv.VerticalOffset + 220); return true;
                case PadButton.Up: sv.ScrollToVerticalOffset(sv.VerticalOffset - 220); return true;
            }
            return false;
        }
    }
}
