using WinScreen.Localization;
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
