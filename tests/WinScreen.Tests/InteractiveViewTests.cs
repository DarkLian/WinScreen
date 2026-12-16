using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

public sealed class PressRuleTests
{
    [Theory]
    [InlineData(1, true)]   // Content.
    [InlineData(5, true)]   // A native menu bar.
    [InlineData(6, true)]   // Scroll bars.
    [InlineData(7, true)]
    [InlineData(2, false)]  // Title bar.
    [InlineData(3, false)]  // System menu.
    [InlineData(8, false)]  // Minimize, maximize and close.
    [InlineData(9, false)]
    [InlineData(20, false)]
    [InlineData(10, false)] // Every resize edge and corner.
    [InlineData(11, false)]
    [InlineData(12, false)]
    [InlineData(13, false)]
    [InlineData(14, false)]
    [InlineData(15, false)]
    [InlineData(16, false)]
    [InlineData(17, false)]
    [InlineData(0, false)]  // Nowhere, transparent and error.
    [InlineData(-1, false)]
    [InlineData(-2, false)]
    public void Only_content_takes_a_press(int hit, bool reaches) =>
        Assert.Equal(reaches, PressRules.ReachesContent(hit));

    [Theory]
    [InlineData(20, MouseButtons.Left, CaptionAction.Close)]
    [InlineData(8, MouseButtons.Left, CaptionAction.Minimize)]
    [InlineData(9, MouseButtons.Left, CaptionAction.GoToOriginal)]
    [InlineData(3, MouseButtons.Left, CaptionAction.Menu)]
    [InlineData(3, MouseButtons.Right, CaptionAction.Menu)]
    [InlineData(2, MouseButtons.Right, CaptionAction.Menu)]
    [InlineData(2, MouseButtons.Left, null)]   // The title bar moves the view.
    [InlineData(20, MouseButtons.Right, null)] // Only a left click presses a button.
    [InlineData(13, MouseButtons.Left, null)]  // A border.
    [InlineData(1, MouseButtons.Left, null)]   // Content.
    public void The_originals_caption_controls_act_on_the_view(int hit, MouseButtons button, CaptionAction? action) =>
        Assert.Equal(action, PressRules.CaptionActionFor(hit, button));

    [Theory]
    [InlineData(10, true)]
    [InlineData(17, true)]
    [InlineData(18, true)]
    [InlineData(2, false)]
    [InlineData(20, false)]
    public void Borders_and_corners_do_nothing(int hit, bool border) => Assert.Equal(border, PressRules.IsBorder(hit));

}

/// <summary>Real pointer input on the live desktop, limited to these tests' own windows.</summary>
[Trait("Category", "Interactive")]
public sealed class InteractiveViewTests
{
    private static readonly Rectangle SourceSpot = new(120, 120, 500, 400);

    /// <summary>Runs the steps on a worker with the view's thread pumping, as in the app.</summary>
    private static void Drive(TargetProcess source, Action<PipWindow, Func<Action, bool>> steps, Point? viewAt = null) =>
        Drive(source.Handle, steps, viewAt);

    private static void Drive(nint source, Action<PipWindow, Func<Action, bool>> steps, Point? viewAt = null, WindowController? windows = null)
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var view = new PipWindow(source, windows ?? new WindowController([]));
            var problems = new List<string>();
            view.Problem += problems.Add;
            view.Notice += problems.Add;
            view.ShowOnTop();
            view.Location = viewAt ?? new Point(1100, 500);
            view.SetInteractive(true);
            Assert.True(view.KeepsUpdating,
                $"Interactive source was not concealed: {string.Join("; ", problems)}; source=0x{source:X}; view={view.Bounds}");
            Application.DoEvents();
            bool Ui(Action action)
            {
                view.Invoke(action);
                return true;
            }

            Exception? failure = null;
            Point home = Desktop.CursorPosition();
            var driver = new Thread(() =>
            {
                try { steps(view, Ui); }
                catch (Exception exception) { failure = exception; }
                finally { Desktop.MoveMouse(home); }
            });
            driver.Start();
            while (driver.IsAlive)
            {
                Application.DoEvents();
                Thread.Sleep(2);
            }

