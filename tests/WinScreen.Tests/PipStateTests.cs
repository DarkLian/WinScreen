using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

public sealed class PipStateChipTests
{
    [Theory]
    [InlineData(true, (int)PipSessionState.Compositor, false, false, (int)PipChipState.SourceMinimized)]
    [InlineData(true, (int)PipSessionState.Live, false, false, (int)PipChipState.SourceMinimized)]
    [InlineData(true, (int)PipSessionState.SourcePaused, false, true, (int)PipChipState.None)]
    [InlineData(false, (int)PipSessionState.SourcePaused, false, false, (int)PipChipState.None)]
    [InlineData(false, (int)PipSessionState.SourcePaused, true, false, (int)PipChipState.NoNewPicture)]
    [InlineData(false, (int)PipSessionState.Live, true, false, (int)PipChipState.None)]
    [InlineData(false, (int)PipSessionState.Compositor, true, false, (int)PipChipState.None)]
    public void The_chip_only_says_what_is_known(bool minimized, int state, bool pointer, bool busy,
        int expected) => Assert.Equal((PipChipState)expected, PipStateChip.Decide(minimized, (PipSessionState)state, pointer, busy));

    [Theory]
    [InlineData(false, (int)PipSessionState.Live, false, (int)PressOffer.UseOriginal, (int)PipChipState.OriginalOffered)]
    [InlineData(false, (int)PipSessionState.Live, false, (int)PressOffer.AlwaysShowOriginal, (int)PipChipState.AlwaysOriginalOffered)]
    [InlineData(false, (int)PipSessionState.SourcePaused, true, (int)PressOffer.UseOriginal, (int)PipChipState.OriginalOffered)]
    [InlineData(false, (int)PipSessionState.Fallback, false, (int)PressOffer.UseOriginal, (int)PipChipState.OriginalOffered)]
    [InlineData(false, (int)PipSessionState.Starting, false, (int)PressOffer.UseOriginal, (int)PipChipState.OriginalOffered)]
    [InlineData(false, (int)PipSessionState.Failed, false, (int)PressOffer.UseOriginal, (int)PipChipState.Unavailable)]
    [InlineData(true, (int)PipSessionState.Live, false, (int)PressOffer.UseOriginal, (int)PipChipState.SourceMinimized)]
    public void A_press_that_did_not_get_through_is_said_over_a_picture_state_but_not_over_a_fact(bool minimized, int state,
        bool pointer, int offer, int expected) =>
        Assert.Equal((PipChipState)expected, PipStateChip.Decide(minimized, (PipSessionState)state, pointer, false, (PressOffer)offer));

    [Fact]
    public void Nothing_is_offered_while_the_view_is_being_pressed() =>
        Assert.Equal(PipChipState.None, PipStateChip.Decide(false, PipSessionState.Live, true, true, PressOffer.UseOriginal));

    [Theory]
    [InlineData((int)PipChipState.SourceMinimized, true)]
    [InlineData((int)PipChipState.OriginalOffered, true)]
    [InlineData((int)PipChipState.AlwaysOriginalOffered, true)]
    [InlineData((int)PipChipState.NoNewPicture, false)]
    [InlineData((int)PipChipState.Fallback, false)]
    [InlineData((int)PipChipState.Unavailable, false)]
    public void Only_a_chip_that_offers_something_can_be_clicked(int state, bool clickable)
    {
        Assert.Equal(clickable, PipStateChip.OffersAction((PipChipState)state));
        Assert.NotEqual("", PipStateChip.Words((PipChipState)state));
    }
}

