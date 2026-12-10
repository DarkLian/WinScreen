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
    /// <summary>
    /// The actions table never keeps a sideways scroll bar once its columns fit: after the window narrows, the bar it
    /// showed while the old columns were too wide went only when something else redrew the table.
    /// </summary>
    [Fact]
    public void The_actions_table_drops_its_sideways_scroll_bar_once_the_window_narrows()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var window = new SettingsWindow(new AppSettings { Language = "en" }, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
            window.StartPosition = FormStartPosition.Manual;
            window.Bounds = new Rectangle(0, 0, 1100, Screen.PrimaryScreen!.WorkingArea.Height);
            window.Show();
            TabControl tabs = Descendants(window).OfType<TabControl>().Single();
            tabs.SelectedIndex = 7;
            void Pump() { for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); } }
            Pump();
            window.Bounds = new Rectangle(0, 0, 855, 670);
            Pump();
            ListView table = Descendants(window).OfType<ListView>().Single();
            int columns = table.Columns.Cast<ColumnHeader>().Sum(column => column.Width);
            Assert.True(columns <= table.ClientSize.Width, $"Columns {columns} wider than the table {table.ClientSize.Width}.");
            Assert.True((Native.User32.GetWindowLongPtr(table.Handle, Native.User32.GWL_STYLE) & 0x00100000) == 0,
                "The table kept its sideways scroll bar.");
            window.Close();
        });
    }

    /// <summary>
    /// 9 Dec 2026, owner: put back from maximized with the window's own button, the actions table showed only the ends
    /// of its rows at its left edge: the details card under it had filled the page. The table keeps its room.
    /// </summary>
    [Fact]
    public void The_actions_table_keeps_its_room_after_the_window_is_put_back_from_maximized()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var window = new SettingsWindow(new AppSettings { Language = "en" }, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
            window.StartPosition = FormStartPosition.Manual;
            window.Bounds = new Rectangle(0, 0, 1000, 530);
            window.Show();
            TabControl tabs = Descendants(window).OfType<TabControl>().Single();
            tabs.SelectedIndex = 7;
            void Pump() { for (int i = 0; i < 15; i++) { Application.DoEvents(); Thread.Sleep(20); } }
            Pump();
            ListView table = Descendants(window).OfType<ListView>().Single();
            for (int round = 0; round < 2; round++)
            {
                window.WindowState = FormWindowState.Maximized;
                Pump();
                window.WindowState = FormWindowState.Normal;
                Pump();
                // The details card under it had taken the whole page, its words one letter to a line.
                Assert.True(table.Height >= 100, $"The table is {table.Height} high.");
                int left = table.Items.Count == 0 ? 0 : table.Items[0].Bounds.Left;
                Assert.True(left == 0, $"The rows start at {left}, scrolled sideways.");
                Assert.True((Native.User32.GetWindowLongPtr(table.Handle, Native.User32.GWL_STYLE) & 0x00100000) == 0,
                    "The table shows a sideways scroll bar.");
                int columns = table.Columns.Cast<ColumnHeader>().Sum(column => column.Width);
                Assert.True(columns <= table.ClientSize.Width, $"Columns {columns} wider than the table {table.ClientSize.Width}.");
            }
            window.Close();
        });
    }


    // The owner's order (24 Nov).
    [Fact]
    public void Pages_come_in_the_chosen_order()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var window = new SettingsWindow(new AppSettings { Language = "en" }, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
            Assert.Equal(["settings.general", "pip.open", "settings.backgrounds", "anchors.settings.title", "settings.customization",
                "gestures.title", "toolbar.settings.title", "features.title", "settings.programs", "settings.savedSetups"],
                Descendants(window).OfType<TabControl>().Single().TabPages.Cast<TabPage>().Select(page => new[] { "settings.general", "pip.open",
                    "settings.backgrounds", "anchors.settings.title", "settings.customization", "gestures.title", "toolbar.settings.title",
                    "features.title", "settings.programs", "settings.savedSetups" }.Single(key => UiText.T(key) == page.Text)));
        });
    }

    /// <summary>
    /// Settings is made again when the look changes between light and dark. Changes still settling go into effect
    /// first; a colour still being typed can't, so it comes along to the new window instead of being dropped, and goes
    /// into effect there once it is whole.
    /// </summary>
    [Fact]
    public void Changes_not_saved_yet_survive_Settings_being_made_again()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            var kept = new ProgramSetup { Program = "notepad" };
            var removed = new ProgramSetup { Program = "mspaint" };
            var settings = new AppSettings { Language = "en", ExcludedPrograms = ["calc"], DefaultOpacityPercent = 80 };
            settings.SavedSetups.AddRange([kept, removed]);
            AppSettings? saved = null;
            IReadOnlyList<HotkeyProblem> Save(AppSettings draft) { saved = draft; return []; }

            SettingsWindow.UnsavedEdits? unsaved;
            using (var old = new SettingsWindow(settings, new StartWithWindows(tasks: NoTasks.Instance), Save))
            {
                Assert.Null(old.Unsaved());
                old.SetNotifications(NotificationMode.Off);
                old.AddExcluded("notepad");
                old.RemoveSetup(removed);
                old.SetDefaultOpacity(55);
                Assert.Null(old.Unsaved()); // Everything could go into effect, so nothing is left to carry over.
                Assert.NotNull(saved);
                Assert.Equal(NotificationMode.Off, saved.Notifications);
                Assert.Equal(["calc", "notepad"], saved.ExcludedPrograms);
                Assert.Equal(["notepad"], saved.SavedSetups.Select(setup => setup.Program));
                Assert.Equal(55, saved.DefaultOpacityPercent);
                saved = null;
                old.SetBorderColor("#12AB"); // Half typed.
                unsaved = old.Unsaved();
                old.Close();
            }
            Assert.NotNull(unsaved);
            Assert.Null(saved); // Closing doesn't put a half-typed colour into effect.

            using var window = new SettingsWindow(settings, new StartWithWindows(tasks: NoTasks.Instance), Save);
            window.TakeUnsaved(unsaved);
            Assert.True(window.HasChanges);
            Assert.Equal("#12AB", window.BorderColorText);
            window.SetBorderColor("#12AB34");
            Assert.True(window.ApplyChanges());
            Assert.NotNull(saved);
            Assert.Equal("#12AB34", saved.PinBorder.ColorHex);
            Assert.False(window.HasChanges);
            window.Close();
        });
    }

    /// <summary>
    /// Closing Settings while the colour is still being typed puts every other change into effect and keeps the colour
    /// in effect: only the colour waited, but closing dropped them all.
    /// </summary>
    [Fact]
    public void Closing_with_a_colour_half_typed_keeps_the_other_changes()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            var settings = new AppSettings { Language = "en", PinBorder = new() { ColorHex = "#2368AB" } };
            AppSettings? saved = null;
            IReadOnlyList<HotkeyProblem> Save(AppSettings draft) { saved = draft; return []; }

            using var window = new SettingsWindow(settings, new StartWithWindows(tasks: NoTasks.Instance), Save);
            _ = window.Handle;
            window.SetBorderColor("#12AB");
            window.SetNotifications(NotificationMode.Off);
            window.Close();
            Assert.NotNull(saved);
            Assert.Equal(NotificationMode.Off, saved.Notifications);
            Assert.Equal("#2368AB", saved.PinBorder.ColorHex);
        });
    }

    /// <summary>
    /// Every box people type in or choose from, and every button, is as tall as the others, as in Windows 11: lists that
    /// drop down were taller than the number boxes beside them, and the search boxes taller again.
    /// </summary>
    [Fact]
    public void Every_box_and_button_is_the_same_height()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var window = new SettingsWindow(new AppSettings { Language = "en", ExperimentalFeatures = true }, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
            window.Show();
            Application.DoEvents();
            int standard = SettingsStyle.Unit(window, BoxHeight.Standard);
            var boxes = Descendants(window).Where(control => control is ComboBox { Parent: not InputFrame } or PlainButton { AutoSize: true }
                or InputFrame && !Descendants(control).Any(inner => inner is ListBox or ListView)).ToList();
            Assert.True(boxes.Count > 40, $"Only {boxes.Count} found.");
            Assert.All(boxes, box => Assert.True(box.Height == standard, $"{box.GetType().Name} '{box.Text}' is {box.Height}, not {standard}."));
            window.Close();
        });
    }

    /// <summary>Made again while something else is being used, Settings comes back without taking the keyboard from it.</summary>
    [Fact]
    public void Settings_made_again_quietly_leaves_the_keyboard_where_it_is()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            Support.Desktop.GainForegroundRights();
            using var inUse = new Form { StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(50, 50, 300, 200) };
            inUse.Show();
            Support.Desktop.Activate(inUse.Handle);
            Application.DoEvents();
            Assert.Equal(inUse.Handle, Native.User32.GetForegroundWindow());
            using var window = new SettingsWindow(new AppSettings { Language = "en" }, new StartWithWindows(tasks: NoTasks.Instance), _ => []) { Quiet = true };
            window.Show();
            for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
            Assert.True(window.Visible);
            Assert.True((Native.User32.GetWindowLongPtr(window.Handle, Native.User32.GWL_EXSTYLE) & 0x8) != 0, "Not on top."); // WS_EX_TOPMOST
            Assert.Equal(inUse.Handle, Native.User32.GetForegroundWindow());
            window.Close();
        });
    }

    [Theory]
    [InlineData("en", 100)] [InlineData("en", 150)] [InlineData("en", 200)]
    [InlineData("zh-Hans", 100)] [InlineData("zh-Hans", 150)] [InlineData("zh-Hans", 200)]
    [InlineData("zh-Hant", 100)] [InlineData("zh-Hant", 150)] [InlineData("zh-Hant", 200)]
    public void Scaled_layout_fits_the_screen_and_has_no_bar_for_saving(string language, int percent)
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            try
            {
                UiText.Initialize(language);
                using var window = new SettingsWindow(new AppSettings { Language = language }, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
                using var scaledFont = new Font(window.Font.FontFamily, window.Font.Size * percent / 100f);
                window.Font = scaledFont;
                window.Scale(new SizeF(percent / 100f, percent / 100f));
                window.Show();
                Application.DoEvents();
                // Too big for the screen, Windows shows it maximized, which always fits.
                Assert.True(window.WindowState == FormWindowState.Maximized || Screen.FromControl(window).WorkingArea.Contains(window.Bounds));
                // Changes go into effect as they are made: there is no bar for saving to find room for.
                Assert.DoesNotContain(Descendants(window).OfType<Button>(), button => button.Text.Replace("&", "") is "Save" or "Discard" or "Apply");
                TabControl tabs = Descendants(window).OfType<TabControl>().Single();
                foreach (int page in Enumerable.Range(0, tabs.TabPages.Count))
                {
                    tabs.SelectedIndex = page;
                    Application.DoEvents();
                    if (Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") is { } folder)
                    {
                        Directory.CreateDirectory(folder);
                        using var image = new Bitmap(window.Width, window.Height);
                        window.DrawToBitmap(image, new Rectangle(Point.Empty, window.Size));
                        image.Save(Path.Combine(folder, $"{language}-{percent}-page{page}.png"));
                    }
                }
                window.Close();
            }
            finally { UiText.Initialize("en"); }
        });
    }

    // A check shows each step in its own window: a moving bar while looking, the download's share, then Restart now.
    [Fact]
    public void The_update_window_shows_each_step_and_offers_the_restart_at_the_end()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var window = new UpdateWindow();
            window.Say(UiText.T("updates.checking"), UpdateWindow.Busy);
            window.Show();
            Application.DoEvents();
            Assert.Equal(UpdateWindow.Busy, window.Percent);
            Assert.Null(window.Offered);
            window.Say(string.Format(UiText.T("updates.downloading"), "9.9.9", 40), 40);
            Application.DoEvents();
            Evidence(window, "update-downloading");
            Assert.Equal(40, window.Percent);
            int restarts = 0;
            window.Offer(string.Format(UiText.T("updates.readyNamed"), "9.9.9"), UiText.T("updates.restartNow"), () => restarts++);
            Application.DoEvents();
            Evidence(window, "update-ready");
            Assert.Null(window.Percent);
            Assert.Equal("Restart now", window.Offered);
            Descendants(window).OfType<Button>().Single(button => button.Text == "Restart now").PerformClick();
            Assert.Equal(1, restarts);
            window.Close();
        });
        static void Evidence(Form window, string name)
        {
            if (Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") is not { } folder) return;
            Directory.CreateDirectory(folder);
            using var image = new Bitmap(window.Width, window.Height);
            window.DrawToBitmap(image, new Rectangle(Point.Empty, window.Size));
            image.Save(Path.Combine(folder, name + ".png"));
        }
    }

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

    // The owner, 26 Nov: what Glass, a background and Dark mode each are was hard to tell on one page. The Effects page has
    // a card for each, says what it is, and an app can have its own of each.
    [Fact]
    public void The_effects_page_has_a_card_each_for_background_glass_and_dark_mode()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            var settings = new AppSettings { Language = "en" };
            settings.Effects = settings.Effects with { Apps = [new AppGlassLevels { Program = "chrome", OwnGlass = false, OwnDark = true, DarkPagePercent = 25 }] };
            settings.Backgrounds = settings.Backgrounds with { Everywhere = new BackgroundChoice().WithItems(
                [new BackgroundItem { File = @"C:\a\sea.mp4", Volume = 30 }, new BackgroundItem { File = @"C:\a\waves.mp4" }]) };
            using var window = new SettingsWindow(settings, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
            window.Show();
            TabControl tabs = Descendants(window).OfType<TabControl>().Single();
            tabs.SelectedIndex = tabs.TabPages.Cast<TabPage>().ToList().FindIndex(page => page.Text == "Effects");
            Application.DoEvents();
            string[] Cards() => [.. Descendants(tabs.SelectedTab!).OfType<SettingsCard>().Select(card => card.Text)];
            Assert.Equal(["Apps", "Background for Every app", "Glass for Every app", "Dark mode for Every app", "For every app", "Areas to keep"], Cards());
            Assert.Contains(Descendants(window).OfType<SwitchBox>(), box => box.Visible && box.Text == UiText.T("settings.dark.detect"));
            // The first video's sound given to the whole set: the list then shows it on both.
            ListBox items = Descendants(window).OfType<ThemedList>().Single(list => list.Visible && list.AccessibleName == UiText.T("settings.backgrounds.items"));
            Assert.DoesNotContain("30", (string)items.Items[1]);
            Descendants(window).OfType<Button>().Single(button => button.Visible && button.Text == UiText.T("settings.backgrounds.applyAllButton")).PerformClick();
            Application.DoEvents();
            Assert.Contains("30", (string)items.Items[1]);
            // The chosen video's own Glass levels, starting from the app's.
            SwitchBox itemOwn = Descendants(window).OfType<SwitchBox>().Single(box => box.Text == UiText.T("settings.backgrounds.ownGlass"));
            NumberSlider itemPage = Descendants(Card("Background for")).OfType<NumberSlider>().Single(slider => slider.AccessibleName == UiText.T("settings.effects.background"));
            Assert.False(itemPage.Visible); // Hidden while it uses the app's, so they don't repeat the Glass card's.
            itemOwn.Checked = true;
            Application.DoEvents();
            Assert.True(itemPage.Visible && itemPage.Enabled);
            Assert.Equal(15, (int)itemPage.Number.Value);

            ListBox list = Descendants(window).OfType<BackgroundList>().Single();
            list.SelectedIndex = 1;
            Application.DoEvents();
            Assert.Equal("Dark mode for chrome", Cards()[3]);
            // What is the same for every app stays in view with an app chosen.
            Assert.True(Descendants(window).OfType<SwitchBox>().Single(box => box.Text == UiText.T("settings.dark.detect")).Visible);
            Assert.True(Descendants(window).OfType<SwitchBox>().Single(box => box.Text == UiText.T("settings.effects.layeredGlass")).Visible);
            Assert.True(Descendants(window).OfType<SwitchBox>().Single(box => box.Text == UiText.T("settings.backgrounds.pauseSaver")).Visible);
            SwitchBox Own(string key) => Descendants(window).OfType<SwitchBox>().Single(box => box.Text == UiText.T(key));
            Assert.False(Own("settings.apps.ownGlass").Checked);
            Assert.True(Own("settings.apps.ownDark").Checked);
            SettingsCard Card(string start) => Descendants(tabs.SelectedTab!).OfType<SettingsCard>().Single(card => card.Text.StartsWith(start, StringComparison.Ordinal));
            NumberSlider Shown(string key) => new[] { "Glass for", "Dark mode for" }.SelectMany(start => Descendants(Card(start))).OfType<NumberSlider>()
                .Single(slider => slider.Visible && slider.AccessibleName == UiText.T(key));
            Assert.Equal((25, true), ((int)Shown("settings.dark.page").Number.Value, Shown("settings.dark.page").Enabled));
            Assert.False(Shown("settings.effects.background").Enabled); // Every app's Glass, shown but not its own.

            Own("settings.apps.ownGlass").Checked = true;
            Assert.True(Shown("settings.effects.background").Enabled);
            Own("settings.apps.ownDark").Checked = false;
            Assert.False(Shown("settings.dark.page").Enabled);
            Assert.Equal(10, (int)Shown("settings.dark.page").Number.Value); // Back to Every app's.
            window.Close();
        });
    }

    // The owner, 23 Nov: General has a button to check for updates under New versions; it opens the tray's check.
    [Fact]
    public void General_has_a_button_to_check_for_updates()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            int checks = 0;
            using var window = new SettingsWindow(new AppSettings { Language = "en" }, new StartWithWindows(tasks: NoTasks.Instance), _ => [])
                { CheckForUpdates = () => checks++ };
            window.Show();
            Application.DoEvents();
            SettingRowPanel row = Descendants(window).OfType<SettingRowPanel>().Single(row => row.Text == UiText.T("updates.check"));
            Button check = Descendants(row).OfType<Button>().Single(button => button.Text == UiText.T("updates.checkNow"));
            if (check.Enabled)
            {
                check.PerformClick();
                Assert.Equal(1, checks);
            }
            window.Close();
        });
    }

    // The owner, 23 Nov: a background can be several pictures and videos taking turns, and a file that was moved or
    // deleted says so in the list instead of failing quietly.
    [Theory]
    [InlineData("en")] [InlineData("zh-Hans")] [InlineData("zh-Hant")]
    public void A_background_set_lists_its_items_and_marks_one_that_is_gone(string language)
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize(language);
            string picture = Path.Combine(Path.GetTempPath(), "WinScreen set " + Guid.NewGuid().ToString("N") + ".png");
            using (var bitmap = new Bitmap(32, 18)) { using (Graphics g = Graphics.FromImage(bitmap)) g.Clear(Color.SteelBlue); bitmap.Save(picture); }
            try
            {
                var choice = new BackgroundChoice().WithItems([new BackgroundItem { File = picture },
                    new BackgroundItem { File = @"C:\gone\sea.mp4", Volume = 40 }, new BackgroundItem { File = "https://example.com/hill.jpg" }]);
                AppSettings? applied = null;
                using var window = new SettingsWindow(new AppSettings { Language = language, ExperimentalFeatures = true,
                    Backgrounds = new BackgroundPreferences { Everywhere = choice } }, new StartWithWindows(tasks: NoTasks.Instance), chosen =>
                {
                    applied = chosen;
                    return [];
                });
                window.Show();
                TabControl tabs = Descendants(window).OfType<TabControl>().Single();
                tabs.SelectedTab = tabs.TabPages.Cast<TabPage>().Single(page => page.Text == UiText.T("settings.backgrounds"));
                void Pump() { for (int i = 0; i < 5; i++) { Application.DoEvents(); Thread.Sleep(10); } }
                Pump();
                ThemedList items = Descendants(window).OfType<ThemedList>().Single(list => list.AccessibleName == UiText.T("settings.backgrounds.items"));
                Assert.True(items.Visible);
                // Whether a file is there is looked up away from the window, which fills in the answer.
                for (int i = 0; i < 100 && !((string)items.Items[1]).Contains(string.Format(UiText.T("settings.backgrounds.missing"), "sea.mp4")); i++) Pump();
                Assert.Equal([Path.GetFileName(picture), string.Format(UiText.T("settings.backgrounds.withSound"),
                        string.Format(UiText.T("settings.backgrounds.missing"), "sea.mp4"), 40), "https://example.com/hill.jpg"],
                    items.Items.Cast<string>());
                SettingRowPanel order = Descendants(window).OfType<SettingRowPanel>().Single(row => row.Text == UiText.T("settings.backgrounds.order"));
                Assert.True(order.Visible);
                // The row with every button, in the narrowest window, in each language, and its sound row with its own note.
                window.WindowState = FormWindowState.Normal;
                window.Size = window.MinimumSize;
                items.SelectedIndex = 1;
                Pump();
                Button[] buttons = [.. Descendants(window).OfType<SettingRowPanel>().Single(row => row.Text == UiText.T("settings.backgrounds.file"))
                    .Controls.OfType<FlowLayoutPanel>().SelectMany(panel => panel.Controls.OfType<Button>()).Where(button => button.Visible)];
                Assert.Equal(5, buttons.Length);
                SettingRowPanel files = Descendants(window).OfType<SettingRowPanel>().Single(row => row.Text == UiText.T("settings.backgrounds.file"));
                Rectangle room = files.RectangleToScreen(files.ClientRectangle);
                // Room is left for the row's own name, and no button runs past its end.
                Assert.All(buttons, button => Assert.True(button.RectangleToScreen(button.ClientRectangle) is var at &&
                    at.Left >= room.Left + 140 && at.Right <= room.Right, $"{language}: {button.Text} at {at}, in {room}"));
                SettingRowPanel Row(string key) => Descendants(window).OfType<SettingRowPanel>().Single(row => row.Visible && row.Text == UiText.T(key));
                Assert.Equal(UiText.T("settings.backgrounds.soundHelp"), Row("settings.backgrounds.sound").Description);
                Assert.True(Row("settings.backgrounds.switch").Visible);
                if (Descendants(window).OfType<ScrollPage>().Single(page => page.Contains(items)) is { } scroller)
                    scroller.ScrollControlIntoView(Row("settings.backgrounds.brightness"));
                Pump();
                if (Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") is { } folder)
                {
                    Directory.CreateDirectory(folder);
                    using var image = new Bitmap(window.Width, window.Height);
                    window.DrawToBitmap(image, new Rectangle(Point.Empty, window.Size));
                    image.Save(Path.Combine(folder, $"background-set-{language}.png"));
                    (Descendants(window).OfType<ScrollPage>().Single(page => page.Contains(items))).ScrollControlIntoView(files);
                    Pump();
                    window.DrawToBitmap(image, new Rectangle(Point.Empty, window.Size));
                    image.Save(Path.Combine(folder, $"background-set-files-{language}.png"));
                }
                // The list's choice is the one the rows under it change; moving it down keeps it chosen.
                items.SelectedIndex = 1;
                Pump();
                Descendants(window).OfType<Button>().Single(button => button.Text == UiText.T("settings.backgrounds.moveDown")).PerformClick();
                Assert.True(window.SaveChanges());
                Assert.Equal(["https://example.com/hill.jpg", @"C:\gone\sea.mp4"], applied!.Backgrounds.Everywhere.More.Select(item => item.File));
                Assert.Equal(2, items.SelectedIndex);
                window.Close();
            }
            finally { File.Delete(picture); UiText.Initialize("en"); }
        });
    }

    // From a window's Effects menu: Settings opens on Backgrounds with that app chosen, listed with nothing of its own
    // yet, so Its own background is there to turn on.
    [Fact]
    public void A_windows_background_opens_with_its_app_chosen()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var window = new SettingsWindow(new AppSettings { Language = "en", ExperimentalFeatures = true }, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
            window.Show();
            Application.DoEvents();
            window.ShowBackgroundOf("Notes.exe");
            Application.DoEvents();
            TabControl tabs = Descendants(window).OfType<TabControl>().Single();
            Assert.Equal(UiText.T("settings.backgrounds"), tabs.SelectedTab!.Text);
            BackgroundList list = Descendants(window).OfType<BackgroundList>().Single();
            Assert.Equal("Notes", (list.SelectedItem as BackgroundEntry)?.Program);
            SwitchBox own = Descendants(window).OfType<SwitchBox>().Single(box => box.Text == UiText.T("settings.apps.ownBackground"));
            Assert.True(own.Visible);
            Assert.False(own.Checked);
            window.Close();
        });
    }

    // The owner, 23 Nov: Glass had a card of its own above the list of apps. Now Every app's card holds the levels every
    // app starts from, with the switch for Glass that fades the page; an app's card holds its own instead.
    [Fact]
    public void Every_apps_card_holds_the_main_glass_levels_and_an_apps_card_its_own()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var window = new SettingsWindow(new AppSettings { Language = "en", ExperimentalFeatures = true }, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
            window.Show();
            TabControl tabs = Descendants(window).OfType<TabControl>().Single();
            tabs.SelectedTab = tabs.TabPages.Cast<TabPage>().Single(page => page.Text == UiText.T("settings.backgrounds"));
            void Pump() { for (int i = 0; i < 5; i++) { Application.DoEvents(); Thread.Sleep(10); } }
            Pump();
            SwitchBox Switch(string key) => Descendants(window).OfType<SwitchBox>().Single(box => box.Text == UiText.T(key));
            Assert.Contains(Descendants(window).OfType<SettingsCard>(), card => card.Text == "Glass for Every app");
            Assert.Contains(Descendants(window).OfType<SettingsCard>(), card => card.Text == "Apps");
            Assert.True(Switch("settings.effects.layeredGlass").Visible);
            Assert.False(Switch("settings.apps.ownGlass").Visible);
            window.AddApp("Notes.exe");
            Pump();
            Assert.True(Switch("settings.effects.layeredGlass").Visible); // The same for every app, so shown for each.
            Assert.True(Switch("settings.apps.ownGlass").Visible);
            Descendants(window).OfType<BackgroundList>().Single().SelectedIndex = 0;
            Pump();
            Assert.True(Switch("settings.effects.layeredGlass").Visible);
            window.Close();
        });
    }

    /// <summary>
    /// A wider window gives every row the same extra room, up to a width still easy to read; maximized, Settings
    /// stops staying above other windows and views, and stays above them again when made smaller.
    /// </summary>
    [Fact]
    public void A_wider_window_widens_every_row_and_maximized_it_stops_staying_on_top()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var window = new SettingsWindow(new AppSettings { Language = "en" }, new StartWithWindows(tasks: NoTasks.Instance), _ => []) { TopMost = true };
            window.Show();
            Application.DoEvents();
            int[] Widths() => [.. Descendants(window).OfType<SwitchBox>().Where(option => !option.Compact && option.Visible)
                .Select(option => option.Width).Distinct()];
            int usual = Assert.Single(Widths());
            Assert.True(window.MinimumSize.Width >= window.Width);

            window.Width += 200; // Still short of the widest a row gets.
            Application.DoEvents();
            int wider = Assert.Single(Widths());
            Assert.Equal(usual + 200, wider);

            window.WindowState = FormWindowState.Maximized;
            Application.DoEvents();
            Assert.True(window.FillsScreen);
            int widest = Assert.Single(Widths());
            Assert.True(widest <= SettingsStyle.Unit(window, ScrollPage.WidestCard), $"{widest}");
            Assert.Equal(0, User32.GetWindowLongPtr(window.Handle, User32.GWL_EXSTYLE) & User32.WS_EX_TOPMOST);

            window.WindowState = FormWindowState.Normal;
            Application.DoEvents();
            Assert.NotEqual(0, User32.GetWindowLongPtr(window.Handle, User32.GWL_EXSTYLE) & User32.WS_EX_TOPMOST);
            window.Close();
        });
    }

    /// <summary>
    /// As in Windows 11's Settings, every page's title and cards share one column: the same
    /// left and right edges on every page, filling the room at the usual size, and at most a readable width, centred, in
    /// a maximized window, whether it was maximized before or after it showed.
    /// </summary>
    [Fact]
    public void Every_page_lines_up_in_one_column_centred_when_maximized()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            var settings = new AppSettings { Language = "en", ExperimentalFeatures = true, ExcludedPrograms = ["notepad"] };
            settings.SavedSetups.Add(new ProgramSetup { Program = "notepad", Pinned = true });
            foreach ((string how, bool maximized, bool first) in new[] { ("usual", false, false), ("maximized", true, false),
                         ("maximized before showing", true, true) })
            {
                using var window = new SettingsWindow(settings, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
                window.StartPosition = FormStartPosition.Manual; // As when it opens where it was last left.
                window.Bounds = new Rectangle(new Point(20, 20), window.Size);
                window.TopMost = true;
                if (first) window.WindowState = FormWindowState.Maximized;
                window.Show();
                // Windows may show the first window of a process maximized, as the program that started it asked.
                window.WindowState = maximized ? FormWindowState.Maximized : FormWindowState.Normal;
                void Pump() { for (int i = 0; i < 8; i++) { Application.DoEvents(); Thread.Sleep(15); } }
                Pump();
                TabControl tabs = Descendants(window).OfType<TabControl>().Single();
                Control title = Descendants(window).OfType<Label>().Single(label => label.Font == SettingsStyle.PageTitleFont);
                Control side = Descendants(window).OfType<NavList>().Single().Parent!;
                int Unit(int value) => SettingsStyle.Unit(window, value);
                var edges = new List<(int Left, int Right, string What)>();
                foreach (TabPage page in tabs.TabPages)
                {
                    tabs.SelectedTab = page;
                    Pump();
                    // The cards on a page that scrolls; the row of search and filter, and the table, on the page of actions.
                    Control[] column = Descendants(page).OfType<SettingsCard>().Where(card => card.Visible).Cast<Control>().ToArray();
                    if (column.Length == 0)
                        column = Descendants(page).Where(part => part is InputFrame { Dock: DockStyle.Fill, Parent: ColumnPanel } or
                            TableLayoutPanel { Dock: DockStyle.Top, Parent: ColumnPanel }).ToArray();
                    Assert.NotEmpty(column);
                    Rectangle titleOnScreen = title.RectangleToScreen(title.ClientRectangle);
                    foreach (Control part in column)
                    {
                        Rectangle r = part.RectangleToScreen(part.ClientRectangle);
                        edges.Add((r.Left, r.Right, $"{how} {page.Text}: {part.Text}"));
                        Assert.InRange(r.Left - titleOnScreen.Left, -Unit(4), Unit(4)); // The title's big letters stand a little in.
                    }
                }
                int left = edges[0].Left, right = edges[0].Right;
                foreach ((int l, int r, string what) in edges)
                {
                    Assert.True(Math.Abs(l - left) <= Unit(2), $"{what} starts at {l}, not {left}.");
                    Assert.True(Math.Abs(r - right) <= Unit(2), $"{what} ends at {r}, not {right}.");
                }
                if (!maximized) { window.Close(); continue; }
                Assert.True(right - left <= Unit(ScrollPage.WidestCard) + Unit(2), $"{right - left} wide.");
                Rectangle room = window.RectangleToScreen(window.ClientRectangle);
                int roomLeft = side.RectangleToScreen(side.ClientRectangle).Right;
                int before = left - roomLeft, after = room.Right - right;
                Assert.True(Math.Abs(before - after) <= Unit(24), $"Not centred: {before} before, {after} after.");
                window.Close();
            }
        });
    }

    /// <summary>
    /// At the usual size every action in the table shows whole, in each language, with what it works on, its
    /// shortcuts and its state: nothing is cut short with an ellipsis. Options listed with them may be cut short.
    /// </summary>
    [Theory]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public void Every_entry_in_the_table_of_actions_shows_whole(string language)
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize(language);
            try
            {
                using var window = new SettingsWindow(new AppSettings { Language = language, ExperimentalFeatures = true },
                    new StartWithWindows(tasks: NoTasks.Instance), _ => []);
                window.Show();
                window.WindowState = FormWindowState.Normal; // Windows may show a process's first window maximized.
                TabControl tabs = Descendants(window).OfType<TabControl>().Single();
                tabs.SelectedIndex = 7;
                for (int i = 0; i < 8; i++) { Application.DoEvents(); Thread.Sleep(15); }
                ListView table = Descendants(window).OfType<ListView>().Single();
                const TextFormatFlags measure = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
                foreach (ListViewItem row in table.Items)
                    for (int column = row.Tag is AppCommand ? 0 : 1; column < table.Columns.Count; column++)
                    {
                        int inset = SettingsStyle.Unit(table, (column == 0 ? 18 : 12) + 4);
                        if (column == 0 && CommandCatalog.IsExperimental((AppCommand)row.Tag!))
                            inset += SettingsStyle.Unit(table, 8) + MenuParts.TagSize(value => SettingsStyle.Unit(table, value)).Width;
                        int needs = Native.DirectText.MeasureText(row.SubItems[column].Text, table.Font, Size.Empty, measure).Width + inset; // As it is drawn.
                        Assert.True(needs <= table.Columns[column].Width,
                            $"{language}: \"{row.SubItems[column].Text}\" needs {needs}, has {table.Columns[column].Width}; columns " +
                            string.Join(", ", table.Columns.Cast<ColumnHeader>().Select(header => header.Width)) + $" in {table.ClientSize.Width}.");
                    }
                window.Close();
            }
            finally { UiText.Initialize("en"); }
        });
    }

    /// <summary>
    /// Every setting's icon, and the first letter of its name, sit at exactly the same place from the left on every
    /// page: at the usual size, wider, maximized, after the experimental settings are turned off and while a search
    /// filters the pages. And every setting in a card has an icon, so no name starts further left than the others.
    /// </summary>
    [Fact]
    public void Every_setting_lines_up_its_icon_and_name_to_the_pixel()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            var settings = new AppSettings { Language = "en", ExperimentalFeatures = true };
            using var window = new SettingsWindow(settings, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
            window.StartPosition = FormStartPosition.Manual;
            window.Location = new Point(20, 20);
            window.Show();
            window.WindowState = FormWindowState.Normal;
            void Pump() { for (int i = 0; i < 8; i++) { Application.DoEvents(); Thread.Sleep(15); } }
            Pump();
            TabControl tabs = Descendants(window).OfType<TabControl>().Single();
            var places = new Dictionary<(int Icon, int Words), List<string>>();
            void Measure(string when)
            {
                foreach (TabPage page in tabs.TabPages)
                {
                    tabs.SelectedTab = page;
                    Pump();
                    foreach (Control row in Descendants(page).Where(row => row.Visible && row.Parent is { Visible: true } &&
                                 row is SwitchBox { Compact: false } or SettingRowPanel && Descendants(page).OfType<SettingsCard>().Any(card => card.Contains(row))))
                    {
                        char glyph = row is SwitchBox option ? option.Glyph : ((SettingRowPanel)row).Glyph;
                        Assert.True(glyph != '\0', $"{when}, {page.Text}: \"{row.Text}\" has no icon.");
                        int left = row.RectangleToScreen(row.ClientRectangle).Left - window.RectangleToScreen(window.ClientRectangle).Left
                            - (ScrollShift(row));
                        var place = (left + SettingsStyle.Unit(row, SettingText.IconLeft), left + SettingText.Left(row, glyph));
                        if (!places.TryGetValue(place, out List<string>? rows)) places[place] = rows = [];
                        rows.Add($"{when}, {page.Text}: {row.Text}");
                    }
                }
            }
            // The column moves in a wider window; what is measured is the place within the column.
            int ScrollShift(Control row)
            {
                for (Control? up = row; up is not null; up = up.Parent)
                    if (up is ScrollPage page) return page.Shift;
                return 0;
            }
            Measure("usual");
            window.Width += 260;
            Pump();
            Measure("wider");
            window.WindowState = FormWindowState.Maximized;
            Pump();
            Measure("maximized");
            window.WindowState = FormWindowState.Normal;
            window.SetOption(nameof(AppSettings.ExperimentalFeatures), false);
            Pump();
            Measure("experimental off");
            Descendants(window).OfType<TextBox>().First(box => box.AccessibleName == UiText.T("settings.search")).Text = "anchor";
            Pump();
            Measure("searching");
            Assert.True(places.Count == 1, "Icons and names start at more than one place: " +
                string.Join("; ", places.Select(pair => $"{pair.Key}: {pair.Value.Count} rows, such as {pair.Value[0]}")));
            window.Close();
        });
    }

    /// <summary>
    /// After the window is maximized and put back, no page keeps a dark sideways scroll bar for the width it had, and
    /// a page that fits shows no scroll bar at all.
    /// </summary>
    [Fact]
    public void Pages_never_scroll_sideways_and_show_a_scroll_bar_only_when_they_overflow()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var window = new SettingsWindow(new AppSettings { Language = "en" }, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
            window.StartPosition = FormStartPosition.Manual;
            window.Bounds = new Rectangle(0, 0, 1100, 800);
            window.Show();
            void Pump() { for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); } }
            TabControl tabs = Descendants(window).OfType<TabControl>().Single();
            var problems = new List<string>();
            for (int page = 0; page < tabs.TabCount; page++)
            {
                tabs.SelectedIndex = page;
                foreach (FormWindowState state in new[] { FormWindowState.Normal, FormWindowState.Maximized, FormWindowState.Normal })
                {
                    window.WindowState = state;
                    Pump();
                    foreach (ScrollHost host in Descendants(tabs.SelectedTab!).OfType<ScrollHost>())
                    {
                        ScrollPage scrolling = host.Page;
                        if ((User32.GetWindowLongPtr(scrolling.Handle, User32.GWL_STYLE) & 0x00100000) != 0)
                            problems.Add($"page {page} {state}: scrolls sideways");
                        int bottom = scrolling.Controls.Cast<Control>().Where(c => c.Visible).Select(c => c.Bottom + c.Margin.Bottom).DefaultIfEmpty(0).Max();
                        bool fits = bottom - scrolling.AutoScrollPosition.Y <= host.ClientSize.Height;
                        bool bar = host.Controls.OfType<ThinScrollBar>().Any(b => b.Visible);
                        if (fits && bar) problems.Add($"page {page} {state}: shows a scroll bar though it fits");
                    }
                }
            }
            Assert.True(problems.Count == 0, string.Join("; ", problems));
            window.Close();
        });
    }

    /// <summary>Numbers are set with a slider: the arrow keys move it a step, never past its ends. The wheel doesn't move it.</summary>
    [Fact]
    public void Number_sliders_move_by_steps_within_their_range()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var window = new SettingsWindow(new AppSettings { Language = "en" }, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
            window.Show();
            Application.DoEvents();
            NumberSlider[] sliders = Descendants(window).OfType<NumberSlider>().ToArray();
            Assert.NotEmpty(sliders);
            Assert.DoesNotContain(Descendants(window).OfType<NumericUpDown>(), number => number.Visible);
            // A slider that is off until something else is chosen (Sound, for a video) stays as it is.
            foreach (NumberSlider slider in sliders.Where(slider => slider.Number.Enabled))
            {
                NumericUpDown number = slider.Number;
                // A scaled number (Glass's fade range) moves 0 to 100 as shown, by 1, whatever it keeps.
                var scaled = number as ScaledNumber;
                decimal Shown() => scaled?.Shown ?? number.Value;
                decimal step = scaled is null ? Math.Max(1, number.Increment) : 1;
                decimal lowest = scaled is null ? number.Minimum : 0, highest = scaled is null ? number.Maximum : 100;
                number.Value = number.Minimum;
                Assert.Equal(lowest, Shown());
                typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(slider, [new KeyEventArgs(Keys.Right)]);
                Assert.Equal(lowest + step, Shown());
                typeof(Control).GetMethod("OnMouseWheel", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(slider,
                    [new HandledMouseEventArgs(MouseButtons.None, 0, 0, 0, -120)]);
                Assert.Equal(lowest + step, Shown());
                typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(slider, [new KeyEventArgs(Keys.Left)]);
                Assert.Equal(number.Minimum, number.Value);
                typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(slider, [new KeyEventArgs(Keys.Left)]);
                Assert.Equal(number.Minimum, number.Value);
                typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(slider, [new KeyEventArgs(Keys.End)]);
                Assert.Equal(number.Maximum, number.Value);
                Assert.Equal(highest, Shown());
            }
            window.Close();
        });
    }

    // The owner, 8 Dec: "don't limit to 30s, give it a slider in winscreen settings".
    [Theory]
    [InlineData("en", "30 s", "2 min 30 s")]
    [InlineData("zh-Hans", "30 秒", "2 分钟 30 秒")]
    public void A_views_last_seconds_have_a_slider_that_reads_in_minutes_and_seconds(string language, string first, string later)
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize(language);
            try
            {
                AppSettings? applied = null;
                using var window = new SettingsWindow(new AppSettings { Language = language }, new StartWithWindows(tasks: NoTasks.Instance), chosen =>
                {
                    applied = chosen;
                    return [];
                });
                window.Show();
                Application.DoEvents();
                NumberSlider slider = Descendants(window).OfType<NumberSlider>().Single(s => s.AccessibleName == UiText.T("settings.pip.replay"));
                Assert.Equal(first, slider.AccessibilityObject.Value);
                slider.Number.Value = 150;
                Assert.Equal(later, slider.AccessibilityObject.Value);
                Assert.True(window.SaveChanges());
                Assert.Equal(150, applied!.PipViews.ReplaySeconds);
                if (Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") is { } folder)
                {
                    Control card = slider;
                    while (card.Parent is { } parent && card is not SettingsCard) card = parent;
                    Control page = card;
                    while (page.Parent is { } parent && page is not TabPage) page = parent;
                    Descendants(window).OfType<TabControl>().Single().SelectedTab = (TabPage)page;
                    Application.DoEvents();
                    (card.Parent as ScrollableControl)?.ScrollControlIntoView(card);
                    Application.DoEvents();
                    Directory.CreateDirectory(folder);
                    using var whole = new Bitmap(window.Width, window.Height);
                    window.DrawToBitmap(whole, new Rectangle(Point.Empty, window.Size));
                    Rectangle place = window.RectangleToClient(card.RectangleToScreen(card.ClientRectangle));
                    place.Offset(window.PointToScreen(Point.Empty).X - window.Left, window.PointToScreen(Point.Empty).Y - window.Top);
                    place.Intersect(new Rectangle(Point.Empty, window.Size));
                    using Bitmap image = whole.Clone(place, whole.PixelFormat);
                    image.Save(Path.Combine(folder, $"replay-length-{language}.png"));
                }
                window.Close();
            }
            finally { UiText.Initialize("en"); }
        });
    }

    /// <summary>
    /// The wheel over any setting scrolls the page and changes nothing: over a slider, a list to choose from, a
    /// switch and the box for a program's name. A list with more in it than it shows scrolls itself until its end, and
    /// then the page goes on.
    /// </summary>
    [Fact]
    public void The_wheel_scrolls_the_page_and_never_changes_a_setting()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            var settings = new AppSettings { Language = "en" };
            settings.ExcludedPrograms = [.. Enumerable.Range(1, 30).Select(index => "program" + index)];
            settings.Effects = settings.Effects with { Apps = [.. Enumerable.Range(1, 12).Select(index => new AppGlassLevels { Program = "app" + index })] };
            using var window = new SettingsWindow(settings, new StartWithWindows(tasks: NoTasks.Instance), _ => []) { StartPosition = FormStartPosition.Manual, Location = new Point(40, 40), TopMost = true };
            window.Show();
            window.Height = 460; // Short enough that every page used here scrolls.
            window.Activate();
            Application.DoEvents();
            bool Wheel(Control over, int notches)
            {
                Point at = over.PointToScreen(new Point(over.Width / 2, over.Height / 2));
                var message = Message.Create(over.Handle, 0x020A, (nint)(notches * 120 << 16), (nint)((at.Y << 16) | (at.X & 0xFFFF)));
                bool taken = window.RouteWheel(message);
                Application.DoEvents();
                return taken;
            }
            ScrollPage Page(Control control)
            {
                for (Control? up = control; up is not null; up = up.Parent) if (up is ScrollPage page) return page;
                throw new InvalidOperationException("Not on a page.");
            }

            window.PageIndex = 4; // Appearance: sliders first.
            Application.DoEvents();
            NumberSlider slider = Descendants(window).OfType<NumberSlider>().First(control => control.Visible);
            ScrollPage appearance = Page(slider);
            decimal before = slider.Number.Value;
            Assert.True(Wheel(slider, -1), "The wheel over a slider was left alone.");
            Assert.Equal(before, slider.Number.Value);
            Assert.True(appearance.AutoScrollPosition.Y < 0, "The page didn't scroll.");

            window.PageIndex = 0; // General: the language and look lists, and switches.
            Application.DoEvents();
            ComboBox look = Descendants(window).OfType<ThemedCombo>().First(combo => combo.Visible && combo.Items.Count == 3);
            int chosen = look.SelectedIndex;
            Assert.True(Wheel(look, -1), "The wheel over a list was left alone.");
            Assert.Equal(chosen, look.SelectedIndex);
            Assert.True(Page(look).AutoScrollPosition.Y < 0, "The page didn't scroll over a list.");

            window.PageIndex = 8; // Programs: a long list, and the box for a name.
            Application.DoEvents();
            ThemedList list = Descendants(window).OfType<ThemedList>().First(control => control.Visible && control.Items.Count == 30);
            ScrollPage programs = Page(list);
            programs.AutoScrollPosition = Point.Empty;
            Assert.True(Wheel(list, -1));
            Assert.True(list.TopIndex > 0, "The long list didn't scroll.");
            Assert.Equal(0, programs.AutoScrollPosition.Y);
            // The list's own thin bar follows it (the owner, 29 Nov: it stayed where it was).
            int BarAt()
            {
                Control frame = list.Parent!.Parent!;
                object bar = frame.GetType().GetField("_bar", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(frame)!;
                return (int)bar.GetType().GetField("_pos", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(bar)!;
            }
            Assert.Equal(list.TopIndex, BarAt());
            for (int i = 0; i < 40 && list.TopIndex + list.ClientSize.Height / list.ItemHeight < list.Items.Count; i++) Wheel(list, -1);
            Assert.Equal(list.TopIndex, BarAt());
            // The owner, 29 Nov: turning on past the list's end made the page jump. The same turn of the wheel stays
            // with the list; only a new one, after a pause, goes on to the page.
            Assert.True(Wheel(list, -1));
            Assert.Equal(0, programs.AutoScrollPosition.Y);
            Thread.Sleep(SettingsWindow.WheelHold + 100);
            Assert.True(Wheel(list, -1));
            Assert.True(programs.AutoScrollPosition.Y < 0, "The page didn't go on once the list was at its end.");
            ComboBox picker = Descendants(window).OfType<ThemedPicker>().First(control => control.Visible);
            string typed = picker.Text;
            Assert.True(Wheel(picker, 1));
            Assert.Equal(typed, picker.Text);

            // The owner, 29 Nov: the Effects app list stalled on every turn (Windows animated the scroll and held the
            // window up meanwhile), and three of its tall rows a turn moved most of what showed. A turn moves it about
            // as far as three ordinary rows, at once, and its bar follows.
            BackgroundList apps = Descendants(window).OfType<BackgroundList>().First();
            for (int index = 0; index < 20 && !apps.Visible; index++)
            {
                window.PageIndex = index;
                Application.DoEvents();
            }
            Assert.True(apps.Visible, "The app list isn't on the page chosen.");
            Assert.True(apps.ItemHeight > ListRows.RowHeight(apps) * 3 / 2, "The app list's rows aren't tall.");
            apps.TopIndex = 0;
            Thread.Sleep(SettingsWindow.WheelHold + 100);
            Assert.True(Wheel(apps, -1));
            Assert.Equal(1, apps.TopIndex);
            list = apps;
            Assert.Equal(apps.TopIndex, BarAt());
            window.Close();
        });
    }

    /// <summary>
    /// Removing a program from the apps table leaves the page where it was scrolled to, and the keyboard on the remove
    /// button that takes the removed one's place, so the next can be removed straight away.
    /// </summary>
    [Fact]
    public void Removing_an_app_keeps_the_page_where_it_was()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            var settings = new AppSettings { Language = "en", ExperimentalFeatures = true,
                PipOriginalPrograms = [.. Enumerable.Range(1, 8).Select(index => "app" + index)] };
            Desktop.GainForegroundRights(); // The keyboard is only followed in a window that has it.
            using var window = new SettingsWindow(settings, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
            window.Show();
            window.Activate();
            window.PageIndex = 1; // Picture-in-Picture.
            Application.DoEvents();
            PlainButton[] Removes() => [.. Descendants(window).OfType<PlainButton>().Where(button => button.AccessibleName?.StartsWith(
                UiText.T("settings.pip.apps.remove").Split("{0}")[0] + "app", StringComparison.Ordinal) == true)];
            PlainButton third = Removes()[2];
            ScrollPage page = (ScrollPage)Descendants(window).OfType<ScrollPage>().First(candidate => candidate.Contains(third));
            page.ScrollControlIntoView(third);
            Application.DoEvents();
            int scrolled = page.AutoScrollPosition.Y;
            Assert.True(scrolled < 0, "The page should be scrolled down to the table for this test.");
            third.Focus();
            Assert.True(third.Focused, "The test couldn't give the button the keyboard.");
            third.PerformClick();
            for (int i = 0; i < 5; i++) Application.DoEvents();
            Assert.Equal(7, Removes().Length);
            Assert.DoesNotContain(Removes(), button => button.AccessibleName == string.Format(UiText.T("settings.pip.apps.remove"), "app3"));
            Assert.Equal(scrolled, page.AutoScrollPosition.Y);
            Control? focused = Descendants(window).FirstOrDefault(control => control.Focused);
            Assert.True(Removes()[2].Focused, $"The keyboard should be on the next remove button, not {focused?.GetType().Name} {focused?.AccessibleName} {focused?.Text}.");
            window.Close();
        });
    }

    /// <summary>A search that moves Settings to another page leaves the keyboard in the search box.</summary>
    [Fact]
    public void Searching_keeps_typing_in_the_search_box_when_the_page_changes()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var window = new SettingsWindow(new AppSettings { Language = "en" }, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
            window.Show();
            window.PageIndex = 6;
            for (int i = 0; i < 5; i++) Application.DoEvents();
            TextBox search = Descendants(window).OfType<TextBox>().First(box => box.AccessibleName == UiText.T("settings.search"));
            search.Focus();
            Application.DoEvents();
            Assert.True(search.Focused);
            search.AppendText("transp"); // Only on General.
            for (int i = 0; i < 5; i++) Application.DoEvents();
            Assert.Equal(0, window.PageIndex);
            Assert.True(search.Focused, "The keyboard left the search box when the page changed.");
            Assert.Equal(search.TextLength, search.SelectionStart);
            window.Close();
        });
    }

    /// <summary>Menus can be kept plain even while Windows' Transparency effects is on, and the choice is saved.</summary>
    [Fact]
    public void Transparency_effects_in_menus_can_be_turned_off()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            AppSettings? saved = null;
            using var window = new SettingsWindow(new AppSettings { Language = "en" }, new StartWithWindows(tasks: NoTasks.Instance), draft => { saved = draft; return []; });
            window.Show();
            Application.DoEvents();
            CheckBox box = Descendants(window).OfType<CheckBox>().Single(b => b.Text == UiText.T("settings.menus.transparency"));
            Assert.True(box.Checked); // On by default: menus follow Windows.
            Assert.Equal(Environment.OSVersion.Version.Build >= 22000, box.Enabled);
            window.SetOption(nameof(AppSettings.MenuTransparency), false);
            Assert.True(window.ApplyChanges());
            Assert.False(saved!.MenuTransparency);
            window.Close();
        });
        try
        {
            Translucency.Allowed = false;
            Assert.False(MenuStyle.Translucent);
            Assert.Equal(MenuStyle.Back, MenuStyle.Ground);
        }
        finally { Translucency.Allowed = true; }
    }

    /// <summary>A value chosen on a slider is what gets saved.</summary>
    [Fact]
    public void A_value_chosen_on_a_slider_is_saved()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            var settings = new AppSettings { Language = "en" };
            int before = settings.Anchors.Size;
            AppSettings? saved = null;
            using var window = new SettingsWindow(settings, new StartWithWindows(tasks: NoTasks.Instance), draft => { saved = draft; return []; });
            window.Show();
            for (int i = 0; i < 5; i++) Application.DoEvents();
            NumberSlider slider = Descendants(window).OfType<NumberSlider>().Single(s => s.Number.Minimum == 32 && s.Number.Maximum == 72);
            typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(slider,
                [new KeyEventArgs(before >= 72 ? Keys.Left : Keys.Right)]);
            for (int i = 0; i < 5; i++) Application.DoEvents();
            Assert.True(window.ApplyChanges());
            Assert.Equal(before >= 72 ? before - 4 : before + 4, saved!.Anchors.Size);
            window.Close();
        });
    }

    /// <summary>Each list that drops down is wide enough for its longest choice, in every language.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public void Every_list_is_wide_enough_for_its_longest_choice(string language)
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize(language);
            using var window = new SettingsWindow(new AppSettings { Language = language, ExperimentalFeatures = true }, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
            window.Show();
            TabControl tabs = Descendants(window).OfType<TabControl>().Single();
            var short_ = new List<string>();
            for (int page = 0; page < tabs.TabCount; page++)
            {
                tabs.SelectedIndex = page;
                for (int i = 0; i < 5; i++) Application.DoEvents();
                foreach (SettingRowPanel row in Descendants(tabs.SelectedTab!).OfType<SettingRowPanel>())
                    if (row.Setting is ComboBox box)
                    {
                        int widest = box.Items.Cast<object>().Select(item => DirectText.MeasureText(box.GetItemText(item), box.Font, Size.Empty,
                            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width).DefaultIfEmpty(0).Max();
                        int room = box.Width - SettingsStyle.Unit(box, 11 + 44);
                        if (widest > room) short_.Add($"{row.Text}: {widest} > {room}");
                        if (box.Right > row.ClientSize.Width) short_.Add($"{row.Text}: past the row's edge");
                    }
            }
            Assert.True(short_.Count == 0, string.Join("; ", short_));
            window.Close();
        });
    }

    /// <summary>
    /// The pin border's colour is chosen as in Windows 11's Colors page (the owner, 8 Dec 2026): the row opens to
    /// Windows' colours and Custom colors, whose View colors opens a picker; the #RRGGBB box stays for typing.
    /// </summary>
    [Fact]
    public void The_pin_border_color_opens_to_Windows_colors_and_a_picker()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var window = new SettingsWindow(new AppSettings { Language = "en" }, new StartWithWindows(tasks: NoTasks.Instance), _ => []);
            window.Show();
            window.PageIndex = 4; // Appearance.
            Application.DoEvents();
            ColorGrid grid = Descendants(window).OfType<ColorGrid>().Single();
            Assert.False(grid.Visible);
            Button expand = Descendants(window).OfType<Button>().Single(button => button.AccessibleName == UiText.T("settings.pin.colors.show"));
            expand.PerformClick();
            Application.DoEvents();
            Assert.True(grid.Visible);
            Assert.Equal(UiText.T("settings.pin.colors.hide"), expand.AccessibleName);
            Button view = Descendants(window).OfType<Button>().Single(button => button.Text == UiText.T("settings.pin.colors.view"));
            Assert.True(view.Visible);
            Assert.Equal(WindowsColors.All.Length, grid.AccessibilityObject.GetChildCount());

            // A click on the blue swatch takes it, and the grid marks it as the one in use.
            Rectangle blue = grid.CellOf(Array.FindIndex(WindowsColors.All, color => color.ToArgb() == Color.FromArgb(0x00, 0x78, 0xD4).ToArgb()));
            typeof(Control).GetMethod("OnMouseDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(grid,
                [new MouseEventArgs(MouseButtons.Left, 1, blue.Left + blue.Width / 2, blue.Top + blue.Height / 2, 0)]);
            Assert.Equal("#0078D4", window.BorderColorText);
            Assert.Equal("#0078D4", grid.AccessibilityObject.GetSelected()?.Name);
            if (Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") is { } folder)
            {
                Directory.CreateDirectory(folder);
                (grid.FindForm() is { } form ? Descendants(form).OfType<ScrollableControl>().LastOrDefault(scroll => scroll.AutoScroll && scroll.Contains(grid)) : null)?.ScrollControlIntoView(grid);
                Application.DoEvents();
                Rectangle shown = window.RectangleToScreen(window.ClientRectangle);
                using var image = new Bitmap(shown.Width, shown.Height);
                using (Graphics g = Graphics.FromImage(image)) g.CopyFromScreen(shown.Location, Point.Empty, shown.Size);
                image.Save(Path.Combine(folder, "pin-border-colors.png"));
            }

            // The picker starts at the colour in use and gives back what it shows.
            using var picker = new ColorPickerDialog(Color.FromArgb(0x10, 0x89, 0x3E));
            picker.Show();
            Application.DoEvents();
            TextBox hex = Descendants(picker).OfType<TextBox>().Single(box => box.Parent is not UpDownBase);
            Assert.Equal("#10893E", hex.Text);
            hex.Text = "#C81E1E";
            Assert.Equal(Color.FromArgb(0xC8, 0x1E, 0x1E).ToArgb(), picker.Chosen.ToArgb());
            NumberSlider brightness = Descendants(picker).OfType<NumberSlider>().Single();
            Assert.Equal(78, (int)brightness.Number.Value); // C8 is 78% of FF.
            brightness.Number.Value = 39;
            Assert.Equal("#630F0F", hex.Text); // Half as bright, same hue and saturation.
            if (Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") is { } pickerFolder)
            {
                Rectangle shown = picker.Bounds;
                using var image = new Bitmap(shown.Width, shown.Height);
                using (Graphics g = Graphics.FromImage(image)) g.CopyFromScreen(shown.Location, Point.Empty, shown.Size);
                image.Save(Path.Combine(pickerFolder, "pin-border-picker.png"));
            }
            picker.Close();
            window.Close();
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
