using WinScreen.Localization;
using WinScreen.Settings;
using WinScreen.Tray;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace WinScreen.Tests;

public sealed class LocalizationTests : IDisposable
{
    public void Dispose() => UiText.Initialize("en");

    [Theory]
    [InlineData("zh-Hans", "en-US", "zh-Hans", "设置")]
    [InlineData("zh-Hant", "en-US", "zh-Hant", "設定")]
    [InlineData("system", "zh-CN", "zh-Hans", "设置")]
    [InlineData("system", "zh-SG", "zh-Hans", "设置")]
    [InlineData("system", "zh-TW", "zh-Hant", "設定")]
    [InlineData("system", "zh-HK", "zh-Hant", "設定")]
    [InlineData("system", "zh-MO", "zh-Hant", "設定")]
    [InlineData("en", "zh-TW", "en", "Settings")]
    [InlineData("unknown", "zh-TW", "en", "Settings")]
    public void Language_choice_overrides_system_and_falls_back_to_English(string choice, string system,
        string expected, string settings)
    {
        UiText.Initialize(choice, system);
        Assert.Equal(expected, UiText.Language);
        Assert.Equal(settings, UiText.T("settings.title"));
        Assert.Equal("unknown.key", UiText.T("unknown.key"));
    }

    // The length of a view's "Last ..." in its menu and in Settings.
    [Theory]
    [InlineData("en", 30, "30 seconds", "30 s")]
    [InlineData("en", 60, "1 minute", "1 min")]
    [InlineData("en", 150, "2 minutes 30 seconds", "2 min 30 s")]
    [InlineData("en", 600, "10 minutes", "10 min")]
    [InlineData("zh-Hans", 90, "1 分钟 30 秒", "1 分钟 30 秒")]
    [InlineData("zh-Hant", 120, "2 分鐘", "2 分鐘")]
    public void Durations_read_as_minutes_and_seconds(string language, int seconds, string spelled, string brief)
    {
        UiText.Initialize(language);
        Assert.Equal(spelled, TimeText.Of(seconds));
        Assert.Equal(brief, TimeText.Of(seconds, brief: true));
        Assert.Equal(language == "en" ? "Keep the last " + spelled : "保留最近 " + spelled, string.Format(UiText.T("pip.replay.keep"), spelled));
    }

    [Theory]
    [InlineData(30, 30)]
    [InlineData(0, 10)]
    [InlineData(-5, 10)]
    [InlineData(44, 40)]
    [InlineData(46, 50)]
    [InlineData(5000, 600)]
    public void A_replay_length_is_kept_in_ten_second_steps_up_to_ten_minutes(int stored, int used) =>
        Assert.Equal(used, new PipViewPreferences { ReplaySeconds = stored }.Validated().ReplaySeconds);

    [Fact]
    public void A_replay_length_defaults_to_30_seconds() => Assert.Equal(30, new PipViewPreferences().Validated().ReplaySeconds);

    [Theory]
    [InlineData("zh-Hans", "示例: 置顶, 不透明度 50%, 深色")]
    [InlineData("zh-Hant", "示例: 置頂, 不透明度 50%, 深色")]
    public void Saved_setups_translate_without_changing_program_names(string language, string expected)
    {
        UiText.Initialize(language);
        Assert.Equal(expected, new ProgramSetup { Program = "示例", Pinned = true, Alpha = 128, Dark = true }.ToString());
        Assert.DoesNotContain("{0}", string.Format(UiText.T("errors.window.changeRefusedCount"), 3));
        Assert.NotEqual("Another app already uses: {0}", UiText.T("hotkeys.conflict"));
    }

