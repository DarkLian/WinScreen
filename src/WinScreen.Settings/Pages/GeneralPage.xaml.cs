using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using WinScreen.Link;
using WinScreen.Localization;
using WinScreen.Settings;

namespace WinScreen.SettingsApp.Pages;

public sealed partial class GeneralPage : UserControl, ISettingsPage
{
    private static readonly string[] Languages = ["system", "en", "zh-Hans", "zh-Hant"];
    private static readonly string[] Themes = ["system", "light", "dark"];

    private readonly SettingsSession _session;
    private bool _loading;

    internal GeneralPage(SettingsSession session)
    {
        _session = session;
        InitializeComponent();
        PageParts.NameCardControls(Content);
        LanguageChoice.ItemsSource = new[] { UiText.T("settings.language.system"), "English", "简体中文", "繁體中文" };
        ThemeChoice.ItemsSource = new[] { UiText.T("settings.theme.system"), UiText.T("settings.theme.light"), UiText.T("settings.theme.dark") };
        Notifications.ItemsSource = new[] { UiText.T("settings.notifications.all"), UiText.T("settings.notifications.problems"), UiText.T("settings.notifications.off") };
        UpdateMode.ItemsSource = new[] { UiText.T("updates.mode.off"), UiText.T("updates.mode.tellMe"), UiText.T("updates.mode.install") };

        // Windows 10 has no Transparency effects for it to follow.
        bool blurWorks = Environment.OSVersion.Version.Build >= 22000;
        Transparency.IsEnabled = blurWorks;
        TransparencyCard.Description = blurWorks ? UiText.T("settings.menus.transparency.help") : UiText.T("settings.menus.transparency.windows11");
        // A standard account can't have it: Windows would ask for another person's password and run WinScreen as them.
        AdminCard.Description = session.Capabilities.CanElevate ? UiText.T("settings.admin.help") : UiText.T("settings.admin.unavailable");
        UpdateMode.IsEnabled = CheckNow.IsEnabled = session.Capabilities.UpdatesConfigured;
        if (!session.Capabilities.UpdatesConfigured) CheckCard.Description = UiText.T("updates.repositoryRequired");
        else if (!session.Capabilities.UpdatesInstalled) CheckCard.Description = UiText.T("updates.portable");
        if (session.Capabilities.FromStore)
        {
            StartupHeading.Text = UiText.T("settings.startup");
            UpdatesCard.Visibility = CheckCard.Visibility = Visibility.Collapsed;
            if (session.Capabilities.CanElevate) AdminCard.Description = UiText.T("settings.admin.help.store");
        }
        if (session.Capabilities.StartupBlocked)
        {
            StartWithWindows.IsEnabled = false;
            StartCard.Description = UiText.T("settings.startWithWindows.blocked");
        }
        RestartToUpdate.Visibility = session.Capabilities.UpdateReady ? Visibility.Visible : Visibility.Collapsed;
        Version.Text = string.Format(UiText.T("app.version"), Updates.AppInfo.Version);

        Load();
        LanguageChoice.SelectionChanged += (_, _) => Change(settings => settings.Language = Languages[Math.Max(0, LanguageChoice.SelectedIndex)]);
        ThemeChoice.SelectionChanged += (_, _) => Change(settings => settings.Theme = Themes[Math.Max(0, ThemeChoice.SelectedIndex)], look: true);
        Transparency.Toggled += (_, _) => Change(settings => settings.MenuTransparency = Transparency.IsOn, look: true);
        StartWithWindows.Toggled += (_, _) => Change(settings => settings.StartWithWindows = StartWithWindows.IsOn);
        RunAsAdministrator.Toggled += (_, _) => Change(settings => settings.RunAsAdministrator = RunAsAdministrator.IsOn);
        Notifications.SelectionChanged += (_, _) => Change(settings => settings.Notifications = (NotificationMode)Math.Max(0, Notifications.SelectedIndex));
        UpdateMode.SelectionChanged += (_, _) => Change(settings => settings.Updates = (UpdateMode)Math.Max(0, UpdateMode.SelectedIndex));
        PauseInFullScreen.Toggled += (_, _) => Change(settings => settings.PauseInFullScreen = PauseInFullScreen.IsOn);
        CheckNow.Click += (_, _) => session.Send(new SettingsMessage(SettingsKind.CheckForUpdates));
        RestartToUpdate.Click += (_, _) => session.Send(new SettingsMessage(SettingsKind.RestartToUpdate));
        WhatsNew.Click += (_, _) => session.Send(new SettingsMessage(SettingsKind.Run, Text: SettingsAction.WhatsNew));
        // Not through WinScreen: the browser comes to the front for the program in front.
        Help.Click += (_, _) => OpenPage(Updates.ProjectPages.UserGuide(UiText.Language));
        Feedback.Click += (_, _) => OpenPage(Updates.ProjectPages.Feedback);
        Export.Click += async (_, _) => await ExportFile();
        Import.Click += async (_, _) => await ImportFile();
        session.Received += message =>
        {
            if (message.Kind == SettingsKind.UpdateState)
                RestartToUpdate.Visibility = message.Text == "ready" ? Visibility.Visible : Visibility.Collapsed;
        };
    }

