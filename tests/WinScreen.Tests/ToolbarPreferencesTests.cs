using WinScreen.Localization;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using Xunit;

namespace WinScreen.Tests;

public sealed class ToolbarPreferencesTests
{
    [Fact]
    public void Loading_old_settings_keeps_the_existing_toolbar_defaults()
    {
        var loaded = AppSettings.Parse("{}");
        Assert.Equal(ToolbarPlacement.Centre, loaded.Toolbar.Placement);
        Assert.Equal(ToolbarTrigger.TitleBar, loaded.Toolbar.Trigger);
        Assert.Equal(500, loaded.Toolbar.HoverDelayMilliseconds);
        Assert.Equal(CommandCatalog.ToolbarButtons, loaded.Toolbar.Buttons);
    }

    // The window menu's other commands are buttons too (owner, 24 Nov: on). A bar with every button there was before gets
    // them once; one someone took a button off, or that has had them and lost them since, stays.
    [Fact]
    public void Every_button_is_on_and_only_an_untouched_bar_gets_the_added_ones_once()
    {
        Assert.Equal(CommandCatalog.ToolbarButtons, new AppSettings().Toolbar.Buttons);
        Assert.Equal(CommandCatalog.ToolbarButtons.Length, CommandCatalog.ToolbarButtons.Distinct().Count());
        Assert.Empty(CommandCatalog.AddedToolbarButtons.Except(CommandCatalog.ToolbarButtons));
        AppCommand[] before =
        [
            AppCommand.TogglePin, AppCommand.OpacityDown, AppCommand.ToggleDefaultOpacity, AppCommand.OpacityUp,
            AppCommand.ToggleClickThrough, AppCommand.OpenPip, AppCommand.ToggleAnchor, AppCommand.ToggleDark, AppCommand.ToggleGlass,
            AppCommand.ToggleShrink, AppCommand.ToggleCrop, AppCommand.Arrange, AppCommand.SaveWindowSetup, AppCommand.RestoreWindow,
            AppCommand.ShowWindowMenu,
        ];
        // A short bar gets neither the buttons of format 4 nor those of format 8 (covers).
        AppCommand[] now = [.. CommandCatalog.ToolbarButtons.Except(CommandCatalog.AddedToolbarButtons).Except(CommandCatalog.CoverToolbarButtons)];
        string Saved(int schema, IEnumerable<string> buttons) =>
            $$"""{ "SchemaVersion": {{schema}}, "Toolbar": { "WindowMenuOffered": true, "Buttons": [{{string.Join(",", buttons)}}] } }""";
        string[] names = [.. before.Select(command => $"\"{command}\"")], numbers = [.. before.Select(command => ((int)command).ToString())];
        Assert.Equal(CommandCatalog.ToolbarButtons, AppSettings.Parse(Saved(3, names)).Toolbar.Validated().Buttons);
        Assert.Equal(CommandCatalog.ToolbarButtons, AppSettings.Parse(Saved(3, numbers)).Toolbar.Validated().Buttons);
        Assert.Equal(now[1..], AppSettings.Parse(Saved(3, names[1..])).Toolbar.Validated().Buttons);
        Assert.Equal(now, AppSettings.Parse(Saved(3, names.Where(name => !name.Contains("OpacityUp")))).Toolbar.Validated().Buttons);
        Assert.Equal(now, AppSettings.Parse(Saved(4, names)).Toolbar.Validated().Buttons);
        // A bar with every button of format 7 gets the cover buttons once; one without one of them, and a format 8 bar, don't.
        string[] seven = [.. CommandCatalog.ToolbarButtons.Except(CommandCatalog.CoverToolbarButtons).Select(command => $"\"{command}\"")];
        Assert.Equal(CommandCatalog.ToolbarButtons, AppSettings.Parse(Saved(7, seven)).Toolbar.Validated().Buttons);
        Assert.DoesNotContain(AppCommand.CoverWindow, AppSettings.Parse(Saved(7, seven[1..])).Toolbar.Validated().Buttons);
        Assert.DoesNotContain(AppCommand.CoverWindow, AppSettings.Parse(Saved(8, seven)).Toolbar.Validated().Buttons);
    }