    [Theory]
    [InlineData("zh-Hans", "其他应用已占用：Ctrl+Alt+T", "WinScreen 浮动锚点 - ")]
    [InlineData("zh-Hant", "其他應用程式已占用：Ctrl+Alt+T", "WinScreen 浮動錨點 - ")]
    public void Translated_prefixes_preserve_the_spaces_before_dynamic_content(string language, string conflict,
        string anchorPrefix)
    {
        UiText.Initialize(language);
        // A full-width colon brings its own space.
        Assert.Equal(conflict, string.Format(UiText.T("hotkeys.conflict"), "Ctrl+Alt+T"));
        Assert.Equal(anchorPrefix + "ExampleProgram", UiText.T("anchor.titlePrefix") + "ExampleProgram");
    }

    // The log names a refusal by its key, which it finds from the text shown.
    [Theory]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public void A_refusal_with_a_reason_after_it_is_found_by_its_key(string language)
    {
        UiText.Initialize(language);
        Assert.Equal("errors.glass.sampleFailed", UiText.KeyOf(string.Format(UiText.T("errors.glass.sampleFailed"), "Access is denied.")));
        Assert.Equal("errors.recovery.saveFailed", UiText.KeyOf(string.Format(UiText.T("errors.recovery.saveFailed"), "Disk full.")));
        Assert.Equal("errors.pip.clickUnverified", UiText.KeyOf(UiText.T("errors.pip.clickUnverified")));
    }

    private static readonly string[] Languages = ["en", "zh-Hans", "zh-Hant"];
    private static readonly Regex KeyPattern = new(@"\A[a-z][a-zA-Z0-9]*(?:\.[a-z][a-zA-Z0-9]*)+\z");
    private static readonly Regex Lookup = new("""\bT\s*\(\s*"(?<key>[^"\\]*)"\s*\)""");
    private static readonly Regex XamlLookup = new("""\{local:T\s+Key=(?<key>[A-Za-z0-9_.]+)""");

    private static Stream Resource(string language) => typeof(UiText).Assembly
        .GetManifestResourceStream($"WinScreen.Localization.{language}.json")!;

