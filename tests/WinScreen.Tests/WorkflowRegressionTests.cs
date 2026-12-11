using System.Reflection;
using WinScreen.Hotkeys;
using WinScreen.Settings;
using WinScreen.Tray;
using WinScreen.Windows;
using Xunit;
using WinScreen.Tests.Support;

namespace WinScreen.Tests;

public sealed class WorkflowRegressionTests
{
    [Fact]
    [Trait("Category", "RealWindows")]
    public void A_disk_save_failure_releases_reserved_shortcuts_and_keeps_live_settings()
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-failed-save-").FullName;
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                string path = Path.Combine(folder, "settings.json");
                var settings = new AppSettings { WelcomeShown = true, Notifications = NotificationMode.Problems, ShowToolbar = false,
                    Hotkeys = CommandCatalog.All.ToDictionary(command => command, _ => "") };
                using var app = new TrayApplication(new WindowController([]), settings, path, startup: Setup.OwnStartup());
                try
                {
                    File.Delete(path);
                    Directory.CreateDirectory(path); // The atomic file replacement must fail.
                    var draft = settings.Clone();
                    draft.Notifications = NotificationMode.All;
                    draft.Hotkeys[AppCommand.TogglePin] = "Ctrl+Shift+F19";
                    var failure = Assert.Throws<TargetInvocationException>(() => typeof(TrayApplication)
                        .GetMethod("Apply", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(app, [draft]));
                    Assert.True(failure.InnerException is IOException or UnauthorizedAccessException);
                    Assert.False(settings.ShowNotifications);
                    Assert.Empty(settings.Hotkeys[AppCommand.TogglePin]);
                    using var other = new HotkeyHost();
                    Assert.True(other.TryRegister(101, 2 | 4, Keys.F19, out string? reason), reason);
                }
                finally { app.ExitThread(); }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    // Reported on 1.7.0: another app held Ctrl+Alt+G, Glass's shortcut, and no change in Settings was taken any more. A
    // shortcut that couldn't be had before stops nothing; one asked for now and not to be had still does.
    [Fact]
    [Trait("Category", "RealWindows")]
    public void A_shortcut_another_app_holds_stops_only_the_change_that_asks_for_it()
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-shortcuts-").FullName;
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                var settings = new AppSettings { WelcomeShown = true, Notifications = NotificationMode.Off, ShowToolbar = false,
                    Hotkeys = CommandCatalog.All.ToDictionary(command => command, _ => "") };
                settings.Hotkeys[AppCommand.ToggleGlass] = "Ctrl+Shift+F20";
                settings.Hotkeys[AppCommand.ToggleDark] = "Ctrl+Shift+F20"; // The same twice, as an edited file can have it.
                settings.Hotkeys[AppCommand.TogglePin] = "Ctrl+Shift+F21";
                using var other = new HotkeyHost();
                Assert.True(other.TryRegister(100, 2 | 4, Keys.F20, out string? reason), reason);
                Assert.True(other.TryRegister(101, 2 | 4, Keys.F19, out reason), reason);
                string path = Path.Combine(folder, "settings.json");
                using var app = new TrayApplication(new WindowController([]), settings, path, startup: Setup.OwnStartup());
                IReadOnlyList<HotkeyProblem> Apply(Action<AppSettings> change)
                {
                    AppSettings changed = settings.Clone();
                    change(changed);
                    return (IReadOnlyList<HotkeyProblem>)typeof(TrayApplication)
                        .GetMethod("Apply", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(app, [changed])!;
                }
                bool Taken(int id, Keys key)
                {
                    using var probe = new HotkeyHost();
                    return !probe.TryRegister(id, 2 | 4, key, out _);
                }
                try
                {
                    Assert.Empty(Apply(changed => changed.PipMiddleClickScroll = !changed.PipMiddleClickScroll));
                    Assert.Equal(settings.PipMiddleClickScroll, AppSettings.Load(path).PipMiddleClickScroll);
                    Assert.False(settings.PipMiddleClickScroll);
                    Assert.Equal("Ctrl+Shift+F20", settings.Hotkeys[AppCommand.ToggleGlass]);

                    Assert.Equal([AppCommand.TogglePin], Apply(changed => changed.Hotkeys[AppCommand.TogglePin] = "Ctrl+Shift+F19").Select(problem => problem.Command));
                    Assert.Equal("Ctrl+Shift+F21", settings.Hotkeys[AppCommand.TogglePin]);
                    Assert.True(Taken(102, Keys.F21), "A refused change gave up the shortcut it had.");

                    Assert.Empty(Apply(changed => changed.Hotkeys[AppCommand.TogglePin] = "Ctrl+Shift+F18"));
                    Assert.True(Taken(103, Keys.F18) && !Taken(104, Keys.F21), "The new shortcut wasn't taken in place of the old one.");

                    // Let go by the other app, it is WinScreen's with the next change.
                    other.UnregisterAll();
                    Assert.Empty(Apply(changed => changed.PipMiddleClickScroll = true));
                    Assert.True(Taken(105, Keys.F20), "The freed shortcut wasn't taken.");
                }
                finally { app.ExitThread(); }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void A_recovery_lock_timeout_never_reads_or_changes_the_journal()
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-lock-").FullName;
        using var ready = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            using Mutex mutex = RecoveryWatcher.ForRecovery(out bool held);
            Assert.True(held);
            ready.Set();
            release.Wait();
            mutex.ReleaseMutex();
        });
        holder.Start();
        ready.Wait();
        try
        {
            string path = Path.Combine(folder, "journal.json");
            File.WriteAllText(path, "deliberately invalid journal");
            var controller = new WindowController([], new ChangeJournal(path));
            controller.RecoverFromJournal();
            Assert.True(controller.RecoveryBlocked);
            Assert.Equal("deliberately invalid journal", File.ReadAllText(path));
            Assert.Single(Directory.GetFiles(folder));
        }
        finally { release.Set(); holder.Join(); Directory.Delete(folder, true); }
    }
}

