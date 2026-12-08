using WinScreen.Settings;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

public sealed class FullScreenPolicyTests
{
    private static FullScreenAction Decide(AppCommand command, FullScreenState state, bool pause = true,
        bool targetHasView = false, bool anyViewOpen = false) =>
        FullScreenPolicy.Decide(command, state, pause, targetHasView, anyViewOpen);

    [Theory]
    [InlineData(FullScreenState.None)]
    [InlineData(FullScreenState.Busy)]
    [InlineData(FullScreenState.Exclusive)]
    [InlineData(FullScreenState.Presentation)]
    public void A_view_can_always_be_closed_in_every_state(FullScreenState state)
    {
        Assert.Equal(FullScreenAction.Run, Decide(AppCommand.OpenPip, state, targetHasView: true));
        Assert.NotEqual(FullScreenAction.Refuse, Decide(AppCommand.OpenPip, state, anyViewOpen: true));
    }

    [Theory]
    [InlineData(FullScreenState.Busy)]
    [InlineData(FullScreenState.Exclusive)]
    [InlineData(FullScreenState.Presentation)]
    public void The_hotkey_pressed_in_a_game_closes_the_latest_view(FullScreenState state) =>
        Assert.Equal(FullScreenAction.CloseLatestView, Decide(AppCommand.OpenPip, state, anyViewOpen: true));

    // 9 Dec 2026, owner: Ctrl+Alt didn't open the sheet over full-screen Chrome with the pause off.
    [Theory]
    [InlineData(FullScreenState.None, true, true)]
    [InlineData(FullScreenState.Busy, true, false)]
    [InlineData(FullScreenState.Busy, false, true)]
    [InlineData(FullScreenState.Presentation, false, true)]
    [InlineData(FullScreenState.Exclusive, false, false)]
    public void The_shortcut_sheet_shows_over_a_full_screen_app_unless_the_pause_is_on(FullScreenState state, bool pause, bool shows) =>
        Assert.Equal(shows, FullScreenPolicy.ShowsShortcutSheet(state, pause));

    [Theory]
    [InlineData(FullScreenState.Busy)]
    [InlineData(FullScreenState.Exclusive)]
    [InlineData(FullScreenState.Presentation)]
    public void Other_commands_stay_paused_by_default(FullScreenState state) =>
        Assert.Equal(FullScreenAction.Refuse, Decide(AppCommand.TogglePin, state));

    /// <summary>Taking click-through, pins, Anchors or the toolbar away never waits for a game to end.</summary>
    [Theory]
    [InlineData(AppCommand.ClickThroughOffEverywhere)]
    [InlineData(AppCommand.UnpinEverywhere)]
    [InlineData(AppCommand.HideAnchors)]
    [InlineData(AppCommand.HideToolbar)]
    public void Commands_for_every_window_always_run(AppCommand command)
    {
        foreach (FullScreenState state in Enum.GetValues<FullScreenState>())
            Assert.Equal(FullScreenAction.Run, Decide(command, state));
        Assert.True(CommandCatalog.ForAllWindows(command));
        Assert.Contains(command, CommandCatalog.All);
        Assert.False(new AppSettings().Hotkeys.ContainsKey(command));
    }

    [Fact]
    public void Exclusive_mode_explains_itself_instead_of_opening_a_view() =>
        Assert.Equal(FullScreenAction.ExplainExclusive, Decide(AppCommand.OpenPip, FullScreenState.Exclusive));

    // The pause off lets a view open and the picker choose over any full-screen app; on, both wait (the old
    // "Still allow opening Picture-in-Picture" switch only repeated the pause being off, and was removed).
    [Fact]
    public void Opening_a_view_in_full_screen_follows_the_pause()
    {
        Assert.Equal(FullScreenAction.Run, Decide(AppCommand.OpenPip, FullScreenState.Busy, pause: false));
        Assert.Equal(FullScreenAction.Run, Decide(AppCommand.PickPipSource, FullScreenState.Busy, pause: false));
        Assert.Equal(FullScreenAction.Refuse, Decide(AppCommand.OpenPip, FullScreenState.Busy));
        Assert.Equal(FullScreenAction.Refuse, Decide(AppCommand.PickPipSource, FullScreenState.Busy, anyViewOpen: true));
        Assert.Equal(FullScreenAction.Refuse, Decide(AppCommand.OpenPip, FullScreenState.Presentation));
        // Nothing shows over a game in exclusive full screen, pause or not.
        Assert.Equal(FullScreenAction.ExplainExclusive, Decide(AppCommand.OpenPip, FullScreenState.Exclusive, pause: false));
        Assert.Equal(FullScreenAction.CloseLatestView, Decide(AppCommand.OpenPip, FullScreenState.Exclusive, pause: false, anyViewOpen: true));
        Assert.Equal(FullScreenAction.Refuse, Decide(AppCommand.PickPipSource, FullScreenState.Exclusive, pause: false));
    }

    [Fact]
    public void Turning_pause_off_lets_everything_run()
    {
        foreach (FullScreenState state in Enum.GetValues<FullScreenState>())
            Assert.Equal(FullScreenAction.Run, Decide(AppCommand.TogglePin, state, pause: false));
    }

    [Fact]
    public void New_settings_pause_in_full_screen() => Assert.True(new AppSettings().PauseInFullScreen);
}
