using WinScreen.Native;

namespace WinScreen.Windows;

// WinScreen's own windows: its process, and its Settings program while that runs. None is ever a target of a window
// command or an effect, as WinScreen's own aren't.
internal static class OwnProcess
{
    internal static bool Is(uint process) =>
        process != 0 && (process == (uint)Environment.ProcessId || process == Tray.SettingsHost.RunningProcess);

    internal static bool Owns(nint window) =>
        window != 0 && User32.GetWindowThreadProcessId(window, out uint process) != 0 && Is(process);
}
