using static WinScreen.Localization.UiText;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace WinScreen.Settings;

public enum AppCommand
{
    TogglePin = 1,
    OpacityUp,
    OpacityDown,
    ToggleClickThrough,
    OpenPip,
    RestoreAll,
    ToggleDark,
    ToggleGlass,
    ToggleAnchor,
    ToggleDefaultOpacity,
    SaveWindowSetup,
    ToggleShrink,
    ToggleCrop,
    RestoreWindow,
    PickPipSource,
    Arrange,
    AlignTopLeft,
    AlignTop,
    AlignTopRight,
    AlignLeft,
    AlignCenter,
    AlignRight,
    AlignBottomLeft,
    AlignBottom,
    AlignBottomRight,
    MoveToNextDisplay,
    PlaceExactly,
    RestorePlacement,
    SendToBottom,
    ShowWindowInfo,
    ToggleRollUp,
    ShowWindowMenu,
    ToggleBorderless,
    ToggleBorderlessFill,
    ToggleDarkTitleBar,
    ClickThroughOffEverywhere,
    UnpinEverywhere,
    HideAnchors,
    HideToolbar,
    MinimizeToAnchor,
    KeepAreas,
    GlassLevels,
    ViewKeepHidden,
    ViewInteractive,
    ViewUseOriginal,
    ViewGoToOriginal,
    ViewMute,
    ViewFreeze,
    ViewRotateRight,
    ViewRotateLeft,
    ViewMirrorAcross,
    ViewMirrorDown,
    ViewUpright,
    ViewResetZoom,
    ViewMinimize,
    ViewCopyPicture,
    ViewFreezeCopy,
    ViewCopyText,
    ViewCover,
    ViewRecord,
    ViewSaveReplay,
    NextBackground, // No longer offered (Effect settings choose the one shown); kept so the numbers after it stay.
    PauseBackgrounds,
    EffectsOffEverywhere,
    CoverWindow,
    CoverParts,
    CoverScreen,
    PrivacyScreen,
    RemoveAllCovers,
    PauseBackground,
}

public enum ModifierKey { Alt, Win }

// The groups of Settings' Actions and shortcuts, and of the shortcut sheet, in their order.
public enum ActionGroup { Window, Place, Effects, Views, Everywhere }
public enum WindowMenuGesture { CtrlRightClick, CtrlShiftRightClick, CtrlMiddleClick }

public sealed class ScreenSpot
{
    public int X { get; set; }
    public int Y { get; set; }
}

// Click-through is left out on purpose: a window that opens unreachable is never what someone wants. Glass is kept only
// when the window had it as the setup was remembered, or the person ticked it.
public sealed class ProgramSetup
{
    public string Program { get; set; } = "";
    public string? ExecutablePath { get; set; }
    public bool Pinned { get; set; }
    public byte Alpha { get; set; } = 255;
    public bool Dark { get; set; }
    [System.Text.Json.Serialization.JsonConverter(typeof(SavedViewConverter))]
    public PipPreset? View { get; set; }
    public bool ViewKeepsUpdating { get; set; }

    // All optional: a setup saved before has none of them, and older versions ignore these fields.

    public string? TitleContains { get; set; }
    public string? WindowClass { get; set; }
    public Windows.WindowPlace? Place { get; set; }
    public string? Display { get; set; }
    public bool Borderless { get; set; }
    public bool Anchor { get; set; }
    // Where the person put the window's Anchor, when they had dragged it there as the setup was remembered.
    public ScreenSpot? AnchorAt { get; set; }
    public bool NoToolbar { get; set; }
    public bool ToolbarByPosition { get; set; }
    public bool EveryTime { get; set; }
    public bool Off { get; set; }
    public bool Glass { get; set; }

    public bool ChangesAnything => Pinned || Alpha < 255 || Dark || Glass || View is not null || Place is not null ||
                                   !string.IsNullOrEmpty(Display) || Borderless || Anchor || NoToolbar || ToolbarByPosition;

    internal bool Narrowed => !string.IsNullOrEmpty(TitleContains) || !string.IsNullOrEmpty(WindowClass);

    internal bool MatchesWindow(string title, string windowClass) =>
        (string.IsNullOrEmpty(WindowClass) || windowClass == WindowClass) &&
        (string.IsNullOrEmpty(TitleContains) || TitleMatches(title, TitleContains));

    internal static bool TitleMatches(string title, string pattern)
    {
        string[] parts = pattern.Split('*', StringSplitOptions.RemoveEmptyEntries);
        int at = 0;
        foreach (string part in parts)
        {
            int found = title.IndexOf(part, at, StringComparison.CurrentCultureIgnoreCase);
            if (found < 0) return false;
            at = found + part.Length;
        }
        return true;
    }

    internal static ProgramSetup? Choose(IEnumerable<ProgramSetup> rules, string program, string path, string title, string windowClass)
    {
        ProgramSetup[] on = rules.Where(rule => !rule.Off && rule.MatchesWindow(title, windowClass)).ToArray();
        IEnumerable<ProgramSetup> byPath = on.Where(rule => !string.IsNullOrEmpty(rule.ExecutablePath) &&
            string.Equals(rule.ExecutablePath, path, StringComparison.OrdinalIgnoreCase));
        IEnumerable<ProgramSetup> byName = on.Where(rule => string.IsNullOrEmpty(rule.ExecutablePath) &&
            string.Equals(rule.Program, program, StringComparison.OrdinalIgnoreCase));
        return byPath.OrderByDescending(rule => rule.Narrowed).FirstOrDefault()
               ?? byName.OrderByDescending(rule => rule.Narrowed).FirstOrDefault();
    }

    internal string Key => string.IsNullOrEmpty(ExecutablePath) ? Program : ExecutablePath;

