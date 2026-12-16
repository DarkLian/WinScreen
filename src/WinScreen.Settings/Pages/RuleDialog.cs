using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinScreen.Link;
using WinScreen.Localization;
using WinScreen.Settings;
using WinScreen.Windows;

namespace WinScreen.SettingsApp.Pages;

// A saved setup's details, as the old window's RuleDialog. WinScreen counts the open windows it fits, since only it
// knows which windows are main windows.
internal sealed class RuleDialog
{
    private readonly SettingsSession _session;
    private readonly ProgramSetup _rule;
    private readonly TextBox _title = Box(UiText.T("rule.titleContains")), _class = Box(UiText.T("rule.windowClass"));
    private readonly CheckBox _pinned = Check(CommandCatalog.Name(AppCommand.TogglePin)), _dark = Check(CommandCatalog.Name(AppCommand.ToggleDark)),
        _glass = Check(CommandCatalog.Name(AppCommand.ToggleGlass)),
        _borderless = Check(CommandCatalog.Name(AppCommand.ToggleBorderless)), _anchor = Check(CommandCatalog.Name(AppCommand.ToggleAnchor)),
        _noToolbar = Check(UiText.T("rule.noToolbar")), _byPosition = Check(UiText.T("rule.toolbarByPosition")),
        _everyTime = Check(UiText.T("rule.everyTime")), _off = Check(UiText.T("rule.off"));
    private readonly Level _opacity = new() { Minimum = AppSettings.LowestOpacityPercent, Maximum = 100 };
    private readonly ComboBox _place = Choice(UiText.T("rule.place")), _display = Choice(UiText.T("rule.display"));
    private readonly TextBlock _matches = new() { TextWrapping = TextWrapping.Wrap };
    private readonly string[] _displays;
    private int _asked;

    private RuleDialog(SettingsSession session, ProgramSetup rule)
    {
        _session = session;
        _rule = rule;
        _title.Text = rule.TitleContains ?? "";
        _class.Text = rule.WindowClass ?? "";
        _pinned.IsChecked = rule.Pinned;
        _opacity.Value = Math.Max(AppSettings.LowestOpacityPercent, WindowOpacity.PercentOf(rule.Alpha));
        AutomationProperties.SetName(_opacity.Slider, UiText.T("rule.opacity").TrimEnd(':', '：'));
        _dark.IsChecked = rule.Dark;
        _glass.IsChecked = rule.Glass;
        _place.Items.Add(UiText.T("rule.asItIs"));
        foreach (AppCommand command in Enum.GetValues<AppCommand>().Where(command => CommandCatalog.PlaceOf(command) is not null))
            _place.Items.Add(CommandCatalog.Name(command));
        _place.SelectedIndex = rule.Place is { } place ? (int)place + 1 : 0;
        (string Device, int Width, int Height)[] displays = NativeMethods.Displays();
        _displays = [.. displays.Select(display => display.Device)];
        _display.Items.Add(UiText.T("rule.asItIs"));
        for (int i = 0; i < displays.Length; i++) _display.Items.Add($"{i + 1}: {displays[i].Width} × {displays[i].Height}");
        int shown = Array.FindIndex(_displays, name => string.Equals(name, rule.Display, StringComparison.OrdinalIgnoreCase));
        if (shown < 0 && !string.IsNullOrEmpty(rule.Display))
        {
            // A display that isn't connected now stays chosen.
            _display.Items.Add(rule.Display);
            _displays = [.. _displays, rule.Display];
            shown = _displays.Length - 1;
        }
        _display.SelectedIndex = shown + 1;
        _borderless.IsChecked = rule.Borderless;
        _anchor.IsChecked = rule.Anchor;
        _noToolbar.IsChecked = rule.NoToolbar;
        _byPosition.IsChecked = rule.ToolbarByPosition && !rule.NoToolbar;
        _byPosition.IsEnabled = !rule.NoToolbar;
        _everyTime.IsChecked = rule.EveryTime;
        _off.IsChecked = rule.Off;

        _noToolbar.Click += (_, _) =>
        {
            _byPosition.IsEnabled = _noToolbar.IsChecked != true;
            if (_noToolbar.IsChecked == true) _byPosition.IsChecked = false;
        };
        _title.TextChanged += (_, _) => CountMatches();
        _class.TextChanged += (_, _) => CountMatches();
    }

