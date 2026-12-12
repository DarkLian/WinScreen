using WinScreen.Pip;
using Xunit;

namespace WinScreen.Tests;

public class PipGeometryTests
{
    // Dragging by the title bar had no "inside" case: for a view as tall as the working area the bar went below the
    // area, over the taskbar, until the drag ended. The drag and the view now place it by one rule.
    [Theory]
    [InlineData(100, 400, 72)]   // Room above.
    [InlineData(10, 400, 410)]   // Room only below.
    [InlineData(0, 1040, 0)]     // As tall as the area: inside its top edge.
    public void The_title_bar_goes_above_then_below_then_inside_the_top_edge(int top, int height, int expected)
    {
        var area = new Rectangle(0, 0, 1920, 1040);
        Assert.Equal(expected, PipTitleBar.TopFor(new Rectangle(200, top, 600, height), 28, area));
    }

    [Theory]
    [InlineData(400, 300)]
    [InlineData(300, 1600)]
    [InlineData(3840, 2160)]
    public void Initial_preview_fits_both_work_area_dimensions_and_its_click_never_maps_outside_the_source(int width,
        int height)
    {
        var source = new Rectangle(20, 30, width, height);
        var available = new Size(640, 480);
        Size fitted = PipGeometry.FitWithin(480, source, available);
        Assert.InRange(fitted.Width, 1, available.Width);
        Assert.InRange(fitted.Height, 1, available.Height);
        var view = PipGeometry.ViewArea(fitted);
        var point = PipGeometry.PointToSource(new Point(view.Right - 1, view.Bottom - 1), view, source);
        Assert.True(source.Contains(point));
    }

    private static readonly Rectangle Screen = new(0, 0, 320, 320);

    /// <summary>A 320x320 screen in 16 pixel cells, busy wherever the rectangles say.</summary>
    private static bool[,] Busy(params Rectangle[] parts)
    {
        var cells = new bool[20, 20];
        foreach (Rectangle part in parts)
        {
            for (int row = part.Top / 16; row < part.Bottom / 16; row++)
            {
                for (int column = part.Left / 16; column < part.Right / 16; column++)
                    cells[row, column] = true;
            }
        }

        return cells;
    }

    [Fact]
    public void A_view_on_plain_background_stays_put()
    {
        bool[,] busy = Busy(new Rectangle(0, 0, 160, 160));

        Assert.Null(PipGeometry.CalmerSpot(busy, Screen, new Rectangle(160, 160, 96, 96)));
    }

    [Fact]
    public void A_view_on_content_goes_to_the_nearest_plain_spot()
    {
        bool[,] busy = Busy(new Rectangle(0, 0, 160, 320));

        Point? spot = PipGeometry.CalmerSpot(busy, Screen, new Rectangle(32, 32, 96, 96));

        Assert.Equal(new Point(160, 32), spot);
    }

    [Fact]
    public void A_window_in_the_capture_is_read_by_what_is_round_it()
    {
        var anchor = new Rectangle(160, 160, 48, 48);

        // Its own icon on a plain background: calm, and nothing else changes.
        bool[,] plain = PipGeometry.ReadAround(Busy(anchor, new Rectangle(0, 0, 32, 32)), Screen, [anchor]);
        Assert.Equal(Busy(new Rectangle(0, 0, 32, 32)), plain);

        // In the middle of content: busy under it too.
        bool[,] content = PipGeometry.ReadAround(Busy(new Rectangle(128, 128, 112, 112)), Screen, [anchor]);
        Assert.Equal(Busy(new Rectangle(128, 128, 112, 112)), content);

        // At the screen's edge, and partly off it, only the cells on the screen count.
        var corner = new Rectangle(300, 300, 48, 48);
        Assert.Equal(Busy(), PipGeometry.ReadAround(Busy(new Rectangle(304, 304, 16, 16)), Screen, [corner]));
        Assert.Equal(Busy(), PipGeometry.ReadAround(Busy(), Screen, [new Rectangle(400, 400, 48, 48)]));
    }

    [Fact]
    public void A_full_screen_of_content_leaves_the_view_where_it_is()
    {
        Assert.Null(PipGeometry.CalmerSpot(Busy(Screen), Screen, new Rectangle(32, 32, 96, 96)));
    }

    [Fact]
    public void The_spot_is_inside_a_work_area_that_does_not_start_at_zero()
    {
        var area = new Rectangle(1920, 40, 320, 320);
        bool[,] busy = Busy(new Rectangle(0, 0, 160, 320));

        Point? spot = PipGeometry.CalmerSpot(busy, area, new Rectangle(1952, 72, 100, 100));

        Assert.NotNull(spot);
        Assert.True(area.Contains(new Rectangle(spot.Value, new Size(100, 100))), $"The view went to {spot}.");
        Assert.True(spot.Value.X >= area.Left + 160);
    }

