using System.Globalization;
using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Windows;

namespace WinScreen.Glass;

// Windows the person chose to show live behind Glass, kept out of sight the way a view keeps its original: hidden and
// parked through WindowController (journalled, so a crash brings them back), still on the taskbar and in Alt+Tab.
// Picked there, one is shown where it was; once it leaves the front it goes out of sight again (the view's "use it,
// then hide again"). A minimized one is restored as it is hidden: a minimized window has no picture. Only a window the
// person chose is kept hidden, never an app's largest window shown in its place.
internal sealed class BackgroundWindows : IDisposable
{
    private const int KeepingTick = 100, WatchingTick = 500;
    private const long UseGrace = 400;

    private readonly WindowController _windows;
    private readonly Func<IReadOnlyCollection<nint>> _wanted;
    private readonly Func<nint, bool> _mayHide;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = WatchingTick };
    private readonly Dictionary<nint, Kept> _kept = [];
    // Shown on purpose (Put back): left alone until it stops being a background.
    private readonly HashSet<nint> _letGo = [];
    private long _altSeenAt = long.MinValue / 2;
    private bool _disposed;

    private sealed class Kept(WindowIdentity identity)
    {
        public WindowIdentity Identity { get; } = identity;
        public bool InUse, TookFocus, WasFocused;
        public long LeftAt;
        public nint Before;
    }

    // wanted: the chosen windows behind Glass now. mayHide: false while a view, tile or look of its own has it.
    internal BackgroundWindows(WindowController windows, Func<IReadOnlyCollection<nint>> wanted, Func<nint, bool> mayHide)
    {
        _windows = windows;
        _wanted = wanted;
        _mayHide = mayHide;
        _timer.Tick += (_, _) => Follow();
    }

    internal event Action<string>? Problem;

    // What a background's item says about the window chosen: enough to tell it apart from any later window with its
    // handle, after WinScreen restarts too.
    internal static string MarkOf(WindowIdentity identity) => string.Join(',',
        ((long)identity.Window).ToString("x", CultureInfo.InvariantCulture), identity.ProcessId.ToString(CultureInfo.InvariantCulture),
        identity.ThreadId.ToString(CultureInfo.InvariantCulture), identity.ProcessStartTicks.ToString(CultureInfo.InvariantCulture),
        identity.Token.ToString("x", CultureInfo.InvariantCulture));

    internal static WindowIdentity? IdentityOf(string file)
    {
        if (BackdropText.WindowMarkOf(file)?.Split(',') is not [var handle, var process, var thread, var start, var token]) return null;
        const NumberStyles hex = NumberStyles.AllowHexSpecifier;
        CultureInfo culture = CultureInfo.InvariantCulture;
        return long.TryParse(handle, hex, culture, out long window) && uint.TryParse(process, culture, out uint pid) &&
               uint.TryParse(thread, culture, out uint threadId) && long.TryParse(start, culture, out long ticks) &&
               long.TryParse(token, hex, culture, out long mark) && window != 0 && mark != 0
            ? new WindowIdentity((nint)window, pid, threadId, ticks, mark) : null;
    }

    // The window an item names, while it is still that window; null for an app's largest window, or once it is gone.
    // Any thread: the background reads it as it looks for its window.
    internal static nint? Chosen(string file) => IdentityOf(file) is { } identity && identity.Matches() ? identity.Window : null;

    // Marks the window (WindowIdentity.Capture), so the item names it alone.
    internal static string ItemFor(nint window) =>
        BackdropText.WindowText(WindowInfo.ProgramOf(window), MarkOf(WindowIdentity.Capture(window)));

    internal IReadOnlyCollection<nint> Windows => _kept.Keys;

    internal bool Keeps(nint window) => _kept.ContainsKey(window);

    internal bool InUse(nint window) => _kept.TryGetValue(window, out Kept? kept) && kept.InUse;

    // Glass came or went, or a background changed.
    internal void Check()
    {
        if (!_disposed) Follow();
    }

    // Shown where it was: a view or tile takes it now (it is hidden again after them), or, for good, the person put it
    // back.
    internal void LetGo(nint window, bool forGood)
    {
        if (forGood) _letGo.Add(window);
        if (!_kept.Remove(window)) return;
        ShowBehindFront(window);
        Diagnostics.Log.Event("background.windowLetGo", ("program", Diagnostics.LogValue.ProgramOf(window)), ("forGood", forGood));
    }

    internal void LetGoAll()
    {
        foreach (nint window in _kept.Keys.ToArray()) LetGo(window, forGood: true);
    }

    private void Follow()
    {
        IReadOnlyCollection<nint> wanted = _wanted();
        _letGo.RemoveWhere(window => !wanted.Contains(window));
        foreach ((nint window, Kept kept) in _kept.ToArray())
        {
            if (!kept.Identity.Matches()) _kept.Remove(window);
            else if (!wanted.Contains(window) || !_mayHide(window)) LetGo(window, forGood: false);
        }
        foreach (nint window in wanted)
            if (!_kept.ContainsKey(window) && !_letGo.Contains(window) && _mayHide(window)) Keep(window);
        foreach ((nint window, Kept kept) in _kept.ToArray()) FollowFront(window, kept);
        _timer.Interval = _kept.Count > 0 ? KeepingTick : WatchingTick;
        // Nothing to watch, nothing running (INV-05): Glass or a background changing checks again.
        _timer.Enabled = _kept.Count > 0 || wanted.Count > 0;
        if (_kept.Count > 0) AltKeyWatch.Start();
    }

    private void Keep(nint window)
    {
        WindowIdentity identity;
        try { identity = WindowIdentity.Capture(window); }
        catch (WindowOperationException failure)
        {
            _letGo.Add(window);
            Diagnostics.Log.Swallowed(failure);
            return;
        }
        var kept = new Kept(identity);
        _kept[window] = kept;
        if (!Hide(window))
        {
            _kept.Remove(window);
            _letGo.Add(window); // Not tried again on every tick; chosen again, it is.
            return;
        }
        kept.WasFocused = User32.GetForegroundWindow() == window;
        Diagnostics.Log.Event("background.windowKept", ("program", Diagnostics.LogValue.ProgramOf(window)));
    }

    private bool Hide(nint window)
    {
        try
        {
            _windows.HideOwned(window, this);
            if (User32.IsIconic(window)) User32.ShowWindow(window, User32.SW_SHOWNOACTIVATE); // Restored unseen.
            _windows.Park(window);
            if (User32.GetForegroundWindow() == window) PassFocusOn(window); // Keys mustn't go to a window that can't be seen.
            return true;
        }
        catch (WindowOperationException failure)
        {
            if (_windows.IsConcealedBy(window, this)) Show(window);
            Diagnostics.Log.Swallowed(failure);
            Problem?.Invoke(failure.Message);
            return false;
        }
    }

    private void Show(nint window, nint behind = 0)
    {
        try { if (_windows.IsConcealedBy(window, this)) _windows.ShowOwned(window, this, behind); }
        catch (WindowOperationException failure) { Diagnostics.Log.Swallowed(failure); }
    }

    // Kept on top while out of sight (a covered browser stops drawing), it came back above everything as that was taken
    // off: turning Glass off on the window in use brought its background's window to the front. It goes just behind the
    // window in front now, which keeps the focus.
    private void ShowBehindFront(nint window)
    {
        nint front = User32.GetForegroundWindow();
        if (front == window) front = 0;
        Show(window, front);
        if (front != 0 && User32.GetForegroundWindow() == window && User32.IsWindow(front)) User32.SetForegroundWindow(front);
    }

    private void PassFocusOn(nint window)
    {
        nint next = OriginalPick.NextForFocus(_windows, window);
        User32.SetForegroundWindow(next != 0 ? next : User32.GetShellWindow());
    }

    // Picked from its taskbar button or the switcher, it is shown for the person to use; anything else bringing it
    // forward passes the focus on (INV-20). Once used and left, it goes out of sight again.
    private void FollowFront(nint window, Kept kept)
    {
        long now = Environment.TickCount64;
        if (OriginalPick.AltDown) _altSeenAt = now;
        nint foreground = User32.GetForegroundWindow();
        User32.GetWindowThreadProcessId(window, out uint process);
        bool focused = foreground == window;
        bool arrived = focused && !kept.WasFocused;
        kept.WasFocused = focused;
        nint before = kept.Before;
        if (!focused) kept.Before = foreground;

        if (kept.InUse)
        {
            if (focused || foreground != 0 && SourcePopups.IsPopupOf(foreground, window, process))
            {
                kept.TookFocus = true;
                kept.LeftAt = 0;
                return;
            }
            if (!kept.TookFocus || foreground == 0) return;
            if (kept.LeftAt == 0) kept.LeftAt = now;
            // Minimized, it is plainly left: no wait for a menu or dialog of its own to take the focus.
            if (now - kept.LeftAt < UseGrace && !User32.IsIconic(window)) return;
            kept.InUse = false;
            kept.TookFocus = false;
            // Minimized while in use, it is restored as it is hidden.
            if (!Hide(window)) _kept.Remove(window);
            else Diagnostics.Log.Event("background.windowHiddenAgain", ("program", Diagnostics.LogValue.ProgramOf(window)));
            return;
        }
        if (!arrived) return;
        if (OriginalPick.Picked(window, before, _altSeenAt, _windows))
        {
            Show(window);
            kept.InUse = true;
            kept.TookFocus = true;
            kept.LeftAt = 0;
            User32.SetForegroundWindow(window);
            Diagnostics.Log.Event("background.windowShown", ("program", Diagnostics.LogValue.ProgramOf(window)),
                ("before", Diagnostics.LogValue.ClassOf(before)));
        }
        else
        {
            PassFocusOn(window);
            Diagnostics.Log.Event("background.handOffKept", ("program", Diagnostics.LogValue.ProgramOf(window)),
                ("before", Diagnostics.LogValue.ClassOf(before)));
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Dispose();
        foreach (nint window in _kept.Keys.ToArray()) ShowBehindFront(window);
        _kept.Clear();
    }
}
