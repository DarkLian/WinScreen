using WinScreen.Windows;

namespace WinScreen.Glass;

internal sealed class ContentEffects : IDisposable
{
    private readonly WindowController windows;
    private readonly Dictionary<nint, ContentOverlay> _overlays = [];

    internal WindowController Windows => windows;

    public ContentEffects(WindowController windows)
    {
        this.windows = windows;
        windows.OpacityChanged += (window, alpha) =>
        {
            if (_overlays.TryGetValue(window, out ContentOverlay? overlay) && !overlay.IsDisposed) overlay.SetOpacity(alpha);
        };
    }
    private Func<string, ContentLevels> _levelsOf = _ => new(0.15f, 1);
    // What a window has of its own beside its overlay. Levels and background come from its Effect settings panel, for that
    // window only, until it closes or its app's are saved (a background of nothing shows none); Plain is Glass that makes
    // only the page colour see-through, drawn here so the kept areas stay as they are. Dark without a graphics card has no
    // overlay here but can have levels of its own.
    private sealed class Own
    {
        public ContentLevels? Levels;
        public BackdropSet? Background;
        public bool Plain;
        public string? Program;
    }

    private readonly Dictionary<nint, Own> _own = [];

    private Own OwnOf(nint window) => _own.TryGetValue(window, out Own? own) ? own : _own[window] = new Own();

    // One of WinScreen's own windows (a view): it hides itself under its overlay, and its app's levels and background
    // are the app it shows.
    internal sealed record OwnWindow(string Program, Action<bool> Conceal, byte Opacity, bool CanHaveGlass);

    private Func<nint, OwnWindow?> _ownWindow = _ => null;

    internal void UseOwnWindows(Func<nint, OwnWindow?> find) => _ownWindow = find;

    private void Conceal(nint window, ContentOverlay overlay)
    {
        if (_ownWindow(window) is { } own) own.Conceal(true);
        else windows.HideOwned(window, overlay, solid: true);
    }

    private bool IsConcealed(nint window, ContentOverlay overlay) => _ownWindow(window) is not null || windows.IsConcealedBy(window, overlay);

    private void Reveal(nint window, ContentOverlay overlay)
    {
        if (_ownWindow(window) is { } own) own.Conceal(false);
        else windows.ShowOwned(window, overlay);
    }
    private Func<string, BackdropSet?> _backgroundOf = _ => null;
    private Func<string, IReadOnlyList<Settings.KeptArea>> _keptOf = _ => [];
    private readonly HashSet<string> _reported = new(StringComparer.OrdinalIgnoreCase);
    // Sound comes from one window at a time, the one with sound that was in front last: two windows playing the same
    // video would otherwise be heard twice, out of step. With SoundOnlyInFront, only while that window is the one in front.
    private nint _audible;
    private bool _front = true;
    private bool _soundOnlyInFront = true;
    private bool _held;
    private bool _leaveAlreadyDark = true;

    public bool SoundOnlyInFront
    {
        get => _soundOnlyInFront;
        set
        {
            if (_soundOnlyInFront == value) return;
            _soundOnlyInFront = value;
            Hear();
        }
    }

    // Every background stops where it is, and is quiet, until let go.
    public void Hold(bool held)
    {
        if (_held == held) return;
        _held = held;
        foreach ((nint window, ContentOverlay overlay) in _overlays) overlay.SetHeld(HeldFor(window));
    }

    public bool Held => _held;

    // One window's background stops where it is, beside the pause for all; until played again or its Glass goes.
    private readonly HashSet<nint> _paused = [];

    public bool IsPaused(nint window) => _paused.Contains(window) && _overlays.ContainsKey(window);

    public void Pause(nint window, bool paused)
    {
        if (paused) _paused.Add(window);
        else _paused.Remove(window);
        if (_overlays.TryGetValue(window, out ContentOverlay? overlay)) overlay.SetHeld(HeldFor(window));
    }

    private bool HeldFor(nint window) => _held || _paused.Contains(window);

    internal bool Hearing => _audible != 0 && (!_soundOnlyInFront || _front);

