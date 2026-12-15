using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinScreen.Localization;
using WinScreen.Settings;

namespace WinScreen.SettingsApp.Pages;

public sealed partial class AnchorsPage : UserControl, ISettingsPage
{
    private readonly SettingsSession _session;
    private bool _loading;

    internal AnchorsPage(SettingsSession session)
    {
        _session = session;
        InitializeComponent();
        PageParts.NameCardControls(Content);
        Side.ItemsSource = new[] { UiText.T("anchors.side.right"), UiText.T("anchors.side.left"), UiText.T("anchors.side.near") };
        Look.ItemsSource = new[] { UiText.T("anchors.look.dark"), UiText.T("anchors.look.light"), UiText.T("anchors.look.noBackground") };
        OnlyApps.Bind(UiText.T("anchors.auto.only"), UiText.T("programs.empty.included"), () => _session.Draft.Current.Anchors.OnlyPrograms,
            names => Change(settings => settings.Anchors = settings.Anchors with { OnlyPrograms = names }));
        ExcludedApps.Bind(UiText.T("anchors.auto.excluded"), UiText.T("programs.empty.excluded"), () => _session.Draft.Current.Anchors.ExcludedPrograms,
            names => Change(settings => settings.Anchors = settings.Anchors with { ExcludedPrograms = names }));
        Load();

        Automatic.Toggled += (_, _) =>
        {
            ShowAutomatic();
            Change(settings => settings.Anchors = settings.Anchors with { Automatic = Automatic.IsOn });
        };
        Minimized.Toggled += (_, _) => Change(settings => settings.Anchors = settings.Anchors with { Minimized = Minimized.IsOn });
        Side.SelectionChanged += (_, _) =>
        {
            if (Side.SelectedIndex >= 0) Change(settings => settings.Anchors = settings.Anchors with { Side = (AnchorSide)Side.SelectedIndex });
        };
        Look.SelectionChanged += (_, _) =>
        {
            if (Look.SelectedIndex >= 0) Change(settings => settings.Anchors = settings.Anchors with { Style = (AnchorLook)Look.SelectedIndex });
        };
        Limit.Changed += value => Change(settings => settings.Anchors = settings.Anchors with { MaxAutomatic = value });
        AnchorSize.Changed += value => Change(settings => settings.Anchors = settings.Anchors with { Size = value });
        Recency.Toggled += (_, _) => Change(settings => settings.Anchors = settings.Anchors with { RecencyEmphasis = Recency.IsOn });
        Avoid.Toggled += (_, _) => Change(settings => settings.Anchors = settings.Anchors with { AvoidContent = Avoid.IsOn });
        Preview.Toggled += (_, _) => Change(settings => settings.Anchors = settings.Anchors with { HoverPreview = Preview.IsOn });
        OffTaskbar.Toggled += (_, _) => Change(settings => settings.Anchors = settings.Anchors with { OffTaskbar = OffTaskbar.IsOn });
        EveryDesktop.Toggled += (_, _) => Change(settings => settings.Anchors = settings.Anchors with { EveryDesktop = EveryDesktop.IsOn });
    }

    public IEnumerable<(string Text, FrameworkElement Target)> Searchable =>
    [
        (UiText.T("anchors.auto.enable"), Automatic), (UiText.T("anchors.auto.minimized"), Minimized), (UiText.T("anchors.side.label").TrimEnd(':', '：'), Side),
        (UiText.T("anchors.look.label").TrimEnd(':', '：'), Look), (UiText.T("anchors.limit").TrimEnd(':', '：'), Limit),
        (UiText.T("anchors.size").TrimEnd(':', '：'), AnchorSize), (UiText.T("anchors.recency"), Recency), (UiText.T("anchors.avoid"), Avoid),
        (UiText.T("anchors.preview"), Preview), (UiText.T("anchors.offTaskbar"), OffTaskbar), (UiText.T("anchors.everyDesktop"), EveryDesktop),
        (UiText.T("anchors.auto.only"), OnlyApps.Box), (UiText.T("anchors.auto.excluded"), ExcludedApps.Box),
    ];

    public void Load()
    {
        _loading = true;
        try
        {
            AnchorPreferences anchors = _session.Draft.Current.Anchors;
            Automatic.IsOn = anchors.Automatic;
            Minimized.IsOn = anchors.Minimized;
            Side.SelectedIndex = (int)anchors.Side;
            Look.SelectedIndex = (int)anchors.Style;
            Limit.Value = anchors.MaxAutomatic;
            AnchorSize.Value = anchors.Size;
            Recency.IsOn = anchors.RecencyEmphasis;
            Avoid.IsOn = anchors.AvoidContent;
            Preview.IsOn = anchors.HoverPreview;
            OffTaskbar.IsOn = anchors.OffTaskbar;
            EveryDesktop.IsOn = anchors.EveryDesktop;
            OnlyApps.Show();
            ExcludedApps.Show();
            ShowAutomatic();
        }
        finally { _loading = false; }
    }

    // What only automatic Anchors use waits, dimmed, while they are off. The app lists stay open to fill in ahead.
    private void ShowAutomatic() =>
        MinimizedCard.IsEnabled = LimitCard.IsEnabled = RecencyCard.IsEnabled = AvoidCard.IsEnabled = Automatic.IsOn;

    private void Change(Action<AppSettings> change)
    {
        if (!_loading) _session.Change(change, this);
    }
}
