using WinScreen.Link;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

/// <summary>
/// While WinScreen's Settings program runs, its windows are WinScreen's own: no window command, effect or view takes
/// them as a target (P2-15 Stage 2). A test target stands in for the Settings process; it never connects, which is
/// enough for WinScreen to count it as its own until Settings ends.
/// </summary>
[Trait("Category", "RealWindows")]
public sealed class SettingsProcessTests
{
    private static SettingsHooks Hooks() => new()
    {
        Settings = () => new AppSettings(), Apply = _ => [], Registered = _ => false, StartsWithWindows = () => false,
        HotkeyFree = _ => true, Capabilities = () => new SettingsCapabilities(),
    };

    [Fact]
    public void Every_window_command_refuses_a_window_of_the_Settings_program_while_it_runs()
    {
        using var target = new TargetProcess(new Rectangle(220, 200, 420, 300), title: "Stands in for WinScreen Settings");
        var windows = new WindowController([]);
        Assert.True(windows.CanControl(target.Handle));
        var host = new SettingsHost(Hooks(), Path.GetTempPath(), action => action(), (_, _) => (uint)target.ProcessId);
        try
        {
            Assert.True(host.Open());
            Assert.True(OwnProcess.Owns(target.Handle));
            // The one check every window command passes first (TrayApplication.RunOnDisplay), and the toolbar's.
            Assert.Equal(Localization.UiText.T("errors.window.ownProcess"), windows.Refusal(target.Handle));
            Assert.False(windows.CanControl(target.Handle));
        }
        finally { host.Dispose(); }
        Assert.False(OwnProcess.Owns(target.Handle));
        Assert.True(windows.CanControl(target.Handle));
    }
}
