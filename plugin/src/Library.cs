using Playnite.SDK;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ConsoleHub
{
    /// <summary>
    /// 2.0: selection at the top via two dropdowns – "Console" (LB) and "List" (RB). Both are combined into one filter preset
    /// (name = console, so music/shelf switch per console as before). The smart lists rely on
    /// tags that the hub maintains itself ("Liste · …").
    /// </summary>
    internal static class Library
    {
        public class ListMode { public string Key, Name, Short, Icon, Tag, Hint; public SortOrder Sort = SortOrder.Name; public SortOrderDirection Dir = SortOrderDirection.Ascending; public bool Fav; }

        public static readonly List<ListMode> Modes = new List<ListMode>
        {
            new ListMode { Key = "all", Name = "All", Icon = "", Hint = "alphabetical" },
            new ListMode { Key = "recent", Name = "Zuletzt gespielt", Short = "Recent", Icon = "", Sort = SortOrder.LastActivity, Dir = SortOrderDirection.Descending },
            new ListMode { Key = "new", Name = "Recently added", Short = "New", Icon = "\uE710", Tag = "Liste · Neu", Sort = SortOrder.Added, Dir = SortOrderDirection.Descending, Hint = "last 30 days" },   // 1.4-8
            new ListMode { Key = "fav", Name = "Favoriten", Icon = "", Fav = true },
            new ListMode { Key = "short", Name = "Quick play today", Short = "Quick", Icon = "", Tag = "Liste · Kurz", Hint = "under 5 hours to beat" },
            new ListMode { Key = "unfinished", Name = "Started, never finished", Short = "Started", Icon = "", Tag = "Liste · Angefangen", Sort = SortOrder.LastActivity, Dir = SortOrderDirection.Descending },
            new ListMode { Key = "update", Name = "Update verfügbar", Short = "Updates", Icon = "", Tag = "Liste · Update" },
            new ListMode { Key = "longago", Name = "Not played in a while", Short = "Long ago", Icon = "", Tag = "Liste · Lange nicht gespielt", Sort = SortOrder.LastActivity, Dir = SortOrderDirection.Ascending, Hint = "over 3 months" },
            new ListMode { Key = "most", Name = "Meistgespielt", Icon = "", Sort = SortOrder.Playtime, Dir = SortOrderDirection.Descending },
        };

        internal static IPlayniteAPI Api;
        public static event Action Changed;
        public static string CurrentConsole => Choice()?.Name ?? "Alle Spiele";
        /// <summary>1.2: names are English source keys or stored German data names - translate when shown, so a language switch applies.</summary>
        public static string Display(ListMode m) => L.T(L.D(m.Name));
        public static string DisplayShort(ListMode m) => m.Short != null ? L.T(m.Short) : Display(m);
        public static ListMode CurrentMode => Modes.FirstOrDefault(m => m.Key == HubSettings.Current.LastList) ?? Modes[0];

        private static readonly Guid RecompPresetId = Guid.Parse("5b0e3c2a-7d41-4c55-9a6e-2f7c1d9e8a10");

        /// <summary>Emulation consoles (without All/PC/Apps).</summary>
        public static List<ConsoleTabs.Choice> ConsoleChoices() => ConsoleTabs.Choices.Where(x => x.Name != "Alle Spiele" && x.Name != "PC" && x.Name != "Apps").ToList();

        /// <summary>3.0: filter per world (PC, Emulation › Console, Recompilation, Apps).</summary>
        private static ConsoleTabs.Choice Choice()
        {
            var c = ConsoleTabs.Choices;
            switch (HubSettings.Current.LastWorld)
            {
                case "pc": return c.FirstOrDefault(x => x.Name == "PC");
                case "apps": return c.FirstOrDefault(x => x.Name == "Apps");
                case "emu": { var cc = ConsoleChoices(); return cc.FirstOrDefault(x => x.Name == HubSettings.Current.LastConsole) ?? cc.FirstOrDefault(); }
                case "recomp":
                    {
                        var p = Api?.Database.Platforms.FirstOrDefault(x => x.Name == "Recompilation");
                        return new ConsoleTabs.Choice { Id = RecompPresetId, Name = "Recompilation", Short = "Recompilation", Settings = new FilterPresetSettings { Platform = new IdItemFilterItemProperties(new List<Guid> { p?.Id ?? Guid.NewGuid() }) } };
                    }
            }
            return c.FirstOrDefault(x => x.Name == HubSettings.Current.LastConsole) ?? c.FirstOrDefault();
        }

        /// <summary>LB/RB: next/previous list (empty ones are skipped).</summary>
        public static void CycleList(int d)
        {
            var counts = Counts();
            var avail = Modes.Where(m => m.Key == "all" || (counts.TryGetValue(m.Key, out var n) && n > 0)).ToList();
            var i = avail.FindIndex(m => m.Key == CurrentMode.Key);
            var next = avail[((i < 0 ? 0 : i) + d + avail.Count) % avail.Count];
            if (next.Key == CurrentMode.Key) return;
            HubSettings.Current.LastList = next.Key; HubSettings.Save();
            HubSound.Play("tick", 0.3);
            Apply();
        }

        public static Dictionary<string, int> Counts() => CountByMode();

        // ---------- Apply ----------
        public static void Apply()
        {
            try
            {
                if (Api == null || Api.ApplicationInfo.Mode != ApplicationMode.Fullscreen) return;
                var c = Choice(); if (c == null) return;
                var m = CurrentMode;
                var s = Copy(c.Settings);
                if (m.Fav) s.Favorite = true;
                if (m.Tag != null)
                {
                    var t = Api.Database.Tags.FirstOrDefault(x => x.Name == m.Tag);
                    s.Tag = new IdItemFilterItemProperties(new List<Guid> { t?.Id ?? Guid.NewGuid() });
                }
                var maxAge = HubSettings.Current.ActiveProfileData.MaxAge;
                if (maxAge > 0)
                {
                    var ok = Api.Database.AgeRatings.Where(r => Age(r.Name) is int a && a <= maxAge).Select(r => r.Id).ToList();
                    s.AgeRating = new IdItemFilterItemProperties(ok.Count > 0 ? ok : new List<Guid> { Guid.NewGuid() });
                }
                var preset = new FilterPreset { Id = c.Id, Name = c.Name, Settings = s, SortingOrder = m.Sort, SortingOrderDirection = m.Dir, GroupingOrder = GroupableField.None };
                Api.MainView.UIDispatcher.Invoke(() => Api.MainView.ApplyFilterPreset(preset));
                try { Changed?.Invoke(); } catch { }
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Apply selection"); }
        }

        private static FilterPresetSettings Copy(FilterPresetSettings s) =>
            Playnite.SDK.Data.Serialization.FromJson<FilterPresetSettings>(Playnite.SDK.Data.Serialization.ToJson(s ?? new FilterPresetSettings()));

        /// <summary>Age limit from a rating (PEGI 12, USK 16, ESRB T ...); null = unknown.</summary>
        internal static int? Age(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var m = Regex.Match(name, @"(\d{1,2})");
            if (m.Success) return int.Parse(m.Groups[1].Value);
            var n = name.ToUpperInvariant();
            if (Regex.IsMatch(n, @"\bAO\b")) return 18;
            if (Regex.IsMatch(n, @"\bM\b|MATURE")) return 17;
            if (Regex.IsMatch(n, @"\bT\b|TEEN")) return 13;
            if (n.Contains("E10")) return 10;
            if (Regex.IsMatch(n, @"\bE\b|EVERYONE|\bEC\b")) return 0;
            return null;
        }

        // ---------- Dropdowns ----------
        public static void PickConsole()
        {
            var cur = Choice();
            var list = new List<OverlayItem>();
            foreach (var c in ConsoleTabs.Choices)
            {
                var cc = c;
                list.Add(new OverlayItem
                {
                    Icon = c.Name == "Alle Spiele" ? "" : c.Name == "PC" ? "" : c.Name == "Apps" ? "" : "",
                    Text = L.D(c.Name), Value = c.Count.ToString(), Checked = cur?.Id == c.Id,
                    Invoke = () => { HubOverlay.Close(); HubSettings.Current.LastConsole = cc.Name; HubSettings.Save(); Apply(); }
                });
            }
            HubOverlay.DropdownLeft = 56;
            HubOverlay.Show(L.T("Console"), list, OverlayLayout.Dropdown, null, L.T("Ⓐ Choose   Ⓑ Close"), select: list.FindIndex(i => i.Checked));
        }

        public static void PickList()
        {
            var cur = CurrentMode;
            var counts = CountByMode();
            var list = Modes.Select(m =>
            {
                var mm = m;
                return new OverlayItem
                {
                    Icon = m.Icon, Text = Display(m), Sub = L.T(m.Hint), Checked = m.Key == cur.Key, Value = counts.TryGetValue(m.Key, out var n) ? n.ToString() : "",
                    Invoke = () => { HubOverlay.Close(); HubSettings.Current.LastList = mm.Key; HubSettings.Save(); Apply(); }
                };
            }).ToList();
            HubOverlay.DropdownLeft = 380;
            HubOverlay.Show(L.T("List"), list, OverlayLayout.Dropdown, L.T("for ") + L.D(CurrentConsole), L.T("Ⓐ Choose   Ⓑ Close"), select: list.FindIndex(i => i.Checked));
        }

        private static Dictionary<string, int> CountByMode()
        {
            var r = new Dictionary<string, int>();
            try
            {
                var c = Choice();
                var pids = c?.Settings?.Platform?.Ids;
                var installedOnly = c?.Settings?.IsInstalled ?? true;
                var games = Api.Database.Games.Where(g => (!installedOnly || g.IsInstalled) && !g.Hidden && (pids == null || (g.PlatformIds != null && g.PlatformIds.Any(pids.Contains)))).ToList();
                foreach (var m in Modes)
                {
                    if (m.Fav) r[m.Key] = games.Count(g => g.Favorite);
                    else if (m.Tag != null) { var t = Api.Database.Tags.FirstOrDefault(x => x.Name == m.Tag); r[m.Key] = t == null ? 0 : games.Count(g => g.TagIds != null && g.TagIds.Contains(t.Id)); }
                    else r[m.Key] = games.Count;
                }
            }
            catch { }
            return r;
        }

        // ---------- Tags for the smart lists ----------
        public static void RefreshTags()
        {
            try
            {
                var db = Api.Database;
                Guid TagId(string n) { var t = db.Tags.FirstOrDefault(x => x.Name == n); if (t == null) { t = new Tag(n); db.Tags.Add(t); } return t.Id; }
                var tShort = TagId("Liste · Kurz"); var tUnf = TagId("Liste · Angefangen"); var tUpd = TagId("Liste · Update"); var tOld = TagId("Liste · Lange nicht gespielt");
                var tNew = TagId("Liste · Neu");   // 1.4-8: added in the last 30 days (newest 30 per console)
                var ours = new[] { tShort, tUnf, tUpd, tOld, tNew };
                var done = db.CompletionStatuses.Where(c => Regex.IsMatch(c.Name ?? "", "Beaten|Completed|Abgeschlossen|Beendet|Durchgespielt|100", RegexOptions.IgnoreCase)).Select(c => c.Id).ToList();
                var now = DateTime.Now; int changed = 0;
                // newest 30 per console from the last 30 days; the first week after the very first import is the initial library, not "new"
                var all = db.Games.Where(g => g.Added.HasValue).ToList();
                var firstImport = all.Count > 0 ? all.Min(g => g.Added.Value).AddDays(7) : now;
                var fresh = new HashSet<Guid>(all.Where(g => g.Added.Value > firstImport && (now - g.Added.Value).TotalDays <= 30)
                    .GroupBy(g => g.PlatformIds?.FirstOrDefault() ?? Guid.Empty).SelectMany(gr => gr.OrderByDescending(g => g.Added.Value).Take(30)).Select(g => g.Id));
                ConsoleHubPlugin.Log.Info($"List 'recently added': {fresh.Count} games (first import {firstImport.AddDays(-7):yyyy-MM-dd})");
                using (db.BufferedUpdate())
                {
                    foreach (var g in db.Games.ToList())
                    {
                        var want = new HashSet<Guid>();
                        var ttb = MoreData.ReadTtb(g.Id);
                        var main = ttb != null && ttb.Normally > 0 ? ttb.Normally : ttb?.Hastily ?? 0;
                        if (main > 0 && main <= 5 * 3600) want.Add(tShort);
                        if (g.Playtime >= 30 * 60 && !(g.CompletionStatusId != Guid.Empty && done.Contains(g.CompletionStatusId))) want.Add(tUnf);
                        if (UpdateScanner.Get(g.Id) != null && !HubSettings.Current.IgnoredUpdates.Contains(g.Id.ToString())) want.Add(tUpd);
                        if (g.Playtime > 0 && g.LastActivity.HasValue && (now - g.LastActivity.Value).TotalDays > 90) want.Add(tOld);
                        if (fresh.Contains(g.Id)) want.Add(tNew);
                        var have = new HashSet<Guid>((g.TagIds ?? new List<Guid>()).Where(ours.Contains));
                        if (have.SetEquals(want)) continue;
                        var ids = (g.TagIds ?? new List<Guid>()).Where(x => !ours.Contains(x)).Concat(want).ToList();
                        g.TagIds = ids;
                        db.Games.Update(g); changed++;
                    }
                }
                if (changed > 0) ConsoleHubPlugin.Log.Info($"List tags updated: {changed} games");
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "List tags"); }
        }
    }


}

