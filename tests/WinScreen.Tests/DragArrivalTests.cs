using WinScreen.Pip;
using Xunit;
using Press = WinScreen.Pip.DragArrival.Press;

namespace WinScreen.Tests;

/// <summary>When a drag from another program, resting on a view's picture, is handed to the original.</summary>
public sealed class DragArrivalTests
{
    private static readonly Press FromExplorer = new(FromElsewhere: true, Thread: 7, Process: 70, Class: "DirectUIHWND");
    private const long Start = 10_000;
    private static readonly Press FromOwnWindow = new(FromElsewhere: false, Thread: 8, Process: 80, Class: "WindowsForms");

    private sealed class Run(Press press, bool threadDrags = true, bool processDrags = false)
    {
        internal readonly DragArrival Arrival = new(thread => threadDrags && thread == press.Thread, process => processDrags && process == press.Process);
        internal bool Over = true;

        // Windows' tick count is never 0, which the arrival takes for "no press yet".
        internal bool At(long now, bool down = true) => Arrival.Step(Start + now, down, () => press, () => Over);
    }

    // The first tick only notes where the button went down; the drag must then rest DragArrival.Rests on the picture.
    [Fact]
    public void A_drag_from_elsewhere_resting_on_the_picture_is_handed_over_once()
    {
        var run = new Run(FromExplorer);
        Assert.False(run.At(0));
        Assert.False(run.At(50)); // Seen running: it starts resting now.
        Assert.False(run.At(50 + DragArrival.Rests - 1));
        Assert.True(run.At(50 + DragArrival.Rests));
        Assert.False(run.At(50 + DragArrival.Rests + 50));
        Assert.False(run.At(1000)); // Once per press.
    }

    [Fact]
    public void A_new_press_can_hand_over_again()
    {
        var run = new Run(FromExplorer);
        run.At(0); run.At(50);
        Assert.True(run.At(50 + DragArrival.Rests));
        run.At(400, down: false);
        run.At(500); run.At(550);
        Assert.True(run.At(550 + DragArrival.Rests));
    }

    [Fact]
    public void A_button_pressed_on_WinScreen_itself_is_never_a_drag_arriving()
    {
        var run = new Run(FromOwnWindow);
        for (long now = 0; now <= 2000; now += 50) Assert.False(run.At(now));
    }

    [Fact]
    public void Leaving_the_picture_starts_the_rest_again()
    {
        var run = new Run(FromExplorer);
        run.At(0); run.At(50);
        run.Over = false;
        Assert.False(run.At(100));
        run.Over = true;
        Assert.False(run.At(150)); // Resting from here.
        Assert.False(run.At(150 + DragArrival.Rests - 1));
        Assert.True(run.At(150 + DragArrival.Rests));
    }

    [Fact]
    public void A_button_held_with_no_drag_and_drop_running_is_not_a_drag()
    {
        var run = new Run(FromExplorer, threadDrags: false);
        for (long now = 0; now <= 2000; now += 50) Assert.False(run.At(now));
    }

    // Some programs run their drag on another thread than the pressed window's.
    [Fact]
    public void A_drag_running_elsewhere_in_the_program_counts_too()
    {
        var run = new Run(FromExplorer, threadDrags: false, processDrags: true);
        run.At(0);
        Assert.False(run.At(50));
        Assert.True(run.At(50 + DragArrival.Rests));
    }

    [Fact]
    public void The_program_is_asked_at_most_every_quarter_second()
    {
        int asked = 0;
        var arrival = new DragArrival(_ => false, _ => { asked++; return false; });
        for (long now = 0; now < 1000; now += 50) arrival.Step(Start + now, true, () => FromExplorer, () => true);
        Assert.Equal(4, asked); // At 50, 300, 550 and 800.
    }

    // A drag out of a view: the pressed spot under the pointer when the window fits the screen; when it doesn't, the
    // spot still on the screen, the window covering it.
    [Fact]
    public void A_picked_up_window_puts_the_pressed_spot_on_the_screen()
    {
        var area = new System.Drawing.Rectangle(0, 0, 1920, 1040);
        var pointer = new System.Drawing.Point(1500, 600);
        Assert.Equal(new System.Drawing.Rectangle(1400, 500, 400, 300),
            DragAndDrop.PickupPlace(pointer, new System.Drawing.Point(100, 100), new System.Drawing.Size(400, 300), area));
        Assert.Equal(new System.Drawing.Rectangle(1520, 500, 400, 300),
            DragAndDrop.PickupPlace(new System.Drawing.Point(1900, 600), new System.Drawing.Point(100, 100), new System.Drawing.Size(400, 300), area));
        // 2576 by 1416 on 1920 by 1040: still covering the screen, a spot low and right is pressed on it.
        System.Drawing.Rectangle big = DragAndDrop.PickupPlace(pointer, new System.Drawing.Point(2400, 1300), new System.Drawing.Size(2576, 1416), area);
        Assert.True(area.Contains(big.Left + 2400, big.Top + 1300) && big.Left <= 0 && big.Right >= 1920 && big.Top <= 0 && big.Bottom >= 1040, big.ToString());
        // A spot near the window's corner: the window goes as far as it can and the spot stays on the screen.
        big = DragAndDrop.PickupPlace(new System.Drawing.Point(1900, 1030), new System.Drawing.Point(10, 10), new System.Drawing.Size(2576, 1416), area);
        Assert.True(area.Contains(big.Left + 10, big.Top + 10) && big.Left == 0 && big.Top == 0, big.ToString());
        // A spot past the window (a stale answer): no exception.
        DragAndDrop.PickupPlace(pointer, new System.Drawing.Point(3000, -50), new System.Drawing.Size(2576, 1416), area);
    }

    // The answer to the press's question: where a press takes the item from the original's corner, then its name,
    // which may itself hold commas and colons.
    [Fact]
    public void A_pressed_item_is_read_with_where_it_is_pressed_again()
    {
        Assert.Equal(new ItemGrab("a, b: c.txt", new System.Drawing.Point(140, -20)), DragAndDrop.ItemAt("item:140,-20|a, b: c.txt"));
        Assert.Null(DragAndDrop.ItemAt("none"));
        Assert.Null(DragAndDrop.ItemAt("item:drag-me"));
        Assert.Null(DragAndDrop.ItemAt("item:1|x"));
    }
}
