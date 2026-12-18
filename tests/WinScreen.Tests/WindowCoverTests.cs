using WinScreen.Glass;
using WinScreen.Native;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

// Covers on a window (Glass's overlay, with or without a look) and on the screen. The window shows black and white
// stripes 21 pixels wide: covered, the middle of a stripe turns grey; uncovered it is black or white.
[Trait("Category", "RealWindows")]
public sealed class WindowCoverTests
{
    private static readonly Rectangle Spot = new(300, 220, 420, 300);
    private static readonly string Stripes = string.Join(",", Enumerable.Repeat("000000,FFFFFF", 10));

    private static void Pump(Func<bool> until, int milliseconds = 3000)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < end && !until())
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }

    // The middle of the stripe nearest to (x, y) in the window's client area, in screen pixels: a 3 by 3 square.
    private static Rectangle StripeAt(nint window, int x, int y)
    {
        Assert.True(User32.GetClientRect(window, out Rect client));
        var corner = new NativePoint();
        Assert.True(User32.ClientToScreen(window, ref corner));
        int width = (client.Right - client.Left) / 20;
        int stripe = Math.Clamp(x / width, 0, 19);
        return new Rectangle(corner.X + stripe * width + width / 2 - 1, corner.Y + y - 1, 3, 3);
    }

    private static bool Grey(Color color) => color.R is > 40 and < 215 && color.G is > 40 and < 215;

    private static bool Plain(Color color) => color.R is < 25 or > 230;

    [GraphicsCardFact]
    public void A_covered_window_is_blurred_follows_its_window_and_lets_a_window_in_front_show()
    {
        using var target = new TargetProcess(Spot, Stripes);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            using var covers = new WindowCovers(effects);
            try
            {
                covers.TurnOn(target.Handle);
                Assert.True(covers.Has(target.Handle));
                Assert.NotEqual(0, covers.OverlayOf(target.Handle));
                Color Middle() => Desktop.ColorOnScreen(StripeAt(target.Handle, 210, 150));
                Pump(() => Grey(Middle()));
                Assert.True(Grey(Middle()), $"{Middle()} under the cover");

                // Moved, the cover goes with it.
                User32.SetWindowPos(target.Handle, 0, Spot.X + 140, Spot.Y + 40, 0, 0, User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
                Pump(() => Grey(Middle()));
                Assert.True(Grey(Middle()), $"{Middle()} under the cover after a move");

                // A window brought in front stays in front of the cover.
                using (var front = new TargetProcess(new Rectangle(Spot.X + 200, Spot.Y + 100, 300, 200), "1E64C8"))
                {
                    Desktop.Activate(front.Handle);
                    Color blue = Color.FromArgb(0x1E, 0x64, 0xC8);
                    Rectangle over = new(Spot.X + 340, Spot.Y + 190, 6, 6);
                    Pump(() => Desktop.IsNear(Desktop.ColorOnScreen(over), blue, 12));
                    Assert.True(Desktop.IsNear(Desktop.ColorOnScreen(over), blue, 12), $"{Desktop.ColorOnScreen(over)} rather than the window in front");
                }

                covers.TurnOff(target.Handle);
                Pump(() => Plain(Middle()));
                Assert.True(Plain(Middle()), $"{Middle()} after the cover went");
                Assert.Equal(0, covers.OverlayOf(target.Handle));
            }
            finally
            {
                covers.TurnAllOff();
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // Covers are a layer over Dark and Glass: a look coming or going keeps them, and the window never shows unblurred
    // in between.
    [GraphicsCardTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_cover_stays_through_a_look_coming_and_going(bool dark)
    {
        ContentLook look = dark ? ContentLook.Dark : ContentLook.Glass;
        using var target = new TargetProcess(Spot, Stripes);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            using var covers = new WindowCovers(effects);
            try
            {
                covers.TurnOn(target.Handle);
                Color Middle() => Desktop.ColorOnScreen(StripeAt(target.Handle, 210, 150));
                Pump(() => Grey(Middle()));
                Assert.True(effects.Toggle(target.Handle, look));
                Assert.Equal(0, covers.OverlayOf(target.Handle)); // The look's overlay has them now.
                int open = 0;
                Pump(() => { if (Plain(Middle())) open++; return false; }, 1500);
                Assert.True(Grey(Middle()), $"{Middle()} under the cover with {look}");
                effects.TurnOff(target.Handle);
                Assert.NotEqual(0, covers.OverlayOf(target.Handle));
                Assert.True(windows.IsDrawnByEffect(target.Handle), "The window was shown again as the look went.");
                Pump(() => { if (Plain(Middle())) open++; return false; }, 1500);
                Assert.True(Grey(Middle()), $"{Middle()} under the cover after {look} went");
                Assert.True(open == 0, $"The window showed unblurred {open} times");
            }
            finally
            {
                covers.TurnAllOff();
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // 18 Dec 2026, owner: Cover window showed the window for a moment. The cover now draws the window and hides it
    // underneath, as Dark and Glass do. Each step runs without letting the cover's overlay follow (no messages are
    // handled on this thread), as on a busy PC: what shows there is what's behind the window, never the window itself.
    [GraphicsCardFact]
    public void A_covered_window_never_shows_when_it_is_raised_moved_or_restored()
    {
        using var behind = new TargetProcess(new Rectangle(Spot.X - 60, Spot.Y - 60, 1160, 440), "C86432");
        using var target = new TargetProcess(Spot, Stripes);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            using var covers = new WindowCovers(effects);
            try
            {
                covers.TurnOn(target.Handle);
                Color Middle() => Desktop.ColorOnScreen(StripeAt(target.Handle, 210, 150));
                Pump(() => Grey(Middle()) && windows.IsDrawnByEffect(target.Handle));
                Assert.True(Grey(Middle()), $"{Middle()} under the cover");
                Assert.True(windows.IsDrawnByEffect(target.Handle), "The window isn't hidden under its cover.");

                Desktop.Activate(behind.Handle);
                Pump(() => !Grey(Middle()), 1000);
                Desktop.Activate(target.Handle);
                Thread.Sleep(100);
                Assert.False(Plain(Middle()), $"{Middle()}: the window showed as it came in front");
                Pump(() => Grey(Middle()));
                Assert.True(Grey(Middle()), $"{Middle()} under the cover in front");

                User32.SetWindowPos(target.Handle, 0, Spot.X + 520, Spot.Y, 0, 0, User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
                Thread.Sleep(100);
                Assert.False(Plain(Middle()), $"{Middle()}: the window showed where it moved");
                Pump(() => Grey(Middle()));
                Assert.True(Grey(Middle()), $"{Middle()} under the cover after the move");

                User32.ShowWindow(target.Handle, User32.SW_MINIMIZE);
                Pump(() => User32.IsIconic(target.Handle) && covers.OverlayOf(target.Handle) is var overlay && !User32.IsWindowVisible(overlay), 2000);
                User32.ShowWindow(target.Handle, User32.SW_RESTORE);
                Thread.Sleep(500);
                Assert.False(Plain(Middle()), $"{Middle()}: the window showed as it was restored");
                Pump(() => Grey(Middle()));
                Assert.True(Grey(Middle()), $"{Middle()} under the cover after the restore");

                covers.TurnOff(target.Handle);
                Assert.False(windows.IsHidden(target.Handle));
                Pump(() => Plain(Middle()));
                Assert.True(Plain(Middle()), $"{Middle()} after the cover went");
            }
            finally
            {
                covers.TurnAllOff();
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // 18 Dec 2026, owner: a covered maximized Chrome, restored with its title bar button, went to the right edge of the
    // screen, where a view keeps its original. Restored, it goes where it was before it was maximized, after a view had
    // it too.
    [GraphicsCardTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_covered_maximized_window_restored_goes_back_where_it_was(bool viewedFirst)
    {
        using var target = new TargetProcess(Spot, Stripes);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            Rectangle home = Desktop.BoundsOf(target.Handle);
            User32.ShowWindow(target.Handle, 3); // SW_MAXIMIZE
            Pump(() => User32.IsZoomed(target.Handle), 2000);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            using var covers = new WindowCovers(effects);
            try
            {
                if (viewedFirst)
                {
                    var view = new object();
                    windows.HideOwned(target.Handle, view);
                    windows.Park(target.Handle);
                    windows.Repark(target.Handle);
                    windows.ShowOwned(target.Handle, view);
                    Assert.True(User32.IsZoomed(target.Handle), "Not maximized again after the view.");
                }
                covers.TurnOn(target.Handle);
                Pump(() => windows.IsDrawnByEffect(target.Handle));
                Assert.True(windows.IsDrawnByEffect(target.Handle), "The window isn't hidden under its cover.");
                User32.PostMessage(target.Handle, 0x0112 /* WM_SYSCOMMAND */, 0xF120 /* SC_RESTORE */, 0);
                Pump(() => !User32.IsZoomed(target.Handle), 2000);
                Pump(() => false, 500);
                Assert.False(User32.IsZoomed(target.Handle));
                Assert.Equal(home, Desktop.BoundsOf(target.Handle));
            }
            finally
            {
                covers.TurnAllOff();
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // The same with Chrome, restored with its own title bar button.
    [GraphicsCardTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_covered_maximized_browser_restored_with_its_button_goes_back_where_it_was(bool viewedFirst)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "chrome-win64", "chrome.exe");
        if (!File.Exists(path)) { Skipped.Because("Chrome for Testing isn't in the test output."); return; }
        var (browser, window, root) = BrowserInputTests.Open("<!doctype html><title>Covered</title><body style='background:#ddd'>", "Covered", app: false, path);
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                Desktop.GainForegroundRights();
                Desktop.Activate(window);
                if (User32.IsZoomed(window)) User32.ShowWindow(window, User32.SW_RESTORE); // Chrome can open maximized.
                Pump(() => !User32.IsZoomed(window), 2000);
                Pump(() => false, 500);
                Rectangle home = Desktop.BoundsOf(window);
                User32.ShowWindow(window, 3); // SW_MAXIMIZE
                Pump(() => User32.IsZoomed(window), 2000);
                Pump(() => false, 800);
                var windows = new WindowController([]);
                using var effects = new ContentEffects(windows);
                using var covers = new WindowCovers(effects);
                try
                {
                    if (viewedFirst)
                    {
                        var view = new object();
                        windows.HideOwned(window, view);
                        windows.Park(window);
                        windows.Repark(window);
                        Pump(() => false, 500);
                        windows.ShowOwned(window, view);
                        Pump(() => false, 800);
                        Assert.True(User32.IsZoomed(window), "Not maximized again after the view.");
                    }
                    covers.TurnOn(window);
                    Pump(() => windows.IsDrawnByEffect(window));
                    Assert.True(windows.IsDrawnByEffect(window), "The window isn't hidden under its cover.");
                    Pump(() => false, 500);
                    BrowserAccessibility.Control restore = BrowserAccessibility.Read(window)
                        .First(c => c.Type == 50000 && c.Name.Contains("Restore", StringComparison.OrdinalIgnoreCase));
                    Desktop.ClickOn(new Point(restore.Bounds.Left + restore.Bounds.Width / 2, restore.Bounds.Top + restore.Bounds.Height / 2), window);
                    Pump(() => !User32.IsZoomed(window), 3000);
                    Pump(() => false, 800);
                    Assert.False(User32.IsZoomed(window), "Still maximized after its Restore button.");
                    Rectangle now = Desktop.BoundsOf(window);
                    Assert.True(Math.Abs(now.X - home.X) <= 8 && Math.Abs(now.Y - home.Y) <= 8 && Math.Abs(now.Width - home.Width) <= 16,
                        $"Restored to {now}, was {home} before it was maximized.");
                }
                finally
                {
                    covers.TurnAllOff();
                    effects.TurnAllOff();
                    windows.RestoreAll();
                }
            });
        }
        finally { BrowserInputTests.Close(browser, root); }
    }

    // A view taking a covered window that can't hide it its way (one filling the display) leaves it shown: the cover takes
    // it back. Shown for the click watch (it stopped taking clicks while hidden), it stays shown, blurred over.
    [GraphicsCardFact]
    public void A_cover_takes_its_window_back_from_one_that_couldn_t_hide_it_and_leaves_it_shown_for_clicks()
    {
        using var target = new TargetProcess(Spot, Stripes);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            using var covers = new WindowCovers(effects);
            try
            {
                covers.TurnOn(target.Handle);
                Color Middle() => Desktop.ColorOnScreen(StripeAt(target.Handle, 210, 150));
                Pump(() => Grey(Middle()) && windows.IsDrawnByEffect(target.Handle));
                Assert.True(windows.IsDrawnByEffect(target.Handle), "The window isn't hidden under its cover.");
                Assert.True(windows.ToggleBorderless(target.Handle, fill: true));
                Pump(() => Grey(Middle()));

                Assert.Throws<WindowOperationException>(() => windows.HideOwned(target.Handle, new object()));
                Pump(() => windows.IsDrawnByEffect(target.Handle) && Grey(Middle()));
                Assert.True(windows.IsDrawnByEffect(target.Handle), "The cover didn't take its window back.");
                Assert.True(Grey(Middle()), $"{Middle()} under the cover taken back");

                Assert.Contains(covers.Hiding, item => item.Window == target.Handle);
                covers.ShowForPresses(target.Handle);
                Assert.False(windows.IsHidden(target.Handle));
                Pump(() => windows.IsHidden(target.Handle), 600);
                Assert.False(windows.IsHidden(target.Handle), "Hidden again after it was shown for clicks.");
                Assert.True(Grey(Middle()), $"{Middle()} under the cover over the shown window");
            }
            finally
            {
                covers.TurnAllOff();
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // 18 Dec 2026, owner: a covered part lagged behind a scrolling page and showed what it covered. A part marked on a
    // control is placed for each frame before it shows, and drawn wider while the control moves. The control is black
    // and white stripes 10 pixels wide; unblurred, the middle of a black stripe is black.
    [GraphicsCardFact]
    public void A_part_covering_a_control_stays_on_it_as_the_page_scrolls()
    {
        using var target = new TargetProcess(Spot, "FFFFFF");
        target.AddScrollingPage("stripes");
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        Rectangle? found = null;
        Assert.True(Desktop.WaitFor(() =>
            (found = ElementFinder.Find(target.Handle, new Point(bounds.Left + 140, bounds.Top + 120)))?.Size == new Size(200, 120), 3000),
            $"The picture control wasn't found: {found?.ToString() ?? "no answer"}.");
        Rectangle picture = found!.Value;
        Assert.True(WindowInfo.TryGetFrameBounds(target.Handle, out Rectangle frame, out _));
        float scale = User32.GetDpiForWindow(target.Handle) / 96f;
        var part = new Rectangle(picture.Location - (Size)frame.Location, picture.Size);
        KeptArea area = KeptAreaFollower.Described(KeptArea.Of(part, frame.Size, scale), target.Handle, picture);
        Assert.True(area.Follows, "The picture wasn't found as a control.");
        // The middle of the fifth black stripe, fromTop pixels down the picture as it was at first.
        Rectangle Black(int fromTop) => new(picture.Left + 4 * 20 + 4, picture.Top + fromTop - 1, 3, 3);
        static bool Open(Color color) => color.R < 25 && color.G < 25;
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            using var covers = new WindowCovers(effects);
            try
            {
                covers.SetParts(_ => [area]);
                covers.TurnOn(target.Handle, CoverMode.Parts);
                Pump(() => Grey(Desktop.ColorOnScreen(Black(60))) && windows.IsDrawnByEffect(target.Handle));
                Assert.True(Grey(Desktop.ColorOnScreen(Black(60))), $"{Desktop.ColorOnScreen(Black(60))} on the covered picture");

                // Each scroll brings part of the picture where the page was: watched there for a while.
                int open = 0;
                void Watch(Rectangle spot)
                {
                    DateTime end = DateTime.UtcNow.AddMilliseconds(800);
                    while (DateTime.UtcNow < end)
                    {
                        if (Open(Desktop.ColorOnScreen(spot))) open++;
                        Application.DoEvents();
                        Thread.Sleep(4);
                    }
                    Assert.True(Grey(Desktop.ColorOnScreen(spot)), $"{Desktop.ColorOnScreen(spot)} on the picture after it scrolled");
                }
                target.ScrollPageTo(50);
                Watch(Black(-20)); // The picture's top, 50 pixels up: page before.
                target.ScrollPageTo(0);
                Watch(Black(100)); // Its bottom, back where it was: page while scrolled.
                target.ScrollPageTo(40);
                Watch(Black(-10));
                Assert.True(open == 0, $"The picture showed unblurred {open} times as the page scrolled");
            }
            finally
            {
                covers.TurnAllOff();
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // 17 Dec 2026, owner: Cover parts, then Cover window, left the window uncovered (one state for both). Now the one
    // chosen last replaces the other.
    [GraphicsCardFact]
    public void Only_the_marked_part_of_a_window_is_covered_and_cover_window_covers_it_whole_instead()
    {
        using var target = new TargetProcess(Spot, Stripes);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            using var covers = new WindowCovers(effects);
            try
            {
                Assert.True(WindowInfo.TryGetFrameBounds(target.Handle, out Rectangle frame, out _));
                float scale = User32.GetDpiForWindow(target.Handle) / 96f;
                KeptArea left = KeptArea.Of(new Rectangle(0, 0, frame.Width / 2, frame.Height), frame.Size, scale);
                covers.SetParts(_ => [left]);
                covers.TurnOn(target.Handle, CoverMode.Parts);
                Color Left() => Desktop.ColorOnScreen(StripeAt(target.Handle, frame.Width / 4, 150));
                Color Right() => Desktop.ColorOnScreen(StripeAt(target.Handle, frame.Width * 3 / 4, 150));
                Pump(() => Grey(Left()));
                Assert.True(Grey(Left()), $"{Left()} in the covered part");
                Assert.True(Plain(Right()), $"{Right()} outside it");

                Assert.True(covers.Toggle(target.Handle)); // Cover window
                Assert.True(covers.Has(target.Handle, CoverMode.Whole));
                Pump(() => Grey(Right()));
                Assert.True(Grey(Left()) && Grey(Right()), $"{Left()} {Right()} covered whole");

                Assert.False(covers.Toggle(target.Handle));
                Assert.False(covers.Has(target.Handle));
                Pump(() => Plain(Left()));
                Assert.True(Plain(Left()) && Plain(Right()), $"{Left()} {Right()} uncovered");

                covers.TurnOn(target.Handle, CoverMode.Parts);
                covers.SetParts(_ => []); // The app's parts removed in Settings.
                Assert.False(covers.Has(target.Handle));
                covers.TurnOn(target.Handle, CoverMode.Parts);
                Assert.False(covers.Has(target.Handle));
            }
            finally
            {
                covers.TurnAllOff();
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    [Fact]
    public void A_view_can_t_have_a_window_cover()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var own = new Form { ShowInTaskbar = false, Bounds = new Rectangle(-2000, -2000, 200, 200) };
            own.Show();
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            using var covers = new WindowCovers(effects);
            Assert.Throws<WindowOperationException>(() => covers.TurnOn(own.Handle));
            Assert.False(covers.Has(own.Handle));
        });
    }

    [Fact]
    public void Screen_covers_and_the_privacy_screen_blur_what_was_there_and_go_when_asked()
    {
        using var target = new TargetProcess(Spot, Stripes);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            Pump(() => false, 300);
            using var screen = new ScreenCovers();
            Color Middle() => Desktop.ColorOnScreen(StripeAt(target.Handle, 210, 150));
            Assert.True(Plain(Middle()));
            // Windows makes a window always on top only for the program in front, as WinScreen is after the tray menu,
            // its shortcut or the cover editor: so is this one, through a small window of its own away from the target.
            using var own = new Form { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                Bounds = new Rectangle(Spot.Right + 40, Spot.Bottom + 40, 40, 40) };
            own.Show();
            Desktop.Activate(own.Handle);
            screen.Add(Spot);
            Pump(() => Grey(Middle()), 1000);
            Assert.True(Grey(Middle()), $"{Middle()} under the screen cover");
            Assert.Equal(1, screen.Count);
            screen.RemoveAll();
            Pump(() => Plain(Middle()), 1000);
            Assert.True(Plain(Middle()), $"{Middle()} after the screen cover went");

            Assert.True(screen.TogglePrivacy());
            Pump(() => Grey(Middle()), 1000);
            Assert.True(Grey(Middle()), $"{Middle()} under the privacy screen");
            Assert.False(screen.TogglePrivacy());
            Pump(() => Plain(Middle()), 1000);
            Assert.True(Plain(Middle()), $"{Middle()} after the privacy screen went");
        });
    }
}
