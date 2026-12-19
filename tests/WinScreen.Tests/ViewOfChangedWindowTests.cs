using WinScreen.Glass;
using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

// A view of a window WinScreen changed. Owner, 19 Dec: a cropped window's view showed the whole window, black where the
// crop cut away; a rolled-up one's only its title bar; a covered one, hidden on the side strip as browsers are, left
// a two-pixel blurred line at the screen's edge. And a window's cover, shown in its view, could only be taken away
// from the window's menu.
[Trait("Category", "RealWindows")]
public sealed class ViewOfChangedWindowTests
{
    private static readonly Rectangle Spot = new(300, 220, 420, 300);
    private static readonly Rectangle Part = new(20, 20, 200, 150);
    private static readonly Color Red = Color.FromArgb(0xC8, 0x1E, 0x1E);
    private static readonly Color Orange = Color.FromArgb(0xC8, 0x64, 0x32);
    private static readonly string Stripes = string.Join(",", Enumerable.Repeat("000000,FFFFFF", 10));

    private static bool Pump(Func<bool> until, int milliseconds = 4000)
    {
        long end = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < end && !until()) { Application.DoEvents(); Thread.Sleep(10); }
        return until();
    }

    private static void Wait(int milliseconds) => Pump(() => false, milliseconds);

    private static PipWindow OpenView(nint window, WindowController windows, WindowCovers? covers = null)
    {
        var pip = new PipWindow(window, windows);
        if (covers is not null)
        {
            pip.WindowCoversOf = covers.PlacesOf;
            pip.WindowCovered = covers.Has;
            pip.WindowCoveredWhole = w => covers.Has(w, CoverMode.Whole);
            pip.CoverWindow = w => covers.Toggle(w);
            pip.UncoverWindow = covers.TurnOff;
        }
        pip.ApplyPipPreferences(new() { Backend = PipBackendPreference.Wgc });
        pip.ShowOnTop();
        pip.Location = new(900, 150);
        Assert.True(Pump(() => pip.BackendKind != PipBackendKind.DwmThumbnail, 15000), pip.DiagnosticSnapshot);
        return pip;
    }

    private static double Shape(Control view) => (double)view.ClientSize.Width / view.ClientSize.Height;

    private static Rectangle At(PipWindow view, double x, double y) =>
        view.RectangleToScreen(new Rectangle((int)(view.ClientSize.Width * x), (int)(view.ClientSize.Height * y), 3, 3));

    // Its view keeps to the part, hidden or not; hidden, it is parked whole (the strip left on screen is what the
    // pointer finds) and cropped again when it comes back.
    [WgcTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_cropped_window_s_view_shows_only_the_part_it_keeps(bool hidden)
    {
        using var target = new TargetProcess(Spot, "C81E1E,1E64C8");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            PipWindow? pip = null;
            try
            {
                windows.Crop(target.Handle, Part);
                pip = OpenView(target.Handle, windows);
                if (hidden) pip.HideOriginalByDefault();
                double wanted = (double)Part.Width / Part.Height;
                Assert.True(Pump(() => Math.Abs(Shape(pip) - wanted) < 0.05), $"The view is {pip.ClientSize}, not the part's shape.");
                Assert.True(Pump(() => Desktop.IsNear(Desktop.ColorOnScreen(At(pip, 0.5, 0.8)), Red)),
                    $"{Desktop.ColorOnScreen(At(pip, 0.5, 0.8))} low in the view, rather than the part kept");
                Assert.Equal(hidden, windows.IsHidden(target.Handle));
                if (hidden) Assert.Null(WindowInfo.ShapeOf(target.Handle));
                Assert.Equal(Part, windows.CropOf(target.Handle));

                pip.Close();
                Wait(500);
                Assert.Equal(Part, WindowInfo.ShapeOf(target.Handle));
                Assert.True(windows.IsCropped(target.Handle));
                Assert.Equal(Spot, Desktop.BoundsOf(target.Handle));
            }
            finally
            {
                if (pip is { IsDisposed: false }) pip.Close();
                Wait(200);
                windows.RestoreAll();
            }
        });
    }

    [WgcFact]
    public void A_view_follows_its_window_being_cropped_and_uncropped()
    {
        using var target = new TargetProcess(Spot, "C81E1E,1E64C8");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            PipWindow? pip = null;
            try
            {
                pip = OpenView(target.Handle, windows);
                double whole = (double)Spot.Width / Spot.Height;
                Assert.True(Pump(() => Math.Abs(Shape(pip) - whole) < 0.05), $"The view is {pip.ClientSize} before the crop.");
                windows.Crop(target.Handle, Part);
                Assert.True(Pump(() => Math.Abs(Shape(pip) - (double)Part.Width / Part.Height) < 0.05), $"The view is {pip.ClientSize} once cropped.");
                windows.RemoveCrop(target.Handle);
                Assert.True(Pump(() => Math.Abs(Shape(pip) - whole) < 0.05), $"The view is {pip.ClientSize} once uncropped.");
            }
            finally
            {
                pip?.Close();
                Wait(200);
                windows.RestoreAll();
            }
        });
    }

    [WgcFact]
    public void A_rolled_up_window_is_whole_in_its_view_and_rolled_up_again_after()
    {
        using var host = new TargetProcess(new Rectangle(1200, 700, 200, 150), "C86432");
        nint plain = host.CreatePlainWindow(Spot, framed: true);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            User32.ShowWindow(plain, User32.SW_RESTORE);
            User32.SetWindowPos(plain, 0, Spot.X, Spot.Y, Spot.Width, Spot.Height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
            Desktop.Activate(plain);
            var windows = new WindowController([]);
            PipWindow? pip = null;
            try
            {
                Assert.True(windows.ToggleRollUp(plain));
                int rolled = Desktop.BoundsOf(plain).Height;
                pip = OpenView(plain, windows);
                pip.HideOriginalByDefault();
                Assert.True(Pump(() => pip.ClientSize.Height > pip.ClientSize.Width / 2), $"The view is {pip.ClientSize}: the title bar alone.");
                Assert.False(windows.IsRolledUp(plain));

                pip.Close();
                Wait(500);
                Assert.True(windows.IsRolledUp(plain), "Not rolled up again once the view closed.");
                Assert.Equal(rolled, Desktop.BoundsOf(plain).Height);
                Assert.Equal(Spot.Location, Desktop.BoundsOf(plain).Location);
            }
            finally
            {
                if (pip is { IsDisposed: false }) pip.Close();
                Wait(200);
                windows.RestoreAll();
            }
        });
    }

    // The view blurs the covers, so the cover's own overlay leaves the hidden window alone and takes it back after.
    [WgcFact]
    public void A_covered_window_hidden_on_the_side_shows_nothing_at_the_screen_s_edge()
    {
        Rectangle screen = Screen.PrimaryScreen!.Bounds;
        using var edge = new TargetProcess(new Rectangle(screen.Right - 120, screen.Top + 100, 120, 400), "C86432", "Edge");
        using var target = new TargetProcess(Spot, Stripes);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            using var covers = new WindowCovers(effects);
            PipWindow? pip = null;
            try
            {
                covers.TurnOn(target.Handle);
                Wait(800);
                pip = OpenView(target.Handle, windows, covers);
                pip.HideOriginalByDefault();
                Wait(300);
                windows.SetParkedHoverSurface(target.Handle, true); // As a browser is parked.
                var strip = new Rectangle(screen.Right - 2, screen.Top + 250, 2, 2);
                Assert.True(Desktop.BoundsOf(target.Handle).IntersectsWith(strip), $"Parked at {Desktop.BoundsOf(target.Handle)}, not by the strip.");
                Assert.True(Pump(() => Desktop.IsNear(Desktop.ColorOnScreen(strip), Orange)), $"{Desktop.ColorOnScreen(strip)} at the screen's edge");
                Wait(500);
                Assert.True(Desktop.IsNear(Desktop.ColorOnScreen(strip), Orange), $"{Desktop.ColorOnScreen(strip)} at the screen's edge, later");
                Color inView = Desktop.ColorOnScreen(At(pip, 0.5, 0.5));
                Assert.True(inView.R is > 60 and < 200, $"{inView} in the view rather than the blur");

                pip.Close();
                Wait(800);
                Rectangle whole = Desktop.BoundsOf(target.Handle);
                Assert.Equal(Spot, whole);
                Assert.True(windows.IsHidden(target.Handle), "The cover didn't take the window back.");
                Assert.True(Pump(() => Desktop.ColorOnScreen(new Rectangle(whole.Left + 100, whole.Top + 80, 3, 3)) is { R: > 60 and < 200 }),
                    $"{Desktop.ColorOnScreen(new Rectangle(whole.Left + 100, whole.Top + 80, 3, 3))} on the window once the view closed");
            }
            finally
            {
                if (pip is { IsDisposed: false }) pip.Close();
                Wait(200);
                covers.TurnAllOff();
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // Owner, 19 Dec: a view of a covered Chrome showed 60 frames a second on a 144 Hz display (not seen here: 141 with
    // Chrome and with this window, before and after the cover's overlay stood aside).
    [WgcTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_covered_window_s_view_keeps_up_with_its_display(bool hidden)
    {
        using var target = new TargetProcess(Spot, "E8E8E8");
        int hz = PipDisplay.RefreshKnown(target.Handle).Result;
        if (hz < 100) { Skipped.Because($"The display refreshes {hz} times a second."); return; }
        if (!WgcInterop.CaptureGapSupported) { Skipped.Because("Capture can't be asked for more frames on this Windows."); return; }
        target.Animate(hz);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            using var covers = new WindowCovers(effects);
            PipWindow? pip = null;
            try
            {
                covers.TurnOn(target.Handle);
                Wait(800);
                pip = OpenView(target.Handle, windows, covers);
                if (hidden) pip.HideOriginalByDefault();
                Wait(4000);
                var shown = System.Text.RegularExpressions.Regex.Match(pip.DiagnosticSnapshot, @"presented FPS: [\d.]+/[\d.]+/([\d.]+)");
                Assert.True(shown.Success, pip.DiagnosticSnapshot);
                double rate = double.Parse(shown.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                Assert.True(rate > hz * 0.75, $"{rate:0} frames a second on a {hz} Hz display: {pip.DiagnosticSnapshot}");
            }
            finally
            {
                if (pip is { IsDisposed: false }) pip.Close();
                Wait(200);
                covers.TurnAllOff();
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    [WgcFact]
    public void A_window_s_cover_is_turned_off_and_on_from_its_view()
    {
        using var target = new TargetProcess(Spot, Stripes);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            using var covers = new WindowCovers(effects);
            PipWindow? pip = null;
            try
            {
                covers.TurnOn(target.Handle);
                Wait(800);
                pip = OpenView(target.Handle, windows, covers);
                pip.HideOriginalByDefault();
                Wait(300);
                pip.RemoveAllCovers();
                Assert.False(covers.Has(target.Handle));
                Assert.True(Pump(() => Desktop.ColorOnScreen(At(pip, 0.5, 0.5)) is var c && (c.R < 40 || c.R > 215)),
                    $"{Desktop.ColorOnScreen(At(pip, 0.5, 0.5))} in the view once uncovered, rather than the stripes");

                pip.CoverWindow!(target.Handle);
                Assert.True(covers.Has(target.Handle, CoverMode.Whole));
                Assert.True(Pump(() => Desktop.ColorOnScreen(At(pip, 0.5, 0.5)) is { R: > 60 and < 200 }),
                    $"{Desktop.ColorOnScreen(At(pip, 0.5, 0.5))} in the view once covered again");
                Assert.True(windows.IsConcealedBy(target.Handle, pip), "Covering it from the view showed the window.");
            }
            finally
            {
                if (pip is { IsDisposed: false }) pip.Close();
                Wait(200);
                covers.TurnAllOff();
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }
}
