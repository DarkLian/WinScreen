using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinScreen.Localization;
using WinScreen.Settings;

namespace WinScreen.SettingsApp.Pages;

public sealed partial class GesturesPage : UserControl, ISettingsPage
{
    private readonly SettingsSession _session;
    private bool _loading;

    internal GesturesPage(SettingsSession session)
    {
        _session = session;
        InitializeComponent();
        PageParts.NameCardControls(Content);
        HoldKey.ItemsSource = new[] { "Alt", "Win" };
        MenuGesture.ItemsSource = new[] { UiText.T("gestures.menu.ctrlRight"), UiText.T("gestures.menu.ctrlShiftRight"), UiText.T("gestures.menu.ctrlMiddle") };
        ModifierExclusions.Bind(UiText.T("gestures.moveResize.title"), UiText.T("programs.empty.excluded"), () => _session.Draft.Current.ModifierExclusions,
            names => Change(settings => settings.ModifierExclusions = names));
        MenuExclusions.Bind(UiText.T("window.menu"), UiText.T("programs.empty.excluded"), () => _session.Draft.Current.WindowMenuExclusions,
            names => Change(settings => settings.WindowMenuExclusions = names));
        Load();

        ModifierDrag.Toggled += (_, _) => Change(settings => settings.ModifierDrag = ModifierDrag.IsOn);
        HoldKey.SelectionChanged += (_, _) =>
        {
            if (HoldKey.SelectedIndex >= 0) Change(settings => settings.ModifierKey = (ModifierKey)HoldKey.SelectedIndex);
        };
        Snap.Toggled += (_, _) => Change(settings => settings.SnapWhileDragging = Snap.IsOn);
        MenuOn.Toggled += (_, _) => Change(settings => settings.WindowMenu = MenuOn.IsOn);
        MenuGesture.SelectionChanged += (_, _) =>
        {
            if (MenuGesture.SelectedIndex >= 0) Change(settings => settings.WindowMenuGesture = (WindowMenuGesture)MenuGesture.SelectedIndex);
        };
    }

    public IEnumerable<(string Text, FrameworkElement Target)> Searchable =>
    [
        (UiText.T("gestures.moveResize.enable"), ModifierDrag), (UiText.T("gestures.moveResize.modifier"), HoldKey),
        (UiText.T("gestures.moveResize.snap"), Snap), (UiText.T("gestures.menu.enable"), MenuOn), (UiText.T("gestures.menu.gesture"), MenuGesture),
        (UiText.T("gestures.exclusions").TrimEnd(':', '：'), ModifierExclusions.Box),
    ];

    public void Load()
    {
        _loading = true;
        try
        {
            AppSettings settings = _session.Draft.Current;
            ModifierDrag.IsOn = settings.ModifierDrag;
            HoldKey.SelectedIndex = (int)settings.ModifierKey;
            Snap.IsOn = settings.SnapWhileDragging;
            MenuOn.IsOn = settings.WindowMenu;
            MenuGesture.SelectedIndex = (int)settings.WindowMenuGesture;
            ModifierExclusions.Show();
            MenuExclusions.Show();
        }
        finally { _loading = false; }
    }

    private void Change(Action<AppSettings> change)
    {
        if (!_loading) _session.Change(change, this);
    }
}
