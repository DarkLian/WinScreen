using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Windows;

namespace WinScreen.Tray;

// A window view and its window share one look, Dark or Glass, with the window's own levels and background. The window
// shows it while it is on screen, the view always. A window its view keeps hidden can't have a look of its own (both
// mark it by its alpha), so while hidden its look is the view's alone, and goes back to it when it is shown again.
public sealed partial class TrayApplication
{
    private sealed record SharedLook(bool Dark, bool Glass, Glass.ContentLevels? Levels, BackgroundChoice? Background)
    {
        internal bool Any => Dark || Glass;
    }

    // Views closing while windows are put back, or as WinScreen exits, hand nothing on.
    private int _puttingBack;

    // The view holding a window's look: the one keeping it hidden.
    private PipWindow? LookHolderOf(nint window) =>
        _pips.TryGetValue(window, out PipWindow? view) && !view.IsDisposed && view.IsHandleCreated && view.SharesWindowLook &&
        _windows.IsConcealedBy(window, view) ? view : null;

    // Where a window's look is drawn now: its view while that keeps it hidden.
    private nint EffectTarget(nint window) => LookHolderOf(window) is { } view ? view.Handle : window;

    private SharedLook LookOfWindow(nint window) => new(_looks.DarkLook(window) != Glass.EffectLook.None,
        _looks.GlassLook(window) != Glass.EffectLook.None, _content.OwnLevelsOf(window), OwnBackgroundOf(window));

    private SharedLook LookOfView(PipWindow view) => new(view.Look.Dark, view.UnderGlass, _content.OwnLevelsOf(view.Handle),
        OwnBackgroundOf(view.Handle));

    private BackgroundChoice? OwnBackgroundOf(nint window) =>
        _content.HasOwnBackground(window) ? _ownBackgrounds.GetValueOrDefault(window) : null;

    private void ToggleDarkOf(nint window)
    {
        if (LookHolderOf(window) is { } view)
        {
            bool on = !view.Look.Dark;
            if (on && view.UnderGlass) _content.TurnOff(view.Handle);
            view.SetDark(on);
            return;
        }
        _looks.ToggleDark(window);
        FollowWindowLook(window);
    }

    // Without a graphics card Glass is the window's own colour key, which a view can't show: as before, the window is
    // shown first.
    private static string? ViewGlassRefusal(PipWindow view) =>
        view.UnderGlass ? null
        : !Glass.ContentOverlay.GraphicsCardPresent ? Localization.UiText.T("errors.window.showFirst")
        : !view.CanHaveGlass ? Localization.UiText.T("errors.pip.glassNeedsCapture")
        : null;

    private bool CanToggleGlass(nint window) => LookHolderOf(window) is not { } view || ViewGlassRefusal(view) is null;

    private void ToggleGlassOf(nint window)
    {
        if (LookHolderOf(window) is { } view)
        {
            if (ViewGlassRefusal(view) is { } refused) throw new WindowOperationException(refused);
            if (!view.UnderGlass) view.SetDark(false);
            _content.Toggle(view.Handle, Glass.ContentLook.Glass);
            return;
        }
        _looks.ToggleGlass(window);
        FollowWindowLook(window);
    }

    // A window on screen changed its look (or its levels or background): its view shows the same.
    private void FollowWindowLook(nint window)
    {
        if (!_pips.TryGetValue(window, out PipWindow? view) || view.IsDisposed || !view.IsHandleCreated || !view.SharesWindowLook ||
            LookHolderOf(window) is not null) return;
        ShowOnView(view, LookOfWindow(window), exactly: true);
    }

    // exactly: the view's look goes too when the window has none.
    private void ShowOnView(PipWindow view, SharedLook look, bool exactly)
    {
        if (!look.Any && !exactly) return;
        // First: turning Glass off forgets the view's own levels and background.
        if (view.UnderGlass && !look.Glass) _content.TurnOff(view.Handle);
        _content.SetWindowLevels(view.Handle, look.Levels);
        SetWindowBackground(view.Handle, look.Background);
        if (view.Look.Dark != look.Dark) view.SetDark(look.Dark);
        else view.FollowDarkLevels();
        try
        {
            if (look.Glass && !view.UnderGlass && view.CanHaveGlass) _content.Toggle(view.Handle, Glass.ContentLook.Glass);
        }
        catch (Exception failure) when (IsExpected(failure)) { Diagnostics.Log.Swallowed(failure); }
    }

    private void GiveToWindow(nint window, SharedLook look)
    {
        if (!look.Any || !User32IsWindow(window) || _looks.LookOf(window) != Glass.EffectLook.None) return;
        try
        {
            _content.SetWindowLevels(window, look.Levels);
            if (look.Dark) _looks.ToggleDark(window);
            else _looks.ToggleGlass(window);
            if (look.Background is not null && _content.Has(window, Glass.ContentLook.Glass)) SetWindowBackground(window, look.Background);
        }
        catch (Exception failure) when (IsExpected(failure)) { Diagnostics.Log.Swallowed(failure); }
    }

    private static bool User32IsWindow(nint window) => Native.User32.IsWindow(window);

    private void FollowWindowLooks(PipWindow pip)
    {
        pip.OriginalHiding += view =>
        {
            nint window = view.SourceWindow;
            SharedLook look = LookOfWindow(window);
            // Glass without a graphics card (the window's colour key) stays on the window, as it did before views
            // shared looks.
            if (!look.Any || look.Glass && !Glass.ContentOverlay.GraphicsCardPresent) return;
            ShowOnView(view, look, exactly: false);
            try { _looks.TurnOff(window); }
            catch (Exception failure) when (IsExpected(failure)) { Diagnostics.Log.Swallowed(failure); }
            Diagnostics.Log.Event("view.tookLook", ("dark", look.Dark), ("glass", look.Glass));
        };
        pip.OriginalShown += view =>
        {
            if (_puttingBack > 0 || !view.IsHandleCreated) return;
            SharedLook look = LookOfView(view);
            if (!look.Any) return;
            nint window = view.SourceWindow;
            // Once the view's own step is over: it may be closing, and checks the window as it does.
            _toolbar.BeginInvoke(() =>
            {
                if (_puttingBack > 0 || LookHolderOf(window) is not null) return;
                GiveToWindow(window, look);
                Diagnostics.Log.Event("view.gaveLook", ("dark", look.Dark), ("glass", look.Glass));
            });
        };
    }

    // Views showing Dark, Glass is counted by its overlay.
    private bool AnyViewDark => _viewsInOrder.Any(view => !view.IsDisposed && view.Look.Dark);

    private void ViewsDarkOff()
    {
        foreach (PipWindow view in _viewsInOrder.ToArray())
            if (!view.IsDisposed && view.Look.Dark) view.SetDark(false);
    }

    // Saved as the window's own when WinScreen exits: the window comes back with it.
    private IEnumerable<(nint Window, Glass.EffectLook Look, Glass.ContentLevels? Levels, BackgroundChoice? Background)> HeldLooks()
    {
        foreach (nint window in _pips.Keys.ToArray())
            if (LookHolderOf(window) is { } view && LookOfView(view) is { Any: true } look)
                yield return (window, look.Dark ? Glass.EffectLooks.DarkKind : _looks.GlassKind(window), look.Levels, look.Background);
    }
}
