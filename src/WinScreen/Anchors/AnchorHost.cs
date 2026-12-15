using WinScreen.Native;
using WinScreen.Settings;
using WinScreen.Windows;

namespace WinScreen.Anchors;

// Given whole when the set is made, so no Anchor is ever made half wired.
internal sealed record AnchorHost
{
    public Action<nint> Show { get; init; } = Bring;

    // A file dragged over an Anchor: to where it can be dropped. A view takes drops itself, so its original stays parked.
    public Action<nint>? ShowForDrop { get; init; }

    // A view or a tile stands in for the window: its Anchor says so.
    public Func<nint, bool> HasStandIn { get; init; } = _ => false;

    public Action<nint, bool>? SetOffTaskbar { get; init; }

    // Asked each time: a view closing, for one, may have put the button back.
    public Func<nint, bool>? IsOffTaskbar { get; init; }

    public Action<nint>? Created { get; init; }

    // A command for the window from its Anchor's menu, and whether it is on; through the app's own way of running one.
    public Action<AppCommand, nint>? Run { get; init; }
    public Func<AppCommand, nint, bool>? IsOn { get; init; }

    // The administrator helper's Anchors give way to the ordinary copy's: these are its spots and its automatic count.
    // The ordinary copy is told none, or the two would push each other back and forth.
    public Func<IEnumerable<Rectangle>>? Elsewhere { get; init; }
    public Func<int>? AutomaticElsewhere { get; init; }

    // After each arrangement: every Anchor's bounds and how many are automatic.
    public Action<IReadOnlyList<Rectangle>, int>? Arranged { get; init; }

    // A view's hidden original stays hidden: only its view brings it back.
    internal static void Bring(nint window)
    {
        if (WindowInfo.IsHiddenForView(window)) return;
        if (User32.IsIconic(window)) User32.ShowWindow(window, User32.SW_RESTORE);
        User32.SetForegroundWindow(window);
    }
}
