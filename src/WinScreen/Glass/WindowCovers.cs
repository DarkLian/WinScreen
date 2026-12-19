using WinScreen.Windows;

namespace WinScreen.Glass;

// Covered windows. A cover is drawn by the window's overlay: its Dark or Glass one while it has a look (ContentEffects),
// else one of its own with no look. That one draws the window whole from its capture and hides the window under it, as
// looks do, so moving, raising or restoring the window, or a page scrolling under a part, never shows it before the
// covers catch up. Where the window can't be hidden (an app that won't be see-through), it covers the parts over the
// window itself; while a view keeps it out of sight, the view blurs them and this one stands aside. A
// window is covered whole (Cover window) or in its app's covered parts (Cover parts), never both: the one asked for last
// replaces the other, and Cover window off goes back to the parts it replaced.
internal enum CoverMode { Whole, Parts }

internal sealed class WindowCovers : IDisposable
{
    private readonly ContentEffects _content;
    private WindowController Controller => _content.Windows;
    private readonly Dictionary<nint, CoverMode> _covered = [];
    private readonly HashSet<nint> _partsUnderWhole = [];
    private readonly Dictionary<nint, ContentOverlay> _alone = [];
    private readonly Dictionary<nint, string> _programs = [];
    private readonly Dictionary<nint, System.Windows.Forms.Timer> _restarting = [];
    private readonly HashSet<nint> _shownForPresses = [];
    private Func<string, IReadOnlyList<Settings.KeptArea>> _partsOf = _ => [];
    private const int LossWait = 1500;

    public WindowCovers(ContentEffects content)
    {
        _content = content;
        content.UseCovers(window => _covered.ContainsKey(window) ? CoverOf(window) : null, TakeOver);
        // The look's overlay took the hidden window from this one, which stays on the screen until the look has drawn.
        content.LookStarted += window =>
        {
            if (!_alone.Remove(window, out ContentOverlay? alone)) return;
            alone.Retire();
            if (!_content.AfterDrawn(window, () => Close(window, alone))) Close(window, alone);
        };
        // Refused now (as in the middle of a graphics card reset), the covers are tried again a little later, still
        // counted as on, so a look coming back takes them.
        content.LookEnding += window =>
        {
            if (!_covered.ContainsKey(window) || _alone.ContainsKey(window)) return;
            try { StartAlone(window); }
            catch (WindowOperationException failure)
            {
                Diagnostics.Log.Swallowed(failure);
                StartAgainLater(window, tries: 2);
            }
        };
        // A view that hid the window let it go: the cover draws it again, handed straight back (still out of sight) or
        // shown, when it hides it again once drawn.
        Controller.ConcealmentEnded += window =>
        {
            if (!_alone.TryGetValue(window, out ContentOverlay? overlay) || !overlay.IsHandleCreated) return;
            try
            {
                overlay.BeginInvoke(() =>
                {
                    if (Controller.IsConcealedBy(window, overlay))
                    {
                        if (overlay.IsDisposed) return;
                        overlay.DrawWindow(true, Controller.OpacityOf(window));
                    }
                    else DrawAndHide(window, overlay);
                });
            }
            catch (InvalidOperationException closed) { Diagnostics.Log.Swallowed(closed); }
        };
        Controller.OpacityChanged += (window, alpha) =>
        {
            if (_alone.TryGetValue(window, out ContentOverlay? overlay) && overlay.DrawsWindow && Controller.IsConcealedBy(window, overlay))
                overlay.SetOpacity(alpha);
        };
    }

    public event Action<string>? Problem;

    public event Action<nint>? Created;

    public bool Has(nint window) => _covered.ContainsKey(window);

    public bool Has(nint window, CoverMode mode) => _covered.TryGetValue(window, out CoverMode now) && now == mode;

    public int Count => _covered.Count;

    internal IEnumerable<nint> Windows => _covered.Keys;

    internal long FramesOf(nint window) => _alone.TryGetValue(window, out ContentOverlay? overlay) ? overlay.Frames : 0;

    internal nint OverlayOf(nint window) =>
        _alone.TryGetValue(window, out ContentOverlay? overlay) && overlay.IsHandleCreated ? overlay.Handle : 0;

    // Where the covers are now, in the window's frame (its captured picture's pixels); empty when it has none. Covered
    // with no overlay to say where (one starting again), the whole frame.
    internal Rectangle[] PlacesOf(nint window, Size frame)
    {
        if (!_covered.ContainsKey(window)) return [];
        if (_alone.TryGetValue(window, out ContentOverlay? overlay) && !_restarting.ContainsKey(window)) return overlay.CoverPlaces(frame);
        if (_content.Has(window)) return _content.CoverPlacesOf(window, frame);
        return frame.IsEmpty ? [] : [new Rectangle(Point.Empty, frame)];
    }

    // Cover window: covered in parts, it is covered whole instead, and back in parts when it is turned off.
    public bool Toggle(nint window)
    {
        if (Has(window, CoverMode.Whole))
        {
            if (_partsUnderWhole.Remove(window) && PartsOf(window).Count > 0) TurnOn(window, CoverMode.Parts);
            else TurnOff(window);
            return false;
        }
        bool inParts = Has(window, CoverMode.Parts);
        TurnOn(window, CoverMode.Whole);
        if (inParts) _partsUnderWhole.Add(window);
        return true;
    }

