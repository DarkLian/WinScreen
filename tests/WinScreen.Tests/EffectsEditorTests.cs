using WinScreen.Glass;
using WinScreen.Localization;
using WinScreen.Settings;
using Xunit;

namespace WinScreen.Tests;

/// <summary>
/// The Effects page's editing in the Settings program (P2-15), kept apart from its controls: the rules the old page's
/// tests checked through its controls (SettingsLayoutTests, SettingsTests), checked here on the settings it writes.
/// </summary>
public sealed class EffectsEditorTests
{
    private static (EffectsEditor Editor, AppSettings Settings) Editing(AppSettings settings)
    {
        UiText.Initialize("en");
        return (new EffectsEditor(() => settings, change => change(settings)), settings);
    }

    // SettingsTests.An_added_app_gets_its_own_background_and_glass_levels_and_either_can_go
    [Fact]
    public void An_added_app_gets_its_own_background_and_glass_levels_and_either_can_go()
    {
        (EffectsEditor editor, AppSettings settings) = Editing(new AppSettings
        {
            Effects = new EffectPreferences { BackgroundPercent = 30 },
            Backgrounds = new BackgroundPreferences { Everywhere = new BackgroundChoice { File = @"C:\pictures\sky.png" } },
        });
        editor.Add("Notes.exe");
        Assert.Equal("Notes", editor.App);
        Assert.Equal(@"C:\pictures\sky.png", settings.Backgrounds.OwnOf("Notes")!.File);
        Assert.Equal((30, true, true), (settings.Effects.OwnOf("Notes")!.BackgroundPercent, editor.OwnGlass, editor.OwnDark));
        editor.SetOwnBackground(false);
        Assert.Null(settings.Backgrounds.OwnOf("Notes"));
        Assert.NotNull(settings.Effects.OwnOf("Notes"));
        Assert.Equal(T("settings.apps.everyBackground"), editor.DetailOf("Notes"));
    }

    // SettingsTests.An_apps_text_color_and_shadow_are_its_own
    [Fact]
    public void An_apps_text_color_and_shadow_are_its_own()
    {
        (EffectsEditor editor, AppSettings settings) = Editing(new AppSettings
        {
            Effects = new EffectPreferences { TextColor = GlassText.Light, ShadowPercent = 0, ShadowWidth = 2 },
        });
        editor.Add("Notes.exe");
        AppGlassLevels notes = settings.Effects.OwnOf("Notes")!;
        Assert.Equal((GlassText.Light, 0, 2), (notes.TextColor, notes.ShadowPercent, notes.ShadowWidth));
        editor.ChangeGlass(levels => levels with { TextColor = GlassText.Dark, ShadowPercent = 60, ShadowWidth = 5 }, dark: false);
        notes = settings.Effects.OwnOf("Notes")!;
        Assert.Equal((GlassText.Dark, 60, 5), (notes.TextColor, notes.ShadowPercent, notes.ShadowWidth));
        Assert.Equal((GlassText.Light, 0, 2), (settings.Effects.TextColor, settings.Effects.ShadowPercent, settings.Effects.ShadowWidth));
        Assert.Equal(GlassText.Dark, settings.Effects.LevelsOf("notes").TextColor);
    }

