using System.Runtime.InteropServices;
using WinScreen.Native;
using static WinScreen.Localization.UiText;

namespace WinScreen.Windows;

public sealed partial class WindowController
{
    internal const long BorderlessMask = User32.WS_CAPTION | User32.WS_THICKFRAME;
    internal const long SwitcherMask = User32.WS_EX_TOOLWINDOW | User32.WS_EX_APPWINDOW;

    private sealed record GestureState(nint Window, bool OutOfSight, bool Filled);
    private volatile GestureState[] _gestureState = [];

    private void PublishGestureState() => _gestureState = _changed.Select(pair => new GestureState(pair.Key,
        pair.Value.Hidden && !pair.Value.HiddenButUsable || pair.Value.PlacementBeforePeek is not null,
        pair.Value.PlacementBeforeBorderless is not null && pair.Value.BorderlessFilled)).ToArray();

    // The mouse hook must never wait for the controller's UI-thread lock. A window Glass or Dark mode draws again is
    // still on screen and in use.
    internal bool GestureBlocked(nint window) => _gestureState.Any(state => state.Window == window && state.OutOfSight);

    // Lock-free, from the last saved state, so the mouse hook and the full-screen checks can ask.
    internal bool FilledByWinScreen(nint window) => _gestureState.Any(state => state.Window == window && state.Filled);

    internal bool IsBorderlessFilled(nint window)
    {
        lock (_gate) return _changed.TryGetValue(window, out var state) && state.Identity.Matches() &&
            state.PlacementBeforeBorderless is not null && state.BorderlessFilled && StillFilled(window, state);
    }

    public bool IsBorderless(nint window)
    {
        lock (_gate) return _changed.TryGetValue(window, out var state) && state.Identity.Matches() &&
                            state.PlacementBeforeBorderless is not null && StillFilled(window, state);
    }

    // Once the app maximizes it with its own button, or it stops covering a display, Fill display is over: its frame
    // comes back and the app is left as it chose, with its pre-fill size as its restore size. Minimized still counts,
    // and so does the app's own full screen.
    private bool StillFilled(nint window, ChangedWindow state)
    {
        if (!state.BorderlessFilled || state.PlacementBeforeBorderless is not { } before) return true;
        if (!User32.IsWindow(window) || User32.IsIconic(window)) return true;
        bool zoomed = User32.IsZoomed(window);
        if (!zoomed && WindowInfo.FillsMonitor(window)) return true;
        if (!AnswersQuickly(window)) return true; // Hung: left as it is, and asked again on a later tick.
        Diagnostics.Log.Event("fill.ended", ("maximized", zoomed), ("program", Diagnostics.LogValue.ProgramOf(window)));
        try
        {
            state.Identity.Require();
            WriteStyle(window, state, ((long)User32.GetWindowLongPtr(window, User32.GWL_STYLE) & ~BorderlessMask) | state.BorderlessBits);
            User32.SetWindowPos(window, 0, 0, 0, 0, 0, User32.SWP_FRAMECHANGED | User32.SWP_NOMOVE |
                User32.SWP_NOSIZE | User32.SWP_NOACTIVATE | User32.SWP_NOZORDER);
            if (zoomed)
            {
                WindowPlacement now = ReadPlacement(window);
                now.NormalPosition = before.NormalPosition;
                WritePlacement(window, now);
            }
        }
        catch (WindowOperationException failure) { Diagnostics.Log.Swallowed(failure); }
        state.BorderlessBits = 0;
        state.PlacementBeforeBorderless = null;
        state.BorderlessOrigin = null;
        state.BorderlessFilled = false;
        TrySaveJournal();
        return false;
    }

    public bool IsOutOfSwitcher(nint window)
    {
        lock (_gate) return _changed.TryGetValue(window, out var state) && state.Identity.Matches() && state.SwitcherBits is not null;
    }

    // Taken back always; otherwise only a title bar Windows draws can be made dark.
    public bool CanToggleDarkTitleBar(nint window) =>
        StateSays(window, state => state.OriginalDarkTitleBar is not null) || HasNativeTitleBar(window);

