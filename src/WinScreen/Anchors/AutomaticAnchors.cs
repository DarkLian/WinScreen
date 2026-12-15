using WinScreen.Settings;
using WinScreen.Windows;

namespace WinScreen.Anchors;

// alsoCovered: windows that are covered though lifted over the rest, see-through, so their view keeps drawing.
// partner: the other copy's process (the administrator helper, or the ordinary copy for the helper), whose views and
// Anchors float like this copy's own and so hide nothing.
internal sealed class AutomaticAnchors(AnchorSet anchors, Func<nint, bool> canAnchor, Func<bool> paused,
    Func<IEnumerable<nint>>? alsoCovered = null, Func<uint>? partner = null) : IDisposable
{
    private const int ContentCheckMilliseconds = 3000;

    private WindowEvents? _events;
    private bool _avoidContent;
    private bool _minimized;
    private long _nextContentCheck;

    internal WindowEvents? Events => _events;

    public void Configure(bool on, bool avoidContent = false, bool minimized = false)
    {
        _avoidContent = avoidContent;
        _minimized = minimized;
        if (on == _events is not null)
        {
            if (on) Pass();
            return;
        }

        if (on)
        {
            _events = new WindowEvents();
            _events.Changed += Pass;
            Pass();
        }
        else
        {
            _events!.Dispose();
            _events = null;
            anchors.PauseAutomatic(false);
            anchors.SyncAutomatic([]);
        }
    }

    // A pause only hides them: what the person removed or dragged must still hold after a game.
    internal void Pass()
    {
        bool stopped = paused();
        anchors.PauseAutomatic(stopped);
        if (stopped) return;
        uint other = partner?.Invoke() ?? 0;
        bool Others(nint window) => other != 0 && Native.User32.GetWindowThreadProcessId(window, out uint process) != 0 && process == other;
        List<StackedWindow> stack = WindowStack.Read();
        stack.RemoveAll(window => Others(window.Handle));
        IEnumerable<nint> minimized = _minimized ? WindowStack.Minimized().Where(window => !Others(window)) : [];
        anchors.SyncAutomatic(CoverTracker.FullyCovered(stack).Concat(alsoCovered?.Invoke() ?? []).Concat(minimized)
            .Distinct().Where(canAnchor).ToList());
        if (!_avoidContent || Environment.TickCount64 < _nextContentCheck || anchors.Automatic.Count == 0)
            return;
        _nextContentCheck = Environment.TickCount64 + ContentCheckMilliseconds;
        anchors.AvoidContent(Pip.ScreenContent.BusyCells);
    }

    public void Dispose()
    {
        _events?.Dispose();
        _events = null;
    }
}
