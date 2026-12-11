using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using WinScreen.Link;
using WinScreen.Localization;
using WinScreen.Settings;
using WinScreen.Tray;

namespace WinScreen.SettingsApp.Pages;

public sealed partial class PipPage : UserControl, ISettingsPage
{
    private const int SaveOnly = 1, CopyOnly = 2; // As PictureSave lists them, after both.

    private readonly SettingsSession _session;
    private readonly List<int> _rates = [];
    private string[]? _running;
    private bool _loading;

    internal PipPage(SettingsSession session)
    {
        _session = session;
        InitializeComponent();
        PageParts.NameCardControls(Content);
        Backend.ItemsSource = new[] { UiText.T("common.auto"), UiText.T("pip.backend.compatibility"), UiText.T("pip.backend.advanced") };
        Scaling.ItemsSource = new[] { UiText.T("pip.scaling.auto"), UiText.T("pip.scaling.crisp"), UiText.T("pip.scaling.smooth") };
        Preview.ItemsSource = new[] { UiText.T("pip.hover.off"), UiText.T("pip.hover.whole"), UiText.T("pip.hover.lens") };
        PictureSave.ItemsSource = new[]
        {
            UiText.T("settings.pip.pictures.copySave"), UiText.T("settings.pip.pictures.saveOnly"), UiText.T("settings.pip.pictures.copyOnly"),
        };
        RecordingRate.ItemsSource = PipViewPreferences.RecordingRates.Select(rate => rate == 0 ? UiText.T("settings.pip.recordings.rate.view") : rate + " FPS").ToList();
        Replay.Minimum = PipViewPreferences.LeastReplaySeconds;
        Replay.Maximum = PipViewPreferences.MostReplaySeconds;
        Replay.StepFrequency = Replay.SmallChange = PipViewPreferences.ReplayStep;
        Replay.LargeChange = PipViewPreferences.ReplayStep * 6;
        AutomationProperties.SetName(Replay, UiText.T("settings.pip.replay").TrimEnd(':', '：'));
        AddApp.Content = PageParts.ButtonText(UiText.T("common.add"));
        AutomationProperties.SetName(NewApp, UiText.T("programs.nameHint"));

        Load();
        Backend.SelectionChanged += (_, _) =>
        {
            Change(settings => settings.Pip.Backend = (PipBackendPreference)Math.Max(0, Backend.SelectedIndex));
            ShowBackend();
        };
        FrameRate.SelectionChanged += (_, _) => Change(settings => settings.Pip.FrameRate = _rates[Math.Max(0, FrameRate.SelectedIndex)]);
        Scaling.SelectionChanged += (_, _) => Change(settings => settings.Pip.Scaling = (PipScaling)Math.Max(0, Scaling.SelectedIndex));
        ViewOpacity.Changed += value => Change(settings => settings.Pip.OpacityPercent = value);
        CaptureBorder.Toggled += (_, _) => Change(settings => settings.HideCaptureBorder = CaptureBorder.IsOn);
        Diagnostics.Toggled += (_, _) => Change(settings => settings.Pip.ShowDiagnostics = Diagnostics.IsOn);
        AutoMove.Toggled += (_, _) => Change(settings => settings.PipAutoMove = AutoMove.IsOn);
        MiddleScroll.Toggled += (_, _) => Change(settings => settings.PipMiddleClickScroll = MiddleScroll.IsOn);
        PictureSave.SelectionChanged += (_, _) =>
        {
            Change(settings => settings.PipViews = settings.PipViews with
            {
                SavePictures = PictureSave.SelectedIndex != CopyOnly, CopyPictures = PictureSave.SelectedIndex != SaveOnly,
            });
            ShowFolders();
        };
        PictureFolderChange.Click += async (_, _) =>
        {
            if (await PickFolder() is not { } folder) return;
            string? chosen = string.Equals(folder, _session.Capabilities.DefaultPictureFolder, StringComparison.OrdinalIgnoreCase) ? null : folder;
            Change(settings => settings.PipViews = settings.PipViews with { PictureFolder = chosen });
            ShowFolders();
        };
        RecordingFolderChange.Click += async (_, _) =>
        {
            if (await PickFolder() is not { } folder) return;
            string? chosen = string.Equals(folder, _session.Capabilities.DefaultRecordingFolder, StringComparison.OrdinalIgnoreCase) ? null : folder;
            Change(settings => settings.PipViews = settings.PipViews with { RecordingFolder = chosen });
            ShowFolders();
        };
        PictureFolderOpen.Click += (_, _) => OpenFolder(PictureFolderInUse);
        RecordingFolderOpen.Click += (_, _) => OpenFolder(RecordingFolderInUse);
        RecordingRate.SelectionChanged += (_, _) => Change(settings => settings.PipViews = settings.PipViews with
        {
            RecordingFrameRate = PipViewPreferences.RecordingRates[Math.Max(0, RecordingRate.SelectedIndex)],
        });
        RecordSound.Toggled += (_, _) => Change(settings => settings.PipViews = settings.PipViews with { RecordSound = RecordSound.IsOn });
        Replay.ValueChanged += (_, args) =>
        {
            ReplayText.Text = TimeText.Of((int)args.NewValue, brief: true);
            Change(settings => settings.PipViews = settings.PipViews with { ReplaySeconds = (int)args.NewValue });
        };
        KeepHidden.Toggled += (_, _) => Change(settings => settings.PipViews = settings.PipViews with { KeepHiddenOnNewViews = KeepHidden.IsOn });
        MinimizedOriginals.Toggled += (_, _) => Change(settings => settings.PipViews = settings.PipViews with
        {
            KeepMinimizedOriginalsOnTaskbar = MinimizedOriginals.IsOn,
        });
        Taskbar.Toggled += (_, _) => Change(settings => settings.PipViews = settings.PipViews with { MinimizeToTaskbar = Taskbar.IsOn });
        TitleBar.Toggled += (_, _) => Change(settings => settings.PipViews = settings.PipViews with { AlwaysShowTitleBar = TitleBar.IsOn });
        Sharing.Toggled += (_, _) => Change(settings => settings.PipViews = settings.PipViews with { HideFromSharing = Sharing.IsOn });
        Preview.SelectionChanged += (_, _) => Change(settings => settings.PipViews = settings.PipViews with
        {
            HoverPreview = (PipHoverPreview)Math.Max(0, Preview.SelectedIndex),
        });

        NewApp.TextChanged += (sender, args) =>
        {
            AddApp.IsEnabled = sender.Text.Trim().Length > 0;
            PageParts.Suggest(sender, args, ref _running);
        };
        NewApp.QuerySubmitted += (sender, args) => Add(args.ChosenSuggestion as string ?? sender.Text);
        AddApp.Click += (_, _) => Add(NewApp.Text);
    }