    // SettingsLayoutTests.The_effects_page_has_a_card_each_for_background_glass_and_dark_mode: an app's own parts.
    [Fact]
    public void Each_part_of_an_app_is_its_own_or_every_apps_and_starts_as_every_apps()
    {
        var settings = new AppSettings();
        settings.Effects = settings.Effects with { Apps = [new AppGlassLevels { Program = "chrome", OwnGlass = false, OwnDark = true, DarkPagePercent = 25 }] };
        (EffectsEditor editor, _) = Editing(settings);
        Assert.Equal(["chrome"], editor.Apps);
        editor.Choose("chrome");
        Assert.Equal((false, true, 25), (editor.OwnGlass, editor.OwnDark, editor.GlassShown.DarkPagePercent));
        // Not its own: changing Glass changes nothing.
        editor.ChangeGlass(levels => levels with { BackgroundPercent = 70 }, dark: false);
        Assert.Equal(15, editor.GlassShown.BackgroundPercent);

        editor.SetOwnPart(true, dark: false);
        Assert.True(editor.OwnGlass);
        editor.ChangeGlass(levels => levels with { BackgroundPercent = 70 }, dark: false);
        Assert.Equal((70, 15), (editor.GlassShown.BackgroundPercent, settings.Effects.BackgroundPercent));
        editor.SetOwnPart(false, dark: true);
        Assert.Equal(10, editor.GlassShown.DarkPagePercent); // Back to Every app's.
        editor.SetOwnPart(false, dark: false);
        Assert.Null(settings.Effects.OwnOf("chrome"));
        Assert.Equal(["chrome"], editor.Apps); // Listed until removed.

        editor.Choose(null);
        editor.ChangeGlass(levels => levels with { DarkPagePercent = 40 }, dark: true);
        Assert.Equal(40, settings.Effects.DarkPagePercent);
    }

    // SettingsLayoutTests.The_effects_page_has_a_card_each_for_background_glass_and_dark_mode: Apply to all and own levels.
    [Fact]
    public void A_picture_or_video_has_its_own_glass_levels_and_its_look_goes_to_the_whole_set()
    {
        var settings = new AppSettings();
        settings.Backgrounds = settings.Backgrounds with
        {
            Everywhere = new BackgroundChoice().WithItems([new BackgroundItem { File = @"C:\a\sea.mp4", Volume = 30 }, new BackgroundItem { File = @"C:\a\waves.mp4" }]),
        };
        (EffectsEditor editor, _) = Editing(settings);
        Assert.Equal(["sea.mp4, sound 30%", "waves.mp4, sound 100%"], editor.Choice.Items.Select(editor.ItemText));
        editor.ApplyToAll();
        Assert.Equal("waves.mp4, sound 30%", editor.ItemText(editor.Choice.Items[1]));

        Assert.Null(editor.Item!.GlassLevels);
        editor.SetItemOwnGlass(true);
        Assert.Equal(15, editor.Item!.GlassLevels!.PagePercent); // From the app's.
        editor.ChangeItemGlass(glass => glass with { PagePercent = 60 });
        Assert.Equal((60, 15), (editor.ItemGlassShown.PagePercent, settings.Effects.BackgroundPercent));
        editor.SetItemOwnGlass(false);
        Assert.Null(editor.Item!.GlassLevels);
    }

    // SettingsLayoutTests.A_background_set_lists_its_items_and_marks_one_that_is_gone
    [Fact]
    public void A_set_marks_a_file_that_is_gone_and_moving_one_keeps_it_chosen()
    {
        var settings = new AppSettings
        {
            Backgrounds = new BackgroundPreferences
            {
                Everywhere = new BackgroundChoice().WithItems([new BackgroundItem { File = @"C:\a\hill.png" },
                    new BackgroundItem { File = @"C:\gone\sea.mp4", Volume = 40 }, new BackgroundItem { File = "https://example.com/hill.jpg" }]),
            },
        };
        (EffectsEditor editor, _) = Editing(settings);
        Assert.Equal([@"C:\a\hill.png", @"C:\gone\sea.mp4"], editor.Files);
        editor.Gone.Add(@"C:\gone\sea.mp4");
        Assert.Equal(["hill.png", string.Format(T("settings.backgrounds.withSound"), string.Format(T("settings.backgrounds.missing"), "sea.mp4"), 40),
            "https://example.com/hill.jpg"], editor.Choice.Items.Select(editor.ItemText));
        editor.ChooseItem(1);
        editor.MoveItem(1);
        Assert.Equal(2, editor.ItemAt);
        Assert.Equal(["https://example.com/hill.jpg", @"C:\gone\sea.mp4"], settings.Backgrounds.Everywhere.More.Select(item => item.File));
        editor.MoveItem(1);
        Assert.Equal(2, editor.ItemAt); // Already last.
        editor.RemoveItem();
        Assert.Equal((1, 2), (editor.ItemAt, editor.Choice.Items.Count));
        editor.AddItem(@"C:\a\new.png");
        Assert.Equal((2, @"C:\a\new.png"), (editor.ItemAt, editor.Choice.Items[2].File));
        Assert.Equal([@"C:\a"], editor.Folders); // sea.mp4 went with Remove.
    }

