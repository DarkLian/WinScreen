using System.Runtime.InteropServices;
using Vortice.Direct3D11;

namespace WinScreen.Glass;

// Which picture or video of a window's set shows, on the effect's drawing thread: opening the next when a video ends or
// its time is up, passing over what can't be opened, trying again later when none can, and keeping the last picture on
// screen until the next has one, so plain Glass never shows in between. Showing is read from other threads.
internal sealed class BackdropPlayer(bool sequences, Func<BackdropChoice, bool, Backdrop> open, Action<BackdropChoice?, Exception> report,
    Func<Size> displays, Func<long>? clock = null, Random? random = null) : IDisposable
{
    public const int NoJump = -1, NextOne = int.MaxValue;
    public const int FirstRetry = 5_000, LongestRetry = 300_000;

    private readonly Func<long> _now = clock ?? (() => Environment.TickCount64);
    private readonly Random _random = random ?? Random.Shared;
    private Backdrop? _backdrop, _leaving, _rereading;
    private BackdropChoice? _left;
    private BackdropSet? _shown;
    private BackdropSequence? _sequence;
    private int _turn = -1;
    private bool _seen;
    private (Backdrop? Backdrop, BackdropFit Fit, Size Displays) _asked;
    private long _since;
    private int _retryWait = FirstRetry;
    private long _retryAt = long.MaxValue;
    private long _changeAt = long.MaxValue;
    private int _failed;
    private int _hz;
    private volatile BackdropChoice? _showing;
    private volatile int _showingAt = -1;

    public BackdropChoice? Showing => _showing;

    public int ShowingAt => _showing is null ? -1 : _showingAt;

    // The item showing now has other Glass levels than before: the caller draws again, then clears this.
    public bool LevelsChanged { get; set; }

    public Backdrop? Current => _backdrop;

    // What to draw: the one leaving until the next has a picture.
    public Backdrop? Drawn => _leaving ?? _backdrop;

    public BackdropChoice? DrawnItem => _leaving is not null ? _left : _showing;

    public bool HasSet => _shown is { Items.Count: > 1 };

    internal long RetryAt => _retryAt;

    // How long the drawing thread may wait before this needs a turn.
    public TimeSpan Wait(int hz, bool hidden, bool held)
    {
        _hz = hz;
        TimeSpan wait = Milliseconds(_backdrop?.Wait ?? Timeout.Infinite);
        if (_backdrop is { AsksEachRefresh: true }) wait = Sooner(wait, TimeSpan.FromSeconds(1.0 / Math.Max(1, hz)));
        // Nothing could be opened: a drive or the internet may come back, so it is tried again now and then.
        if (_backdrop is null && !hidden && !held && _retryAt != long.MaxValue)
            wait = Milliseconds((int)Math.Clamp(_retryAt - _now(), 1, int.MaxValue));
        // Hidden or held, nothing changes until it shows again.
        if (_backdrop is not null && !hidden && !held && _changeAt != long.MaxValue)
            wait = Sooner(wait, Milliseconds((int)Math.Clamp(_changeAt - _now(), 1, int.MaxValue)));
        return wait;
    }

    // The set chosen now. A new fit, volume, speed, order, switch or minutes is taken as it is: opening the file again
    // would start a video over. True when the window needs drawing again.
    public bool Choose(BackdropSet? chosen)
    {
        if (Equals(chosen, _shown)) return false;
        if (!(chosen?.SameItems(_shown) ?? _shown is null))
        {
            _backdrop?.Dispose();
            _leaving?.Dispose();
            _leaving = null;
            StartOver(chosen is { Items.Count: > 0 } && sequences ? new BackdropSequence(chosen.Items.Count, chosen.Order, _random) : null);
            _backdrop = chosen is null ? null : OpenNext(chosen);
            if (chosen is null && _showing is not null)
            {
                LevelsChanged |= _showing.Glass is not null;
                _showing = null;
                _showingAt = -1;
            }
        }
        else if (chosen is not null && _shown is not null)
        {
            // What shows plays on; a new order or switch is for the ones after it.
            if (chosen.Order != _shown.Order && _sequence is not null)
            {
                _sequence = new BackdropSequence(chosen.Items.Count, chosen.Order, _random);
                if (_turn >= 0) _sequence.After(_turn);
            }
            if (_backdrop is not null && _turn >= 0)
            {
                BackdropChoice now = chosen.Items[_turn];
                LevelsChanged |= now.Glass != _showing?.Glass;
                _showing = now;
                if (chosen.PlaysOnce != _shown.PlaysOnce) _backdrop.PlayOnce(chosen.PlaysOnce);
                // New minutes count from now, so the one showing isn't cut off.
                if (_seen && (chosen.Minutes != _shown.Minutes || chosen.Switch != _shown.Switch)) _since = _now();
                _changeAt = chosen.StayMilliseconds(now) is { } stay ? _since + stay : long.MaxValue;
            }
        }
        _shown = chosen;
        return true;
    }

    // A retry that is due, the next of a set (asked for, a video that ended, or its time up), or the same source again for
    // a new fit or larger displays. True when the window needs drawing again.
    public bool Turn(bool hidden, bool held, int jump)
    {
        bool redraw = false;
        if (_backdrop is null && _shown is not null && !hidden && !held && _now() >= _retryAt)
        {
            _failed = 0;
            _backdrop = OpenNext(_shown);
        }
        bool jumped = jump == NextOne || _shown is not null && jump >= 0 && jump < _shown.Items.Count && jump != _turn;
        if (jumped && jump != NextOne) _sequence?.Ask(jump);
        if (_backdrop is not null && _shown is { Items.Count: > 1 } && !hidden && !held && (jumped || _backdrop.Ended || _now() >= _changeAt))
        {
            if (_backdrop.HasPicture)
            {
                _leaving?.Dispose();
                (_leaving, _left) = (_backdrop, _showing);
                _leaving.Sound(0);
                _leaving.Pause(true);
            }
            else _backdrop.Dispose();
            _backdrop = OpenNext(_shown);
            redraw = true;
        }
        // A new fit, or another display, may need more or less of a picture than was kept.
        if (_backdrop is { HasPicture: true } && _leaving is null && _showing is { } wanted && Again(_backdrop, wanted) is { } again)
        {
            (_leaving, _left) = (_backdrop, wanted);
            _backdrop = _rereading = again;
        }
        return redraw;
    }

    // The one showing, kept up to date; one that fails gives way to the next. True when the window needs drawing again.
    private static int? RemovedReason(ID3D11Device device)
    {
        try { return device.DeviceRemovedReason.Code is var code and not 0 ? code : null; }
        catch (ObjectDisposedException) { return null; }
    }

    public bool Update(ID3D11Device device, ID3D11DeviceContext context, bool hidden, bool held, bool audible, Func<BackdropChoice, Backdrop, float> detail)
    {
        bool redraw = false;
        if (_backdrop is { } backdrop)
        {
            try
            {
                backdrop.Pause(hidden || held);
                backdrop.Sound(audible && !hidden && !held ? _showing?.Volume ?? 0 : 0);
                backdrop.Speed(_showing?.Speed ?? 100);
                if (_showing is { } item) backdrop.Detail = detail(item, backdrop);
                backdrop.Hz = _hz;
                if (backdrop.Update(device, context))
                {
                    redraw = true;
                    _failed = 0;
                    _retryWait = FirstRetry;
                    // Its time counts from when it shows, not from when its link was asked for.
                    if (!_seen)
                    {
                        _seen = true;
                        _since = _now();
                        if (_shown is not null && _showing is { } shown)
                            _changeAt = _shown.StayMilliseconds(shown) is { } stay ? _since + stay : long.MaxValue;
                    }
                }
                if (backdrop.HasFailed) throw new NotSupportedException();
                if (_leaving is not null && backdrop.HasPicture)
                {
                    _leaving.Dispose();
                    _leaving = null;
                    _rereading = null;
                    redraw = true;
                }
            }
            // A reset graphics card isn't the backdrop's fault: it goes up as that, and the effect starts again on a new device.
            catch (Exception failure) when (failure is SharpGen.Runtime.SharpGenException or COMException or NotSupportedException
                                                or InvalidOperationException or ArgumentException && RemovedReason(device) is int code)
            {
                Diagnostics.Log.Swallowed(failure);
                throw new SharpGen.Runtime.SharpGenException(new SharpGen.Runtime.Result(code));
            }
            catch (Exception failure) when (ReferenceEquals(backdrop, _rereading) && _leaving is not null && failure is NotSupportedException)
            {
                // What shows stays when its file can't be read again for a new fit or display.
                Diagnostics.Log.Swallowed(failure);
                backdrop.Dispose();
                (_backdrop, _leaving, _rereading) = (_leaving, null, null);
            }
            catch (Exception failure) when (failure is SharpGen.Runtime.SharpGenException or COMException or NotSupportedException
                                                or InvalidOperationException or ArgumentException)
            {
                Diagnostics.Log.Error("effect.backdropFailed", failure);
                backdrop.Dispose();
                report(_showing, failure);
                _failed++;
                // With others in the set, the next one shows instead.
                _backdrop = _shown is null ? null : OpenNext(_shown);
                redraw = true;
            }
        }
        if (_backdrop is null && _leaving is not null)
        {
            _leaving.Dispose();
            _leaving = null;
            redraw = true;
        }
        return redraw;
    }

    private void StartOver(BackdropSequence? sequence)
    {
        _sequence = sequence;
        _turn = -1;
        _seen = false;
        _asked = default;
        _retryWait = FirstRetry;
        _retryAt = long.MaxValue;
        _changeAt = long.MaxValue;
        _failed = 0;
    }

    private Backdrop? OpenNext(BackdropSet set)
    {
        _seen = false;
        _retryAt = long.MaxValue;
        while (_sequence is { } sequence && _failed < set.Items.Count)
        {
            _turn = sequence.Next();
            BackdropChoice item = set.Items[_turn];
            _showingAt = _turn;
            // Its own Glass levels are drawn from the next frame on, which a still window doesn't send.
            if (item.Glass != _showing?.Glass) LevelsChanged = true;
            _showing = item;
            _since = _now();
            _changeAt = set.StayMilliseconds(item) is { } stay ? _since + stay : long.MaxValue;
            try
            {
                return open(item, set.PlaysOnce);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException
                                                or NotSupportedException or ExternalException)
            {
                Diagnostics.Log.Error("effect.backdropFailed", failure);
                report(item, failure);
                _failed++;
            }
        }
        if (_showing?.Glass is not null) LevelsChanged = true;
        _showing = null;
        _changeAt = long.MaxValue;
        if (_sequence is not null)
        {
            _retryAt = _now() + _retryWait;
            _retryWait = Math.Min(_retryWait * 2, LongestRetry);
        }
        return null;
    }

    // What shows isn't asked about again until the fit or the displays change.
    private Backdrop? Again(Backdrop backdrop, BackdropChoice item)
    {
        var asked = (backdrop, item.Fit, displays());
        if (_asked == asked) return null;
        _asked = asked;
        try
        {
            return backdrop.Again(item);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException
                                            or NotSupportedException or ExternalException)
        {
            Diagnostics.Log.Swallowed(failure);
            return null;
        }
    }

    private static TimeSpan Milliseconds(int wait) => wait == Timeout.Infinite ? Timeout.InfiniteTimeSpan : TimeSpan.FromMilliseconds(wait);

    private static TimeSpan Sooner(TimeSpan wait, TimeSpan other) =>
        wait == Timeout.InfiniteTimeSpan ? other : other == Timeout.InfiniteTimeSpan || wait < other ? wait : other;

    public void Dispose()
    {
        _backdrop?.Dispose();
        _leaving?.Dispose();
        (_backdrop, _leaving, _rereading) = (null, null, null);
    }
}