    public IEnumerable<(string Text, FrameworkElement Target)> Searchable =>
    [
        (UiText.T("pip.rendering").TrimEnd(':', '：'), Backend), (UiText.T("pip.frameRate").TrimEnd(':', '：'), FrameRate),
        (UiText.T("pip.scaling").TrimEnd(':', '：'), Scaling), (UiText.T("pip.opacityPercent").TrimEnd(':', '：'), ViewOpacity),
        (UiText.T("pip.captureBorder.hide"), CaptureBorder), (UiText.T("pip.diagnostics.includeHardware"), Diagnostics),
        (UiText.T("settings.pip.autoMove"), AutoMove), (UiText.T("settings.pip.apps"), NewApp),
        (UiText.T("settings.pip.apps.original"), NewApp), (UiText.T("settings.pip.middleScroll"), MiddleScroll),
        (UiText.T("settings.pip.pictures.after").TrimEnd(':', '：'), PictureSave),
        (UiText.T("settings.pip.pictures.folder").TrimEnd(':', '：'), PictureFolderChange),
        (UiText.T("settings.pip.recordings.folder").TrimEnd(':', '：'), RecordingFolderChange),
        (UiText.T("settings.pip.recordings.rate").TrimEnd(':', '：'), RecordingRate), (UiText.T("settings.pip.recordings.sound"), RecordSound),
        (UiText.T("settings.pip.replay").TrimEnd(':', '：'), Replay), (UiText.T("pip.keepHidden.default"), KeepHidden),
        (UiText.T("pip.minimizedOriginals.taskbar"), MinimizedOriginals), (UiText.T("pip.taskbar.enable"), Taskbar),
        (UiText.T("pip.titleBarAlways.default"), TitleBar), (UiText.T("pip.hideFromSharing.default"), Sharing),
        (UiText.T("pip.hover.mode").TrimEnd(':', '：'), Preview),
    ];

