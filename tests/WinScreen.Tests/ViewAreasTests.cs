using WinScreen.Pip;
using WinScreen.Settings;
using Xunit;

namespace WinScreen.Tests;

// 8 Dec 2026, owner: several parts of one window in one view, side by side.
public sealed class ViewAreasTests
{
    [Fact]
    public void Parts_go_in_a_row_or_a_column_whichever_is_closer_to_square()
    {
        (Size whole, Rectangle[] places) = ViewAreas.Layout([new Size(80, 280), new Size(60, 200)]);
        Assert.Equal(new Size(80 + ViewAreas.Gap + 60, 280), whole);
        Assert.Equal(new Rectangle(0, 0, 80, 280), places[0]);
        Assert.Equal(new Rectangle(80 + ViewAreas.Gap, 40, 60, 200), places[1]);

        (whole, places) = ViewAreas.Layout([new Size(800, 100), new Size(600, 120)]);
        Assert.Equal(new Size(800, 100 + ViewAreas.Gap + 120), whole);
        Assert.Equal(new Rectangle(100, 100 + ViewAreas.Gap, 600, 120), places[1]);
    }

    [Fact]
    public void In_a_view_the_parts_keep_one_scale_and_their_shapes()
    {
        Rectangle[] places = ViewAreas.Places([new Size(80, 280), new Size(80, 280)], new Rectangle(10, 20, 336, 560));
        Assert.Equal(new Rectangle(10, 20, 160, 560), places[0]);
        Assert.Equal(new Rectangle(186, 20, 160, 560), places[1]);
        // A destination of another shape: centered, nothing past it.
        places = ViewAreas.Places([new Size(80, 280), new Size(80, 280)], new Rectangle(0, 0, 400, 280));
        Assert.All(places, place => Assert.True(new Rectangle(0, 0, 400, 280).Contains(place), place.ToString()));
        Assert.Equal(places[0].Size, places[1].Size);
        Assert.Empty(ViewAreas.Places([], new Rectangle(0, 0, 10, 10)));
    }

    [Fact]
    public void A_picture_of_the_parts_has_them_side_by_side_with_black_between()
    {
        using var red = new Bitmap(20, 30);
        using var blue = new Bitmap(10, 30);
        using (Graphics g = Graphics.FromImage(red)) g.Clear(Color.Red);
        using (Graphics g = Graphics.FromImage(blue)) g.Clear(Color.Blue);
        using Bitmap both = ViewAreas.Compose([red, blue]);
        Assert.Equal(new Size(20 + ViewAreas.Gap + 10, 30), both.Size);
        Assert.Equal(Color.Red.ToArgb(), both.GetPixel(5, 15).ToArgb());
        Assert.Equal(Color.Black.ToArgb(), both.GetPixel(20 + ViewAreas.Gap / 2, 15).ToArgb());
        Assert.Equal(Color.Blue.ToArgb(), both.GetPixel(20 + ViewAreas.Gap + 5, 15).ToArgb());
    }

    [Fact]
    public void A_preset_keeps_up_to_three_more_parts()
    {
        var share = new PipCropShares(0.1, 0.1, 0.2, 0.2);
        PipPreset preset = new PipPreset { Name = "areas", Areas = [share, share, share, share, new PipCropShares(0.9, 0.9, 0.5, 0.5)] }.Validated()!;
        Assert.Equal(ViewAreas.Most - 1, preset.Areas!.Count);
        Assert.Null(new PipPreset { Name = "one", Areas = [] }.Validated()!.Areas);
    }
}
