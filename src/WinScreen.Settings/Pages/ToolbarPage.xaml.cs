using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinScreen.Localization;
using WinScreen.Settings;

namespace WinScreen.SettingsApp.Pages;

public sealed partial class ToolbarPage : UserControl, ISettingsPage
{
    private readonly SettingsSession _session;
    private readonly List<(AppCommand Command, CheckBox Box)> _buttons = [];
    private bool _loading;

    internal ToolbarPage(SettingsSession session)
    {
        _session = session;
        InitializeComponent();
        PageParts.NameCardControls(Content);
        Placement.ItemsSource = new[] { UiText.T("toolbar.placement.left"), UiText.T("toolbar.placement.centre"), UiText.T("toolbar.placement.right") };
        Trigger.ItemsSource = new[] { UiText.T("toolbar.trigger.titleBar"), UiText.T("toolbar.trigger.minimize"), UiText.T("toolbar.trigger.either") };
        foreach (AppCommand command in CommandCatalog.ToolbarButtons)
        {
            string name = CommandCatalog.ButtonName(command).Replace("&", "");
            var words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            words.Children.Add(AppIcons.For(command));
            words.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            if (CommandCatalog.IsExperimental(command))
                words.Children.Add(new TextBlock { Text = UiText.T("common.experimental"), Style = (Style)Application.Current.Resources["CardNote"], VerticalAlignment = VerticalAlignment.Center });
            var box = new CheckBox { Content = words };
            AutomationProperties.SetName(box, name);
            box.Click += (_, _) => Change(settings => settings.Toolbar = settings.Toolbar with
            {
                Buttons = [.. _buttons.Where(button => button.Box.IsChecked == true).Select(button => button.Command)],
            });
            _buttons.Add((command, box));
            Buttons.Children.Add(box);
        }
        Load();

        ShowToolbar.Toggled += (_, _) => Change(settings => settings.ShowToolbar = ShowToolbar.IsOn);
        Placement.SelectionChanged += (_, _) =>
        {
            if (Placement.SelectedIndex >= 0) Change(settings => settings.Toolbar = settings.Toolbar with { Placement = (ToolbarPlacement)Placement.SelectedIndex });
        };
        Trigger.SelectionChanged += (_, _) =>
        {
            if (Trigger.SelectedIndex >= 0) Change(settings => settings.Toolbar = settings.Toolbar with { Trigger = (ToolbarTrigger)Trigger.SelectedIndex });
        };
        Delay.Changed += value => Change(settings => settings.Toolbar = settings.Toolbar with { HoverDelayMilliseconds = value });
    }

    public IEnumerable<(string Text, FrameworkElement Target)> Searchable =>
    [
        (UiText.T("settings.toolbar.enable"), ShowToolbar), (UiText.T("toolbar.placement.label"), Placement),
        (UiText.T("toolbar.trigger.label"), Trigger), (UiText.T("toolbar.delay.label"), Delay),
        (UiText.T("toolbar.buttons.label"), _buttons[0].Box),
    ];

    public void Load()
    {
        _loading = true;
        try
        {
            AppSettings settings = _session.Draft.Current;
            ShowToolbar.IsOn = settings.ShowToolbar;
            Placement.SelectedIndex = (int)settings.Toolbar.Placement;
            Trigger.SelectedIndex = (int)settings.Toolbar.Trigger;
            Delay.Value = Math.Clamp(settings.Toolbar.HoverDelayMilliseconds, 100, 2000);
            foreach ((AppCommand command, CheckBox box) in _buttons) box.IsChecked = settings.Toolbar.Buttons.Contains(command);
        }
        finally { _loading = false; }
    }

    private void Change(Action<AppSettings> change)
    {
        if (!_loading) _session.Change(change, this);
    }
}