    public override string ToString()
    {
        var parts = new List<string>();
        if (Pinned)
            parts.Add(T("setups.pinned"));
        if (Alpha < 255)
            parts.Add(string.Format(T("window.opacity.percent"), Windows.WindowOpacity.PercentOf(Alpha)));
        if (Dark)
            parts.Add(T("setups.dark"));
        if (Glass)
            parts.Add(T("setups.glass"));
        if (View is not null)
            parts.Add(T("setups.view"));
        if (Place is not null || !string.IsNullOrEmpty(Display))
            parts.Add(T("setups.placed"));
        if (Borderless)
            parts.Add(T("setups.borderless"));
        if (Anchor)
            parts.Add(T("setups.anchor"));
        if (NoToolbar)
            parts.Add(T("setups.noToolbar"));
        if (ToolbarByPosition)
            parts.Add(T("setups.toolbarByPosition"));
        if (EveryTime)
            parts.Add(T("setups.everyTime"));
        if (Off)
            parts.Add(T("setups.off"));
        if (!string.IsNullOrEmpty(TitleContains))
            parts.Insert(0, string.Format(T("setups.forTitle"), TitleContains));
        string location = string.IsNullOrWhiteSpace(ExecutablePath) ? "" : $" ({ExecutablePath})";
        return $"{Program}: {string.Join(", ", parts)}{location}";
    }
}

public sealed record SettingsPlacement(int X, int Y, int Width, int Height, bool Maximized)
{
    public Rectangle Bounds => new(X, Y, Width, Height);

    internal SettingsPlacement? OnScreen(IEnumerable<Rectangle> workingAreas)
    {
        if (Width < 200 || Height < 150) return null;
        var title = new Rectangle(X + 40, Y, Math.Max(1, Width - 80), 30);
        return workingAreas.Any(area => area.IntersectsWith(title)) ? this : null;
    }
}

public sealed record HotkeyProblem(AppCommand Command, string Message);

public static class CommandCatalog
{
    public static readonly AppCommand[] Ordered =
    [
        AppCommand.TogglePin, AppCommand.OpacityDown, AppCommand.ToggleDefaultOpacity, AppCommand.OpacityUp,
        AppCommand.ToggleClickThrough, AppCommand.OpenPip, AppCommand.ToggleAnchor, AppCommand.ToggleDark,
        AppCommand.ToggleGlass, AppCommand.ToggleShrink, AppCommand.ToggleCrop, AppCommand.Arrange, AppCommand.SaveWindowSetup,
        AppCommand.RestoreWindow, AppCommand.RestoreAll,
    ];

    // Every button the toolbar can have, in its order, which is the window menu's order too. All start on. A saved bar
    // is put in this order when it loads.
    public static readonly AppCommand[] ToolbarButtons =
    [
        AppCommand.TogglePin, AppCommand.ToggleDefaultOpacity, AppCommand.ToggleClickThrough,
        AppCommand.OpenPip, AppCommand.ToggleAnchor, AppCommand.MinimizeToAnchor,
        AppCommand.ToggleGlass, AppCommand.ToggleDark, AppCommand.CoverWindow,
        AppCommand.GlassLevels, AppCommand.KeepAreas, AppCommand.CoverParts, AppCommand.ToggleShrink, AppCommand.ToggleCrop,
        AppCommand.ToggleDarkTitleBar, AppCommand.Arrange, AppCommand.ToggleBorderless, AppCommand.ToggleBorderlessFill,
        AppCommand.SaveWindowSetup, AppCommand.RestoreWindow, AppCommand.ShowWindowMenu,
    ];

    // On the bar, default opacity's button opens the slider with default opacity under it.
    public static string ButtonName(AppCommand command) =>
        command == AppCommand.ToggleDefaultOpacity ? T("pip.opacity") : Name(command);

    public static bool OpensMenuOnToolbar(AppCommand command) =>
        command is AppCommand.ToggleDefaultOpacity or AppCommand.Arrange or AppCommand.ShowWindowMenu;

    // Every button there was before format 4; a saved bar is compared with it, so it stays as it was.
    private static readonly AppCommand[] FirstToolbarButtons =
    [
        AppCommand.TogglePin, AppCommand.OpacityDown, AppCommand.ToggleDefaultOpacity, AppCommand.OpacityUp,
        AppCommand.ToggleClickThrough, AppCommand.OpenPip, AppCommand.ToggleAnchor, AppCommand.ToggleDark, AppCommand.ToggleGlass,
        AppCommand.ToggleShrink, AppCommand.ToggleCrop, AppCommand.Arrange, AppCommand.SaveWindowSetup, AppCommand.RestoreWindow,
        AppCommand.ShowWindowMenu,
    ];

    internal static bool HadEveryFirstButton(IReadOnlySet<AppCommand> bar) => FirstToolbarButtons.All(bar.Contains);

    // Buttons since format 4; a bar that had every button before gets them once.
    internal static readonly AppCommand[] AddedToolbarButtons =
    [
        AppCommand.MinimizeToAnchor, AppCommand.GlassLevels, AppCommand.KeepAreas, AppCommand.ToggleDarkTitleBar,
        AppCommand.ToggleBorderless, AppCommand.ToggleBorderlessFill,
    ];

    // Buttons since format 8, the same way: a bar with every button there was before them gets them once.
    internal static readonly AppCommand[] CoverToolbarButtons = [AppCommand.CoverWindow, AppCommand.CoverParts];