    // Taken back always. Otherwise refused where the toggle would refuse; a minimized window is brought back first.
    public bool CanMakeBorderless(nint window, bool fill) => IsBorderless(window) || !StateSays(window, BorderlessBlocked) &&
        (fill || (User32.IsIconic(window) || !User32.IsZoomed(window)) && ((long)User32.GetWindowLongPtr(window, User32.GWL_STYLE) & BorderlessMask) != 0);

    private static bool BorderlessBlocked(ChangedWindow state) => state.Hidden && !state.HiddenButUsable ||
        state.PlacementBeforePeek is not null || state.Cropped || state.PlacementBeforeRollUp is not null;

    public bool IsDarkTitleBar(nint window) =>
        Dwmapi.DwmGetWindowAttribute(window, Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, out int value, sizeof(int)) == 0 && value != 0;

    public bool ToggleDarkTitleBar(nint window)
    {
        lock (_gate)
        {
            ChangedWindow state = Track(window);
            if (state.OriginalDarkTitleBar is not null)
            {
                Prepare(window, state);
                RestoreTitleBar(window, state);
                SaveJournal();
                return false;
            }
            if (!HasNativeTitleBar(window))
                throw new WindowOperationException(T("errors.window.nonstandardTitleBar"));
            if (Dwmapi.DwmGetWindowAttribute(window, Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, out int original, sizeof(int)) != 0)
                throw Failure(T("actions.readTitleBar"), window);
            state.OriginalDarkTitleBar = original == 0 ? 0 : 1;
            Prepare(window, state);
            try { WriteTitleBar(window, state, original == 0 ? 1 : 0); }
            catch (WindowOperationException)
            {
                // Left recorded, the next toggle would only put back what never changed and say it was turned off.
                try { RestoreTitleBar(window, state); }
                catch (WindowOperationException stuck) { Diagnostics.Log.Swallowed(stuck); }
                SaveJournal();
                throw;
            }
            SaveJournal();
            return original == 0;
        }
    }

    private static void WriteTitleBar(nint window, ChangedWindow state, int value)
    {
        state.Identity.Require();
        if (Dwmapi.DwmSetWindowAttribute(window, Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, in value, sizeof(int)) != 0 ||
            Dwmapi.DwmGetWindowAttribute(window, Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, out int read, sizeof(int)) != 0 || read != value)
            throw Failure(T("actions.changeTitleBar"), window);
    }

    private static void RestoreTitleBar(nint window, ChangedWindow state)
    {
        if (state.OriginalDarkTitleBar is not { } value) return;
        EnsureResponsive(window);
        WriteTitleBar(window, state, value);
        state.OriginalDarkTitleBar = null;
    }

    internal static bool NativeCaptionGeometry(int clientTopOffset, int captionHeight) => clientTopOffset >= captionHeight;

    internal static bool HasNativeTitleBar(nint window)
    {
        if ((User32.GetWindowLongPtr(window, User32.GWL_STYLE) & User32.WS_CAPTION) != User32.WS_CAPTION ||
            !User32.GetWindowRect(window, out Rect rect)) return false;
        // Minimized, a window has only a stub of a frame to measure, so its style is all there is to go by.
        if (User32.IsIconic(window)) return true;
        var point = new NativePoint();
        return User32.ClientToScreen(window, ref point) && NativeCaptionGeometry(point.Y - rect.Top,
            User32.GetSystemMetricsForDpi(CaptionMetric, User32.GetDpiForWindow(window)));
    }