    // The setup changed, or null when the person cancelled.
    internal static async Task<ProgramSetup?> Change(FrameworkElement over, SettingsSession session, ProgramSetup rule)
    {
        var dialog = new RuleDialog(session, rule);
        var content = new StackPanel { Spacing = 8, MinWidth = 420 };
        foreach (UIElement part in new UIElement[]
                 {
                     dialog._title, new TextBlock { Text = UiText.T("rule.titleHint"), Style = (Style)Application.Current.Resources["CardNote"] },
                     dialog._class, dialog._matches, dialog._pinned,
                     new StackPanel { Spacing = 4, Children = { new TextBlock { Text = UiText.T("rule.opacity").TrimEnd(':', '：') }, dialog._opacity } },
                     dialog._dark, dialog._glass, dialog._place, dialog._display,
                     dialog._borderless, dialog._anchor, dialog._noToolbar, dialog._byPosition, dialog._everyTime, dialog._off,
                 })
            content.Children.Add(part);
        session.Received += dialog.Received;
        try
        {
            dialog.CountMatches();
            ContentDialogResult result = await Dialogs.Show(new ContentDialog
            {
                Title = string.Format(UiText.T("rule.title"), rule.Program), Content = content,
                PrimaryButtonText = UiText.T("common.apply"), CloseButtonText = UiText.T("common.cancel"), DefaultButton = ContentDialogButton.Primary,
            }, over);
            return result == ContentDialogResult.Primary ? dialog.Result() : null;
        }
        finally { session.Received -= dialog.Received; }
    }

    private ProgramSetup Result()
    {
        _rule.TitleContains = Blank(_title.Text);
        _rule.WindowClass = Blank(_class.Text);
        _rule.Pinned = _pinned.IsChecked == true;
        int percent = Math.Clamp(_opacity.Value, AppSettings.LowestOpacityPercent, 100);
        _rule.Alpha = (byte)Math.Round(percent * 255 / 100.0);
        _rule.Dark = _dark.IsChecked == true;
        _rule.Glass = _glass.IsChecked == true;
        _rule.Place = _place.SelectedIndex > 0 ? (WindowPlace)(_place.SelectedIndex - 1) : null;
        _rule.Display = _display.SelectedIndex > 0 ? _displays[_display.SelectedIndex - 1] : null;
        _rule.Borderless = _borderless.IsChecked == true;
        _rule.Anchor = _anchor.IsChecked == true;
        _rule.NoToolbar = _noToolbar.IsChecked == true;
        _rule.ToolbarByPosition = _byPosition.IsChecked == true && !_rule.NoToolbar;
        _rule.EveryTime = _everyTime.IsChecked == true;
        _rule.Off = _off.IsChecked == true;
        return _rule;
    }

    private void CountMatches()
    {
        var probe = new ProgramSetup
        {
            Program = _rule.Program, ExecutablePath = _rule.ExecutablePath, TitleContains = Blank(_title.Text), WindowClass = Blank(_class.Text),
        };
        _session.Send(new SettingsMessage(SettingsKind.CountMatches, Json: System.Text.Json.JsonSerializer.Serialize(probe), Id: ++_asked));
    }

    // Typing asks again on every key: only the answer to the last question is shown.
    private void Received(SettingsMessage message)
    {
        if (message.Kind == SettingsKind.Matches && message.Id == _asked)
            _matches.Text = string.Format(UiText.T("rule.matchesNow"), message.Number);
    }

    private static string? Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static TextBox Box(string label)
    {
        var box = new TextBox { Header = label, MinWidth = 280, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(box, label);
        return box;
    }

    private static CheckBox Check(string text) => new() { Content = text };

    private static ComboBox Choice(string label)
    {
        var box = new ComboBox { Header = label, MinWidth = 280, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(box, label);
        return box;
    }
}