    // Before Extra, which includes them. Each acts on the view in front, or on the view of the window in front. In the
    // view menu's order (PipWindow.BuildMenu), which Settings' Actions and shortcuts follows.
    public static readonly AppCommand[] View =
    [
        AppCommand.ViewInteractive, AppCommand.ViewKeepHidden, AppCommand.ViewGoToOriginal, AppCommand.ViewUseOriginal,
        AppCommand.ViewMute, AppCommand.ViewCopyPicture, AppCommand.ViewFreeze, AppCommand.ViewFreezeCopy,
        AppCommand.ViewRotateRight, AppCommand.ViewRotateLeft, AppCommand.ViewMirrorAcross, AppCommand.ViewMirrorDown,
        AppCommand.ViewUpright, AppCommand.ViewResetZoom, AppCommand.ViewCopyText, AppCommand.ViewRecord,
        AppCommand.ViewSaveReplay, AppCommand.ViewCover, AppCommand.ViewMinimize,
    ];

    public static bool ForView(AppCommand command) => View.Contains(command);

    public static readonly AppCommand[] Extra =
    [
        AppCommand.PickPipSource, AppCommand.AlignTopLeft, AppCommand.AlignTop, AppCommand.AlignTopRight,
        AppCommand.AlignLeft, AppCommand.AlignCenter, AppCommand.AlignRight, AppCommand.AlignBottomLeft,
        AppCommand.AlignBottom, AppCommand.AlignBottomRight, AppCommand.MoveToNextDisplay, AppCommand.PlaceExactly,
        AppCommand.RestorePlacement, AppCommand.SendToBottom, AppCommand.ShowWindowInfo, AppCommand.ToggleRollUp,
        AppCommand.ShowWindowMenu, AppCommand.ToggleBorderless, AppCommand.ToggleBorderlessFill, AppCommand.ToggleDarkTitleBar,
        AppCommand.MinimizeToAnchor, AppCommand.KeepAreas, AppCommand.GlassLevels, AppCommand.PauseBackground,
        AppCommand.CoverWindow, AppCommand.CoverParts, AppCommand.CoverScreen, AppCommand.PrivacyScreen, .. View,
    ];

    public static readonly AppCommand[] Everywhere =
    [
        AppCommand.ClickThroughOffEverywhere, AppCommand.UnpinEverywhere, AppCommand.EffectsOffEverywhere, AppCommand.RemoveAllCovers,
        AppCommand.HideAnchors, AppCommand.HideToolbar, AppCommand.PauseBackgrounds,
    ];

    // On the screen, not a window: the tray menu has them under New view.
    public static readonly AppCommand[] Screen = [AppCommand.CoverScreen, AppCommand.PrivacyScreen];

    public static bool ForAllWindows(AppCommand command) =>
        command is AppCommand.RestoreAll or AppCommand.PickPipSource || Everywhere.Contains(command) || Screen.Contains(command);

    public static readonly AppCommand?[] ArrangeMenu =
    [
        AppCommand.AlignTopLeft, AppCommand.AlignTop, AppCommand.AlignTopRight, AppCommand.AlignLeft,
        AppCommand.AlignCenter, AppCommand.AlignRight, AppCommand.AlignBottomLeft, AppCommand.AlignBottom,
        AppCommand.AlignBottomRight, null, AppCommand.MoveToNextDisplay, AppCommand.PlaceExactly,
        AppCommand.RestorePlacement, null, AppCommand.ToggleBorderless, AppCommand.ToggleBorderlessFill, null,
        AppCommand.ToggleRollUp, AppCommand.SendToBottom,
    ];

    public static Windows.WindowPlace? PlaceOf(AppCommand command) =>
        command is >= AppCommand.AlignTopLeft and <= AppCommand.AlignBottomRight
            ? (Windows.WindowPlace)(command - AppCommand.AlignTopLeft)
            : null;

    public static IEnumerable<AppCommand> All => Ordered.Concat(Extra).Concat(Everywhere);

    // No longer offered anywhere; kept in AppCommand for the numbers.
    public static readonly AppCommand[] Retired = [AppCommand.NextBackground];

    public static ActionGroup GroupOf(AppCommand command) => command switch
    {
        AppCommand.OpenPip or AppCommand.PickPipSource => ActionGroup.Views,
        _ when ForView(command) => ActionGroup.Views,
        AppCommand.RestoreAll => ActionGroup.Everywhere,
        _ when Everywhere.Contains(command) || Screen.Contains(command) => ActionGroup.Everywhere,
        AppCommand.ToggleDark or AppCommand.ToggleGlass or AppCommand.GlassLevels or AppCommand.PauseBackground or AppCommand.KeepAreas or
            AppCommand.CoverWindow or AppCommand.CoverParts or
            AppCommand.ToggleShrink or AppCommand.ToggleCrop or AppCommand.ToggleDarkTitleBar => ActionGroup.Effects,
        AppCommand.Arrange or AppCommand.MoveToNextDisplay or AppCommand.PlaceExactly or AppCommand.RestorePlacement or
            AppCommand.SendToBottom or AppCommand.ToggleRollUp or AppCommand.ToggleBorderless or AppCommand.ToggleBorderlessFill => ActionGroup.Place,
        _ when PlaceOf(command) is not null => ActionGroup.Place,
        _ => ActionGroup.Window,
    };

    public static string GroupName(ActionGroup group) => group switch
    {
        ActionGroup.Window => T("actions.group.window"),
        ActionGroup.Place => T("actions.group.place"),
        ActionGroup.Effects => T("actions.group.effects"),
        ActionGroup.Views => T("actions.group.views"),
        _ => T("actions.group.everywhere"),
    };

    // What a window's menu has (WindowMenuBuilder.Populate); a test builds the menu to keep the two the same.
    public static bool InWindowMenu(AppCommand command) =>
        command == AppCommand.OpenPip ||
        GroupOf(command) is not (ActionGroup.Views or ActionGroup.Everywhere) && command != AppCommand.ShowWindowMenu;