namespace ConsoleHub
{
    /// <summary>D2 – Theme element "ConsoleHub_PadStatus": controller icon with battery level at the top of the bar.</summary>
    public class PadStatusControl : Playnite.SDK.Controls.PluginUserControl
    {
        private readonly System.Windows.Controls.TextBlock icon = new System.Windows.Controls.TextBlock { FontFamily = HubOverlay.Icons, FontSize = 22, VerticalAlignment = System.Windows.VerticalAlignment.Center };
        private readonly System.Windows.Controls.TextBlock text = new System.Windows.Controls.TextBlock { FontSize = 16, VerticalAlignment = System.Windows.VerticalAlignment.Center, Margin = new System.Windows.Thickness(6, 0, 8, 0) };
        private readonly System.Windows.Threading.DispatcherTimer timer = new System.Windows.Threading.DispatcherTimer { Interval = System.TimeSpan.FromSeconds(10) };

        public PadStatusControl()
        {
            var sp = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new System.Windows.Thickness(8, 0, 2, 0) };
            sp.Children.Add(icon); sp.Children.Add(text);
            Content = sp;
            timer.Tick += (s, e) => Refresh();
            Loaded += (s, e) => { Refresh(); timer.Start(); };
            Unloaded += (s, e) => timer.Stop();
        }