[Trait("Category", "RealWindows")]
public sealed class PipOpenTests
{
    [Fact]
    public void Interactive_options_are_visible_on_first_and_repeated_menu_openings()
    {
        using var source = new TargetProcess(new(200, 160, 400, 300));
        OnUiThread(pump =>
        {
            using var pip = new PipWindow(source.Handle, new WindowController([])) { AllowInteractive = true };
            try
            {
                pip.ShowOnTop();
                pip.SetInteractive(true);
                var menu = pip.ContextMenuStrip!;
                ToolStripMenuItem Item(string key) => menu.Items.OfType<ToolStripMenuItem>()
                    .Single(item => item.Name != "inputStatus" && item.Text == WinScreen.Localization.UiText.T(key));
                for (int visit = 0; visit < 3; visit++)
                {
                    menu.Show(pip, new Point(20, 20));
                    pump(30);
                    Assert.True(menu.Visible);
                    Assert.True(Item("menu.view.interactive").Checked);
                    // The title has the shown app's icon, not the stand-in a display or a closed window gets.
                    Image? title = menu.Items["inputStatus"]!.Image;
                    Assert.NotNull(title);
                    Assert.NotSame(Tray.MenuParts.Icon(Tray.MenuParts.Page), title);
                    Assert.True(Item("menu.view.middleScroll").Visible, "Middle-click scrolling must appear in the open menu.");
                    Assert.True(Item("menu.view.hover").Visible, "Enhanced hover must appear in the open menu.");
                    menu.Close();
                }
                pip.SetInteractive(false);
                menu.Show(pip, new Point(20, 20));
                pump(30);
                Assert.True(Item("menu.view.interactive").Visible);
                Assert.False(Item("menu.view.middleScroll").Visible);
                Assert.False(Item("menu.view.hover").Visible);
                menu.Close();
            }
            finally { pip.Close(); }
        });
    }

    [Fact]
    public void Options_and_presets_let_go_of_their_old_rows_each_time_they_open()
    {
        // Each opening makes the rows again. Clear alone kept the old ones, and the windows of their drop-downs, until the
        // view closed.
        using var source = new TargetProcess(new(200, 160, 400, 300));
        OnUiThread(pump =>
        {
            using var pip = new PipWindow(source.Handle, new WindowController([])) { Presets = () => [new PipPreset { Name = "Small" }] };
            try
            {
                pip.ShowOnTop();
                var menu = pip.ContextMenuStrip!;
                foreach (string key in new[] { "menu.picture.options", "pip.presets" })
                {
                    ToolStripMenuItem parent = menu.Items.OfType<ToolStripMenuItem>()
                        .Single(item => item.Text == WinScreen.Localization.UiText.T(key));
                    ToolStripItem[] Open()
                    {
                        menu.Show(pip, new Point(20, 20));
                        pump(30);
                        parent.ShowDropDown();
                        pump(30);
                        ToolStripItem[] rows = [.. parent.DropDownItems.Cast<ToolStripItem>()];
                        menu.Close();
                        pump(30);
                        return rows;
                    }
                    ToolStripItem[] first = Open();
                    // Asked before the second opening: a disposed row has no drop-down items left.
                    Assert.Contains(first, row => row is ToolStripMenuItem { HasDropDownItems: true });
                    ToolStripItem[] second = Open();
                    foreach (ToolStripItem row in first.Except(second))
                        Assert.True(row.IsDisposed, $"{key}: \"{row.Text}\" was kept after the menu was filled again.");
                    Assert.All(second, row => Assert.False(row.IsDisposed));
                }
            }
            finally { pip.Close(); }
        });
    }

