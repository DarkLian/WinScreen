using System.Diagnostics;
using WinScreen.Hotkeys;
using WinScreen.Native;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using Xunit;

namespace WinScreen.Tests;

/// <summary>
/// The WinUI Settings program (P2-15), in the published app: WinScreen starts it, it
/// applies what is changed in it through WinScreen, and it goes with WinScreen. A test returns early when the
/// published program has no Settings folder.
/// </summary>
[Trait("Category", "Interactive")]
public sealed class NewSettingsTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "WinScreenTest-" + Path.GetRandomFileName());
    private readonly Dictionary<string, string> _environment = [];
    private readonly Point _cursor = Desktop.CursorPosition();
    private Process? _app;
    private nint _appWindow;

    private static string Program =>
        Environment.GetEnvironmentVariable("WINSCREEN_EXE") ?? Path.Combine(AppContext.BaseDirectory, "WinScreen.exe");

    private static string SettingsProgram => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Program))!, "Settings", "WinScreen.Settings.exe");

    private static string Title => Localization.UiText.Translate("settings.window.title", Localization.UiText.GetCatalog("en"),
        Localization.UiText.GetCatalog("en"));

    private string SettingsFile => Path.Combine(_data, "settings.json");

    // A change settles for 300 ms in Settings, then WinScreen applies and saves it.
    private const int SettleAndSave = 1500;

    private static string English(string key) =>
        Localization.UiText.Translate(key, Localization.UiText.GetCatalog("en"), Localization.UiText.GetCatalog("en")).TrimEnd(':');

    private bool Started(AppSettings? settings = null)
    {
        if (!File.Exists(SettingsProgram))
        {
            Skipped.Because("The published program has no Settings program.");
            return false;
        }
        Assert.True(Desktop.FindWindow(null, HotkeyHost.WindowTitle) == 0, "Close the running WinScreen before these tests.");
        settings ??= new AppSettings();
        settings.WelcomeShown = true;
        settings.Save(SettingsFile);
        _app = Start();
        Assert.True(Desktop.WaitFor(() => (_appWindow = Desktop.FindWindow(null, HotkeyHost.WindowTitle)) != 0, 8000), "WinScreen.exe didn't start.");
        Assert.True(_app.WaitForInputIdle(10000), "WinScreen did not finish initializing its UI.");
        Thread.Sleep(1500);
        return true;
    }

    private Process Start()
    {
        Setup.QuietNotices(_data);
        var start = new ProcessStartInfo(Program) { UseShellExecute = false };
        start.Environment["WINSCREEN_DATA"] = _data;
        foreach ((string name, string value) in _environment) start.Environment[name] = value;
        return Process.Start(start)!;
    }

    // As a second start does (a pinned taskbar button): the running copy opens Settings, as from the tray.
    private (Process Settings, nint Window) OpenSettings()
    {
        using (Process second = Start())
            Assert.True(second.WaitForExit(8000), "The second copy stayed.");
        Process? settings = null;
        nint window = 0;
        Assert.True(Desktop.WaitFor(() =>
        {
            // This test's WinScreen started it: one from an earlier test may still be closing.
            settings ??= Process.GetProcessesByName("WinScreen.Settings")
                .FirstOrDefault(process => SameFile(process, SettingsProgram) && StartedAfter(process, _app!.StartTime));
            return settings is not null && (window = Desktop.FindProcessWindow(settings.Id, text => text == Title)) != 0 &&
                   Desktop.IsWindowVisible(window);
        }, 10000), $"The new Settings didn't open. WinScreen started {_app!.StartTime:HH:mm:ss.fff}; Settings: " + string.Join(", ",
            Process.GetProcessesByName("WinScreen.Settings").Select(process => $"{process.Id} new {StartedAfter(process, _app.StartTime)} " +
                $"window {Desktop.FindProcessWindow(process.Id, _ => true)} \"{Windows.WindowInfo.Title(Desktop.FindProcessWindow(process.Id, _ => true))}\"")));
        return (settings!, window);
    }

    private static bool StartedAfter(Process process, DateTime time)
    {
        try { return process.StartTime > time; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return false; } // Ended meanwhile.
    }

    private static bool SameFile(Process process, string path)
    {
        try { return string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return false; } // Ended meanwhile.
    }

    private static Rectangle Control(nint window, string name) => Found(window, name).Bounds;

    // Where a control is once its window has stopped moving (a window shown again glides in).
    private static Rectangle Settled(nint window, string name)
    {
        Rectangle before = Control(window, name);
        for (int look = 0; look < 20; look++)
        {
            Thread.Sleep(150);
            Rectangle now = Control(window, name);
            if (now == before) return now;
            before = now;
        }
        return before;
    }

    private static BrowserAccessibility.Control Found(nint window, string name)
    {
        BrowserAccessibility.Control? found = null;
        Assert.True(Desktop.WaitFor(() => (found = Named(BrowserAccessibility.Read(window, maxDepth: 40), name)) is not null, 5000),
            $"No control named \"{name}\".");
        return found!;
    }

    // A card, its label and the control in it can share a name: the control, the smallest that isn't plain text.
    private static BrowserAccessibility.Control? Named(IEnumerable<BrowserAccessibility.Control> controls, string name)
    {
        const int text = 50020; // UIA_TextControlTypeId
        List<BrowserAccessibility.Control> named = [.. controls.Where(control => control.Name == name && !control.Bounds.IsEmpty)];
        return (named.Any(control => control.Type != text) ? named.Where(control => control.Type != text) : named)
            .MinBy(control => control.Bounds.Width * control.Bounds.Height);
    }

    // Scrolled into view with the wheel over the page, as a person would.
    private static BrowserAccessibility.Control Shown(nint window, string name)
    {
        Assert.True(User32.GetWindowRect(window, out Rect rect));
        // Within the window and above the taskbar: a window taller than its display has a part a click can't reach.
        Rectangle frame = Rectangle.Intersect(Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom),
            Screen.FromHandle(window).WorkingArea);
        var page = new Point(frame.Right - 30, (frame.Top + frame.Bottom) / 2);
        // A card's switch sits below the middle of its header: with only the header in sight, the switch isn't found
        // and its header text is, which a click doesn't turn (16 Dec 2026, a switch at the foot of the page).
        int room = Dpi.Scale(120, Dpi.Of(window));
        Rectangle? before = null;
        for (int notch = 0; notch < 80; notch++)
        {
            BrowserAccessibility.Control? seen = Named(BrowserAccessibility.Read(window, maxDepth: 40), name);
            bool atEnd = seen is not null && seen.Bounds == before; // The wheel moved nothing: the foot of the page.
            before = seen?.Bounds;
            if (seen is { } found && found.Bounds.Top >= frame.Top && found.Bounds.Bottom <= frame.Bottom - (atEnd ? 0 : room))
            {
                // The page glides on after a turn of the wheel: where it stopped.
                for (int look = 0; look < 10; look++)
                {
                    Thread.Sleep(150);
                    if (Named(BrowserAccessibility.Read(window, maxDepth: 40), name) is not { } again) break;
                    if (again.Bounds == found.Bounds) return again;
                    found = again;
                }
                return found;
            }
            Desktop.Wheel(page, -1, window);
            Thread.Sleep(150);
        }
        SaveLook(window, "new-settings-not-shown");
        return Found(window, name);
    }

    private static void Click(nint window, Rectangle bounds) =>
        Desktop.ClickOn(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2), window);

    [Fact]
    public void It_opens_from_WinScreen_and_a_General_switch_applies_at_once()
    {
        if (!Started()) return;
        (Process settings, nint window) = OpenSettings();
        Assert.False(AppSettings.Load(SettingsFile).PauseInFullScreen);
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        // Found by Settings' own search, which brings the switch into view.
        Rectangle search = Control(window, English("settings.search"));
        Desktop.ClickOn(new Point(search.X + search.Width / 2, search.Y + search.Height / 2), window);
        Desktop.TypeCharacters(window, "pause");
        Thread.Sleep(500);
        Click(window, Control(window, English("settings.fullScreen.pause")));
        // Settled for 300 ms, then applied and saved by WinScreen.
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).PauseInFullScreen, 4000), "The switch wasn't applied.");
        Desktop.PostMessage(window, User32.WM_CLOSE, 0, 0);
        Assert.True(settings.WaitForExit(5000), "Closed, the Settings program stayed.");
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).SettingsWindowPlacement is not null, 3000),
            "Where Settings was wasn't remembered.");
        Assert.False(_app!.HasExited);
    }

    // 1.7.0-beta.1: Settings ended at once whenever a place was remembered (the screens list broke when enumerated).
    [Fact]
    public void It_opens_again_where_it_was_left()
    {
        if (!Started(new AppSettings { SettingsWindowPlacement = new SettingsPlacement(140, 90, 1000, 660, false) })) return;
        (Process settings, nint window) = OpenSettings();
        Thread.Sleep(1500);
        Assert.False(settings.HasExited, "Settings ended right after opening.");
        Rectangle bounds = Desktop.BoundsOf(window);
        Assert.True(Math.Abs(bounds.X - 140) <= 16 && Math.Abs(bounds.Y - 90) <= 16, $"Settings opened at {bounds}, not where it was left.");
        Desktop.PostMessage(window, User32.WM_CLOSE, 0, 0);
        Assert.True(settings.WaitForExit(5000), "Closed, the Settings program stayed.");
    }

    // Windows 11 Settings: every page's cards start where its title does, at the size it opens and maximized, and nothing
    // reaches past the column (1.7.0-beta.2: maximized, each page sat its own distance right of its title).
    [Fact]
    public void Every_page_lines_up_with_its_title()
    {
        if (!Started()) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        string[] pages = [.. new[] { "settings.general", "pip.open", "settings.backgrounds", "anchors.settings.title", "settings.customization",
            "gestures.title", "toolbar.settings.title", "features.title", "settings.programs", "settings.savedSetups" }.Select(English)];
        var wrong = new List<string>();
        foreach (bool maximized in new[] { false, true })
        {
            if (maximized)
            {
                User32.ShowWindow(window, User32.SW_MAXIMIZE);
                Thread.Sleep(1000);
            }
            foreach (string page in pages)
            {
                Click(window, Control(window, page));
                Thread.Sleep(700);
                if (LinedUp(window, page) is { } problem) wrong.Add((maximized ? "maximized, " : "") + problem);
            }
        }
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    // Null, or how the page is off its title's column.
    private static string? LinedUp(nint window, string page)
    {
        const int text = 50020, scrollBar = 50014, thumb = 50027, pane = 50033, list = 50003; // The page's scroller is a pane.
        List<BrowserAccessibility.Control> all = BrowserAccessibility.Read(window, maxDepth: 40);
        Assert.True(User32.GetWindowRect(window, out Rect frame));
        if (!all.Any(control => control.Name == page && control.Type != text)) return $"{page}: not in the page list";
        int pages = all.Where(control => control.Name == page && control.Type != text).Min(control => control.Bounds.Right);
        BrowserAccessibility.Control? title = all.FirstOrDefault(control => control.Name == page && control.Type == text && control.Bounds.Left > pages);
        if (title is null) return $"{page}: no title";
        BrowserAccessibility.Control[] parts = [.. all.Where(control => control.Type is not (scrollBar or thumb or pane) && !control.Bounds.IsEmpty &&
            control.Bounds.Top > title.Bounds.Bottom && control.Bounds.Bottom < frame.Bottom && control.Bounds.Left > pages)];
        if (parts.Length == 0) return $"{page}: nothing under the title";
        int left = parts.Min(part => part.Bounds.Left);
        // A drop-down list's bounds reach 4 px past what is drawn.
        BrowserAccessibility.Control[] past = [.. parts.Where(part => part.Bounds.Left < title.Bounds.Right &&
            part.Bounds.Right > title.Bounds.Right + (part.Type == list ? 4 : 1))];
        if (Math.Abs(left - title.Bounds.Left) > 1) return $"{page}: the page starts at {left}, its title at {title.Bounds.Left}";
        return past.Length > 0 ? $"{page}: past the column ({title.Bounds.Right}): " + string.Join(", ", past.Take(3).Select(part => $"\"{part.Name}\" to {part.Bounds.Right}")) : null;
    }

    // A new language restarts WinScreen, and the Settings it opens again comes in front (1.7.0-beta.2: at times behind
    // the window that was in front before Settings).
    [Fact]
    public void After_a_new_language_Settings_opens_again_in_front()
    {
        if (!Started()) return;
        (Process settings, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Click(window, Control(window, English("settings.language")));
        Click(window, Found(window, "简体中文").Bounds);
        Assert.True(_app!.WaitForExit(15000), "WinScreen didn't restart for the new language.");
        string title = Localization.UiText.Translate("settings.window.title", Localization.UiText.GetCatalog("zh-Hans"), Localization.UiText.GetCatalog("en"));
        Process? again = null;
        nint shown = 0;
        Assert.True(Desktop.WaitFor(() =>
        {
            again ??= Process.GetProcessesByName("WinScreen.Settings").FirstOrDefault(process => process.Id != settings.Id && SameFile(process, SettingsProgram));
            return again is not null && (shown = Desktop.FindProcessWindow(again.Id, text => text == title)) != 0 && Desktop.IsWindowVisible(shown);
        }, 20000), "Settings didn't open again.");
        // The new WinScreen, closed after the test as the first would have been.
        Assert.True(Desktop.WaitFor(() => (_appWindow = Desktop.FindWindow(null, HotkeyHost.WindowTitle)) != 0, 5000), "The new WinScreen has no window.");
        Assert.True(User32.GetWindowThreadProcessId(_appWindow, out uint restarted) != 0 && restarted != 0);
        _app.Dispose();
        _app = Process.GetProcessById((int)restarted);
        Assert.True(Desktop.WaitFor(() => User32.GetForegroundWindow() == shown, 3000),
            $"Settings opened again behind {Windows.WindowInfo.ProgramOf(User32.GetForegroundWindow())}.");
    }

    // A list opens inside Settings' window, under the arrow (1.7.0-beta.2: in a window of its own it came up at a fraction
    // of a pixel, its words blurred, under a resize or busy pointer until the mouse moved).
    [Fact]
    public void A_list_opens_inside_the_window_under_the_arrow()
    {
        if (!Started()) return;
        (Process settings, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Thread.Sleep(800);
        nint[] before = ShownWindows(settings.Id);
        Assert.True(User32.GetWindowRect(window, out Rect frame));
        var page = Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom);
        using Bitmap closed = Screenshot(page);
        Click(window, Control(window, English("settings.theme")));
        Assert.True(Desktop.WaitFor(() => BrowserAccessibility.Read(window, maxDepth: 40)
            .Any(control => control.Name == English("settings.theme.light") && !control.Bounds.IsEmpty), 3000), "The list didn't open.");
        Thread.Sleep(600);
        nint[] open = ShownWindows(settings.Id);
        nint pointer = PointerShape.Now();
        using Bitmap opened = Screenshot(page);
        Rectangle list = BrowserAccessibility.Read(window, maxDepth: 40)
            .Where(control => new[] { "settings.theme.light", "settings.theme.dark", "settings.theme.system" }.Select(English).Contains(control.Name) &&
                !control.Bounds.IsEmpty)
            .Select(control => control.Bounds).Aggregate(Rectangle.Union);
        Desktop.Press(Keys.Escape);
        Assert.True(before.ToHashSet().SetEquals(open), $"The list opened in a window of its own: {open.Length} windows, {before.Length} before.");
        Assert.True(pointer == PointerShape.Arrow, $"The pointer over the open list isn't the arrow ({pointer}).");
        // No shadow (owner, 12 Dec 2026): over Mica the monitor showed it as a light frame around the list, which no capture
        // shows. Under the list the page is as it was before it opened; a shadow darkens it.
        var below = Rectangle.Intersect(Rectangle.FromLTRB(list.Left, list.Bottom + 10, list.Right, list.Bottom + 26), page);
        int darker = 0;
        for (int y = below.Top; y < below.Bottom; y++)
            for (int x = below.Left; x < below.Right; x++)
            {
                Color was = closed.GetPixel(x - page.Left, y - page.Top), now = opened.GetPixel(x - page.Left, y - page.Top);
                if (was.R + was.G + was.B - (now.R + now.G + now.B) > 9) darker++;
            }
        Assert.True(darker <= below.Width * below.Height / 20, $"The open list casts a shadow: {darker} of {below.Width * below.Height} pixels under it are darker.");
    }

    private static Bitmap Screenshot(Rectangle area)
    {
        var picture = new Bitmap(area.Width, area.Height);
        using Graphics graphics = Graphics.FromImage(picture);
        graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
        return picture;
    }

    private static nint[] ShownWindows(int process)
    {
        var found = new List<nint>();
        TopWindows.Each(window =>
        {
            if (User32.GetWindowThreadProcessId(window, out uint owner) != 0 && owner == process && User32.IsWindowVisible(window)) found.Add(window);
            return true;
        });
        return [.. found];
    }

    // Ported from SettingsLayoutTests.Removing_an_app_keeps_the_page_where_it_was and ViewPictureTests: removing an app
    // leaves the keyboard on the remove button that takes its place; with Copy only there is no folder to change.
    [Fact]
    public void Removing_an_app_leaves_the_keyboard_on_the_next_and_Copy_only_has_no_folder_to_change()
    {
        if (!Started(new AppSettings
            {
                PipOriginalPrograms = [.. Enumerable.Range(1, 8).Select(index => "app" + index)],
                PipViews = new() { SavePictures = false, CopyPictures = true },
            })) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Click(window, Control(window, English("pip.open")));
        // Show original is a list like the other app lists (owner, 12 Dec 2026): Delete takes the chosen app away, and
        // the next one is chosen in its place.
        Rectangle third = Shown(window, "app3").Bounds;
        SaveLook(window, "new-settings-show-original");
        Click(window, third);
        Thread.Sleep(400);
        Desktop.Press(Keys.Delete);
        Assert.True(Desktop.WaitFor(() => !AppSettings.Load(SettingsFile).PipOriginalPrograms.Contains("app3"), 3000), "app3 wasn't removed.");
        Desktop.Press(Keys.Delete);
        Assert.True(Desktop.WaitFor(() => !AppSettings.Load(SettingsFile).PipOriginalPrograms.Contains("app4"), 3000),
            "app4 wasn't chosen in app3's place: " + string.Join(", ", AppSettings.Load(SettingsFile).PipOriginalPrograms));
        Assert.Equal(["app1", "app2", "app5", "app6", "app7", "app8"], AppSettings.Load(SettingsFile).PipOriginalPrograms);
        // Remove keeps the keyboard, on the next app chosen.
        Click(window, Shown(window, "app5").Bounds);
        Click(window, Found(window, English("settings.pip.apps.original") + ": " + English("common.remove").Replace("&", "")).Bounds);
        Assert.True(Desktop.WaitFor(() => !AppSettings.Load(SettingsFile).PipOriginalPrograms.Contains("app5"), 3000), "Remove didn't remove app5.");
        Desktop.Press(Keys.Space);
        Assert.True(Desktop.WaitFor(() => !AppSettings.Load(SettingsFile).PipOriginalPrograms.Contains("app6"), 3000),
            "Remove lost the keyboard: " + string.Join(", ", AppSettings.Load(SettingsFile).PipOriginalPrograms));
        List<BrowserAccessibility.Control> changes = [.. BrowserAccessibility.Read(window, maxDepth: 40)
            .Where(control => control.Name == English("settings.pip.pictures.change"))];
        Assert.Equal(2, changes.Count);
        Assert.Single(changes, control => !control.Enabled); // Pictures' folder; recordings still have theirs.
    }

    // Owner, 12 Dec 2026: a suggestion clicked was added, but its list stayed open over the page, and no click elsewhere
    // closed it. On Effects, where it was seen, and on a list of apps. Explorer always runs.
    [Fact]
    public void A_suggestion_clicked_is_added_and_its_list_closes()
    {
        if (!Started(new AppSettings())) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        // The list opens above the box when the box is low in the window. A list of apps shows the one added as an item
        // of the same name: listed is how many such items stay once it is added.
        void AddByItsSuggestion(string box, Func<AppSettings, bool> added, int listed, string page)
        {
            Click(window, Shown(window, box).Bounds);
            Thread.Sleep(400);
            Desktop.TypeCharacters(window, "explore");
            List<BrowserAccessibility.Control> Items() => [.. BrowserAccessibility.Read(window, maxDepth: 40)
                .Where(control => control.Type == 50007 && control.Name == "explorer" && !control.Bounds.IsEmpty)];
            Assert.True(Desktop.WaitFor(() => Items().Count > 0, 5000), $"explorer wasn't suggested on {page}.");
            Click(window, Items()[0].Bounds);
            Assert.True(Desktop.WaitFor(() => added(AppSettings.Load(SettingsFile)), 3000), $"explorer wasn't added on {page}.");
            Thread.Sleep(500);
            SaveLook(window, "new-settings-suggestion-added-" + page);
            Assert.True(Items().Count == listed, $"The suggestions stayed open on {page} after explorer was added: " +
                string.Join(", ", Items().Select(item => item.Bounds)));
            Assert.DoesNotContain(BrowserAccessibility.Read(window, maxDepth: 40), control => control.Value == "explorer");
        }
        Click(window, Control(window, English("settings.backgrounds")));
        AddByItsSuggestion(English("programs.nameHint"),
            settings => settings.Backgrounds.Apps.Any(app => app.Program == "explorer"), 0, "effects");
        Click(window, Control(window, English("pip.open")));
        AddByItsSuggestion(English("settings.pip.apps.original") + ": " + English("programs.nameHint"),
            settings => settings.PipOriginalPrograms.Contains("explorer"), 1, "pip");
    }

    // Owner, 12 Dec 2026: Keep a view's last sat left of every other slider, as its time took more room than a number.
    // Its time fits a number's room now, at its longest too. Turn on interactive mode for new views saves.
    [Fact]
    public void Keep_a_views_last_lines_up_with_the_other_sliders_and_interactive_for_new_views_saves()
    {
        if (!Started(new AppSettings())) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Click(window, Control(window, English("pip.open")));
        Rectangle opacity = Shown(window, English("pip.opacityPercent")).Bounds;
        // Above the slider, and the page is only scrolled down.
        Click(window, Shown(window, English("settings.pip.interactiveNew")).Bounds);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).PipViews.InteractiveOnNewViews, 3000),
            "Turn on interactive mode for new views wasn't saved.");
        Rectangle replay = Shown(window, English("settings.pip.replay")).Bounds; // The page moves down, never across.
        // A slider's bounds reach 2 px further at its far end.
        Assert.True(Math.Abs(replay.Left - opacity.Left) <= 1 && Math.Abs(replay.Right - opacity.Right) <= 2,
            $"Keep a view's last {replay} isn't in line with View opacity {opacity}.");
        Click(window, replay);
        Thread.Sleep(300);
        Desktop.Press(Keys.End);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).PipViews.ReplaySeconds == 600, 3000), "End didn't choose 10 minutes.");
        Rectangle longest = Found(window, English("settings.pip.replay")).Bounds;
        SaveLook(window, "new-settings-replay-longest");
        Assert.True(Math.Abs(longest.Left - replay.Left) <= 1 && Math.Abs(longest.Right - replay.Right) <= 2,
            $"At 10 minutes Keep a view's last moved from {replay} to {longest}.");
    }

    // As the old window: the side list's pages have coloured pictures, and a name box's suggestions show each running
    // app's own. Explorer always runs, and its folder is yellow.
    [Fact]
    public void The_side_list_and_a_name_boxs_suggestions_show_pictures()
    {
        if (!Started(new AppSettings())) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        double scale = User32.GetDpiForWindow(window) / 96.0;
        Rectangle Picture(Rectangle row) => new(row.Left, row.Top, Math.Min(row.Width, (int)(48 * scale)), row.Height);
        Rectangle apps = Control(window, English("settings.programs"));
        Assert.True(Desktop.WaitFor(() => Coloured(Picture(apps)) > 20, 5000), "The side list's Apps page has no picture in colour.");

        Click(window, apps);
        Click(window, Shown(window, English("programs.exclusions") + ": " + English("programs.nameHint")).Bounds);
        Thread.Sleep(400);
        Desktop.TypeCharacters(window, "explore");
        BrowserAccessibility.Control suggestion = null!;
        Assert.True(Desktop.WaitFor(() => (suggestion = BrowserAccessibility.Read(window, maxDepth: 40)
            .FirstOrDefault(control => control.Type == 50007 && control.Name == "explorer" && !control.Bounds.IsEmpty)!) is not null, 5000),
            "explorer wasn't suggested.");
        Assert.True(Desktop.WaitFor(() => Coloured(Picture(suggestion.Bounds)) > 20, 5000), "explorer's suggestion has no picture.");
        SaveLook(window, "new-settings-suggestion");
        Desktop.Press(Keys.Escape);
    }

    // Ctrl+Alt held while a shortcut box records is part of the keys being set: no shortcut sheet. Held with no box
    // recording, the sheet shows as anywhere else.
    [Fact]
    public void Holding_Ctrl_Alt_while_a_box_records_shows_no_shortcut_sheet()
    {
        if (!Started(new AppSettings { ShortcutSheet = true })) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Click(window, Control(window, English("features.title")));
        string log = Path.Combine(_data, Diagnostics.DiagnosticLog.FileName);
        int Sheets()
        {
            try
            {
                using var reading = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return new StreamReader(reading).ReadToEnd().Split("shortcutSheet.shown").Length - 1;
            }
            catch (IOException) { return 0; }
        }
        void HoldCtrlAlt()
        {
            Desktop.Key(Keys.ControlKey, true);
            Desktop.Key(Keys.Menu, true);
            Thread.Sleep(Tray.ShortcutSheetTrigger.HoldMilliseconds + 700);
            Desktop.Key(Keys.Menu, false);
            Desktop.Key(Keys.ControlKey, false);
        }

        Click(window, ShortcutBox(window, CommandCatalog.Name(AppCommand.TogglePin).Replace("&", "")).Bounds);
        Thread.Sleep(400);
        int before = Sheets();
        HoldCtrlAlt();
        Thread.Sleep(2500); // The log is written a moment later.
        Assert.Equal(before, Sheets());

        Click(window, Control(window, English("features.title"))); // The box stops recording.
        Thread.Sleep(400);
        HoldCtrlAlt();
        Assert.True(Desktop.WaitFor(() => Sheets() > before, 3000), "With no box recording, Ctrl+Alt showed no sheet.");
        Desktop.Press(Keys.Escape);
    }

    // Choosing in the Actions page's Show list closes the list and shows just those actions; No shortcut leaves out
    // every action that has one. Maximized, as it was seen to stay open.
    [Fact]
    public void The_actions_filter_closes_once_chosen()
    {
        if (!Started(new AppSettings())) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        User32.ShowWindow(window, User32.SW_MAXIMIZE);
        Thread.Sleep(800);
        Click(window, Control(window, English("features.title")));
        bool Listed(string name) => BrowserAccessibility.Read(window, maxDepth: 40).Any(control => control.Type == 50007 && control.Name == name && !control.Bounds.IsEmpty);
        string pin = CommandCatalog.Name(AppCommand.TogglePin).Replace("&", "");
        foreach (string choice in new[] { English("actions.filter.changed"), English("actions.filter.noShortcut") })
        {
            Click(window, Settled(window, English("actions.filter")));
            Assert.True(Desktop.WaitFor(() => Listed(choice), 3000), choice + " wasn't listed.");
            Click(window, BrowserAccessibility.Read(window, maxDepth: 40).First(control => control.Type == 50007 && control.Name == choice && !control.Bounds.IsEmpty).Bounds);
            Assert.True(Desktop.WaitFor(() => !Listed(English("actions.filter.all")), 3000), "The list stayed open after " + choice + ".");
        }
        // Opened and left: a click beside it closes it.
        Rectangle filter = Settled(window, English("actions.filter"));
        foreach (Point beside in new[] { new Point(filter.Left - 300, filter.Top - 40), new Point(filter.Left + filter.Width / 2, filter.Bottom + 300) })
        {
            Click(window, filter);
            Assert.True(Desktop.WaitFor(() => Listed(English("actions.filter.all")), 3000), "The list didn't open.");
            Thread.Sleep(300);
            Desktop.ClickOn(beside, window);
            Assert.True(Desktop.WaitFor(() => !Listed(English("actions.filter.all")), 3000), $"A click at {beside} left the list open.");
        }
        SaveLook(window, "new-settings-actions-no-shortcut");
        Assert.False(BrowserAccessibility.Read(window, maxDepth: 40).Any(control => control.Type == 50004 && control.Name == pin && !control.Bounds.IsEmpty), "Pin on top, which has a shortcut, was shown.");
    }

    // Every button on the Toolbar page shows its picture between its box and its name, also when .NET cleans up memory
    // while they're on their way: the pictures that came after it stayed blank until 1.7.1.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_toolbar_button_shows_its_picture(bool cleansUpOften)
    {
        if (cleansUpOften) _environment["DOTNET_GCgen0size"] = _environment["DOTNET_GCgen0MaxBudget"] = "10000"; // Hexadecimal: every 64 KB.
        if (!Started(new AppSettings())) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        double scale = User32.GetDpiForWindow(window) / 96.0;
        Click(window, Control(window, English("toolbar.settings.title")));
        List<string> blank = [];
        foreach (AppCommand command in CommandCatalog.ToolbarButtons)
        {
            string name = CommandCatalog.ButtonName(command).Replace("&", "");
            Rectangle row = Shown(window, name).Bounds;
            if (row.Height < 20 * scale) // Cut off at the page's edge.
            {
                Assert.True(User32.GetWindowRect(window, out Rect frame));
                Desktop.Wheel(new Point(frame.Right - 30, (frame.Top + frame.Bottom) / 2), -1, window);
                Thread.Sleep(600);
                row = Shown(window, name).Bounds;
            }
            var picture = new Rectangle(row.Left + (int)(30 * scale), row.Top, (int)(24 * scale), row.Height);
            if (!Desktop.WaitFor(() => Drawn(picture) > 10, 3000)) blank.Add($"{command} at {picture} ({Drawn(picture)})");
        }
        SaveLook(window, "new-settings-toolbar-pictures" + (cleansUpOften ? "-cleaned" : ""));
        Assert.True(blank.Count == 0, "No picture: " + string.Join(", ", blank));
    }

    // How many pixels on screen in the area stand out from its background.
    private static int Drawn(Rectangle area)
    {
        using var picture = new Bitmap(area.Width, area.Height);
        using (Graphics graphics = Graphics.FromImage(picture))
            graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
        Color back = picture.GetPixel(picture.Width - 1, 0);
        int found = 0;
        for (int y = 0; y < picture.Height; y++)
            for (int x = 0; x < picture.Width; x++)
            {
                Color pixel = picture.GetPixel(x, y);
                if (Math.Abs(pixel.R - back.R) + Math.Abs(pixel.G - back.G) + Math.Abs(pixel.B - back.B) > 90) found++;
            }
        return found;
    }

    // How many pixels on screen in the area are clearly coloured, not grey.
    private static int Coloured(Rectangle area)
    {
        using var picture = new Bitmap(area.Width, area.Height);
        using (Graphics graphics = Graphics.FromImage(picture))
            graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
        int found = 0;
        for (int y = 0; y < picture.Height; y++)
            for (int x = 0; x < picture.Width; x++)
            {
                Color pixel = picture.GetPixel(x, y);
                if (Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) - Math.Min(pixel.R, Math.Min(pixel.G, pixel.B)) > 60) found++;
            }
        return found;
    }

    // Ported from SettingsLayoutTests.The_effects_page_has_a_card_each_for_background_glass_and_dark_mode and
    // Every_apps_card_holds_the_main_glass_levels_and_an_apps_card_its_own: the Background, Glass and Dark mode cards edit
    // the app chosen in the list, and what is the same for every app stays in view. A fade range between two of its
    // slider's steps is left as it is.
    [Fact]
    public void The_effects_page_edits_the_app_chosen_in_its_list()
    {
        var settings = new AppSettings();
        settings.Effects = settings.Effects with
        {
            FadeRangePercent = 137, Apps = [new AppGlassLevels { Program = "chrome", OwnGlass = false, OwnDark = true, DarkPagePercent = 25 }],
        };
        // A real picture first, kept at its own size (Center), so the preview and the list's small picture have one to show.
        Directory.CreateDirectory(_data);
        string sky = Path.Combine(_data, "sky.png");
        using (var picture = new Bitmap(320, 180))
        {
            using (Graphics g = Graphics.FromImage(picture))
            {
                g.Clear(Color.SteelBlue);
                g.FillEllipse(Brushes.Gold, 230, 20, 60, 60);
            }
            picture.Save(sky);
        }
        settings.Backgrounds = settings.Backgrounds with
        {
            Everywhere = new BackgroundChoice().WithItems([new BackgroundItem { File = sky, Fit = Glass.BackdropFit.Center },
                new BackgroundItem { File = @"C:\a\sea.mp4", Volume = 30 }, new BackgroundItem { File = @"C:\a\waves.mp4" }]),
        };
        if (!Started(settings)) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Click(window, Control(window, English("settings.backgrounds")));
        Thread.Sleep(1000);
        SaveLook(window, "new-settings-effects");
        Shown(window, English("settings.backgrounds.file"));
        Thread.Sleep(500);
        SaveLook(window, "new-settings-effects-preview");
        // The files are listed under their name, and their five buttons are one row under the list.
        Rectangle down = Shown(window, English("settings.backgrounds.moveDown")).Bounds;
        Rectangle link = Control(window, English("settings.backgrounds.addLink")), up = Control(window, English("settings.backgrounds.moveUp"));
        Assert.True(Math.Abs(up.Top - link.Top) <= 1 && Math.Abs(down.Top - link.Top) <= 1, $"Move up {up} and Move down {down} aren't on Add a link's row {link}.");
        Assert.True(Control(window, English("settings.backgrounds.items")).Bottom <= link.Top, "The files aren't listed above their buttons.");
        Thread.Sleep(300);
        SaveLook(window, "new-settings-effects-list");
        string[] notShown = [English("settings.backgrounds.drop"), string.Format(English("settings.backgrounds.missingPreview"), "sky.png")];
        Assert.DoesNotContain(BrowserAccessibility.Read(window, maxDepth: 40), control => notShown.Contains(control.Name));
        // The button is named after its card, as every card's control is; the card itself has the button's words.
        Click(window, Shown(window, English("settings.backgrounds.applyAll")).Bounds);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).Backgrounds.Everywhere.More is
            [{ Fit: Glass.BackdropFit.Center, Volume: 100 }, { Fit: Glass.BackdropFit.Center }], 3000), "Apply to all didn't give the set the picture's look.");
        Shown(window, string.Format(English("settings.effects.darkFor"), English("settings.backgrounds.everyApp")));

        Desktop.Wheel(PageMiddle(window), 60, window); // Back up to the list.
        Thread.Sleep(300);
        Click(window, Shown(window, "chrome, " + English("settings.apps.everyBackground")).Bounds);
        // Top to bottom, as the wheel only goes down: Glass's cards, then Dark mode's, then For every app.
        Shown(window, string.Format(English("settings.effects.glassFor"), "chrome"));
        Assert.False(Shown(window, English("settings.effects.background")).Enabled, "Every app's Glass levels could be changed for chrome.");
        Click(window, Found(window, English("settings.apps.ownGlass")).Bounds);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).Effects.OwnOf("chrome") is { OwnGlass: true, OwnDark: true, DarkPagePercent: 25 }, 3000),
            "chrome didn't get its own Glass levels.");
        Assert.True(Desktop.WaitFor(() => Found(window, English("settings.effects.background")).Enabled, 3000), "chrome's own Glass levels can't be changed.");
        Shown(window, string.Format(English("settings.effects.darkFor"), "chrome"));
        SaveLook(window, "new-settings-effects-app");
        Assert.True(Shown(window, English("settings.dark.page")).Enabled, "chrome's own Dark mode levels can't be changed.");
        Assert.True(Shown(window, English("settings.dark.detect")).Enabled); // The same for every app, so there for each.
        Assert.Equal(137, AppSettings.Load(SettingsFile).Effects.FadeRangePercent);

        // At its smallest, for a person to check that the rows still fit.
        const uint noMove = 0x2, noZOrder = 0x4;
        double scale = User32.GetDpiForWindow(window) / 96.0;
        User32.SetWindowPos(window, 0, 0, 0, (int)(500 * scale), (int)(400 * scale), noMove | noZOrder);
        Desktop.Wheel(PageMiddle(window), 60, window);
        Thread.Sleep(800);
        SaveLook(window, "new-settings-effects-narrow");
    }

    // Anchors: a switch applies; a program list adds the name typed, without ".exe", with Enter, and Delete takes the chosen
    // one away. Ported from SettingsTests.A_name_typed_but_not_added_waits_for_Add: a name left in its box isn't saved.
    [Fact]
    public void Anchors_apply_and_a_program_list_adds_and_removes()
    {
        if (!Started()) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Click(window, Control(window, English("anchors.settings.title")));
        Click(window, Shown(window, English("anchors.auto.enable")).Bounds);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).Anchors.Automatic, 3000), "Automatic Anchors weren't turned on.");

        // A box takes the keyboard a moment after the click: typed sooner, the first letter is lost.
        Click(window, Shown(window, English("anchors.auto.only") + ": " + English("programs.nameHint")).Bounds);
        Thread.Sleep(400);
        Desktop.TypeCharacters(window, "Typed");
        string never = English("anchors.auto.excluded");
        Click(window, Shown(window, never + ": " + English("programs.nameHint")).Bounds);
        Thread.Sleep(400);
        Desktop.TypeCharacters(window, "notepad.exe"); // No running program is named so: no suggestions to choose from.
        Thread.Sleep(300);
        SaveLook(window, "new-settings-anchors-typed");
        Desktop.Press(Keys.Enter);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).Anchors.ExcludedPrograms is ["notepad"], 3000),
            "notepad.exe wasn't added as notepad. Saved: only [" + string.Join(", ", AppSettings.Load(SettingsFile).Anchors.OnlyPrograms) +
            "], never [" + string.Join(", ", AppSettings.Load(SettingsFile).Anchors.ExcludedPrograms) + "]; focused: " +
            string.Join(", ", BrowserAccessibility.Read(window, maxDepth: 40).Where(control => control.Focused).Select(control => $"{control.Type} \"{control.Name}\"")));
        Assert.Empty(AppSettings.Load(SettingsFile).Anchors.OnlyPrograms); // Typed, never added.

        BrowserAccessibility.Control chosen = Shown(window, "notepad");
        Click(window, chosen.Bounds);
        Thread.Sleep(400);
        SaveLook(window, "new-settings-anchors-chosen");
        Desktop.Press(Keys.Delete);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).Anchors.ExcludedPrograms.Count == 0, 3000),
            $"Delete didn't remove notepad. Clicked {chosen.Type} at {chosen.Bounds}; focused: " +
            string.Join(", ", BrowserAccessibility.Read(window, maxDepth: 40).Where(control => control.Focused).Select(control => $"{control.Type} \"{control.Name}\"")) +
            "; remove enabled: " + Found(window, never + ": " + English("common.remove").Replace("&", "")).Enabled);
    }

    // Ported from SettingsLayoutTests.The_pin_border_color_opens_to_Windows_colors_and_a_picker and
    // SettingsTests' half-typed colour: the colour row opens to Windows' colours, a swatch is taken, and a colour still being
    // typed leaves the one in effect alone.
    [Fact]
    public void The_pin_border_color_opens_to_Windows_colors_and_a_half_typed_one_waits()
    {
        if (!Started()) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Click(window, Control(window, English("settings.customization")));
        string colorRow = English("settings.pin.color");
        // The card under the colour row brings the row into view; a click on the row beside its box opens it.
        Shown(window, English("settings.pin.thickness"));
        Assert.True(User32.GetWindowRect(window, out Rect frame));
        Rectangle box = Found(window, colorRow).Bounds;
        SaveLook(window, "new-settings-appearance-before-open");
        Assert.True(box.Top >= frame.Top && box.Bottom <= frame.Bottom, $"The colour box is at {box}, outside the window {frame.Left},{frame.Top},{frame.Right},{frame.Bottom}.");
        Desktop.ClickOn(new Point(frame.Left + (box.Left - frame.Left) / 2, box.Top + box.Height / 2), window);
        Thread.Sleep(500);
        Click(window, Shown(window, "#0078D4").Bounds);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).PinBorder.ColorHex == "#0078D4", 3000), "The blue swatch wasn't taken.");
        Assert.Equal(WindowsColors.All.Length, BrowserAccessibility.Read(window, maxDepth: 40).Count(control => control.Name.Length == 7 && control.Name[0] == '#' && control.Type != 50020));

        // Back to the box through Settings' search, which gives it the keyboard.
        Click(window, Control(window, English("settings.search")));
        Thread.Sleep(400);
        Desktop.TypeCharacters(window, "RRGGBB");
        Thread.Sleep(500);
        Desktop.Press(Keys.Enter);
        Thread.Sleep(800);
        Desktop.Press(Keys.A, Keys.ControlKey);
        Thread.Sleep(400);
        Desktop.TypeCharacters(window, "#12");
        SaveLook(window, "new-settings-appearance-typed");
        Thread.Sleep(SettleAndSave);
        Assert.Equal("#12", Found(window, colorRow).Value);
        Assert.Equal("#0078D4", AppSettings.Load(SettingsFile).PinBorder.ColorHex); // Half typed: not yet.
        Desktop.TypeCharacters(window, "3456");
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).PinBorder.ColorHex == "#123456", 3000), $"The typed colour wasn't taken: the box has \"{Found(window, colorRow).Value}\", saved {AppSettings.Load(SettingsFile).PinBorder.ColorHex}.");
        SaveLook(window, "new-settings-appearance-colors");
    }

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // An action's shortcut box: the card around it has the same name.
    private static BrowserAccessibility.Control ShortcutBox(nint window, string action)
    {
        const int edit = 50004; // UIA_EditControlTypeId
        Shown(window, action);
        BrowserAccessibility.Control? box = null;
        Assert.True(Desktop.WaitFor(() => (box = BrowserAccessibility.Read(window, maxDepth: 40)
            .FirstOrDefault(control => control.Type == edit && control.Name == action && !control.Bounds.IsEmpty)) is not null, 5000),
            $"No shortcut box for {action}.");
        return box!;
    }

    // Ported from ActionsPageTests and SettingsTests' shortcut capture: keys pressed in a box are its shortcut, Esc puts
    // back the one it had, Delete takes it away. One of WinScreen's own combinations is handed over by WinScreen (Windows
    // gives it to WinScreen, not the box); given to a second action, WinScreen refuses it, the box goes back, and the
    // card says why. Press keys finds an action by its keys; keys no action has are said to be free.
    [Fact]
    public void A_shortcut_is_pressed_into_its_box_and_one_WinScreen_refuses_goes_back()
    {
        if (!Started()) return;
        Localization.UiText.Initialize("en");
        string pin = CommandCatalog.Name(AppCommand.TogglePin).Replace("&", "");
        string through = CommandCatalog.Name(AppCommand.ToggleClickThrough).Replace("&", "");
        string pinWas = new AppSettings().Hotkeys[AppCommand.TogglePin];
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Click(window, Control(window, English("features.title")));

        Click(window, ShortcutBox(window, pin).Bounds);
        Thread.Sleep(400);
        Desktop.Press(Keys.F11, Keys.ControlKey, Keys.Menu, Keys.ShiftKey);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).Hotkeys[AppCommand.TogglePin] == "Ctrl+Alt+Shift+F11", 3000),
            $"The keys pressed weren't saved: the box has \"{ShortcutBox(window, pin).Value}\".");
        Desktop.Press(Keys.Escape);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).Hotkeys[AppCommand.TogglePin] == pinWas, 3000), "Esc didn't put the shortcut back.");
        Desktop.Press(Keys.Delete);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).Hotkeys.GetValueOrDefault(AppCommand.TogglePin) == "", 3000), "Delete didn't take the shortcut away.");

        // Ctrl+Alt+C is Click-through's: WinScreen hands it over, then refuses it for a second action. The switch changed
        // in the same moment goes in the same apply: it goes again on its own, and the refusal stays shown.
        Rectangle sheet = Control(window, English("actions.sheet"));
        var onSheet = new Point(sheet.X + sheet.Width / 2, sheet.Y + sheet.Height / 2);
        Desktop.RequireWindowAt(onSheet, window);
        Desktop.Press(Keys.C, Keys.ControlKey, Keys.Menu);
        Thread.Sleep(100);
        Desktop.ClickRightAfterKeys(onSheet, window);
        string refused = string.Format(English("errors.hotkeys.duplicate"), pin, through, "Ctrl+Alt+C");
        Found(window, refused);
        Assert.True(Desktop.WaitFor(() => !AppSettings.Load(SettingsFile).ShortcutSheet, 3000), "The switch changed with the refused shortcut wasn't saved.");
        SaveLook(window, "new-settings-actions-refused");
        Assert.True(Desktop.WaitFor(() => ShortcutBox(window, pin).Value == "", 3000), $"The refused shortcut stayed: \"{ShortcutBox(window, pin).Value}\".");
        Thread.Sleep(SettleAndSave);
        Found(window, refused); // Still said once the rest went again.
        string log = Path.Combine(_data, "winscreen-settings.log");
        Assert.True(Desktop.WaitFor(() => File.Exists(log) && ReadShared(log).Contains("settings.refused", StringComparison.Ordinal), 3000), "No refusal was logged.");
        Assert.Contains("again=yes", ReadShared(log).Split('\n').Last(line => line.Contains("settings.refused", StringComparison.Ordinal)));
        Assert.Equal("", AppSettings.Load(SettingsFile).Hotkeys.GetValueOrDefault(AppCommand.TogglePin));
        Assert.Equal("Ctrl+Alt+C", AppSettings.Load(SettingsFile).Hotkeys[AppCommand.ToggleClickThrough]);

        Desktop.Wheel(PageMiddle(window), 80, window); // Back to the top.
        Thread.Sleep(500);
        Click(window, Control(window, English("actions.pressKeys")));
        Thread.Sleep(400);
        SaveLook(window, "new-settings-actions-listening");
        Desktop.Press(Keys.C, Keys.ControlKey, Keys.Menu);
        Assert.True(Desktop.WaitFor(() => Found(window, English("actions.search")).Value == "Ctrl+Alt+C", 3000),
            $"Press keys didn't take Ctrl+Alt+C: \"{Found(window, English("actions.search")).Value}\".");
        Thread.Sleep(300);
        Assert.True(Desktop.WaitFor(() => !BrowserAccessibility.Read(window, maxDepth: 40).Any(control => control.Type == 50004 && control.Name == pin && !control.Bounds.IsEmpty), 3000),
            "Searching by Click-through's keys still shows Pin.");
        ShortcutBox(window, through);
        SaveLook(window, "new-settings-actions-by-keys");

        Click(window, Control(window, English("actions.search")));
        Thread.Sleep(400);
        Desktop.Press(Keys.A, Keys.ControlKey);
        Thread.Sleep(400);
        Desktop.TypeCharacters(window, "Ctrl+Alt+Shift+F12");
        Found(window, string.Format(English("actions.keys.free"), "Ctrl+Alt+Shift+F12"));

        Desktop.Press(Keys.A, Keys.ControlKey);
        Thread.Sleep(400);
        Desktop.Press(Keys.Back);
        Thread.Sleep(400);
        Click(window, Shown(window, English("features.moveResize") + ": " + English("actions.goToSetting")).Bounds);
        Found(window, English("gestures.moveResize.enable"));
    }

    // Ported from SettingsTests' gesture, toolbar, app list and saved setup rows: each page's change applies, and of two
    // setups that read the same, Remove takes the one chosen.
    [Fact]
    public void Gestures_the_toolbar_apps_and_saved_setups_apply()
    {
        Localization.UiText.Initialize("en");
        var settings = new AppSettings();
        settings.SavedSetups.Add(new ProgramSetup { Program = "notepad", Pinned = true });
        settings.SavedSetups.Add(new ProgramSetup { Program = "notepad", Pinned = true, WindowClass = "Notepad" });
        Assert.Equal(settings.SavedSetups[0].ToString(), settings.SavedSetups[1].ToString());
        if (!Started(settings)) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);

        Click(window, Control(window, English("gestures.title")));
        Click(window, Shown(window, English("gestures.moveResize.enable")).Bounds);
        Assert.True(Desktop.WaitFor(() => !AppSettings.Load(SettingsFile).ModifierDrag, 3000), "Move and resize wasn't turned off.");
        Click(window, Shown(window, English("window.menu") + ": " + English("programs.nameHint")).Bounds);
        Thread.Sleep(400);
        Desktop.TypeCharacters(window, "calc.exe");
        Thread.Sleep(300);
        Desktop.Press(Keys.Enter);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).WindowMenuExclusions is ["calc"], 3000), "calc wasn't left out of the window menu.");
        Assert.Equal(new AppSettings().ModifierExclusions, AppSettings.Load(SettingsFile).ModifierExclusions);
        SaveLook(window, "new-settings-gestures");

        Click(window, Control(window, English("toolbar.settings.title")));
        string pinButton = CommandCatalog.ButtonName(AppCommand.TogglePin).Replace("&", "");
        Click(window, Shown(window, pinButton).Bounds);
        Assert.True(Desktop.WaitFor(() => !AppSettings.Load(SettingsFile).Toolbar.Buttons.Contains(AppCommand.TogglePin), 3000), "Pin stayed on the toolbar.");
        Assert.Contains(AppCommand.ToggleClickThrough, AppSettings.Load(SettingsFile).Toolbar.Buttons);
        SaveLook(window, "new-settings-toolbar");

        Click(window, Control(window, English("settings.programs")));
        Click(window, Shown(window, English("programs.exclusions") + ": " + English("programs.nameHint")).Bounds);
        Thread.Sleep(400);
        Desktop.TypeCharacters(window, "notepad.exe");
        Thread.Sleep(300);
        Desktop.Press(Keys.Enter);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).ExcludedPrograms is ["notepad"], 3000), "notepad wasn't added to the apps left alone.");
        Assert.Empty(AppSettings.Load(SettingsFile).IncludedPrograms);

        Click(window, Control(window, English("settings.savedSetups")));
        string text = settings.SavedSetups[0].ToString();
        BrowserAccessibility.Control second = null!;
        Assert.True(Desktop.WaitFor(() => BrowserAccessibility.Read(window, maxDepth: 40)
            .Where(control => control.Name == text && control.Type != 50020 && !control.Bounds.IsEmpty).OrderBy(control => control.Bounds.Top).ToArray() is [_, var last] &&
            (second = last) is not null, 5000), $"The two setups \"{text}\" aren't listed.");
        Click(window, second.Bounds);
        Thread.Sleep(400);
        SaveLook(window, "new-settings-setups");
        Click(window, Found(window, English("settings.savedSetups") + ": " + English("common.remove").Replace("&", "")).Bounds);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).SavedSetups.Count == 1, 3000), "The chosen setup wasn't removed.");
        Assert.Null(AppSettings.Load(SettingsFile).SavedSetups[0].WindowClass); // The second went, not the first.
    }

    // Stage 5's dialogs, opened with a click (UIA's Invoke would leave Settings unanswering while one is open). Add a link
    // says when a link isn't one and stays; View colors starts at the colour in use and Done takes the one picked; a saved
    // setup's Change counts the open windows it fits (WinScreen counts them: here Settings' own window) and saves what is
    // changed in its place. Ported from ThemedDialogTests' RuleDialog and SettingsLayoutTests' picker.
    [Fact]
    public void Add_a_link_View_colors_and_Change_open_as_dialogs()
    {
        Localization.UiText.Initialize("en");
        var settings = new AppSettings();
        settings.Backgrounds = settings.Backgrounds with { Everywhere = new BackgroundChoice().WithItems([new BackgroundItem { File = @"C:\a\sea.mp4" }]) };
        settings.PinBorder = settings.PinBorder with { ColorHex = "#10893E" };
        settings.SavedSetups.Add(new ProgramSetup { Program = "notepad", Pinned = true });
        settings.SavedSetups.Add(new ProgramSetup { Program = "WinScreen.Settings", TitleContains = Title });
        if (!Started(settings)) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);

        Click(window, Control(window, English("settings.backgrounds")));
        Click(window, Shown(window, English("settings.backgrounds.addLink")).Bounds);
        Click(window, Found(window, English("settings.backgrounds.link.label")).Bounds);
        Thread.Sleep(400);
        Desktop.TypeCharacters(window, "sky.jpg");
        Desktop.Press(Keys.Enter);
        Found(window, English("settings.backgrounds.link.invalid"));
        SaveLook(window, "new-settings-link-invalid");
        Desktop.Press(Keys.A, Keys.ControlKey);
        Thread.Sleep(400);
        Desktop.TypeCharacters(window, "https://example.com/sky.jpg");
        Desktop.Press(Keys.Enter);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).Backgrounds.Everywhere.Items.Any(item => item.File == "https://example.com/sky.jpg"), 3000),
            "The link wasn't added.");

        Click(window, Control(window, English("settings.customization")));
        Shown(window, English("settings.pin.thickness"));
        Assert.True(User32.GetWindowRect(window, out Rect frame));
        Rectangle box = Found(window, English("settings.pin.color")).Bounds;
        Desktop.ClickOn(new Point(frame.Left + (box.Left - frame.Left) / 2, box.Top + box.Height / 2), window); // Opens the row.
        Thread.Sleep(500);
        Click(window, Shown(window, English("settings.pin.colors.view")).Bounds);
        const int edit = 50004; // UIA_EditControlTypeId
        BrowserAccessibility.Control? hex = null;
        Assert.True(Desktop.WaitFor(() => (hex = BrowserAccessibility.Read(window, maxDepth: 40).FirstOrDefault(control =>
            control.Type == edit && control.Value.Contains("10893E", StringComparison.OrdinalIgnoreCase) && control.Name != English("settings.pin.color"))) is not null, 5000),
            "The picker didn't start at the colour in use.");
        // Over the spectrum, WinUI's picker would name the colour in hover text; WinScreen has none (no hover tooltips).
        Rectangle picker = Found(window, English("settings.pin.colors.pick")).Bounds;
        Desktop.MoveMouse(new Point(picker.Left + picker.Width / 4, picker.Top + picker.Height / 4));
        Thread.Sleep(1500);
        SaveLook(window, "new-settings-picker");
        Click(window, hex!.Bounds);
        Thread.Sleep(400);
        Desktop.Press(Keys.A, Keys.ControlKey);
        Thread.Sleep(400);
        Desktop.TypeCharacters(window, "C81E1E");
        Desktop.Press(Keys.Tab); // Taken when the box is left.
        Thread.Sleep(400);
        Click(window, Found(window, English("settings.pin.colors.done")).Bounds);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).PinBorder.ColorHex == "#C81E1E", 3000),
            $"The colour picked wasn't taken: saved {AppSettings.Load(SettingsFile).PinBorder.ColorHex}.");

        Click(window, Control(window, English("settings.savedSetups")));
        Click(window, Shown(window, settings.SavedSetups[1].ToString()).Bounds);
        Thread.Sleep(400);
        Click(window, Found(window, English("settings.savedSetups") + ": " + English("common.change")).Bounds);
        Found(window, string.Format(English("rule.matchesNow"), 1));
        Thread.Sleep(500); // The dialog fades in.
        SaveLook(window, "new-settings-rule");
        Click(window, Found(window, English("rule.titleContains")).Bounds);
        Thread.Sleep(400);
        Desktop.Press(Keys.A, Keys.ControlKey);
        Thread.Sleep(400);
        Desktop.TypeCharacters(window, "no such window");
        Found(window, string.Format(English("rule.matchesNow"), 0));
        Click(window, Found(window, CommandCatalog.Name(AppCommand.TogglePin)).Bounds);
        Click(window, Found(window, English("common.apply")).Bounds);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).SavedSetups is
            [{ Program: "notepad", Pinned: true, TitleContains: null }, { Program: "WinScreen.Settings", Pinned: true, TitleContains: "no such window" }], 3000),
            "The change wasn't saved in its place.");
    }

    // Info windows are the Settings program's (Stage 5). Ported from MenuStayOpenTests.Facts_open_in_front_without_blocking:
    // two open at once, both in front of everything, either closes alone. Settings closed with one open only hides, a
    // dialog open in it going as Cancel (or the next would wait for it), and a second start shows it again; the program
    // ends with its last window.
    [Fact]
    public void Whats_new_opens_in_the_Settings_program_and_outlives_Settings()
    {
        var start = new AppSettings();
        start.Backgrounds = start.Backgrounds with { Everywhere = new BackgroundChoice().WithItems([new BackgroundItem { File = @"C:\a\sea.mp4" }]) };
        if (!Started(start)) return;
        (Process settings, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.GainForegroundRights(); // The info window took the foreground last.
        Desktop.Activate(window);
        string heading = string.Format(English("whatsNew.title"), "").Trim();
        nint[] Infos() => [.. Desktop.ProcessWindows(settings.Id).Where(found => Windows.WindowInfo.Title(found).StartsWith(heading, StringComparison.Ordinal))];
        Rectangle whatsNew = Shown(window, English("whatsNew.open")).Bounds;
        Click(window, whatsNew);
        Assert.True(Desktop.WaitFor(() => Infos().Length == 1, 5000), "What's new didn't open in the Settings program.");
        nint first = Infos()[0];
        const uint noSize = 0x1, noZOrder = 0x4;
        User32.SetWindowPos(first, 0, 0, 0, 0, 0, noSize | noZOrder); // Off the button.
        Desktop.GainForegroundRights(); // The info window took the foreground last.
        Desktop.Activate(window);
        Click(window, whatsNew);
        Assert.True(Desktop.WaitFor(() => Infos().Length == 2, 5000), "A second What's new didn't open beside the first.");
        nint second = Infos().Single(found => found != first);
        Thread.Sleep(1000); // Drawn once it has faded in.
        SaveLook(second, "new-settings-whats-new");
        Assert.All(Infos(), info => Assert.True((Desktop.ExStyle(info) & User32.WS_EX_TOPMOST) != 0, "An info window isn't in front of views."));
        Rectangle corner = Screen.PrimaryScreen!.WorkingArea;
        foreach (nint info in Infos()) User32.SetWindowPos(info, 0, corner.Right - 80, corner.Bottom - 60, 0, 0, noSize | noZOrder); // Out of the way.

        string linkBox = English("settings.backgrounds.link.label");
        Desktop.GainForegroundRights(); // The info window took the foreground last.
        Desktop.Activate(window);
        Click(window, Control(window, English("settings.backgrounds")));
        Click(window, Shown(window, English("settings.backgrounds.addLink")).Bounds);
        Found(window, linkBox);
        Desktop.PostMessage(window, User32.WM_CLOSE, 0, 0);
        Assert.True(Desktop.WaitFor(() => !Desktop.IsWindowVisible(window), 3000), "Settings didn't close.");
        Thread.Sleep(500);
        Assert.False(settings.HasExited, "The program ended with What's new still open.");
        Assert.Equal(2, Infos().Length);
        Desktop.PostMessage(first, User32.WM_CLOSE, 0, 0);
        Assert.True(Desktop.WaitFor(() => Infos() is [var left] && left == second, 3000), "Closing one info window took the other.");

        (Process again, nint shown) = OpenSettings();
        Assert.Equal(settings.Id, again.Id);
        Assert.Equal(window, shown); // The same window, shown again.
        Thread.Sleep(500);
        Assert.DoesNotContain(BrowserAccessibility.Read(window, maxDepth: 40), control => control.Name == linkBox); // Gone as Cancel.
        Desktop.GainForegroundRights(); // The info window took the foreground last.
        Desktop.Activate(window);
        Click(window, Settled(window, English("settings.backgrounds"))); // Shown again, it glides in: where it stopped.
        Click(window, Shown(window, English("settings.backgrounds.addLink")).Bounds);
        Found(window, linkBox); // Not kept waiting behind the first.
        Desktop.Press(Keys.Escape);
        Assert.True(Desktop.WaitFor(() => !BrowserAccessibility.Read(window, maxDepth: 40).Any(control => control.Name == linkBox), 3000), "Esc didn't close Add a link.");
        Desktop.PostMessage(second, User32.WM_CLOSE, 0, 0);
        Thread.Sleep(500);
        Assert.False(settings.HasExited, "The program ended with Settings open.");
        Desktop.PostMessage(window, User32.WM_CLOSE, 0, 0);
        Assert.True(settings.WaitForExit(5000), "The program stayed after its last window closed.");
        Assert.False(_app!.HasExited);
    }

    // Ported from the Areas to keep card's rules (UI_ELEMENTS): an app's areas go with Remove, and the list says when
    // none are left.
    [Fact]
    public void An_apps_areas_to_keep_go_with_Remove()
    {
        var settings = new AppSettings();
        settings.KeptAreas = settings.KeptAreas.With("notepad", [new KeptArea { Top = 30, Bottom = 200 }]);
        if (!Started(settings)) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Click(window, Control(window, English("settings.backgrounds")));
        Click(window, Shown(window, "notepad (1)").Bounds);
        Click(window, Shown(window, English("settings.keptAreas.title") + ": " + English("common.remove").Replace("&", "")).Bounds);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).KeptAreas.Apps.Count == 0, 3000), "notepad's areas weren't removed.");
        Found(window, English("settings.keptAreas.empty"));
    }

    // 18 Dec 2026, owner: blur settings with a live preview. A full red tint shows in the preview's covered part, and
    // the strength slider moved with the keyboard is saved.
    [Fact]
    public void The_cover_blur_preview_shows_its_tint_and_the_strength_is_saved()
    {
        var settings = new AppSettings();
        settings.Effects = settings.Effects with { CoverTintHex = "#FF0000", CoverTintPercent = 100 };
        if (!Started(settings)) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Click(window, Control(window, English("settings.backgrounds")));
        Rectangle strength = Shown(window, English("settings.coverBlur.strength")).Bounds;
        Rectangle preview = Found(window, English("settings.coverBlur.preview")).Bounds;
        Color Covered() => Desktop.ColorOnScreen(new Rectangle(preview.X + preview.Width / 2, preview.Y + preview.Height / 2, 1, 1));
        Assert.True(Desktop.WaitFor(() => Covered() is { R: > 230, G: < 25, B: < 25 }, 3000), $"{Covered()} in the preview's covered part");
        SaveLook(window, "new-settings-cover-blur-tinted");
        Rectangle amount = Shown(window, English("settings.coverBlur.tintAmount")).Bounds;
        Click(window, amount);
        Thread.Sleep(300); // The slider takes the keyboard a moment after the click.
        Desktop.Press(Keys.Home);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).Effects.CoverTintPercent == 0, 3000), $"The tint amount wasn't saved: {AppSettings.Load(SettingsFile).Effects.CoverTintPercent}, slider at {amount}.");
        // Untinted, the blur of a white page with dark text is light grey, never the red.
        preview = Found(window, English("settings.coverBlur.preview")).Bounds;
        Assert.True(Desktop.WaitFor(() => Covered() is { R: > 150, G: > 150, B: > 150 }, 3000), $"{Covered()} in the preview untinted");
        SaveLook(window, "new-settings-cover-blur");
        strength = Shown(window, English("settings.coverBlur.strength")).Bounds;
        Click(window, strength);
        Thread.Sleep(300); // The slider takes the keyboard a moment after the click.
        Desktop.Press(Keys.Home);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).Effects.CoverStrengthPercent == 0, 3000), "The strength wasn't saved.");
        Thread.Sleep(500);
        SaveLook(window, "new-settings-cover-blur-light");
    }

    private static Point PageMiddle(nint window)
    {
        Assert.True(User32.GetWindowRect(window, out Rect frame));
        return new Point(frame.Right - 30, (frame.Top + frame.Bottom) / 2);
    }

    // The wheel scrolls the page and never changes a setting, even over a slider or a closed list (UI_ELEMENTS
    // "Settings window").
    [Fact]
    public void The_wheel_over_a_slider_or_a_list_changes_nothing()
    {
        if (!Started()) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Click(window, Control(window, English("pip.open")));
        foreach (string name in new[] { "pip.opacityPercent", "pip.rendering", "settings.pip.replay" })
        {
            Rectangle over = Shown(window, English(name)).Bounds;
            // One way only, down: each value here can go down from where it starts, and back up would hide it.
            Desktop.Wheel(new Point(over.X + over.Width / 2, over.Y + over.Height / 2), -2, window);
            Thread.Sleep(300);
        }
        Click(window, Control(window, English("settings.backgrounds")));
        Rectangle glassPage = Shown(window, English("settings.effects.background")).Bounds;
        Desktop.Wheel(new Point(glassPage.X + glassPage.Width / 2, glassPage.Y + glassPage.Height / 2), -2, window);
        Thread.Sleep(SettleAndSave);
        AppSettings saved = AppSettings.Load(SettingsFile);
        Assert.Equal(15, saved.Effects.BackgroundPercent);
        Assert.Equal(100, saved.Pip.OpacityPercent);
        Assert.Equal(PipBackendPreference.Auto, saved.Pip.Backend);
        Assert.Equal(30, saved.PipViews.ReplaySeconds);
    }

    // Search finds a setting on another page, after an earlier search was taken back: that page opens with it in view,
    // and the keyboard stays in the box.
    [Fact]
    public void Search_opens_the_page_with_what_it_found_in_view()
    {
        if (!Started()) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Click(window, Control(window, English("settings.search")));
        // A first search, taken back with Backspace as a person corrects one, then the one that counts.
        Desktop.TypeCharacters(window, "pause");
        Thread.Sleep(300);
        for (int i = 0; i < 5; i++) Desktop.Press(Keys.Back);
        Thread.Sleep(300);
        Desktop.TypeCharacters(window, "Middle-click scrolling in");
        Thread.Sleep(800);
        SaveLook(window, "new-settings-search-other-page");
        Assert.True(User32.GetWindowRect(window, out Rect frame));
        BrowserAccessibility.Control found = Found(window, English("settings.pip.middleScroll"));
        Assert.True(found.Bounds.Top >= frame.Top && found.Bounds.Bottom <= frame.Bottom, $"Found at {found.Bounds}, outside the window {frame.Left},{frame.Top},{frame.Right},{frame.Bottom}.");
        Assert.Contains(BrowserAccessibility.Read(window, maxDepth: 40), control => control.Focused && control.Name == English("settings.search"));
    }

    [Fact]
    public void Settings_goes_with_WinScreen()
    {
        if (!Started()) return;
        (Process settings, _) = OpenSettings();
        Desktop.PostMessage(_appWindow, User32.WM_CLOSE, 0, 0);
        Assert.True(_app!.WaitForExit(6000), "WinScreen didn't exit.");
        Assert.True(settings.WaitForExit(3000), "Settings stayed after WinScreen exited.");
    }

    // Restored or maximized, Settings is a window like any other app's: what is always on top covers it, so does what
    // comes to the front, and asked for again it comes to the front itself, without staying on top.
    [Fact]
    public void Settings_is_an_ordinary_window()
    {
        if (!Started()) return;
        (_, nint window) = OpenSettings();
        // Its first showing can come out maximized, and Settings puts that back (SettingsWindow.Show).
        Assert.True(Desktop.WaitFor(() => !User32.IsZoomed(window), 3000), "Settings opened maximized.");
        Rectangle settings = Desktop.BoundsOf(window);
        using var other = new TargetProcess(new Rectangle(settings.Left + 60, settings.Top + 120, 400, 300));
        var spot = new Point(settings.Left + 260, settings.Top + 270);
        bool OnTop() => (Desktop.ExStyle(window) & User32.WS_EX_TOPMOST) != 0;
        const uint stay = 0x1 | 0x2 | 0x10; // No size, no move, no activation.
        foreach (bool maximized in new[] { false, true })
        {
            User32.SetWindowPos(other.Handle, User32.HWND_TOPMOST, 0, 0, 0, 0, stay);
            OpenSettings();
            if (maximized) User32.ShowWindow(window, 3);
            Thread.Sleep(SettleAndSave); // Settings says which windows it has four times a second, and WinScreen lifts those.
            Assert.False(OnTop(), "Settings is always on top.");
            Desktop.RequireWindowAt(spot, other.Handle);

            User32.SetWindowPos(other.Handle, User32.HWND_NOTOPMOST, 0, 0, 0, 0, stay);
            Desktop.GainForegroundRights();
            Desktop.Activate(other.Handle);
            Thread.Sleep(SettleAndSave);
            Desktop.RequireWindowAt(spot, other.Handle);

            OpenSettings();
            Assert.True(Desktop.WaitFor(() => User32.GetForegroundWindow() == window, 3000), "Asked for again, Settings didn't come to the front.");
            Desktop.RequireWindowAt(spot, window);
            Assert.False(OnTop(), "Brought forward, Settings stayed on top.");
        }
    }

    // With a view open, a new language asks before it restarts WinScreen: Settings, under the view until then, comes over
    // it with the question, and goes back to an ordinary window once it is answered.
    [Fact]
    public void A_question_in_Settings_comes_up_over_a_view()
    {
        if (!Started(PickerSettings())) return;
        (_, nint picker) = OpenPicker("for a question");
        Desktop.GainForegroundRights();
        Desktop.Activate(picker);
        Desktop.Press(Keys.Tab, Keys.ShiftKey); // Search -> source type.
        Desktop.Press(Keys.Home);
        Desktop.Press(Keys.Down); // Displays.
        Desktop.Press(Keys.Tab); // Search.
        Desktop.Press(Keys.Down); // The first display in the list.
        Thread.Sleep(300);
        Desktop.Press(Keys.Enter);
        nint view = WaitForView();

        (_, nint window) = OpenSettings();
        bool OnTop() => (Desktop.ExStyle(window) & User32.WS_EX_TOPMOST) != 0;
        Rectangle settings = Desktop.BoundsOf(window);
        const uint noSize = 0x1, noZOrder = 0x4, noActivate = 0x10;
        User32.SetWindowPos(view, 0, settings.Left + 40, settings.Bottom - 260, 0, 0, noSize | noZOrder | noActivate); // Over its side list.
        Thread.Sleep(SettleAndSave);
        Assert.True(!OnTop() && Desktop.IsAbove(view, window), "The view isn't over Settings.");
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Click(window, Control(window, English("settings.language")));
        Click(window, Found(window, "简体中文").Bounds);
        Rectangle cancel = Found(window, English("common.cancel")).Bounds;
        Assert.True(OnTop() && Desktop.IsAbove(window, view), "The question is under the view.");
        Thread.Sleep(500); // Once it has faded in.
        Click(window, cancel);
        Assert.True(Desktop.WaitFor(() => !OnTop(), 3000), "Answered, Settings stayed on top.");
        Assert.True(Desktop.IsAbove(view, window), "Answered, Settings stayed over the view.");
        Assert.False(_app!.HasExited, "Cancel ended WinScreen.");
    }

    // General ends with What's new, Help and Send feedback.
    [Fact]
    public void General_ends_with_help_and_feedback()
    {
        if (!Started()) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Rectangle feedback = Shown(window, English("settings.feedback")).Bounds;
        Thread.Sleep(500);
        SaveLook(window, "new-settings-general-end");
        Rectangle help = Control(window, English("settings.help")), news = Control(window, English("whatsNew.open"));
        Assert.True(news.Bottom <= help.Top && help.Bottom <= feedback.Top, $"What's new {news}, Help {help}, Send feedback {feedback}.");
    }

    [Fact]
    public void Started_again_it_brings_the_open_Settings_forward()
    {
        if (!Started()) return;
        (Process settings, nint window) = OpenSettings();
        User32.ShowWindow(window, 6); // SW_MINIMIZE
        (Process again, nint same) = OpenSettings();
        Assert.Equal(settings.Id, again.Id);
        Assert.Equal(window, same);
        Assert.True(Desktop.WaitFor(() => !User32.IsIconic(window), 3000), "Started again, WinScreen left Settings minimized.");
    }

    /// <summary>
    /// What it looks like in each theme with and without transparency, saved as pictures for a person to look at (Mica
    /// is only on Windows 11, so only a run there shows it). Copied from the screen: PrintWindow draws Mica black.
    /// </summary>
    [Theory]
    [InlineData("light", true)]
    [InlineData("dark", true)]
    [InlineData("light", false)]
    [InlineData("dark", false)]
    public void Its_look_is_saved_for_a_person_to_check(string theme, bool transparency)
    {
        if (Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") is null)
        {
            Skipped.Because("Only saves pictures, with WINSCREEN_LAYOUT_EVIDENCE set.");
            return;
        }
        if (!Started(new AppSettings { Theme = theme, MenuTransparency = transparency })) return;
        (_, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Thread.Sleep(1500);
        SaveLook(window, $"new-settings-{theme}-{(transparency ? "transparent" : "solid")}");
    }

    // A picture of the window as on screen, when pictures are asked for (WINSCREEN_LAYOUT_EVIDENCE).
    private static void SaveLook(nint window, string name)
    {
        if (Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") is not { } folder) return;
        Assert.True(User32.GetWindowRect(window, out Rect rect));
        var area = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        Directory.CreateDirectory(folder);
        using var picture = new Bitmap(area.Width, area.Height);
        using (Graphics graphics = Graphics.FromImage(picture))
            graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
        picture.Save(Path.Combine(folder, name + ".png"));
    }

    /// <summary>
    /// Moved to a display at another scale, Settings takes that display's scale: its frame and a card both change by
    /// the ratio of the two, and moved back they are the size they were. Only in the test VM's two-display setup, the
    /// only place a scale is ever changed; the larger display goes to 150% (the smaller one tops out at 125%).
    /// </summary>
    [MultiDisplayFact]
    public void Moved_to_a_display_at_another_scale_it_takes_that_scale()
    {
        if (!DisplayScale.Allowed) { Skipped.Because("Changes the display scale, which only the test VM allows."); return; } // Never on someone's own screen.
        Screen large = Screen.AllScreens.OrderByDescending(screen => screen.Bounds.Width * screen.Bounds.Height).First();
        Screen small = Screen.AllScreens.First(screen => screen.DeviceName != large.DeviceName);
        int largeScale = DisplayScale.CurrentOf(large.DeviceName), smallScale = DisplayScale.CurrentOf(small.DeviceName);
        try
        {
            DisplayScale.Set(150, large.DeviceName);
            DisplayScale.Set(100, small.DeviceName);
            large = Screen.AllScreens.First(screen => screen.DeviceName == large.DeviceName);
            small = Screen.AllScreens.First(screen => screen.DeviceName == small.DeviceName);
            if (!Started()) return;
            (_, nint window) = OpenSettings();
            // The first card's list: always in view.
            string language = English("settings.language");
            MoveTo(window, large);
            Assert.True(Desktop.WaitFor(() => User32.GetDpiForWindow(window) == 144, 3000), $"On the 150% display the window has {User32.GetDpiForWindow(window)} DPI.");
            Thread.Sleep(500);
            Size frame = FrameOf(window);
            Size card = Control(window, language).Size;
            MoveTo(window, small);
            Assert.True(Desktop.WaitFor(() => User32.GetDpiForWindow(window) == 96, 3000), $"On the 100% display the window has {User32.GetDpiForWindow(window)} DPI.");
            Thread.Sleep(500);
            Size movedFrame = FrameOf(window);
            Size movedCard = Control(window, language).Size;
            Assert.True(Near(movedFrame.Width * 1.5, frame.Width) && Near(movedFrame.Height * 1.5, frame.Height),
                $"The window went from {frame} to {movedFrame}, not by 150% to 100%.");
            Assert.True(Near(movedCard.Width * 1.5, card.Width) && Near(movedCard.Height * 1.5, card.Height),
                $"A card went from {card} to {movedCard}, not by 150% to 100%.");
            MoveTo(window, large);
            Assert.True(Desktop.WaitFor(() => User32.GetDpiForWindow(window) == 144, 3000), "Moved back, the window kept 96 DPI.");
            Thread.Sleep(500);
            Size back = FrameOf(window);
            Assert.True(Near(back.Width, frame.Width) && Near(back.Height, frame.Height), $"Moved back, the window is {back}, not {frame}.");
        }
        finally
        {
            DisplayScale.Set(largeScale, large.DeviceName);
            DisplayScale.Set(smallScale, small.DeviceName);
        }
    }

    // Stage 6: "Choose what to show" opens in the Settings program from its shortcut. WinScreen lists what can be shown and
    // checks the choice; the picker closes once a view opens. How long it takes to show is written beside the pictures
    // (Q7's target: 300 ms on the owner's PC). Ported from AppEndToEndTests' keyboard-only region.
    [Fact]
    public void The_picker_opens_in_the_Settings_program_and_a_region_opens_from_the_keyboard()
    {
        if (!Started(PickerSettings())) return;
        (Process program, nint picker) = OpenPicker("started");
        SaveLook(picker, "new-picker-windows");
        Desktop.GainForegroundRights();
        Desktop.Activate(picker);
        Desktop.Press(Keys.Tab, Keys.ShiftKey); // Search -> source type.
        Desktop.Press(Keys.Home);
        Desktop.Press(Keys.Down);
        Desktop.Press(Keys.Down); // Region.
        Desktop.Press(Keys.Tab); // Search.
        Desktop.Press(Keys.Down); // The first display in the list.
        Thread.Sleep(300);
        Assert.Equal(English("pip.sources.selectRegion"), Found(picker, English("pip.sources.selectRegion")).Name);
        SaveLook(picker, "new-picker-region");
        Click(picker, Control(picker, English("pip.sources.exactArea")));
        Found(picker, English("placement.field.left"));
        Thread.Sleep(500);
        SaveLook(picker, "new-picker-exact-area");
        ClickText(picker, Control(picker, English("placement.field.width")));
        Thread.Sleep(300); // The typing goes to the box with the keyboard, once the click has moved it.
        Desktop.Press(Keys.A, Keys.ControlKey);
        Thread.Sleep(200); // Typed characters are posted, ahead of keys still queued.
        Desktop.TypeCharacters(picker, "320");
        ClickText(picker, Control(picker, English("placement.field.height")));
        Thread.Sleep(300);
        Desktop.Press(Keys.A, Keys.ControlKey);
        Thread.Sleep(200); // Typed characters are posted, ahead of keys still queued.
        Desktop.TypeCharacters(picker, "240");
        Desktop.Press(Keys.Tab);
        SaveLook(picker, "new-picker-exact-typed");
        Click(picker, Control(picker, English("common.apply")));
        nint view = WaitForView();
        Assert.Contains("region", Windows.WindowInfo.Title(view), StringComparison.OrdinalIgnoreCase);
        Assert.InRange(Desktop.BoundsOf(view).Width / (double)Desktop.BoundsOf(view).Height, 1.30, 1.36);
        Assert.True(program.WaitForExit(5000), "The picker stayed after the view opened.");

        // With Settings open the program is running already.
        (Process settings, _) = OpenSettings();
        (Process same, nint again) = OpenPicker("with Settings open");
        Assert.Equal(settings.Id, same.Id);
        Desktop.GainForegroundRights();
        Desktop.Activate(again);
        Desktop.Press(Keys.Escape);
        Assert.True(Desktop.WaitFor(() => !Desktop.IsWindowVisible(again), 3000), "Esc didn't close the picker.");
        Thread.Sleep(500);
        Assert.False(settings.HasExited, "Settings went with the picker.");
    }

    // An update ready (rehearsed, no network) and a view open: Restart now asks in the update window, which grows to hold
    // the question while it is open. Cancel keeps everything; OK ends WinScreen as for the update.
    [Fact]
    public void Restart_now_with_a_view_open_asks_in_the_update_window()
    {
        _environment["WINSCREEN_REHEARSE_UPDATE"] = "9.9.9";
        if (!Started(PickerSettings())) return;
        (_, nint picker) = OpenPicker("for a view");
        Desktop.GainForegroundRights();
        Desktop.Activate(picker);
        Desktop.Press(Keys.Tab, Keys.ShiftKey); // Search -> source type.
        Desktop.Press(Keys.Home);
        Desktop.Press(Keys.Down); // Displays.
        Desktop.Press(Keys.Tab); // Search.
        Desktop.Press(Keys.Down); // The first display in the list.
        Thread.Sleep(300);
        Desktop.Press(Keys.Enter);
        nint view = WaitForView();

        (Process settings, nint window) = OpenSettings();
        Desktop.GainForegroundRights();
        Desktop.Activate(window);
        Click(window, Shown(window, English("updates.checkNow")).Bounds);
        string title = English("updates.title"), restartNow = English("updates.restartNow");
        nint update = 0;
        Assert.True(Desktop.WaitFor(() => (update = Desktop.FindProcessWindow(settings.Id, text => text == title)) != 0 && Desktop.IsWindowVisible(update), 5000),
            "The update window didn't open.");
        Found(update, restartNow);
        Desktop.PostMessage(window, User32.WM_CLOSE, 0, 0);
        Assert.True(Desktop.WaitFor(() => !Desktop.IsWindowVisible(window), 3000), "Settings didn't close.");
        Thread.Sleep(500);
        Assert.True(Desktop.IsWindowVisible(update), "The update window went with Settings.");

        Rectangle before = Desktop.BoundsOf(update);
        Desktop.GainForegroundRights();
        Desktop.Activate(update);
        Click(update, Settled(update, restartNow));
        Rectangle ok = Found(update, English("common.ok")).Bounds, cancel = Found(update, English("common.cancel")).Bounds;
        Thread.Sleep(500); // Drawn once it has faded in.
        SaveLook(update, "new-update-question");
        Rectangle grown = Desktop.BoundsOf(update);
        Assert.True(grown.Width > before.Width && grown.Height > before.Height, $"The update window kept its size ({before} -> {grown}).");
        Assert.True(grown.Contains(ok) && grown.Contains(cancel), $"The question's buttons ({ok}, {cancel}) aren't inside the window ({grown}).");
        Assert.False(_app!.HasExited);

        Click(update, cancel);
        Assert.True(Desktop.WaitFor(() => Desktop.BoundsOf(update) == before, 3000), $"The update window didn't go back ({Desktop.BoundsOf(update)}, was {before}).");
        Thread.Sleep(500);
        Assert.False(_app.HasExited, "Cancel ended WinScreen.");
        Assert.True(Desktop.IsWindowVisible(view), "Cancel closed the view.");

        Desktop.GainForegroundRights();
        Desktop.Activate(update);
        Click(update, Settled(update, restartNow));
        Click(update, Found(update, English("common.ok")).Bounds);
        Assert.True(_app.WaitForExit(10000), "OK didn't end WinScreen for the update.");
        Assert.True(settings.WaitForExit(5000), "The Settings program stayed after WinScreen ended.");
    }

    // A saved source: its cross forgets it (WinScreen saves the list without it) and Enter opens one with its layout.
    // Ported from SourcePickerTests' cross and AppEndToEndTests' saved region.
    [Fact]
    public void A_saved_source_is_forgotten_with_its_cross_and_another_opens_with_its_layout()
    {
        Screen display = Screen.PrimaryScreen!;
        PipSourceBookmark Saved(string name) => new()
        {
            Name = name, Device = display.DeviceName, DisplayX = display.Bounds.X, DisplayY = display.Bounds.Y,
            DisplayWidth = display.Bounds.Width, DisplayHeight = display.Bounds.Height,
            Region = new PipCropShares(0, 0, 320.0 / display.Bounds.Width, 240.0 / display.Bounds.Height),
            View = new PipPreset { Name = "Layout", LongSide = 320, PositionLocked = false },
        };
        AppSettings settings = PickerSettings();
        settings.PipBookmarks = [Saved("Saved reference"), Saved("Forget me")];
        if (!Started(settings)) return;
        (Process program, nint picker) = OpenPicker("started, saved sources");
        Desktop.GainForegroundRights();
        Desktop.Activate(picker);
        Desktop.Press(Keys.Tab, Keys.ShiftKey);
        Desktop.Press(Keys.End); // Saved sources.
        Thread.Sleep(300);
        Rectangle row = Control(picker, "Forget me, " + display.DeviceName);
        SaveLook(picker, "new-picker-saved");
        BrowserAccessibility.Control cross = BrowserAccessibility.Read(picker, maxDepth: 40)
            .Single(control => control.Name == English("common.remove").Replace("&", "") && row.Contains(Center(control.Bounds)));
        Click(picker, cross.Bounds);
        Assert.True(Desktop.WaitFor(() => AppSettings.Load(SettingsFile).PipBookmarks is [{ Name: "Saved reference" }], 3000), "The saved source wasn't forgotten.");
        Assert.True(Desktop.WaitFor(() => BrowserAccessibility.Read(picker, maxDepth: 40).Any(control => control.Name == English("pip.sources.count.oneSaved")), 3000),
            "The picker still lists two saved sources.");
        Desktop.GainForegroundRights();
        Desktop.Activate(picker);
        Click(picker, Control(picker, "Saved reference, " + display.DeviceName));
        Thread.Sleep(300);
        SaveLook(picker, "new-picker-saved-chosen");
        Desktop.Press(Keys.Enter);
        nint view = WaitForView();
        Assert.Equal(320, Desktop.BoundsOf(view).Width);
        Assert.True(program.WaitForExit(5000), "The picker stayed after the view opened.");
    }

    // A window gone between listing and choosing: WinScreen says so in the picker, which stays open with a fresh list.
    // Select a region hands the foreground to WinScreen's region overlay, and the picker goes (PipScreenViewTests' port).
    [Fact]
    public void A_window_gone_is_said_in_the_picker_and_a_region_is_dragged_out_in_front()
    {
        if (!Started(PickerSettings())) return;
        const string gone = "WinScreen picker target";
        nint picker;
        Process program;
        using (var target = new TargetProcess(new Rectangle(160, 160, 400, 300), title: gone))
        {
            (program, picker) = OpenPicker("started, window list");
            Assert.True(Desktop.WaitFor(() => BrowserAccessibility.Read(picker, maxDepth: 40).Any(control => control.Name.StartsWith(gone + ",", StringComparison.Ordinal)), 3000),
                "The test window isn't listed.");
            Desktop.GainForegroundRights();
            Desktop.Activate(picker);
            Click(picker, BrowserAccessibility.Read(picker, maxDepth: 40).First(control => control.Name.StartsWith(gone + ",", StringComparison.Ordinal)).Bounds);
        }
        Thread.Sleep(500);
        Desktop.GainForegroundRights();
        Desktop.Activate(picker);
        Click(picker, Control(picker, English("common.open")));
        Found(picker, English("errors.window.targetUnavailable"));
        Thread.Sleep(400);
        SaveLook(picker, "new-picker-gone");
        Desktop.Press(Keys.Enter); // OK.
        Assert.True(Desktop.WaitFor(() => !BrowserAccessibility.Read(picker, maxDepth: 40).Any(control => control.Name.StartsWith(gone + ",", StringComparison.Ordinal)), 3000),
            "The window that went is still listed.");
        Assert.False(program.HasExited);
        Assert.Equal(0, Desktop.FindProcessWindow(_app!.Id, title => title.StartsWith("PiP - ", StringComparison.Ordinal)));

        Desktop.GainForegroundRights();
        Desktop.Activate(picker);
        Click(picker, Control(picker, English("pip.sources.kind")));
        Thread.Sleep(400);
        Desktop.Press(Keys.Down);
        Desktop.Press(Keys.Down);
        Desktop.Press(Keys.Enter); // Region.
        Thread.Sleep(300);
        Click(picker, BrowserAccessibility.Read(picker, maxDepth: 40).Where(control => control.Type == 50007 && !control.Bounds.IsEmpty) // The first display.
            .OrderBy(control => control.Bounds.Top).First().Bounds);
        Click(picker, Control(picker, English("pip.sources.selectRegion")));
        Assert.True(Desktop.WaitFor(() => User32.GetWindowThreadProcessId(User32.GetForegroundWindow(), out uint owner) != 0 && owner == _app.Id, 3000),
            $"The region overlay isn't in front: {Windows.WindowInfo.Title(User32.GetForegroundWindow())}.");
        Assert.True(program.WaitForExit(5000), "The picker stayed with the region overlay open.");
        Desktop.Press(Keys.Escape);
    }

    // Preview of a minimized window offers Restore and Cancel; Restore brings the window back and shows the preview.
    [Fact]
    public void Preview_of_a_minimized_window_offers_to_restore_it()
    {
        if (!Started(PickerSettings())) return;
        const string title = "WinScreen minimized target";
        using var target = new TargetProcess(new Rectangle(160, 160, 400, 300), title: title);
        (_, nint picker) = OpenPicker("started, window to minimize");
        Assert.True(Desktop.WaitFor(() => BrowserAccessibility.Read(picker, maxDepth: 40).Any(control => control.Name.StartsWith(title + ",", StringComparison.Ordinal)), 3000),
            "The window isn't listed.");
        Desktop.GainForegroundRights();
        Desktop.Activate(picker);
        Click(picker, BrowserAccessibility.Read(picker, maxDepth: 40).First(control => control.Name.StartsWith(title + ",", StringComparison.Ordinal)).Bounds);
        User32.ShowWindow(target.Handle, 7); // SW_SHOWMINNOACTIVE: the picker stays in front.
        Assert.True(Desktop.WaitFor(() => User32.IsIconic(target.Handle), 3000));
        Click(picker, Control(picker, English("pip.sources.preview")));
        Found(picker, English("pip.sources.previewMinimized"));
        Thread.Sleep(400);
        SaveLook(picker, "new-picker-restore");
        Assert.NotNull(BrowserAccessibility.Read(picker, maxDepth: 40).FirstOrDefault(control => control.Type == 50000 && control.Name == English("common.cancel")));
        Click(picker, Control(picker, English("common.restore")));
        Assert.True(Desktop.WaitFor(() => !User32.IsIconic(target.Handle), 3000), "Restore left the window minimized.");
        nint preview = 0;
        Assert.True(Desktop.WaitFor(() => (preview = Desktop.FindProcessWindow(_app!.Id, text => text.StartsWith(English("pip.sources.preview") + " - ", StringComparison.Ordinal))) != 0, 5000),
            "The preview didn't open.");
        Desktop.PostMessage(preview, User32.WM_CLOSE, 0, 0);
    }

    private static AppSettings PickerSettings()
    {
        var settings = new AppSettings { ShowToolbar = false };
        settings.Hotkeys[AppCommand.PickPipSource] = "Ctrl+Alt+F21";
        return settings;
    }

    // In a box's text, clear of the buttons at its right.
    private static void ClickText(nint window, Rectangle bounds) =>
        Desktop.ClickOn(new Point(bounds.X + 16, bounds.Y + bounds.Height / 2), window);

    private static Point Center(Rectangle bounds) => new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);

    // The shortcut, then how long until the picker is shown and until its list is (written beside the pictures).
    private (Process Program, nint Picker) OpenPicker(string when)
    {
        string title = English("pip.chooseSource");
        var clock = Stopwatch.StartNew();
        Desktop.Press(Keys.F21, Keys.ControlKey, Keys.Menu);
        Process? program = null;
        nint picker = 0;
        long shown = -1;
        while (clock.ElapsedMilliseconds < 10000)
        {
            program ??= Process.GetProcessesByName("WinScreen.Settings").FirstOrDefault(process => SameFile(process, SettingsProgram) && StartedAfter(process, _app!.StartTime));
            if (program is not null && (picker = Desktop.FindProcessWindow(program.Id, text => text == title)) != 0 && Desktop.IsWindowVisible(picker))
            {
                shown = clock.ElapsedMilliseconds;
                break;
            }
            Thread.Sleep(5);
        }
        Assert.True(shown >= 0, "The picker didn't open in the Settings program.");
        long listed = -1;
        while (clock.ElapsedMilliseconds < 10000)
        {
            if (BrowserAccessibility.Read(picker, maxDepth: 40).Any(control => IsCount(control.Name)))
            {
                listed = clock.ElapsedMilliseconds;
                break;
            }
            Thread.Sleep(5);
        }
        Assert.True(listed >= 0, "The picker never showed its list.");
        if (Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") is { } folder)
            File.AppendAllText(Path.Combine(Directory.CreateDirectory(folder).FullName, "picker-times.txt"),
                $"{DateTime.Now:HH:mm:ss} {when}: shown {shown} ms, listed {listed} ms{Environment.NewLine}");
        return (program!, picker);
    }

    // The count under the list ("3 windows"): there once the list is.
    private static bool IsCount(string name) =>
        name == English("pip.sources.count.oneWindow") ||
        System.Text.RegularExpressions.Regex.IsMatch(name, "^" + System.Text.RegularExpressions.Regex.Escape(English("pip.sources.count.windows")).Replace(@"\{0}", @"\d+") + "$");

    private nint WaitForView()
    {
        nint view = 0;
        Assert.True(Desktop.WaitFor(() => (view = Desktop.FindProcessWindow(_app!.Id, title => title.StartsWith("PiP - ", StringComparison.Ordinal))) != 0, 5000),
            "No view opened.");
        Thread.Sleep(300);
        return view;
    }

    private static void MoveTo(nint window, Screen screen)
    {
        const uint noSize = 0x1, noZOrder = 0x4, noActivate = 0x10;
        User32.SetWindowPos(window, 0, screen.WorkingArea.Left + 20, screen.WorkingArea.Top + 20, 0, 0, noSize | noZOrder | noActivate);
    }

    private static Size FrameOf(nint window)
    {
        Assert.True(User32.GetWindowRect(window, out Rect rect));
        return new Size(rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    // Within 2% or 3 pixels: sizes are rounded at each scale.
    private static bool Near(double value, double expected) => Math.Abs(value - expected) <= Math.Max(3, expected * 0.02);

    public void Dispose()
    {
        Desktop.MoveMouse(_cursor);
        if (_app is { HasExited: false })
        {
            Desktop.PostMessage(_appWindow, User32.WM_CLOSE, 0, 0);
            if (!_app.WaitForExit(5000)) _app.Kill();
        }
        _app?.Dispose();
        foreach (Process left in Process.GetProcessesByName("WinScreen.Settings"))
            using (left)
                if (SameFile(left, SettingsProgram) && !left.WaitForExit(3000)) left.Kill();
        // With pictures asked for, the logs go with them.
        if (Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") is { } evidence && Directory.Exists(_data))
            foreach (string log in Directory.GetFiles(_data, "*.log"))
                File.Copy(log, Path.Combine(Directory.CreateDirectory(evidence).FullName, Path.GetFileName(_data) + "-" + Path.GetFileName(log)), true);
        if (Directory.Exists(_data)) Directory.Delete(_data, recursive: true);
    }
}

internal static partial class PointerShape
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Info
    {
        public int Size, Flags;
        public nint Cursor;
        public int X, Y;
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool GetCursorInfo(ref Info info);

    [System.Runtime.InteropServices.LibraryImport("user32.dll", EntryPoint = "LoadCursorW")]
    private static partial nint LoadCursor(nint instance, nint name);

    internal static nint Arrow => LoadCursor(0, 32512);

    internal static nint Now()
    {
        var info = new Info { Size = System.Runtime.InteropServices.Marshal.SizeOf<Info>() };
        return GetCursorInfo(ref info) ? info.Cursor : 0;
    }
}