    public bool LeaveAlreadyDark
    {
        get => _leaveAlreadyDark;
        set
        {
            if (_leaveAlreadyDark == value) return;
            _leaveAlreadyDark = value;
            foreach (ContentOverlay overlay in _overlays.Values) overlay.SetLeaveAlreadyDark(value);
        }
    }

    public event Action<string>? Problem;

    public event Action<nint>? Created;

    // Covers live on the window's overlay while it has a look (WindowCovers): handed over as the look starts and ends.
    private Func<nint, WindowCover?> _coverOf = _ => null;
    private Func<nint, ContentOverlay, bool> _coversTakeOver = (_, _) => false;

    // takeOver: the covers' own overlay takes a covered window, still hidden, from a look's overlay that is ending, and
    // closes that overlay once it has drawn.
    internal void UseCovers(Func<nint, WindowCover?> coverOf, Func<nint, ContentOverlay, bool>? takeOver = null)
    {
        _coverOf = coverOf;
        if (takeOver is not null) _coversTakeOver = takeOver;
    }

    // False when the window has no look.
    internal bool AfterDrawn(nint window, Action then)
    {
        if (!_overlays.TryGetValue(window, out ContentOverlay? overlay)) return false;
        overlay.AfterDrawn(then);
        return true;
    }

    // The window's look started: its overlay has the covers now.
    public event Action<nint>? LookStarted;

    // The window's look is about to end, its overlay still up: whoever keeps its covers takes them over now.
    public event Action<nint>? LookEnding;

    // How covers blur, as Settings sets it: every overlay draws its covers so, new ones too.
    internal Settings.CoverLook CoverLook
    {
        get;
        set
        {
            field = value;
            foreach (ContentOverlay overlay in _overlays.Values) overlay.SetCoverLook(value);
        }
    } = Settings.CoverLook.Default;

    internal Rectangle[] CoverPlacesOf(nint window, Size frame) =>
        _overlays.TryGetValue(window, out ContentOverlay? overlay) ? overlay.CoverPlaces(frame) : [];

    // False when the window has no look, so no overlay of this class to carry them.
    internal bool SetCover(nint window, WindowCover? cover)
    {
        if (!_overlays.TryGetValue(window, out ContentOverlay? overlay)) return false;
        overlay.SetCover(cover);
        return true;
    }

    public bool Has(nint window, ContentLook look) => _overlays.TryGetValue(window, out ContentOverlay? overlay) && overlay.Look == look;

    public bool Has(nint window) => _overlays.ContainsKey(window);

    public int Count => _overlays.Count;
    internal IEnumerable<nint> Sources => _overlays.Keys;

    internal int RestacksOf(nint window) => _overlays.TryGetValue(window, out ContentOverlay? overlay) ? overlay.Restacks : 0;

    internal long FramesOf(nint window) => _overlays.TryGetValue(window, out ContentOverlay? overlay) ? overlay.Frames : 0;

    internal long PresentsOf(nint window) => _overlays.TryGetValue(window, out ContentOverlay? overlay) ? overlay.Presents : 0;

    internal nint OverlayOf(nint window) =>
        _overlays.TryGetValue(window, out ContentOverlay? overlay) && overlay.IsHandleCreated ? overlay.Handle : 0;

    public void SetLevels(ContentLevels levels) => SetLevels(_ => levels);

    // Called for each window's program, by name without ".exe".
    public void SetLevels(Func<string, ContentLevels> levelsOf)
    {
        _levelsOf = levelsOf;
        foreach ((nint window, ContentOverlay overlay) in _overlays)
            overlay.SetLevels(LevelsOf(window));
        LevelsChanged?.Invoke();
    }

    // Null goes back to the levels of the window's app.
    public void SetWindowLevels(nint window, ContentLevels? levels)
    {
        OwnOf(window).Levels = levels;
        if (_overlays.TryGetValue(window, out ContentOverlay? overlay)) overlay.SetLevels(LevelsOf(window));
        LevelsChanged?.Invoke();
    }

    // Levels of a window or app changed, as Dark without a graphics card needs to know.
    public event Action? LevelsChanged;

    internal ContentLevels? OwnLevelsOf(nint window) => _own.GetValueOrDefault(window)?.Levels;

    public bool HasOwnLevels(nint window) => _own.TryGetValue(window, out Own? own) && own.Levels is not null;

