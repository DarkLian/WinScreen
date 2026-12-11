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
/// that couldn't be put back left both copies running. Like a language restart it asks first when there are views or
/// changed windows, so saying no, or then turning Windows' prompt down, never closes them unasked. The restart is also
/// marked as one, so an update waiting to install isn't installed under the new copy's files.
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
        typeof(TrayApplication).GetMethod("RestartAsAdministrator", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(app, [false]); // Not asked yet.

    private static System.Collections.IDictionary Views(TrayApplication app) =>
        (System.Collections.IDictionary)typeof(TrayApplication).GetField("_pips", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(app)!;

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
            var asked = new List<(int Views, int Windows)>();
            TrayApplication? app = null;
            app = new TrayApplication(windows, Quiet(), path, startup: Setup.OwnStartup())
            {
                AskToRestartAsAdministrator = (views, changed) => { asked.Add((views, changed)); return true; },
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
                Assert.Equal([(0, 1)], asked);
                Assert.False(rolledUpWhenStarted ?? true, "The elevated copy started while the window was still rolled up.");
                Assert.True(restartingWhenStarted, "The restart wasn't marked as one: a waiting update would install under the new copy.");
                Assert.Equal(height, Desktop.BoundsOf(target.Handle).Height);
                Assert.True(app.Exiting);
            }
            finally { if (!app.Exiting) app.ExitThread(); windows.RestoreAll(); }
        });
    }

    [Fact]
    public void With_a_view_open_it_asks_and_later_closes_nothing()
    {
        using var target = new TargetProcess(new Rectangle(300, 220, 400, 300));
        target.UseFrame();
        InFolder(path =>
        {
            var windows = new WindowController([]);
            bool answer = false, started = false;
            var asked = new List<(int Views, int Windows)>();
            var app = new TrayApplication(windows, Quiet(), path, startup: Setup.OwnStartup())
            {
                AskToRestartAsAdministrator = (views, changed) => { asked.Add((views, changed)); return answer; },
                StartElevated = () => started = true,
            };
            try
            {
                MethodInfo open = typeof(TrayApplication).GetMethod("OpenViewOf", BindingFlags.Instance | BindingFlags.NonPublic)!;
                Assert.NotNull(open.Invoke(app, [target.Handle, false]));
                Assert.True(Views(app).Contains(target.Handle));

                // Later: the view stays, and Windows isn't asked for rights.
                RestartAsAdministrator(app);
                Assert.Single(asked);
                Assert.Equal(1, asked[0].Views);
                Assert.False(started);
                Assert.False(app.Exiting);
                Assert.True(Views(app).Contains(target.Handle), "The view closed though the restart was put off.");

                // Yes: the view closes, then the elevated copy starts.
                answer = true;
                RestartAsAdministrator(app);
                Assert.Equal(2, asked.Count);
                Assert.True(started);
                Assert.False(Views(app).Contains(target.Handle));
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

    /// <summary>
    /// The two-second check on the helper goes on while Windows asks (the call that asks lets timers run), and asked
    /// again each time: three questions in a row for anyone who took over two seconds to answer (11 Dec 2026).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // Said yes: a helper that takes a moment to show itself isn't asked for again.
    public void Windows_is_asked_once_for_the_helper_however_long_the_answer_takes(bool yes)
    {
        if (!Native.ProcessInfo.CanElevate) { Skipped.Because("This account can't run anything as administrator."); return; }
        InFolder(path =>
        {
            int asked = 0;
            AppSettings settings = Quiet();
            settings.Notifications = NotificationMode.Off;
            var app = new TrayApplication(new WindowController([]), settings, path, role: AppRole.Ordinary, startup: Setup.OwnStartup())
            {
                StartHelperCopy = (_, _) =>
                {
                    asked++;
                    var open = System.Diagnostics.Stopwatch.StartNew();
                    while (open.ElapsedMilliseconds < 5000)
                    {
                        Application.DoEvents();
                        Thread.Sleep(20);
                    }
                    return yes ? HelperStart.Asked : HelperStart.None;
                },
            };
            try
            {
                settings.RunAsAdministrator = true;
                typeof(TrayApplication).GetMethod("StartHelper", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(app, [false]);
                var after = System.Diagnostics.Stopwatch.StartNew();
                while (after.ElapsedMilliseconds < 5000)
                {
                    Application.DoEvents();
                    Thread.Sleep(20);
                }
                Assert.Equal(1, asked);
                Assert.Equal(yes, settings.RunAsAdministrator); // Turned down, it stays off.
            }
            finally { if (!app.Exiting) app.ExitThread(); }
        });
    }
}