    public bool ToggleBorderless(nint window, bool fill = false, Rectangle? display = null)
    {
        lock (_gate)
        {
            ChangedWindow state = Track(window);
            // Undo is allowed even when a filled window triggers full-screen detection. A fill the app has since left
            // is already over, so the press fills it again.
            if (state.PlacementBeforeBorderless is not null && StillFilled(window, state))
            {
                Prepare(window, state);
                RemoveBorderless(window, state);
                SaveJournal();
                return false;
            }
            if (FullScreen.Current() == FullScreenState.Exclusive)
                throw new WindowOperationException(T("errors.borderless.exclusive"));
            if (BorderlessBlocked(state))
                throw new WindowOperationException(T("errors.window.showNormally"));
            EnsureResponsive(window);
            // A minimized window comes back first, as its own Restore would bring it back (maximized, if it was).
            if (User32.IsIconic(window))
            {
                state.Identity.Require();
                User32.ShowWindow(window, User32.SW_RESTORE);
            }
            if (User32.IsIconic(window) || (!fill && User32.IsZoomed(window)))
                throw new WindowOperationException(T("errors.window.showNormally"));
            // A window that draws its own title bar, as browsers and editors do, still has Windows' frame bits; taking
            // them away leaves its own drawing as it is. With neither there is nothing to take away, though it can
            // still be made to fill a display.
            bool nativeTitleBar = HasNativeTitleBar(window);
            if (!fill && ((long)User32.GetWindowLongPtr(window, User32.GWL_STYLE) & BorderlessMask) == 0)
                throw new WindowOperationException(T("errors.borderless.noFrame"));

            state.BorderlessBits = (long)User32.GetWindowLongPtr(window, User32.GWL_STYLE) & BorderlessMask;
            state.PlacementBeforeBorderless = ReadPlacement(window);
            state.BorderlessFilled = fill;
            bool prepared = false;
            try
            {
                Prepare(window, state);
                prepared = true;
                if (User32.IsZoomed(window))
                {
                    WindowPlacement normal = state.PlacementBeforeBorderless.Value;
                    normal.ShowCommand = User32.SW_SHOWNOACTIVATE;
                    normal.Flags = 0;
                    WritePlacement(window, normal);
                }
                if (!User32.GetClientRect(window, out Rect client)) throw Failure(T("actions.readPosition"), window);
                var origin = new NativePoint();
                if (!User32.ClientToScreen(window, ref origin)) throw Failure(T("actions.readPosition"), window);
                Rectangle bounds = display ?? Screen.FromHandle(window).Bounds;
                long style = (long)User32.GetWindowLongPtr(window, User32.GWL_STYLE) & ~BorderlessMask;
                var adjusted = new Rect(0, 0, client.Right, client.Bottom);
                if (!fill && !User32.AdjustWindowRectExForDpi(ref adjusted, (uint)style, User32.GetMenu(window) != 0,
                        (uint)ReadExStyle(window), User32.GetDpiForWindow(window)))
                    throw Failure(T("actions.readPosition"), window);
                // Windows' own title bar: the window keeps what is inside its frame where it is. A title bar it draws
                // itself: the window keeps the size and place it shows now.
                Rectangle target = fill ? bounds : nativeTitleBar ? new Rectangle(origin.X + adjusted.Left, origin.Y + adjusted.Top,
                    adjusted.Right - adjusted.Left, adjusted.Bottom - adjusted.Top)
                    : WindowInfo.TryGetFrameBounds(window, out Rectangle visible, out _) ? visible : throw Failure(T("actions.readPosition"), window);
                state.BorderlessOrigin = target.Location;
                SaveJournal(); // Includes the restoration origin before removing the frame.
                WriteStyle(window, state, style);
                state.Identity.Require();
                if (!User32.SetWindowPos(window, 0, target.X, target.Y, target.Width, target.Height,
                        User32.SWP_FRAMECHANGED | User32.SWP_NOACTIVATE | User32.SWP_NOZORDER) ||
                    ((long)User32.GetWindowLongPtr(window, User32.GWL_STYLE) & BorderlessMask) != 0)
                    throw new WindowOperationException(T("errors.borderless.frameRestored"));
                state.RepaintsLeft = 2;
                SaveJournal();
                return true;
            }
            catch (WindowOperationException)
            {
                if (prepared)
                {
                    try { RemoveBorderless(window, state); }
                    catch (WindowOperationException caught) { Diagnostics.Log.Swallowed(caught); }
                }
                else
                {
                    state.BorderlessBits = 0;
                    state.PlacementBeforeBorderless = null;
                    state.BorderlessFilled = false;
                    state.BorderlessOrigin = null;
                }
                TrySaveJournal();
                throw;
            }
        }
    }

