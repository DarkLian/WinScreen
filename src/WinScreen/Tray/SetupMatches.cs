using WinScreen.Native;
using WinScreen.Windows;

namespace WinScreen.Settings;

internal static class SetupMatches
{
    // The shown main windows a setup's program, title and class fit now.
    internal static int OpenWindows(ProgramSetup probe)
    {
        int count = 0;
        for (nint window = User32.GetWindow(User32.GetDesktopWindow(), 5); window != 0; window = User32.GetWindow(window, 2))
        {
            if (!User32.IsWindowVisible(window) || !WindowInfo.IsMainWindow(window)) continue;
            bool sameProgram = string.IsNullOrEmpty(probe.ExecutablePath)
                ? string.Equals(WindowInfo.ProgramOf(window), probe.Program, StringComparison.OrdinalIgnoreCase)
                : string.Equals(WindowInfo.ExecutablePath(window), probe.ExecutablePath, StringComparison.OrdinalIgnoreCase);
            if (sameProgram && probe.MatchesWindow(WindowInfo.Title(window), WindowInfo.ClassName(window))) count++;
        }
        return count;
    }
}
