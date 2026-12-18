using WinScreen.Glass;
using Xunit;

namespace WinScreen.Tests;

// A part covering a control that moves is drawn over where it was, where the app says it is and as far again beyond,
// so a frame a little ahead of or behind the app's answer still has it covered.
public sealed class CoverPlacementTests
{
    [Fact]
    public void A_moving_part_covers_its_way_and_as_far_again()
    {
        var was = new Rectangle(40, 100, 200, 120);
        var now = was with { Y = 70 };
        Assert.Equal(Rectangle.FromLTRB(32, 32, 248, 228), ContentOverlay.Widened(now, was, 8));
    }

    [Fact]
    public void A_part_with_nothing_before_or_gone_out_of_sight_covers_what_is_known()
    {
        var place = new Rectangle(40, 100, 200, 120);
        Assert.Equal(Rectangle.Inflate(place, 4, 4), ContentOverlay.Widened(place, null, 4));
        Assert.Equal(Rectangle.Inflate(place, 4, 4), ContentOverlay.Widened(place, Rectangle.Empty, 4));
        Assert.Equal(Rectangle.Inflate(place, 4, 4), ContentOverlay.Widened(Rectangle.Empty, place, 4));
        Assert.Equal(Rectangle.Empty, ContentOverlay.Widened(Rectangle.Empty, null, 4));
    }
}