    // Null goes back to the background of the window's app; a set of nothing shows none.
    public void SetWindowBackground(nint window, BackdropSet? own)
    {
        OwnOf(window).Background = own;
        if (!_overlays.TryGetValue(window, out ContentOverlay? overlay) || overlay.Look != ContentLook.Glass) return;
        overlay.SetBackdrop(BackgroundOf(window));
        if (HasSound(window)) CameForward(window);
        else if (_audible == window)
        {
            TakeOver();
            Hear();
        }
    }

    public bool HasOwnBackground(nint window) => _own.TryGetValue(window, out Own? own) && own.Background is not null;

    internal int ShowingAt(nint window) => _overlays.TryGetValue(window, out ContentOverlay? overlay) ? overlay.ShowingAt : -1;

    // One of the window's set now, or its next for null.
    public void ShowBackground(nint window, int? index)
    {
        if (_overlays.TryGetValue(window, out ContentOverlay? overlay)) overlay.Jump(index);
    }

    public bool IsPlain(nint window) => _own.TryGetValue(window, out Own? own) && own.Plain;

    internal ContentLevels LevelsOf(nint window) =>
        (_own.GetValueOrDefault(window)?.Levels ?? _levelsOf(ProgramOf(window))) with { Plain = IsPlain(window) };

    // Called for each window's program, by name without ".exe".
    public void SetBackgrounds(Func<string, BackdropSet?> backgroundOf)
    {
        _backgroundOf = backgroundOf;
        _reported.Clear();
        foreach ((nint window, ContentOverlay overlay) in _overlays)
            overlay.SetBackdrop(BackgroundOf(window));
        if (_audible != 0 && !HasSound(_audible)) _audible = 0;
        if (_audible == 0) TakeOver();
        Hear();
    }

    public void SetKeptAreas(Func<string, IReadOnlyList<Settings.KeptArea>> keptOf)
    {
        _keptOf = keptOf;
        foreach ((nint window, ContentOverlay overlay) in _overlays)
            overlay.SetKept(KeptOf(window));
    }

    // A view's areas would be placed by the window's edges, not where the view shows them: none there.
    private Settings.KeptArea[] KeptOf(nint window) =>
        _ownWindow(window) is null && ProgramOf(window) is { Length: > 0 } program ? [.. _keptOf(program)] : [];

    internal BackdropSet? BackdropOf(nint window) => _overlays.TryGetValue(window, out ContentOverlay? overlay) ? overlay.Background : null;

    // The one of its set the window shows now.
    internal BackdropChoice? ShowingOf(nint window) => _overlays.TryGetValue(window, out ContentOverlay? overlay) ? overlay.Showing : null;

    internal nint Audible => _audible;

    private string ProgramOf(nint window)
    {
        Own own = OwnOf(window);
        return own.Program ??= _ownWindow(window)?.Program ?? WindowInfo.ProgramOf(window);
    }

    private BackdropSet? BackgroundOf(nint window) => _own.GetValueOrDefault(window)?.Background is { } own ? own.Items.Count > 0 ? own : null :
        ProgramOf(window) is { Length: > 0 } program ? _backgroundOf(program) : null;

    private bool HasSound(nint window) =>
        _overlays.TryGetValue(window, out ContentOverlay? overlay) && overlay.Look == ContentLook.Glass && overlay.Background is { HasSound: true };

    private void CameForward(nint window)
    {
        if (!HasSound(window)) return;
        _audible = window;
        _front = true;
        Hear();
    }

    private void TakeOver()
    {
        _audible = _overlays.Keys.FirstOrDefault(HasSound);
        _front = _audible != 0 && ContentOverlay.WindowInFront(_audible) == true;
    }

    private void FrontMoved(nint window, bool front)
    {
        if (window != _audible || _front == front) return;
        _front = front;
        Hear();
    }

    // The window's background is the one heard, as when its sound was just turned up from its menu.
    public void HearFrom(nint window) => CameForward(window);

    private void Hear()
    {
        foreach ((nint window, ContentOverlay overlay) in _overlays)
            overlay.SetAudible(window == _audible && (!_soundOnlyInFront || _front));
    }