    internal static Rect OffsetBorderlessPlacement(Rect saved, Point initial, Point current) =>
        new(saved.Left + current.X - initial.X, saved.Top + current.Y - initial.Y,
            saved.Right + current.X - initial.X, saved.Bottom + current.Y - initial.Y);

    private void RemoveBorderless(nint window, ChangedWindow state)
    {
        if (state.PlacementBeforeBorderless is not { } placement) return;
        EnsureResponsive(window);
        state.Identity.Require();
        if (!state.BorderlessFilled && state.BorderlessOrigin is { } origin && User32.GetWindowRect(window, out Rect current))
            placement.NormalPosition = OffsetBorderlessPlacement(placement.NormalPosition, origin, new Point(current.Left, current.Top));
        state.PlacementBeforeBorderless = placement;
        state.BorderlessOrigin = null;
        SaveJournal(); // Retrying a partly completed undo must not apply the movement twice.
        WriteStyle(window, state, ((long)User32.GetWindowLongPtr(window, User32.GWL_STYLE) & ~BorderlessMask) | state.BorderlessBits);
        state.Identity.Require();
        if (!User32.SetWindowPos(window, 0, 0, 0, 0, 0, User32.SWP_FRAMECHANGED | User32.SWP_NOMOVE |
                User32.SWP_NOSIZE | User32.SWP_NOACTIVATE | User32.SWP_NOZORDER)) throw Failure(T("actions.restorePosition"), window);
        WritePlacement(window, placement);
        state.BorderlessBits = 0;
        state.PlacementBeforeBorderless = null;
        state.BorderlessOrigin = null;
        state.BorderlessFilled = false;
    }

    private static void WriteStyle(nint window, ChangedWindow state, long style)
    {
        state.Identity.Require();
        Marshal.SetLastPInvokeError(0);
        // Only a zero answer can be a failure; the error left by a call that worked means nothing.
        if (User32.SetWindowLongPtr(window, User32.GWL_STYLE, (nint)style) == 0 && Marshal.GetLastPInvokeError() != 0)
            throw Failure(T("actions.changeFrame"), window);
    }

    // Windows keeps Store apps' taskbar button and Alt+Tab entry itself, so they can't leave the switcher, but they can
    // still be hidden.
    internal static bool TaskbarButtonOwnedByWindows(nint window) =>
        Compatibility.AppProfiles.WindowsOwnsTaskbarButton(WindowInfo.ClassName(window));

    public void SetOutOfSwitcher(nint window, bool on)
    {
        lock (_gate)
        {
            if (!on)
            {
                if (!_changed.TryGetValue(window, out var existing) || existing.SwitcherBits is null) return;
                RestoreSwitcher(window, existing);
                SaveJournal();
                return;
            }
            ChangedWindow state = Track(window);
            if (state.SwitcherBits is not null) return;
            if (!state.Hidden || state.PlacementBeforePeek is not null && !state.Parked) // A parked window keeps its placement there too.
                throw new WindowOperationException(T("errors.switcher.hideOriginalFirst"));
            if (TaskbarButtonOwnedByWindows(window))
                throw new WindowOperationException(T("errors.switcher.windowsManaged"));
            state.SwitcherBits = ReadExStyle(window) & SwitcherMask;
            Prepare(window, state);
            state.Identity.Require();
            WriteExStyle(window, (ReadExStyle(window) & ~SwitcherMask) | User32.WS_EX_TOOLWINDOW);
            RefreshSwitcherFrame(window, state);
            if ((ReadExStyle(window) & SwitcherMask) != User32.WS_EX_TOOLWINDOW)
                throw Failure(T("actions.hideSwitcherEntry"), window);
            SaveJournal();
        }
    }

