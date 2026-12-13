using System.Diagnostics;
using WinScreen.Localization;
using WinScreen.Native;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

/// <summary>
/// The 250 ms watch lists the pinned windows, then shows a border for each. A pinned window that closed in between
/// made the border throw, and the unhandled exception ended WinScreen. A handle that no longer names a window stands
/// for it here.
/// </summary>
public sealed class PinBordersTests
{
    [Fact]
    public void A_window_that_closed_before_its_border_was_made_gets_none()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            var gone = new Form();
            nint handle = gone.Handle;
            gone.Dispose();
            using var borders = new PinBorders();
            borders.Show([handle]);
            borders.Show([]);
        });
    }
}

[Trait("Category", "RealWindows")]
public sealed class PinBorderFollowTests
{
    // Dragged, a pinned window's border trailed it by up to a 33 ms timer tick. Each move here gives the border 10 ms,
    // which the timer alone meets about a third of the time.
    [Fact]
    public void A_border_moves_with_its_window_without_waiting_for_the_timer()
    {
        using var target = new TargetProcess(new Rectangle(300, 220, 420, 300), "E8E8E8");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var borders = new PinBorders();
            borders.Show([target.Handle]);
            Assert.NotNull(borders.BoundsOf(target.Handle));
            int kept = 0;
            for (int step = 1; step <= 10; step++)
            {
                User32.SetWindowPos(target.Handle, 0, 300 + step * 7, 220 + step * 5, 0, 0,
                    User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
                Assert.True(WindowInfo.TryGetVisibleBounds(target.Handle, out Rectangle moved));
                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 10 && borders.BoundsOf(target.Handle) != moved)
                {
                    Application.DoEvents();
                    Thread.Yield();
                }
                if (borders.BoundsOf(target.Handle) == moved) kept++;
                clock.Restart();
                while (clock.ElapsedMilliseconds < 50) Application.DoEvents();
            }
            Assert.True(kept >= 9, $"The border was there within 10 ms after {kept} of 10 moves.");
        });
    }
}
