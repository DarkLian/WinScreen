using WinScreen.Settings;

namespace WinScreen.Pip;

internal enum PipHoverApp { None, Browser, Firefox, Electron, FileExplorer, Listed, Desktop }

internal static class PipHoverApps
{
    // Nothing is on until Settings has been read.
    private static volatile PipHoverPreferences _preferences = new() { ChooseForMe = false };

    internal static PipHoverPreferences Preferences
    {
        get => _preferences;
        set => _preferences = value.Validated();
    }

    internal static PipHoverApp Classify(string program, string rootClass, bool electronLayout, IEnumerable<string> listed,
        bool windowsControls = false)
    {
        // A known kind wins over its name in the list. The shell process also owns the desktop and the taskbar, and
        // only its folder windows count: its other windows are never given the helper, listed or not.
        if (Compatibility.AppProfiles.Find(program, rootClass, electronLayout, windowsControls) is { } profile &&
            (profile.Hover != PipHoverApp.None || profile.NeverHover))
            return profile.Hover;
        return listed.Contains(program, StringComparer.OrdinalIgnoreCase) ? PipHoverApp.Listed : PipHoverApp.None;
    }

    internal static bool StartsOn(PipHoverApp app, PipHoverPreferences preferences, string program = "") => app switch
    {
        PipHoverApp.None => false,
        PipHoverApp.Listed => true,
        _ when Has(preferences.Programs, program) => true,
        _ when Has(preferences.OffPrograms, program) => false,
        _ when preferences.ChooseForMe => Recommended(app),
        PipHoverApp.Browser => preferences.Browsers,
        PipHoverApp.Firefox => preferences.Firefox,
        PipHoverApp.Electron => preferences.Electron,
        PipHoverApp.FileExplorer => preferences.FileExplorer,
        _ => false,
    };

    // An app of no known kind could be a game, whose anti-cheat may take the helper for cheating. Asked once for each.
    internal static bool AsksFirst(PipHoverApp app, PipHoverPreferences preferences, string program) =>
        app == PipHoverApp.None && !Has(preferences.OffPrograms, program);

    private static bool Has(List<string> names, string program) => names.Contains(program, StringComparer.OrdinalIgnoreCase);

    internal static bool Recommended(PipHoverApp app) => Compatibility.AppProfiles.OfKind(app)?.ChosenForMe == true;

    // Under the taskbar such an original would stop drawing and taking pointer moves.
    internal static bool SideEdgeAlways(PipHoverApp app) => Compatibility.AppProfiles.OfKind(app)?.SideEdgeAlways == true;

    internal static bool ScrollsWithHover(PipHoverApp app) => Compatibility.AppProfiles.OfKind(app)?.ScrollsWithHover == true;
}