    public void Load()
    {
        _loading = true;
        AppSettings settings = _session.Draft.Current;
        // The usual rates, the display's and whatever was chosen before.
        _rates.Clear();
        _rates.AddRange(PipPreferences.FrameRates);
        foreach (int rate in new[] { settings.Pip.FrameRate, _session.Capabilities.RefreshRate })
            if (!_rates.Contains(rate)) _rates.Add(rate);
        _rates.Sort();
        FrameRate.ItemsSource = _rates.Select(rate => rate == 0 ? UiText.T("pip.frameRate.matchMonitor") : rate + " FPS").ToList();
        FrameRate.SelectedIndex = _rates.IndexOf(settings.Pip.FrameRate);
        Backend.SelectedIndex = (int)settings.Pip.Backend;
        Scaling.SelectedIndex = (int)settings.Pip.Scaling;
        ViewOpacity.Value = settings.Pip.OpacityPercent;
        CaptureBorder.IsOn = settings.HideCaptureBorder;
        Diagnostics.IsOn = settings.Pip.ShowDiagnostics;
        AutoMove.IsOn = settings.PipAutoMove;
        MiddleScroll.IsOn = settings.PipMiddleClickScroll;
        PipViewPreferences views = settings.PipViews.Validated();
        PictureSave.SelectedIndex = !views.SavePictures ? CopyOnly : views.CopyPictures ? 0 : SaveOnly;
        RecordingRate.SelectedIndex = Math.Max(0, Array.IndexOf(PipViewPreferences.RecordingRates, views.RecordingFrameRate));
        RecordSound.IsOn = views.RecordSound;
        Replay.Value = views.ReplaySeconds;
        ReplayText.Text = TimeText.Of(views.ReplaySeconds, brief: true);
        KeepHidden.IsOn = views.KeepHiddenOnNewViews;
        MinimizedOriginals.IsOn = views.KeepMinimizedOriginalsOnTaskbar;
        Taskbar.IsOn = views.MinimizeToTaskbar;
        TitleBar.IsOn = views.AlwaysShowTitleBar;
        Sharing.IsOn = views.HideFromSharing;
        Preview.SelectedIndex = (int)views.HoverPreview;
        ShowBackend();
        ShowFolders();
        RebuildApps();
        _loading = false;
    }

    private void Change(Action<AppSettings> change)
    {
        if (!_loading) _session.Change(change, this);
    }

    // Standard capture leaves the frame rate and scaling to Windows.
    private void ShowBackend() => FrameRate.IsEnabled = Scaling.IsEnabled = Backend.SelectedIndex != (int)PipBackendPreference.Dwm;

    private string PictureFolderInUse => _session.Draft.Current.PipViews.PictureFolder ?? _session.Capabilities.DefaultPictureFolder ?? "";

    private string RecordingFolderInUse => _session.Draft.Current.PipViews.RecordingFolder ?? _session.Capabilities.DefaultRecordingFolder ?? "";

    private void ShowFolders()
    {
        PictureFolderCard.Description = PictureFolderInUse;
        RecordingFolderCard.Description = RecordingFolderInUse;
        PictureFolderChange.IsEnabled = PictureSave.SelectedIndex != CopyOnly;
    }

    private void OpenFolder(string folder)
    {
        if (folder.Length > 0) _session.Send(new SettingsMessage(SettingsKind.Run, Text: SettingsAction.OpenPictureFolder, Json: folder));
    }

    private static async Task<string?> PickFolder()
    {
        if (App.Window is not { } window) return null;
        var picker = new FolderPicker(window.AppWindow.Id);
        return (await picker.PickSingleFolderAsync())?.Path is { Length: > 0 } path ? path : null;
    }

    private static string ProgramName(string program)
    {
        string name = program.Trim();
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    private void Add(string program)
    {
        string name = ProgramName(program);
        NewApp.Text = "";
        if (name.Length == 0 || _session.Draft.Current.PipOriginalPrograms.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
        Change(changed => changed.PipOriginalPrograms = [.. changed.PipOriginalPrograms, name]);
        RebuildApps();
    }

    private void RebuildApps(int focusRemoveAt = -1)
    {
        AppRows.Children.Clear();
        var removes = new List<Button>();
        foreach (string program in _session.Draft.Current.PipOriginalPrograms)
        {
            int place = removes.Count;
            var remove = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 14 }, Padding = new Thickness(8, 6, 8, 6) };
            AutomationProperties.SetName(remove, string.Format(UiText.T("settings.pip.apps.remove"), program));
            remove.Click += (_, _) =>
            {
                Change(changed => changed.PipOriginalPrograms =
                    [.. changed.PipOriginalPrograms.Where(item => !item.Equals(program, StringComparison.OrdinalIgnoreCase))]);
                // Not from inside the click of a button this removes.
                DispatcherQueue.TryEnqueue(() => RebuildApps(place));
            };
            removes.Add(remove);
            AppRows.Children.Add(Row(program, remove));
        }
        // The keyboard goes to the next remove button, or the name box when none is left.
        if (focusRemoveAt >= 0)
        {
            if (removes.Count > 0) removes[Math.Min(focusRemoveAt, removes.Count - 1)].Focus(FocusState.Programmatic);
            else NewApp.Focus(FocusState.Programmatic);
        }
    }

    private static Grid Row(string program, Button remove)
    {
        var row = new Grid { MinHeight = 40, ColumnSpacing = 10 };
        foreach (GridLength width in new[] { new GridLength(AppIcons.Size), new GridLength(1, GridUnitType.Star), GridLength.Auto })
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var label = new TextBlock { Text = program, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(label, 1);
        Grid.SetColumn(remove, 2);
        remove.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(AppIcons.For(program));
        row.Children.Add(label);
        row.Children.Add(remove);
        return row;
    }
}
