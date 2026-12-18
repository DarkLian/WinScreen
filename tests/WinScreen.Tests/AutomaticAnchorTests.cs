using WinScreen.Anchors;
using WinScreen.Native;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

public sealed class CoverTrackerTests
{
    private static StackedWindow Window(nint handle, int left, int top, int width, int height, bool covers = true) =>
        new(handle, new Rectangle(left, top, width, height), covers, true);

    [Fact]
    public void A_window_behind_a_larger_one_is_covered_and_a_partly_visible_one_is_not()
    {
        Assert.Equal([(nint)2], CoverTracker.FullyCovered([Window(1, 0, 0, 800, 600), Window(2, 100, 100, 200, 200)]));
        Assert.Empty(CoverTracker.FullyCovered([Window(1, 0, 0, 800, 600), Window(2, 700, 100, 200, 200)]));
        Assert.Empty(CoverTracker.FullyCovered([Window(1, 100, 100, 200, 200), Window(2, 0, 0, 800, 600)]));
    }

    [Fact]
    public void Two_windows_side_by_side_can_cover_one_together_but_a_gap_shows_it()
    {
        Assert.Equal([(nint)3], CoverTracker.FullyCovered(
            [Window(1, 0, 0, 400, 600), Window(2, 400, 0, 400, 600), Window(3, 300, 100, 200, 200)]));
        Assert.Empty(CoverTracker.FullyCovered(
            [Window(1, 0, 0, 390, 600), Window(2, 400, 0, 400, 600), Window(3, 300, 100, 200, 200)]));
    }

    [Fact]
    public void See_through_windows_cover_nothing_but_can_be_covered()
    {
        Assert.Empty(CoverTracker.FullyCovered([Window(1, 0, 0, 800, 600, covers: false), Window(2, 100, 100, 200, 200)]));
        Assert.Equal([(nint)2], CoverTracker.FullyCovered([Window(1, 0, 0, 800, 600), Window(2, 100, 100, 200, 200, covers: false)]));
    }

    /// <summary>
    /// A view's original is lifted see-through while it is wholly covered: only what lies on a screen can show, and a
    /// window that is all off the screens isn't one a browser stops drawing for being covered.
    /// </summary>
    [Fact]
    public void Only_the_part_on_a_screen_needs_covering_and_a_window_off_every_screen_isnt_covered()
    {
        Rectangle[] screens = [new(0, 0, 1920, 1080), new(1920, 0, 1920, 1080)];
        Rectangle window = new(-200, 100, 800, 600);
        Assert.True(CoverTracker.IsCovered(window, [new Rectangle(0, 50, 700, 700)], screens));
        Assert.False(CoverTracker.IsCovered(window, [new Rectangle(10, 50, 700, 700)], screens));
        Assert.True(CoverTracker.IsCovered(new Rectangle(1800, 100, 300, 300),
            [new Rectangle(1700, 0, 220, 600), new Rectangle(1920, 0, 400, 600)], screens));
        Assert.False(CoverTracker.IsCovered(new Rectangle(1800, 100, 300, 300), [new Rectangle(1700, 0, 220, 600)], screens));
        Assert.False(CoverTracker.IsCovered(new Rectangle(-900, -900, 300, 300), [], screens));
        Assert.False(CoverTracker.IsCovered(new Rectangle(100, 100, 300, 300), [], screens));
    }

    [Fact]
    public void Results_keep_the_stacking_order_and_a_pass_stays_quick()
    {
        var stack = new List<StackedWindow> { Window(1, 0, 0, 1920, 1080) };
        for (int i = 2; i < 300; i++)
            stack.Add(Window(i, i, i, 400, 300));
        CoverTracker.FullyCovered(stack); // The bound is for a pass, not for compiling it the first time.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        List<nint> covered = CoverTracker.FullyCovered(stack);
        Assert.Equal(Enumerable.Range(2, 298).Select(value => (nint)value), covered);
        Assert.True(clock.ElapsedMilliseconds < 50, $"{clock.ElapsedMilliseconds} ms");
    }
}

public sealed class AnchorPreferenceTests
{
    [Fact]
    public void Older_settings_leave_automatic_Anchors_off()
    {
        AnchorPreferences loaded = AppSettings.Parse("{}").Anchors;
        Assert.False(loaded.Automatic);
        Assert.Empty(loaded.OnlyPrograms);
        Assert.Empty(loaded.ExcludedPrograms);
    }