    public static bool InTrayMenu(AppCommand command) =>
        command is AppCommand.RestoreAll or AppCommand.PickPipSource || Everywhere.Contains(command) || Screen.Contains(command);

    public static bool EndsGroup(AppCommand command) =>
        command is AppCommand.ToggleClickThrough or AppCommand.MinimizeToAnchor or AppCommand.ToggleDarkTitleBar or
            AppCommand.ToggleBorderlessFill or AppCommand.RestoreWindow;

    public static string Name(AppCommand command) => command switch
    {
        AppCommand.TogglePin => T("window.pin"),
        AppCommand.OpacityDown => T("window.opacity.decrease"),
        AppCommand.ToggleDefaultOpacity => T("window.opacity.toggleDefault"),
        AppCommand.OpacityUp => T("window.opacity.increase"),
        AppCommand.ToggleClickThrough => T("window.clickThrough"),
        AppCommand.OpenPip => T("pip.open"),
        AppCommand.ToggleAnchor => T("anchor.toggle"),
        AppCommand.ToggleDark => T("window.dark"),
        AppCommand.ToggleGlass => T("window.glass"),
        AppCommand.ToggleShrink => T("window.shrink"),
        AppCommand.ToggleCrop => T("window.crop"),
        AppCommand.SaveWindowSetup => T("setups.remember"),
        AppCommand.RestoreWindow => T("window.restore"),
        AppCommand.RestoreAll => T("window.restoreAll"),
        AppCommand.PickPipSource => T("pip.chooseSource"),
        AppCommand.Arrange => T("window.arrange"),
        AppCommand.AlignTopLeft => T("placement.topLeft"),
        AppCommand.AlignTop => T("placement.top"),
        AppCommand.AlignTopRight => T("placement.topRight"),
        AppCommand.AlignLeft => T("placement.left"),
        AppCommand.AlignCenter => T("placement.center"),
        AppCommand.AlignRight => T("placement.right"),
        AppCommand.AlignBottomLeft => T("placement.bottomLeft"),
        AppCommand.AlignBottom => T("placement.bottom"),
        AppCommand.AlignBottomRight => T("placement.bottomRight"),
        AppCommand.MoveToNextDisplay => T("placement.nextDisplay"),
        AppCommand.PlaceExactly => T("placement.exact"),
        AppCommand.RestorePlacement => T("placement.restore"),
        AppCommand.SendToBottom => T("window.sendToBottom"),
        AppCommand.ShowWindowInfo => T("window.info"),
        AppCommand.ToggleRollUp => T("window.rollUp"),
        AppCommand.ShowWindowMenu => T("window.menu"),
        AppCommand.ToggleBorderless => T("window.borderless"),
        AppCommand.ToggleBorderlessFill => T("window.fillDisplay"),
        AppCommand.ToggleDarkTitleBar => T("window.darkTitleBar"),
        AppCommand.ClickThroughOffEverywhere => T("everywhere.clickThroughOff"),
        AppCommand.UnpinEverywhere => T("everywhere.unpin"),
        AppCommand.HideAnchors => T("everywhere.anchors"),
        AppCommand.HideToolbar => T("everywhere.toolbar"),
        AppCommand.MinimizeToAnchor => T("anchor.minimize"),
        AppCommand.KeepAreas => T("window.keepAreas"),
        AppCommand.GlassLevels => T("window.glassLevels"),
        AppCommand.PauseBackground => T("window.pauseBackground"),
        AppCommand.PauseBackgrounds => T("everywhere.pauseBackgrounds"),
        AppCommand.EffectsOffEverywhere => T("everywhere.effectsOff"),
        AppCommand.CoverWindow => T("window.cover"),
        AppCommand.CoverParts => T("window.coverParts"),
        AppCommand.CoverScreen => T("covers.screen"),
        AppCommand.PrivacyScreen => T("covers.privacy"),
        AppCommand.RemoveAllCovers => T("everywhere.removeCovers"),
        AppCommand.ViewKeepHidden => T("view.command.keepHidden"),
        AppCommand.ViewInteractive => T("view.command.interactive"),
        AppCommand.ViewUseOriginal => T("view.command.useOriginal"),
        AppCommand.ViewGoToOriginal => T("view.command.goToOriginal"),
        AppCommand.ViewMute => T("menu.original.mute"),
        AppCommand.ViewFreeze => T("view.command.freeze"),
        AppCommand.ViewRotateRight => T("view.command.rotateRight"),
        AppCommand.ViewRotateLeft => T("view.command.rotateLeft"),
        AppCommand.ViewMirrorAcross => T("view.command.mirrorAcross"),
        AppCommand.ViewMirrorDown => T("view.command.mirrorDown"),
        AppCommand.ViewUpright => T("view.command.upright"),
        AppCommand.ViewResetZoom => T("view.command.resetZoom"),
        AppCommand.ViewMinimize => T("view.command.minimize"),
        AppCommand.ViewCopyPicture => T("view.command.copyPicture"),
        AppCommand.ViewFreezeCopy => T("view.command.freezeCopy"),
        AppCommand.ViewCopyText => T("view.command.copyText"),
        AppCommand.ViewCover => T("view.command.cover"),
        AppCommand.ViewRecord => T("view.command.record"),
        AppCommand.ViewSaveReplay => T("view.command.saveReplay"),
        _ => command.ToString(),
    };
}

public enum UpdateMode { Off = 0, TellMe = 1, Install = 2 }

public enum NotificationMode { All = 0, Problems = 1, Off = 2 }

