using static WinScreen.Localization.UiText;
using System.Diagnostics;
using System.Runtime.InteropServices;
using WinScreen.Native;

namespace WinScreen.Windows;

// The person's own choices, so unlike WindowController's effects they aren't journalled and Restore all leaves them
// alone. A short memory, gone at exit, backs Restore prior geometry.
public sealed class WindowPlacer(WindowController windows)
{
    private const int HistoryDepth = 5;
    private const int SettleMilliseconds = 250;
    private const int SettleStep = 15;
    private const int Tolerance = 1;
    private const uint Flags = User32.SWP_NOZORDER | User32.SWP_NOACTIVATE;

    private readonly Dictionary<nint, (WindowIdentity Identity, List<WindowPlacement> Earlier)> _history = [];

    public void Align(nint window, WindowPlace place)
    {
        Check(window);
        Remember(window);
        Screen screen = Screen.FromHandle(window);
        Rectangle frame = FrameOf(window, screen);
        Place(window, new Rectangle(PlacementGeometry.Align(frame.Size, screen.WorkingArea, place), frame.Size), screen, unmaximize: true);
    }

    public void SetFrame(nint window, Rectangle frame)
    {
        Check(window);
        Remember(window);
        Place(window, frame, Screen.FromRectangle(frame), unmaximize: true);
    }

    public void MoveToNextDisplay(nint window)
    {
        Check(window);
        Screen[] screens = Screen.AllScreens;
        Screen from = Screen.FromHandle(window);
        int next = PlacementGeometry.NextDisplay(Array.FindIndex(screens, screen => screen.DeviceName == from.DeviceName), screens.Length);
        if (next < 0)
            throw new WindowOperationException(T("errors.placement.singleDisplay"));

        MoveToDisplay(window, screens[next].DeviceName);
    }

    public void MoveToDisplay(nint window, string device)
    {
        Check(window);
        WindowIdentity identity = WindowIdentity.Capture(window);
        Screen from = Screen.FromHandle(window);
        Screen to = Screen.AllScreens.FirstOrDefault(screen => screen.DeviceName == device)
            ?? throw new WindowOperationException(T("errors.pip.displayUnavailable"));
        Rectangle original = FrameOf(window, from);
        Rectangle target = PlacementGeometry.FrameOnDisplay(original, from.WorkingArea, to.WorkingArea, original.Size);
        Remember(window);
        identity.Require();
        if (User32.IsIconic(window))
        {
            PlaceHidden(window, target, to);
            return;
        }
        if (User32.IsZoomed(window))
        {
            // A maximized window stays where it is when given a new place to come back to. It comes back to its usual
            // size on the display chosen, then is maximized there again. The place is given again for that: some
            // apps, Windows Forms ones among them, put a window they restore back where their own code last put it.
            PlaceHidden(window, target, to, User32.SW_SHOWNOACTIVATE);
            Settle(window);
            identity.Require();
            PlaceHidden(window, target, to, User32.SW_MAXIMIZE);
            Settle(window);
            if (!User32.IsZoomed(window) || Screen.FromHandle(window).DeviceName != device)
                throw new WindowOperationException(string.Format(T("errors.placement.refused"), WindowInfo.Title(window)));
            return;
        }
        Move(window, target, User32.SWP_NOSIZE);
        Settle(window);
        identity.Require();
        Screen current = Screen.AllScreens.FirstOrDefault(screen => screen.DeviceName == device)
            ?? throw new WindowOperationException(T("errors.pip.displayUnavailable"));
        if (!WindowInfo.TryGetFrameBounds(window, out Rectangle moved, out _))
            throw new WindowOperationException(T("errors.window.targetUnavailable"));
        Place(window, PlacementGeometry.FrameOnDisplay(original, from.WorkingArea, current.WorkingArea, moved.Size), current);
    }

    public bool HasPrior(nint window)
    {
        lock (_history)
            return _history.TryGetValue(window, out var history) && history.Identity.IsSameWindow() && history.Earlier.Count > 0;
    }

    public bool RestorePrior(nint window)
    {
        Check(window);
        (WindowIdentity Identity, List<WindowPlacement> Earlier) history;
        WindowPlacement placement;
        // Remember runs on the gesture mover's thread too.
        lock (_history)
        {
            if (!_history.TryGetValue(window, out history) || !history.Identity.IsSameWindow() || history.Earlier.Count == 0)
                return false;
            placement = history.Earlier[^1];
        }
        WindowPlacement taken = placement;
        placement.Length = Marshal.SizeOf<WindowPlacement>();
        if (placement.ShowCommand == 1)
            placement.ShowCommand = User32.SW_SHOWNOACTIVATE;
        if (!User32.SetWindowPlacement(window, ref placement))
            throw new WindowOperationException(string.Format(T("errors.placement.refused"), WindowInfo.Title(window)));
        Settle(window);
        var actual = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
        if (!User32.GetWindowPlacement(window, ref actual) ||
            Math.Abs(actual.NormalPosition.Left - placement.NormalPosition.Left) > Tolerance ||
            Math.Abs(actual.NormalPosition.Top - placement.NormalPosition.Top) > Tolerance ||
            Math.Abs(actual.NormalPosition.Right - placement.NormalPosition.Right) > Tolerance ||
            Math.Abs(actual.NormalPosition.Bottom - placement.NormalPosition.Bottom) > Tolerance)
            throw new WindowOperationException(string.Format(T("errors.placement.refused"), WindowInfo.Title(window)));
        lock (_history)
        {
            int at = history.Earlier.LastIndexOf(taken);
            if (at >= 0) history.Earlier.RemoveAt(at);
        }
        return true;
    }