    public bool Toggle(nint window, ContentLook look, bool plain = false)
    {
        CancelRestart(window);
        if (_overlays.TryGetValue(window, out ContentOverlay? existing))
        {
            TurnOff(window);
            if (_overlays.ContainsKey(window) || existing.Look == look)
                return false;
        }

        OwnOf(window).Plain = plain && look == ContentLook.Glass;
        if (_ownWindow(window) is { } ownWindow) OwnOf(window).Program = ownWindow.Program;
        var overlay = new ContentOverlay(window, look, LevelsOf(window), LeaveAlreadyDark, look == ContentLook.Glass ? BackgroundOf(window) : null, KeptOf(window),
            _ownWindow(window) is null ? _coverOf(window) : null);
        overlay.SetCoverLook(CoverLook);
        try
        {
            byte opacity = _ownWindow(window)?.Opacity ?? windows.OpacityOf(window);
            Conceal(window, overlay);
            overlay.Start();
            overlay.SetOpacity(opacity);
        }
        catch
        {
            if (IsConcealed(window, overlay))
            {
                try { Reveal(window, overlay); }
                catch (WindowOperationException)
                {
                    _overlays[window] = overlay;
                    throw;
                }
            }
            overlay.Dispose();
            throw;
        }

        _overlays[window] = overlay;
        overlay.Failed += message =>
        {
            if (!_overlays.TryGetValue(window, out ContentOverlay? now) || now != overlay) return;
            TurnOff(window);
            Problem?.Invoke(message);
        };
        // Turned on again: a file or link that fails again is named again.
        if (overlay.Background is { } set) foreach (BackdropChoice item in set.Items) _reported.Remove(item.File);
        overlay.BackdropFailed += (file, missing) =>
        {
            // Once for each file, until the backgrounds change.
            if (!_reported.Add(file)) return;
            string name = BackdropText.IsFileText(file) ? Path.GetFileName(file) : file;
            Problem?.Invoke(string.Format(missing
                ? Localization.UiText.T("errors.glass.backdropMissing") : Localization.UiText.T("errors.glass.backdropNamed"), name));
        };
        overlay.DeviceLost += () => StartAgainAfterLoss(window, overlay);
        overlay.CameForward += () => CameForward(window);
        overlay.FrontChanged += front => FrontMoved(window, front);
        overlay.SetHeld(HeldFor(window));
        if (HasSound(window))
        {
            _audible = window; // Just turned on: what the person is looking at, unless another app is in front.
            _front = ContentOverlay.WindowInFront(window) ?? true;
            Hear();
        }
        Created?.Invoke(overlay.Handle);
        LookStarted?.Invoke(window);
        return true;
    }

    public void TurnOff(nint window)
    {
        if (!_overlays.TryGetValue(window, out ContentOverlay? overlay))
            return;
        if (overlay.Cover is not null && _ownWindow(window) is null && Native.User32.IsWindow(window) && windows.IsConcealedBy(window, overlay) &&
            _coversTakeOver(window, overlay))
        {
            Forget(window);
            return;
        }
        try
        {
            // Not a window that closed or whose handle now belongs to another: there is nothing of it to show.
            if (Native.User32.IsWindow(window) && IsConcealed(window, overlay))
                Reveal(window, overlay);
        }
        catch (WindowOperationException failure)
        {
            Problem?.Invoke(failure.Message);
            return;
        }
        // Shown again under its look's overlay, which still covers it until the covers' own overlay is up.
        if (overlay.Cover is not null && Native.User32.IsWindow(window)) LookEnding?.Invoke(window);
        Forget(window);
        overlay.Dispose();
    }

    private void Forget(nint window)
    {
        _overlays.Remove(window);
        _own.Remove(window);
        _paused.Remove(window);
        if (window != _audible) return;
        TakeOver();
        Hear();
    }

    // What a window's effect had, to start it again as it was.
    private sealed record Kept(ContentLook Look, bool Plain, ContentLevels? Levels, BackdropSet? Background, int Showing);

    private Kept KeepOf(nint window, ContentOverlay overlay) => new(overlay.Look, IsPlain(window),
        _own.GetValueOrDefault(window)?.Levels, _own.GetValueOrDefault(window)?.Background, overlay.ShowingAt);

