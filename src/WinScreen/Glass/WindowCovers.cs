using WinScreen.Windows;

namespace WinScreen.Glass;

// Covered windows. A cover is drawn by the window's overlay: its Dark or Glass one while it has a look (ContentEffects),
// else one of its own with no look, which hides nothing of the window but the covered parts. What is covered is its
// app's covered parts, or the whole client area when the app has none.
internal sealed class WindowCovers : IDisposable
{
    private readonly ContentEffects _content;
    private readonly HashSet<nint> _covered = [];
    private readonly Dictionary<nint, ContentOverlay> _alone = [];
    private readonly Dictionary<nint, string> _programs = [];
    private readonly Dictionary<nint, System.Windows.Forms.Timer> _restarting = [];
    private Func<string, IReadOnlyList<Settings.KeptArea>> _partsOf = _ => [];
    private const int LossWait = 1500;

    public WindowCovers(ContentEffects content)
    {
        _content = content;
        content.UseCovers(window => _covered.Contains(window) ? CoverOf(window) : null);
        content.LookStarted += window =>
        {
            if (_alone.Remove(window, out ContentOverlay? alone)) alone.Dispose();
        };
        content.LookEnding += window =>
        {
            if (!_covered.Contains(window) || _alone.ContainsKey(window)) return;
            try { StartAlone(window); }
            catch (WindowOperationException failure)
            {
                Forget(window);
                Problem?.Invoke(failure.Message);
            }
        };
    }

    public event Action<string>? Problem;

    public event Action<nint>? Created;

    public bool Has(nint window) => _covered.Contains(window);

    public int Count => _covered.Count;

    internal IEnumerable<nint> Windows => _covered;

    internal nint OverlayOf(nint window) =>
        _alone.TryGetValue(window, out ContentOverlay? overlay) && overlay.IsHandleCreated ? overlay.Handle : 0;

    // Where the covers are now, in the window's frame (its captured picture's pixels); empty when it has none.
    internal Rectangle[] PlacesOf(nint window, Size frame) =>
        !_covered.Contains(window) ? [] : _alone.TryGetValue(window, out ContentOverlay? overlay) ? overlay.CoverPlaces(frame)
            : _content.CoverPlacesOf(window, frame);

    public bool Toggle(nint window)
    {
        if (_covered.Contains(window))
        {
            TurnOff(window);
            return false;
        }
        TurnOn(window);
        return true;
    }

    public void TurnOn(nint window)
    {
        if (_covered.Contains(window)) return;
        if (OwnProcess.Owns(window)) throw new WindowOperationException(Localization.UiText.T("errors.covers.view"));
        if (!ContentOverlay.GraphicsCardPresent) throw new WindowOperationException(Localization.UiText.T("errors.covers.noGraphicsCard"));
        if (!Native.User32.IsWindow(window) || !Native.User32.IsWindowVisible(window))
            throw new WindowOperationException(Localization.UiText.T("errors.window.showFirst"));
        _covered.Add(window);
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
        if (!_covered.Contains(window)) return;
        Forget(window);
        _content.SetCover(window, null);
    }

    public void TurnAllOff()
    {
        foreach (nint window in _covered.ToArray()) TurnOff(window);
    }

    // Called for each window's program, by name without ".exe".
    public void SetParts(Func<string, IReadOnlyList<Settings.KeptArea>> partsOf)
    {
        _partsOf = partsOf;
        foreach (nint window in _covered)
        {
            WindowCover cover = CoverOf(window);
            if (!_content.SetCover(window, cover) && _alone.TryGetValue(window, out ContentOverlay? overlay)) overlay.SetCover(cover);
        }
    }

    public void DropClosed()
    {
        foreach (nint window in _covered.Where(window => !Native.User32.IsWindow(window)).ToArray()) Forget(window);
        foreach (nint window in _programs.Keys.Where(window => !_covered.Contains(window)).ToArray()) _programs.Remove(window);
    }

    private WindowCover CoverOf(nint window)
    {
        if (!_programs.TryGetValue(window, out string? program)) _programs[window] = program = WindowInfo.ProgramOf(window);
        return new WindowCover(program.Length > 0 ? [.. _partsOf(program)] : []);
    }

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
        overlay.Failed += message =>
        {
            if (!_alone.TryGetValue(window, out ContentOverlay? now) || now != overlay) return;
            Forget(window);
            Problem?.Invoke(message);
        };
        overlay.DeviceLost += () => StartAgainAfterLoss(window, overlay);
        Created?.Invoke(overlay.Handle);
    }

    // A reset graphics card: the covers' overlay starts again a little later on a new device; a start that fails then says so.
    private void StartAgainAfterLoss(nint window, ContentOverlay lost)
    {
        if (!_alone.TryGetValue(window, out ContentOverlay? overlay) || overlay != lost) return;
        _alone.Remove(window);
        overlay.Dispose();
        var timer = new System.Windows.Forms.Timer { Interval = LossWait };
        _restarting[window] = timer;
        timer.Tick += (_, _) =>
        {
            CancelRestart(window);
            if (!_covered.Contains(window) || _alone.ContainsKey(window) || _content.Has(window)) return;
            try { StartAlone(window); }
            catch (WindowOperationException failure)
            {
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