    internal void Remember(nint window)
    {
        var placement = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
        if (!User32.GetWindowPlacement(window, ref placement))
            return;
        lock (_history)
        {
            foreach (nint gone in _history.Where(pair => !pair.Value.Identity.IsSameWindow()).Select(pair => pair.Key).ToArray())
                _history.Remove(gone);
            if (!_history.TryGetValue(window, out var history))
                _history[window] = history = (WindowIdentity.Observe(window), []);
            history.Earlier.Add(placement);
            if (history.Earlier.Count > HistoryDepth)
                history.Earlier.RemoveAt(0);
        }
    }

    private void Check(nint window)
    {
        if (windows.Refusal(window) is { } refusal)
            throw new WindowOperationException(refusal);
        // A window under Dark mode or Glass is drawn again on top, by an overlay that follows it, so it can be placed.
        if (windows.OutOfSight(window))
            throw new WindowOperationException(T("errors.window.showFirst"));
    }

    private static bool IsPlainlyOnScreen(nint window) => !User32.IsIconic(window) && !User32.IsZoomed(window);

    private static Rectangle FrameOf(nint window, Screen screen)
    {
        if (IsPlainlyOnScreen(window))
        {
            if (WindowInfo.TryGetFrameBounds(window, out Rectangle frame, out _))
                return frame;
            throw new WindowOperationException(string.Format(T("errors.window.operationFailed"), T("actions.readPosition"), WindowInfo.Title(window), ""));
        }

        var placement = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
        User32.GetWindowPlacement(window, ref placement);
        Rect normal = placement.NormalPosition;
        Rectangle area = screen.WorkingArea, all = screen.Bounds;
        return Rectangle.FromLTRB(normal.Left + area.Left - all.Left, normal.Top + area.Top - all.Top,
            normal.Right + area.Left - all.Left, normal.Bottom + area.Top - all.Top);
    }

    private void Place(nint window, Rectangle target, Screen screen, bool unmaximize = false)
    {
        if (unmaximize && User32.IsZoomed(window) && !User32.IsIconic(window))
        {
            PlaceHidden(window, target, screen, User32.SW_SHOWNOACTIVATE);
            Settle(window);
        }
        if (!IsPlainlyOnScreen(window))
        {
            PlaceHidden(window, target, screen);
            return;
        }

        Move(window, target, 0);
        Settle(window);
        if (WindowInfo.TryGetFrameBounds(window, out Rectangle frame, out _) && frame.Size != target.Size)
            Move(window, target, 0); // Scaling changed on the way, so the invisible margins did too.
        if (!WindowInfo.TryGetFrameBounds(window, out frame, out _) ||
            Math.Abs(frame.Left - target.Left) > Tolerance || Math.Abs(frame.Top - target.Top) > Tolerance ||
            Math.Abs(frame.Width - target.Width) > Tolerance || Math.Abs(frame.Height - target.Height) > Tolerance)
            throw new WindowOperationException(string.Format(T("errors.placement.refused"), WindowInfo.Title(window)));
    }

    private static void Move(nint window, Rectangle target, uint extra)
    {
        if (!WindowInfo.TryGetFrameBounds(window, out Rectangle frame, out Rectangle outer))
            return;
        Rectangle wanted = PlacementGeometry.OuterFor(target, frame, outer);
        if (!User32.SetWindowPos(window, 0, wanted.X, wanted.Y, wanted.Width, wanted.Height, Flags | extra))
            throw new WindowOperationException(string.Format(T("errors.placement.refused"), WindowInfo.Title(window)));
    }

    private static void PlaceHidden(nint window, Rectangle target, Screen screen, int? show = null)
    {
        var placement = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
        if (!User32.GetWindowPlacement(window, ref placement))
            throw new WindowOperationException(string.Format(T("errors.placement.refused"), WindowInfo.Title(window)));
        if (show is { } command) placement.ShowCommand = command;
        Rectangle area = screen.WorkingArea, all = screen.Bounds;
        int x = area.Left - all.Left, y = area.Top - all.Top;
        placement.NormalPosition = new Rect(target.Left - x, target.Top - y, target.Right - x, target.Bottom - y);
        if (!User32.SetWindowPlacement(window, ref placement))
            throw new WindowOperationException(string.Format(T("errors.placement.refused"), WindowInfo.Title(window)));
    }

    private static void Settle(nint window)
    {
        Rectangle last = default;
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < SettleMilliseconds)
        {
            WindowInfo.TryGetFrameBounds(window, out Rectangle frame, out _);
            if (frame == last)
                return;
            last = frame;
            Thread.Sleep(SettleStep);
        }
    }
}