    private bool StartAgain(nint window, Kept kept)
    {
        if (_overlays.ContainsKey(window) || !Native.User32.IsWindow(window) || _ownWindow(window) is { CanHaveGlass: false }) return false;
        OwnOf(window).Levels = kept.Levels;
        OwnOf(window).Background = kept.Background;
        try
        {
            if (Toggle(window, kept.Look, kept.Plain) && kept.Showing >= 0) ShowBackground(window, kept.Showing);
            return true;
        }
        catch (WindowOperationException failure)
        {
            Problem?.Invoke(failure.Message);
            return false;
        }
    }

    // Windows said yes after these effects started with the border: started again, keeping their own levels,
    // background and the picture showing.
    internal void StartAgainWithoutBorder()
    {
        foreach ((nint window, ContentOverlay overlay) in _overlays.ToArray())
        {
            if (!overlay.BorderShown) continue;
            Kept kept = KeepOf(window, overlay);
            TurnOff(window);
            StartAgain(window, kept);
        }
    }

    // A reset graphics card: each effect starts again once on a new device, a little later, as it was. A second loss soon
    // after, or a start that fails, turns it off and says so.
    private const int LossWait = 1500, LossesApart = 30_000;
    private readonly Dictionary<nint, long> _lostAt = [];
    private readonly Dictionary<nint, (Kept Kept, System.Windows.Forms.Timer Timer)> _restarting = [];

    private void StartAgainAfterLoss(nint window, ContentOverlay lost)
    {
        if (!_overlays.TryGetValue(window, out ContentOverlay? overlay) || overlay != lost) return;
        long now = Environment.TickCount64;
        bool soonAgain = _lostAt.TryGetValue(window, out long last) && now - last < LossesApart;
        _lostAt[window] = now;
        Kept kept = KeepOf(window, overlay);
        bool paused = _paused.Contains(window);
        TurnOff(window);
        if (soonAgain || _overlays.ContainsKey(window))
        {
            Problem?.Invoke(Localization.UiText.T("errors.glass.stopped"));
            return;
        }
        if (paused) _paused.Add(window);
        var timer = new System.Windows.Forms.Timer { Interval = LossWait };
        _restarting[window] = (kept, timer);
        timer.Tick += (_, _) =>
        {
            CancelRestart(window);
            // A view hidden from capture meanwhile: capture would show it black, so it stays off, as it would have.
            if (!StartAgain(window, kept) && !_overlays.ContainsKey(window) && Native.User32.IsWindow(window) &&
                _ownWindow(window) is not { CanHaveGlass: false })
                Problem?.Invoke(Localization.UiText.T("errors.glass.stopped"));
        };
        timer.Start();
    }

    internal bool Restarting(nint window) => _restarting.ContainsKey(window);

    internal void LoseDevice(nint window)
    {
        if (_overlays.TryGetValue(window, out ContentOverlay? overlay)) overlay.LoseDevice();
    }

    private void CancelRestart(nint window)
    {
        if (!_restarting.Remove(window, out var pending)) return;
        pending.Timer.Stop();
        pending.Timer.Dispose();
    }

    internal void CancelRestarts()
    {
        foreach (nint window in _restarting.Keys.ToArray())
            CancelRestart(window);
    }

    public void TurnAllOff()
    {
        foreach (nint window in _restarting.Keys.ToArray())
            CancelRestart(window);
        foreach (nint window in _overlays.Keys.ToArray())
            TurnOff(window);
    }

    public void DropClosed()
    {
        foreach (nint window in _own.Keys.Where(window => !_overlays.ContainsKey(window) && !Native.User32.IsWindow(window)).ToArray())
            _own.Remove(window);
        foreach (nint window in _restarting.Keys.Where(window => !Native.User32.IsWindow(window)).ToArray())
            CancelRestart(window);
        foreach (nint window in _lostAt.Keys.Where(window => !Native.User32.IsWindow(window)).ToArray())
            _lostAt.Remove(window);
        foreach (nint window in _overlays.Keys.Where(window => !Native.User32.IsWindow(window)).ToArray())
            if (_overlays.TryGetValue(window, out ContentOverlay? overlay))
            {
                Forget(window);
                overlay.Dispose();
            }
    }

    public void Dispose() => TurnAllOff();
}
