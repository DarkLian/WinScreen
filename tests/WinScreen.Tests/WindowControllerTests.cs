using WinScreen.Native;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

/// <summary>These act on real windows in other processes and read the result back from Windows.</summary>
[Trait("Category", "RealWindows")]
public class WindowControllerTests
{
    private static readonly Rectangle Spot = new(220, 220, 300, 200);

    private static WindowController NewController(params string[] excluded) => new(excluded);

    [Fact]
    public void Pin_keeps_a_window_above_a_normal_window_made_active_after_it()
    {
        using var pinned = new TargetProcess(Spot);
        using var active = new TargetProcess(Spot, "1E64C8");
        Desktop.GainForegroundRights();
        var windows = NewController();

        Assert.True(windows.TogglePin(pinned.Handle));
        Desktop.Activate(active.Handle);

        Assert.NotEqual(0, Desktop.ExStyle(pinned.Handle) & User32.WS_EX_TOPMOST);
        Assert.Equal(pinned.Handle, Desktop.TopWindowAt(active.Center));

        Assert.False(windows.TogglePin(pinned.Handle));
        Assert.Equal(0, Desktop.ExStyle(pinned.Handle) & User32.WS_EX_TOPMOST);
    }

    [Fact]
    public void Pin_works_on_a_window_that_is_not_active()
    {
        using var target = new TargetProcess(Spot);
        using var active = new TargetProcess(new Rectangle(560, 220, 200, 200), "1E64C8");
        Desktop.GainForegroundRights();
        Desktop.Activate(active.Handle);

        Assert.True(NewController().TogglePin(target.Handle));

        Assert.NotEqual(0, Desktop.ExStyle(target.Handle) & User32.WS_EX_TOPMOST);
    }

    [Fact]
    public void Opacity_moves_in_steps_and_stops_at_both_ends()
    {
        using var target = new TargetProcess(Spot);
        var windows = NewController();

        Assert.Equal(229, windows.ChangeOpacity(target.Handle, -WindowController.OpacityStep));
        Assert.Equal((byte?)229, Desktop.Alpha(target.Handle));

        for (int i = 0; i < 20; i++)
            windows.ChangeOpacity(target.Handle, -WindowController.OpacityStep);
        Assert.Equal(WindowController.MinimumOpacity, Desktop.Alpha(target.Handle));
        // 0% is the person's own see-through window, never one hidden for a view or drawn again by Glass or Dark.
        Assert.Equal(0, WindowController.PercentOf(windows.OpacityOf(target.Handle)));
        Assert.False(WindowInfo.IsConcealed(target.Handle));
        Assert.False(WindowInfo.IsHiddenForView(target.Handle));
        Assert.Equal(WindowController.MinimumOpacity, windows.SetOpacity(target.Handle, 0));
        Assert.Equal(10, WindowController.PercentOf(windows.ChangeOpacity(target.Handle, WindowController.OpacityStep)));
        windows.SetOpacity(target.Handle, 0);

        for (int i = 0; i < 20; i++)
            windows.ChangeOpacity(target.Handle, WindowController.OpacityStep);
        Assert.Equal((byte?)255, Desktop.Alpha(target.Handle));
    }

    [Fact]
    public void The_default_level_toggles_on_and_off()
    {
        using var target = new TargetProcess(Spot);
        var windows = NewController();
        windows.DefaultOpacity = 128;

        Assert.Equal(128, windows.ToggleDefaultOpacity(target.Handle));
        Assert.Equal((byte?)128, Desktop.Alpha(target.Handle));

        Assert.Equal(255, windows.ToggleDefaultOpacity(target.Handle));
        Assert.Equal((byte?)255, Desktop.Alpha(target.Handle));

        // The owner, 29 Nov: "Use default opacity" showed as on at any level below 100%. It is on only at the default
        // level, and from another level it goes there, as its name says.
        windows.SetOpacity(target.Handle, 166);
        Assert.False(windows.IsAtDefaultOpacity(target.Handle));
        Assert.Equal(128, windows.ToggleDefaultOpacity(target.Handle));
        Assert.True(windows.IsAtDefaultOpacity(target.Handle));
    }

