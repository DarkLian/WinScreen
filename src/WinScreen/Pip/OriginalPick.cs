using WinScreen.Native;
using WinScreen.Windows;

namespace WinScreen.Pip;

// For a window WinScreen keeps hidden (a view's original, a window behind Glass): whether the person picked it when it
// came to the front, and where the focus goes when they didn't (INV-20).
internal static class OriginalPick
{
    private const long AltSwitchGrace = 400, AltStagingGrace = 2000;

    internal static readonly HashSet<string> TaskbarClasses = new(StringComparer.Ordinal)
        { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "TaskListThumbnailWnd", "XamlExplorerHostIslandWindow" };

    internal static readonly HashSet<string> SwitcherClasses = new(StringComparer.Ordinal)
        { "MultitaskingViewFrame", "XamlExplorerHostIslandWindow", "TaskSwitcherWnd" };

    // Held now, or pressed since the last look: a quick Alt+Tab can fall between two ticks (Windows 10).
    internal static bool AltDown => (User32.GetAsyncKeyState(0x12 /* Alt */) & 0x8001) != 0;

    // A window off the taskbar is out of the switcher too, on Windows 10 and 11. Store apps keep the button Windows
    // owns, so choosing it shows them.
    internal static bool Picked(nint window, nint before, long altSeenAt, WindowController windows)
    {
        // A quick Alt+Tab switches before the switcher shows, so it is never in front: Alt held a moment ago counts.
        // Windows 10 hands the focus on through its staging window, which can take longer; without Alt it may be a
        // desktop switch, which isn't a pick.
        string beforeClass = before != 0 ? WindowInfo.ClassName(before) : "";
        long sinceAlt = Environment.TickCount64 - Math.Max(altSeenAt, AltKeyWatch.LastAltAt);
        bool switcher = SwitcherClasses.Contains(beforeClass) || sinceAlt < AltSwitchGrace ||
                        beforeClass == "ForegroundStaging" && sinceAlt < AltStagingGrace;
        Point pointer = Cursor.Position;
        nint under = User32.GetAncestor(User32.WindowFromPoint(new NativePoint { X = pointer.X, Y = pointer.Y }), User32.GA_ROOT);
        bool taskbar = under != 0 && TaskbarClasses.Contains(WindowInfo.ClassName(under));
        if (!switcher && !taskbar) return false;
        return (User32.GetWindowLongPtr(window, User32.GWL_EXSTYLE) & User32.WS_EX_TOOLWINDOW) == 0 && !windows.IsOffTaskbar(window);
    }

    // The highest window that is shown, can be used and isn't hidden by WinScreen; 0 when none (the desktop takes it).
    internal static nint NextForFocus(WindowController windows, nint hidden, nint own = 0)
    {
        const uint GW_CHILD = 5, GW_HWNDNEXT = 2;
        nint window = User32.GetWindow(User32.GetDesktopWindow(), GW_CHILD);
        for (int seen = 0; window != 0 && seen < 4096; seen++, window = User32.GetWindow(window, GW_HWNDNEXT))
        {
            const long WS_DISABLED = 0x08000000;
            if (window == hidden || window == own || !User32.IsWindowVisible(window) || User32.IsIconic(window) ||
                (User32.GetWindowLongPtr(window, User32.GWL_STYLE) & WS_DISABLED) != 0 ||
                // Nearly invisible windows, such as a browser's own helpers, never take the focus: given it, Edge put
                // itself back at its parked place on leaving full screen. A window Glass or Dark draws again does.
                (windows.IsHidden(window) || WindowInfo.IsConcealed(window)) && !windows.IsDrawnByEffect(window))
                continue;
            long style = User32.GetWindowLongPtr(window, User32.GWL_EXSTYLE);
            if ((style & (User32.WS_EX_NOACTIVATE | User32.WS_EX_TOOLWINDOW)) != 0) continue;
            if (Dwmapi.DwmGetWindowAttribute(window, Dwmapi.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            if (!User32.GetWindowRect(window, out Rect bounds) || bounds.Right - bounds.Left < 8 || bounds.Bottom - bounds.Top < 8) continue;
            return window;
        }
        return 0;
    }
}
