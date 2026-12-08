using System.Reflection;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

/// <summary>
/// Turning on Run as administrator restarts WinScreen elevated. The elevated copy can't be called back once it starts,
/// so the windows are put back first, the way exit and a language restart go: before, it started first, and a window
/// that couldn't be put back left both copies running. The restart is also marked as one, so an update waiting to
/// install isn't installed under the new copy's files.
/// </summary>
[Trait("Category", "RealWindows")]
public sealed class AdministratorRestartTests
{
    private static AppSettings Quiet() => new()
    {
        WelcomeShown = true, Notifications = NotificationMode.Problems, ShowToolbar = false, Language = "en",
        Hotkeys = CommandCatalog.All.ToDictionary(command => command, _ => ""),
    };

    private static void InFolder(Action<string> test)
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-administrator-").FullName;
        try { WindowMenuBuilderTests.OnUiThread(() => test(Path.Combine(folder, "settings.json"))); }
        finally { Directory.Delete(folder, true); }
    }

    private static void RestartAsAdministrator(TrayApplication app) =>
        typeof(TrayApplication).GetMethod("RestartAsAdministrator", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(app, []);

    private static bool Restarting(TrayApplication app) =>
        (bool)typeof(TrayApplication).GetField("_restarting", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(app)!;

    [Fact]
    public void The_window_is_put_back_before_the_elevated_copy_starts()
    {
        using var target = new TargetProcess(new Rectangle(300, 220, 400, 300));
        target.UseFrame();
        InFolder(path =>
        {
            var windows = new WindowController([]);
            bool? rolledUpWhenStarted = null, restartingWhenStarted = null;
            TrayApplication? app = null;
            app = new TrayApplication(windows, Quiet(), path, startup: Setup.OwnStartup())
            {
                StartElevated = () =>
                {
                    rolledUpWhenStarted = windows.IsRolledUp(target.Handle);
                    restartingWhenStarted = Restarting(app!);
                    return true;
                },
            };
            try
            {
                int height = Desktop.BoundsOf(target.Handle).Height;
                Assert.True(windows.ToggleRollUp(target.Handle));
                RestartAsAdministrator(app);
                Assert.False(rolledUpWhenStarted ?? true, "The elevated copy started while the window was still rolled up.");
                Assert.True(restartingWhenStarted, "The restart wasn't marked as one: a waiting update would install under the new copy.");
                Assert.Equal(height, Desktop.BoundsOf(target.Handle).Height);
                Assert.True(app.Exiting);
            }
            finally { if (!app.Exiting) app.ExitThread(); windows.RestoreAll(); }
        });
    }

    [Fact]
    public void Declined_it_keeps_running_and_isnt_marked_as_restarting()
    {
        InFolder(path =>
        {
            var app = new TrayApplication(new WindowController([]), Quiet(), path, startup: Setup.OwnStartup()) { StartElevated = () => false };
            try
            {
                RestartAsAdministrator(app);
                Assert.False(app.Exiting);
                Assert.False(Restarting(app));
                Assert.False(AppSettings.Load(path).RunAsAdministrator);
            }
            finally { if (!app.Exiting) app.ExitThread(); }
        });
    }
}
