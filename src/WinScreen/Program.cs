using static WinScreen.Localization.UiText;
using Velopack;
using WinScreen.Diagnostics;
using WinScreen.Hotkeys;
using WinScreen.Localization;
using WinScreen.Settings;
using WinScreen.Tray;
using WinScreen.Windows;

namespace WinScreen;

internal static class Program
{
    private static string DataFolder =>
        Environment.GetEnvironmentVariable(AppRoles.DataFolderVariable)
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinScreen");

    // The administrator helper's own files are in a folder only administrators can change (AdministratorData).
    private static string? _helperFolder;

    private static string FilesFolder(AppRole role) => role == AppRole.Helper ? _helperFolder ?? DataFolder : DataFolder;

    private static string SoundJournal(AppRole role) => Path.Combine(FilesFolder(role), AppRoles.SoundJournalFile(role));

    private static ChangeJournal Journal(AppRole role) =>
        new(Path.Combine(FilesFolder(role), AppRoles.JournalFile(role)), AppRoles.RecoveryMutexName(role));

    // Elevated: its own folder, and its temporary files there too (Path.GetTempPath reads TMP). False when it can't be
    // made safe: the helper doesn't run then.
    private static bool UseHelperFolder()
    {
        try { _helperFolder = AdministratorData.Prepare(DataFolder); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidOperationException) { return false; }
        if (_helperFolder != DataFolder)
        {
            string temporary = Path.Combine(_helperFolder, "Temp");
            Environment.SetEnvironmentVariable("TMP", temporary);
            Environment.SetEnvironmentVariable("TEMP", temporary);
        }
        return true;
    }

    [STAThread]
    private static void Main(string[] arguments)
    {
        // A helper started for a copy whose data is elsewhere; its own watcher inherits this.
        if (AppRoles.DataFolderFrom(arguments) is { } dataFolder) Environment.SetEnvironmentVariable(AppRoles.DataFolderVariable, dataFolder);
        if (RecoveryWatcher.ParentFrom(arguments) is { } parent)
        {
            AppRole watched = AppRoles.WatcherRole(arguments);
            if (watched == AppRole.Helper && !UseHelperFolder()) return;
            RecoveryWatcher.WatchUntilRecovered(parent, () => RecoverLeftWindows(watched), AppRoles.MutexName(watched),
                AppRoles.RecoveryMutexName(watched));
            return;
        }
        if (Elevation.WaitingFor(arguments) is { } previous) Elevation.WaitForExit(previous);

        // From the Microsoft Store, Windows installs and updates it, and it already has its own place on the taskbar.
        if (!Native.StorePackage.Installed) VelopackApp.Build()
            .SetAutoApplyOnStartup(false)
            .OnBeforeUpdateFastCallback(_ =>
            {
                RunningInstance.Close();
                SettingsHost.EndLeftOver();
            })
            .OnBeforeUninstallFastCallback(_ =>
            {
                // First, so WinScreen stops starting at sign-in even if the running copy won't close.
                try { new StartWithWindows().TurnOffForUninstall(); }
                catch (IOException caught) { Diagnostics.Log.Swallowed(caught); }
                RunningInstance.Close();
                SettingsHost.EndLeftOver();
                FinishUninstall();
            })
            .Run();

        ApplicationConfiguration.Initialize();
        string settingsPath = Path.Combine(DataFolder, "settings.json");
        AppSettings settings = AppSettings.Load(settingsPath, keepDamaged: !Native.ProcessInfo.SelfElevated);
        UiText.Initialize(settings.Language);
        MenuStyle.UseTheme(settings.Theme);
        Native.Translucency.Allowed = settings.MenuTransparency;

        CommandLineRequest request = CommandLine.Parse(arguments);
        if (request is not CommandLineRequest.None)
        {
            Environment.ExitCode = (int)CommandLine.Handle(request);
            return;
        }

        if (Environment.OSVersion.Version.Build < Native.WindowsBuild.Minimum)
        {
            Settings.ThemedMessage.Show(null, T("errors.app.windowsTooOld"), "WinScreen");
            return;
        }

        AppRole role = AppRoles.Choose(Native.ProcessInfo.SelfElevated, Native.ProcessInfo.SplitToken, settings.RunAsAdministrator,
            settings.AdministratorHelper, arguments.Contains(AppRoles.SingleArgument));
        bool fromShortcut = Launch.FromShortcut();
        Mutex? singleInstance = null;
        bool isFirstCopy;
        // One made by a copy running as administrator may be closed to this one: that copy is running.
        try { singleInstance = new Mutex(true, AppRoles.MutexName(role), out isFirstCopy); }
        catch (UnauthorizedAccessException) { isFirstCopy = false; }
        using Mutex? held = singleInstance;
        if (!isFirstCopy)
        {
            // A second helper (the sign-in task and the ordinary copy both started one) just goes.
            // At sign-in an installed copy may have started first: nobody asked for anything.
            if (role != AppRole.Helper && !Launch.ByStoreStartup && !Launch.AskRunningCopy())
                Settings.ThemedMessage.Show(null, T("errors.app.alreadyRunning"), "WinScreen");
            return;
        }

        // Asked once: a copy started as administrator that Windows still ran without the rights carries on as it is.
        // A standard account isn't asked: Windows would want another person's password and run WinScreen as them.
        // With the helper chosen this copy stays as it is and starts the helper instead (TrayApplication).
        if (settings.RunAsAdministrator && !Native.ProcessInfo.SelfElevated && Native.ProcessInfo.CanElevate &&
            !AppRoles.WantsHelper(role, settings.RunAsAdministrator, settings.AdministratorHelper, Native.ProcessInfo.CanElevate) &&
            !arguments.Contains(Elevation.ElevatedArgument) && Elevation.StartElevatedCopy(fromShortcut))
            return;

        // The protected copy runs only as the helper of the program it was copied from, of the same version. A copy left
        // from before an update (or one settings would make the one elevated copy) starts the person's own copy, which
        // starts the new helper (Windows asks once), and goes.
        if (ProtectedCopy.Default.Read(Environment.ProcessPath) is not null &&
            (role != AppRole.Helper || ProtectedCopy.Default.IsStale(Environment.ProcessPath)))
        {
            Elevation.HandOverToOrdinaryCopy();
            return;
        }

        if (role == AppRole.Helper && !UseHelperFolder()) return;
        Settings.ProgramIcons.File = Path.Combine(FilesFolder(role), "program-paths.json");

        // Only the copy that carries on writes the log: not a second copy, nor one handing over to an elevated one.
        Log.Start(FilesFolder(role), role == AppRole.Helper ? "helper" : "app", AppRoles.LogFile(role));
        StartupFacts.LogInBackground();
        if (Native.StorePackage.Installed && role != AppRole.Helper) Native.StorePackage.StartAgainAfterUpdate();

        var windows = new WindowController(settings.ExcludedPrograms, Journal(role));
        windows.RecoverFromJournal();
        ProgramSound.Recover(Native.AudioSessions.Instance, SoundJournal(role));
        var sound = new ProgramSound(Native.AudioSessions.Instance, SoundJournal(role));

        // A crash must not leave someone's window see-through and impossible to click, nor a program muted.
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            windows.RestoreAll();
            ProgramSound.Recover(Native.AudioSessions.Instance, SoundJournal(role));
            Log.Event("app.exited");
            Log.Flush(TimeSpan.FromMilliseconds(500));
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            windows.RestoreAll();
            ProgramSound.Recover(Native.AudioSessions.Instance, SoundJournal(role));
            if (e.ExceptionObject is Exception crash) Log.Error("app.crashed", crash);
            Log.Flush(TimeSpan.FromSeconds(1));
        };
        Application.ThreadException += (_, e) =>
        {
            windows.RestoreAll();
            ProgramSound.Recover(Native.AudioSessions.Instance, SoundJournal(role));
            Log.Error("app.stopped", e.Exception);
            Log.Flush(TimeSpan.FromSeconds(1));
            MessageBox.Show(e.Exception.Message, T("errors.app.unexpectedStop"), MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            Application.Exit();
        };

        Application.Run(new TrayApplication(windows, settings, settingsPath, sound,
            Elevation.SettingsPage(arguments) ?? (fromShortcut ? 0 : null), role));
    }