    public IEnumerable<(string Text, FrameworkElement Target)> Searchable => Everything.Where(row =>
        !_session.Capabilities.FromStore || row.Target != UpdateMode && row.Target != CheckNow);

    private IEnumerable<(string Text, FrameworkElement Target)> Everything =>
    [
        (UiText.T("settings.language").TrimEnd(':', '：'), LanguageChoice), (UiText.T("settings.theme").TrimEnd(':', '：'), ThemeChoice),
        (UiText.T("settings.menus.transparency"), Transparency), (UiText.T("settings.startWithWindows"), StartWithWindows),
        (UiText.T("settings.admin"), RunAsAdministrator), (UiText.T("settings.notifications"), Notifications),
        (UiText.T("updates.mode.label"), UpdateMode), (UiText.T("updates.check"), CheckNow),
        (UiText.T("settings.fullScreen.pause"), PauseInFullScreen),
        (UiText.T("settings.transfer.title"), Export), (UiText.T("whatsNew.open"), WhatsNew),
        (UiText.T("settings.help"), Help), (UiText.T("settings.feedback"), Feedback),
    ];

    public void Load()
    {
        _loading = true;
        AppSettings settings = _session.Draft.Current;
        LanguageChoice.SelectedIndex = Math.Max(0, Array.IndexOf(Languages, settings.Language));
        ThemeChoice.SelectedIndex = Math.Max(0, Array.IndexOf(Themes, settings.Theme));
        Transparency.IsOn = settings.MenuTransparency;
        StartWithWindows.IsOn = settings.StartWithWindows == true;
        RunAsAdministrator.IsOn = settings.RunAsAdministrator;
        RunAsAdministrator.IsEnabled = _session.Capabilities.CanElevate || settings.RunAsAdministrator; // Still able to turn off.
        Notifications.SelectedIndex = (int)settings.Notifications;
        UpdateMode.SelectedIndex = (int)settings.Updates;
        PauseInFullScreen.IsOn = settings.PauseInFullScreen;
        _loading = false;
    }

    private void Change(Action<AppSettings> change, bool look = false)
    {
        if (_loading) return;
        _session.Change(change, this);
        if (look) App.Windows?.LookChanged();
    }

    private static void OpenPage(Uri page)
    {
        try { Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception failure) { Diagnostics.Log.Swallowed(failure); }
    }

    private async Task ExportFile()
    {
        if (App.Window is not { } window) return;
        var picker = new FileSavePicker(window.AppWindow.Id) { SuggestedFileName = "WinScreen-settings" };
        picker.FileTypeChoices.Add("JSON", [".json"]);
        if (await picker.PickSaveFileAsync() is not { } file) return;
        try
        {
            SettingsTransfer.Export(_session.Draft.Current, file.Path);
            window.ShowStatus(UiText.T("settings.transfer.exported"));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            window.ShowStatus(failure.Message);
        }
    }

    // Applied at once; backgrounds from links or shares in the file are asked about first, as they open by themselves.
    private async Task ImportFile()
    {
        if (App.Window is not { } window) return;
        var picker = new FileOpenPicker(window.AppWindow.Id);
        picker.FileTypeFilter.Add(".json");
        if (await picker.PickSingleFileAsync() is not { } file) return;
        AppSettings imported;
        try { imported = SettingsTransfer.Import(file.Path, _session.Draft.Current); }
        catch (Exception failure) when (failure is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            window.ShowStatus(failure.Message);
            return;
        }
        if (imported.Backgrounds.RemoteCount is var remote and > 0 &&
            !await Dialogs.Ask(this, UiText.T("settings.transfer.title"), string.Format(UiText.T("settings.transfer.remoteBackgrounds"), remote)))
            imported.Backgrounds = imported.Backgrounds.WithoutRemote();
        _session.Change(settings => settings.CopyFrom(imported));
        _session.Apply(imported: true);
        Load();
        window.LookChanged();
        window.ShowStatus(UiText.T("settings.transfer.imported"));
    }
}