    [Fact]
    public void Every_source_lookup_is_a_stable_literal_key_present_in_English_and_no_entries_are_unused()
    {
        IReadOnlyDictionary<string, string> english = UiText.GetCatalog("en");
        var referenced = new HashSet<string>(StringComparer.Ordinal);
        Assembly assembly = typeof(LocalizationTests).Assembly;
        string[] sources = assembly.GetManifestResourceNames().Where(name => name.StartsWith("LocalizationSource.", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(sources);
        foreach (string source in sources.Where(name => !name.EndsWith("Localization.cs", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(source)!);
            string code = reader.ReadToEnd();
            // Preserve string literals while removing comments, so examples in comments aren't lookups.
            code = Regex.Replace(code,
                """
                "(?:\\.|[^"\\])*"|//[^\r\n]*|/\*[\s\S]*?\*/
                """,
                match => match.Value.StartsWith('"') ? match.Value : new string(' ', match.Length));
            // The Settings program's XAML looks texts up with {local:T Key=...}.
            foreach (Match markup in XamlLookup.Matches(code))
            {
                Assert.True(english.ContainsKey(markup.Groups["key"].Value), $"{source}: missing English key {markup.Groups["key"].Value}.");
                referenced.Add(markup.Groups["key"].Value);
            }
            Match[] lookups = Lookup.Matches(code).Cast<Match>().ToArray();
            Assert.True(lookups.Length == Regex.Matches(code, @"\bT\s*\(").Count,
                $"{source}: use T(\"stable.key\") at each label's producer; helpers should accept translated text.");
            foreach (Match lookup in lookups)
            {
                string key = lookup.Groups["key"].Value;
                Assert.Matches(KeyPattern, key);
                Assert.True(english.ContainsKey(key), $"{source}: missing English key {key}.");
                referenced.Add(key);
            }
        }
        Assert.Equal(english.Keys.Order(StringComparer.Ordinal), referenced.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public void Embedded_catalogs_have_the_same_keys_valid_JSON_and_nonempty_translations(string language)
    {
        using Stream resource = Resource(language);
        Assert.NotNull(resource);
        var parsed = UiText.ParseCatalog(resource); // Rejects duplicates instead of silently keeping the last value.
        Assert.NotEmpty(parsed);
        Assert.Equal(UiText.GetCatalog("en").Keys.Order(StringComparer.Ordinal), parsed.Keys.Order(StringComparer.Ordinal));
        foreach ((string key, string value) in parsed)
        {
            Assert.Matches(KeyPattern, key);
            Assert.False(string.IsNullOrWhiteSpace(value), $"{language}: {key} is empty.");
            Assert.DoesNotContain("??", value);
            Assert.DoesNotContain("\uFFFD", value);
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public void Catalog_files_keep_their_entries_sorted_by_key(string language)
    {
        using Stream resource = Resource(language);
        using JsonDocument document = JsonDocument.Parse(resource);
        string[] keys = document.RootElement.EnumerateObject().Select(entry => entry.Name).ToArray();
        Assert.Equal(keys.Order(StringComparer.Ordinal), keys);
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"settings.title":"One","settings.title":"Two"}""")]
    [InlineData("""{"settings.title":"One","settings.\u0074itle":"Two"}""")]
    [InlineData("""{"settings.title":""}""")]
    [InlineData("""{"settings.title":" \t "}""")]
    [InlineData("""{"settings.title":null}""")]
    [InlineData("""{"settings.title":42}""")]
    [InlineData("""{"":"Empty key"}""")]
    public void Invalid_catalogs_are_rejected(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        Assert.ThrowsAny<JsonException>(() => UiText.ParseCatalog(stream));
    }

    private static int[] PlaceholderIndices(string text)
    {
        _ = CompositeFormat.Parse(text);
        // Escaped braces are tokens of their own; a translator may reorder arguments but cannot lose or add one.
        return Regex.Matches(text, @"\{\{|\}\}|\{(?<index>\d+)(?:,\s*-?\d+\s*)?(?::[^{}]*)?\}")
            .Cast<Match>().Where(match => match.Groups["index"].Success)
            .Select(match => int.Parse(match.Groups["index"].Value, System.Globalization.CultureInfo.InvariantCulture)).Order().ToArray();
    }

    [Fact]
    public void Translations_preserve_all_format_arguments_including_repeated_placeholders()
    {
        foreach ((string key, string english) in UiText.GetCatalog("en"))
        foreach (string language in Languages)
        {
            string translation = UiText.GetCatalog(language)[key];
            Assert.Equal(PlaceholderIndices(english), PlaceholderIndices(translation));
        }
        Assert.Equal([0, 1, 1], PlaceholderIndices("{{literal}} {1} {0,10:N2} {1}"));
        Assert.Equal([0], PlaceholderIndices("{{{0}}}"));
        Assert.Throws<FormatException>(() => PlaceholderIndices("{0"));
    }

    [Fact]
    public void Missing_translations_fall_back_to_English_without_changing_spacing_or_accelerators()
    {
        IReadOnlyDictionary<string, string> english = UiText.GetCatalog("en");
        var partial = new Dictionary<string, string> { ["settings.title"] = "Custom" };
        Assert.Equal("Custom", UiText.Translate("settings.title", partial, english));
        Assert.Equal("&Add", UiText.Translate("common.add", partial, english));
        Assert.Equal("Last result: {0}", UiText.Translate("tray.result", partial, english));
        Assert.Equal("unknown.key", UiText.Translate("unknown.key", partial, english));
    }

    [Fact]
    public void Switching_languages_reuses_the_embedded_catalogs()
    {
        var catalogs = Languages.Select(UiText.GetCatalog).ToArray();
        for (int pass = 0; pass < 3; pass++)
        for (int i = 0; i < Languages.Length; i++)
        {
            UiText.Initialize(Languages[i]);
            Assert.Same(catalogs[i], UiText.GetCatalog(Languages[i]));
            Assert.Equal(catalogs[i]["settings.title"], UiText.T("settings.title"));
        }
    }

    /// <summary>
    /// No button or menu entry ends in "..." or "…": the words alone say what it does, as in Windows 11's own menus. A
    /// title cut short where it is shown still ends in "…", and that is added where it is cut, not here.
    /// </summary>
    [Theory]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public void No_label_ends_in_an_ellipsis(string language)
    {
        string[] trailing = UiText.GetCatalog(language).Where(entry => entry.Value.TrimEnd().EndsWith("...", StringComparison.Ordinal) ||
            entry.Value.TrimEnd().EndsWith('…')).Select(entry => entry.Key).ToArray();
        Assert.Empty(trailing);
    }

    /// <summary>
    /// Text as shown, one line per key: the key and the start of the SHA-256 of what it says in this language
    /// (English where a translation is missing). One line per key, so two changes to different text never touch
    /// the same line (roadmap P2-6).
    /// </summary>
    internal static SortedDictionary<string, string> ShownText(string language)
    {
        UiText.Initialize(language);
        var shown = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string key in UiText.GetCatalog("en").Keys)
            shown[key] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(UiText.T(key))))[..16];
        return shown;
    }

    private const string ReviewedHeader =
        "# Every key's text in this language as reviewed: the key, then the start of the SHA-256 of its text.\n" +
        "# A change of wording changes its line here, in the same commit (LocalizationTests). Run the tests with\n" +
        "# WINSCREEN_UPDATE_REVIEWED=1 to rewrite this file once the new text has been read.\n";

    internal static string ReviewedFile(IReadOnlyDictionary<string, string> shown) =>
        ReviewedHeader + string.Concat(shown.Select(pair => $"{pair.Key} {pair.Value}\n"));

    internal static Dictionary<string, string> ReadReviewed(string text) =>
        text.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split(' ', 2)).ToDictionary(parts => parts[0], parts => parts.Length > 1 ? parts[1] : "", StringComparer.Ordinal);

    /// <summary>Each key whose text isn't as reviewed, with the line the reviewed file needs, or that it no longer needs.</summary>
    internal static List<string> Unreviewed(IReadOnlyDictionary<string, string> shown, IReadOnlyDictionary<string, string> reviewed)
    {
        var problems = new List<string>();
        foreach ((string key, string digest) in shown)
            if (!reviewed.TryGetValue(key, out string? was)) problems.Add($"new:     {key} {digest}");
            else if (was != digest) problems.Add($"changed: {key} {digest} (was {was})");
        foreach (string key in reviewed.Keys.Where(key => !shown.ContainsKey(key)).Order(StringComparer.Ordinal))
            problems.Add($"gone:    {key}");
        return problems;
    }

    [Theory]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public void Every_translation_matches_the_reviewed_catalog(string language)
    {
        SortedDictionary<string, string> shown = ShownText(language);
        if (Environment.GetEnvironmentVariable("WINSCREEN_UPDATE_REVIEWED") == "1" && WriteReviewed(language, ReviewedFile(shown)))
            return;

        using var reader = new StreamReader(typeof(LocalizationTests).Assembly.GetManifestResourceStream($"ReviewedText.{language}.txt")
                                            ?? throw new InvalidOperationException($"No reviewed text for {language}."));
        List<string> problems = Unreviewed(shown, ReadReviewed(reader.ReadToEnd()));
        Assert.True(problems.Count == 0,
            $"Text not as reviewed in Fixtures\\localization\\{language}.txt. Read the new text, then change these lines" +
            " (or run the tests with WINSCREEN_UPDATE_REVIEWED=1):" + Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void The_reviewed_text_check_names_each_changed_new_and_gone_key()
    {
        var reviewed = new Dictionary<string, string> { ["a"] = "1", ["b"] = "2", ["c"] = "3" };
        var shown = new Dictionary<string, string> { ["a"] = "1", ["b"] = "9", ["d"] = "4" };

        Assert.Equal(["changed: b 9 (was 2)", "new:     d 4", "gone:    c"], Unreviewed(shown, reviewed));
        Assert.Empty(Unreviewed(reviewed, ReadReviewed(ReviewedFile(reviewed).Replace("\n", "\r\n"))));
    }

    /// <summary>Rewrites a reviewed file in the checkout these tests were built from.</summary>
    private static bool WriteReviewed(string language, string text)
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (!File.Exists(Path.Combine(folder.FullName, "WinScreen.slnx"))) continue;
            string path = Path.Combine(folder.FullName, "tests", "WinScreen.Tests", "Fixtures", "localization", language + ".txt");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text, new UTF8Encoding(false));
            return true;
        }
        return false;
    }
}

[Trait("Category", "RealWindows")]
public sealed class LocalizationSurfaceTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public void Settings_window_menus_PiP_Anchors_and_errors_use_the_selected_catalog(string language)
    {
        using var target = new Support.TargetProcess(new Rectangle(240, 180, 400, 300), title: "Localization & test target");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            try
            {
                UiText.Initialize(language);
                var catalog = UiText.GetCatalog(language);
                using var settings = new SettingsWindow(new AppSettings { Language = language },
                    new Tray.StartWithWindows(@"Software\WinScreenTests\Localization", NoTasks.Instance), _ => []);
                Assert.Equal(catalog["settings.window.title"], settings.Text);
                var controls = Descendants(settings).ToArray();
                Assert.Contains(controls, control => control.Text == catalog["settings.transfer.export"]);
                foreach (string key in new[] { "settings.general", "features.title", "settings.programs", "gestures.title", "pip.rendering", "pip.frameRate" })
                    Assert.Contains(controls, control => control.Text == catalog[key]);

                using var menu = new ContextMenuStrip();
                var builder = new Tray.WindowMenuBuilder(() => null, (_, _) => { }, (_, _) => { }, _ => true,
                    (_, _) => true, (_, _) => false, () => { });
                builder.Populate(menu.Items);
                foreach (string key in new[] { "window.restore", "window.borderless", "pip.open", "menu.more", "menu.effects", "window.arrange" })
                    Assert.Contains(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == catalog[key]);
                ToolStripMenuItem more = menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == catalog["menu.more"]);
                foreach (string key in new[] { "window.info", "common.copy", "window.openLocation" })
                    Assert.Contains(more.DropDownItems.OfType<ToolStripMenuItem>(), item => item.Text == catalog[key]);
                ToolStripMenuItem arrange = menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == catalog["window.arrange"]);
                Assert.Equal(catalog["menu.group.place"], arrange.DropDownItems.OfType<Tray.PlacementRow>().Single().Control.AccessibleName);

                var windows = new Windows.WindowController([]);
                using var pip = new Pip.PipWindow(target.Handle, windows);
                Assert.Equal(catalog["pip.titlePrefix"] + "Localization & test target", pip.Text);
                foreach (string key in new[] { "menu.original.keepHidden", "menu.picture.options", "pip.close", "menu.original.goTo" })
                    Assert.Contains(pip.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>(), item => item.Text == catalog[key]);

                using var anchor = new Anchors.AnchorButton(target.Handle);
                Assert.Equal(catalog["anchor.titlePrefix"] + "Localization & test target", anchor.Text);
                foreach (string key in new[] { "window.show", "window.minimize", "anchor.closeWindow", "anchor.remove" })
                    Assert.Contains(anchor.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>(), item => item.Text == catalog[key]);

                Assert.Equal(catalog["window.info.title"], Windows.WindowInfo.Facts(target.Handle)[0].Label);
                var error = Assert.Throws<Windows.WindowOperationException>(() => windows.Crop(target.Handle, Rectangle.Empty));
                Assert.Equal(catalog["errors.crop.empty"], error.Message);
                Assert.Equal(0, windows.RestoreAll());
            }
            finally { UiText.Initialize("en"); }
        });
    }

    private static IEnumerable<Control> Descendants(Control control) => control.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Descendants(child)));
}