    // Owner, 19 Dec 2026: a chosen window that has closed says so, and a window picked then takes its place.
    [Fact]
    public void A_chosen_window_that_has_closed_says_so_and_a_window_picked_takes_its_place()
    {
        const string closed = "window:chrome|1a2b,40,41,638000000000000000,7f", app = "window:chrome";
        var settings = new AppSettings
        {
            Backgrounds = new BackgroundPreferences
            {
                Everywhere = new BackgroundChoice().WithItems([new BackgroundItem { File = @"C:\a\hill.png" },
                    new BackgroundItem { File = closed, Fit = BackdropFit.Fit }, new BackgroundItem { File = app }]),
            },
        };
        (EffectsEditor editor, _) = Editing(settings);
        Assert.Equal([closed], editor.ChosenWindows); // The app's largest window names none.
        Assert.False(editor.ReplaceClosedWindow("window:chrome|99,50,51,639000000000000000,8f")); // Shown: hill.png.
        editor.ChooseItem(1);
        Assert.False(editor.ReplaceClosedWindow("window:chrome|99,50,51,639000000000000000,8f")); // Still open.
        editor.Gone.Add(closed);
        Assert.Equal(["hill.png", string.Format(T("settings.backgrounds.windowClosed"), "chrome"), string.Format(T("settings.backgrounds.windowName"), "chrome")],
            editor.Choice.Items.Select(editor.ItemText));
        Assert.True(editor.ReplaceClosedWindow("window:chrome|99,50,51,639000000000000000,8f"));
        Assert.Equal((1, 3), (editor.ItemAt, editor.Choice.Items.Count));
        Assert.Equal(("window:chrome|99,50,51,639000000000000000,8f", BackdropFit.Fit), (editor.Choice.Items[1].File, editor.Choice.Items[1].Fit));
        Assert.Equal(string.Format(T("settings.backgrounds.windowName"), "chrome"), editor.ItemText(editor.Choice.Items[1]));
    }

    // SettingsLayoutTests.A_windows_background_opens_with_its_app_chosen
    [Fact]
    public void A_windows_background_opens_with_its_app_chosen_and_nothing_of_its_own_yet()
    {
        (EffectsEditor editor, AppSettings settings) = Editing(new AppSettings());
        editor.Show("Notes.exe");
        Assert.Equal(("Notes", false), (editor.App, editor.OwnBackground));
        Assert.Empty(settings.Backgrounds.Apps);
        editor.SetOwnBackground(true);
        Assert.NotNull(settings.Backgrounds.OwnOf("Notes"));
    }

    [Fact]
    public void Removing_an_app_chooses_the_one_before_it_and_every_app_stays()
    {
        (EffectsEditor editor, AppSettings settings) = Editing(new AppSettings());
        editor.Add("Notes");
        editor.Add("Paint");
        editor.Remove();
        Assert.Equal(["Notes"], editor.Apps);
        Assert.Equal("Notes", editor.App);
        Assert.Null(settings.Effects.OwnOf("Paint"));
        editor.Remove();
        Assert.Null(editor.App);
        editor.Remove();
        Assert.Empty(editor.Apps);
    }