    // In parts its app has none of (removed since), nothing is covered.
    public void TurnOn(nint window, CoverMode mode = CoverMode.Whole)
    {
        if (mode == CoverMode.Parts && PartsOf(window).Count == 0) return;
        if (_covered.TryGetValue(window, out CoverMode now))
        {
            if (now == mode) return;
            _covered[window] = mode;
            _partsUnderWhole.Remove(window);
            ShowCover(window);
            return;
        }
        if (OwnProcess.Owns(window)) throw new WindowOperationException(Localization.UiText.T("errors.covers.view"));
        if (!ContentOverlay.GraphicsCardPresent) throw new WindowOperationException(Localization.UiText.T("errors.covers.noGraphicsCard"));
        if (!Native.User32.IsWindow(window) || !Native.User32.IsWindowVisible(window))
            throw new WindowOperationException(Localization.UiText.T("errors.window.showFirst"));
        _covered[window] = mode;
        if (_content.SetCover(window, CoverOf(window))) return;
        try { StartAlone(window); }
        catch
        {
            Forget(window);
            throw;
        }
    }

    public void TurnOff(nint window)
    {
        if (!_covered.ContainsKey(window)) return;
        Forget(window);
        _content.SetCover(window, null);
    }

    // How covers blur, as Settings sets it; looks' overlays have it from ContentEffects.
    public void SetCoverLook(Settings.CoverLook look)
    {
        _content.CoverLook = look;
        foreach (ContentOverlay overlay in _alone.Values) overlay.SetCoverLook(look);
    }

    public void TurnAllOff()
    {
        foreach (nint window in _covered.Keys.ToArray()) TurnOff(window);
    }

    // Called for each window's program, by name without ".exe". A window covered in parts its app no longer has is
    // uncovered.
    public void SetParts(Func<string, IReadOnlyList<Settings.KeptArea>> partsOf)
    {
        _partsOf = partsOf;
        foreach (nint window in _covered.Keys.ToArray())
        {
            if (_covered[window] == CoverMode.Parts && PartsOf(window).Count == 0) TurnOff(window);
            else ShowCover(window);
        }
    }

    public void DropClosed()
    {
        foreach (nint window in _covered.Keys.Where(window => !Native.User32.IsWindow(window)).ToArray()) Forget(window);
        foreach (nint window in _programs.Keys.Where(window => !_covered.ContainsKey(window)).ToArray()) _programs.Remove(window);
    }

    private void ShowCover(nint window)
    {
        WindowCover cover = CoverOf(window);
        if (!_content.SetCover(window, cover) && _alone.TryGetValue(window, out ContentOverlay? overlay)) overlay.SetCover(cover);
    }

    private IReadOnlyList<Settings.KeptArea> PartsOf(nint window)
    {
        if (!_programs.TryGetValue(window, out string? program)) _programs[window] = program = WindowInfo.ProgramOf(window);
        return program.Length > 0 ? _partsOf(program) : [];
    }

    // No parts is the whole client area.
    private WindowCover CoverOf(nint window) =>
        new(_covered.GetValueOrDefault(window) == CoverMode.Parts ? [.. PartsOf(window)] : []);

    // from: an overlay that has the window hidden now (a look's, or this class's own that failed); the new one takes it
    // over without showing it, and closes it once it has drawn. False when from didn't have it: it's the caller's.
    private bool StartAlone(nint window, ContentOverlay? from = null)
    {
        var overlay = new ContentOverlay(window, ContentLook.None, new ContentLevels(0, 0), cover: CoverOf(window));
        overlay.SetCoverLook(_content.CoverLook);
        bool handed = from is not null && Controller.HandOver(window, from, overlay, solid => GaveWay(overlay, solid), () => TakesBack(window, overlay));
        try { overlay.Start(); }
        catch
        {
            if (handed) Controller.HandOver(window, overlay, from!);
            overlay.Dispose();
            throw;
        }
        _alone[window] = overlay;
        if (handed)
        {
            overlay.DrawWindow(true, Controller.OpacityOf(window));
            from!.Retire();
            overlay.AfterDrawn(from.Dispose);
        }
        else DrawAndHide(window, overlay);
        // A reset graphics card or a stopped drawing thread: started again a little later, the old overlay kept until then.
        overlay.Failed += _ => StartAgainLater(window, tries: 1, lost: overlay);
        overlay.DeviceLost += () => StartAgainLater(window, tries: 1, lost: overlay);
        Created?.Invoke(overlay.Handle);
        return handed;
    }

    // The look's overlay ending on a covered window: this class's takes the hidden window over.
    private bool TakeOver(nint window, ContentOverlay look)
    {
        if (!_covered.ContainsKey(window) || _alone.ContainsKey(window)) return false;
        CancelRestart(window);
        try { return StartAlone(window, look); }
        catch (WindowOperationException failure)
        {
            Diagnostics.Log.Swallowed(failure);
            return false;
        }
    }

