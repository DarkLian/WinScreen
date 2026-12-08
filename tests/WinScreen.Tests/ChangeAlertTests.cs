using WinScreen.Pip;
using Xunit;

namespace WinScreen.Tests;

// 8 Dec 2026, owner: a view tells once when its picture changes, or when it has stopped changing for a while.
public sealed class ChangeAlertTests
{
    private static readonly Size Size = new(64, 36);

    // Blue, green and red a cell; a changed cell has only its red changed.
    private static byte[] Picture(byte level = 200, int changedCells = 0, byte changedTo = 20)
    {
        var levels = Enumerable.Repeat(level, Size.Width * Size.Height * 3).ToArray();
        for (int i = 0; i < changedCells; i++) levels[i * 7 * 3 + 2] = changedTo;
        return levels;
    }

    [Fact]
    public void A_change_counts_when_it_stays_for_two_samples_and_enough_cells_change()
    {
        var alert = new ChangeAlert(ChangeAlert.Kind.Changes);
        Assert.False(alert.Feed(Picture(), Size, 0, false));
        // A caret or the pointer: a cell or two.
        Assert.False(alert.Feed(Picture(changedCells: 2), Size, 500, false));
        Assert.False(alert.Feed(Picture(changedCells: 2), Size, 1000, false));
        // A flicker that goes again.
        Assert.False(alert.Feed(Picture(changedCells: 40), Size, 1500, false));
        Assert.False(alert.Feed(Picture(), Size, 2000, false));
        // A small shift in every cell isn't a change either.
        Assert.False(alert.Feed(Picture(level: 205), Size, 2500, false));
        Assert.False(alert.Feed(Picture(level: 205), Size, 3000, false));
        Assert.False(alert.Feed(Picture(changedCells: 40), Size, 3500, false));
        Assert.True(alert.Feed(Picture(changedCells: 40), Size, 4000, false));
        // Once.
        Assert.False(alert.Feed(Picture(), Size, 4500, false));
        Assert.False(alert.Feed(Picture(changedCells: 80), Size, 5000, false));
        Assert.False(alert.Feed(Picture(changedCells: 80), Size, 5500, false));
    }

    [Fact]
    public void Stopping_counts_after_a_change_and_the_quiet_time_and_never_while_the_picture_cant_change()
    {
        var alert = new ChangeAlert(ChangeAlert.Kind.StopsChanging, 5);
        Assert.False(alert.Feed(Picture(), Size, 0, false));
        // Still from the start: nothing was changing, so nothing stopped.
        Assert.False(alert.Feed(Picture(), Size, 6000, false));
        Assert.False(alert.Feed(Picture(changedCells: 40), Size, 6500, false));
        Assert.False(alert.Feed(Picture(changedCells: 80), Size, 7000, false));
        Assert.False(alert.Feed(Picture(changedCells: 80), Size, 11000, false));
        // The window minimized or the view frozen: the time starts again after.
        Assert.False(alert.Feed(Picture(changedCells: 80), Size, 11500, true));
        Assert.False(alert.Feed(Picture(changedCells: 80), Size, 15000, false));
        Assert.True(alert.Feed(Picture(changedCells: 80), Size, 16500, false));
    }

    [Fact]
    public void A_new_size_starts_again_from_the_picture_then()
    {
        var alert = new ChangeAlert(ChangeAlert.Kind.Changes);
        alert.Feed(Picture(), Size, 0, false);
        var other = new Size(36, 64);
        Assert.False(alert.Feed(Picture(changedCells: 40), other, 500, false));
        Assert.False(alert.Feed(Picture(changedCells: 40), other, 1000, false));
    }

    // The alert is about the window, not the view (owner, 8 Dec): the person's own pan, zoom, crop, areas or covers
    // change what the samples show, and the next sample is the new baseline instead of a change.
    [Fact]
    public void The_persons_own_pan_zoom_or_cover_is_not_a_change()
    {
        int whole = ChangeAlert.ShapeOf(new Rectangle(0, 0, 400, 300), [], []);
        int zoomed = ChangeAlert.ShapeOf(new Rectangle(100, 75, 200, 150), [], []);
        int covered = ChangeAlert.ShapeOf(new Rectangle(100, 75, 200, 150), [], [new Rectangle(10, 10, 50, 50)]);
        Assert.NotEqual(whole, zoomed);
        Assert.NotEqual(zoomed, covered);

        var changes = new ChangeAlert(ChangeAlert.Kind.Changes);
        Assert.False(changes.Feed(Picture(), Size, 0, false, whole));
        Assert.False(changes.Feed(Picture(changedCells: 40), Size, 500, false, zoomed));
        Assert.False(changes.Feed(Picture(changedCells: 40), Size, 1000, false, zoomed));
        Assert.False(changes.Feed(Picture(changedCells: 80), Size, 1500, false, covered));
        Assert.False(changes.Feed(Picture(changedCells: 80), Size, 2000, false, covered));
        // The window itself changing still counts.
        Assert.False(changes.Feed(Picture(changedCells: 120), Size, 2500, false, covered));
        Assert.True(changes.Feed(Picture(changedCells: 120), Size, 3000, false, covered));

        // Stopping: a pan neither ends the quiet time nor counts as the change it follows.
        var stops = new ChangeAlert(ChangeAlert.Kind.StopsChanging, 5);
        Assert.False(stops.Feed(Picture(), Size, 0, false, whole));
        Assert.False(stops.Feed(Picture(changedCells: 40), Size, 500, false, zoomed));
        Assert.False(stops.Feed(Picture(changedCells: 40), Size, 8000, false, zoomed)); // Only the view moved: nothing stopped.
        Assert.False(stops.Feed(Picture(changedCells: 80), Size, 8500, false, zoomed));
        Assert.False(stops.Feed(Picture(changedCells: 80), Size, 11000, false, covered));
        Assert.True(stops.Feed(Picture(changedCells: 80), Size, 13500, false, covered));
    }

    [Fact]
    public void Samples_are_the_shown_part_small_with_its_shape()
    {
        Assert.Equal(new Size(64, 36), ChangeAlert.SampleSize(new Size(1920, 1080)));
        Assert.Equal(new Size(18, 64), ChangeAlert.SampleSize(new Size(300, 1080)));
        Assert.Equal(new Size(64, 1), ChangeAlert.SampleSize(new Size(4000, 10)));
        Assert.Equal(Size.Empty, ChangeAlert.SampleSize(Size.Empty));
        Assert.Equal(1, new ChangeAlert(ChangeAlert.Kind.StopsChanging, 0).QuietSeconds);
    }
}