    // Through the shell's task list, changing nothing about the window, so it keeps its own caption buttons. Windows 10
    // and 11 also leave it out of Alt+Tab (SwitcherListTests reads Windows 10's switcher).
    public void RemoveTaskbarButton(nint window)
    {
        lock (_gate)
        {
            ChangedWindow state = Track(window);
            if (state.TaskbarButtonRemoved || state.SwitcherBits is not null) return;
            if (!state.Hidden || state.PlacementBeforePeek is not null && !state.Parked) // A parked window keeps its placement there too.
                throw new WindowOperationException(T("errors.switcher.hideOriginalFirst"));
            if (TaskbarButtonOwnedByWindows(window))
                throw new WindowOperationException(T("errors.switcher.windowsManaged"));
            state.TaskbarButtonRemoved = true;
            Prepare(window, state); // Recorded first, so recovery puts the button back.
            if (!TaskbarList.Remove(window))
            {
                state.TaskbarButtonRemoved = false;
                SaveJournal();
                throw Failure(T("actions.hideSwitcherEntry"), window);
            }
        }
    }

    public void TakeOffTaskbar(nint window)
    {
        lock (_gate)
        {
            if (TaskbarButtonOwnedByWindows(window)) // Checked first, so nothing is kept about a window left as it was.
                throw new WindowOperationException(T("errors.switcher.windowsManaged"));
            ChangedWindow state = Track(window);
            if (state.TaskbarButtonRemoved || state.SwitcherBits is not null) return;
            state.TaskbarButtonRemoved = true;
            Prepare(window, state);
            SaveJournal(); // Written before the button goes, so a crash right after still brings it back.
            if (!TaskbarList.Remove(window))
            {
                state.TaskbarButtonRemoved = false;
                SaveJournal();
                throw Failure(T("actions.hideSwitcherEntry"), window);
            }
        }
    }

    // Unless a view keeps the window hidden: the view does it then.
    public void PutBackOnTaskbar(nint window)
    {
        lock (_gate)
        {
            if (!_changed.TryGetValue(window, out ChangedWindow? state) || !state.TaskbarButtonRemoved || state.Hidden ||
                !state.Identity.Matches()) return;
            RestoreTaskbarButton(window, state);
            SaveJournal();
        }
    }

    // A view's hidden original the person minimized: it stays hidden, its button and Alt+Tab entry come back.
    public void PutBackOnTaskbarWhileHidden(nint window)
    {
        lock (_gate)
        {
            if (!_changed.TryGetValue(window, out ChangedWindow? state) || !state.Identity.Matches()) return;
            if (!state.TaskbarButtonRemoved && state.SwitcherBits is null) return;
            RestoreSwitcher(window, state);
            RestoreTaskbarButton(window, state);
            SaveJournal();
        }
    }

    public bool IsOffTaskbar(nint window)
    {
        lock (_gate) return _changed.TryGetValue(window, out var state) && state.Identity.Matches() && state.TaskbarButtonRemoved;
    }

    private static void RestoreTaskbarButton(nint window, ChangedWindow state)
    {
        if (!state.TaskbarButtonRemoved) return;
        state.Identity.Require();
        // Hidden by its own app (gone to the tray), it has no button to come back: one added now would stay, empty.
        if (User32.IsWindowVisible(window) && !TaskbarList.Add(window)) throw Failure(T("actions.restorePosition"), window);
        state.TaskbarButtonRemoved = false;
    }

    private void RestoreSwitcher(nint window, ChangedWindow state)
    {
        if (state.SwitcherBits is not { } original) return;
        EnsureResponsive(window);
        state.Identity.Require();
        WriteExStyle(window, (ReadExStyle(window) & ~SwitcherMask) | original);
        RefreshSwitcherFrame(window, state);
        if ((ReadExStyle(window) & SwitcherMask) != original) throw Failure(T("actions.restorePosition"), window);
        state.SwitcherBits = null;
    }

    private static void RefreshSwitcherFrame(nint window, ChangedWindow state)
    {
        state.Identity.Require();
        if (!User32.SetWindowPos(window, 0, 0, 0, 0, 0, User32.SWP_FRAMECHANGED | User32.SWP_NOMOVE |
                User32.SWP_NOSIZE | User32.SWP_NOACTIVATE | User32.SWP_NOZORDER)) throw Failure(T("actions.restorePosition"), window);
    }
}
