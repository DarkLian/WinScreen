using Microsoft.Win32;
using WinScreen.Localization;
using WinScreen.Native;
using WinScreen.Settings;
using WinScreen.Tray;
using Xunit;

namespace WinScreen.Tests;

public class SettingsTests
{
    private static string NewPath() => Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "settings.json");

    [Fact]
    public void Missing_file_gives_defaults()
    {
        AppSettings settings = AppSettings.Load(NewPath());
        Assert.Equal("Ctrl+Alt+T", settings.Hotkeys[AppCommand.TogglePin]);
        Assert.True(settings.ShowToolbar);
        Assert.False(settings.AutomaticUpdates);
        Assert.Equal("system", settings.Language);
    }

    // The owner's list, 11 Dec 2026.
    [Fact]
    public void A_fresh_install_starts_with_the_defaults_the_owner_chose()
    {
        AppSettings settings = AppSettings.Load(NewPath());
        Assert.Equal(NotificationMode.Problems, settings.Notifications);
        Assert.False(settings.PauseInFullScreen);
        Assert.Equal(0, settings.Pip.FrameRate); // Match display.
        Assert.True(settings.Pip.ShowDiagnostics);
        Assert.True(settings.PipViews.RecordSound);
        Assert.Equal(2, settings.Effects.ShadowWidth);
        Assert.Equal((2, 2), (new AppGlassLevels().ShadowWidth, new ItemGlass().ShadowWidth));
        Assert.Equal((100, 100), (new BackgroundItem().Volume, settings.Backgrounds.Everywhere.Volume));
        Assert.False(settings.StopEffectsWithoutClicks);
        Assert.True(settings.Backgrounds.PauseInFullScreen);
        Assert.False(settings.Backgrounds.PauseOnBatterySaver);
        Assert.True(settings.OpacityWheel);
        Assert.True(settings.ModifierDrag);
        Assert.True(settings.WindowMenu);
        Assert.Equal(AnchorLook.NoBackground, settings.Anchors.Style);
    }

    // The helper used to hand over its whole settings, putting back anything the ordinary copy changed meanwhile.
    [Fact]
    public void The_helper_hands_over_only_what_it_changed()
    {
        var helperBase = new AppSettings { ShowToolbar = true, Language = "system" };
        string before = System.Text.Json.JsonSerializer.Serialize(helperBase);
        helperBase.SavedSetups.Add(new ProgramSetup { Program = "adminapp", Pinned = true });
        string changes = AppSettings.Changes(before, System.Text.Json.JsonSerializer.Serialize(helperBase));

        var ordinary = new AppSettings { ShowToolbar = false, Language = "zh-Hans" }; // Changed meanwhile.
        AppSettings merged = AppSettings.Parse(AppSettings.WithChanges(System.Text.Json.JsonSerializer.Serialize(ordinary), changes));

        Assert.False(merged.ShowToolbar);
        Assert.Equal("zh-Hans", merged.Language);
        ProgramSetup saved = Assert.Single(merged.SavedSetups);
        Assert.Equal("adminapp", saved.Program);
        Assert.Equal("{}", AppSettings.Changes(before, before));
    }

    [Fact]
    public void Damaged_file_gives_defaults()
    {
        string path = NewPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ not json");
        Assert.Equal("Ctrl+Alt+D", AppSettings.Load(path).Hotkeys[AppCommand.ToggleDark]);
    }

    [Theory]
    [InlineData("{\"Hotkeys\":null,\"ExcludedPrograms\":null,\"IncludedPrograms\":null,\"SavedSetups\":null}")]
    [InlineData("{\"Hotkeys\":{\"TogglePin\":null},\"SavedSetups\":[null,{\"Program\":null}]}")]
    [InlineData("{\"Hotkeys\":{\"ViewMute\":null}}")]
    public void Valid_JSON_with_null_collections_and_entries_cannot_prevent_startup(string json)
    {
        string path = NewPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
        AppSettings loaded = AppSettings.Load(path);
        Assert.Equal("Ctrl+Alt+T", loaded.Hotkeys[AppCommand.TogglePin]);
        Assert.NotNull(loaded.ExcludedPrograms);
        Assert.NotNull(loaded.IncludedPrograms);
        Assert.Empty(loaded.SavedSetups);
        Assert.DoesNotContain(loaded.Hotkeys.Values, value => value is null);
        Assert.NotEmpty(Directory.GetFiles(Path.GetDirectoryName(path)!, "settings.json.invalid-*"));
    }

    [Fact]
    public void Choices_survive_a_restart()
    {
        string path = NewPath();
        var settings = new AppSettings
        {
            OpaqueOnHover = true, ExcludedPrograms = ["exampleprogram"], Notifications = NotificationMode.Off,
            Language = "zh-Hant", Updates = UpdateMode.TellMe
        };
        settings.Hotkeys[AppCommand.TogglePin] = "Ctrl+Shift+F9";
        settings.Save(path);

        AppSettings loaded = AppSettings.Load(path);

        Assert.True(loaded.OpaqueOnHover);
        Assert.False(loaded.ShowNotifications);
        Assert.Equal(UpdateMode.TellMe, loaded.Updates);
        Assert.Equal("zh-Hant", loaded.Language);
        Assert.Equal(["exampleprogram"], loaded.ExcludedPrograms);
        Assert.Equal("Ctrl+Shift+F9", loaded.Hotkeys[AppCommand.TogglePin]);
    }

    [Theory]
    [InlineData(80, 204)]
    [InlineData(50, 128)]
    [InlineData(1, 3)]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(100, 255)]
    [InlineData(120, 255)]
    public void The_default_level_stays_within_the_allowed_range(int percent, byte alpha)
    {
        Assert.Equal(alpha, new AppSettings { DefaultOpacityPercent = percent }.DefaultAlpha);
    }

    [Fact]
    public void A_saved_setup_survives_a_restart_and_is_found_in_any_case()
    {
        string path = NewPath();
        var settings = new AppSettings
        {
            SavedSetups = [new ProgramSetup { Program = "ExampleProgram", Pinned = true, Alpha = 128, Dark = true }]
        };
        settings.Save(path);

        ProgramSetup? loaded = AppSettings.Load(path).SetupFor("exampleprogram");

        Assert.NotNull(loaded);
        Assert.True(loaded.Pinned);
        Assert.True(loaded.Dark);
        Assert.Equal(128, loaded.Alpha);
        Assert.Equal("ExampleProgram: pinned, 50% solid, dark", loaded.ToString());
        Assert.Null(settings.SetupFor("anotherprogram"));
    }

    [Fact]
    public void A_setup_that_changes_nothing_is_not_worth_keeping()
    {
        Assert.False(new ProgramSetup { Program = "exampleprogram" }.ChangesAnything);
        Assert.True(new ProgramSetup { Program = "exampleprogram", Alpha = 200 }.ChangesAnything);
    }

    [Fact]
    public void Commands_added_in_a_later_version_get_their_default_hotkey()
    {
        string path = NewPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"Hotkeys\":{\"TogglePin\":\"Ctrl+Alt+F1\"}}");

        AppSettings loaded = AppSettings.Load(path);

        Assert.Equal("Ctrl+Alt+F1", loaded.Hotkeys[AppCommand.TogglePin]);
        Assert.Equal("Ctrl+Alt+D", loaded.Hotkeys[AppCommand.ToggleDark]);
    }

    [Theory]
    [InlineData("Ctrl+Alt+T", User32.MOD_CONTROL | User32.MOD_ALT, Keys.T)]
    [InlineData("Ctrl+Alt+Up", User32.MOD_CONTROL | User32.MOD_ALT, Keys.Up)]
    [InlineData("Alt+F9", User32.MOD_ALT, Keys.F9)]
    public void Hotkeys_are_read_the_way_people_write_them(string text, uint modifiers, Keys key)
    {
        Assert.True(HotkeyText.TryParse(text, out uint readModifiers, out Keys readKey));
        Assert.Equal(modifiers, readModifiers);
        Assert.Equal(key, readKey);
    }

    [Theory]
    [InlineData(Keys.D1, "Ctrl+Alt+1")]
    [InlineData(Keys.OemQuestion, "Ctrl+Alt+/")]
    [InlineData(Keys.OemSemicolon, "Ctrl+Alt+;")]
    [InlineData(Keys.Oemplus, "Ctrl+Alt+Plus")]
    [InlineData(Keys.OemMinus, "Ctrl+Alt+-")]
    [InlineData(Keys.PageDown, "Ctrl+Alt+PageDown")]
    [InlineData(Keys.Capital, "Ctrl+Alt+CapsLock")]
    [InlineData(Keys.Enter, "Ctrl+Alt+Enter")]
    public void Keys_are_shown_by_the_names_people_use_and_read_back(Keys pressed, string shown)
    {
        Assert.Equal(shown, HotkeyText.Format(Keys.Control | Keys.Alt | pressed));
        Assert.True(HotkeyText.TryParse(shown, out _, out Keys key));
        Assert.Equal(pressed, key);
    }

    [Theory]
    [InlineData("Ctrl+Alt+D1", Keys.D1)]
    [InlineData("Ctrl+Alt+OemQuestion", Keys.OemQuestion)]
    [InlineData("Ctrl+Alt+Next", Keys.PageDown)]
    public void Hotkeys_saved_by_earlier_versions_still_load(string saved, Keys expected)
    {
        Assert.True(HotkeyText.TryParse(saved, out _, out Keys key));
        Assert.Equal(expected, key);
    }

    [Fact]
    public void Win_combinations_and_lone_function_keys_are_accepted()
    {
        Assert.Equal("Ctrl+Win+K", HotkeyText.Format(Keys.Control | Keys.K, win: true));
        Assert.True(HotkeyText.TryParse("Ctrl+Win+K", out uint modifiers, out _));
        Assert.Equal(User32.MOD_CONTROL | 0x8u, modifiers);
        Assert.True(HotkeyText.TryParse("F9", out _, out Keys key));
        Assert.Equal(Keys.F9, key);
        Assert.False(HotkeyText.TryParse("65", out _, out _));
    }

    [Fact]
    public void New_installs_leave_the_common_ide_shortcut_free()
    {
        Assert.Equal("Ctrl+Alt+Shift+S", new AppSettings().Hotkeys[AppCommand.SaveWindowSetup]);
    }

    [Fact]
    public void Saved_setups_show_their_effects_before_a_long_path()
    {
        var setup = new ProgramSetup
            { Program = "Example", ExecutablePath = @"C:\\Long\\Path\\Example.exe", Pinned = true };
        Assert.Equal(@"Example: pinned (C:\\Long\\Path\\Example.exe)", setup.ToString());
    }

    [Fact]
    public void Every_command_has_one_place_and_a_name()
    {
        Assert.Equal(Enum.GetValues<AppCommand>().Except(CommandCatalog.Retired).Count(), CommandCatalog.All.Distinct().Count());
        Assert.Empty(CommandCatalog.All.Intersect(CommandCatalog.Retired));
        Assert.All(CommandCatalog.All,
            command => Assert.NotEqual(command.ToString(), CommandCatalog.Name(command)));
    }

    [Theory]
    [InlineData("T")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+Nonsense")]
    [InlineData("")]
    public void Invalid_hotkeys_are_refused(string text)
    {
        Assert.False(HotkeyText.TryParse(text, out _, out _));
    }

    [Fact]
    public void A_pressed_combination_is_written_back_the_same_way()
    {
        string text = HotkeyText.Format(Keys.Control | Keys.Alt | Keys.K);
        Assert.Equal("Ctrl+Alt+K", text);
        Assert.True(HotkeyText.TryParse(text, out _, out Keys key));
        Assert.Equal(Keys.K, key);
    }
}

