using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinScreen.Localization;
using WinScreen.Settings;
using DrawingColor = System.Drawing.Color;

namespace WinScreen.SettingsApp.Pages;

public sealed partial class AppearancePage : UserControl, ISettingsPage
{
    private readonly SettingsSession _session;
    private bool _loading;

    internal AppearancePage(SettingsSession session)
    {
        _session = session;
        InitializeComponent();
        PageParts.NameCardControls(Content);
        AutomationProperties.SetName(ColorBox, UiText.T("settings.pin.color").TrimEnd(':', '：'));
        foreach (DrawingColor color in WindowsColors.All)
        {
            var swatch = new GridViewItem
            {
                Content = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Shown(color)) },
                Tag = ColorText.Hex(color), Padding = new Thickness(0), MinWidth = 0, MinHeight = 0,
            };
            AutomationProperties.SetName(swatch, ColorText.Hex(color));
            WindowsColorGrid.Items.Add(swatch);
        }
        Load();

        DefaultOpacity.Changed += value => Change(settings => settings.DefaultOpacityPercent = value);
        OpacityWheel.Toggled += (_, _) => Change(settings => settings.OpacityWheel = OpacityWheel.IsOn);
        SolidOnHover.Toggled += (_, _) => Change(settings => settings.OpaqueOnHover = SolidOnHover.IsOn);
        PausePin.Toggled += (_, _) => Change(settings => settings.PausePinWhenMaximized = PausePin.IsOn);
        Highlight.Toggled += (_, _) => Change(settings => settings.HighlightPinned = Highlight.IsOn);
        // A colour still being typed leaves the one in effect alone.
        ColorBox.TextChanged += (_, _) =>
        {
            if (_loading || ColorText.Parse(ColorBox.Text) is not { } color) return;
            Change(settings => settings.PinBorder = settings.PinBorder with { ColorHex = ColorText.Hex(color) });
            ShowColor(color);
        };
        WindowsColorGrid.SelectionChanged += (_, _) =>
        {
            if (!_loading && WindowsColorGrid.SelectedItem is GridViewItem { Tag: string hex }) ColorBox.Text = hex;
        };
        ViewColors.Click += async (_, _) =>
        {
            if (await Dialogs.PickColor(this, ColorText.Parse(ColorBox.Text) ?? DrawingColor.Black) is { } picked) ColorBox.Text = ColorText.Hex(picked);
        };
        PinOpacity.Changed += value => Change(settings => settings.PinBorder = settings.PinBorder with { OpacityPercent = value });
        PinThickness.Changed += value => Change(settings => settings.PinBorder = settings.PinBorder with { Thickness = value });
    }

    public IEnumerable<(string Text, FrameworkElement Target)> Searchable =>
    [
        (UiText.T("settings.opacity.default").TrimEnd(':', '：'), DefaultOpacity), (UiText.T("settings.opacity.wheel"), OpacityWheel),
        (UiText.T("settings.opacity.solidOnHover"), SolidOnHover), (UiText.T("settings.pin.pauseMaximized"), PausePin),
        (UiText.T("settings.pin.highlight"), Highlight), (UiText.T("settings.pin.color").TrimEnd(':', '：'), ColorBox),
        (UiText.T("settings.pin.colors.windows"), ColorBox), (UiText.T("settings.pin.opacity").TrimEnd(':', '：'), PinOpacity),
        (UiText.T("settings.pin.thickness").TrimEnd(':', '：'), PinThickness),
    ];

    public void Load()
    {
        _loading = true;
        try
        {
            AppSettings settings = _session.Draft.Current;
            DefaultOpacity.Value = Math.Clamp(settings.DefaultOpacityPercent, AppSettings.LowestOpacityPercent, AppSettings.HighestOpacityPercent);
            OpacityWheel.IsOn = settings.OpacityWheel;
            SolidOnHover.IsOn = settings.OpaqueOnHover;
            PausePin.IsOn = settings.PausePinWhenMaximized;
            Highlight.IsOn = settings.HighlightPinned;
            PinBorderPreferences border = settings.PinBorder.Validated();
            // A colour half typed stays as it is while the box has the keyboard.
            bool typing = ColorBox.FocusState != FocusState.Unfocused && ColorText.Parse(ColorBox.Text) is null;
            if (!typing && !string.Equals(ColorBox.Text, border.ColorHex, StringComparison.OrdinalIgnoreCase)) ColorBox.Text = border.ColorHex;
            if (ColorText.Parse(border.ColorHex) is { } color) ShowColor(color);
            PinOpacity.Value = border.OpacityPercent;
            PinThickness.Value = border.Thickness;
        }
        finally { _loading = false; }
    }

    // The swatch beside the box, and the Windows colour that is the same, if one is.
    private void ShowColor(DrawingColor color)
    {
        Swatch.Background = new SolidColorBrush(Shown(color));
        bool was = _loading;
        _loading = true;
        try
        {
            WindowsColorGrid.SelectedItem = WindowsColorGrid.Items.OfType<GridViewItem>()
                .FirstOrDefault(item => string.Equals(item.Tag as string, ColorText.Hex(color), StringComparison.OrdinalIgnoreCase));
        }
        finally { _loading = was; }
    }

    private static global::Windows.UI.Color Shown(DrawingColor color) => global::Windows.UI.Color.FromArgb(255, color.R, color.G, color.B);

    private void Change(Action<AppSettings> change)
    {
        if (!_loading) _session.Change(change, this);
    }
}
