using WinScreen.Native;
using WinScreen.Windows;

namespace WinScreen.Anchors;

// Given whole when the set is made, so no Anchor is ever made half wired.
internal sealed record AnchorHost
{
    public Action<nint> Show { get; init; } = Bring;

    // A view or a tile stands in for the window: its Anchor says so.
    public Func<nint, bool> HasStandIn { get; init; } = _ => false;

    public Action<nint, bool>? SetOffTaskbar { get; init; }

    // Asked each time: a view closing, for one, may have put the button back.
    public Func<nint, bool>? IsOffTaskbar { get; init; }

    public Action<nint>? Created { get; init; }

    // The other copy's Anchors (the administrator helper's, or the ordinary copy's for the helper): spots taken.
    public Func<IEnumerable<Rectangle>>? Elsewhere { get; init; }

    // A view's hidden original stays hidden: only its view brings it back.
    internal static void Bring(nint window)
    {
        if (WindowInfo.IsHiddenForView(window)) return;
        if (User32.IsIconic(window)) User32.ShowWindow(window, User32.SW_RESTORE);
        User32.SetForegroundWindow(window);
    }
}
