using Windows.ApplicationModel.Activation;
using WinScreen.Hotkeys;
using WinScreen.Native;

namespace WinScreen.Tray;

// Started from a shortcut (the taskbar, Start, the desktop), WinScreen opens Settings: once it has started, or in the
// copy already running. Started at sign-in, after an update or by the installer it stays in the tray.
internal static class Launch
{
    // A message of its own, so a copy running as administrator can let just this one in from a copy that isn't.
    internal const string OpenSettingsMessage = "WinScreen.OpenSettings";

    internal static int OpenSettings { get; } = StartedBy.RegisterWindowMessage(OpenSettingsMessage);

    // WM_CLOSE from a copy without administrator rights doesn't reach one running with them: the uninstaller's close.
    internal const string CloseMessage = "WinScreen.Close";

    internal static int Close { get; } = StartedBy.RegisterWindowMessage(CloseMessage);

    // A tile in Start isn't a shortcut. Arguments come only from WinScreen starting itself again.
    internal static bool FromShortcut() =>
        StorePackage.Activation == ActivationKind.Launch && Environment.GetCommandLineArgs().Length == 1 ||
        ByHand(StartedBy.Shortcut(), Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));

    internal static bool ByStoreStartup =>
        StorePackage.Activation == ActivationKind.StartupTask;

    // A shortcut in a Startup folder is Windows starting WinScreen at sign-in.
    internal static bool ByHand(string? link, params string[] startupFolders) =>
        !string.IsNullOrEmpty(link) && !startupFolders.Any(folder => !string.IsNullOrEmpty(folder) &&
            string.Equals(Path.GetDirectoryName(link)?.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));

    internal static void LetIn(nint hostWindow)
    {
        if (OpenSettings != 0) StartedBy.LetIn(hostWindow, OpenSettings);
        if (Close != 0) StartedBy.LetIn(hostWindow, Close);
    }

    // The running copy opens its Settings; false when there is none to ask, such as one in another folder.
    internal static bool AskRunningCopy()
    {
        nint window = User32.FindWindow(null, HotkeyHost.WindowTitle);
        if (window == 0 || OpenSettings == 0) return false;
        User32.GetWindowThreadProcessId(window, out uint running);
        // Its path is all a copy without administrator rights may read of one running with them.
        if (!ProtectedCopy.Default.SameProgram(ProcessInfo.PathOf(running), Environment.ProcessPath!, Updates.AppInfo.Version, anyVersion: true)) return false;
        User32.AllowSetForegroundWindow(running);
        return User32.PostMessage(window, OpenSettings, 0, 0);
    }
}
