namespace WinScreen.Pip;

// Event-driven capture, with a private high-resolution deadline timer for a pending final frame.
internal sealed class PipWorkerSignal : IDisposable
{
    private readonly AutoResetEvent _changed = new(false);
    private readonly Native.DeadlineTimer _deadline = new();
    private readonly WaitHandle[] _handles;

    internal PipWorkerSignal() => _handles = [_changed, _deadline.Handle];

    internal void Set() => _changed.Set();
    internal void Wait(int milliseconds) => Wait(TimeSpan.FromMilliseconds(milliseconds));

    internal void Wait(TimeSpan time)
    {
        _deadline.Arm(time);
        WaitHandle.WaitAny(_handles);
    }
    public void Dispose() { _changed.Dispose(); _deadline.Dispose(); }
}
