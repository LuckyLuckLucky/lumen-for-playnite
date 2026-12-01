using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace ConsoleHub
{
    /// <summary>
    /// P2b: emulator rows for the setup step "Emulators" and Settings → More → Emulators. Per emulator: "found" (Ⓐ = update /
    /// set up again / open folder) or "missing" (Ⓐ = look up the latest official build, show file, size, source and licence,
    /// download only after the user said yes). Page-only emulators (DuckStation, Ryujinx) and the "links"/"winget" methods open
    /// the official page / winget instead. One install at a time; Ⓑ on the progress screen hides it, the work continues.
    /// </summary>
    internal static class EmuSetup
    {
        private static OverlayItem progressItem;
        private static bool progressShown;
        /// <summary>Emulator row last opened – the page focuses it again after Ⓑ / a dialog.</summary>
        internal static string LastRow;
        private static Action progressBack;

        private class Entry { public EmuCfg Emu; public EmuInstaller.Recipe R; public string Dir; public bool Found; }

        private static List<Entry> Entries()
        {
            EmulationConfig cfg = null;
            try { cfg = Serialization.FromJson<EmulationConfig>(LumenPaths.ReadConfig("emulation.json")); } catch (Exception e) { HubPanels.Rep?.Line("Emulators: emulation.json unreadable: " + e.Message); }
            var list = new List<Entry>();
            foreach (var emu in cfg?.Emulators ?? new List<EmuCfg>())
            {
                var r = EmuInstaller.Of(emu.Name);
                var dir = r != null ? EmuInstaller.TargetOf(r, emu.InstallDir) : LumenPaths.Expand(emu.InstallDir ?? "");
                var found = r != null ? EmuInstaller.IsInstalled(r, dir) : Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly).Any();
                if (!found && Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly).Any()) found = true;   // own install with another exe name
                list.Add(new Entry { Emu = emu, R = r, Dir = dir, Found = found });
            }
            return list;
        }

        private static bool UseAuto => HubSettings.Current.InstallMethod != "links" && HubSettings.Current.InstallMethod != "winget";

        /// <summary>The rows (method choice, "install all missing", one per emulator). back = show the calling page again.</summary>
        public static List<OverlayItem> Rows(Action back, Action<EmuCfg, Action> manual)
        {
            var s = HubSettings.Current;
            if (string.IsNullOrEmpty(s.InstallMethod)) { s.InstallMethod = "auto"; HubSettings.Save(); }
            var entries = Entries();
            var rows = new List<OverlayItem>();
            OverlayItem method = null;
            var values = new[] { "auto", "links", "winget" };
            Func<string> val = () => "‹  " + (s.InstallMethod == "winget" ? L.T("winget (Windows package manager)") : s.InstallMethod == "links" ? L.T("official download pages") : L.T("automatic (official builds)")) + "  ›";
            method = new OverlayItem
            {
                Icon = "", Text = L.T("Get missing emulators via"), Value = val(), Sub = L.T("Lumen asks before every download and shows where it comes from"),
                Adjust = d => { var i = Array.IndexOf(values, s.InstallMethod); i = (Math.Max(0, i) + d + values.Length) % values.Length; s.InstallMethod = values[i]; HubSettings.Save(); HubOverlay.Update(method, val()); HubSound.Play("tick", 0.4); },
            };
            method.Invoke = () => method.Adjust(1);
            rows.Add(method);
            var missingAuto = entries.Where(e => !e.Found && e.R != null && e.R.Auto).ToList();
            if (missingAuto.Count > 1)
                rows.Add(new OverlayItem
                {
                    Icon = "", Text = L.T("Install all missing"), Value = missingAuto.Count.ToString(),
                    Sub = L.T("Downloads each from its official source, then sets it up for the controller"),
                    Invoke = () => { if (!UseAuto) { HubSound.Play("edge", 0.4); Toast.Info(L.T("Automatic install is off"), L.T("Choose “automatic” above"), ""); return; } OfferAll(missingAuto, back); }
                });
            foreach (var e in entries)
            {
                var en = e;
                string sub;
                if (en.Found) sub = en.Dir + (en.R != null && en.R.Auto && UseAuto ? L.T("  ·  Ⓐ update, set up again or open the folder")
                                              : EmuConfig.Has(en.Emu.Name) ? L.T("  ·  Ⓐ set up again or open the folder") : L.T("  ·  Ⓐ opens the folder"));
                else if (en.R == null || !en.R.Auto) sub = (en.R?.Note != null ? L.T(en.R.Note) + "  ·  " : "") + L.T("Ⓐ opens the official page · put it into ") + en.Dir;
                else sub = (en.R.Note != null ? L.T(en.R.Note) + "  ·  " : "") + L.T("Ⓐ download & set up");
                rows.Add(new OverlayItem
                {
                    Icon = en.Found ? "" : "", Text = en.Emu.Name, Value = en.Found ? L.T("found") : L.T("missing"),
                    ValueBrush = en.Found ? HubOverlay.GoodBrush : HubOverlay.DimBrush, Sub = sub,
                    Invoke = () =>
                    {
                        LastRow = en.Emu.Name;
                        if (en.Found) FoundMenu(en, back);
                        else if (en.R != null && en.R.Auto && UseAuto) Offer(en, back);
                        else manual(en.Emu, back);
                    }
                });
            }
            return rows;
        }

        /// <summary>Settings → More → Emulators: the same rows on their own page.</summary>
        public static void Page(Action back, Action<EmuCfg, Action> manual)
        {
            LastRow = null;
            Action me = null;
            me = () => { var rows = Rows(me, manual); HubOverlay.Show(L.T("Emulators"), rows, OverlayLayout.Full,
                L.T("Each emulator lives in its own folder below ") + LumenPaths.Emulators + L.T(". BIOS files, firmware and games are never included – you add your own."),
                null, () => { if (HubOverlay.LastCloseByBack) { LastRow = null; back?.Invoke(); } }, select: Math.Max(0, rows.FindIndex(r => LastRow != null && r.Text == LastRow))); };
            me();
        }

        /// <summary>A tool outside emulation.json (Ludusavi, ffmpeg): same offer → download → toast; manual = page/winget fallback.</summary>
        public static void OfferTool(string name, Action back, Action manual)
        {
            var r = EmuInstaller.Of(name);
            if (r == null || !r.Auto || !UseAuto) { manual(); return; }
            Offer(new Entry { Emu = new EmuCfg { Name = name }, R = r, Dir = EmuInstaller.TargetOf(r) }, back);
        }

        private static bool BusyCheck()
        {
            if (!EmuInstaller.Busy) return false;
            HubSound.Play("edge", 0.4);
            if (progressItem != null && !progressShown) ShowProgress(progressBack);
            else Toast.Info(L.T("One moment"), L.T("Another download is still running"), "");
            return true;
        }

        /// <summary>A question with up to three buttons; Ⓑ = back.</summary>
        private static void Choose(string title, string text, Action back, params (string label, Action act)[] buttons)
        {
            var items = buttons.Select(b => new OverlayItem { Icon = "", Text = b.label, Invoke = () => { HubOverlay.Close(); b.act(); } }).ToList();
            HubOverlay.Show(title, items, OverlayLayout.Center, text, L.T("Ⓐ Select   Ⓑ Back"), () => { if (HubOverlay.LastCloseByBack) back(); }, eyebrow: L.T("Emulators"));
        }

        private static void FoundMenu(Entry en, Action back)
        {
            var b = new List<(string, Action)>();
            if (en.R != null && en.R.Auto && UseAuto) b.Add((L.T("Update"), () => Offer(en, back)));
            if (EmuConfig.Has(en.Emu.Name)) b.Add((L.T("Set up again"), () =>
            {
                try { EmuConfig.Apply(en.Emu.Name, en.Dir, HubPanels.Rep); Toast.Info(L.T($"{en.Emu.Name} set up"), Notes() ?? L.T("Fullscreen, controller and folders are set"), ""); }
                catch (Exception e) { HubPanels.Rep?.Line($"Emulator settings failed ({en.Emu.Name}): {e.Message}"); Toast.Info(L.T("Setting up failed"), e.Message, ""); }
                back();
            }));
            b.Add((L.T("Open folder"), () => { OpenFolder(en.Dir); back(); }));
            var patches = EmuTools.PatchFolder(en.Emu.Name, en.Dir);
            if (patches != null) b.Add((L.T("Open patches folder"), () => { HubPanels.Rep?.Line($"Patches folder opened ({en.Emu.Name}): {patches}"); OpenFolder(patches); back(); }));
            var cache = EmuTools.CacheOf(en.Emu.Name, en.Dir);
            if (cache.Files > 0) b.Add((L.T("Clear shader cache") + " (" + EmuInstaller.Mb(cache.Bytes) + ")", () => ClearCache(en, cache, back)));
            var hasBackup = false;
            try { hasBackup = Directory.EnumerateFiles(en.Dir, "*" + EmuConfig.BackupExt, SearchOption.AllDirectories).Any(); } catch { }
            if (hasBackup) b.Add((L.T("Undo Lumen's settings"), () =>
            {
                var n = EmuConfig.Restore(en.Dir, HubPanels.Rep);
                Toast.Info(L.T($"{en.Emu.Name}: settings restored"), L.T($"{n} files are back to how they were before Lumen"), "");
                back();
            }));
            var ver = ""; try { var v = Path.Combine(en.Dir, ".installed-version"); if (File.Exists(v)) ver = L.T("Installed by Lumen: ") + File.ReadAllText(v).Trim() + ". "; } catch { }
            Choose(en.Emu.Name, ver + (EmuConfig.Has(en.Emu.Name) ? L.T("“Set up again” sets fullscreen, controller and folders; your old settings files are backed up first.") : en.Dir), back, b.ToArray());
        }

        private static void ClearCache(Entry en, EmuTools.Cache cache, Action back)
        {
            var run = EmuTools.Running(en.Dir);
            if (run != null)
            {
                HubSound.Play("edge", 0.4);
                Toast.Info(L.T($"Close {en.Emu.Name} first"), L.T("The shader cache is in use while it runs"), "");
                FoundMenu(en, back);
                return;
            }
            Action me = () => FoundMenu(en, back);
            Choose(L.T("Clear shader cache?"),
                   L.T($"{cache.Files} files ({EmuInstaller.Mb(cache.Bytes)}) go to the Recycle Bin.") + "\n"
                   + L.T($"{en.Emu.Name} builds the cache again while you play – the first minutes of a game may stutter.") + "\n"
                   + L.T("Saves, settings and patches are not touched."),
                   me,
                   (L.T("Clear"), () =>
                   {
                       var failed = 0;
                       try { failed = EmuTools.Clear(en.Emu.Name, cache); } catch (Exception e) { failed = 1; HubPanels.Rep?.Line($"Shader cache ({en.Emu.Name}): {e.Message}"); }
                       Toast.Info(failed == 0 ? L.T("Shader cache cleared") : L.T("Not everything worked"),
                                  failed == 0 ? en.Emu.Name + " · " + EmuInstaller.Mb(cache.Bytes) : L.T("Details are in the log"), "");
                       back();
                   }),
                   (L.T("Cancel"), me));
        }

        private static string Notes() => EmuConfig.LastNotes.Count > 0 ? string.Join(" · ", EmuConfig.LastNotes.Select(n => L.T(n))) : null;

        private static void Looking(string name) =>
            HubOverlay.Show(name, new[] { new OverlayItem { Icon = "", Text = L.T("Looking for the latest version …"), Invoke = () => { } } }, OverlayLayout.Center, null, L.T("One moment"), eyebrow: L.T("Emulators"));

        private static void Offer(Entry en, Action back)
        {
            if (BusyCheck()) return;
            Looking(en.Emu.Name);
            Task.Run(() =>
            {
                EmuInstaller.Release rel = null; string err = null;
                try { rel = EmuInstaller.Resolve(en.R); } catch (Exception e) { err = e.Message; HubPanels.Rep?.Line($"Emulator lookup failed ({en.Emu.Name}): {e.Message}"); }
                OnUi(() =>
                {
                    if (rel == null)
                    {
                        Choose(L.T("No download found"), L.T("The official source did not answer: ") + err, back,
                               (L.T("Open the official page"), () => { OpenPage(en.Emu.Name); back(); }), (L.T("Cancel"), back));
                        return;
                    }
                    var text = $"{rel.File} · {EmuInstaller.Mb(rel.Size)} · {L.T("from")} {new Uri(rel.Url).Host}\n"
                             + L.T("Licence: ") + en.R.Licence + (en.R.Note != null ? " · " + L.T(en.R.Note) : "") + "\n"
                             + L.T("Goes to ") + en.Dir + (EmuConfig.Has(en.Emu.Name) ? L.T(", then Lumen sets fullscreen, controller and folders.") : ".")
                             + (en.Emu.Name == "RetroArch" ? "\n" + L.T($"Also downloads {EmuInstaller.Cores.Length} RetroArch cores from the libretro buildbot.") : "")
                             + "\n" + L.T("No BIOS, firmware, keys or games – those stay yours to add.");
                    Choose(L.T($"Get {en.Emu.Name} {rel.Version}?"), text, back,
                           (L.T("Download & set up"), () => Run(new List<Entry> { en }, back)), (L.T("Cancel"), back));
                });
            });
        }

        private static void OfferAll(List<Entry> list, Action back)
        {
            if (BusyCheck()) return;
            var names = string.Join(", ", list.Select(e => e.Emu.Name));
            Choose(L.T($"Install {list.Count} emulators?"),
                   L.T("Each one comes from its official source (GitHub releases, dolphin-emu.org, libretro buildbot) and is checked before it is unpacked: ") + names + "\n"
                   + L.T("This can take a while (about 1–2 GB). No BIOS, firmware, keys or games."),
                   back, (L.T("Download & set up"), () => Run(list, back)), (L.T("Cancel"), back));
        }

        private static void OnUi(Action a) => System.Windows.Application.Current?.Dispatcher?.BeginInvoke(a);

        private static void ShowProgress(Action back)
        {
            progressShown = true;
            var it = progressItem;
            HubOverlay.Show(L.T("Installing emulators"), new[] { it }, OverlayLayout.Full,
                L.T("You can leave this screen – the download continues and a message appears when it is done."),
                L.T("Ⓑ Hide"), () => { progressShown = false; if (HubOverlay.LastCloseByBack) back(); }, select: 0);
        }

        private static void Run(List<Entry> list, Action back)
        {
            if (BusyCheck()) return;
            progressItem = new OverlayItem { Icon = "", Text = L.T("Starting …"), Value = "", Invoke = () => HubSound.Play("edge", 0.4) };
            progressBack = back;
            ShowProgress(back);
            Task.Run(() =>
            {
                var ok = new List<string>(); var failed = new List<string>();
                for (var i = 0; i < list.Count; i++)
                {
                    var en = list[i];
                    var prefix = list.Count > 1 ? $"{i + 1}/{list.Count} · " : "";
                    try
                    {
                        EmuInstaller.Install(en.R, en.Dir, (t, p) => HubOverlay.Update(progressItem, p >= 0 ? (p * 100).ToString("0") + " %" : "", prefix + t), HubPanels.Rep);
                        ok.Add(en.Emu.Name);
                    }
                    catch (Exception e) { failed.Add(en.Emu.Name); HubPanels.Rep?.Line($"Emulator install failed ({en.Emu.Name}): {e.Message}"); }
                }
                var notes = Notes();
                OnUi(() =>
                {
                    var item = progressItem; progressItem = null;
                    HubSound.Play(failed.Count == 0 ? "notify" : "error", 0.5);
                    if (failed.Count == 0) Toast.Info(ok.Count == 1 ? L.T($"{ok[0]} is ready") : L.T($"{ok.Count} emulators are ready"), notes ?? L.T("Fullscreen and controller are set up"), "");
                    else Toast.Info(L.T("Not everything worked"), L.T("Failed: ") + string.Join(", ", failed) + L.T(" – details in the log"), "");
                    if (progressShown) { progressShown = false; back(); }
                });
            });
        }

        internal static void OpenFolder(string dir)
        {
            try { Directory.CreateDirectory(dir); Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true }); }
            catch (Exception e) { HubPanels.Rep?.Line("Open folder failed: " + e.Message); }
        }

        private static void OpenPage(string name)
        {
            DownloadCatalog.Fill();
            var dl = Setup.Catalog.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
            if (dl == null) return;
            try { Process.Start(new ProcessStartInfo(dl.Page) { UseShellExecute = true }); } catch (Exception e) { HubPanels.Rep?.Line("Open page failed: " + e.Message); }
        }
    }
}
