using System.Reflection;
using WinScreen.Glass;
using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

// What a window background's item says (owner, 18 Dec 2026): the app, then the window chosen, which WinScreen alone
// reads back.
public sealed class BackgroundWindowTextTests
{
    [Fact]
    public void A_window_item_names_its_app_and_the_window_chosen()
    {
        string item = BackdropText.WindowText("chrome.exe", "1a2b,40,41,638000000000000000,7f");
        Assert.Equal("window:chrome|1a2b,40,41,638000000000000000,7f", item);
        Assert.True(BackdropText.IsWindowText(item));
        Assert.False(BackdropText.IsFileText(item));
        Assert.Equal("chrome", BackdropText.WindowProgram(item));
        Assert.Equal("1a2b,40,41,638000000000000000,7f", BackdropText.WindowMarkOf(item));
        WindowIdentity identity = Assert.IsType<WindowIdentity>(BackgroundWindows.IdentityOf(item));
        Assert.Equal(new WindowIdentity(0x1a2b, 40, 41, 638000000000000000, 0x7f), identity);
        Assert.Equal(item, BackdropText.WindowText("chrome", BackgroundWindows.MarkOf(identity)));
        Assert.Equal(((nint)0x1a2b, 40u, 0x7fL), BackdropText.WindowMarkParts(item));
    }

    [Theory]
    [InlineData("window:chrome")]
    [InlineData("window:chrome|")]
    [InlineData("window:chrome|zz,1,2,3,4")]
    [InlineData("window:chrome|1,2,3")]
    [InlineData("window:chrome|0,2,3,4,5")]
    public void An_app_alone_or_a_mark_that_can_t_be_read_names_no_window(string item)
    {
        Assert.Equal("chrome", BackdropText.WindowProgram(item));
        Assert.Null(BackgroundWindows.IdentityOf(item));
        Assert.Null(BackgroundWindows.Chosen(item));
        Assert.Null(BackdropText.WindowMarkParts(item));
    }
}

