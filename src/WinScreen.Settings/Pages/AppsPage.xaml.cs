using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinScreen.Localization;
using WinScreen.Settings;

namespace WinScreen.SettingsApp.Pages;

public sealed partial class AppsPage : UserControl, ISettingsPage
{
    private readonly SettingsSession _session;
    private bool _loading;

    internal AppsPage(SettingsSession session)
    {
        _session = session;
        InitializeComponent();
        Excluded.Bind(UiText.T("programs.exclusions"), UiText.T("programs.empty.excluded"), () => _session.Draft.Current.ExcludedPrograms,
            names => Change(settings => settings.ExcludedPrograms = names));
        Included.Bind(UiText.T("programs.inclusions"), UiText.T("programs.empty.included"), () => _session.Draft.Current.IncludedPrograms,
            names => Change(settings => settings.IncludedPrograms = names));
        Load();
    }

    public IEnumerable<(string Text, FrameworkElement Target)> Searchable =>
        [(UiText.T("programs.exclusions"), Excluded.Box), (UiText.T("programs.inclusions"), Included.Box)];

    public void Load()
    {
        _loading = true;
        try
        {
            Excluded.Show();
            Included.Show();
        }
        finally { _loading = false; }
    }

    private void Change(Action<AppSettings> change)
    {
        if (!_loading) _session.Change(change, this);
    }
}