    [Fact]
    public void A_preset_that_matches_the_monitor_says_so_rather_than_a_rate_of_zero()
    {
        using var source = new TargetProcess(new(200, 160, 400, 300));
        OnUiThread(pump =>
        {
            using var pip = new PipWindow(source.Handle, new WindowController([]))
                { Presets = () => [new PipPreset { Name = "Monitor", FrameRate = 0 }] };
            try
            {
                pip.ShowOnTop();
                var menu = pip.ContextMenuStrip!;
                ToolStripMenuItem presets = menu.Items.OfType<ToolStripMenuItem>()
                    .Single(item => item.Text == WinScreen.Localization.UiText.T("pip.presets"));
                menu.Show(pip, new Point(20, 20));
                pump(30);
                presets.ShowDropDown();
                pump(30);
                ToolStripMenuItem entry = presets.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "Monitor");
                string note = entry.DropDownItems[0].Text ?? "";
                menu.Close();
                Assert.Contains(WinScreen.Localization.UiText.T("pip.frameRate") + ": " + WinScreen.Localization.UiText.T("pip.frameRate.matchMonitor"), note);
            }
            finally { pip.Close(); }
        });
    }

    [Fact]
    public void Copy_text_and_Cover_open_one_overlay_at_a_time()
    {
        // A second overlay took the first one's place: closing either then let go of both, and the one still open
        // wasn't kept above the view.
        using var source = new TargetProcess(new(200, 160, 400, 300));
        OnUiThread(pump =>
        {
            using var pip = new PipWindow(source.Handle, new WindowController([]));
            try
            {
                pip.ShowOnTop();
                pump(300);
                pip.CopyText();
                pump(50);
                ViewAreaPicker? first = pip.AreaPicker;
                Assert.NotNull(first);
                pip.CopyText();
                pip.EditCovers();
                pump(50);
                Assert.Same(first, pip.AreaPicker);
                Assert.Null(pip.CoverEditor);
                first!.Close();
                pump(50);
                Assert.Null(pip.AreaPicker);
            }
            finally { pip.Close(); }
        });
    }

    private static void OnUiThread(Action<Action<int>> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test(milliseconds =>
                {
                    DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
                    while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(10); }
                });
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    [Fact]
    public void A_compatibility_view_never_claims_to_be_live()
    {
        using var source = new TargetProcess(new(200, 160, 400, 300));
        OnUiThread(pump =>
        {
            using var pip = new PipWindow(source.Handle, new WindowController([]));
            pip.ApplyPipPreferences(new PipPreferences { Backend = PipBackendPreference.Dwm });
            pip.ShowOnTop();
            pump(200);
            Assert.Equal(PipSessionState.Compositor, pip.BackendState);
            User32.ShowWindow(source.Handle, 6);
            pump(300);
            Assert.Equal(PipSessionState.Compositor, pip.BackendState);
            pip.Close();
        });
    }

    [Fact]
    public void Opening_on_a_minimized_source_restores_it_and_says_so()
    {
        using var source = new TargetProcess(new(200, 160, 400, 300));
        OnUiThread(pump =>
        {
            User32.ShowWindow(source.Handle, 6);
            Assert.True(Desktop.WaitFor(() => User32.IsIconic(source.Handle), 2000));
            using var pip = new PipWindow(source.Handle, new WindowController([]));
            var notices = new List<string>();
            pip.Notice += notices.Add;
            pip.ApplyPipPreferences(new PipPreferences { Backend = PipBackendPreference.Dwm });
            pip.ShowOnTop();
            pump(200);
            Assert.False(User32.IsIconic(source.Handle));
            Assert.Single(notices);
            pip.Close();
        });
    }

    [Fact]
    public void Keep_updating_brings_a_minimized_source_back_hidden_without_taking_the_focus()
    {
        using var source = new TargetProcess(new(200, 160, 400, 300));
        OnUiThread(pump =>
        {
            var windows = new WindowController([]);
            using var pip = new PipWindow(source.Handle, windows);
            pip.ApplyPipPreferences(new PipPreferences { Backend = PipBackendPreference.Dwm });
            pip.ShowOnTop();
            pump(150);
            User32.ShowWindow(source.Handle, 6);
            pump(400);
            nint foreground = User32.GetForegroundWindow();
            pip.KeepUpdating();
            pump(300);
            Assert.False(User32.IsIconic(source.Handle));
            Assert.True(windows.IsHidden(source.Handle));
            Assert.True(WindowInfo.IsConcealed(source.Handle));
            Assert.NotEqual(source.Handle, User32.GetForegroundWindow());
            Assert.Equal(foreground, User32.GetForegroundWindow());
            pip.Close();
            pump(150);
            Assert.False(windows.IsHidden(source.Handle));
        });
    }

    // A minimized window draws nothing, so since 22 Nov a source minimized during a view goes behind it instead, without
    // a word, and keeps its taskbar button (WgcPipTests.An_original_minimized_while_shown_goes_behind_its_view_and_keeps_drawing).
    [Fact]
    public void A_source_minimized_during_a_view_goes_behind_it_quietly_and_stays_on_the_taskbar()
    {
        using var source = new TargetProcess(new(200, 160, 400, 300));
        OnUiThread(pump =>
        {
            var windows = new WindowController([]);
            using var pip = new PipWindow(source.Handle, windows);
            var notices = new List<string>();
            pip.Notice += notices.Add;
            pip.ApplyPipPreferences(new PipPreferences { Backend = PipBackendPreference.Dwm });
            pip.ShowOnTop();
            pump(150);
            User32.ShowWindow(source.Handle, 6);
            Assert.True(Desktop.WaitFor(() => windows.IsHidden(source.Handle) && !User32.IsIconic(source.Handle), 3000, () => pump(20)),
                $"Minimized: hidden {windows.IsHidden(source.Handle)}, minimized {User32.IsIconic(source.Handle)}.");
            Assert.True(pip.HiddenWhileMinimized && !windows.IsOffTaskbar(source.Handle), pip.StateDescription);
            Assert.Empty(notices);
            pip.Close();
            pump(150);
            Assert.False(windows.IsHidden(source.Handle));
        });
    }
}
