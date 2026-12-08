using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

public sealed class PipSourceLogicTests
{
    [Fact]
    public void A_region_is_clamped_to_its_display()
    {
        var source = new ScreenPipSource("x", new Rectangle(1800, 900, 400, 400));
        Assert.Equal(new Rectangle(1800, 900, 120, 180), source.Clamped(new Size(1920, 1080)));
        Assert.True(source.Clamped(new Size(1280, 720)).IsEmpty);
        Assert.Equal(new Rectangle(0, 0, 1920, 1080), new ScreenPipSource("x", null).Clamped(new Size(1920, 1080)));
    }

    [Fact]
    public void A_display_that_has_gone_is_unavailable()
    {
        var source = new ScreenPipSource(@"\\.\DISPLAY_GONE", null);
        Assert.False(source.IsAvailable);
        Assert.Equal(0, source.Monitor);
        Assert.Equal(Size.Empty, source.SurfaceSize);
        Assert.Throws<WindowOperationException>(source.Require);
        Assert.Throws<WindowOperationException>(() => source.CreateItem());
    }

    [Fact]
    public void Every_display_is_offered_and_available()
    {
        Assert.Equal(Screen.AllScreens.Length, PipSourceList.Screens().Count);
        Assert.All(PipSourceList.Screens(), choice => Assert.True(new ScreenPipSource(choice.Device!, null).IsAvailable));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("  ", true)]
    [InlineData("report", true)]
    [InlineData("WORD", true)]
    [InlineData("word report", true)]
    [InlineData("excel", false)]
    public void Search_matches_every_word_in_title_or_program(string search, bool expected)
    {
        var choice = new PipChoice("Quarterly Report", "WINWORD", 1, null, false);
        Assert.Equal(expected, PipSourceList.Matches(choice, search));
    }
}

[Trait("Category", "RealWindows")]
public sealed class PipWindowSourceTests
{
    [Fact]
    public void Process_validation_runs_initially_at_each_boundary_and_never_caches_a_failure()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var window = new Form();
            WindowIdentity identity = WindowIdentity.Capture(window.Handle);
            long now = 42000;
            int checks = 0;
            bool matches = true;
            var source = new WindowPipSource(identity)
            {
                AvailabilityClock = () => now,
                ProcessMatches = () => { checks++; return matches; },
            };
            Assert.True(source.IsAvailable); Assert.Equal(1, checks);
            now += 999;
            Assert.True(source.IsAvailable); Assert.Equal(1, checks);
            now++;
            Assert.True(source.IsAvailable); Assert.Equal(2, checks);
            now += 999;
            Assert.True(source.IsAvailable); Assert.Equal(2, checks);
            now++; matches = false;
            Assert.False(source.IsAvailable); Assert.Equal(3, checks);
            Assert.False(source.IsAvailable); Assert.Equal(4, checks);
            matches = true;
            Assert.True(source.IsAvailable); Assert.Equal(5, checks);
            window.Dispose(); // Even a cached process success never bypasses the per-window token check.
            Assert.False(source.IsAvailable); Assert.Equal(5, checks);
        });
    }

    [Fact]
    public void A_window_source_checks_the_process_before_caching_availability()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var window = new Form();
            WindowIdentity identity = WindowIdentity.Capture(window.Handle);
            Assert.True(new WindowPipSource(identity).IsAvailable);

            // The cheap HWND/token check cannot detect a mismatched process start time.
            // The first availability query must perform the full process check, even at positive uptime.
            WindowIdentity changed = identity with { ProcessStartTicks = identity.ProcessStartTicks + 1 };
            Assert.True(changed.StillThere());
            Assert.False(changed.Matches());
            var source = new WindowPipSource(changed);
            Assert.False(source.IsAvailable);
            Assert.False(source.IsAvailable); // A failed check must not be cached as a success.
        });
    }
}

[Trait("Category", "RealWindows")]
public sealed class PipScreenViewTests
{
    private static void OnUiThread(Action<Action<int>> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test(milliseconds =>
                {
                    DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
                    while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(10); }
                });
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    private static string MainDisplay => Screen.PrimaryScreen!.DeviceName;
    private static Rectangle MainBounds => Screen.PrimaryScreen!.Bounds;