    // More see-through, More opaque and Use default opacity are one button, Opacity (owner, 24 Nov). A bar that had any
    // of them has it; one that had none doesn't get it.
    [Theory]
    [InlineData("\"OpacityDown\"", true)]
    [InlineData("\"OpacityUp\"", true)]
    [InlineData("\"ToggleDefaultOpacity\"", true)]
    [InlineData("3,10,2", true)]
    [InlineData("\"OpenPip\"", false)]
    public void The_three_opacity_buttons_became_one(string saved, bool opacity)
    {
        foreach (int schema in new[] { 2, 3, 4 })
        {
            List<AppCommand> buttons = AppSettings.Parse(
                $$"""{ "SchemaVersion": {{schema}}, "Toolbar": { "WindowMenuOffered": true, "Buttons": ["TogglePin",{{saved}}] } }""").Toolbar.Buttons;
            Assert.Equal([AppCommand.TogglePin, opacity ? AppCommand.ToggleDefaultOpacity : AppCommand.OpenPip], buttons);
        }
        Assert.Equal(WinScreen.Localization.UiText.T("pip.opacity"), CommandCatalog.ButtonName(AppCommand.ToggleDefaultOpacity));
        Assert.Equal(WinScreen.Localization.UiText.T("window.opacity.toggleDefault"), CommandCatalog.Name(AppCommand.ToggleDefaultOpacity));
    }

    /// <summary>
    /// Settings saved before the Window menu button existed get it once, after their other buttons; once it has been
    /// offered, taking it off stays off.
    /// </summary>
    [Fact]
    public void Older_toolbar_choices_get_the_window_menu_button_once()
    {
        var older = AppSettings.Parse("""{"Toolbar":{"Buttons":["TogglePin","Arrange"]}}""");
        Assert.Equal([AppCommand.TogglePin, AppCommand.Arrange, AppCommand.ShowWindowMenu], older.Toolbar.Buttons);
        Assert.True(older.Toolbar.WindowMenuOffered);
        string saved = System.Text.Json.JsonSerializer.Serialize(older);
        var removed = AppSettings.Parse(System.Text.Json.JsonSerializer.Serialize(new AppSettings
            { Toolbar = older.Toolbar with { Buttons = [AppCommand.TogglePin] } }));
        Assert.Equal([AppCommand.TogglePin], removed.Toolbar.Buttons);
        Assert.Contains(AppCommand.ShowWindowMenu, new AppSettings().Toolbar.Buttons);
        Assert.Contains(nameof(ToolbarPreferences.WindowMenuOffered), saved);
    }

    [Fact]
    public void Toolbar_choices_survive_saving_and_invalid_buttons_are_removed()
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-toolbar-").FullName;
        try
        {
            string path = Path.Combine(folder, "settings.json");
            new AppSettings { Toolbar = new()
            {
                Placement = ToolbarPlacement.Right, Trigger = ToolbarTrigger.MinimizeButton, HoverDelayMilliseconds = 700,
                Buttons = [AppCommand.TogglePin, AppCommand.OpenPip, AppCommand.TogglePin, AppCommand.RestoreAll, (AppCommand)999],
            } }.Save(path);
            var preferences = AppSettings.Load(path).Toolbar;
            Assert.Equal(ToolbarPlacement.Right, preferences.Placement);
            Assert.Equal(ToolbarTrigger.MinimizeButton, preferences.Trigger);
            Assert.Equal(700, preferences.HoverDelayMilliseconds);
            Assert.Equal([AppCommand.TogglePin, AppCommand.OpenPip], preferences.Buttons);
            Assert.Empty(AppSettings.Parse("""{"Toolbar":{"Buttons":[],"WindowMenuOffered":true}}""").Toolbar.Buttons);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData(ToolbarPlacement.Left, 134)]
    [InlineData(ToolbarPlacement.Centre, 617)]
    [InlineData(ToolbarPlacement.Right, 984)]
    public void Each_placement_uses_the_title_area_and_keeps_caption_buttons_clear(ToolbarPlacement placement, int expected)
    {
        Point spot = ToolbarGeometry.PlaceAt(new Rectangle(100, 100, 1500, 500), new Size(466, 34),
            new Rectangle(0, 0, 1920, 1032), 150, 34, placement);
        Assert.Equal(new Point(expected, 100), spot);
    }

