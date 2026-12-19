using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WinScreen.SettingsApp;

internal static partial class NativeMethods
{
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint process);

    internal static uint ServerOf(SafePipeHandle pipe) => GetNamedPipeServerProcessId(pipe, out uint process) ? process : 0;

    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial short GetKeyState(int key);

    // As the keyboard stood for the key just read, Windows key included.
    internal static bool KeyDown(int key) => (GetKeyState(key) & 0x8000) != 0;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AllowSetForegroundWindow(uint process);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [LibraryImport("user32.dll")]
    internal static partial nint GetWindow(nint window, uint command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint window);

    [LibraryImport("user32.dll", EntryPoint = "GetPropW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetProp(nint window, string name);

    // A background's chosen window has closed: the marker WinScreen put on it goes with it, even if its handle is reused.
    internal static bool WindowClosed(string file) =>
        Glass.BackdropText.WindowMarkParts(file) is var (window, process, token) &&
        (!IsWindow(window) || GetWindowThreadProcessId(window, out uint pid) == 0 || pid != process ||
         (long)GetProp(window, Glass.BackdropText.WindowMarkProperty) != token);

    [LibraryImport("user32.dll")]
    internal static partial nint GetDesktopWindow();

    private const uint GW_HWNDLAST = 1, GW_HWNDPREV = 3, GW_CHILD = 5, GA_ROOTOWNER = 3;

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOPMOST = 0x8;
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10;

    // Over every ordinary window, without staying there: Windows can refuse to activate a window a person asked for from
    // the notification area or an installer, which then opens behind what they were using.
    internal static void RaiseOnce(nint window)
    {
        if (PutOnTop(window)) TakeOffTop(window);
    }

    // False when it was always on top already.
    internal static bool PutOnTop(nint window) => (GetWindowLongPtr(window, GWL_EXSTYLE) & WS_EX_TOPMOST) == 0 &&
        SetWindowPos(window, -1, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);

    internal static void TakeOffTop(nint window) => SetWindowPos(window, -2, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint flags);

    // Itself, or the window at the end of the chain of owners: a dialog's dialog counts as the first window's.
    internal static nint RootOwner(nint window) => GetAncestor(window, GA_ROOTOWNER);

    // This process's shown top-level windows, lowest first.
    internal static long[] OwnWindowsLowestFirst()
    {
        var windows = new List<long>();
        uint self = (uint)Environment.ProcessId;
        nint window = GetWindow(GetWindow(GetDesktopWindow(), GW_CHILD), GW_HWNDLAST);
        for (int seen = 0; window != 0 && seen < 8192; seen++, window = GetWindow(window, GW_HWNDPREV))
            if (GetWindowThreadProcessId(window, out uint process) != 0 && process == self && IsWindowVisible(window))
                windows.Add(window);
        return [.. windows];
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct MonitorInfo
    {
        public int Size;
        public int Left, Top, Right, Bottom;
        public int WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
        public fixed char Device[32];
    }

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetMonitorInfo(nint monitor, MonitorInfo* info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumDisplayMonitors(nint dc, nint clip, delegate* unmanaged<nint, nint, nint, nint, int> each, nint data);

    [ThreadStatic] private static List<nint>? t_monitors;

    [UnmanagedCallersOnly]
    private static int OneMonitor(nint monitor, nint dc, nint bounds, nint data)
    {
        t_monitors?.Add(monitor);
        return 1;
    }

    // The displays as WinForms' Screen.AllScreens lists them (the old Settings numbered them so): device name and size.
    internal static unsafe (string Device, int Width, int Height)[] Displays()
    {
        t_monitors = [];
        try
        {
            EnumDisplayMonitors(0, 0, &OneMonitor, 0);
            var displays = new List<(string, int, int)>();
            foreach (nint monitor in t_monitors)
            {
                MonitorInfo info = new() { Size = sizeof(MonitorInfo) };
                if (GetMonitorInfo(monitor, &info))
                    displays.Add((new string(info.Device), info.Right - info.Left, info.Bottom - info.Top));
            }
            return [.. displays];
        }
        finally { t_monitors = null; }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out CursorPoint point);

    private struct CursorPoint
    {
        public int X, Y;
    }

    internal static global::Windows.Graphics.PointInt32 CursorPosition() =>
        GetCursorPos(out CursorPoint point) ? new global::Windows.Graphics.PointInt32(point.X, point.Y) : default;

    // Windows' Personalization > Colors > Transparency effects, read as WinScreen's menus read it (Translucency).
    internal static bool TransparencyOn()
    {
        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is int value && value != 0;
        }
        catch (Exception failure) when (failure is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Diagnostics.Log.Swallowed(failure);
            return false;
        }
    }
}