[Trait("Category", "RealWindows")]
public sealed class ConcealmentOwnershipTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_failed_restore_keeps_the_view_mapping_until_a_retry_reveals_the_source(bool shrink)
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-retry-").FullName;
        try
        {
            using var target = new Support.TargetProcess(new Rectangle(200, 200, 400, 300));
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                var controller = new WindowController([], new ChangeJournal(Path.Combine(folder, "journal.json")));
                var settings = new AppSettings { ShowToolbar = false,
                    Notifications = NotificationMode.Problems, WelcomeShown = true,
                    Hotkeys = CommandCatalog.All.ToDictionary(command => command, _ => "") };
                using var app = new TrayApplication(controller, settings, Path.Combine(folder, "settings.json"), startup: Setup.OwnStartup());
                try
                {
                    // OpenViewOf has said whether to hide the original since 17 Nov: a view the person opens does.
                    MethodInfo open = typeof(TrayApplication).GetMethod(shrink ? "Shrink" : "OpenViewOf", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    open.Invoke(app, open.GetParameters().Length == 1 ? [target.Handle] : [target.Handle, true]);
                    var mapping = (System.Collections.IDictionary)typeof(TrayApplication)
                        .GetField(shrink ? "_shrunk" : "_pips", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(app)!;
                    if (!shrink) ((WinScreen.Pip.PipWindow)mapping[target.Handle]!).SetOriginalHidden(true);
                    target.Hang();
                    var run = typeof(TrayApplication).GetMethod("Run", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    run.Invoke(app, [AppCommand.RestoreWindow, target.Handle]);
                    Assert.True(mapping.Contains(target.Handle));
                    Assert.True(controller.NeedsRecoveryWatcher);
                    target.Unhang();
                    run.Invoke(app, [AppCommand.RestoreWindow, target.Handle]);
                    Assert.False(mapping.Contains(target.Handle));
                    Assert.False(controller.IsHidden(target.Handle));
                    Assert.False(WindowInfo.IsConcealed(target.Handle));
                }
                finally { app.ExitThread(); }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Only_the_owner_can_reveal_and_chosen_opacity_survives_concealment()
    {
        using var target = new Support.TargetProcess(new Rectangle(200, 200, 400, 300));
        var controller = new WindowController([]);
        object first = new(), second = new();
        try
        {
            controller.SetOpacity(target.Handle, 128);
            controller.HideOwned(target.Handle, first);
            Assert.Equal(128, controller.OpacityOf(target.Handle));
            controller.Park(target.Handle);
            controller.SetParkedReachable(target.Handle, true); // A visit makes it faint for a while.
            controller.SetParkedReachable(target.Handle, false);
            controller.Unpark(target.Handle);
            Assert.True(controller.IsHidden(target.Handle));
            Assert.Throws<WindowOperationException>(() => controller.HideOwned(target.Handle, second));
            Assert.Throws<WindowOperationException>(() => controller.ShowOwned(target.Handle, second));
            Assert.True(controller.NeedsRecoveryWatcher);
            controller.ShowOwned(target.Handle, first);
            Assert.False(controller.NeedsRecoveryWatcher);
            Assert.Equal(128, controller.OpacityOf(target.Handle));
        }
        finally { controller.RestoreAll(); }
    }
}
