using System.Text.Json;
using WinScreen.Settings;
using Xunit;

namespace WinScreen.Tests;

/// <summary>
/// A settings.json saved by each published version, with made-up choices (tools\settings-fixtures), loads into
/// this version with every choice kept (roadmap P0-2). A new release adds its file with
/// <c>Make-SettingsFixtures.ps1 -Tag v…</c>; old files are never edited.
/// </summary>
public class SettingsFixtureTests
{
    private const string Prefix = "SettingsFixture.";

    internal static string[] VersionNames() =>
        typeof(SettingsFixtureTests).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal)
            .Select(name => name[Prefix.Length..^".json".Length]).ToArray();

    public static TheoryData<string> Versions() => new(VersionNames());

    internal static string Fixture(string version)
    {
        using var reader = new StreamReader(typeof(SettingsFixtureTests).Assembly.GetManifestResourceStream($"{Prefix}{version}.json")!);
        return reader.ReadToEnd();
    }

    /// <summary>Loads a fixture the way WinScreen starts: from a file, in a folder of its own.</summary>
    private static (AppSettings Settings, string Folder) LoadFromDisk(string version)
    {
        string folder = Path.Combine(Path.GetTempPath(), "WinScreenSettingsFixture-" + Path.GetRandomFileName());
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "settings.json"), Fixture(version));
        return (AppSettings.Load(Path.Combine(folder, "settings.json")), folder);
    }

    // Choices added after 1.0, set by tools\settings-fixtures to these values (keep both lists alike). Fixtures made
    // before the generator set them hold the defaults, so each is checked only where its fixture holds this value.
    internal static readonly (string Path, object Value)[] LaterChoices =
    [
        ("Theme", "dark"), ("StopEffectsWithoutClicks", true), ("PinBorder.ColorHex", "#12AB34"), ("PinBorder.Thickness", 5),
        ("PipViews.KeepHiddenOnNewViews", false), ("PipViews.HoverDelayMilliseconds", 900), ("PipViews.ReplaySeconds", 120), ("PipViews.HideFromSharing", true),
        ("PipHover.ChooseForMe", false), ("Effects.BackgroundPercent", 40), ("Effects.TextPercent", 70),
        ("Backgrounds.PauseInFullScreen", false), ("Backgrounds.PauseOnBatterySaver", true),
    ];

    [Fact]
    public void Every_later_choice_the_generator_sets_differs_from_its_default_and_exists()
    {
        var defaults = new AppSettings();
        foreach ((string path, object value) in LaterChoices)
        {
            object? current = Read(defaults, path);
            Assert.True(current is not null, $"{path} isn't a setting.");
            Assert.Equal(value.GetType(), current!.GetType());
            Assert.NotEqual(value, current);
        }
    }

    // The generator can't use this list (it builds against old versions), so it has its own copy: the two must agree.
    [Fact]
    public void The_generator_sets_the_same_later_choices_this_test_checks()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "WinScreen.slnx"))) root = root.Parent;
        if (root is null) { Support.Skipped.Because("No checkout here to read the fixture generator from."); return; }
        string generator = File.ReadAllText(Path.Combine(root.FullName, "tools", "settings-fixtures", "Program.cs"));
        string Literal(object value) => value switch { string text => $"\"{text}\"", bool flag => flag ? "true" : "false", _ => value.ToString()! };
        foreach ((string path, object value) in LaterChoices)
            Assert.Contains($"(\"{path}\", {Literal(value)})", generator);
        Assert.Equal(LaterChoices.Length, System.Text.RegularExpressions.Regex.Matches(generator, @"\(""[A-Za-z.]+"", [^()]+\)").Count);
    }

    private static object? Read(object? owner, string path)
    {
        foreach (string name in path.Split('.'))
            owner = owner?.GetType().GetProperty(name)?.GetValue(owner);
        return owner;
    }

    private static bool Holds(JsonElement root, string path, object value)
    {
        JsonElement at = root;
        foreach (string name in path.Split('.'))
            if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(name, out at)) return false;
        return value switch
        {
            string text => at.ValueKind == JsonValueKind.String && at.GetString() == text,
            bool flag => at.ValueKind == (flag ? JsonValueKind.True : JsonValueKind.False),
            int number => at.ValueKind == JsonValueKind.Number && at.TryGetInt32(out int read) && read == number,
            _ => false,
        };
    }

    [Fact]
    public void There_is_a_fixture_for_every_published_version_since_0_7_1()
    {
        string[] versions = VersionNames();
        foreach (string expected in new[] { "0.7.1-beta", "0.8.0-beta", "0.8.1-beta", "0.8.2-beta", "0.9.0-beta", "0.9.1-beta",
                     "0.10.1-beta", "0.10.2-beta", "0.10.3-beta", "1.0.0", "1.1.0-beta", "1.1.0", "1.1.1", "1.1.2", "1.2.0", "1.3.0", "1.4.0", "1.4.1", "1.5.0", "1.5.1", "1.5.2", "1.5.3", "1.5.4", "1.6.0", "1.7.0", "1.7.1", "1.8.0" })
            Assert.Contains(expected, versions);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void Settings_saved_by_an_earlier_version_keep_every_choice(string version)
    {
        (AppSettings settings, string folder) = LoadFromDisk(version);
        try
        {
            // Read as valid: nothing was set aside as damaged.
            Assert.Equal(["settings.json"], Directory.GetFiles(folder).Select(Path.GetFileName));

            Assert.Equal("Ctrl+Shift+F9", settings.Hotkeys[AppCommand.TogglePin]);
            Assert.Equal("", settings.Hotkeys[AppCommand.OpacityUp]);
            Assert.Equal("Ctrl+Alt+Shift+R", settings.Hotkeys[AppCommand.ToggleRollUp]);
            Assert.Equal("Ctrl+Alt+Down", settings.Hotkeys[AppCommand.OpacityDown]);

            Assert.Equal(["fixture-game"], settings.ExcludedPrograms); // The first versions' sample programs are gone.
            Assert.Equal(["fixture-included"], settings.IncludedPrograms);
            Assert.Equal(["fixture-paint"], settings.ModifierExclusions);
            Assert.Equal(["fixture-menu"], settings.WindowMenuExclusions);
            using (JsonDocument saved = JsonDocument.Parse(Fixture(version)))
                if (saved.RootElement.TryGetProperty(nameof(AppSettings.PipOriginalPrograms), out _))
                    Assert.Equal(["fixture-java"], settings.PipOriginalPrograms);

            Assert.Equal(2, settings.SavedSetups.Count);
            ProgramSetup editor = settings.SavedSetups[0];
            Assert.Equal(("fixture-editor", @"C:\Fixture\editor.exe", true, (byte)200, true, false),
                (editor.Program, editor.ExecutablePath, editor.Pinned, editor.Alpha, editor.Dark, editor.View is not null));
            Assert.Equal(("fixture-chat", true), (settings.SavedSetups[1].Program, settings.SavedSetups[1].Pinned));

            Assert.False(settings.ShowToolbar);
            Assert.True(settings.ModifierDrag);
            Assert.Equal(ModifierKey.Win, settings.ModifierKey);
            Assert.True(settings.WindowMenu);
            Assert.Equal(WindowMenuGesture.CtrlMiddleClick, settings.WindowMenuGesture);
            Assert.Equal(60, settings.DefaultOpacityPercent);
            Assert.Equal("zh-Hans", settings.Language);
            Assert.Equal(AnchorSide.Left, settings.Anchors.Side);
            Assert.True(settings.Anchors.Automatic);

            Assert.Equal(ToolbarPlacement.Right, settings.Toolbar.Placement);
            Assert.Equal(ToolbarTrigger.MinimizeButton, settings.Toolbar.Trigger);
            // Versions before the Window menu button get it once, added at the end.
            bool hadMenuButton = Fixture(version).Contains("\"WindowMenuOffered\"", StringComparison.Ordinal);
            AppCommand[] buttons = [AppCommand.TogglePin, AppCommand.OpenPip, AppCommand.RestoreWindow];
            Assert.Equal(hadMenuButton ? buttons : [.. buttons, AppCommand.ShowWindowMenu], settings.Toolbar.Buttons);

            using JsonDocument file = JsonDocument.Parse(Fixture(version));
            foreach ((string path, object value) in LaterChoices)
                if (Holds(file.RootElement, path, value))
                    Assert.True(Equals(value, Read(settings, path)), $"{version}: {path} was {value} and loaded as {Read(settings, path)}.");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // The owner, 11 and 12 Dec 2026: new defaults. A file keeps what it holds, its version's default or not.
    [Theory]
    [MemberData(nameof(Versions))]
    public void Settings_saved_by_an_earlier_version_keep_what_were_its_defaults(string version)
    {
        (AppSettings settings, string folder) = LoadFromDisk(version);
        Directory.Delete(folder, recursive: true);
        using JsonDocument file = JsonDocument.Parse(Fixture(version));
        JsonElement root = file.RootElement;
        foreach (string path in new[] { "PauseInFullScreen", "ModifierDrag", "WindowMenu", "OpacityWheel", "StopEffectsWithoutClicks",
                     "Notifications", "Pip.FrameRate", "Pip.ShowDiagnostics", "PipViews.RecordSound", "Effects.ShadowWidth",
                     "Backgrounds.PauseInFullScreen", "Backgrounds.PauseOnBatterySaver", "Anchors.Style" })
        {
            object loaded = Read(settings, path)!;
            object value = loaded is Enum ? Convert.ToInt32(loaded) : loaded;
            bool there = Holds(root, path, value) || (value is bool flag ? Holds(root, path, !flag) : Number(root, path) is not null);
            if (there) Assert.True(Holds(root, path, value), $"{version}: {path} loaded as {loaded}, which isn't what its file holds.");
        }

        static int? Number(JsonElement at, string path)
        {
            foreach (string name in path.Split('.'))
                if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(name, out at)) return null;
            return at.ValueKind == JsonValueKind.Number ? at.GetInt32() : null;
        }
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void Settings_from_an_earlier_version_load_the_same_after_they_are_saved_again(string version)
    {
        (AppSettings first, string folder) = LoadFromDisk(version);
        try
        {
            string path = Path.Combine(folder, "settings.json");
            first.Save(path);
            AppSettings again = AppSettings.Load(path);

            Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(again));
            Assert.Equal(first.Toolbar.Buttons, again.Toolbar.Buttons); // the Window menu button isn't offered twice
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
