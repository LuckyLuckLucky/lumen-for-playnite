using Playnite.SDK;
using System;
using System.IO;
using System.Reflection;
using System.Windows;

namespace ConsoleHub
{
    /// <summary>
    /// 1.3-2 (owner 2026-11-30, option a): one switch "Swap Ⓐ/Ⓑ" for everything.
    ///  - Lumen input: Gamepad.Logical exchanges A and B right where the pad is read.
    ///  - Lumen prompts: Hints.Cap draws the physical button.
    ///  - Playnite: its own fullscreen setting SwapConfirmCancelButtons is set on the live settings object (Playnite writes
    ///    fullscreenConfig.json itself on exit - editing the file while it runs would be overwritten). Both config files are
    ///    copied to backup\ before the first change.
    ///  - Theme prompts: Playnite draws its own prompts swapped already; only the theme-drawn ones (LumenPromptConfirm / LumenPromptCancel, game details) are exchanged here.
    /// </summary>
    internal static class ButtonSwap
    {
        private static object origA, origB;

        public static void Apply(IPlayniteAPI api, Reporter rep)
        {
            var on = HubSettings.Current.SwapAB;
            try { Playnite(api, on, rep); } catch (Exception e) { rep?.Line("Button swap (Playnite): " + e.Message); }
            try { Prompts(api, rep); } catch (Exception e) { rep?.Line("Button symbols (Playnite): " + e.Message); }
            try { Theme(on); } catch (Exception e) { rep?.Line("Button swap (theme): " + e.Message); }
            try { Hints.Recap(); } catch (Exception e) { rep?.Line("Button swap (hints): " + e.Message); }
        }

        private static void Playnite(IPlayniteAPI api, bool on, Reporter rep)
        {
            // the SDK view is read-only - the live settings object is PlayniteApplication.Current.AppSettings.Fullscreen
            object fs = null; PropertyInfo p = null; var seen = "";
            try
            {
                var appType = Type.GetType("Playnite.PlayniteApplication, Playnite", true);
                var app = appType.GetProperty("Current", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                var settings = app?.GetType().GetProperty("AppSettings", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(app);
                fs = settings?.GetType().GetProperty("Fullscreen", BindingFlags.Public | BindingFlags.Instance)?.GetValue(settings);
                p = fs?.GetType().GetProperty("SwapConfirmCancelButtons", BindingFlags.Public | BindingFlags.Instance);
                seen = $"app={app?.GetType().Name} settings={settings?.GetType().Name} fullscreen={fs?.GetType().Name}";
            }
            catch (Exception e) { seen = e.Message; }
            if (p == null || !p.CanWrite) { rep?.Line("Button swap: Playnite setting not reachable – only Lumen is swapped (" + seen + ")"); return; }
            if ((bool)p.GetValue(fs) == on) return;
            Backup(rep);
            api.MainView.UIDispatcher.Invoke(new Action(() => p.SetValue(fs, on)));
            rep?.Line($"Button swap: Playnite SwapConfirmCancelButtons = {on}");
        }

        /// <summary>1.5-11: Playnite's own "Button prompts" (0 Xbox, 1 PlayStation) follows Lumen's "Button symbols"; Playnite redraws them after a restart.</summary>
        private static void Prompts(IPlayniteAPI api, Reporter rep)
        {
            var appType = Type.GetType("Playnite.PlayniteApplication, Playnite", false);
            var app = appType?.GetProperty("Current", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            var settings = app?.GetType().GetProperty("AppSettings", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(app);
            var fs = settings?.GetType().GetProperty("Fullscreen", BindingFlags.Public | BindingFlags.Instance)?.GetValue(settings);
            var p = fs?.GetType().GetProperty("ButtonPrompts", BindingFlags.Public | BindingFlags.Instance);
            if (p == null || !p.CanWrite || !p.PropertyType.IsEnum) { rep?.Line("Button symbols: Playnite setting not reachable – only Lumen changes"); return; }
            var want = Enum.ToObject(p.PropertyType, HubSettings.Current.PadGlyphs == "playstation" ? 1 : 0);
            if (Equals(p.GetValue(fs), want)) return;
            Backup(rep);
            api.MainView.UIDispatcher.Invoke(new Action(() => p.SetValue(fs, want)));
            rep?.Line($"Button symbols: Playnite ButtonPrompts = {want}");
        }

        private static void Backup(Reporter rep)
        {
            var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Playnite");
            var bak = Path.Combine(data, "backup");
            Directory.CreateDirectory(bak);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            foreach (var f in new[] { "fullscreenConfig.json", "config.json" })
            {
                var src = Path.Combine(data, f);
                if (File.Exists(src)) File.Copy(src, Path.Combine(bak, Path.GetFileNameWithoutExtension(f) + "-lumen-swap-" + stamp + ".json"), true);
            }
            rep?.Line("Button swap: Playnite config backed up to " + bak);
        }

        private static void Theme(bool on)
        {
            var res = Application.Current?.Resources; if (res == null) return;
            if (origA == null) { origA = Application.Current.TryFindResource("LumenPromptConfirm"); origB = Application.Current.TryFindResource("LumenPromptCancel"); }
            if (origA == null || origB == null) return;
            res["LumenPromptConfirm"] = on ? origB : origA;
            res["LumenPromptCancel"] = on ? origA : origB;
            res["LumenKeyConfirm"] = Hints.Cap("A");   // 1.5-11: also the PlayStation symbol
            res["LumenKeyCancel"] = Hints.Cap("B");
        }
    }
}