    [Fact]
    public void A_default_of_0_percent_toggles_like_any_other_level()
    {
        using var target = new TargetProcess(Spot);
        var windows = NewController();
        windows.DefaultOpacity = 0;

        Assert.Equal(WindowController.MinimumOpacity, windows.ToggleDefaultOpacity(target.Handle));
        Assert.True(windows.IsAtDefaultOpacity(target.Handle));
        Assert.Equal(255, windows.ToggleDefaultOpacity(target.Handle));
    }

    // A window left at 0% by a crash is put back solid, not taken for one hidden behind a view.
    [Fact]
    public void A_window_left_at_0_percent_by_a_crash_comes_back_solid()
    {
        using var target = new TargetProcess(Spot);
        string path = Path.Combine(Path.GetTempPath(), $"winscreen-opacity-{Guid.NewGuid():N}.json");
        try
        {
            new WindowController([], new ChangeJournal(path)).SetOpacity(target.Handle, 0); // Never put back: a crash.
            Assert.Equal(WindowController.MinimumOpacity, Desktop.Alpha(target.Handle));

            new WindowController([], new ChangeJournal(path)).RecoverFromJournal();
            Assert.True(Desktop.Alpha(target.Handle) is null or 255, $"Alpha after recovery: {Desktop.Alpha(target.Handle)}");
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Click_through_uses_the_default_level()
    {
        using var target = new TargetProcess(Spot);
        var windows = NewController();
        windows.DefaultOpacity = 128;

        windows.ToggleClickThrough(target.Handle);

        Assert.Equal((byte?)128, Desktop.Alpha(target.Handle));
    }

    [Fact]
    public void A_crop_keeps_one_part_and_lets_clicks_through_elsewhere()
    {
        using var back = new TargetProcess(Spot, "000000");
        using var front = new TargetProcess(Spot, "1E64C8");
        Desktop.GainForegroundRights();
        Desktop.Activate(back.Handle);
        Desktop.Activate(front.Handle);
        var windows = NewController();
        var kept = new Rectangle(0, 0, 120, 200);

        windows.Crop(front.Handle, kept);

        Assert.True(windows.IsCropped(front.Handle));
        Assert.Equal(kept, WindowInfo.ShapeOf(front.Handle));
        var inside = new Point(Spot.Left + 60, Spot.Top + 100);
        var outside = new Point(Spot.Right - 60, Spot.Top + 100);
        Assert.Equal(front.Handle, Desktop.TopWindowAt(inside));
        Assert.Equal(back.Handle, Desktop.TopWindowAt(outside));

        windows.RemoveCrop(front.Handle);

        Assert.False(windows.IsCropped(front.Handle));
        Assert.Null(WindowInfo.ShapeOf(front.Handle));
        Assert.Equal(front.Handle, Desktop.TopWindowAt(outside));
    }

    [Fact]
    public void Restoring_removes_a_crop()
    {
        using var target = new TargetProcess(Spot);
        var windows = NewController();
        windows.Crop(target.Handle, new Rectangle(10, 10, 100, 100));

        Assert.Equal(0, windows.RestoreAll());

        Assert.Null(WindowInfo.ShapeOf(target.Handle));
    }

    [Fact]
    public void A_crop_left_by_a_crash_is_removed_at_the_next_start()
    {
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "journal.json");
        using var target = new TargetProcess(Spot);
        new WindowController([], new ChangeJournal(path)).Crop(target.Handle, new Rectangle(10, 10, 100, 100));
        Assert.NotNull(WindowInfo.ShapeOf(target.Handle));

        new WindowController([], new ChangeJournal(path)).RecoverFromJournal();

        Assert.Null(WindowInfo.ShapeOf(target.Handle));
    }

    [Fact]
    public void A_window_with_its_own_shape_is_not_cropped()
    {
        using var target = new TargetProcess(Spot);
        User32.SetWindowRgn(target.Handle, User32.CreateRectRgn(0, 0, 50, 50), true);

        Assert.Throws<WindowOperationException>(() =>
            NewController().Crop(target.Handle, new Rectangle(10, 10, 100, 100)));

        Assert.Equal(new Rectangle(0, 0, 50, 50), WindowInfo.ShapeOf(target.Handle));
    }

    [Fact]
    public void Only_visible_pinned_windows_are_listed_for_the_highlight()
    {
        using var target = new TargetProcess(Spot);
        Desktop.GainForegroundRights();
        var windows = NewController();
        Assert.Empty(windows.VisiblePinnedWindows());

        windows.TogglePin(target.Handle);
        Assert.Equal([target.Handle], windows.VisiblePinnedWindows());

        windows.Hide(target.Handle);
        Assert.Empty(windows.VisiblePinnedWindows());

        windows.Show(target.Handle);
        windows.RestoreAll();
        Assert.Empty(windows.VisiblePinnedWindows());
    }

    [Fact]
    public void An_include_list_keeps_every_other_program_out()
    {
        using var target = new TargetProcess(Spot);
        var windows = NewController();
        Assert.True(windows.CanControl(target.Handle));

        windows.SetIncluded(["some-other-program"]);
        Assert.False(windows.CanControl(target.Handle));

        windows.SetIncluded(["winscreen.testtarget"]);
        Assert.True(windows.CanControl(target.Handle));

        windows.SetExcluded(["WinScreen.TestTarget"]);
        Assert.False(windows.CanControl(target.Handle));
    }

    [Fact]
    public void Opacity_is_really_visible_on_screen()
    {
        using var back = new TargetProcess(Spot, "000000");
        using var front = new TargetProcess(Spot, "FFFFFF");
        Desktop.GainForegroundRights();
        Desktop.Activate(back.Handle);
        Desktop.Activate(front.Handle);
        var windows = NewController();
        var sample = new Rectangle(front.Center.X - 20, front.Center.Y - 20, 40, 40);
        Assert.True(Desktop.WaitFor(() => Desktop.IsNear(Desktop.ColorOnScreen(sample), Color.White)));

        windows.ChangeOpacity(front.Handle, -127);
        bool half = Desktop.WaitFor(() => Desktop.IsNear(Desktop.ColorOnScreen(sample), Color.FromArgb(128, 128, 128)));

        Color seen = Desktop.ColorOnScreen(sample);
        windows.RestoreAll();
        Assert.True(half, $"Expected mid grey through a half-transparent white window, saw {seen}.");
    }

    [Fact]
    public void Click_through_lets_the_window_underneath_receive_the_mouse()
    {
        using var back = new TargetProcess(Spot);
        using var front = new TargetProcess(Spot, "1E64C8");
        Desktop.GainForegroundRights();
        Desktop.Activate(back.Handle);
        Desktop.Activate(front.Handle);
        var windows = NewController();
        Assert.Equal(front.Handle, Desktop.TopWindowAt(front.Center));

        Assert.True(windows.ToggleClickThrough(front.Handle));
        Assert.Equal(WindowController.ClickThroughOpacity, Desktop.Alpha(front.Handle));
        Assert.True(Desktop.WaitFor(() => Desktop.TopWindowAt(front.Center) == back.Handle));

        Assert.False(windows.ToggleClickThrough(front.Handle));
        Assert.True(Desktop.WaitFor(() => Desktop.TopWindowAt(front.Center) == front.Handle));
        windows.RestoreAll();
    }

    /// <summary>
    /// Clicks reach every window again, and a level only click-through chose goes with it. A level the person
    /// chose stays.
    /// </summary>
    [Fact]
    public void Click_through_goes_off_everywhere_at_once()
    {
        using var first = new TargetProcess(Spot);
        using var second = new TargetProcess(new Rectangle(560, 220, 200, 200), "1E64C8");
        var windows = NewController();
        windows.DefaultOpacity = 128;
        windows.ToggleClickThrough(first.Handle);
        windows.ChangeOpacity(second.Handle, -100);
        windows.ToggleClickThrough(second.Handle);
        Assert.Equal(2, windows.ClickThroughCount);

        Assert.Equal(0, windows.TurnOffClickThroughEverywhere());

        Assert.Equal(0, windows.ClickThroughCount);
        Assert.Equal(0, Desktop.ExStyle(first.Handle) & User32.WS_EX_TRANSPARENT);
        Assert.Equal(0, Desktop.ExStyle(second.Handle) & User32.WS_EX_TRANSPARENT);
        Assert.Equal(255, windows.OpacityOf(first.Handle));
        Assert.Equal(155, windows.OpacityOf(second.Handle));
        windows.RestoreAll();
    }

    /// <summary>Every window WinScreen pinned comes down; one that was on top by itself stays there.</summary>
    [Fact]
    public void Unpinning_everywhere_leaves_windows_that_were_on_top_by_themselves()
    {
        using var pinned = new TargetProcess(Spot);
        using var ownTop = new TargetProcess(new Rectangle(560, 220, 200, 200), "1E64C8");
        Desktop.GainForegroundRights();
        WindowController.Pin(ownTop.Handle);
        var windows = NewController();
        windows.TogglePin(pinned.Handle);
        windows.ChangeOpacity(ownTop.Handle, -50); // Known to WinScreen, but pinned by itself.
        Assert.Equal(1, windows.PinnedCount);

        Assert.Equal(0, windows.UnpinEverywhere());

        Assert.Equal(0, Desktop.ExStyle(pinned.Handle) & User32.WS_EX_TOPMOST);
        Assert.NotEqual(0, Desktop.ExStyle(ownTop.Handle) & User32.WS_EX_TOPMOST);
        Assert.Equal(0, windows.PinnedCount);
        windows.RestoreAll();
    }

    [Fact]
    public void Restore_all_undoes_every_change()
    {
        using var target = new TargetProcess(Spot);
        long before = Desktop.ExStyle(target.Handle);
        Desktop.GainForegroundRights();
        var windows = NewController();
        windows.TogglePin(target.Handle);
        windows.ChangeOpacity(target.Handle, -100);
        windows.ToggleClickThrough(target.Handle);

        Assert.Equal(0, windows.RestoreAll());

        Assert.Equal(before, Desktop.ExStyle(target.Handle));
        Assert.Null(Desktop.Alpha(target.Handle));
    }

    [Fact]
    public void Restore_all_pins_a_window_that_started_out_pinned()
    {
        using var target = new TargetProcess(Spot);
        using var other = new TargetProcess(new Rectangle(560, 220, 200, 200), "1E64C8");
        Desktop.GainForegroundRights();
        WindowController.Pin(target.Handle);
        var windows = NewController();

        Assert.False(windows.TogglePin(target.Handle));
        Assert.Equal(0, Desktop.ExStyle(target.Handle) & User32.WS_EX_TOPMOST);
        Desktop.Activate(other.Handle);

        Assert.Equal(0, windows.RestoreAll());

        Assert.NotEqual(0, Desktop.ExStyle(target.Handle) & User32.WS_EX_TOPMOST);
    }

    [Fact]
    public void Restore_all_skips_windows_that_have_closed()
    {
        var windows = NewController();
        using (var target = new TargetProcess(Spot))
            windows.ChangeOpacity(target.Handle, -100);

        Assert.True(Desktop.WaitFor(() => windows.RestoreAll() == 0));
    }

    [Fact]
    public void A_new_copy_puts_back_what_a_killed_copy_left_changed()
    {
        string file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using var target = new TargetProcess(Spot);
        long before = Desktop.ExStyle(target.Handle);
        Desktop.GainForegroundRights();

        var killed = new WindowController([], new ChangeJournal(file));
        killed.TogglePin(target.Handle);
        killed.ChangeOpacity(target.Handle, -100);
        killed.Hide(target.Handle);
        killed.Park(target.Handle);
        Assert.NotEqual(Spot, Desktop.BoundsOf(target.Handle));

        // The first controller never gets to restore anything, as after a forced kill.
        new WindowController([], new ChangeJournal(file)).RecoverFromJournal();

        Assert.Equal(Spot, Desktop.BoundsOf(target.Handle));
        Assert.Equal(before, Desktop.ExStyle(target.Handle));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void See_through_windows_turn_solid_under_the_mouse_when_asked()
    {
        using var target = new TargetProcess(Spot);
        var windows = NewController();
        windows.ChangeOpacity(target.Handle, -100);
        byte see = Desktop.Alpha(target.Handle)!.Value;

        windows.Refresh(target.Center, opaqueOnHover: true, pausePinWhenMaximized: false);
        Assert.Equal((byte?)255, Desktop.Alpha(target.Handle));

        windows.Refresh(new Point(0, 0), opaqueOnHover: true, pausePinWhenMaximized: false);
        Assert.Equal(see, Desktop.Alpha(target.Handle));

        windows.Refresh(target.Center, opaqueOnHover: false, pausePinWhenMaximized: false);
        Assert.Equal(see, Desktop.Alpha(target.Handle));
    }

    [Fact]
    public void Pin_pauses_while_maximized_and_returns_afterwards()
    {
        using var target = new TargetProcess(Spot);
        Desktop.GainForegroundRights();
        var windows = NewController();
        windows.TogglePin(target.Handle);

        const int maximize = 3;
        User32.ShowWindow(target.Handle, maximize);
        Assert.True(Desktop.WaitFor(() => User32.IsZoomed(target.Handle)));
        windows.Refresh(new Point(0, 0), opaqueOnHover: false, pausePinWhenMaximized: true);
        Assert.Equal(0, Desktop.ExStyle(target.Handle) & User32.WS_EX_TOPMOST);

        User32.ShowWindow(target.Handle, User32.SW_RESTORE);
        Assert.True(Desktop.WaitFor(() => !User32.IsZoomed(target.Handle)));
        Desktop.Activate(target.Handle);
        windows.Refresh(new Point(0, 0), opaqueOnHover: false, pausePinWhenMaximized: true);
        Assert.NotEqual(0, Desktop.ExStyle(target.Handle) & User32.WS_EX_TOPMOST);
    }

    [Fact]
    public void Excluded_list_can_change_while_running()
    {
        using var target = new TargetProcess(Spot);
        var windows = NewController();
        Assert.True(windows.CanControl(target.Handle));

        windows.SetExcluded(["WinScreen.TestTarget"]);

        Assert.False(windows.CanControl(target.Handle));
    }

    [Fact]
    public void A_full_screen_window_is_noticed()
    {
        Rectangle screen = Screen.PrimaryScreen!.Bounds;
        Assert.False(FullScreen.IsActive());
        using var target = new TargetProcess(screen);
        Desktop.GainForegroundRights();
        Desktop.Activate(target.Handle);
        Assert.True(Desktop.WaitFor(FullScreen.IsActive, 3000), "A full-screen window wasn't noticed.");
    }

    [Fact]
    public void Glass_shows_and_passes_clicks_through_the_background_only()
    {
        using var back = new TargetProcess(Spot, "1E64C8");
        using var front = new TargetProcess(Spot, "202020,202020,FFFFFF");
        Desktop.GainForegroundRights();
        Desktop.Activate(back.Handle);
        Desktop.Activate(front.Handle);
        var background = new Rectangle(Spot.Left + 40, Spot.Top + 80, 30, 30);
        var content = new Rectangle(Spot.Right - 60, Spot.Top + 80, 30, 30);
        Assert.True(Desktop.WaitFor(() =>
            Desktop.IsNear(Desktop.ColorOnScreen(background), Color.FromArgb(0x20, 0x20, 0x20))));

        var windows = NewController();
        Assert.True(windows.ToggleGlass(front.Handle));

        Color blue = Color.FromArgb(0x1E, 0x64, 0xC8);
        Assert.True(Desktop.WaitFor(() => Desktop.IsNear(Desktop.ColorOnScreen(background), blue)),
            $"Background showed {Desktop.ColorOnScreen(background)}.");
        Assert.True(Desktop.IsNear(Desktop.ColorOnScreen(content), Color.White),
            $"Content showed {Desktop.ColorOnScreen(content)}.");
        Assert.Equal(back.Handle, Desktop.TopWindowAt(new Point(background.X + 10, background.Y + 10)));
        Assert.Equal(front.Handle, Desktop.TopWindowAt(new Point(content.X + 10, content.Y + 10)));

        Assert.False(windows.ToggleGlass(front.Handle));
        Assert.True(
            Desktop.WaitFor(() => Desktop.IsNear(Desktop.ColorOnScreen(background), Color.FromArgb(0x20, 0x20, 0x20))),
            "Background didn't come back.");
    }

    // Glass takes the colour the window draws most, read from the window itself: read off the screen, a window covering
    // most of it chose the colour.
    [Fact]
    public void Glass_takes_the_windows_own_page_colour_when_another_window_covers_most_of_it()
    {
        using var back = new TargetProcess(Spot, "1E64C8");
        using var front = new TargetProcess(Spot, "202020,202020,FFFFFF");
        using var cover = new TargetProcess(new Rectangle(Spot.Left + 100, Spot.Top, Spot.Width, Spot.Height), "1EC81E");
        Desktop.GainForegroundRights();
        Desktop.Activate(back.Handle);
        Desktop.Activate(front.Handle);
        Desktop.Activate(cover.Handle);
        var background = new Rectangle(Spot.Left + 40, Spot.Top + 80, 30, 30);
        Assert.True(Desktop.WaitFor(() => Desktop.IsNear(Desktop.ColorOnScreen(background), Color.FromArgb(0x20, 0x20, 0x20))));

        var windows = NewController();
        Assert.True(windows.ToggleGlass(front.Handle));

        Color blue = Color.FromArgb(0x1E, 0x64, 0xC8);
        Assert.True(Desktop.WaitFor(() => Desktop.IsNear(Desktop.ColorOnScreen(background), blue)),
            $"Background showed {Desktop.ColorOnScreen(background)}.");
        windows.RestoreAll();
    }

    [Fact]
    public void Restore_all_ends_glass()
    {
        using var target = new TargetProcess(Spot, "202020");
        long before = Desktop.ExStyle(target.Handle);
        Desktop.GainForegroundRights();
        Desktop.Activate(target.Handle);
        var windows = NewController();
        windows.ToggleGlass(target.Handle);

        Assert.Equal(0, windows.RestoreAll());

        Assert.Equal(before, Desktop.ExStyle(target.Handle));
    }

    [Fact]
    public void Excluded_programs_are_left_alone()
    {
        using var target = new TargetProcess(Spot);
        var windows = NewController("WinScreen.TestTarget");

        Assert.False(windows.CanControl(target.Handle));
        Assert.Throws<WindowOperationException>(() => windows.TogglePin(target.Handle));
        Assert.Equal(0, Desktop.ExStyle(target.Handle) & User32.WS_EX_TOPMOST);
    }

    [Fact]
    public void Desktop_taskbar_and_own_windows_are_refused()
    {
        var windows = NewController();
        Assert.False(windows.CanControl(0));
        Assert.False(windows.CanControl(User32.GetDesktopWindow()));
        Assert.False(windows.CanControl(User32.GetShellWindow()));
        Assert.False(windows.CanControl(Desktop.FindWindow("Shell_TrayWnd", null)));
        using var own = new Form();
        Assert.False(windows.CanControl(own.Handle));
    }
}
