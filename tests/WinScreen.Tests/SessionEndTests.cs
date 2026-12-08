using System.Reflection;
using Microsoft.Win32;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

/// <summary>
/// Signing out or shutting down ends WinScreen without its own exit, and apps save where their windows are as the
/// session ends. Before, only recordings were finished, so a rolled-up, borderless or see-through window could be
/// saved that way by its app. The windows now go back as the session starts to end, as at exit.
/// </summary>
[Trait("Category", "RealWindows")]
public sealed class SessionEndTests
{
    private static AppSettings Quiet() => new()
    {
        WelcomeShown = true, Notifications = NotificationMode.Problems, ShowToolbar = false, Language = "en",
        Hotkeys = CommandCatalog.All.ToDictionary(command => command, _ => ""),
    };

    // SystemEvents can't be made to raise SessionEnding here: its handler is called as SystemEvents would call it.
    private static void SessionEnding(TrayApplication app) =>
        typeof(TrayApplication).GetMethod("PutBackForSessionEnd", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(app, [null, new SessionEndingEventArgs(SessionEndReasons.Logoff)]);

    [Fact]
    public void A_changed_window_is_put_back_as_the_session_ends()
    {
        using var target = new TargetProcess(new Rectangle(300, 220, 400, 300));
        target.UseFrame();
        string folder = Directory.CreateTempSubdirectory("winscreen-session-").FullName;
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                var windows = new WindowController([]);
                var app = new TrayApplication(windows, Quiet(), Path.Combine(folder, "settings.json"), startup: Setup.OwnStartup());
                try
                {
                    int height = Desktop.BoundsOf(target.Handle).Height;
                    Assert.True(windows.ToggleRollUp(target.Handle));
                    windows.SetOpacity(target.Handle, 128);
                    SessionEnding(app);
                    Assert.False(windows.IsRolledUp(target.Handle), "The window was still rolled up as the session ended.");
                    Assert.Equal(height, Desktop.BoundsOf(target.Handle).Height);
                    Assert.Equal(0, windows.PendingRestores);
                    Assert.False(app.Exiting); // A sign-out can still be called off.
                }
                finally { app.ExitThread(); windows.RestoreAll(); }
            });
        }
        finally { Directory.Delete(folder, true); }
    }
}