    [Fact]
    public void Text_and_pictures_count_as_content_and_plain_colour_does_not()
    {
        using var bitmap = new Bitmap(64, 32);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.SteelBlue);
            graphics.FillRectangle(Brushes.White, 4, 4, 4, 4);
        }

        bool[,] busy = ScreenContent.BusyCells(bitmap);

        Assert.Equal(2, busy.GetLength(0));
        Assert.Equal(4, busy.GetLength(1));
        Assert.True(busy[0, 0]);
        Assert.False(busy[0, 3]);
        Assert.False(busy[1, 1]);
    }

    [Fact]
    public void A_moved_crop_keeps_its_size_and_stays_on_the_window()
    {
        var crop = new Rectangle(50, 40, 200, 150);
        Assert.Equal(new Rectangle(70, 30, 200, 150), PipGeometry.MoveCrop(crop, new Size(400, 300), 20, -10));
        Assert.Equal(new Rectangle(200, 0, 200, 150), PipGeometry.MoveCrop(crop, new Size(400, 300), 500, -500));
        Assert.Equal(new Rectangle(0, 150, 200, 150), PipGeometry.MoveCrop(crop, new Size(400, 300), -500, 500));
        // The window shrank under the crop: it isn't pulled in, by a move along that side or across it.
        var over = new Rectangle(250, 40, 200, 150);
        Assert.Equal(new Rectangle(250, 60, 200, 150), PipGeometry.MoveCrop(over, new Size(400, 300), 0, 20));
        Assert.Equal(new Rectangle(250, 40, 200, 150), PipGeometry.MoveCrop(over, new Size(400, 300), 30, 0));
        Assert.Equal(new Rectangle(240, 40, 200, 150), PipGeometry.MoveCrop(over, new Size(400, 300), -10, 0));
    }

    [Fact]
    public void Fit_height_keeps_the_source_shape()
    {
        Assert.Equal(242, PipGeometry.FitHeight(484, new Rectangle(0, 0, 800, 400)));
    }

    [Theory]
    [InlineData(240, 1, 12)]   // The top edge itself.
    [InlineData(240, 4, 0)]    // Just inside it: the app's own controls, a browser's tabs for one.
    [InlineData(5, 5, 13)]     // Corners stay easy to grab.
    [InlineData(474, 5, 14)]
    [InlineData(5, 305, 16)]
    [InlineData(470, 1, 12)]   // Past the corner, the top edge again.
    [InlineData(1, 150, 10)]
    [InlineData(10, 150, 0)]
    public void A_view_used_directly_resizes_from_thin_edges_and_wide_corners(int x, int y, int expected) =>
        Assert.Equal(expected, PipGeometry.SizingHit(new Point(x, y), new Rectangle(0, 0, 480, 310), PipGeometry.DirectEdgeBand, PipGeometry.DirectCornerBand));

    [Fact]
    public void Fit_height_never_goes_below_the_minimum()
    {
        Assert.Equal(PipGeometry.MinimumHeight, PipGeometry.FitHeight(200, new Rectangle(0, 0, 4000, 10)));
    }

    [Fact]
    public void The_picture_fills_the_whole_view()
    {
        Assert.Equal(new Rectangle(0, 0, 480, 300), PipGeometry.ViewArea(new Size(480, 300)));
    }

    [Fact]
    public void Selection_maps_to_the_same_part_of_the_source()
    {
        var view = new Rectangle(2, 2, 400, 200);
        var source = new Rectangle(0, 0, 800, 400);
        Assert.Equal(new Rectangle(400, 0, 400, 400),
            PipGeometry.SelectionToSource(new Rectangle(202, 2, 200, 200), view, source));
    }

    [Fact]
    public void Selection_inside_a_crop_stays_relative_to_that_crop()
    {
        var view = new Rectangle(2, 2, 400, 200);
        var crop = new Rectangle(100, 50, 400, 200);
        Assert.Equal(new Rectangle(200, 100, 200, 100),
            PipGeometry.SelectionToSource(new Rectangle(102, 52, 200, 100), view, crop));
    }

    [Fact]
    public void Selection_past_the_edge_is_cut_to_the_visible_part()
    {
        var view = new Rectangle(2, 2, 400, 200);
        var source = new Rectangle(0, 0, 400, 200);
        Assert.Equal(new Rectangle(0, 0, 100, 100),
            PipGeometry.SelectionToSource(new Rectangle(-50, -50, 152, 152), view, source));
    }

    [Fact]
    public void A_point_in_the_view_maps_to_the_same_spot_in_the_source()
    {
        Assert.Equal(new Point(600, 200),
            PipGeometry.PointToSource(new Point(302, 102), new Rectangle(2, 2, 400, 200),
                new Rectangle(0, 0, 800, 400)));
    }

    [Fact]
    public void A_point_in_a_crop_maps_inside_that_crop()
    {
        Assert.Equal(new Point(200, 100),
            PipGeometry.PointToSource(new Point(102, 52), new Rectangle(2, 2, 200, 100),
                new Rectangle(100, 50, 200, 100)));
    }

    [Theory]
    [InlineData(800, 400, 480, 240)]
    [InlineData(400, 800, 240, 480)]
    public void The_longer_side_sets_the_size_so_tall_windows_stay_small(int width, int height, int fitWidth,
        int fitHeight)
    {
        Assert.Equal(new Size(fitWidth, fitHeight),
            PipGeometry.FitLongSide(480, new Rectangle(0, 0, width, height), new Size(1920, 1040)));
    }

    [Fact]
    public void Fitting_stays_inside_the_screen()
    {
        Size fitted = PipGeometry.FitLongSide(3000, new Rectangle(0, 0, 1000, 2000), new Size(1920, 1040));
        Assert.Equal(1040, fitted.Height);
        Assert.InRange(fitted.Width, 520, 522);
    }

    [Theory]
    [InlineData(686, 393)]
    [InlineData(679, 393)]
    [InlineData(777, 431)]
    public void Fitting_again_never_creeps_smaller(int width, int height)
    {
        var source = new Rectangle(0, 0, width, height);
        Size first = PipGeometry.FitLongSide(480, source, new Size(1920, 1040));
        for (int i = 0; i < 50; i++)
            Assert.Equal(first, PipGeometry.FitLongSide(first.Width, source, new Size(1920, 1040)));
    }

    // Dragging close to the original's own size lands exactly on it, so the view copies pixels instead of blending
    // them. The side being dragged moves; the other one stays put.
    [Theory]
    [InlineData(8, 100, 100, 805, 497, 100, 100, 800, 500)] // Bottom right, a few pixels off on both sides.
    [InlineData(4, 100, 100, 795, 603, 95, 100, 800, 603)] // Top left: the left side snaps, the top was too far.
    [InlineData(2, 100, 100, 797, 497, 100, 100, 800, 497)] // Right side only: the height isn't being dragged.
    [InlineData(8, 100, 100, 820, 520, 100, 100, 820, 520)] // Too far off: left alone.
    public void A_side_dragged_close_to_the_original_size_stops_on_it(int edge, int left, int top, int width, int height,
        int expectedLeft, int expectedTop, int expectedWidth, int expectedHeight)
    {
        Rectangle snapped = PipGeometry.SnapToActualSize(new Rectangle(left, top, width, height), edge, new Size(800, 500), 8);
        Assert.Equal(new Rectangle(expectedLeft, expectedTop, expectedWidth, expectedHeight), snapped);
    }

    [Fact]
    public void Keeping_the_shape_after_snapping_gives_exactly_the_original_size()
    {
        var picture = new Rectangle(0, 0, 1366, 705);
        Rectangle snapped = PipGeometry.SnapToActualSize(new Rectangle(50, 50, 1361, 690), 8, picture.Size, 8);
        Assert.Equal(new Size(1366, 705), PipGeometry.SizeWithAspect(snapped, 8, picture).Size);
    }

    [Theory]
    [InlineData(760, 800, 780, 780)] // Passing the original's size stops on it.
    [InlineData(800, 760, 780, 780)]
    [InlineData(780, 820, 780, 820)] // Starting on it, the next step moves on.
    [InlineData(700, 740, 780, 740)] // Not reaching it: unchanged.
    public void A_wheel_step_past_the_original_size_stops_on_it(int from, int to, int actual, int expected)
    {
        Assert.Equal(expected, PipGeometry.StopAtActualSize(from, to, actual));
    }

    [Theory]
    [InlineData(1400, 700, 1500, 660)] // Bottom right: the far corner stays.
    [InlineData(100, 100, 100, 100)] // Top left: the near corner stays.
    public void A_resized_view_holds_its_corner(int left, int top, int expectedLeft, int expectedTop)
    {
        var area = new Rectangle(0, 0, 1920, 1040);
        var old = new Rectangle(left, top, 400, 300);
        Assert.Equal(new Point(expectedLeft, expectedTop), PipGeometry.KeepCorner(old, new Size(300, 340), area));
    }

    [Fact]
    public void The_spot_under_the_pointer_stays_there_while_resizing()
    {
        var old = new Rectangle(100, 100, 400, 200);
        Assert.Equal(new Point(50, 75),
            PipGeometry.KeepUnderPointer(old, new Size(600, 300), new Point(200, 150)));
    }

    [Fact]
    public void A_second_view_opens_clear_of_the_first()
    {
        var area = new Rectangle(0, 0, 1920, 1040);
        var wanted = new Rectangle(1420, 720, 480, 300);
        Assert.Equal(wanted.Location, PipGeometry.FreeSpot(wanted, [], area, 20));

        Point second = PipGeometry.FreeSpot(wanted, [wanted], area, 20);
        Assert.Equal(new Point(1420, 400), second);

        Point third = PipGeometry.FreeSpot(wanted, [wanted, new Rectangle(second, wanted.Size)], area, 20);
        Assert.Equal(new Point(1420, 80), third);
    }

    [Fact]
    public void A_full_screen_falls_back_to_the_first_spot()
    {
        var area = new Rectangle(0, 0, 1000, 1000);
        var wanted = new Rectangle(500, 500, 400, 400);
        Assert.Equal(wanted.Location, PipGeometry.FreeSpot(wanted, [area], area, 20));
    }

    [Fact]
    public void Between_works_whichever_way_you_drag()
    {
        Assert.Equal(new Rectangle(10, 20, 30, 40), PipGeometry.Between(new Point(40, 60), new Point(10, 20)));
    }
}