    private static Rectangle Middle(Form view) =>
        new(view.Left + view.Width / 2 - 10, view.Top + view.Height / 2 - 10, 20, 20);

    [Fact]
    public void The_picker_offers_real_windows_but_not_refused_ones()
    {
        using var target = new TargetProcess(new(200, 160, 400, 300), title: "Picker target");
        var windows = new WindowController([]);
        Assert.Contains(PipSourceList.Windows(windows.CanControl), choice => choice.Window == target.Handle);
        windows.SetExcluded(["WinScreen.TestTarget"]);
        Assert.DoesNotContain(PipSourceList.Windows(windows.CanControl), choice => choice.Window == target.Handle);
    }

    [WgcFact]
    public void A_region_view_shows_that_part_of_the_screen()
    {
        using var target = new TargetProcess(new(200, 160, 400, 300), "1EB446");
        OnUiThread(pump =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var pip = new PipWindow(new ScreenPipSource(MainDisplay, new Rectangle(250, 200, 200, 150)), windows);
            pip.ApplyPipPreferences(new PipPreferences { Backend = PipBackendPreference.Dwm });
            pip.ShowOnTop();
            pip.Location = new Point(800, 120);
            Assert.True(Desktop.WaitFor(() => pip.BackendKind == PipBackendKind.WgcHardware, 15000, () => pump(20)), pip.DiagnosticSnapshot);
            // Screen views are hidden from screen reads, so the picture can only be checked with that lifted.
            User32.SetWindowDisplayAffinity(pip.Handle, User32.WDA_NONE);
            Assert.True(Desktop.WaitFor(() => Desktop.IsNear(Desktop.ColorOnScreen(Middle(pip)), Color.FromArgb(0x1E, 0xB4, 0x46)), 4000, () => pump(20)), pip.DiagnosticSnapshot);
            Assert.InRange(pip.Width / (double)pip.Height, 1.3, 1.37);
            pip.Close();
            pump(150);
        });
    }

    [WgcFact]
    public void A_screen_view_stays_out_of_screen_capture()
    {
        using var backdrop = new TargetProcess(new(100, 100, 900, 600), "1E64C8");
        OnUiThread(pump =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(backdrop.Handle);
            var windows = new WindowController([]);
            // The region is the area the view itself sits in, the case that would otherwise be a mirror tunnel.
            // What a screen read finds at the view's spot is the window underneath, not the view.
            using var pip = new PipWindow(new ScreenPipSource(MainDisplay, new Rectangle(300, 200, 400, 300)), windows);
            pip.ShowOnTop();
            pip.Location = new Point(320, 220);
            Assert.True(Desktop.WaitFor(() => pip.BackendKind == PipBackendKind.WgcHardware, 15000, () => pump(20)), pip.DiagnosticSnapshot);
            Assert.True(Desktop.WaitFor(() => Desktop.IsNear(Desktop.ColorOnScreen(Middle(pip)), Color.FromArgb(0x1E, 0x64, 0xC8)), 4000, () => pump(20)), pip.DiagnosticSnapshot);
            Assert.True(User32.GetWindowDisplayAffinity(pip.Handle, out uint affinity));
            Assert.Equal(User32.WDA_EXCLUDEFROMCAPTURE, affinity);
            pip.SetAutoMove(true);
            pip.SetAutoMove(false);
            Assert.True(User32.GetWindowDisplayAffinity(pip.Handle, out affinity));
            Assert.Equal(User32.WDA_EXCLUDEFROMCAPTURE, affinity);
            pip.Close();
            pump(150);
        });
    }

    // 8 Dec 2026, owner: a screen view may be caught by screen sharing if the person wants, but never while it's over the
    // area it shows (it would show itself without end); a window view can be hidden from sharing, and Move away going
    // off doesn't undo that.
    [WgcFact]
    public void Each_view_can_be_hidden_from_screen_sharing_and_a_screen_view_always_is_over_its_own_area()
    {
        using var target = new TargetProcess(new(900, 450, 400, 300), "1E64C8");
        OnUiThread(pump =>
        {
            uint Affinity(nint window) => User32.GetWindowDisplayAffinity(window, out uint affinity) ? affinity : uint.MaxValue;
            var windows = new WindowController([]);
            using var region = new PipWindow(new ScreenPipSource(MainDisplay, new Rectangle(100, 100, 300, 200)), windows);
            region.ShowOnTop();
            region.Location = new Point(MainBounds.Left + 700, MainBounds.Top + 400);
            pump(100);
            Assert.True(region.HiddenFromSharing);
            Assert.Equal(User32.WDA_EXCLUDEFROMCAPTURE, Affinity(region.Handle));

            region.SetHiddenFromSharing(false);
            Assert.Null(region.HiddenFromSharingBecause);
            Assert.Equal(User32.WDA_NONE, Affinity(region.Handle));
            Assert.False(region.CurrentPreset("shown").HiddenFromSharing ?? true);

            region.Location = new Point(MainBounds.Left + 150, MainBounds.Top + 150);
            pump(100);
            Assert.NotNull(region.HiddenFromSharingBecause);
            Assert.Equal(User32.WDA_EXCLUDEFROMCAPTURE, Affinity(region.Handle));
            region.Location = new Point(MainBounds.Left + 700, MainBounds.Top + 400);
            pump(100);
            Assert.Equal(User32.WDA_NONE, Affinity(region.Handle));

            region.SetHiddenFromSharing(true);
            Assert.Equal(User32.WDA_EXCLUDEFROMCAPTURE, Affinity(region.Handle));
            Assert.Null(region.CurrentPreset("default").HiddenFromSharing);
            region.Close();

            using var view = new PipWindow(target.Handle, windows);
            view.ShowOnTop();
            pump(100);
            Assert.False(view.HiddenFromSharing);
            Assert.Equal(User32.WDA_NONE, Affinity(view.Handle));
            view.SetHiddenFromSharing(true);
            Assert.Equal(User32.WDA_EXCLUDEFROMCAPTURE, Affinity(view.Handle));
            Assert.All(view.OwnedForms.Where(part => part.IsHandleCreated), part => Assert.Equal(User32.WDA_EXCLUDEFROMCAPTURE, Affinity(part.Handle)));
            view.SetAutoMove(true);
            view.SetAutoMove(false);
            Assert.Equal(User32.WDA_EXCLUDEFROMCAPTURE, Affinity(view.Handle));
            Assert.True(view.CurrentPreset("hidden").HiddenFromSharing);
            view.SetHiddenFromSharing(false);
            Assert.Equal(User32.WDA_NONE, Affinity(view.Handle));
            view.Close();
            pump(150);
        });
    }

    // 9 Dec 2026, owner: Settings says whether new window views start hidden from screen sharing; a view's own choice in
    // Options stays its own.
    [WgcFact]
    public void Settings_can_start_window_views_hidden_from_screen_sharing()
    {
        using var target = new TargetProcess(new(900, 450, 400, 300), "1E64C8");
        OnUiThread(pump =>
        {
            uint Affinity(nint window) => User32.GetWindowDisplayAffinity(window, out uint affinity) ? affinity : uint.MaxValue;
            using var view = new PipWindow(target.Handle, new WindowController([]));
            view.ApplyViewPreferences(new PipViewPreferences { HideFromSharing = true });
            view.ShowOnTop();
            Assert.True(view.HiddenFromSharing);
            Assert.Equal(User32.WDA_EXCLUDEFROMCAPTURE, Affinity(view.Handle));
            Assert.Null(view.CurrentPreset("default").HiddenFromSharing);

            view.SetHiddenFromSharing(false);
            Assert.Equal(User32.WDA_NONE, Affinity(view.Handle));
            Assert.False(view.CurrentPreset("shown").HiddenFromSharing ?? true);
            view.ApplyViewPreferences(new PipViewPreferences { HideFromSharing = false });
            pump(100);
            Assert.False(view.HiddenFromSharing);
            Assert.Equal(User32.WDA_NONE, Affinity(view.Handle));
            view.Close();
            pump(150);
        });
    }

    [Fact]
    public void The_region_overlay_opens_from_the_picker_and_the_picker_goes_away()
    {
        OnUiThread(pump =>
        {
            Desktop.GainForegroundRights();
            using var picker = new PipSourcePicker(_ => false);
            picker.Show();
            picker.Activate();
            Assert.True(Desktop.WaitFor(() => User32.GetForegroundWindow() == picker.Handle, 2000, () => pump(20)));
            CropOverlay? overlay = null;
            picker.RegionWanted += _ =>
            {
                overlay = new CropOverlay(Screen.PrimaryScreen!.Bounds);
                overlay.ShowOnTop();
            };
            picker.AskForRegion();
            pump(150);
            Assert.NotNull(overlay);
            Assert.True(picker.IsDisposed);
            Assert.False(overlay.IsDisposed);
            Assert.Equal(overlay.Handle, User32.GetForegroundWindow());
            overlay.Close();
            pump(100);
        });
    }

    /// <summary>The overlay is dimmed, so words drawn on it let app text show through. They're solid in a box of
    /// their own instead, which doesn't take the keys or stand in the way of a drag that starts on it.</summary>
    [Fact]
    [Trait("Category", "Interactive")]
    public void The_region_overlay_words_are_solid_and_a_drag_can_start_on_them()
    {
        OnUiThread(pump =>
        {
            Desktop.GainForegroundRights();
            Rectangle work = Screen.PrimaryScreen!.WorkingArea;
            Rectangle area = new(work.Left + 100, work.Top + 100, Math.Min(900, work.Width - 200), Math.Min(560, work.Height - 200));
            var overlay = new CropOverlay(area);
            Rectangle? chosen = null;
            overlay.Chosen += part => chosen = part;
            try
            {
                overlay.ShowOnTop();
                overlay.Activate();
                Assert.True(Desktop.WaitFor(() => User32.GetForegroundWindow() == overlay.Handle, 2000, () => pump(20)));
                pump(200);

                CropOverlay.Instructions words = Assert.Single(overlay.OwnedForms.OfType<CropOverlay.Instructions>());
                Assert.True(words.Visible);
                Assert.True(area.Contains(words.Bounds), $"{words.Bounds} is outside {area}.");
                Point middle = new(words.Left + words.Width / 2, words.Top + words.Height / 2);
                Point centre = new(area.Left + area.Width / 2, area.Top + area.Height / 2);
                Assert.True(Math.Abs(middle.X - centre.X) <= 1 && Math.Abs(middle.Y - centre.Y) <= 1, $"{middle} is not the middle {centre}.");
                Assert.Equal(overlay.Handle, User32.GetForegroundWindow());
                // The box's corner, inside its padding, is its own solid colour whatever is under the overlay.
                Color corner = Desktop.ColorOnScreen(new Rectangle(words.Left + 2, words.Top + 2, 6, 6));
                Assert.True(Desktop.IsNear(corner, words.BackColor, 6), $"The box shows {corner}, not {words.BackColor}.");

                Desktop.MoveMouse(middle);
                pump(80);
                Desktop.MouseButton(true);
                pump(80);
                Assert.False(words.Visible);
                for (int step = 1; step <= 8; step++)
                {
                    Desktop.MoveMouse(new Point(middle.X + 200 * step / 8, middle.Y + 120 * step / 8));
                    pump(20);
                }
                pump(100);
                Desktop.MouseButton(false);
                Assert.True(Desktop.WaitFor(() => chosen is not null, 2000, () => pump(20)));
                Assert.InRange(chosen!.Value.Width, 195, 205);
                Assert.InRange(chosen.Value.Height, 115, 125);
                Assert.True(words.IsDisposed);
            }
            finally
            {
                if (!overlay.IsDisposed) overlay.Close();
                pump(100);
            }
        });
    }

    [Fact]
    public void A_screen_view_has_nothing_to_fall_back_on()
    {
        OnUiThread(_ =>
        {
            using var destination = new Form { ShowInTaskbar = false, Size = new Size(300, 200) };
            destination.Show();
            using var selector = new PipBackendSelector(new ScreenPipSource(MainDisplay, null), destination.Handle,
                new PipPreferences { Backend = PipBackendPreference.Dwm }, _ => throw new NotSupportedException("no capture"));
            selector.Poll(destination.ClientSize);
            selector.Poll(destination.ClientSize);
            Assert.Equal(PipSessionState.Failed, selector.State);
            Assert.True(selector.CanRetry);
        });
    }

    [Fact]
    public void A_view_of_a_missing_display_refuses_to_open()
    {
        OnUiThread(_ =>
        {
            using var pip = new PipWindow(new ScreenPipSource(@"\\.\DISPLAY_GONE", null), new WindowController([]));
            Assert.Throws<WindowOperationException>(pip.ShowOnTop);
        });
    }
}
