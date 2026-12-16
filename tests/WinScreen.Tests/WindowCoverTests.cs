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
