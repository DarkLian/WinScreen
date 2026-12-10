using System.Text.Json;
using WinScreen.Link;
using WinScreen.Settings;
using Xunit;

namespace WinScreen.Tests;

/// <summary>
/// The Settings program's copy of the settings (P2-15): what the person changed goes to WinScreen whole; what
/// WinScreen changed itself meanwhile is merged in, except where the person changed the same setting since the last
/// apply, which wins with the next one.
/// </summary>
public sealed class SettingsDraftTests
{
    private static string Json(AppSettings settings) => JsonSerializer.Serialize(settings);

    [Fact]
    public void Nothing_changed_is_nothing_to_apply()
    {
        var draft = new SettingsDraft(Json(new AppSettings()));
        Assert.False(draft.Pending);
        Assert.Null(draft.Take());
    }

    [Fact]
    public void A_change_goes_whole_once_and_then_is_settled()
    {
        var draft = new SettingsDraft(Json(new AppSettings()));
        draft.Change(settings => settings.DefaultOpacityPercent = 40);
        Assert.Equal([nameof(AppSettings.DefaultOpacityPercent)], draft.Touched);
        string applied = draft.Take()!;
        Assert.Equal(40, AppSettings.Parse(applied).DefaultOpacityPercent);
        Assert.False(draft.Pending);
        Assert.Null(draft.Take());
    }

    [Fact]
    public void WinScreens_own_change_is_merged_where_the_person_changed_nothing()
    {
        var mine = new AppSettings();
        var draft = new SettingsDraft(Json(mine));
        draft.Change(settings => settings.DefaultOpacityPercent = 40);
        var theirs = new AppSettings { HighlightPinned = true, DefaultOpacityPercent = 70 };
        draft.Merge(AppSettings.Changes(Json(mine), Json(theirs)));
        Assert.True(draft.Current.HighlightPinned); // Theirs: the person never touched it.
        Assert.Equal(40, draft.Current.DefaultOpacityPercent); // The person's, still to be applied.
        Assert.Equal([nameof(AppSettings.DefaultOpacityPercent)], draft.Touched);
        AppSettings next = AppSettings.Parse(draft.Take()!);
        Assert.Equal(40, next.DefaultOpacityPercent);
        Assert.True(next.HighlightPinned);
    }

    [Fact]
    public void A_merge_after_an_apply_takes_WinScreens_value_again()
    {
        var draft = new SettingsDraft(Json(new AppSettings()));
        draft.Change(settings => settings.DefaultOpacityPercent = 40);
        string applied = draft.Take()!;
        var theirs = AppSettings.Parse(applied);
        theirs.DefaultOpacityPercent = 55;
        draft.Merge(AppSettings.Changes(applied, Json(theirs)));
        Assert.Equal(55, draft.Current.DefaultOpacityPercent);
        Assert.False(draft.Pending);
    }

    [Fact]
    public void A_list_WinScreen_added_to_while_the_person_edits_another_is_kept()
    {
        var mine = new AppSettings();
        var draft = new SettingsDraft(Json(mine));
        draft.Change(settings => settings.ExcludedPrograms.Add("game"));
        var theirs = new AppSettings { SavedSetups = [new ProgramSetup { Program = "notepad", Pinned = true }] };
        draft.Merge(AppSettings.Changes(Json(mine), Json(theirs)));
        AppSettings next = AppSettings.Parse(draft.Take()!);
        Assert.Equal(["game"], next.ExcludedPrograms);
        Assert.Equal("notepad", Assert.Single(next.SavedSetups).Program);
    }
    // WinScreen took none of an apply over a shortcut another app holds: the shortcut goes back to the one in effect, and
    // the other change goes again on its own (as the old window did).
    [Fact]
    public void A_refused_shortcut_goes_back_and_the_rest_goes_again()
    {
        var draft = new SettingsDraft(Json(new AppSettings()));
        string had = draft.Current.Hotkeys[AppCommand.TogglePin];
        draft.Change(settings => settings.Hotkeys[AppCommand.TogglePin] = "Ctrl+Alt+F11");
        draft.Change(settings => settings.HighlightPinned = true);
        Assert.NotNull(draft.Take());
        draft.ShortcutsRefused();
        Assert.Equal(had, draft.Current.Hotkeys[AppCommand.TogglePin]);
        Assert.True(draft.Current.HighlightPinned);
        AppSettings again = AppSettings.Parse(draft.Take()!);
        Assert.True(again.HighlightPinned);
        Assert.Equal(had, again.Hotkeys[AppCommand.TogglePin]);
    }

    [Fact]
    public void A_refused_shortcut_alone_leaves_nothing_to_apply()
    {
        var draft = new SettingsDraft(Json(new AppSettings()));
        draft.Change(settings => settings.Hotkeys[AppCommand.TogglePin] = "Ctrl+Alt+F11");
        Assert.NotNull(draft.Take());
        draft.ShortcutsRefused();
        Assert.Null(draft.Take());
        draft.ShortcutsRefused(); // Answered once; a second answer changes nothing.
        Assert.Equal(new AppSettings().Hotkeys[AppCommand.TogglePin], draft.Current.Hotkeys[AppCommand.TogglePin]);
    }

    // WinScreen saved something of its own (a setup from a window's menu) before it answered: that stays after a refusal.
    [Fact]
    public void What_WinScreen_merged_before_it_refused_is_kept()
    {
        var draft = new SettingsDraft(Json(new AppSettings()));
        draft.Change(settings => settings.Hotkeys[AppCommand.TogglePin] = "Ctrl+Alt+F11");
        Assert.NotNull(draft.Take());
        var theirs = AppSettings.Parse(Json(new AppSettings()));
        theirs.SavedSetups.Add(new ProgramSetup { Program = "notepad", Pinned = true });
        draft.Merge(AppSettings.Changes(Json(new AppSettings()), Json(theirs)));
        draft.ShortcutsRefused();
        Assert.Equal(["notepad"], draft.Current.SavedSetups.Select(setup => setup.Program));
        Assert.Null(draft.Take()); // WinScreen has the setup already: nothing is left to send.
    }
}