// A window chosen to show behind Glass is kept out of sight as a view keeps its original: parked and journalled, still
// on the taskbar; it comes back where it was when it stops being a background, when a crash ends WinScreen, and for a
// view of it; a window of the same app that wasn't chosen is never the one shown or hidden.
[Trait("Category", "RealWindows")]
public sealed class BackgroundWindowTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly Rectangle Spot = new(300, 220, 420, 300);

    private static void Pump(Func<bool> until, int milliseconds = 3000)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < end && !until())
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }

    private static bool Above(nint upper, nint lower)
    {
        for (nint next = User32.GetWindow(upper, 2 /* GW_HWNDNEXT */); next != 0; next = User32.GetWindow(next, 2))
            if (next == lower) return true;
        return false;
    }

    private static Color Middle(Rectangle bounds) =>
        Desktop.ColorOnScreen(new Rectangle(bounds.Left + bounds.Width / 2 - 5, bounds.Top + bounds.Height / 2 - 5, 10, 10));

    private static IReadOnlyCollection<nint> Wanted(ContentEffects effects) =>
        [.. effects.Sources.Where(source => effects.Has(source, ContentLook.Glass)).SelectMany(source => effects.BackdropOf(source)?.Items ?? [])
            .Select(item => BackgroundWindows.Chosen(item.File)).OfType<nint>()];

    // Owner, 19 Dec 2026: Chrome restarted and its background quietly showed another Chrome window, which wasn't kept
    // out of sight. Settings now says the chosen window has closed, from the item alone, as the Settings program reads it.
    [Fact]
    public void An_item_tells_another_program_whether_its_window_is_still_open()
    {
        string item;
        nint window;
        using (var chosen = new TargetProcess(new Rectangle(760, 300, 480, 320), "1E64C8"))
        {
            window = chosen.Handle;
            item = BackgroundWindows.ItemFor(window);
            (nint handle, uint process, long token) = Assert.IsType<(nint, uint, long)>(BackdropText.WindowMarkParts(item));
            User32.GetWindowThreadProcessId(window, out uint pid);
            Assert.Equal((window, pid, (long)User32.GetProp(window, BackdropText.WindowMarkProperty)), (handle, process, token));
            Assert.NotEqual(0, token);
        }
        Pump(() => !User32.IsWindow(window), 3000);
        Assert.False(User32.IsWindow(window), "The chosen window didn't close.");
        Assert.Null(BackgroundWindows.Chosen(item));
    }

    [GraphicsCardFact]
    public void The_chosen_window_shows_behind_glass_out_of_sight_and_comes_back_when_glass_goes()
    {
        Color green = Color.FromArgb(0x20, 0xB0, 0x40), blue = Color.FromArgb(0x1E, 0x64, 0xC8);
        using var target = new TargetProcess(Spot, "FFFFFF");
        using var large = new TargetProcess(new Rectangle(760, 160, 640, 480), "20B040");
        using var chosen = new TargetProcess(new Rectangle(760, 660, 320, 200), "1E64C8");
        string folder = Directory.CreateTempSubdirectory("winscreen-backgroundwindow-").FullName;
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                var windows = new WindowController([], new ChangeJournal(Path.Combine(folder, "journal.json")));
                using var effects = new ContentEffects(windows);
                using var kept = new BackgroundWindows(windows, () => Wanted(effects), _ => true);
                Rectangle home = Desktop.BoundsOf(chosen.Handle);
                string item = BackgroundWindows.ItemFor(chosen.Handle);
                effects.SetLevels(new ContentLevels(0, 1, Shadow: 0));
                effects.SetBackgrounds(_ => new BackdropSet([new(item, BackdropFit.Fill)]));
                Color Now() => Middle(Desktop.BoundsOf(target.Handle));
                try
                {
                    Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                    kept.Check();
                    Assert.True(windows.IsParked(chosen.Handle), "The chosen window wasn't put out of sight.");
                    Assert.False(windows.IsParked(large.Handle), "The app's other window was hidden.");
                    Assert.False(windows.IsOffTaskbar(chosen.Handle), "The chosen window left the taskbar, where it is called up.");
                    Pump(() => Desktop.IsNear(Now(), blue, 16), 8000);
                    Assert.True(Desktop.IsNear(Now(), blue, 16), $"{Now()} rather than the chosen window (green is the app's largest)");

                    effects.TurnOff(target.Handle);
                    Pump(() => !windows.IsParked(chosen.Handle), 2000);
                    Assert.False(windows.IsHidden(chosen.Handle), "The window stayed hidden once Glass went.");
                    Assert.Equal(home, Desktop.BoundsOf(chosen.Handle));
                    Assert.Equal((byte)255, Desktop.Alpha(chosen.Handle) ?? 255);
                    Assert.True(green != blue);
                }
                finally
                {
                    effects.TurnAllOff();
                    windows.RestoreAll();
                }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    // A window behind Glass came at about 60 frames a second on a 144 Hz display (owner, 18 Dec 2026): its capture
    // wasn't asked for more, as Dark and Glass's own wasn't before 13 Dec.
    [GraphicsCardFact]
    public void A_chosen_window_shows_behind_glass_at_its_display_s_rate()
    {
        using var target = new TargetProcess(Spot, "FFFFFF");
        using var chosen = new TargetProcess(new Rectangle(760, 300, 480, 320), "1E64C8");
        int hz = PipDisplay.RefreshKnown(target.Handle).Result;
        if (hz < 100) { Skipped.Because($"The display refreshes {hz} times a second."); return; }
        if (!WgcInterop.CaptureGapSupported) { Skipped.Because("Capture can't be asked for more frames on this Windows."); return; }
        chosen.Animate(hz);
        string folder = Directory.CreateTempSubdirectory("winscreen-backgroundwindow-").FullName;
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                var windows = new WindowController([], new ChangeJournal(Path.Combine(folder, "journal.json")));
                using var effects = new ContentEffects(windows);
                using var kept = new BackgroundWindows(windows, () => Wanted(effects), _ => true);
                effects.SetLevels(new ContentLevels(0, 1, Shadow: 0));
                effects.SetBackgrounds(_ => new BackdropSet([new(BackgroundWindows.ItemFor(chosen.Handle), BackdropFit.Fill)]));
                try
                {
                    Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                    kept.Check();
                    Assert.True(windows.IsParked(chosen.Handle), "The chosen window wasn't put out of sight.");
                    Pump(() => false, 1500);
                    long before = effects.PresentsOf(target.Handle);
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    Pump(() => false, 2000);
                    double rate = (effects.PresentsOf(target.Handle) - before) / clock.Elapsed.TotalSeconds;
                    output.WriteLine($"{rate:0} frames a second from a window changing {hz} times a second.");
                    Assert.True(rate > hz * 0.75, $"{rate:0} frames a second from a window changing {hz} times a second.");
                }
                finally
                {
                    effects.TurnAllOff();
                    windows.RestoreAll();
                }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    // Owner, 18 Dec 2026: Ctrl+Alt+G turning Glass off brought the background's window to the front. Put back maximized,
    // Windows activated it; the window in use keeps the focus now, with Glass turned off and with Restore all.
    [GraphicsCardTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_maximized_chosen_window_put_back_leaves_the_focus_where_it_was(bool restoreAll)
    {
        using var chosen = new TargetProcess(new Rectangle(760, 300, 480, 320), "1E64C8");
        using var target = new TargetProcess(Spot, "FFFFFF");
        string folder = Directory.CreateTempSubdirectory("winscreen-backgroundwindow-").FullName;
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                Desktop.GainForegroundRights();
                User32.ShowWindow(chosen.Handle, 3); // SW_MAXIMIZE
                Pump(() => User32.IsZoomed(chosen.Handle), 2000);
                Desktop.Activate(target.Handle);
                Pump(() => User32.GetForegroundWindow() == target.Handle, 2000);
                var windows = new WindowController([], new ChangeJournal(Path.Combine(folder, "journal.json")));
                using var effects = new ContentEffects(windows);
                using var kept = new BackgroundWindows(windows, () => Wanted(effects), _ => true);
                effects.SetLevels(new ContentLevels(0, 1, Shadow: 0));
                effects.SetBackgrounds(_ => new BackdropSet([new(BackgroundWindows.ItemFor(chosen.Handle), BackdropFit.Fill)]));
                try
                {
                    Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                    kept.Check();
                    Assert.True(windows.IsParked(chosen.Handle), "The chosen window wasn't put out of sight.");
                    Pump(() => false, 500);
                    Assert.Equal(target.Handle, User32.GetForegroundWindow());
                    Desktop.GainForegroundRights(); // As a shortcut gives WinScreen.
                    if (restoreAll)
                    {
                        kept.LetGoAll(); // As Restore all does first, then the rest.
                        effects.TurnAllOff();
                    }
                    else
                    {
                        effects.TurnOff(target.Handle);
                        kept.Check();
                    }
                    Pump(() => !windows.IsParked(chosen.Handle), 2000);
                    Assert.False(windows.IsParked(chosen.Handle), "The chosen window wasn't put back.");
                    Assert.True(User32.IsZoomed(chosen.Handle), "Not maximized again.");
                    Pump(() => false, 300);
                    Assert.True(User32.GetForegroundWindow() == target.Handle,
                        $"In front: {WindowInfo.ProgramOf(User32.GetForegroundWindow())} 0x{User32.GetForegroundWindow():X}, the chosen window is 0x{chosen.Handle:X}.");
                    Assert.True(Above(target.Handle, chosen.Handle), "The chosen window came back above the window in use.");
                    Color shown = Middle(Desktop.BoundsOf(target.Handle));
                    Assert.True(Desktop.IsNear(shown, Color.White, 16), $"{shown} where the window in use is (the chosen one is blue)");
                }
                finally
                {
                    effects.TurnAllOff();
                    windows.RestoreAll();
                }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    // Owner, 18 Dec 2026: a background's window minimized took 3 to 4 seconds to show again behind Glass once restored
    // out of sight: its capture was stopped and looked for again every 2 seconds. A chosen window keeps its capture.
    [GraphicsCardFact]
    public void A_chosen_window_shows_again_at_once_after_it_was_minimized()
    {
        using var target = new TargetProcess(Spot, "FFFFFF");
        using var chosen = new TargetProcess(new Rectangle(760, 300, 480, 320), "1E64C8");
        chosen.Animate(60);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            effects.SetLevels(new ContentLevels(0, 1, Shadow: 0));
            effects.SetBackgrounds(_ => new BackdropSet([new(BackgroundWindows.ItemFor(chosen.Handle), BackdropFit.Fill)]));
            try
            {
                Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                long Presents() => effects.PresentsOf(target.Handle);
                long start = Presents();
                Pump(() => Presents() > start + 10, 5000);
                Assert.True(Presents() > start + 10, "The chosen window didn't show behind Glass.");
                User32.ShowWindow(chosen.Handle, 7); // SW_SHOWMINNOACTIVE
                Pump(() => false, 1200);
                User32.ShowWindow(chosen.Handle, User32.SW_SHOWNOACTIVATE);
                long restored = Presents();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Pump(() => Presents() > restored + 5, 5000);
                output.WriteLine($"Frames again {clock.ElapsedMilliseconds} ms after it was restored.");
                Assert.True(clock.ElapsedMilliseconds < 700, $"Frames again {clock.ElapsedMilliseconds} ms after it was restored.");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    [GraphicsCardFact]
    public void A_minimized_chosen_window_is_restored_out_of_sight_and_a_crash_brings_it_back()
    {
        Color blue = Color.FromArgb(0x1E, 0x64, 0xC8);
        using var target = new TargetProcess(Spot, "FFFFFF");
        using var chosen = new TargetProcess(new Rectangle(760, 300, 480, 320), "1E64C8");
        string folder = Directory.CreateTempSubdirectory("winscreen-backgroundwindow-").FullName;
        string journal = Path.Combine(folder, "journal.json");
        try
        {
            Rectangle home = Desktop.BoundsOf(chosen.Handle);
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                var windows = new WindowController([], new ChangeJournal(journal));
                using var effects = new ContentEffects(windows);
                var kept = new BackgroundWindows(windows, () => Wanted(effects), _ => true);
                string item = BackgroundWindows.ItemFor(chosen.Handle);
                User32.ShowWindow(chosen.Handle, 6); // SW_MINIMIZE
                Pump(() => User32.IsIconic(chosen.Handle), 2000);
                effects.SetLevels(new ContentLevels(0, 1, Shadow: 0));
                effects.SetBackgrounds(_ => new BackdropSet([new(item, BackdropFit.Fill)]));
                Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                kept.Check();
                Assert.False(User32.IsIconic(chosen.Handle), "The minimized window wasn't restored.");
                Assert.True(windows.IsParked(chosen.Handle), "The minimized window wasn't kept out of sight.");
                Color Now() => Middle(Desktop.BoundsOf(target.Handle));
                Pump(() => Desktop.IsNear(Now(), blue, 16), 8000);
                Assert.True(Desktop.IsNear(Now(), blue, 16), $"{Now()} rather than the window restored out of sight");
                effects.TurnAllOff();
                // Ended without a word: nothing shows the window but the journal.
            });
            Assert.True(Desktop.Alpha(chosen.Handle) is null or <= 1, "The window wasn't out of sight before the crash.");
            new WindowController([], new ChangeJournal(journal)).RecoverFromJournal();
            Assert.Equal((byte)255, Desktop.Alpha(chosen.Handle) ?? 255);
            Rectangle back = Desktop.BoundsOf(chosen.Handle);
            Assert.True(back.IntersectsWith(Screen.FromRectangle(home).WorkingArea), $"The window came back at {back}, off every display.");
            output.WriteLine($"Back at {back}, was {home} (minimized before).");
        }
        finally { Directory.Delete(folder, true); }
    }

    // Through WinScreen itself: Glass with a chosen window as its app's background keeps it out of sight; a view of it
    // takes it over and hands it back as it closes; Put back shows it, and it stays shown while still a background.
    [GraphicsCardFact]
    public void A_view_takes_the_window_over_and_Put_back_leaves_it_shown()
    {
        using var target = new TargetProcess(Spot, "FFFFFF");
        using var chosen = new TargetProcess(new Rectangle(760, 300, 480, 320), "1E64C8", "Background window");
        string folder = Directory.CreateTempSubdirectory("winscreen-backgroundwindow-").FullName;
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                var controller = new WindowController([], new ChangeJournal(Path.Combine(folder, "journal.json")));
                var settings = new AppSettings
                {
                    Notifications = NotificationMode.Problems, WelcomeShown = true,
                    Effects = new EffectPreferences { LayeredGlass = true },
                    PipViews = new PipViewPreferences { KeepHiddenOnNewViews = true },
                    Backgrounds = new BackgroundPreferences
                    {
                        Everywhere = new BackgroundChoice().WithItems([new BackgroundItem { File = BackgroundWindows.ItemFor(chosen.Handle) }]),
                    },
                };
                using var app = new TrayApplication(controller, settings, Path.Combine(folder, "settings.json"), startup: Setup.OwnStartup());
                MethodInfo run = typeof(TrayApplication).GetMethod("Run", BindingFlags.Instance | BindingFlags.NonPublic)!;
                void Run(AppCommand command, nint window) { run.Invoke(app, [command, window]); Pump(() => false, 600); }
                var kept = (BackgroundWindows)typeof(TrayApplication).GetField("_backgroundWindows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(app)!;
                var pips = (Dictionary<nint, PipWindow>)typeof(TrayApplication).GetField("_pips", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(app)!;
                try
                {
                    Run(AppCommand.ToggleGlass, target.Handle);
                    Pump(() => controller.IsParked(chosen.Handle), 2000);
                    Assert.True(kept.Keeps(chosen.Handle) && controller.IsParked(chosen.Handle), "Glass's background window wasn't kept out of sight.");

                    Run(AppCommand.OpenPip, chosen.Handle);
                    PipWindow view = pips[chosen.Handle];
                    Assert.True(Desktop.WaitFor(() => view.KeepsUpdating, 10000, () => Pump(() => false, 20)), view.StateDescription);
                    Assert.False(kept.Keeps(chosen.Handle), "The background still held a window its view hides.");
                    view.Close();
                    Pump(() => kept.Keeps(chosen.Handle), 3000);
                    Assert.True(kept.Keeps(chosen.Handle) && controller.IsParked(chosen.Handle), "The window wasn't kept out of sight again after its view.");

                    Run(AppCommand.RestoreWindow, chosen.Handle);
                    Pump(() => false, 1200);
                    Assert.False(controller.IsHidden(chosen.Handle), "Put back didn't show the background window.");
                    Assert.False(kept.Keeps(chosen.Handle), "The window put back was hidden again.");
                }
                finally { app.ExitThread(); Pump(() => false, 300); }
            });
            Assert.Equal((byte)255, Desktop.Alpha(chosen.Handle) ?? 255);
        }
        finally { Directory.Delete(folder, true); }
    }
}