    [Fact]
    public void Program_lists_match_with_or_without_the_extension()
    {
        var preferences = new AnchorPreferences { ExcludedPrograms = ["Secret.EXE"] };
        Assert.False(preferences.Allows("secret"));
        Assert.True(preferences.Allows("other"));
        var only = new AnchorPreferences { OnlyPrograms = ["browser"], ExcludedPrograms = ["secret"] };
        Assert.True(only.Allows("Browser.exe"));
        Assert.False(only.Allows("other"));
        Assert.Empty((new AnchorPreferences { OnlyPrograms = [" ", ""] }).Validated().OnlyPrograms);
    }
}

public sealed class AnchorPolishTests
{
    [Fact]
    public void The_most_recent_Anchor_is_largest_and_most_solid_and_each_older_one_less_so()
    {
        Assert.Equal((1.0, 1.0), AnchorEmphasis.For(0, 1));
        var steps = Enumerable.Range(0, 5).Select(rank => AnchorEmphasis.For(rank, 5)).ToList();
        Assert.Equal((1.0, 1.0), steps[0]);
        for (int rank = 1; rank < 5; rank++)
        {
            Assert.True(steps[rank].Size < steps[rank - 1].Size);
            Assert.True(steps[rank].Opacity < steps[rank - 1].Opacity);
        }

        Assert.True(steps[4].Size >= 0.69 && steps[4].Opacity >= 0.59, "An old Anchor must stay usable.");
    }

    [Fact]
    public void Near_a_window_means_beside_it_or_inside_at_the_screen_edge_and_skips_taken_spots()
    {
        var area = new Rectangle(0, 0, 1920, 1032);
        Assert.Equal(new Point(508, 100), AnchorGeometry.NearWindow(new Rectangle(100, 100, 400, 300), 48, 8, area, _ => true));
        Assert.Equal(new Point(1844, 100), AnchorGeometry.NearWindow(new Rectangle(1500, 100, 400, 300), 48, 8, area, _ => true));
        Assert.Equal(new Point(508, 156), AnchorGeometry.NearWindow(new Rectangle(100, 100, 400, 300), 48, 8, area, spot => spot.Top != 100));
        Assert.Null(AnchorGeometry.NearWindow(new Rectangle(100, 100, 400, 300), 48, 8, area, _ => false));
    }

    /// <summary>
    /// Free spots are taken column by column from the side, keeping a gap. An Anchor widened by its title reaches over
    /// the next columns, so nothing may go there in its row (until 16 Dec 2026 the next Anchor went under it). On the
    /// right, an Anchor of any size sits the margin from the edge.
    /// </summary>
    [Fact]
    public void Free_spots_keep_clear_of_wide_Anchors_and_the_margin_holds_for_any_size()
    {
        var area = new Rectangle(0, 0, 1920, 1032);
        Point Free(bool left, Size size, params Rectangle[] taken) => AnchorGeometry.FreeSpot(area, left, size, 48, 16, 120, 8, taken);

        Assert.Equal(new Point(1920 - 16 - 48, 120), Free(false, new Size(48, 48)));
        Assert.Equal(new Point(1920 - 16 - 72, 120), Free(false, new Size(72, 72)));
        Assert.Equal(new Point(16, 120), Free(true, new Size(48, 48)));

        var wide = new Rectangle(1920 - 16 - 144, 120, 144, 48);
        Point next = Free(false, new Size(48, 48), wide);
        Assert.False(new Rectangle(next, new Size(48, 48)).IntersectsWith(wide));
        Assert.Equal(new Point(1920 - 16 - 48, 176), next);

        var wideOnTheLeft = new Rectangle(16, 120, 144, 48);
        Point beside = Free(true, new Size(48, 48), wideOnTheLeft, new Rectangle(16, 176, 48, 48));
        Assert.False(new Rectangle(beside, new Size(48, 48)).IntersectsWith(wideOnTheLeft));

        Point wideToo = Free(false, new Size(144, 48), new Rectangle(1920 - 16 - 48, 120, 48, 48));
        Assert.Equal(new Point(1920 - 16 - 144, 176), wideToo);
    }

    /// <summary>The ordinary copy's Anchors travel to the helper as spots; anything out of shape or too many is left out.</summary>
    [Fact]
    public void Anchor_spots_travel_between_the_copies_and_odd_ones_are_dropped()
    {
        Rectangle[] spots = [new(1800, 120, 48, 48), new(-1300, 300, 144, 48)];
        var sent = new HelperLink.Message(HelperLink.Anchors, 2, Spots: HelperLink.Message.From(spots));
        HelperLink.Message received = HelperLink.Decode(HelperLink.Encode(sent))!;
        Assert.Equal(spots, received.SpotRectangles);
        Assert.Equal(2, received.Command);
        Assert.Empty(new HelperLink.Message(HelperLink.Anchors, Spots: [1, 2, 0, 5, 1, 2, 3]).SpotRectangles);
        Assert.Equal(64, HelperLink.Message.From(Enumerable.Repeat(new Rectangle(0, 0, 1, 1), 100)).Length / 4);
    }