    // Drawn whole first, then the window hidden under it once that drawing is on the screen, so it never blinks.
    private void DrawAndHide(nint window, ContentOverlay overlay)
    {
        // Hidden by a view: drawn here, it would show what the view keeps out of sight.
        if (!Showing(window, overlay) || _shownForPresses.Contains(window)) return;
        if (Controller.IsHidden(window) && !Controller.IsConcealedBy(window, overlay))
        {
            overlay.StandAside();
            return;
        }
        overlay.DrawWindow(true, Controller.OpacityOf(window));
        overlay.AfterDrawn(Hide);

        void Hide()
        {
            if (!Showing(window, overlay) || Controller.IsConcealedBy(window, overlay)) return;
            // Nothing of the window drawn yet (a slow first frame): hidden now, the place would be empty until it comes.
            if (overlay.Frames == 0 && !Native.User32.IsIconic(window))
            {
                overlay.AfterDrawn(Hide);
                return;
            }
            try { Controller.HideOwned(window, overlay, solid: true, givesWay: solid => GaveWay(overlay, solid), takesBack: () => TakesBack(window, overlay)); }
            catch (WindowOperationException failure)
            {
                // Hidden by something else, or an app that won't be made see-through: covered over the window itself.
                Diagnostics.Log.Swallowed(failure);
                overlay.DrawWindow(false);
                return;
            }
            overlay.SetOpacity(Controller.OpacityOf(window));
        }
    }

    // Windows hidden under their own cover's overlay, with it, for the click watch.
    internal IEnumerable<(nint Window, nint Overlay)> Hiding =>
        _alone.Where(pair => pair.Value.IsHandleCreated && Controller.IsConcealedBy(pair.Key, pair.Value)).Select(pair => (pair.Key, pair.Value.Handle)).ToArray();

    // The window stopped taking clicks while hidden (INV-18): shown again, with the covers drawn over it, until they go.
    internal void ShowForPresses(nint window)
    {
        if (!_alone.TryGetValue(window, out ContentOverlay? overlay)) return;
        _shownForPresses.Add(window);
        if (Controller.IsConcealedBy(window, overlay)) Controller.ShowOwned(window, overlay);
        overlay.DrawWindow(false);
    }

    private bool TakesBack(nint window, ContentOverlay overlay) => Showing(window, overlay) && !_shownForPresses.Contains(window);

    private bool Showing(nint window, ContentOverlay overlay) =>
        _alone.TryGetValue(window, out ContentOverlay? now) && now == overlay && !overlay.IsDisposed && _covered.ContainsKey(window) &&
        !_content.Has(window) && Native.User32.IsWindow(window);

    // Another took the window: a look's overlay draws it (solid), so this one stays as it is until it closes; a view
    // hid it, and blurs the covers itself, so this one stands aside until the view lets the window go.
    private static void GaveWay(ContentOverlay overlay, bool solid)
    {
        if (!solid && !overlay.IsDisposed) overlay.StandAside();
    }

    private void Close(nint window, ContentOverlay overlay)
    {
        if (Native.User32.IsWindow(window) && Controller.IsConcealedBy(window, overlay))
        {
            try { Controller.ShowOwned(window, overlay); }
            catch (WindowOperationException failure)
            {
                Diagnostics.Log.Swallowed(failure);
                Problem?.Invoke(failure.Message);
            }
        }
        overlay.Dispose();
    }

    // Each try waits a little; when none is left the covers go and say so.
    private void StartAgainLater(nint window, int tries, ContentOverlay? lost = null)
    {
        if (lost is not null && (!_alone.TryGetValue(window, out ContentOverlay? now) || now != lost)) return;
        if (!_covered.ContainsKey(window) || _restarting.ContainsKey(window)) return;
        var timer = new System.Windows.Forms.Timer { Interval = LossWait };
        _restarting[window] = timer;
        timer.Tick += (_, _) =>
        {
            CancelRestart(window);
            _alone.Remove(window, out ContentOverlay? old);
            if (!_covered.ContainsKey(window) || _content.Has(window))
            {
                if (old is not null) Close(window, old);
                return;
            }
            try
            {
                if (!StartAlone(window, old) && old is not null) Close(window, old);
            }
            catch (WindowOperationException failure)
            {
                if (old is not null) Close(window, old);
                if (tries > 1) { StartAgainLater(window, tries - 1); return; }
                Forget(window);
                Problem?.Invoke(failure.Message);
            }
        };
        timer.Start();
    }

    private void CancelRestart(nint window)
    {
        if (!_restarting.Remove(window, out System.Windows.Forms.Timer? timer)) return;
        timer.Stop();
        timer.Dispose();
    }

    private void Forget(nint window)
    {
        _covered.Remove(window);
        _partsUnderWhole.Remove(window);
        _programs.Remove(window);
        _shownForPresses.Remove(window);
        CancelRestart(window);
        if (_alone.Remove(window, out ContentOverlay? overlay)) Close(window, overlay);
    }

    public void Dispose() => TurnAllOff();
}
