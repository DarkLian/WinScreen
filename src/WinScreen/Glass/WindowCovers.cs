using WinScreen.Windows;

namespace WinScreen.Glass;

// Covered windows. A cover is drawn by the window's overlay: its Dark or Glass one while it has a look (ContentEffects),
// else one of its own with no look, which hides nothing of the window but the covered parts. A window is covered whole
// (Cover window) or in its app's covered parts (Cover parts), never both: the one asked for last replaces the other.
internal enum CoverMode { Whole, Parts }

internal sealed class WindowCovers : IDisposable
{
    private readonly ContentEffects _content;
    private readonly Dictionary<nint, CoverMode> _covered = [];
    private readonly Dictionary<nint, ContentOverlay> _alone = [];
    private readonly Dictionary<nint, string> _programs = [];
    private readonly Dictionary<nint, System.Windows.Forms.Timer> _restarting = [];
    private Func<string, IReadOnlyList<Settings.KeptArea>> _partsOf = _ => [];
    private const int LossWait = 1500;

    public WindowCovers(ContentEffects content)
    {
        _content = content;
        content.UseCovers(window => _covered.ContainsKey(window) ? CoverOf(window) : null);
        content.LookStarted += window =>
        {
            if (_alone.Remove(window, out ContentOverlay? alone)) alone.Dispose();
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
    }

    public event Action<string>? Problem;

    public event Action<nint>? Created;

    public bool Has(nint window) => _covered.ContainsKey(window);

    public bool Has(nint window, CoverMode mode) => _covered.TryGetValue(window, out CoverMode now) && now == mode;

    public int Count => _covered.Count;

    internal IEnumerable<nint> Windows => _covered.Keys;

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

    // Cover window: covered in parts, it is covered whole instead.
    public bool Toggle(nint window)
    {
        if (Has(window, CoverMode.Whole))
        {
            TurnOff(window);
            return false;
        }
        TurnOn(window, CoverMode.Whole);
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

    private void StartAlone(nint window)
    {
        var overlay = new ContentOverlay(window, ContentLook.None, new ContentLevels(0, 0), cover: CoverOf(window));
        try { overlay.Start(); }
        catch
        {
            overlay.Dispose();
            throw;
        }
        _alone[window] = overlay;
        // A reset graphics card or a stopped drawing thread: started again a little later, the old overlay kept until then.
        overlay.Failed += _ => StartAgainLater(window, tries: 1, lost: overlay);
        overlay.DeviceLost += () => StartAgainLater(window, tries: 1, lost: overlay);
        Created?.Invoke(overlay.Handle);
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
            if (_alone.Remove(window, out ContentOverlay? old)) old.Dispose();
            if (!_covered.ContainsKey(window) || _content.Has(window)) return;
            try { StartAlone(window); }
            catch (WindowOperationException failure)
            {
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
        _programs.Remove(window);
        CancelRestart(window);
        if (_alone.Remove(window, out ContentOverlay? overlay)) overlay.Dispose();
    }

    public void Dispose() => TurnAllOff();
}