    [Theory]
    [InlineData(ToolbarPlacement.Left)]
    [InlineData(ToolbarPlacement.Centre)]
    [InlineData(ToolbarPlacement.Right)]
    public void Every_placement_handles_a_narrow_window_on_a_negative_coordinate_monitor(ToolbarPlacement placement)
    {
        var area = new Rectangle(-1920, -200, 1920, 1080);
        var window = new Rectangle(-1900, -180, 180, 300);
        var bar = new Size(466, 34);
        Point place = ToolbarGeometry.PlaceAt(window, bar, area, 150, 34, placement);
        Assert.True(area.Contains(new Rectangle(place, bar)));
        Assert.Equal(window.Top + 34, place.Y);
    }

    [Fact]
    public void Empty_groups_leave_no_gap_and_no_selected_buttons_stop_monitoring()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var toolbar = new WindowToolbar(_ => true, (_, _) => false, (_, _) => { });
            toolbar.Configure(new() { Buttons = [AppCommand.TogglePin, AppCommand.RestoreWindow] });
            Assert.Equal(76, toolbar.ClientSize.Width);
            toolbar.Configure(new() { Buttons = [] });
            toolbar.Enable(true);
            var watch = (System.Windows.Forms.Timer)typeof(WindowToolbar).GetField("_watch",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(toolbar)!;
            Assert.False(watch.Enabled);
            Assert.False(toolbar.Visible);
        });
    }

    [Fact]
    public void Buttons_save_by_name_and_read_older_numbers_while_skipping_unknown_ones()
    {
        string saved = System.Text.Json.JsonSerializer.Serialize(new ToolbarPreferences { Buttons = [AppCommand.OpenPip] });
        Assert.Contains("\"Buttons\":[\"OpenPip\"]", saved);
        int pin = (int)AppCommand.TogglePin;
        var loaded = AppSettings.Parse($$$"""{"Toolbar":{"WindowMenuOffered":true,"Buttons":[{{{pin}}},"OpenPip","ACommandFromLater",{"odd":1}]}}""");
        Assert.Equal([AppCommand.TogglePin, AppCommand.OpenPip], loaded.Toolbar.Buttons);
        Assert.Equal(ToolbarPreferences.DefaultButtons(), AppSettings.Parse("""{"Toolbar":{"Buttons":"none"}}""").Toolbar.Buttons);
        Assert.Equal(ToolbarPreferences.DefaultButtons(), AppSettings.Parse("""{"Toolbar":{"Buttons":null}}""").Toolbar.Buttons);
    }

    [Fact]
    public void Export_and_import_keep_the_toolbar_choices()
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-toolbar-").FullName;
        try
        {
            string file = Path.Combine(folder, "export.json");
            SettingsTransfer.Export(new AppSettings { Toolbar = new()
            {
                Placement = ToolbarPlacement.Left, Trigger = ToolbarTrigger.MinimizeButton,
                HoverDelayMilliseconds = 900, Buttons = [AppCommand.OpenPip],
            } }, file);
            ToolbarPreferences imported = SettingsTransfer.Import(file, new AppSettings()).Toolbar;
            Assert.Equal(ToolbarPlacement.Left, imported.Placement);
            Assert.Equal(ToolbarTrigger.MinimizeButton, imported.Trigger);
            Assert.Equal(900, imported.HoverDelayMilliseconds);
            Assert.Equal([AppCommand.OpenPip], imported.Buttons);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Rearranging_at_the_same_size_leaves_the_button_font_usable()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var toolbar = new WindowToolbar(_ => true, (_, _) => false, (_, _) => { });
            toolbar.Configure(new() { Buttons = [AppCommand.TogglePin] });
            toolbar.Configure(new() { Buttons = [AppCommand.TogglePin, AppCommand.OpenPip] });
            foreach (Button button in toolbar.Controls.OfType<Button>())
                Assert.True(button.Font.GetHeight() > 0);
        });
    }

    [Fact]
    public void A_toolbar_with_no_buttons_has_nothing_to_open()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var toolbar = new WindowToolbar(_ => true, (_, _) => false, (_, _) => { });
            toolbar.Configure(new() { Buttons = [] });
            Assert.False(toolbar.HasButtons);
            toolbar.Configure(new() { Buttons = [AppCommand.ToggleDark] });
            Assert.True(toolbar.HasButtons);
        });
    }

    [Fact]
    public void Minimize_trigger_watches_the_caption_buttons_and_opens_below_them()
    {
        var area = new Rectangle(0, 0, 1920, 1032);
        var window = new Rectangle(-8, -8, 1936, 1048); // Maximized: its frame hangs past the work area.
        Assert.Equal(new Rectangle(1778, 0, 150, 34), ToolbarGeometry.CaptionButtonsZone(window, area, 150, 34));
        Assert.Equal(34, ToolbarGeometry.BelowCaption(window, 34, area, 34));
        Assert.Equal(998, ToolbarGeometry.BelowCaption(new Rectangle(100, 1020, 400, 300), 34, area, 34));
    }

    [Fact]
    [Trait("Category", "RealWindows")]
    public void Triggers_tell_a_real_minimize_button_from_the_title_bar()
    {
        using var target = new TargetProcess(new Rectangle(240, 160, 500, 300));
        target.UseFrame();
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        var area = new Rectangle(0, 0, 3840, 2160);
        Rectangle zone = ToolbarGeometry.CaptionButtonsZone(bounds, area, 150, 34);
        int middle = bounds.Top + 16;
        bool minimize = Enumerable.Range(zone.Left, zone.Width).Any(x =>
            WindowToolbar.MatchesTrigger(target.Handle, new Point(x, middle), ToolbarTrigger.MinimizeButton));
        Assert.True(minimize, "No point of the caption-button zone reported the Minimize button.");
        var title = new Point(bounds.Left + 120, middle);
        Assert.True(WindowToolbar.MatchesTrigger(target.Handle, title, ToolbarTrigger.TitleBar));
        Assert.False(WindowToolbar.MatchesTrigger(target.Handle, title, ToolbarTrigger.MinimizeButton));
    }

    /// <summary>
    /// A browser's tabs answer "content", so the bar never opened over a Chrome tab (the owner, 28 Nov). The row that
    /// holds the window's own minimize, maximize and close buttons is its title bar; just under it, and on a window
    /// that answers "content" everywhere, nothing is.
    /// </summary>
    [Fact]
    [Trait("Category", "RealWindows")]
    public void A_tab_in_the_row_of_the_windows_own_buttons_counts_as_its_title_bar()
    {
        using var plain = new TargetProcess(new Rectangle(240, 160, 600, 300));
        Rectangle bounds = Desktop.BoundsOf(plain.Handle);
        var tab = new Point(bounds.Left + 200, bounds.Top + 16);
        Assert.False(WindowToolbar.MatchesTrigger(plain.Handle, tab, ToolbarTrigger.TitleBar), "A window without buttons got a title bar.");

        plain.UseTabRow();
        Assert.True(WindowToolbar.MatchesTrigger(plain.Handle, tab, ToolbarTrigger.TitleBar), "The tab didn't count as the title bar.");
        Assert.False(WindowToolbar.MatchesTrigger(plain.Handle, tab with { Y = bounds.Top + 60 }, ToolbarTrigger.TitleBar),
            "The page under the tab row counted as the title bar.");
        Assert.False(WindowToolbar.MatchesTrigger(plain.Handle, tab, ToolbarTrigger.MinimizeButton));
    }

    private static IEnumerable<Control> Descendants(Control root) => root.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Descendants(child)));
}