    private static bool RecoverLeftWindows(AppRole role)
    {
        AppSettings settings = AppSettings.Load(Path.Combine(DataFolder, "settings.json"), keepDamaged: !Native.ProcessInfo.SelfElevated);
        UiText.Initialize(settings.Language);
        // Called only once that copy is gone, so the log has a single writer.
        Log.Start(FilesFolder(role), "watcher", AppRoles.LogFile(role));
        bool done = PutBackLeft(settings, role, out int left);
        Log.Event("watcher.recovered", ("done", done), ("left", left));
        Log.Flush(TimeSpan.FromSeconds(1));
        return done;
    }

    private static bool PutBackLeft(AppSettings settings, AppRole role, out int left)
    {
        var windows = new WindowController(settings.ExcludedPrograms, Journal(role));
        windows.RecoverFromJournal();
        // Sessions on a device that isn't there now wait for the next start; they don't keep the watcher going.
        ProgramSound.Recover(Native.AudioSessions.Instance, SoundJournal(role));
        left = windows.PendingRestores;
        return !windows.RecoveryBlocked && left == 0;
    }

    private static void FinishUninstall()
    {
        ApplicationConfiguration.Initialize();
        AppSettings settings = AppSettings.Load(Path.Combine(DataFolder, "settings.json"), keepDamaged: false);
        UiText.Initialize(settings.Language);
        MenuStyle.UseTheme(settings.Theme);

        // The uninstaller ends WinScreen and its watcher before this runs, so nothing else puts their windows back.
        bool allPutBack = PutBackLeft(settings, AppRole.Ordinary, out _);

        new UninstallData(DataFolder)
        {
            Elapsed = () => DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime,
            Quiet = () => Environment.GetEnvironmentVariable(AppRoles.DataFolderVariable) is not null ||
                          UninstallData.AskedQuietly(Native.ParentProcess.CommandLineOf(Native.ParentProcess.Id)),
            StoreCopy = Native.StorePackage.InstalledBeside,
            Ask = UninstallQuestion.Delete,
        }.Offer(allPutBack);
    }
}