    // The page reads the settings again after WinScreen changed some (a window's Glass panel saved): what was chosen stays.
    [Fact]
    public void What_is_chosen_stays_chosen_when_the_settings_change_elsewhere()
    {
        var settings = new AppSettings();
        settings.Backgrounds = settings.Backgrounds with
        {
            Everywhere = new BackgroundChoice().WithItems([new BackgroundItem { File = @"C:\a\one.png" }, new BackgroundItem { File = @"C:\a\two.png" }]),
        };
        (EffectsEditor editor, _) = Editing(settings);
        editor.Show("Notes");
        editor.Choose(null);
        editor.ChooseItem(1);
        settings.Effects = settings.Effects with { Apps = [new AppGlassLevels { Program = "Paint" }] };
        editor.Keep();
        Assert.Equal((null, 1), (editor.App, editor.ItemAt));
        Assert.Equal(["Paint", "Notes"], editor.Apps);
        editor.Choose("notes");
        settings.Backgrounds = settings.Backgrounds with { Everywhere = new BackgroundChoice() };
        editor.Keep();
        Assert.Equal(("Notes", 0), (editor.App, editor.ItemAt));
    }

    [Fact]
    public void Removing_kept_areas_takes_an_apps_areas_away()
    {
        var settings = new AppSettings();
        settings.KeptAreas = settings.KeptAreas.With("notes", [new KeptArea { Left = 10, Top = 10, Right = 100, Bottom = 100 }]);
        Assert.Single(settings.KeptAreas.Apps);
        (EffectsEditor editor, _) = Editing(settings);
        editor.RemoveKept("Notes.exe");
        Assert.Empty(settings.KeptAreas.Apps);
    }

    // The fade range's slider shows 0 to 100; a stored value between two of its steps is kept until the slider moves.
    [Theory]
    [InlineData(1, 0)] [InlineData(100, 50)] [InlineData(650, 100)] [InlineData(137, 53)]
    public void The_fade_range_shows_from_0_to_100(int stored, int shown)
    {
        Assert.Equal(shown, EffectPreferences.FadeShown(stored));
        int back = EffectPreferences.FadeStored(shown);
        Assert.Equal(shown, EffectPreferences.FadeShown(back));
        Assert.InRange(back, 1, EffectPreferences.MostFadeRange);
    }

    [Fact]
    public void A_backgrounds_kind_and_place_are_the_same_in_the_settings_program()
    {
        Assert.True(BackdropText.Takes(@"C:\a\sea.MP4"));
        Assert.False(BackdropText.Takes(@"C:\a\notes.txt"));
        Assert.True(BackdropText.IsVideoText("https://example.com/live"));
        Assert.False(BackdropText.IsVideoText("https://example.com/hill.jpg"));
        Assert.Equal(new System.Drawing.RectangleF(0, -60, 1280, 840),
            BackdropText.Place(BackdropFit.Fill, new System.Drawing.Size(640, 420), new System.Drawing.Size(1280, 720)));
    }

    // As the Settings program edits: through its draft, whose whole settings go to WinScreen.
    [Fact]
    public void Apply_to_all_reaches_what_goes_to_WinScreen()
    {
        var settings = new AppSettings();
        settings.Backgrounds = settings.Backgrounds with
        {
            Everywhere = new BackgroundChoice().WithItems([new BackgroundItem { File = @"C:\a\sea.mp4", Volume = 30 }, new BackgroundItem { File = @"C:\a\waves.mp4" }]),
        };
        var draft = new WinScreen.Link.SettingsDraft(System.Text.Json.JsonSerializer.Serialize(settings));
        var editor = new EffectsEditor(() => draft.Current, draft.Change);
        editor.ApplyToAll();
        string sent = draft.Take()!;
        Assert.Equal(30, AppSettings.Parse(sent).Backgrounds.Everywhere.More.Single().Volume);
    }

    private static string T(string key) => UiText.T(key);
}