        private void Refresh()
        {
            var b = Gamepad.Battery(out var wired);
            Visibility = b == null ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
            if (b == null) return;
            icon.Text = "";
            var low = !wired && b >= 0 && b <= 1;
            icon.Foreground = text.Foreground = low ? HubOverlay.WarnBrush : HubOverlay.TextBrush;
            // Many controllers (e.g. with a wireless receiver) report as "wired" and give no battery level -> only the icon
            text.Text = b < 0 ? "" : new[] { L.T("empty"), L.T("low"), L.T("medium"), L.T("full") }[System.Math.Min(3, b.Value)];
            text.Visibility = b < 0 ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        }
    }
}

namespace ConsoleHub
{
    /// <summary>Theme element "ConsoleHub_BigArtButton": round button at the top right next to the clock (mouse, touch or controller focus + Ⓐ).</summary>
    public class BigArtButtonControl : Playnite.SDK.Controls.PluginUserControl
    {
        public BigArtButtonControl()
        {
            var b = PressButton.Round("", "Big Art");
            b.Click += (s, e) => { if (Library.Api != null) BigArt.Open(Library.Api); };
            Content = b;
        }
    }

    /// <summary>Hub buttons with focus ring and press animation.</summary>
    internal static class PressButton
    {
        public static System.Windows.Controls.Button Round(string glyph, string tip)
        {
            var xaml = @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
  <Grid x:Name='g' RenderTransformOrigin='0.5,0.5' Width='44' Height='44'>
    <Grid.RenderTransform><ScaleTransform x:Name='s' ScaleX='1' ScaleY='1'/></Grid.RenderTransform>
    <Ellipse x:Name='bg' Fill='#1AFFFFFF'/>
    <Ellipse x:Name='ring' Stroke='White' StrokeThickness='2' Opacity='0'/>
    <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
  </Grid>
  <ControlTemplate.Triggers>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bg' Property='Fill' Value='#33FFFFFF'/></Trigger>
    <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='ring' Property='Opacity' Value='1'/><Setter TargetName='bg' Property='Fill' Value='#40FFFFFF'/></Trigger>
    <Trigger Property='IsPressed' Value='True'>
      <Trigger.EnterActions><BeginStoryboard><Storyboard>
        <DoubleAnimation Storyboard.TargetName='s' Storyboard.TargetProperty='ScaleX' To='0.86' Duration='0:0:0.08'/>
        <DoubleAnimation Storyboard.TargetName='s' Storyboard.TargetProperty='ScaleY' To='0.86' Duration='0:0:0.08'/>
      </Storyboard></BeginStoryboard></Trigger.EnterActions>
      <Trigger.ExitActions><BeginStoryboard><Storyboard>
        <DoubleAnimation Storyboard.TargetName='s' Storyboard.TargetProperty='ScaleX' To='1' Duration='0:0:0.22'><DoubleAnimation.EasingFunction><BackEase EasingMode='EaseOut' Amplitude='0.6'/></DoubleAnimation.EasingFunction></DoubleAnimation>
        <DoubleAnimation Storyboard.TargetName='s' Storyboard.TargetProperty='ScaleY' To='1' Duration='0:0:0.22'><DoubleAnimation.EasingFunction><BackEase EasingMode='EaseOut' Amplitude='0.6'/></DoubleAnimation.EasingFunction></DoubleAnimation>
      </Storyboard></BeginStoryboard></Trigger.ExitActions>
    </Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>";
            var t = (System.Windows.Controls.ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
            var b = new System.Windows.Controls.Button { Template = t, ToolTip = tip, Margin = new System.Windows.Thickness(2, 0, 2, 0), FocusVisualStyle = null, Cursor = System.Windows.Input.Cursors.Hand, VerticalAlignment = System.Windows.VerticalAlignment.Center };
            var tb = new System.Windows.Controls.TextBlock { Text = glyph, FontFamily = HubOverlay.Icons, FontSize = 18 };
            tb.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextBrush");
            b.Content = tb;
            return b;
        }
    }
}
