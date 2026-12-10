using System.Reflection;
using WinScreen.Localization;
using WinScreen.Native;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using Xunit;

namespace WinScreen.Tests;

[Trait("Category", "RealWindows")]
public sealed class SettingsLayoutTests
{

    // The owner, 24 Nov: most of a background's settings in the window's own panel, since Settings' preview stands still.
    [Theory]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public void The_glass_panel_changes_levels_and_background_live_and_saves_what_changed(string language)
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize(language);
            try
            {
                AppGlassLevels? levels = null;
                BackgroundChoice? live = null;
                (AppGlassLevels? Levels, BackgroundChoice? Background)? saved = null;
                int shown = -1, showing = -1;
                var set = new BackgroundChoice().WithItems([new BackgroundItem { File = @"C:\a\sea.mp4" }, new BackgroundItem { File = @"C:\a\hills.jpg" }]);
                GlassLevelsWindow Panel(BackgroundChoice background) => new("claude", new AppGlassLevels { Program = "claude", BackgroundPercent = 66 }, background,
                    new GlassPanelActions(now => levels = now, now => live = now)
                    {
                        Save = (glass, picture) => saved = (glass, picture), StillOn = () => true, Showing = () => showing, Show = index => shown = index,
                        Reset = () => (new AppGlassLevels { Program = "claude", BackgroundPercent = 15 }, new BackgroundChoice()),
                    });
                using var panel = Panel(set);
                panel.ShowAt(new Point(100, 100));
                Application.DoEvents();
                Rectangle area = Screen.FromControl(panel).WorkingArea;
                Assert.True(area.Contains(panel.Bounds), $"{panel.Bounds} in {area}");
                if (Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") is { } folder)
                {
                    Directory.CreateDirectory(folder);
                    using var image = new Bitmap(panel.Width, panel.Height);
                    panel.DrawToBitmap(image, new Rectangle(Point.Empty, panel.Size));
                    image.Save(Path.Combine(folder, $"glass-panel-{language}.png"));
                }
                Assert.True(panel.Height <= 560, $"{panel.Height} tall."); // Fits a 1366 by 768 screen at 125%.
                NumberSlider Slider(string key) => Descendants(panel).OfType<NumberSlider>().Single(slider => slider.AccessibleName == UiText.T(key));
                ComboBox items = Descendants(panel).OfType<ComboBox>().Single(box => box.AccessibleName == UiText.T("settings.backgrounds.items"));
                Assert.Equal(["sea.mp4", "hills.jpg"], items.Items.Cast<string>());
                Assert.True(Slider("settings.backgrounds.sound").Number.Enabled);

                Slider("settings.backgrounds.brightness").Number.Value = 40;
                Assert.Equal(40, live!.Items[0].Brightness);
                Assert.Null(levels);
                items.SelectedIndex = 1;
                Assert.Equal(1, shown); // What is being changed is what shows.
                Assert.False(Slider("settings.backgrounds.sound").Number.Enabled); // A picture has none.
                Assert.Equal(100, Slider("settings.backgrounds.brightness").Number.Value);
                panel.Add([@"C:\a\forest.png"]);
                Assert.Equal([@"C:\a\sea.mp4", @"C:\a\hills.jpg", @"C:\a\forest.png"], live.Items.Select(item => item.File));
                Assert.Equal(2, shown);
                Button(panel, "settings.backgrounds.clear").PerformClick();
                Assert.Equal(2, live.Items.Count);
                Slider("settings.backgrounds.brightness").Number.Value = 55;
                Button(panel, "settings.backgrounds.applyAllButton").PerformClick();
                Assert.All(live.Items, item => Assert.Equal(55, item.Brightness));
                // The Glass rows for this picture or video alone: the window's levels stay as they were.
                SwitchBox itemOwn = Descendants(panel).OfType<SwitchBox>().Single(box => box.AccessibleName == UiText.T("glassLevels.itemOwn"));
                itemOwn.Checked = true;
                Slider("settings.effects.background").Number.Value = 80;
                Assert.Equal(80, live.Items[Descendants(panel).OfType<ComboBox>().Single(box => box.AccessibleName == UiText.T("settings.backgrounds.items")).SelectedIndex].GlassLevels!.PagePercent);
                Assert.Null(levels);
                itemOwn.Checked = false;
                Assert.Equal(66, Slider("settings.effects.background").Number.Value);
                Assert.All(live.Items, item => Assert.Null(item.GlassLevels));

                Button(panel, "glassLevels.save").PerformClick();
                Assert.Null(saved!.Value.Levels); // Left alone, so they stay every app's.
                Assert.Equal(live, saved.Value.Background);

                using var plain = Panel(new BackgroundChoice());
                plain.ShowAt(new Point(100, 100));
                Descendants(plain).OfType<NumberSlider>().Single(slider => slider.AccessibleName == UiText.T("settings.effects.text")).Number.Value = 70;
                Assert.Equal(70, levels!.TextPercent);
                Button(plain, "glassLevels.save").PerformClick();
                Assert.Equal(70, saved!.Value.Levels!.TextPercent);
                Assert.Null(saved.Value.Background);

                using var undone = Panel(set);
                undone.ShowAt(new Point(100, 100));
                Button(undone, "glassLevels.reset").PerformClick();
                Assert.Equal(UiText.T("settings.backgrounds.none"), Descendants(undone).OfType<ComboBox>()
                    .Single(box => box.AccessibleName == UiText.T("settings.backgrounds.items")).Text);
                undone.Close();
            }
            finally { UiText.Initialize("en"); }
        });

        static Button Button(Control window, string key) => Descendants(window).OfType<Button>().Single(button => button.Text == UiText.T(key));
    }

    // Effect settings, for Glass and for Dark mode, in WinScreen's dark look: pictures only, with WINSCREEN_LAYOUT_EVIDENCE.
    [Fact]
    public void Effect_settings_in_the_dark_look_are_saved_for_a_person_to_check()
    {
        if (Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") is not { } folder)
        {
            Skipped.Because("Only saves pictures, with WINSCREEN_LAYOUT_EVIDENCE set.");
            return;
        }
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            MenuStyle.UseTheme("dark");
            try
            {
                Directory.CreateDirectory(folder);
                foreach (bool dark in new[] { false, true })
                {
                    var set = new BackgroundChoice().WithItems([new BackgroundItem { File = @"C:\a\sea.mp4" }]);
                    using var panel = new GlassLevelsWindow("claude", new AppGlassLevels { Program = "claude", BackgroundPercent = 66, DarkPagePercent = 12 },
                        dark ? new BackgroundChoice() : set, new GlassPanelActions(_ => { }, _ => { })
                        {
                            Save = (_, _) => { }, StillOn = () => true, Showing = () => 0, Show = _ => { },
                            Reset = () => (new AppGlassLevels { Program = "claude" }, new BackgroundChoice()),
                        }, dark: dark);
                    panel.ShowAt(new Point(100, 100));
                    Application.DoEvents();
                    using var image = new Bitmap(panel.Width, panel.Height);
                    panel.DrawToBitmap(image, new Rectangle(Point.Empty, panel.Size));
                    image.Save(Path.Combine(folder, dark ? "dark-panel-dark-look.png" : "glass-panel-dark-look.png"));
                }
            }
            finally { MenuStyle.UseTheme("system"); }
        });
    }

    // The owner, 26 Nov: Dark mode gets levels as Glass has. The same panel shows only Dark's for a window with Dark,
    // and saving keeps the app's Glass levels as they were.
    [Theory]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public void The_panel_of_a_window_with_dark_mode_changes_only_its_dark_levels(string language)
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize(language);
            try
            {
                AppGlassLevels? levels = null, saved = null;
                using var panel = new GlassLevelsWindow("claude", new AppGlassLevels { Program = "claude", BackgroundPercent = 66, DarkPagePercent = 12 },
                    new BackgroundChoice(), new GlassPanelActions(now => levels = now, _ => { })
                    {
                        Save = (dark, _) => saved = dark, StillOn = () => true,
                        Reset = () => (new AppGlassLevels { Program = "claude" }, new BackgroundChoice()),
                    }, dark: true);
                panel.ShowAt(new Point(100, 100));
                Application.DoEvents();
                Assert.Equal(string.Format(UiText.T("darkLevels.title"), "claude"), panel.Text);
                Rectangle area = Screen.FromControl(panel).WorkingArea;
                Assert.True(area.Contains(panel.Bounds), $"{panel.Bounds} in {area}");
                if (Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") is { } folder)
                {
                    Directory.CreateDirectory(folder);
                    using var image = new Bitmap(panel.Width, panel.Height);
                    panel.DrawToBitmap(image, new Rectangle(Point.Empty, panel.Size));
                    image.Save(Path.Combine(folder, $"dark-panel-{language}.png"));
                }
                string[] sliders = [.. Descendants(panel).OfType<NumberSlider>().Select(slider => slider.AccessibleName ?? "")];
                Assert.Equal([.. new[] { "settings.dark.page", "settings.dark.text", "settings.dark.colors" }.Select(key => UiText.T(key).TrimEnd(':', '：', ' '))], sliders);
                Assert.Empty(Descendants(panel).OfType<ComboBox>()); // No background or text colour.
                Assert.Equal(12, Descendants(panel).OfType<NumberSlider>().First().Number.Value);

                Descendants(panel).OfType<NumberSlider>().Last().Number.Value = 70;
                Assert.Equal((70, 66), (levels!.DarkColorsPercent, levels.BackgroundPercent));
                Descendants(panel).OfType<Button>().Single(button => button.Text == UiText.T("glassLevels.save")).PerformClick();
                Assert.Equal((70, 12, 66), (saved!.DarkColorsPercent, saved.DarkPagePercent, saved.BackgroundPercent));
            }
            finally { UiText.Initialize("en"); }
        });
    }

    private static IEnumerable<Control> Descendants(Control root) => root.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Descendants(child)));
}

/// <summary>Where Settings may open again: anywhere its title bar is on a screen.</summary>
public sealed class SettingsPlacementTests
{
    private static readonly Rectangle[] Screens = [new(0, 0, 1920, 1040), new(1920, 0, 1280, 984)];

    [Theory]
    [InlineData(100, 100, 900, 650, true)]
    [InlineData(2000, 50, 900, 650, true)] // On the second screen.
    [InlineData(-2000, 100, 900, 650, false)] // A screen no longer there.
    [InlineData(100, -400, 900, 650, false)] // Title bar above every screen.
    [InlineData(100, 100, 50, 40, false)] // Too small to be a real size.
    public void Settings_opens_where_it_was_only_while_that_is_on_a_screen(int x, int y, int width, int height, bool kept) =>
        Assert.Equal(kept, new SettingsPlacement(x, y, width, height, false).OnScreen(Screens) is not null);
}