    [Fact]
    public void Settings_without_a_look_get_no_background_a_saved_look_stays_and_values_stay_in_range()
    {
        AnchorPreferences old = AppSettings.Parse("{}").Anchors;
        Assert.Equal(AnchorSide.Right, old.Side);
        Assert.Equal(8, old.MaxAutomatic);
        Assert.Equal(48, old.Size);
        Assert.Equal(AnchorLook.NoBackground, old.Style); // The owner, 12 Dec 2026.
        Assert.False(old.AvoidContent);
        Assert.Equal(AnchorLook.Dark, AppSettings.Parse("""{"Anchors":{"Style":0}}""").Anchors.Style);
        AnchorPreferences wild = AppSettings.Parse("""{"Anchors":{"MaxAutomatic":99,"Size":4,"Side":7,"Style":9}}""").Anchors;
        Assert.Equal(20, wild.MaxAutomatic); // The owner, 17 Dec 2026: up from 10.
        Assert.Equal(32, wild.Size);
        Assert.Equal(AnchorSide.Right, wild.Side);
        Assert.Equal(AnchorLook.NoBackground, wild.Style);
    }

}

[Trait("Category", "RealWindows")]
public sealed class AutomaticAnchorTests
{
    private static List<Form> Buttons() => Application.OpenForms.OfType<Form>().Where(form => form.GetType().Name == "AnchorButton").ToList();