public sealed class SettingsWindowTests : IDisposable
{
    private readonly string _key = @"Software\WinScreenTests\" + Path.GetRandomFileName();

    public void Dispose() =>
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\WinScreenTests", throwOnMissingSubKey: false);

    private void OnUiThread(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception e)
            {
                failure = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    private static readonly string[] ShownSettings =
    [
        nameof(AppSettings.ExcludedPrograms), nameof(AppSettings.IncludedPrograms),
        nameof(AppSettings.ShowToolbar), nameof(AppSettings.ShortcutSheet), nameof(AppSettings.MenuTransparency),
        nameof(AppSettings.RunAsAdministrator), nameof(AppSettings.PauseInFullScreen),
        nameof(AppSettings.ModifierDrag), nameof(AppSettings.SnapWhileDragging),
        nameof(AppSettings.WindowMenu), nameof(AppSettings.PausePinWhenMaximized), nameof(AppSettings.OpaqueOnHover),
        nameof(AppSettings.HighlightPinned), nameof(AppSettings.PipAutoMove), nameof(AppSettings.PipMiddleClickScroll),
        nameof(AppSettings.OpacityWheel), nameof(AppSettings.DetectAlreadyDark), nameof(AppSettings.HideCaptureBorder), nameof(AppSettings.StopEffectsWithoutClicks),
        nameof(AppSettings.Toolbar), nameof(AppSettings.Anchors), nameof(AppSettings.StartWithWindows), nameof(AppSettings.Language),
        nameof(AppSettings.Theme), nameof(AppSettings.Updates), nameof(AppSettings.Notifications), nameof(AppSettings.ModifierKey),
        nameof(AppSettings.WindowMenuGesture), nameof(AppSettings.WindowMenuExclusions), nameof(AppSettings.ModifierExclusions),
        nameof(AppSettings.PipOriginalPrograms), nameof(AppSettings.PipHover), nameof(AppSettings.DefaultOpacityPercent),
        nameof(AppSettings.Effects), nameof(AppSettings.PinBorder), nameof(AppSettings.Pip), nameof(AppSettings.PipViews),
    ];

    private static AppSettings EverySettingChanged()
    {
        var settings = new AppSettings
        {
            ExcludedPrograms = ["steam"], IncludedPrograms = ["obs64"],
            ShowToolbar = false, ShortcutSheet = false, MenuTransparency = false,
            RunAsAdministrator = true, PauseInFullScreen = true, ModifierDrag = false,
            SnapWhileDragging = false, WindowMenu = false, PausePinWhenMaximized = true, OpaqueOnHover = true,
            HighlightPinned = true, PipAutoMove = true, PipMiddleClickScroll = false, OpacityWheel = false,
            DetectAlreadyDark = false, HideCaptureBorder = false, StopEffectsWithoutClicks = true,
            Toolbar = new ToolbarPreferences { Placement = ToolbarPlacement.Right, Trigger = ToolbarTrigger.Either,
                HoverDelayMilliseconds = 900, Buttons = [AppCommand.ToggleDark, AppCommand.TogglePin] },
            Anchors = new AnchorPreferences { Automatic = true, OnlyPrograms = ["code"], ExcludedPrograms = ["mspaint"],
                Side = AnchorSide.Left, Style = AnchorLook.Light, MaxAutomatic = 7, Size = 64, RecencyEmphasis = false,
                AvoidContent = true, HoverPreview = false, OffTaskbar = true, EveryDesktop = false },
            StartWithWindows = false, // Shown from the startup entry, which is off here.
            Language = "zh-Hant", Theme = "dark", Updates = UpdateMode.Install, Notifications = NotificationMode.Off,
            ModifierKey = ModifierKey.Win, WindowMenuGesture = WindowMenuGesture.CtrlMiddleClick,
            WindowMenuExclusions = ["calc"], ModifierExclusions = ["mstsc"], PipOriginalPrograms = ["javaw"],
            PipHover = new PipHoverPreferences { ChooseForMe = false, Browsers = true, Firefox = true, Electron = true,
                FileExplorer = true, Programs = ["notepad"] },
            DefaultOpacityPercent = 60,
            Effects = new EffectPreferences { LayeredGlass = false, BackgroundPercent = 40, TextPercent = 70, FadeRangePercent = 50,
                TextColor = Glass.GlassText.Light, ShadowPercent = 30, ShadowWidth = 6, DarkPagePercent = 30, DarkTextPercent = 80, DarkColorsPercent = 20 },
            PinBorder = new PinBorderPreferences { ColorHex = "#2080E0", OpacityPercent = 60, Thickness = 5 },
            PipViews = new PipViewPreferences { HoverPreview = PipHoverPreview.Lens, MinimizeToTaskbar = false,
                KeepMinimizedOriginalsOnTaskbar = false, AlwaysShowTitleBar = true, KeepHiddenOnNewViews = false, InteractiveOnNewViews = true,
                SavePictures = true, CopyPictures = false, PictureFolder = @"C:\Views\Pictures", RecordingFolder = @"C:\Views\Recordings",
                RecordSound = false, RecordingFrameRate = 30 },
        };
        settings.Hotkeys[AppCommand.OpenPip] = "Ctrl+Shift+F9";
        settings.Pip.Backend = PipBackendPreference.Wgc;
        settings.Pip.FrameRate = 30;
        settings.Pip.OpacityPercent = 70;
        settings.Pip.Scaling = PipScaling.Crisp;
        settings.Pip.ShowDiagnostics = false;
        return settings;
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control descendant in Descendants(child))
                yield return descendant;
        }
    }

    [Fact]
    public void Start_with_windows_can_be_turned_off_again()
    {
        var startup = new StartWithWindows(_key, NoTasks.Instance);
        Assert.False(startup.IsOn);
        startup.IsOn = true;
        Assert.True(startup.IsOn);
        startup.IsOn = false;
        Assert.False(startup.IsOn);
    }
}