public sealed class AppSettings
{
    public const int LowestOpacityPercent = 0;
    public const int HighestOpacityPercent = 100;

    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };

    // Raise it only together with a new step in Migrations.
    public const int CurrentSchemaVersion = 8;

    // Step n turns format n into n + 1, on the file's JSON alone. Files from before the format was numbered are 0.
    internal static readonly Action<JsonObject>[] Migrations =
    [
        OfferWindowMenuButton, // 0 → 1
        ChooseUpdates, // 1 → 2
        DropFirstSuggestions, // 2 → 3
        AddToolbarButtons, // 3 → 4
        ChooseNotifications, // 4 → 5
        ShadowFromSwitch, // 5 → 6
        ScrollWithoutSwitch, // 6 → 7
        AddCoverButtons, // 7 → 8
    ];

    // The first versions filled both lists with sample programs nobody chose.
    private static readonly string[] FirstExcluded = ["csgo", "cs2", "valorant", "eldenring"];
    private static readonly string[] FirstGestureExclusions = ["blender", "maya", "3dsmax", "Photoshop", "krita", "gimp"];

    private static void DropFirstSuggestions(JsonObject root)
    {
        Drop(nameof(ExcludedPrograms), FirstExcluded);
        Drop(nameof(ModifierExclusions), FirstGestureExclusions);

        void Drop(string list, string[] names)
        {
            if (root[list] is not JsonArray programs) return;
            foreach (JsonNode? program in programs.ToArray())
                if (program is JsonValue value && value.TryGetValue(out string? name) &&
                    names.Contains(name, StringComparer.OrdinalIgnoreCase))
                    programs.Remove(program);
        }
    }

    // Every button of format 7, frozen here: a button added later mustn't stop this step.
    private static readonly AppCommand[] SeventhToolbarButtons =
    [
        AppCommand.TogglePin, AppCommand.ToggleDefaultOpacity, AppCommand.ToggleClickThrough, AppCommand.OpenPip, AppCommand.ToggleAnchor,
        AppCommand.MinimizeToAnchor, AppCommand.ToggleGlass, AppCommand.ToggleDark, AppCommand.ToggleBorderless, AppCommand.ToggleBorderlessFill,
        AppCommand.GlassLevels, AppCommand.KeepAreas, AppCommand.ToggleShrink, AppCommand.ToggleCrop, AppCommand.ToggleDarkTitleBar,
        AppCommand.Arrange, AppCommand.SaveWindowSetup, AppCommand.RestoreWindow, AppCommand.ShowWindowMenu,
    ];

    private static void AddCoverButtons(JsonObject root) => AddButtons(root, SeventhToolbarButtons, CommandCatalog.CoverToolbarButtons);

    // Only a bar nobody took a button off: someone who chose a short one keeps it.
    private static void AddButtons(JsonObject root, AppCommand[] before, AppCommand[] added)
    {
        if (root[nameof(Toolbar)] is not JsonObject toolbar || toolbar[nameof(ToolbarPreferences.Buttons)] is not JsonArray buttons) return;
        HashSet<AppCommand> shown = ButtonsOf(buttons);
        if (!before.All(shown.Contains)) return;
        foreach (AppCommand button in added.Where(button => !shown.Contains(button))) buttons.Add(button.ToString());
    }

    private static HashSet<AppCommand> ButtonsOf(JsonArray buttons)
    {
        var shown = new HashSet<AppCommand>();
        foreach (JsonNode? button in buttons)
        {
            if (button is not JsonValue value) continue;
            if (value.TryGetValue(out string? name) && Enum.TryParse(name, true, out AppCommand named)) shown.Add(named);
            else if (value.TryGetValue(out JsonElement element) && element.ValueKind == JsonValueKind.String &&
                     Enum.TryParse(element.GetString(), true, out AppCommand read)) shown.Add(read);
            else if (value.TryGetValue(out JsonElement number) && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out int known))
                shown.Add((AppCommand)known);
        }
        return shown;
    }

    // Only a bar nobody took a button off: someone who chose a short one keeps it.
    private static void AddToolbarButtons(JsonObject root)
    {
        if (root[nameof(Toolbar)] is not JsonObject toolbar || toolbar[nameof(ToolbarPreferences.Buttons)] is not JsonArray buttons) return;
        HashSet<AppCommand> shown = ButtonsOf(buttons);
        if (!CommandCatalog.HadEveryFirstButton(shown)) return;
        foreach (AppCommand added in CommandCatalog.AddedToolbarButtons.Where(added => !shown.Contains(added))) buttons.Add(added.ToString());
    }

    private static void ChooseNotifications(JsonObject root)
    {
        if (root.ContainsKey(nameof(Notifications))) return;
        bool all = root[nameof(ShowNotifications)] is not JsonValue value || !value.TryGetValue(out bool on) || on;
        root[nameof(Notifications)] = (int)(all ? NotificationMode.All : NotificationMode.Problems);
    }

    // Glass's text shadow was on or off; it has a strength now, and off is none. Every app's, each app's own and each
    // background's own levels had it.
    private static void ShadowFromSwitch(JsonNode? node)
    {
        if (node is JsonArray list)
            foreach (JsonNode? item in list) ShadowFromSwitch(item);
        if (node is not JsonObject levels) return;
        if (levels[nameof(EffectPreferences.TextShadow)] is JsonValue value && value.TryGetValue(out bool on) && !on &&
            !levels.ContainsKey(nameof(EffectPreferences.ShadowPercent)))
            levels[nameof(EffectPreferences.ShadowPercent)] = 0;
        foreach (KeyValuePair<string, JsonNode?> part in levels.ToArray()) ShadowFromSwitch(part.Value);
    }

    // Middle-click scrolling couldn't be chosen while the old switch for experimental features was off: not a choice,
    // so it takes the default.
    private static void ScrollWithoutSwitch(JsonObject root)
    {
        if (root["ExperimentalFeatures"] is not JsonValue value || !value.TryGetValue(out bool on) || !on)
            root.Remove(nameof(PipMiddleClickScroll));
    }

    private static void ChooseUpdates(JsonObject root)
    {
        if (root.ContainsKey(nameof(Updates))) return;
        bool automatic = root[nameof(AutomaticUpdates)] is JsonValue value && value.TryGetValue(out bool on) && on;
        root[nameof(Updates)] = (int)(automatic ? UpdateMode.Install : UpdateMode.Off);
    }

    // Once: after that, taking it off stays off.
    private static void OfferWindowMenuButton(JsonObject root)
    {
        if (root[nameof(Toolbar)] is not JsonObject toolbar || toolbar.ContainsKey(nameof(ToolbarPreferences.WindowMenuOffered)))
            return;
        if (toolbar[nameof(ToolbarPreferences.Buttons)] is JsonArray buttons)
            buttons.Add(nameof(AppCommand.ShowWindowMenu));
        toolbar[nameof(ToolbarPreferences.WindowMenuOffered)] = true;
    }

    private static int SchemaVersionOf(JsonObject root) =>
        root[nameof(SchemaVersion)] is JsonValue value && value.TryGetValue(out JsonElement element) &&
        element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out int version) && version > 0 ? version : 0;

    // Read as they are, one unknown command name would make the whole file unreadable and every setting go back to its
    // default. Hotkeys are the only place a saved choice is a key.
    private static int DropUnknownKeys(JsonObject root)
    {
        if (root[nameof(Hotkeys)] is not JsonObject hotkeys) return 0;
        // Names only: a number or a list of names ("A, B") would parse, as some other command.
        string[] unknown = hotkeys.Select(pair => pair.Key)
            .Where(name => !Enum.GetNames<AppCommand>().Contains(name, StringComparer.OrdinalIgnoreCase)).ToArray();
        foreach (string name in unknown) hotkeys.Remove(name);
        return unknown.Length;
    }

    // Through a JsonDocument so a name given twice keeps the last value, as reading straight into the settings does; a
    // parsed JsonObject throws instead.
    private static JsonObject ReadObject(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.ValueKind == JsonValueKind.Object
            ? (JsonObject)ToNode(document.RootElement)!
            : throw new JsonException("Settings must be an object.");

        static JsonNode? ToNode(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    var node = new JsonObject();
                    foreach (JsonProperty property in element.EnumerateObject()) node[property.Name] = ToNode(property.Value);
                    return node;
                case JsonValueKind.Array:
                    var array = new JsonArray();
                    foreach (JsonElement item in element.EnumerateArray()) array.Add(ToNode(item));
                    return array;
                case JsonValueKind.Null:
                    return null;
                default:
                    return JsonValue.Create(element.Clone());
            }
        }
    }

    public Dictionary<AppCommand, string> Hotkeys { get; set; } = new()
    {
        [AppCommand.TogglePin] = "Ctrl+Alt+T",
        [AppCommand.OpacityUp] = "Ctrl+Alt+Up",
        [AppCommand.OpacityDown] = "Ctrl+Alt+Down",
        [AppCommand.ToggleClickThrough] = "Ctrl+Alt+C",
        [AppCommand.OpenPip] = "Ctrl+Alt+P",
        [AppCommand.RestoreAll] = "Ctrl+Alt+R",
        [AppCommand.ToggleDark] = "Ctrl+Alt+D",
        [AppCommand.ToggleGlass] = "Ctrl+Alt+G",
        [AppCommand.ToggleAnchor] = "Ctrl+Alt+A",
        [AppCommand.ToggleDefaultOpacity] = "Ctrl+Alt+O",
        [AppCommand.SaveWindowSetup] = "Ctrl+Alt+Shift+S",
        [AppCommand.ToggleShrink] = "Ctrl+Alt+W",
        [AppCommand.ToggleCrop] = "Ctrl+Alt+X",
        [AppCommand.RestoreWindow] = "Ctrl+Alt+U",
    };

    public List<string> ExcludedPrograms { get; set; } = [];

    public List<string> IncludedPrograms { get; set; } = [];

    public List<ProgramSetup> SavedSetups { get; set; } = [];

    public bool ShowToolbar { get; set; } = true;
    public bool ShortcutSheet { get; set; } = true;
    public NotificationMode Notifications { get; set; } = NotificationMode.Problems;
    public bool MenuTransparency { get; set; } = true;
    public UpdateMode Updates { get; set; }

    public string? LastSeenVersion { get; set; }

    // Written for copies from before the three update choices, which know only this switch; read only from an older
    // file (ChooseUpdates).
    public bool AutomaticUpdates => Updates == UpdateMode.Install;

    // The same for the switch before the three notification choices (ChooseNotifications).
    public bool ShowNotifications => Notifications == NotificationMode.All;
    public string Language { get; set; } = "system";

    public string Theme { get; set; } = "system";
    public bool PauseInFullScreen { get; set; }
    public bool PausePinWhenMaximized { get; set; }
    public bool OpaqueOnHover { get; set; }
    public bool HighlightPinned { get; set; }
    public bool PipAutoMove { get; set; }
    public bool PipMiddleClickScroll { get; set; } = true;

    public bool ModifierDrag { get; set; } = true;

    public ModifierKey ModifierKey { get; set; }

    public bool SnapWhileDragging { get; set; } = true;

    public bool WindowMenu { get; set; } = true;
    public WindowMenuGesture WindowMenuGesture { get; set; }
    public List<string> WindowMenuExclusions { get; set; } = [];

    public List<string> ModifierExclusions { get; set; } = [];

    [JsonConverter(typeof(PipPreferencesConverter))]
    public PipPreferences Pip { get; set; } = new();
    [JsonConverter(typeof(PipPresetListConverter))]
    public List<PipPreset> PipPresets { get; set; } = [];
    [JsonConverter(typeof(PipBookmarkListConverter))]
    public List<PipSourceBookmark> PipBookmarks { get; set; } = [];
    public bool? StartWithWindows { get; set; }

    public bool RunAsAdministrator { get; set; }

    // JSON only, no Settings control: false keeps the one elevated copy instead of the helper.
    public bool AdministratorHelper { get; set; } = true;

    public SettingsPlacement? SettingsWindowPlacement { get; set; }

    public bool WelcomeShown { get; set; }

    public int DefaultOpacityPercent { get; set; } = 80;
    public bool OpacityWheel { get; set; } = true;

    public bool HideCaptureBorder { get; set; } = true;
    public bool DetectAlreadyDark { get; set; } = true;
    public bool StopEffectsWithoutClicks { get; set; }
    // After an exit or an update, the windows that had Dark or Glass get it back, with their own levels and background.
    public bool BringBackEffects { get; set; } = true;
    // Dark mode goes while Windows is light and comes back when it turns dark; saved setups turn it on only while dark.
    public bool DarkFollowsWindows { get; set; }
    public PinBorderPreferences PinBorder { get; set; } = new();
    public PipViewPreferences PipViews { get; set; } = new();
    public PipHoverPreferences PipHover { get; set; } = new();

    public List<string> PipOriginalPrograms { get; set; } = [];
    public ToolbarPreferences Toolbar { get; set; } = new();
    public AnchorPreferences Anchors { get; set; } = new();
    public EffectPreferences Effects { get; set; } = new();
    public BackgroundPreferences Backgrounds { get; set; } = new();
    public KeptAreaPreferences KeptAreas { get; set; } = new();
    // The parts of an app's windows its covers blur; an app with none has its whole window covered.
    public KeptAreaPreferences CoveredAreas { get; set; } = new();

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    [JsonIgnore]
    internal bool Imported { get; set; }

    [JsonIgnore]
    public byte DefaultAlpha =>
        (byte)Math.Round(Math.Clamp(DefaultOpacityPercent, LowestOpacityPercent, HighestOpacityPercent) * 255 / 100.0);

    public bool Allows(string program) =>
        !ExcludedPrograms.Contains(program, StringComparer.OrdinalIgnoreCase) &&
        (IncludedPrograms.Count == 0 || IncludedPrograms.Contains(program, StringComparer.OrdinalIgnoreCase));

    public ProgramSetup? SetupFor(string program)
    {
        return SavedSetups.Find(setup => string.Equals(setup.Program, program, StringComparison.OrdinalIgnoreCase));
    }

    // The elevated helper hands over only the settings it changed, so it can't put back what the ordinary copy changed
    // meanwhile. Whole top-level settings: a list or group changed in both still goes to the later one.
    internal static string Changes(string before, string after)
    {
        JsonObject old = ReadObject(before), now = ReadObject(after), changed = [];
        foreach ((string name, JsonNode? value) in now)
            if (!old.TryGetPropertyValue(name, out JsonNode? was) || !JsonNode.DeepEquals(was, value))
                changed[name] = value?.DeepClone();
        return changed.ToJsonString();
    }

    internal static string WithChanges(string current, string changes)
    {
        JsonObject merged = ReadObject(current);
        foreach ((string name, JsonNode? value) in ReadObject(changes))
            merged[name] = value?.DeepClone();
        return merged.ToJsonString();
    }

    public AppSettings Clone() => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this))!;

    public void CopyFrom(AppSettings settings)
    {
        var copy = settings.Clone();
        foreach (var property in typeof(AppSettings).GetProperties().Where(property => property.CanWrite))
            property.SetValue(this, property.GetValue(copy));
    }

    // keepDamaged: a damaged file is copied aside and older copies pruned. Never in a copy running as administrator: the
    // folder is the person's, and its programs could point those copies and deletes elsewhere with links.
    public static AppSettings Load(string path, bool keepDamaged = true)
    {
        var defaults = new AppSettings();
        if (!File.Exists(path))
            return defaults;
        defaults.Pip.Backend = PipBackendPreference.Dwm;

        try
        {
            if (new FileInfo(path).Length > 1024 * 1024)
                throw new JsonException("Settings file is too large.");
            string json = File.ReadAllText(path);
            return Parse(json, () => { if (keepDamaged) BackupInvalid(path); });
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            if (keepDamaged) BackupInvalid(path);
            return defaults;
        }
    }

    internal static AppSettings Parse(string json, Action? invalid = null)
    {
        var defaults = new AppSettings();
        JsonObject root = ReadObject(json);
        for (int step = SchemaVersionOf(root); step < Migrations.Length; step++)
            Migrations[step](root);
        root.Remove(nameof(SchemaVersion)); // An unreadable number mustn't cost the rest of the file.
        if (DropUnknownKeys(root) is var dropped and > 0)
            Diagnostics.Log.Event("settings.unknownDropped", ("count", dropped));
        AppSettings loaded = root.Deserialize<AppSettings>() ?? throw new JsonException("Missing settings.");
        // Written back in this version's format; a newer file is kept aside first (Save).
        loaded.SchemaVersion = CurrentSchemaVersion;
        // Existing installations keep compositor-managed PiP until the person selects capture.
        loaded.Pip = root[nameof(Pip)] is JsonObject
            ? (loaded.Pip ?? new PipPreferences()).Validated()
            : new PipPreferences { Backend = PipBackendPreference.Dwm };
        if (loaded.Hotkeys is null || loaded.ExcludedPrograms is null || loaded.IncludedPrograms is null ||
            loaded.SavedSetups is null || loaded.SavedSetups.Any(value => value is null) ||
            loaded.Hotkeys.Any(pair => pair.Value is null))
        {
            invalid?.Invoke();
        }

        loaded.PipPresets ??= [];
        loaded.PipBookmarks ??= [];
        loaded.PinBorder = (loaded.PinBorder ?? new()).Validated();
        loaded.PipViews = (loaded.PipViews ?? new()).Validated();
        loaded.PipHover = (loaded.PipHover ?? new()).Validated();
        loaded.PipOriginalPrograms = (loaded.PipOriginalPrograms ?? []).Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        loaded.Toolbar = (loaded.Toolbar ?? new()).Validated();
        loaded.Anchors = (loaded.Anchors ?? new()).Validated();
        loaded.Effects = (loaded.Effects ?? new()).Validated();
        loaded.Backgrounds = (loaded.Backgrounds ?? new()).Validated();
        loaded.KeptAreas = (loaded.KeptAreas ?? new()).Validated();
        loaded.CoveredAreas = (loaded.CoveredAreas ?? new()).Validated();
        loaded.ModifierExclusions = (loaded.ModifierExclusions ?? defaults.ModifierExclusions)
            .Where(value => !string.IsNullOrWhiteSpace(value)).ToList();
        loaded.ModifierKey = Enum.IsDefined(loaded.ModifierKey) ? loaded.ModifierKey : ModifierKey.Alt;
        loaded.WindowMenuGesture = Enum.IsDefined(loaded.WindowMenuGesture) ? loaded.WindowMenuGesture : WindowMenuGesture.CtrlRightClick;
        loaded.WindowMenuExclusions = (loaded.WindowMenuExclusions ?? []).Where(value => !string.IsNullOrWhiteSpace(value)).ToList();
        loaded.Hotkeys ??= [];
        loaded.ExcludedPrograms = (loaded.ExcludedPrograms ?? defaults.ExcludedPrograms)
            .Where(value => !string.IsNullOrWhiteSpace(value)).ToList();
        loaded.IncludedPrograms = (loaded.IncludedPrograms ?? []).Where(value => !string.IsNullOrWhiteSpace(value))
            .ToList();
        loaded.SavedSetups = (loaded.SavedSetups ?? [])
            .Where(value => value is not null && !string.IsNullOrWhiteSpace(value.Program)).ToList();
        // A place a newer version added is no place here: the rest of the rule still applies.
        foreach (ProgramSetup setup in loaded.SavedSetups)
            if (setup.Place is { } place && !Enum.IsDefined(place)) setup.Place = null;
        loaded.Language = loaded.Language is "en" or "zh-Hans" or "zh-Hant" ? loaded.Language : "system";
        loaded.Theme = loaded.Theme is "light" or "dark" ? loaded.Theme : "system";
        loaded.Updates = Enum.IsDefined(loaded.Updates) ? loaded.Updates : UpdateMode.Off;
        loaded.Notifications = Enum.IsDefined(loaded.Notifications) ? loaded.Notifications : defaults.Notifications;
        loaded.DefaultOpacityPercent =
            Math.Clamp(loaded.DefaultOpacityPercent, LowestOpacityPercent, HighestOpacityPercent);
        foreach ((AppCommand command, string hotkey) in defaults.Hotkeys)
        {
            loaded.Hotkeys.TryAdd(command, hotkey);
            if (loaded.Hotkeys[command] is null)
                loaded.Hotkeys[command] = hotkey;
        }

        foreach (AppCommand command in loaded.Hotkeys.Keys
                     .Where(command => !Enum.IsDefined(command) || command == AppCommand.NextBackground || loaded.Hotkeys[command] is null).ToArray())
            loaded.Hotkeys.Remove(command);
        return loaded;
    }

    private static void BackupInvalid(string path)
    {
        try
        {
            File.Copy(path, path + ".invalid-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"));
            BackupFiles.Prune(path, ".invalid-");
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { Diagnostics.Log.Swallowed(failure); }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        KeepNewerFile(path);
        string temporary = path + ".tmp";
        // Straight to disk, as the change journal is: a power cut mustn't leave an empty settings file.
        Dictionary<AppCommand, string> hotkeys = Hotkeys;
        Hotkeys = WrittenHotkeys(hotkeys);
        try
        {
            using var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096,
                FileOptions.WriteThrough);
            JsonSerializer.Serialize(file, this, Format);
            file.Flush(flushToDisk: true);
        }
        finally { Hotkeys = hotkeys; }
        File.Move(temporary, path, overwrite: true);
    }

    // A command without a key or a default is left out (a missing entry reads as none), so an older version, which
    // treats an unknown command as damage up to 1.0.0, is spared it until it is given a key.
    internal static Dictionary<AppCommand, string> WrittenHotkeys(Dictionary<AppCommand, string> hotkeys)
    {
        Dictionary<AppCommand, string> defaults = new AppSettings().Hotkeys;
        return hotkeys.Where(pair => !string.IsNullOrEmpty(pair.Value) || defaults.ContainsKey(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
    }

    // Copied aside once before this version writes over it, so it can be put back by hand. Newer means a higher format,
    // or hotkeys for commands this version doesn't know and would leave out.
    private static void KeepNewerFile(string path)
    {
        if (!File.Exists(path)) return;
        int version, unknown;
        try
        {
            if (new FileInfo(path).Length > 1024 * 1024) return;
            JsonObject root = ReadObject(File.ReadAllText(path));
            version = SchemaVersionOf(root);
            unknown = DropUnknownKeys(root);
        }
        catch (JsonException)
        {
            return; // Unreadable: Load already kept a copy aside as damaged.
        }
        string kept = version > CurrentSchemaVersion ? $"{path}.from-schema-{version}"
            : unknown > 0 ? $"{path}.from-newer"
            : "";
        if (kept.Length > 0 && !File.Exists(kept))
            File.Copy(path, kept);
    }
}
