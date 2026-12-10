using System.Text.Json;
using WinScreen.Settings;

namespace WinScreen.Link;

// Between WinScreen and its Settings program, one JSON object per line. WinScreen stays the one writer of the settings
// file: Settings sends what it changed and WinScreen applies and saves it.
internal sealed record SettingsMessage(string Kind, string? Text = null, string? Json = null, int Number = 0, bool Flag = false,
    long[]? Windows = null, string[]? List = null, int Id = 0)
{
    // Settings travel whole; their file is at most 1 MB.
    private const int LongestLine = 2 * 1024 * 1024;

    internal static string Encode(SettingsMessage message) => JsonSerializer.Serialize(message);

    internal static SettingsMessage? Decode(string? line)
    {
        if (string.IsNullOrEmpty(line) || line.Length > LongestLine) return null;
        try { return JsonSerializer.Deserialize<SettingsMessage>(line) is { Kind.Length: > 0 } message ? message : null; }
        catch (JsonException) { return null; }
    }
}

internal static class SettingsKind
{
    // From Settings.

    // The first message: WinScreen answers with Settings.
    public const string Hello = "hello";
    // Json: the whole settings as Settings has them now; Flag: they came from a file. WinScreen answers with Applied.
    public const string Apply = "apply";
    // A shortcut box is listening: WinScreen hands it its own shortcuts as CaptureKey instead of running them.
    public const string CaptureBegin = "capture.begin";
    public const string CaptureEnd = "capture.end";
    // Text: a shortcut. WinScreen answers with HotkeyFree, Flag true when no program holds it.
    public const string IsHotkeyFree = "hotkey.free?";
    // Windows: Settings' windows that are shown (dropdowns and dialogs too), lowest first, for WinScreen's top layer.
    public const string Windows = "hwnds";
    // Json: SettingsPlacement, as Settings closes.
    public const string Placement = "placement";
    public const string Closed = "closed";
    // Text: a button that runs an action of WinScreen's (SettingsAction); Json: what it needs.
    public const string Run = "run";
    // Number: the page shown, whenever it changes (a restart for a new language opens Settings on it again).
    public const string Page = "page";
    // Id: the Ask it answers; Flag: yes.
    public const string Answer = "answer";
    public const string CheckForUpdates = "update.check";
    public const string RestartToUpdate = "update.restart";
    // Json: a saved setup; Id: to answer with. WinScreen answers with Matches.
    public const string CountMatches = "rule.matches?";
    // The Settings window closed; the program goes on while an info or update window is open.
    public const string SettingsClosed = "settings.closed";
    // Id: the info window; Number: which of its buttons, from the left of those WinScreen sent.
    public const string InfoButton = "info.button";
    public const string InfoClosed = "info.closed";
    public const string UpdateAction = "update.action";
    public const string UpdateClosed = "update.closed";

    // From WinScreen.

    // Json: the settings, StartWithWindows read from Windows; Text: Capabilities' JSON; List: the commands whose shortcuts are registered.
    public const string Settings = "settings";
    // Json: HotkeyProblem list for the Apply just made; List: the commands whose shortcuts are registered.
    public const string Applied = "applied";
    // Text: the shortcut pressed while a box listens.
    public const string CaptureKey = "capture.key";
    public const string HotkeyFree = "hotkey.free";
    // Text: "light" or "dark"; Flag: high contrast.
    public const string Theme = "theme";
    // Json: the top-level settings WinScreen changed itself (AppSettings.Changes), to merge into Settings.
    public const string Changed = "changed";
    // Text: the program whose background to show on the Backgrounds page.
    public const string ShowBackground = "show.background";
    // Number: the page to show.
    public const string ShowPage = "show.page";
    // Id: to answer with; Text: the question, in the language WinScreen speaks.
    public const string Ask = "ask";
    // Comes to the front, restored if minimized; WinScreen has let it take the foreground.
    public const string Activate = "activate";
    // Settings applies a change still settling, sends Placement and Closed, and ends.
    public const string Close = "close";
    // Text: UpdateReady's state ("ready" or "").
    public const string UpdateState = "update.state";
    // Id: the CountMatches it answers; Number: the open windows that setup applies to.
    public const string Matches = "rule.matches";
    // Id: a new info window; Json: InfoContent.
    public const string ShowInfo = "show.info";
    // The update window opens, or comes forward.
    public const string UpdateShow = "update.show";
    // Text: what the update is doing; Flag: a bar is shown, Number its percent (-1 while how far is unknown).
    public const string UpdateSay = "update.say";
    // Text: what is ready; List: the button that does it.
    public const string UpdateOffer = "update.offer";
}

// What only WinScreen can tell, for the pages that depend on it.
internal sealed record SettingsCapabilities(bool EnhancedHover = false, int RefreshRate = 0, bool UpdatesConfigured = false,
    bool UpdatesInstalled = false, bool CanElevate = false, string? DefaultPictureFolder = null, bool UpdateReady = false,
    string? DefaultRecordingFolder = null, PipHoverPreferences? RecommendedHover = null);

// Facts in a window of their own (window information, What's new, a view's diagnostics). Buttons: their words, left to
// right before Close; what they do stays in WinScreen.
internal sealed record InfoContent(string Title, string Text, string[] Buttons, bool[] Enabled);

// Buttons in Settings that run something of WinScreen's.
internal static class SettingsAction
{
    public const string RestartAsAdministrator = "restartAsAdministrator";
    public const string SaveDiagnostics = "saveDiagnostics";
    public const string WhatsNew = "whatsNew";
    public const string Import = "import";
    public const string Export = "export";
    public const string OpenPictureFolder = "openPictureFolder";
}