    [Fact]
    public void Avoidance_moves_only_automatic_Anchors_and_leaves_them_out_of_capture()
    {
        using var automaticTarget = new TargetProcess(Back);
        using var manualTarget = new TargetProcess(Front);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var anchors = new AnchorSet();
            anchors.Configure(new AnchorPreferences { AvoidContent = true });
            anchors.Toggle(manualTarget.Handle);
            anchors.SyncAutomatic([automaticTarget.Handle]);
            Form manual = Buttons()[0], automatic = Buttons()[1];
            // Windows 10 keeps a No background Anchor in the capture; the check then reads round it (test below).
            bool outOfCapture = User32.GetWindowDisplayAffinity(automatic.Handle, out uint affinity) && affinity == User32.WDA_EXCLUDEFROMCAPTURE;
            Assert.Equal(outOfCapture, ((AnchorButton)automatic).OutOfCapture);
            Assert.True(outOfCapture || Environment.OSVersion.Version.Build < 22000, "Windows 11 left the Anchor in the capture.");
            Point manualAt = manual.Location, automaticAt = automatic.Location;

            bool[,] Busy(Rectangle area)
            {
                int rows = area.Height / 16, columns = area.Width / 16;
                var cells = new bool[rows, columns];
                for (int row = 0; row < rows; row++)
                    for (int column = columns / 2; column < columns; column++)
                        cells[row, column] = true; // Content on the right, a calm left half.
                return cells;
            }

            anchors.AvoidContent(Busy);
            Assert.Equal(manualAt, manual.Location);
            Assert.NotEqual(automaticAt, automatic.Location);
            Assert.True(automatic.Left < Screen.PrimaryScreen!.WorkingArea.Width / 2);

            anchors.Configure(new AnchorPreferences());
            Assert.True(User32.GetWindowDisplayAffinity(automatic.Handle, out affinity) && affinity == User32.WDA_NONE);
        });
    }

    [Fact]
    public void An_Anchor_seen_in_the_capture_is_not_moved_by_its_own_icon()
    {
        using var target = new TargetProcess(Back);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var anchors = new AnchorSet();
            // Avoid content off: the Anchor stays in the capture, as No background does on Windows 10.
            anchors.Configure(new AnchorPreferences());
            anchors.SyncAutomatic([target.Handle]);
            var anchor = (AnchorButton)Buttons()[0];
            Assert.False(anchor.OutOfCapture);
            Point at = anchor.Location;

            bool[,] OnlyItsIcon(Rectangle area)
            {
                var cells = new bool[area.Height / 16, area.Width / 16];
                Rectangle icon = Rectangle.Intersect(anchor.Bounds, area);
                for (int row = (icon.Top - area.Top) / 16; row <= (icon.Bottom - 1 - area.Top) / 16; row++)
                    for (int column = (icon.Left - area.Left) / 16; column <= (icon.Right - 1 - area.Left) / 16; column++)
                        cells[row, column] = true;
                return cells;
            }

            anchors.AvoidContent(OnlyItsIcon);
            Assert.Equal(at, anchor.Location);
        });
    }

    [Fact]
    public void Size_style_side_and_limit_apply_and_recency_shrinks_older_Anchors()
    {
        var targets = Enumerable.Range(0, 4).Select(_ => new TargetProcess(new Rectangle(200, 200, 200, 150))).ToList();
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                using var anchors = new AnchorSet();
                anchors.Configure(new AnchorPreferences { Size = 64, Side = AnchorSide.Left, Style = AnchorLook.Light, MaxAutomatic = 3 });
                anchors.SyncAutomatic(targets.Select(target => target.Handle).ToList());
                List<Form> shown = Buttons();
                Assert.Equal(3, shown.Count);
                // Height, since these test windows share one icon and so each Anchor is widened for its title.
                Assert.Equal(64, shown[0].ClientSize.Height);
                Assert.True(shown[2].ClientSize.Height < shown[1].ClientSize.Height && shown[1].ClientSize.Height < 64);
                Assert.True(shown[2].Opacity < shown[0].Opacity);
                Assert.Equal(Color.FromArgb(240, 240, 240), shown[0].BackColor);
                Assert.True(shown[0].Left < Screen.PrimaryScreen!.WorkingArea.Width / 2);
            });
        }
        finally { targets.ForEach(target => target.Dispose()); }
    }

    [Fact]
    public void An_Anchor_marks_a_window_that_has_a_view()
    {
        using var target = new TargetProcess(Back);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            bool hasView = false;
            using var anchors = new AnchorSet(new AnchorHost { HasStandIn = _ => hasView });
            // A look with a background: DrawToBitmap can't see the layered picture of No background.
            var dark = new AnchorPreferences { Style = AnchorLook.Dark };
            anchors.Configure(dark);
            anchors.Toggle(target.Handle);
            Form button = Buttons()[0];
            using var plain = new Bitmap(button.Width, button.Height);
            button.DrawToBitmap(plain, new Rectangle(Point.Empty, button.Size));
            hasView = true;
            anchors.Configure(dark);
            using var marked = new Bitmap(button.Width, button.Height);
            button.DrawToBitmap(marked, new Rectangle(Point.Empty, button.Size));
            Assert.NotEqual(plain.GetPixel(button.Width - 2, button.Height - 2), marked.GetPixel(button.Width - 2, button.Height - 2));
        });
    }

    private static readonly Rectangle Back = new(300, 240, 300, 200);
    private static readonly Rectangle Front = new(240, 180, 500, 400);

    private static void Pump(int milliseconds, Func<bool>? until = null)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < end && until?.Invoke() != true)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }

    private static AutomaticAnchors Automatic(AnchorSet anchors, params nint[] only) =>
        new(anchors, only.Contains, () => false);

    [Fact]
    public void There_is_no_hook_while_off_and_the_hook_goes_when_turned_off()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            int before = WindowEvents.Active;
            using var anchors = new AnchorSet();
            using var automatic = Automatic(anchors);
            automatic.Configure(false);
            Assert.Equal(before, WindowEvents.Active);
            Assert.Null(automatic.Events);
            automatic.Configure(true);
            Assert.Equal(before + 1, WindowEvents.Active);
            automatic.Configure(true);
            Assert.Equal(before + 1, WindowEvents.Active);
            automatic.Configure(false);
            Assert.Equal(before, WindowEvents.Active);
        });
    }

    [Fact]
    public void An_Anchor_follows_a_window_being_covered_and_uncovered_within_the_time_allowed()
    {
        using var hidden = new TargetProcess(Back);
        using var cover = new TargetProcess(Front, "1E64C8");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var anchors = new AnchorSet();
            using var automatic = Automatic(anchors, hidden.Handle);
            User32.SetWindowPos(cover.Handle, 0, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
            User32.SetWindowPos(hidden.Handle, cover.Handle, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
            automatic.Configure(true);
            Assert.Equal([hidden.Handle], anchors.Automatic);
            Assert.False(anchors.HasManual(hidden.Handle));

            // Uncovered by lowering the cover: Windows 10 keeps another process's window from being raised over the
            // window in front unless this one may bring windows forward, which depends on the tests run before.
            User32.SetWindowPos(cover.Handle, User32.HWND_BOTTOM, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Pump(2000, () => anchors.Automatic.Count == 0);
            Assert.Empty(anchors.Automatic);
            Assert.True(clock.ElapsedMilliseconds < 300, $"Took {clock.ElapsedMilliseconds} ms to go.");

            User32.SetWindowPos(hidden.Handle, cover.Handle, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
            clock.Restart();
            Pump(2000, () => anchors.Automatic.Count == 1);
            Assert.Single(anchors.Automatic);
            Assert.True(clock.ElapsedMilliseconds < 300, $"Took {clock.ElapsedMilliseconds} ms to come.");
        });
    }

    [Fact]
    public void A_kept_Anchor_stays_when_uncovered_and_a_removed_one_stays_away_until_then()
    {
        using var hidden = new TargetProcess(Back);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var anchors = new AnchorSet();
            anchors.SyncAutomatic([hidden.Handle]);
            Assert.True(anchors.Toggle(hidden.Handle));
            Assert.True(anchors.HasManual(hidden.Handle));
            anchors.SyncAutomatic([]);
            Assert.True(anchors.HasManual(hidden.Handle));
            Assert.False(anchors.Toggle(hidden.Handle));

            anchors.SyncAutomatic([hidden.Handle]);
            Application.OpenForms.OfType<Form>().Single(form => form.GetType().Name == "AnchorButton").Close();
            Assert.Empty(anchors.Automatic);
            anchors.SyncAutomatic([hidden.Handle]);
            Assert.Empty(anchors.Automatic);
            anchors.SyncAutomatic([]);
            anchors.SyncAutomatic([hidden.Handle]);
            Assert.Single(anchors.Automatic);
        });
    }

    [Fact]
    public void A_paused_pass_shows_nothing()
    {
        using var hidden = new TargetProcess(Back);
        using var cover = new TargetProcess(Front, "1E64C8");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var anchors = new AnchorSet();
            anchors.SyncAutomatic([hidden.Handle]);
            using var automatic = new AutomaticAnchors(anchors, _ => true, () => true);
            automatic.Pass();
            Assert.All(Buttons(), button => Assert.False(button.Visible));
        });
    }

    /// <summary>
    /// A full-screen app pauses automatic Anchors. Until 16 Dec 2026 the pause removed them all and forgot which ones the
    /// person had removed, so those came back after every game, and a dragged one lost its place.
    /// </summary>
    [Fact]
    public void A_pause_keeps_what_the_person_did_to_automatic_Anchors()
    {
        using var dismissed = new TargetProcess(Back);
        using var dragged = new TargetProcess(new Rectangle(320, 260, 200, 150));
        using var cover = new TargetProcess(Front, "1E64C8");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            User32.SetWindowPos(cover.Handle, 0, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
            foreach (nint under in new[] { dismissed.Handle, dragged.Handle })
                User32.SetWindowPos(under, cover.Handle, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
            bool paused = false;
            using var anchors = new AnchorSet();
            using var automatic = new AutomaticAnchors(anchors, window => window == dismissed.Handle || window == dragged.Handle, () => paused);
            automatic.Pass();
            Assert.Equal(new[] { dismissed.Handle, dragged.Handle }.Order(), anchors.Automatic.Order());

            Buttons().Cast<AnchorButton>().Single(button => button.Target == dismissed.Handle).Close();
            AnchorButton moved = Buttons().Cast<AnchorButton>().Single(button => button.Target == dragged.Handle);
            Point dropped = new(moved.Left - 200, moved.Top + 100);
            moved.MoveTo(dropped);

            paused = true;
            automatic.Pass();
            Assert.False(moved.Visible);
            paused = false;
            automatic.Pass();
            Assert.Equal([dragged.Handle], anchors.Automatic);
            Assert.True(moved.Visible);
            Assert.Equal(dropped, moved.Location);
        });
    }

    /// <summary>
    /// Automatic Anchors stand in a column, the most recent at the top, and close up when one goes; an Anchor the
    /// person added keeps its spot and the automatic ones flow round it.
    /// </summary>
    [Fact]
    public void Automatic_Anchors_stand_most_recent_first_and_close_up()
    {
        var targets = new List<TargetProcess>();
        using var manual = new TargetProcess(new Rectangle(500, 200, 200, 150), "1E64C8", "A window of its own");
        try
        {
            for (int i = 0; i < 3; i++) targets.Add(new TargetProcess(new Rectangle(200, 200, 200, 150)));
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                using var anchors = new AnchorSet();
                anchors.Configure(new AnchorPreferences { Style = AnchorLook.Dark, RecencyEmphasis = false });
                anchors.Toggle(manual.Handle);
                Rectangle manualAt = anchors.ButtonOf(manual.Handle)!.Bounds;
                List<nint> handles = [.. targets.Select(target => target.Handle)];
                anchors.SyncAutomatic(handles);
                int[] tops = [.. handles.Select(handle => anchors.ButtonOf(handle)!.Top)];
                Assert.True(tops[0] < tops[1] && tops[1] < tops[2], string.Join(", ", tops));
                Assert.Equal((manualAt.Right, manualAt.Top), (anchors.ButtonOf(manual.Handle)!.Right, anchors.ButtonOf(manual.Handle)!.Top));
                AssertApart(anchors);

                anchors.SyncAutomatic([handles[2], handles[1]]);
                Assert.Equal(tops[0], anchors.ButtonOf(handles[2])!.Top);
                Assert.Equal(tops[1], anchors.ButtonOf(handles[1])!.Top);
                AssertApart(anchors);
            });
        }
        finally { targets.ForEach(target => target.Dispose()); }
    }

    /// <summary>Anchors of one program stay square and apart, the first in the column nearest the side.</summary>
    [Fact]
    public void Anchors_of_one_program_stay_square_and_apart()
    {
        var targets = new List<TargetProcess>();
        try
        {
            for (int i = 0; i < 3; i++) targets.Add(new TargetProcess(new Rectangle(200, 200, 200, 150)));
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                using var anchors = new AnchorSet();
                anchors.Configure(new AnchorPreferences { Size = 72, Style = AnchorLook.Dark });
                foreach (TargetProcess target in targets) anchors.Toggle(target.Handle);
                Assert.All(anchors.Buttons, button => Assert.Equal(button.Width, button.Height));
                AssertApart(anchors);
                Rectangle area = Screen.FromHandle(targets[0].Handle).WorkingArea;
                Assert.Contains(anchors.Buttons, button => button.Right == area.Right - Dpi.Scale(16, Dpi.Of(button.Handle)));
            });
        }
        finally { targets.ForEach(target => target.Dispose()); }
    }

    /// <summary>An Anchor the person dragged comes back to the same spot when it goes and is made again.</summary>
    [Fact]
    public void A_dragged_Anchor_comes_back_where_it_was_put()
    {
        using var target = new TargetProcess(Back);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var anchors = new AnchorSet();
            anchors.Toggle(target.Handle);
            Rectangle area = Screen.FromHandle(target.Handle).WorkingArea;
            Point put = new(area.Left + 400, area.Top + 300);
            anchors.ButtonOf(target.Handle)!.MoveTo(put);
            Assert.False(anchors.Toggle(target.Handle));
            Assert.True(anchors.Toggle(target.Handle));
            Assert.Equal(put, anchors.ButtonOf(target.Handle)!.Location);

            anchors.ButtonOf(target.Handle)!.MoveTo(new Point(area.Right + 5000, area.Top + 300));
            anchors.Configure(new AnchorPreferences());
            Assert.True(Screen.AllScreens.Any(screen => screen.WorkingArea.Contains(anchors.ButtonOf(target.Handle)!.Bounds)),
                "An Anchor off every display wasn't brought back.");
        });
    }

    /// <summary>
    /// With Run as administrator the helper's Anchors give way to the ordinary copy's: they keep off its spots, and
    /// its automatic ones count against the one limit (until 16 Dec 2026 the two lay on each other and could show twice
    /// the limit).
    /// </summary>
    [Fact]
    public void The_helpers_Anchors_keep_off_the_ordinary_copys_and_share_its_limit()
    {
        var targets = new List<TargetProcess>();
        try
        {
            for (int i = 0; i < 3; i++) targets.Add(new TargetProcess(new Rectangle(200, 200, 200, 150)));
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                Rectangle area = Screen.FromHandle(targets[0].Handle).WorkingArea;
                int dpi = Dpi.Of(targets[0].Handle);
                Rectangle[] ordinary = [new(area.Right - Dpi.Scale(16 + 48, dpi), area.Top + Dpi.Scale(120, dpi), Dpi.Scale(48, dpi), Dpi.Scale(48, dpi))];
                int ordinaryAutomatic = 1;
                using var anchors = new AnchorSet(new AnchorHost { Elsewhere = () => ordinary, AutomaticElsewhere = () => ordinaryAutomatic });
                anchors.Configure(new AnchorPreferences { MaxAutomatic = 3, RecencyEmphasis = false });
                anchors.SyncAutomatic([.. targets.Select(target => target.Handle)]);
                Assert.Equal(2, anchors.Automatic.Count);
                Assert.All(anchors.Buttons, button => Assert.False(button.Bounds.IntersectsWith(ordinary[0]), $"{button.Bounds} lies on {ordinary[0]}."));

                ordinaryAutomatic = 0;
                ordinary = [anchors.Buttons.First().Bounds];
                anchors.Rearrange();
                Assert.All(anchors.Buttons, button => Assert.False(button.Bounds.IntersectsWith(ordinary[0])));
                anchors.SyncAutomatic([.. targets.Select(target => target.Handle)]);
                Assert.Equal(3, anchors.Automatic.Count);
            });
        }
        finally { targets.ForEach(target => target.Dispose()); }
    }

    /// <summary>Restore all takes away the Anchors the person added; automatic ones are no change to a window and stay.</summary>
    [Fact]
    public void Restore_all_leaves_automatic_Anchors()
    {
        using var covered = new TargetProcess(Back);
        using var added = new TargetProcess(Front);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var anchors = new AnchorSet();
            anchors.Toggle(added.Handle);
            anchors.SyncAutomatic([covered.Handle]);
            anchors.RemoveAllManual();
            Assert.False(anchors.HasAny(added.Handle));
            Assert.Equal([covered.Handle], anchors.Automatic);
        });
    }

    /// <summary>
    /// An automatic Anchor's menu can keep it, and then it stays when its window comes into sight. Its menu also opens a
    /// view or a tile for the window through the app's own commands.
    /// </summary>
    [Fact]
    public void An_automatic_Anchor_can_be_kept_and_its_menu_offers_a_view_and_a_tile()
    {
        using var hidden = new TargetProcess(Back);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var ran = new List<(AppCommand, nint)>();
            using var anchors = new AnchorSet(new AnchorHost { Run = (command, window) => ran.Add((command, window)), IsOn = (_, _) => false });
            anchors.SyncAutomatic([hidden.Handle]);
            AnchorButton button = anchors.ButtonOf(hidden.Handle)!;
            ToolStripMenuItem Item(string text) => button.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == text);
            Item(CommandCatalog.Name(AppCommand.OpenPip)).PerformClick();
            Item(CommandCatalog.Name(AppCommand.ToggleShrink)).PerformClick();
            Assert.Equal([(AppCommand.OpenPip, hidden.Handle), (AppCommand.ToggleShrink, hidden.Handle)], ran);
            Assert.True(button.CanKeep!());

            Item(Localization.UiText.T("anchor.keep")).PerformClick();
            Assert.True(anchors.HasManual(hidden.Handle));
            Assert.False(button.CanKeep!());
            anchors.SyncAutomatic([]);
            Assert.True(anchors.HasManual(hidden.Handle));
            Assert.Same(button, anchors.ButtonOf(hidden.Handle));
        });
    }

    /// <summary>With the choice on, a minimized window gets an automatic Anchor too; off, as before, it doesn't.</summary>
    [Fact]
    public void Minimized_windows_get_an_automatic_Anchor_when_asked()
    {
        using var target = new TargetProcess(Back);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            User32.ShowWindow(target.Handle, 6); // SW_MINIMIZE
            Assert.True(Desktop.WaitFor(() => User32.IsIconic(target.Handle), 3000, Application.DoEvents));
            using var anchors = new AnchorSet();
            using var automatic = Automatic(anchors, target.Handle);
            automatic.Configure(true);
            Assert.Empty(anchors.Automatic);
            automatic.Configure(true, minimized: true);
            Assert.Equal([target.Handle], anchors.Automatic);
            automatic.Configure(true);
            Assert.Empty(anchors.Automatic);
        });
    }

    /// <summary>
    /// An Anchor set beside its window moves with the window, as Windows reports each move; one the person put somewhere
    /// stays there. A file dragged over an Anchor goes to the host's drop handling (a view, when the window has one).
    /// </summary>
    [Fact]
    public void An_Anchor_beside_its_window_follows_it_and_a_drag_goes_where_it_can_be_dropped()
    {
        using var target = new TargetProcess(new Rectangle(200, 200, 300, 200));
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var dropped = new List<nint>();
            using var anchors = new AnchorSet(new AnchorHost { ShowForDrop = dropped.Add });
            anchors.Configure(new AnchorPreferences { Side = AnchorSide.NearWindow, Style = AnchorLook.Dark });
            anchors.Toggle(target.Handle);
            AnchorButton button = anchors.ButtonOf(target.Handle)!;
            int gap = button.Left - 500;
            Assert.InRange(gap, 0, 40);

            User32.SetWindowPos(target.Handle, 0, 400, 300, 0, 0, User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
            Assert.True(Desktop.WaitFor(() => button.Left == 700 + gap, 3000, Application.DoEvents), $"The Anchor stayed at {button.Location}.");

            Rectangle area = Screen.FromHandle(target.Handle).WorkingArea;
            var put = new Point(area.Left + 100, area.Top + 150);
            button.MoveTo(put);
            anchors.Configure(new AnchorPreferences { Side = AnchorSide.NearWindow, Style = AnchorLook.Dark });
            User32.SetWindowPos(target.Handle, 0, 300, 250, 0, 0, User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
            Desktop.WaitFor(() => false, 500, Application.DoEvents);
            Assert.Equal(put, button.Location);

            typeof(AnchorButton).GetMethod("OnDragEnter", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(button, [new DragEventArgs(new DataObject(), 0, 0, 0, DragDropEffects.All, DragDropEffects.None)]);
            Assert.Equal([target.Handle], dropped);
        });
    }

    /// <summary>A saved setup's Anchor comes back where the person had put it; a spot no longer on a display is ignored.</summary>
    [Fact]
    public void A_saved_setups_Anchor_goes_where_it_was_put()
    {
        using var target = new TargetProcess(Back);
        using var other = new TargetProcess(Front);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Rectangle area = Screen.FromHandle(target.Handle).WorkingArea;
            Point put = new(area.Left + 333, area.Top + 222);
            using var anchors = new AnchorSet();
            anchors.AddManual(target.Handle, put);
            Assert.Equal(put, anchors.ButtonOf(target.Handle)!.Location);
            Assert.True(anchors.ButtonOf(target.Handle)!.Placed);

            anchors.AddManual(other.Handle, new Point(area.Right + 9000, area.Top));
            Assert.True(area.Contains(anchors.ButtonOf(other.Handle)!.Bounds));

            // The setup's one spot, for a third window of the program: taken, so it goes where there is room.
            using var third = new TargetProcess(new Rectangle(260, 260, 200, 150));
            anchors.AddManual(third.Handle, put);
            Assert.False(anchors.ButtonOf(third.Handle)!.Bounds.IntersectsWith(anchors.ButtonOf(target.Handle)!.Bounds));

            anchors.SyncAutomatic([]);
            Assert.True(anchors.HasManual(target.Handle) && anchors.HasManual(other.Handle));
        });
    }

    /// <summary>
    /// An automatic Anchor kept while a full-screen app pauses them shows again when the pause ends (until 16 Dec 2026 it
    /// stayed hidden for good: the pause only showed automatic ones again).
    /// </summary>
    [Fact]
    public void An_Anchor_kept_during_a_pause_shows_when_it_ends()
    {
        using var hidden = new TargetProcess(Back);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var anchors = new AnchorSet();
            anchors.SyncAutomatic([hidden.Handle]);
            AnchorButton button = anchors.ButtonOf(hidden.Handle)!;
            anchors.PauseAutomatic(true);
            Assert.False(button.Visible);
            Assert.True(anchors.Toggle(hidden.Handle));
            Assert.True(anchors.HasManual(hidden.Handle));
            Assert.True(button.Visible);
            anchors.PauseAutomatic(false);
            Assert.True(button.Visible);
        });
    }

    /// <summary>
    /// Near the window, a minimized window has nothing to sit beside (Windows parks it far off), so its Anchor goes in the
    /// column: on a display, apart from the others, and it stays there.
    /// </summary>
    [Fact]
    public void Near_the_window_Anchors_of_minimized_windows_stay_on_a_display()
    {
        var targets = new List<TargetProcess>();
        try
        {
            for (int i = 0; i < 2; i++) targets.Add(new TargetProcess(new Rectangle(200 + 40 * i, 200, 200, 150)));
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                foreach (TargetProcess target in targets) User32.ShowWindow(target.Handle, 6); // SW_MINIMIZE
                Assert.True(Desktop.WaitFor(() => targets.All(target => User32.IsIconic(target.Handle)), 3000, Application.DoEvents));
                using var anchors = new AnchorSet();
                anchors.Configure(new AnchorPreferences { Side = AnchorSide.NearWindow, Style = AnchorLook.Dark });
                foreach (TargetProcess target in targets) anchors.Toggle(target.Handle);
                anchors.Configure(new AnchorPreferences { Side = AnchorSide.NearWindow, Style = AnchorLook.Dark });
                anchors.Configure(new AnchorPreferences { Side = AnchorSide.NearWindow, Style = AnchorLook.Dark });
                Assert.All(anchors.Buttons, button => Assert.True(Screen.AllScreens.Any(screen => screen.WorkingArea.Contains(button.Bounds)),
                    $"{button.Bounds} is off every display."));
                AssertApart(anchors);
            });
        }
        finally { targets.ForEach(target => target.Dispose()); }
    }

    private static void AssertApart(AnchorSet anchors)
    {
        AnchorButton[] all = [.. anchors.Buttons];
        for (int i = 0; i < all.Length; i++)
            for (int j = i + 1; j < all.Length; j++)
                Assert.False(all[i].Bounds.IntersectsWith(all[j].Bounds), $"{all[i].Bounds} and {all[j].Bounds} overlap.");
    }

    [Fact]
    public void Only_the_limit_of_covered_windows_get_an_Anchor()
    {
        var targets = Enumerable.Range(0, 9).Select(_ => new TargetProcess(new Rectangle(200, 200, 200, 150))).ToList();
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                using var anchors = new AnchorSet();
                List<nint> handles = targets.Select(target => target.Handle).ToList();
                anchors.SyncAutomatic(handles);
                Assert.Equal(handles.Take(8).Order(), anchors.Automatic.Order());
            });
        }
        finally { targets.ForEach(target => target.Dispose()); }
    }
}