            PipStateProblem stateProblem = view.FirstStateProblem; // Every change of mode on the way was checked.
            int unexpected = view.UnexpectedModes; // And every request came out where ViewState.Apply says.
            if (!view.IsDisposed) view.Close();
            if (failure is not null)
                throw new Xunit.Sdk.XunitException(failure.ToString());
            Assert.Equal(PipStateProblem.None, stateProblem);
            Assert.Equal(0, unexpected);
        });
    }

    private static void Hover(Point point, PipWindow view)
    {
        Desktop.MoveMouse(new Point(point.X - 1, point.Y));
        Thread.Sleep(30);
        Desktop.MoveMouse(point);
        Assert.True(AdministratorFront.WaitForVisit(view, 2000),
            $"The visit didn't start: pointer={Desktop.CursorPosition()}; view={view.Bounds}; visible={view.Visible}; {view.StateDescription}; " +
            $"in front {Desktop.FrontDescription()}; last visit ended: {view.LastVisitEnd}; first press: {AdministratorFront.LastFirstPress}; released before the test: '{AdministratorFront.LastReleased}'; {view.DiagnosticSnapshot}");
        Thread.Sleep(100);
    }

    private static void Slide(Point to)
    {
        Desktop.SlideMouse(to);
        Thread.Sleep(60);
    }

    /// <summary>
    /// Turning Enhanced hover on or off during a visit ends it and begins the next. The first visit's callbacks are
    /// posted, so one that comes late (its pointer-left, while its worker stops) must not end the visit that followed.
    /// </summary>
    [Fact]
    public void A_restarted_visit_is_not_ended_by_the_one_before()
    {
        using var source = new TargetProcess(SourceSpot);
        Drive(source, (view, ui) =>
        {
            Rectangle frame = view.Invoke(() => view.Bounds);
            Hover(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), view);
            PipInteraction first = view.LiveInteraction!;
            PipInteraction? second = null;
            ui(() =>
            {
                view.SetEnhancedHover(true);
                second = view.LiveInteraction;
                var left = (Action?)typeof(PipInteraction)
                    .GetField(nameof(PipInteraction.Left), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .GetValue(first);
                left!.Invoke();
            });
            Assert.True(second is not null && second != first, "Enhanced hover didn't begin a new visit: " + view.LastVisitEnd);
            Thread.Sleep(200);
            Assert.True(ReferenceEquals(second, view.Invoke(() => view.LiveInteraction)),
                "The first visit's late pointer-left ended the next one: " + view.LastVisitEnd);
        });
    }

    /// <summary>
    /// Every pointer move on the desktop waits for the hook, and Windows drops a hook that answers slowly. An app
    /// that is busy for a moment (not yet "not responding") must not slow the hook down.
    /// </summary>
    [Fact]
    public void A_busy_app_in_a_view_never_slows_the_pointer()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Drive(source, (view, _) =>
        {
            Rectangle frame = view.Bounds;
            Hover(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), view);
            PipInteraction live = view.LiveInteraction!;
            source.Hang();
            try
            {
                for (int i = 0; i < 80; i++)
                {
                    Desktop.SlideMouse(new Point(frame.Left + 30 + i * (frame.Width - 60) / 80, frame.Top + frame.Height / 2 + (i % 7) * 4));
                    Thread.Sleep(10);
                    if (i == 40) { Desktop.MouseButton(true); Thread.Sleep(20); Desktop.MouseButton(false); }
                }
            }
            finally { source.Unhang(); }
            string timing = live.Timing.ToString();
            Assert.True(live.Timing.Max < TimeSpan.FromMilliseconds(15), timing + "; visit ended: " + view.LastVisitEnd);
            Assert.True(view.LiveInteraction is not null, "A busy app ended the visit: " + view.LastVisitEnd + "; " + timing);
        });
    }

    /// <summary>An app that dies while a button is held through its view: the visit, its hook and threads end, the view closes.</summary>
    [Fact]
    public void An_app_killed_mid_press_ends_the_visit_and_leaves_nothing_behind()
    {
        var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        int threadsBefore = System.Diagnostics.Process.GetCurrentProcess().Threads.Count;
        PipWindow? closedView = null;
        Drive(source, (view, _) =>
        {
            closedView = view;
            Rectangle frame = view.Bounds;
            Hover(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), view);
            Desktop.MouseButton(true);
            Thread.Sleep(100);
            source.Dispose(); // Killed, with the press still held.
            Thread.Sleep(200);
            Desktop.MouseButton(false);
            Assert.True(Desktop.WaitFor(() => view.LiveInteraction is null, 2000), "The visit outlived its app.");
            Assert.True(Desktop.WaitFor(() => PipInteraction.Active == 0, 2000), "The hook stayed.");
            Assert.True(Desktop.WaitFor(() => view.IsDisposed || !view.Visible, 3000), "The view stayed open.");
        });
        Assert.True(closedView!.IsDisposed || !closedView.Visible);
        // The visit's hook, input and popup threads are gone (other tests' threads may come and go: allow a little).
        Assert.True(Desktop.WaitFor(() => System.Diagnostics.Process.GetCurrentProcess().Threads.Count <= threadsBefore + 2, 3000),
            $"Threads: {threadsBefore} before, {System.Diagnostics.Process.GetCurrentProcess().Threads.Count} after.");
    }

    /// <summary>
    /// While the pointer is on a view, its thread shares input state with the app's. When the app stops answering,
    /// that must not stall WinScreen: sharing stops within a moment, leaving works, and the view's own thread
    /// still answers at once.
    /// </summary>
    [Fact]
    public void A_busy_app_stops_sharing_input_and_never_stalls_the_view()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Drive(source, (view, _) =>
        {
            Rectangle frame = view.Bounds;
            Hover(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), view);
            PipInteraction live = view.LiveInteraction!;
            Assert.True(live.SharesInput, "Input wasn't shared at the start of the visit.");
            source.Hang();
            try
            {
                for (int i = 0; i < 6; i++) { Desktop.NudgeMouse(i % 2 == 0 ? 2 : -2, 0); Thread.Sleep(40); }
                Assert.True(Desktop.WaitFor(() => !live.SharesInput, 1000), "Input stayed shared with a busy app.");
                var clock = System.Diagnostics.Stopwatch.StartNew();
                view.Invoke(() => { });
                Assert.True(clock.ElapsedMilliseconds < 500, $"The view's thread took {clock.ElapsedMilliseconds} ms to answer.");
                Desktop.SlideMouse(new Point(frame.Left - 60, frame.Top - 60));
                Assert.True(Desktop.WaitFor(() => view.LiveInteraction is null, 1000), "The visit didn't end while the app was busy.");
            }
            finally { source.Unhang(); }
            // Once it answers again, a new visit shares input again.
            Hover(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), view);
            Assert.True(Desktop.WaitFor(() => view.LiveInteraction?.SharesInput == true, 2000), "Sharing didn't come back.");
        });
    }

    /// <summary>
    /// An app that hides the pointer, as a video in full screen does while it rests, and then is busy for a moment:
    /// sharing stops, so the app's shape no longer reaches the pointer, and the view must show its own. Someone's
    /// pointer stayed hidden over a view of YouTube in full screen (reported 9 Dec 2026).
    /// </summary>
    [Fact]
    public void A_pointer_hidden_by_an_app_that_turns_busy_shows_again_over_the_view()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        source.HidePointer();
        Drive(source, (view, _) =>
        {
            Rectangle frame = view.Bounds;
            Hover(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), view);
            PipInteraction live = view.LiveInteraction!;
            for (int i = 0; i < 4; i++) { Desktop.NudgeMouse(i % 2 == 0 ? 2 : -2, 0); Thread.Sleep(40); }
            // While input is shared the app decides, and it hides the pointer.
            Assert.True(Desktop.WaitFor(() => !PointerShows(), 1000), "The app's hidden pointer didn't reach the view.");
            source.Hang();
            try
            {
                for (int i = 0; i < 6; i++) { Desktop.NudgeMouse(i % 2 == 0 ? 2 : -2, 0); Thread.Sleep(40); }
                Assert.True(Desktop.WaitFor(() => !live.SharesInput, 1000), "Input stayed shared with a busy app.");
                for (int i = 0; i < 4; i++) { Desktop.NudgeMouse(i % 2 == 0 ? 2 : -2, 0); Thread.Sleep(40); }
                Assert.True(Desktop.WaitFor(PointerShows, 1000), "The pointer stayed hidden over the view of a busy app.");
            }
            finally { source.Unhang(); }
        });
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct CursorInfo { public int Size, Flags; public nint Cursor; public int X, Y; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);

    private static bool PointerShows()
    {
        var info = new CursorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<CursorInfo>() };
        return GetCursorInfo(ref info) && (info.Flags & 1) != 0 && info.Cursor != 0;
    }

    /// <summary>
    /// A press on an app Windows calls not responding isn't counted as delivered, and isn't left queued to act
    /// on its own when the app catches up, long after the user moved on.
    /// </summary>
    [Fact]
    public void A_press_on_an_app_that_is_not_responding_is_reported_and_never_acts_later()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Drive(source, (view, _) =>
        {
            Rectangle frame = view.Bounds;
            var inside = new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2);
            Hover(inside, view);
            source.Hang();
            try
            {
                // Windows calls a window not responding after five seconds without reading its messages.
                Assert.True(Desktop.WaitFor(() => IsHungAppWindow(source.Handle), 9000), "The target never counted as not responding.");
                for (int i = 0; i < 3; i++) { Desktop.NudgeMouse(i % 2 == 0 ? 1 : -1, 0); Thread.Sleep(30); }
                Thread.Sleep(200);
                // Either the visit is still on and reports the press as not delivered, or Windows' not-responding
                // window ended it and the press stays with the view. Both are safe; a delivered press is not.
                PipInteraction? during = view.LiveInteraction;
                Desktop.MouseButton(true);
                Desktop.MouseButton(false);
                if (during is not null)
                {
                    Assert.True(Desktop.WaitFor(() => during.Log.Count > 0, 2000), "The press got no outcome.");
                    Assert.Equal(PressOutcome.Unconfirmed, during.Log.Single().Outcome);
                    // A second one in a row: the view says the clicks aren't getting through, and offers the original.
                    Desktop.MouseButton(true);
                    Desktop.MouseButton(false);
                    if (Desktop.WaitFor(() => during.Log.Count > 1, 2000) && during.Log[1].Outcome == PressOutcome.Unconfirmed)
                        Assert.True(Desktop.WaitFor(() => view.ChipShown is PipChipState.OriginalOffered or PipChipState.AlwaysOriginalOffered, 2000),
                            "Two presses in a row didn't get through, and the view didn't say so.");
                }
                else
                {
                    Assert.False(string.IsNullOrEmpty(view.LastVisitEnd), "The visit ended without a reason.");
                    Assert.DoesNotContain(PressOutcome.Delivered, view.PressOutcomes);
                }
            }
            finally { source.Unhang(); }
            Assert.Null(source.NextReport(1500)); // Nothing arrives once it reads its messages again.
        });
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsHungAppWindow(nint window);

    // The "first minute" sequences agreed on 23 Nov (PIP-544): a view's actions and the window in front in several
    // orders. Drive checks every change of mode against the table (FirstStateProblem, UnexpectedModes); here no visit
    // may end within 300 ms of starting more than once, as the ones that ended at once used to. The pointer moves as
    // input (SlideMouse): a position set without input never reaches the visit's hook, which then ends the visit
    // (HookLost) as it should.
    [Theory]
    [InlineData("hover,away,front,hover,minimize,restore,hover,watch,interactive,hover")]
    [InlineData("front,hover,watch,shown,hidden,interactive,hover,minimize,restore,front,hover")]
    [InlineData("minimize,restore,hover,front,away,watch,shown,interactive,hover,away")]
    public void The_first_minute_of_a_view_keeps_its_modes_whole(string steps)
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        var otherSpot = new Rectangle(80, 80, 300, 200);
        using var other = new TargetProcess(otherSpot, "1E64C8", "Another app");
        Drive(source, (view, ui) =>
        {
            Rectangle frame = view.Bounds;
            var inside = new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2);
            var outside = new Point(frame.Left - 150, frame.Top - 80);
            var quickEnds = new List<string>();
            bool watching = true;
            var watcher = new Thread(() =>
            {
                PipInteraction? seen = null;
                long since = 0;
                while (Volatile.Read(ref watching))
                {
                    PipInteraction? now = view.LiveInteraction;
                    if (now != seen)
                    {
                        long at = Environment.TickCount64;
                        if (seen is not null && at - since < 300) lock (quickEnds) quickEnds.Add($"{at - since} ms, {view.LastVisitEnd}");
                        seen = now;
                        since = at;
                    }
                    Thread.Sleep(5);
                }
            });
            watcher.Start();
            try
            {
                foreach (string step in steps.Split(','))
                {
                    switch (step)
                    {
                        case "hover":
                            Desktop.SlideMouse(inside with { X = inside.X - 3 });
                            Thread.Sleep(30);
                            Desktop.SlideMouse(inside);
                            Assert.True(AdministratorFront.WaitForVisit(view, 2000), $"No visit: {view.NoVisitBecause}; {view.StateDescription}");
                            break;
                        case "away":
                            Desktop.SlideMouse(outside);
                            Assert.True(Desktop.WaitFor(() => view.LiveInteraction is null, 2000), "The visit went on with the pointer away.");
                            break;
                        case "front":
                            Desktop.SlideMouse(new Point(otherSpot.Left + 150, otherSpot.Top + 100));
                            Desktop.MouseButton(true);
                            Desktop.MouseButton(false);
                            Assert.True(Desktop.WaitFor(() => User32.GetForegroundWindow() == other.Handle, 2000), "The other app didn't come forward.");
                            break;
                        case "minimize":
                            Desktop.SlideMouse(outside);
                            ui(view.SuspendView);
                            Assert.True(Desktop.WaitFor(() => view.IsSuspended, 2000), "The view didn't minimize.");
                            break;
                        case "restore":
                            ui(view.ResumeView);
                            Assert.True(Desktop.WaitFor(() => !view.IsSuspended && view.Visible, 3000), "The view didn't come back.");
                            break;
                        case "watch": ui(() => view.SetInteractive(false)); break;
                        case "interactive": ui(() => view.SetInteractive(true)); break;
                        case "shown": ui(() => view.SetOriginalHidden(false)); break;
                        case "hidden": ui(() => view.SetOriginalHidden(true)); break;
                    }
                    Thread.Sleep(400);
                    Assert.True(view.StateProblem() == PipStateProblem.None, $"After {step}: {view.StateProblem()}");
                }
            }
            finally
            {
                Volatile.Write(ref watching, false);
                watcher.Join();
            }
            Assert.True(quickEnds.Count <= 1, "Visits ended at once: " + string.Join("; ", quickEnds));
        });
    }

    // PIP-552: every way a visit ends says why in a word, never the method and line that ended it.
    [Fact]
    public void A_visit_ended_by_a_display_change_a_turn_or_a_freeze_says_so_in_a_word()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Drive(source, (view, ui) =>
        {
            Rectangle frame = view.Bounds;
            var inside = new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2);
            var ends = new List<(string Expected, Action End, Action After)> { ("Displays", view.FollowDisplays, () => { }) };
            if (view.CanTurn)
            {
                ends.Add(("Turned", () => view.SetTurn(ViewTurn.Upright.RotatedRight), () => view.SetTurn(ViewTurn.Upright)));
                ends.Add(("Frozen", () => view.SetFrozen(true), () => view.SetFrozen(false)));
            }
            for (int i = 0; i < ends.Count; i++)
            {
                Hover(i % 2 == 0 ? inside : inside with { X = inside.X + 2 }, view);
                ui(ends[i].End);
                Assert.True(Desktop.WaitFor(() => view.LiveInteraction is null, 1000), "The visit didn't end for " + ends[i].Expected);
                Assert.Equal(ends[i].Expected, view.LastVisitEnd);
                ui(ends[i].After);
                Thread.Sleep(150);
            }
            Assert.DoesNotMatch(@"\(\d+\)$", view.LastVisitEnd);
        });
    }

    [Fact]
    public void A_press_lands_on_the_point_the_view_shows_and_the_visit_leaves_nothing_behind()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Rectangle home = Desktop.BoundsOf(source.Handle);
        Drive(source, (view, _) =>
        {
            Rectangle frame = view.Bounds;
            var inside = new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2);
            Hover(inside, view);
            Assert.True(WindowInfo.IsConcealed(source.Handle));
            Rectangle parked = Desktop.BoundsOf(source.Handle);
            Desktop.MouseButton(true);
            Desktop.MouseButton(false);
            PipInteraction live = view.LiveInteraction!;
            string? report = source.NextReport();
            Assert.NotNull(report);
            Assert.True(view.LiveInteraction is not null, "The visit ended: " + view.LastVisitEnd);
            Assert.Equal(PressOutcome.Delivered, live.Log.Single().Outcome);
            int reportedX = int.Parse(report.Split(' ')[1]), reportedY = int.Parse(report.Split(' ')[2]);
            Assert.InRange(reportedX, 150, 350); // The middle of a 500 by 400 window.
            Assert.InRange(reportedY, 120, 280);

            Desktop.MoveMouse(new Point(frame.Left - 40, frame.Top - 40));
            Assert.True(Desktop.WaitFor(() => view.LiveInteraction is null, 2000), "The visit didn't end.");
            Assert.True(Desktop.WaitFor(() => PipInteraction.Active == 0, 2000), "The hook stayed.");
            Assert.Equal(parked, Desktop.BoundsOf(source.Handle)); // It never moved, and is still parked.
            Assert.True(WindowInfo.IsConcealed(source.Handle));
        });
        Assert.Equal(home, Desktop.BoundsOf(source.Handle)); // Closing the view puts it back.
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ScreenToClient(nint window, ref Point point);

    // A view turned or mirrored: a press lands on the spot of the window the view shows there, worked out from
    // shares of the window, not from WinScreen's own mapping.
    [WgcTheory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public void In_a_turned_view_a_press_lands_on_the_point_the_view_shows(int turns, bool mirrored)
    {
        // Without a way to hide the capture border, a hidden original's view keeps Windows' thumbnail, which can't turn.
        if (!CaptureBorder.Supported()) { Skipped.Because("Windows can't hide the capture border here (Windows 10)."); return; }
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        var turn = new ViewTurn(turns, mirrored);
        Drive(source, (view, ui) =>
        {
            ui(() => view.ApplyPipPreferences(new() { Backend = PipBackendPreference.Wgc }));
            Assert.True(Desktop.WaitFor(() => view.CanTurn, 15000), view.DiagnosticSnapshot);
            ui(() => view.SetTurn(turn));
            Assert.True(Desktop.WaitFor(() => view.Turn == turn, 3000), $"The view stayed {view.Turn}.");
            Thread.Sleep(300);
            Rectangle frame = view.Bounds;
            Assert.Equal(turn.Swaps, frame.Height > frame.Width);
            foreach (PointF share in new[] { new PointF(.2f, .3f), new PointF(.75f, .8f) })
            {
                var at = new Point(frame.Left + (int)(frame.Width * share.X), frame.Top + (int)(frame.Height * share.Y));
                Hover(at, view);
                Desktop.MouseButton(true);
                Desktop.MouseButton(false);
                string? report = source.NextReport();
                Assert.NotNull(report);
                Rectangle window = Desktop.BoundsOf(source.Handle);
                PointF upright = turn.ToUpright(share);
                var expected = new Point(window.Left + (int)(window.Width * upright.X), window.Top + (int)(window.Height * upright.Y));
                ScreenToClient(source.Handle, ref expected);
                int reportedX = int.Parse(report.Split(' ')[1]), reportedY = int.Parse(report.Split(' ')[2]);
                Assert.True(Math.Abs(reportedX - expected.X) <= 25 && Math.Abs(reportedY - expected.Y) <= 25,
                    $"{turn}: a press at {share} of the view reached {reportedX},{reportedY}; expected near {expected}.");
                Desktop.MoveMouse(new Point(frame.Left - 40, frame.Top - 40));
                Assert.True(Desktop.WaitFor(() => view.LiveInteraction is null, 2000), "The visit didn't end.");
            }
        });
    }

    [Fact]
    public void Used_directly_the_title_bar_sits_outside_the_view_so_the_top_of_the_picture_can_be_clicked()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Drive(source, (view, ui) =>
        {
            Rectangle frame = view.Bounds;
            Hover(new Point(frame.Left + frame.Width / 2, frame.Top + 12), view);
            Rectangle? bar = null;
            Assert.True(Desktop.WaitFor(() => { ui(() => bar = view.TitleBarBounds); return bar is not null; }, 2000),
                "The title bar didn't show.");
            Assert.False(bar!.Value.IntersectsWith(PipGeometry.ViewArea(frame.Size) is var area
                ? new Rectangle(frame.Location + (Size)area.Location, area.Size) : frame), $"Title bar {bar} covers the view {frame}.");
        });
    }

    [Fact]
    public void A_press_on_the_hidden_title_bar_moves_the_view_and_never_reaches_the_window()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Drive(source, (view, _) =>
        {
            Rectangle frame = view.Bounds;
            var title = new Point(frame.Left + frame.Width / 3, frame.Top + 10);
            Hover(title, view);
            Rectangle parked = Desktop.BoundsOf(source.Handle);
            Desktop.MouseButton(true);
            for (int step = 1; step <= 5; step++)
                Slide(new Point(title.X + step * 12, title.Y + step * 8));
            Desktop.MouseButton(false);
            Assert.Null(source.NextReport(200));
            var press = view.LiveInteraction!.Log.Single();
            Assert.Equal(PressOutcome.MovedView, press.Outcome);
            Assert.False(PressRules.ReachesContent(press.Hit));
            // Moves sent as input land within a pixel of where they were aimed.
            Assert.True(Desktop.WaitFor(() => Math.Abs(view.Left - (frame.Left + 60)) <= 1 && Math.Abs(view.Top - (frame.Top + 40)) <= 1),
                view.Location.ToString());
            Desktop.MoveMouse(new Point(40, 40));
            Assert.True(Desktop.WaitFor(() => view.LiveInteraction is null, 2000));
            Assert.Equal(parked, Desktop.BoundsOf(source.Handle));
        });
    }

    [Theory]
    [InlineData(-1, 50)]
    [InlineData(1, 50)]
    [InlineData(50, -1)]
    [InlineData(50, 1)]
    public void A_press_just_outside_an_edge_never_reaches_the_window(int edgeX, int edgeY)
    {
        using var catcher = new TargetProcess(new Rectangle(1000, 400, 860, 560), "1E64C8");
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Drive(source, (view, _) =>
        {
            Rectangle frame = view.Bounds;
            int x = edgeX switch { -1 => frame.Left - 1, 1 => frame.Right, _ => frame.Left + frame.Width / 2 };
            Hover(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), view);
            // The view's own title bar sits just above it while the pointer is there; the outside starts above that.
            Assert.True(Desktop.WaitFor(() => view.TitleBarBounds is not null), "The title bar didn't show.");
            int top = Math.Min(frame.Top, view.TitleBarBounds!.Value.Top);
            int y = edgeY switch { -1 => top - 1, 1 => frame.Bottom, _ => frame.Top + frame.Height / 2 };
            Desktop.MoveMouse(new Point(x, y));
            Desktop.MouseButton(true);
            Desktop.MouseButton(false);
            Assert.Null(source.NextReport(300));
            Assert.True(Desktop.WaitFor(() => view.LiveInteraction is null, 2000),
                $"Leaving didn't end the visit: pointer {Desktop.CursorPosition()}, view {view.Bounds}, title bar {view.TitleBarBounds}, " +
                $"buttons {Control.MouseButtons}, in popup {view.LiveInteraction?.InPopup}, outcomes {string.Join(",", view.PressOutcomes)}, " +
                $"top {WindowInfo.ClassName(Desktop.TopWindowAt(new Point(x, y)))}");
            Assert.True(WindowInfo.IsConcealed(source.Handle));
        });
    }

    [Fact]
    public void Keys_go_back_to_the_previous_window_when_the_pointer_leaves()
    {
        using var other = new TargetProcess(new Rectangle(1000, 80, 300, 200), "1E64C8");
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Desktop.GainForegroundRights();
        Desktop.Activate(other.Handle);
        Assert.Equal(other.Handle, User32.GetForegroundWindow());
        Drive(source, (view, _) =>
        {
            Rectangle frame = view.Bounds;
            Hover(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), view);
            Desktop.MouseButton(true);
            Desktop.MouseButton(false);
            Assert.NotNull(source.NextReport());
            Desktop.MoveMouse(new Point(1100, 150));
            Assert.True(Desktop.WaitFor(() => view.LiveInteraction is null, 2000));
            Assert.True(Desktop.WaitFor(() => User32.GetForegroundWindow() != source.Handle, 1000),
                "Keys were left going to the hidden window.");
            Assert.Equal(other.Handle, User32.GetForegroundWindow());
        });
    }

    /// <summary>
    /// The window in front before the visit can be one WinScreen keeps hidden, such as another view's original. Keys don't
    /// go back to it: put in front, it counted as the person going to it and came out of its view (the owner, 15 Nov).
    /// </summary>
    [Fact]
    public void Keys_never_go_back_to_a_window_WinScreen_keeps_hidden()
    {
        using var other = new TargetProcess(new Rectangle(1000, 80, 300, 200), "1E64C8");
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        var windows = new WindowController([]);
        Desktop.GainForegroundRights();
        Desktop.Activate(other.Handle);
        windows.Hide(other.Handle);
        Assert.Equal(other.Handle, User32.GetForegroundWindow());
        try
        {
            Drive(source.Handle, (view, _) =>
            {
                Rectangle frame = view.Bounds;
                Hover(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), view);
                Desktop.MouseButton(true);
                Desktop.MouseButton(false);
                Assert.NotNull(source.NextReport());
                Desktop.MoveMouse(new Point(frame.Left - 60, frame.Top + 40));
                Assert.True(Desktop.WaitFor(() => view.LiveInteraction is null, 2000));
                Assert.True(Desktop.WaitFor(() => User32.GetForegroundWindow() != source.Handle, 1000),
                    "Keys were left going to the hidden window.");
                Thread.Sleep(300);
                Assert.NotEqual(other.Handle, User32.GetForegroundWindow());
            }, windows: windows);
        }
        finally { windows.RestoreAll(); }
    }

    [Fact]
    public void Every_press_in_a_quick_run_is_accounted_for_and_delivered_ones_all_arrive()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Drive(source, (view, _) =>
        {
            Rectangle frame = view.Bounds;
            Hover(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), view);
            PipInteraction live = view.LiveInteraction!;
            var rng = new Random(11);
            const int presses = 120;
            for (int i = 0; i < presses; i++)
            {
                // Moved as input, as a real mouse is: the view stops a visit whose hook stops seeing the pointer.
                Desktop.SlideMouse(new Point(frame.Left + 3 + rng.Next(frame.Width - 6), frame.Top + 3 + rng.Next(frame.Height - 6)));
                Thread.Sleep(4);
                Desktop.MouseButton(true);
                Desktop.MouseButton(false);
                Thread.Sleep(30);
            }

            Thread.Sleep(300);
            var log = live.Log;
            Assert.True(log.Count == presses,
                $"{log.Count} of {presses} presses in the first visit; same visit still live: {ReferenceEquals(view.LiveInteraction, live)}; " +
                $"ended because {view.LastVisitEnd}; " +
                $"presses over the view's life: {view.PressOutcomes.Count}; " +
                string.Join(", ", view.PressOutcomes.GroupBy(outcome => outcome).Select(group => $"{group.Key}={group.Count()}")));
            int delivered = log.Count(press => press.Outcome == PressOutcome.Delivered);
            int arrived = 0;
            var reports = new List<string>();
            while (source.NextReport(300) is { } report)
                if (report.StartsWith("click ", StringComparison.Ordinal))
                {
                    arrived++;
                    reports.Add(report);
                }
            Assert.True(delivered == arrived, $"{delivered} delivered, {arrived} arrived; " +
                $"pressed at {string.Join(" ", log.Where(press => press.Outcome == PressOutcome.Delivered).Select(press => $"{press.At.X},{press.At.Y}"))}; " +
                $"reports {string.Join("; ", reports)}");
            // A window too busy to confirm its place keeps a press from reaching it. That's safe, but must stay rare.
            Assert.True(log.Count(press => press.Outcome is PressOutcome.Delivered or PressOutcome.MovedView) >= presses * 98 / 100,
                string.Join(", ", log.GroupBy(press => press.Outcome).Select(group => $"{group.Key}={group.Count()}")));
        });
    }

    private const string ChromePath = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
    private const string Page = """
        <!doctype html><title>InteractiveProbe n=0</title><style>html,body{margin:0;height:100%;background:#fff}</style><body>
        <script>let n=0;addEventListener('mousedown',e=>{n++;document.title='InteractiveProbe n='+n},true);</script>
        """;

    /// <summary>
    /// The case that lost presses before: fast relative moves, whose acceleration overshoots into the
    /// page's title area. Every press must have an outcome, and the page must see exactly those delivered.
    /// </summary>
    [Fact]
    public void Fast_accelerated_pointer_in_a_browser_misdelivers_nothing()
    {
        if (!File.Exists(ChromePath)) { Skipped.Because("Chrome isn't installed."); return; }
        string folder = Directory.CreateTempSubdirectory("winscreen-chrome-").FullName;
        System.Diagnostics.Process? browser = null;
        try
        {
            string page = Path.Combine(folder, "page.html");
            File.WriteAllText(page, Page);
            browser = System.Diagnostics.Process.Start(ChromePath,
                $"--user-data-dir=\"{Path.Combine(folder, "profile")}\" --no-first-run --no-default-browser-check --disable-sync --window-size=1200,760 --window-position=100,80 --app=\"file:///{page.Replace('\\', '/')}\"");
            nint chrome = 0;
            Assert.True(Desktop.WaitFor(() =>
            {
                chrome = User32.FindWindow(null, "InteractiveProbe n=0");
                return chrome != 0;
            }, 20000), "The browser didn't open.");
            Thread.Sleep(800);
            Drive(chrome, DrivePresses(chrome), new Point(1000, 500));
        }
        finally
        {
            try { browser?.Kill(entireProcessTree: true); }
            catch (Exception failure) when (failure is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            browser?.Dispose();
            Thread.Sleep(300);
            try { Directory.Delete(folder, true); }
            catch (IOException) { } // A browser helper may still hold its profile for a moment.
        }
    }

    /// <summary>
    /// During a visit the original stays where it was parked, at opacity 1 at most, with no more than its two-pixel
    /// strip on any display.
    /// </summary>
    private static void AssertOutOfSight(nint source, Rectangle parked, string when)
    {
        Rectangle now = Desktop.BoundsOf(source);
        Assert.True(Desktop.Alpha(source) is byte alpha && alpha <= 1, $"It showed {when}: opacity {Desktop.Alpha(source)}");
        Assert.True(parked == now, $"It moved {when}: {parked} -> {now}");
        foreach (Screen screen in Screen.AllScreens)
        {
            Rectangle overlap = Rectangle.Intersect(now, screen.Bounds);
            Assert.True(overlap.IsEmpty || Math.Min(overlap.Width, overlap.Height) <= 2, $"{overlap} of it is on screen {when}.");
        }
    }

    /// <summary>The view's picture area on screen.</summary>
    private static Rectangle PictureOf(PipWindow view)
    {
        return view.Bounds; // The picture fills the view.
    }

    /// <summary>Where a point of the original, relative to its top-left, shows in the view.</summary>
    private static Point InView(PipWindow view, Size original, Point offset)
    {
        Rectangle picture = PictureOf(view);
        return new Point(picture.Left + offset.X * picture.Width / original.Width,
            picture.Top + offset.Y * picture.Height / original.Height);
    }

    /// <summary>The first point along the original's title bar, right to left, that answers with this hit-test code.</summary>
    private static Point FindOnTitleBar(nint window, int code)
    {
        Rectangle r = Desktop.BoundsOf(window);
        for (int y = r.Top + 6; y < r.Top + 30; y += 4)
            for (int x = r.Right - 4; x > r.Left + r.Width / 2; x -= 3)
            {
                nint at = (nint)((y << 16) | (x & 0xFFFF));
                User32.SendMessageTimeout(window, User32.WM_NCHITTEST, 0, at, 0x2, 500, out nint hit);
                if ((int)hit == code)
                    return new Point(x - r.Left + 1, y - r.Top);
            }
        throw new InvalidOperationException($"No hit-test {code} on the title bar.");
    }

    [Fact]
    public void Used_directly_the_original_never_shows_while_hovered_pressed_or_dragged()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Drive(source, (view, _) =>
        {
            Rectangle picture = PictureOf(view);
            var inside = new Point(picture.Left + picture.Width / 2, picture.Top + picture.Height / 2);
            Hover(inside, view);
            Rectangle parked = Desktop.BoundsOf(source.Handle);
            void Hidden(string when) => AssertOutOfSight(source.Handle, parked, when);
            Hidden("on arrival");
            Slide(new Point(inside.X + 20, inside.Y + 10));
            Hidden("while hovered");

            Desktop.MouseButton(true);
            Hidden("while pressed");
            Desktop.MouseButton(false);
            string? report = source.NextReport();
            Assert.NotNull(report);
            Assert.StartsWith("click", report);
            Hidden("after a click");

            Desktop.MouseButton(true);
            Assert.NotNull(source.NextReport());
            for (int step = 1; step <= 4; step++)
            {
                Slide(new Point(inside.X + 20 - step * 10, inside.Y + 10 + step * 6));
                Hidden("during a drag");
            }
            Desktop.MouseButton(false);
            Hidden("after the drag");
            Assert.All(view.LiveInteraction!.Log, press => Assert.Equal(PressOutcome.Delivered, press.Outcome));
        });
    }

    [Fact]
    public void Message_input_keeps_the_original_parked_while_the_pointer_moves_over_content()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Size original = Desktop.BoundsOf(source.Handle).Size;
        Drive(source, (view, ui) =>
        {
            Hover(InView(view, original, new Point(original.Width / 2, original.Height / 2)), view);
            Rectangle parked = Desktop.BoundsOf(source.Handle);
            AssertOutOfSight(source.Handle, parked, "on arrival");

            Slide(InView(view, original, new Point(original.Width / 3, 12))); // The original's title bar.
            Thread.Sleep(200);
            Assert.NotNull(view.LiveInteraction);
            AssertOutOfSight(source.Handle, parked, "over its title bar");
        });
    }

    [Fact]
    public void The_originals_minimize_button_in_the_view_minimizes_the_view_not_the_original()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Size original = Desktop.BoundsOf(source.Handle).Size;
        // Tool-window switcher hiding removes native minimize chrome. Custom caption buttons still report HTMINBUTTON.
        source.UseCaptionButton(8);
        Point minimize = new(original.Width / 2, 16);
        Drive(source, (view, _) =>
        {
            Hover(InView(view, original, minimize), view);
            Desktop.MouseButton(true);
            Desktop.MouseButton(false);
            Assert.True(Desktop.WaitFor(() => view.IsSuspended, 2000), "The view didn't minimize.");
            Assert.Equal(PressOutcome.CaptionButton, view.PressOutcomes.Last());
            Assert.False(User32.IsIconic(source.Handle));
            Assert.Null(source.NextReport(200));
        });
    }

    // Owner, 1.4.1 beta 7: an interactive view of Chrome, minimized and brought back from the taskbar, could be dragged
    // for a while and hover kept coming and going. The elevated Claude window had the focus again: while an
    // administrator window is in front, Windows tells an ordinary program's hooks nothing about the pointer, so each
    // visit saw no move and ended at once, and a press between visits moved the view.
    private static readonly Rectangle AdminSpot = new(150, 600, 420, 260);

    private static void AdminInFront(nint window)
    {
        Rectangle bounds = Desktop.BoundsOf(window);
        AsAdministrator.Click(new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2));
        nint front = 0;
        Assert.True(Desktop.WaitFor(() => (front = User32.GetForegroundWindow()) == window, 4000),
            $"The administrator window didn't come to the front: {WindowInfo.ClassName(front)} of {WindowInfo.ProgramOf(front)} is; " +
            $"it is at {bounds}, visible {User32.IsWindowVisible(window)}, under the click {WindowInfo.ClassName(Desktop.TopWindowAt(new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2)))}.");
    }

    private static bool OrdinaryInFront()
    {
        User32.GetWindowThreadProcessId(User32.GetForegroundWindow(), out uint process);
        return process != 0 && !ProcessInfo.IsElevated(process);
    }

    /// <summary>How many visits there were while watching, and why each one that ended did.</summary>
    private static (int Visits, List<string> Ends) WatchVisits(PipWindow view, int milliseconds)
    {
        var ends = new List<string>();
        int visits = 0;
        PipInteraction? current = null;
        long until = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < until)
        {
            PipInteraction? live = view.LiveInteraction;
            if (!ReferenceEquals(live, current))
            {
                if (current is not null) ends.Add(view.LastVisitEnd);
                if (live is not null) visits++;
                current = live;
            }
            Thread.Sleep(5);
        }
        return (visits, ends);
    }

    private const string HookBlind = "the hook stopped seeing the pointer";

    [Fact]
    public void With_an_administrator_window_in_front_hovering_a_view_never_starts_visits_that_end_at_once()
    {
        if (!AsAdministrator.Usable) { Skipped.Because("Needs Windows to run programs as administrator without asking, from a test run that isn't elevated."); return; }
        using var admin = new AsAdministrator();
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        nint front = admin.Target("WinScreen view admin hover", AdminSpot);
        Drive(source, (view, _) =>
        {
            AdminInFront(front);
            Rectangle frame = view.Bounds;
            AsAdministrator.JiggleInBackground(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), 2500);
            (int visits, List<string> ends) = WatchVisits(view, 4000);
            Assert.True(User32.GetForegroundWindow() == front, "Something took the focus from the administrator window.");
            Assert.True(visits <= 1 && !ends.Contains(HookBlind), $"{visits} visits; ended: {string.Join(", ", ends)}");
        });
    }

    [Fact]
    public void With_an_administrator_window_in_front_a_press_on_a_view_goes_to_the_app_and_the_view_stays()
    {
        if (!AsAdministrator.Usable) { Skipped.Because("Needs Windows to run programs as administrator without asking, from a test run that isn't elevated."); return; }
        using var admin = new AsAdministrator();
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        nint front = admin.Target("WinScreen view admin press", AdminSpot);
        Drive(source, (view, _) =>
        {
            AdminInFront(front);
            Rectangle frame = view.Bounds;
            AsAdministrator.Click(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2));
            string? report = source.NextReport();
            Assert.True(report is not null, $"The press didn't reach the app; view {frame} -> {view.Bounds}; visit ended: {view.LastVisitEnd}");
            Assert.Equal(frame, view.Bounds);
            Assert.True(Desktop.WaitFor(OrdinaryInFront, 2000), "The administrator window kept the focus.");
            // The press reached the view, not the visit's hook, so Windows counted the button down. Had the hook kept the
            // release from it, Windows would hold the button and every move after would be a drag.
            Assert.True(Desktop.WaitFor(() => (User32.GetAsyncKeyState(1) & 0x8000) == 0, 1000), "Windows still holds the left button.");
            // From here the visit follows the pointer as with nothing else in front.
            AsAdministrator.JiggleInBackground(new Point(frame.Left + frame.Width / 2 + 20, frame.Top + frame.Height / 2), 1500);
            (int visits, List<string> ends) = WatchVisits(view, 2500);
            Assert.True(visits is >= 1 and <= 2 && !ends.Contains(HookBlind), $"{visits} visits; ended: {string.Join(", ", ends)}");
        });
    }

    [Fact]
    public void Brought_back_from_the_taskbar_with_an_administrator_window_in_front_a_view_can_be_used_at_once()
    {
        if (!AsAdministrator.Usable) { Skipped.Because("Needs Windows to run programs as administrator without asking, from a test run that isn't elevated."); return; }
        using var admin = new AsAdministrator();
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        nint front = admin.Target("WinScreen view admin taskbar", AdminSpot);
        Drive(source, (view, ui) =>
        {
            ui(() => view.ApplyViewPreferences(new PipViewPreferences { MinimizeToTaskbar = true }));
            Rectangle frame = view.Bounds;
            AdminInFront(front);
            // The taskbar names a button after its program, not its window: the view's is the one that wasn't there.
            nint taskbar = User32.FindWindow("Shell_TrayWnd", null);
            List<BrowserAccessibility.Control> Running() => BrowserAccessibility.Read(taskbar, 24)
                .Where(control => control.Type == 50000 && control.Name.Contains("running window", StringComparison.Ordinal) && !control.Bounds.IsEmpty).ToList();
            HashSet<string> before = Running().Select(control => control.Name).ToHashSet();
            ui(view.SuspendView);
            BrowserAccessibility.Control? button = null;
            Assert.True(Desktop.WaitFor(() => (button = Running().FirstOrDefault(control => !before.Contains(control.Name))) is not null, 6000),
                $"No new taskbar button; there were {string.Join(", ", before)}.");
            AsAdministrator.Click(new Point(button!.Bounds.Left + button.Bounds.Width / 2, button.Bounds.Top + button.Bounds.Height / 2));
            Assert.True(Desktop.WaitFor(() => !view.IsSuspended, 4000), "The view didn't come back.");
            Assert.True(Desktop.WaitFor(OrdinaryInFront, 2000), "The administrator window got the focus back.");
            AsAdministrator.JiggleInBackground(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), 2000);
            (int visits, List<string> ends) = WatchVisits(view, 3000);
            Assert.True(visits is >= 1 and <= 2 && !ends.Contains(HookBlind), $"{visits} visits; ended: {string.Join(", ", ends)}");
        });
    }

    [Fact]
    public void The_originals_close_button_in_the_view_closes_the_original_and_the_view()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Size original = Desktop.BoundsOf(source.Handle).Size;
        Point close = FindOnTitleBar(source.Handle, 20);
        PipWindow? seen = null;
        Drive(source, (view, _) =>
        {
            seen = view;
            Hover(InView(view, original, close), view);
            Desktop.MouseButton(true);
            Desktop.MouseButton(false);
            Assert.True(Desktop.WaitFor(() => source.HasExited, 3000), "The original didn't close.");
            Assert.True(Desktop.WaitFor(() => !view.Visible || view.IsDisposed, 3000), "The view stayed.");
            Assert.Contains(PressOutcome.CaptionButton, view.PressOutcomes);
        });
    }

    // PIP-550: Close from the view waited one second and then showed whatever was still there. Now it waits for the
    // original to go, hide itself or ask, and shows it only for the question or after ten seconds.
    [Theory]
    [InlineData("ask")]
    [InlineData("slow 2500")]
    [InlineData("hide")]
    [InlineData("hideask")]
    public void Close_from_the_view_waits_for_the_original_to_go_ask_or_hide_itself(string how)
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        source.OnClose(how);
        Size original = Desktop.BoundsOf(source.Handle).Size;
        Point close = FindOnTitleBar(source.Handle, 20);
        Drive(source, (view, _) =>
        {
            Hover(InView(view, original, close), view);
            Desktop.MouseButton(true);
            Desktop.MouseButton(false);
            switch (how)
            {
                case "ask":
                    string? asked = ReportStarting(source, "asked ");
                    Assert.True(asked?.StartsWith("asked ", StringComparison.Ordinal) == true, "No question: " + asked);
                    nint question = (nint)long.Parse(asked![6..]);
                    Assert.True(Desktop.WaitFor(() => !WindowInfo.IsConcealed(source.Handle), 2000), "The original stayed hidden with its question.");
                    Assert.True(Desktop.WaitFor(() => OnAWorkingArea(question), 1000), $"The question stayed off the screen at {Desktop.BoundsOf(question)}.");
                    Assert.False(view.IsDisposed, "The view went while its original asked.");
                    break;
                case "slow 2500":
                    Thread.Sleep(1500);
                    Assert.True(WindowInfo.IsConcealed(source.Handle), "The original was shown while it was still closing.");
                    Assert.True(Desktop.WaitFor(() => source.HasExited, 4000), "The original didn't close.");
                    Assert.True(Desktop.WaitFor(() => !view.Visible || view.IsDisposed, 2000), "The view stayed.");
                    break;
                case "hide":
                    Assert.Equal("hidden", ReportStarting(source, "hidden"));
                    Assert.True(Desktop.WaitFor(() => view.IsDisposed || !view.Visible, 2000), "The view of a window gone to the tray stayed.");
                    Thread.Sleep(300);
                    Assert.False(User32.IsWindowVisible(source.Handle), "Closing the view showed a window its app had hidden.");
                    break;
                case "hideask":
                    Assert.Equal("hidden", ReportStarting(source, "hidden"));
                    string? keep = ReportStarting(source, "asked ");
                    Assert.True(keep is not null, "No question.");
                    nint asking = (nint)long.Parse(keep![6..]);
                    Assert.True(Desktop.WaitFor(() => view.IsDisposed || !view.Visible, 3000),
                        $"The view of a window gone to the tray stayed: {view.StateDescription}; concealed {WindowInfo.IsConcealed(source.Handle)}, " +
                        $"visible {User32.IsWindowVisible(source.Handle)}, enabled {User32.IsWindowEnabled(source.Handle)}, front {Desktop.FrontDescription()}");
                    Assert.True(Desktop.WaitFor(() => OnAWorkingArea(asking), 1000), $"Its question stayed off the screen at {Desktop.BoundsOf(asking)}.");
                    Assert.False(User32.IsWindowVisible(source.Handle), "Closing the view showed a window its app had hidden.");
                    break;
            }
        });
    }

    // PIP-550: a question that comes while the pointer is elsewhere sat by the hidden original, unseen, until the person
    // went to the window. It is shown now, on the screen, without the focus: keys typed elsewhere mustn't answer it.
    [Fact]
    public void A_question_from_a_hidden_original_between_visits_is_shown_without_the_focus()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Drive(source, (view, _) =>
        {
            Desktop.MoveMouse(new Point(view.Bounds.Left - 200, view.Bounds.Top - 100));
            Assert.True(Desktop.WaitFor(() => view.LiveInteraction is null, 2000), "A visit went on with the pointer away.");
            Assert.True(WindowInfo.IsConcealed(source.Handle));
            nint question = source.ShowDialog();
            nint asked = User32.GetForegroundWindow(); // The test target's dialog activates itself, as some apps' do.
            Assert.True(Desktop.WaitFor(() => !WindowInfo.IsConcealed(source.Handle), 3000), "The question's original stayed hidden.");
            Assert.True(Desktop.WaitFor(() => OnAWorkingArea(question), 1000), $"The question stayed off the screen at {Desktop.BoundsOf(question)}.");
            nint front = User32.GetForegroundWindow();
            Assert.True(front == asked || front != source.Handle && front != question, "Showing the question gave it the focus.");
        });
    }

    // A box the app keeps open beside its window on purpose (a Find box) isn't a question: one open before the original
    // was hidden used to bring it out again every time Keep hidden came on (review of PIP-550).
    [Fact]
    public void A_dialog_already_open_when_the_original_is_hidden_leaves_it_hidden()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        nint box = source.ShowDialog();
        Drive(source, (view, _) =>
        {
            Desktop.MoveMouse(new Point(view.Bounds.Left - 200, view.Bounds.Top - 100));
            Thread.Sleep(1500);
            Assert.True(User32.IsWindowVisible(box), "The box went.");
            Assert.True(WindowInfo.IsConcealed(source.Handle), "An open box brought the original out.");
            Assert.True(view.KeepsUpdating, "Keep hidden went off.");
        });
    }

    private static string? ReportStarting(TargetProcess source, string start)
    {
        for (long until = Environment.TickCount64 + 3000; Environment.TickCount64 < until;)
            if (source.NextReport(300) is { } report && report.StartsWith(start, StringComparison.Ordinal)) return report;
        return null;
    }

    private static bool OnAWorkingArea(nint window) =>
        Screen.AllScreens.Any(screen => screen.WorkingArea.Contains(Desktop.BoundsOf(window)));

    [Fact]
    public void A_question_from_the_original_ends_the_visit_and_shows_the_original()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Drive(source, (view, _) =>
        {
            Rectangle picture = PictureOf(view);
            Hover(new Point(picture.Left + picture.Width / 2, picture.Top + picture.Height / 2), view);
            nint dialog = source.ShowDialog();
            Assert.True(Desktop.WaitFor(() => view.LiveInteraction is null, 2000), "The visit went on.");
            Assert.True(Desktop.WaitFor(() => !WindowInfo.IsConcealed(source.Handle), 2000), "The original stayed hidden.");
            Assert.True(Desktop.BoundsOf(dialog).Right > SystemInformation.VirtualScreen.Left, "The question was moved away.");
        });
    }

    [Fact]
    public void Link_text_and_tips_of_a_hidden_original_never_show()
    {
        using var source = new TargetProcess(SourceSpot);
        source.UseFrame();
        Drive(source, (view, _) =>
        {
            // At rest, even right where the view is.
            Rectangle picture = PictureOf(view);
            var spot = new Point(picture.Left + 10, picture.Top + 10);
            nint text = source.ShowPopup(spot, displayOnly: true);
            Assert.True(Desktop.WaitFor(() => Desktop.BoundsOf(text).Right <= SystemInformation.VirtualScreen.Left, 2000),
                "Link text showed at rest: " + Desktop.BoundsOf(text));

            // During a visit the link text stays away too. Menus are covered by the message input tests.
            var inside = new Point(picture.Left + picture.Width / 2, picture.Top + picture.Height / 2);
            Hover(inside, view);
            Thread.Sleep(400);
            Assert.True(Desktop.BoundsOf(text).Right <= SystemInformation.VirtualScreen.Left, "Link text came back during a visit.");
        });
    }

    private static Action<PipWindow, Func<Action, bool>> DrivePresses(nint chrome) => (view, _) =>
    {
        Rectangle frame = view.Bounds;
        int given = AdministratorFront.PressesGiven;
        Hover(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), view);
        var rng = new Random(23);
        int sent = 0;
        for (int i = 0; i < 80; i++)
        {
            var goal = new Point(frame.Left + 8 + rng.Next(frame.Width - 16), frame.Top + 8 + rng.Next(frame.Height - 16));
            Point from = Desktop.CursorPosition();
            double dx = goal.X - from.X, dy = goal.Y - from.Y, length = Math.Sqrt(dx * dx + dy * dy);
            int steps = Math.Max(4, (int)(length / 1500 * 125));
            for (int step = 0; step < steps; step++)
            {
                Desktop.NudgeMouse((int)(dx / steps), (int)(dy / steps));
                Thread.Sleep(8);
            }

            if (!frame.Contains(Desktop.CursorPosition()) || view.LiveInteraction is null)
            {
                Hover(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), view);
                continue;
            }

            Desktop.MouseButton(true);
            Desktop.MouseButton(false);
            sent++;
            Thread.Sleep(40);
        }

        Assert.True(sent >= 40, $"Only {sent} presses were sent.");
        Thread.Sleep(400);
        PressOutcome[] outcomes = view.PressOutcomes.ToArray();
        Assert.Equal(sent, outcomes.Length);
        int delivered = outcomes.Count(outcome => outcome == PressOutcome.Delivered);
        // The page counted the presses given with an administrator window in front too.
        Assert.Equal($"InteractiveProbe n={delivered + AdministratorFront.PressesGiven - given}", WindowInfo.Title(chrome));
        Assert.Contains(outcomes, outcome => outcome == PressOutcome.Delivered);
    };
}
