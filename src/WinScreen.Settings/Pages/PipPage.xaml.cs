using System.Diagnostics;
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
    // Added here with neither switch on yet: still listed until removed.
    private readonly List<string> _added = [];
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
        AddApp.Content = UiText.T("common.add").Replace("&", "");
        AutomationProperties.SetName(NewApp, UiText.T("programs.nameHint"));
        AutomationProperties.SetName(HoverAutomatic, UiText.T("settings.pip.hover.automatic"));
        HoverUnsupported.Visibility = session.Capabilities.EnhancedHover ? Visibility.Collapsed : Visibility.Visible;

        Load();
        Backend.SelectionChanged += (_, _) =>
        {
            Change(settings => settings.Pip.Backend = (PipBackendPreference)Math.Max(0, Backend.SelectedIndex));
            ShowBackend();
        };
        FrameRate.SelectionChanged += (_, _) => Change(settings => settings.Pip.FrameRate = _rates[Math.Max(0, FrameRate.SelectedIndex)]);
        Scaling.SelectionChanged += (_, _) => Change(settings => settings.Pip.Scaling = (PipScaling)Math.Max(0, Scaling.SelectedIndex));
        ViewOpacity.ValueChanged += (_, args) =>
        {
            if (!double.IsNaN(args.NewValue)) Change(settings => settings.Pip.OpacityPercent = (int)Math.Round(args.NewValue));
        };
        CaptureBorder.Toggled += (_, _) => Change(settings => settings.HideCaptureBorder = CaptureBorder.IsOn);
        Diagnostics.Toggled += (_, _) => Change(settings => settings.Pip.ShowDiagnostics = Diagnostics.IsOn);
        AutoMove.Toggled += (_, _) => Change(settings => settings.PipAutoMove = AutoMove.IsOn);
        MiddleScroll.Toggled += (_, _) => Change(settings => settings.PipMiddleClickScroll = MiddleScroll.IsOn);
        HoverAutomatic.Toggled += (_, _) =>
        {
            Change(settings => settings.PipHover = settings.PipHover with { ChooseForMe = HoverAutomatic.IsOn });
            RebuildApps();
        };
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
            if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
            string text = sender.Text.Trim();
            sender.ItemsSource = text.Length == 0 ? null
                : RunningPrograms().Where(name => name.Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToList();
        };
        NewApp.QuerySubmitted += (sender, args) => Add(args.ChosenSuggestion as string ?? sender.Text);
        AddApp.Click += (_, _) => Add(NewApp.Text);
    }

    public IEnumerable<(string Text, FrameworkElement Target)> Searchable =>
    [
        (UiText.T("pip.rendering").TrimEnd(':', '：'), Backend), (UiText.T("pip.frameRate").TrimEnd(':', '：'), FrameRate),
        (UiText.T("pip.scaling").TrimEnd(':', '：'), Scaling), (UiText.T("pip.opacityPercent").TrimEnd(':', '：'), ViewOpacity),
        (UiText.T("pip.captureBorder.hide"), CaptureBorder), (UiText.T("pip.diagnostics.includeHardware"), Diagnostics),
        (UiText.T("settings.pip.autoMove"), AutoMove), (UiText.T("settings.pip.apps"), HoverAutomatic),
        (UiText.T("settings.pip.hover.automatic"), HoverAutomatic), (UiText.T("menu.view.hover"), HoverAutomatic),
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
        MiddleScroll.IsEnabled = settings.ExperimentalFeatures;
        HoverAutomatic.IsOn = settings.PipHover.ChooseForMe;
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

    private string[] RunningPrograms()
    {
        if (_running is not null) return _running;
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Process process in Process.GetProcesses())
            using (process)
            {
                try
                {
                    if (process.MainWindowHandle != 0 && process.Id != Environment.ProcessId) names.Add(process.ProcessName);
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { continue; } // Ended meanwhile.
            }
        return _running = [.. names];
    }

    private static string ProgramName(string program)
    {
        string name = program.Trim();
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    // An app added here starts under Show original, unless it already has Enhanced hover.
    private void Add(string program)
    {
        string name = ProgramName(program);
        NewApp.Text = "";
        if (name.Length == 0) return;
        if (!_added.Contains(name, StringComparer.OrdinalIgnoreCase)) _added.Add(name);
        AppSettings settings = _session.Draft.Current;
        if (!settings.PipHover.Programs.Contains(name, StringComparer.OrdinalIgnoreCase) &&
            !settings.PipOriginalPrograms.Contains(name, StringComparer.OrdinalIgnoreCase))
            Change(changed => changed.PipOriginalPrograms = [.. changed.PipOriginalPrograms, name]);
        RebuildApps();
    }

    private static List<string> Without(IEnumerable<string> list, string name) =>
        [.. list.Where(item => !item.Equals(name, StringComparison.OrdinalIgnoreCase))];

    // A program has Enhanced hover or Show original, never both: with its original shown, nothing is sent to it.
    private void RebuildApps(int focusRemoveAt = -1)
    {
        AppSettings settings = _session.Draft.Current;
        bool hoverAllowed = settings.ExperimentalFeatures && _session.Capabilities.EnhancedHover;
        bool own = !settings.PipHover.ChooseForMe;
        PipHoverPreferences shown = own ? settings.PipHover : _session.Capabilities.RecommendedHover ?? new PipHoverPreferences();
        HoverAutomatic.IsEnabled = hoverAllowed;
        string hoverText = UiText.T("menu.view.hover"), originalText = UiText.T("settings.pip.apps.original");
        AppRows.Children.Clear();
        AppRows.Children.Add(Row(UiText.T("settings.pip.apps.app"), heading: true,
            new TextBlock { Text = hoverText, Style = (Style)Application.Current.Resources["ColumnHeading"], HorizontalAlignment = HorizontalAlignment.Center },
            new TextBlock { Text = originalText, Style = (Style)Application.Current.Resources["ColumnHeading"], HorizontalAlignment = HorizontalAlignment.Center },
            null));
        foreach ((string text, bool on, Func<PipHoverPreferences, bool, PipHoverPreferences> set) in new (string, bool, Func<PipHoverPreferences, bool, PipHoverPreferences>)[]
                 {
                     (UiText.T("settings.pip.hover.browsers"), shown.Browsers, (hover, value) => hover with { Browsers = value }),
                     (UiText.T("settings.pip.hover.firefox"), shown.Firefox, (hover, value) => hover with { Firefox = value }),
                     (UiText.T("settings.pip.hover.electron"), shown.Electron, (hover, value) => hover with { Electron = value }),
                     (UiText.T("settings.pip.hover.explorer"), shown.FileExplorer, (hover, value) => hover with { FileExplorer = value }),
                 })
        {
            ToggleSwitch kind = Switch(text + ": " + hoverText, on, own && hoverAllowed);
            kind.Toggled += (_, _) => Change(changed => changed.PipHover = set(changed.PipHover, kind.IsOn));
            AppRows.Children.Add(Row(text, heading: false, kind, null, null));
        }
        string[] programs = [.. settings.PipHover.Programs.Concat(settings.PipOriginalPrograms).Concat(_added).Distinct(StringComparer.OrdinalIgnoreCase)];
        var removes = new List<Button>();
        for (int at = 0; at < programs.Length; at++)
        {
            string program = programs[at];
            int place = at;
            ToggleSwitch hover = Switch(program + ": " + hoverText, settings.PipHover.Programs.Contains(program, StringComparer.OrdinalIgnoreCase), hoverAllowed);
            ToggleSwitch original = Switch(program + ": " + originalText,
                settings.PipOriginalPrograms.Contains(program, StringComparer.OrdinalIgnoreCase), true);
            hover.Toggled += (_, _) =>
            {
                bool on = hover.IsOn;
                Change(changed =>
                {
                    changed.PipHover = changed.PipHover with { Programs = on ? [.. Without(changed.PipHover.Programs, program), program] : Without(changed.PipHover.Programs, program) };
                    if (on) changed.PipOriginalPrograms = Without(changed.PipOriginalPrograms, program);
                });
                if (on && original.IsOn) original.IsOn = false;
            };
            original.Toggled += (_, _) =>
            {
                bool on = original.IsOn;
                Change(changed =>
                {
                    changed.PipOriginalPrograms = on ? [.. Without(changed.PipOriginalPrograms, program), program] : Without(changed.PipOriginalPrograms, program);
                    if (on) changed.PipHover = changed.PipHover with { Programs = Without(changed.PipHover.Programs, program) };
                });
                if (on && hover.IsOn) hover.IsOn = false;
            };
            var remove = new Button { Content = new FontIcon { Glyph = "", FontSize = 14 }, Padding = new Thickness(8, 6, 8, 6) };
            AutomationProperties.SetName(remove, string.Format(UiText.T("settings.pip.apps.remove"), program));
            remove.Click += (_, _) =>
            {
                Change(changed =>
                {
                    changed.PipHover = changed.PipHover with { Programs = Without(changed.PipHover.Programs, program) };
                    changed.PipOriginalPrograms = Without(changed.PipOriginalPrograms, program);
                });
                _added.RemoveAll(name => name.Equals(program, StringComparison.OrdinalIgnoreCase));
                // Not from inside the click of a button this removes.
                DispatcherQueue.TryEnqueue(() => RebuildApps(place));
            };
            removes.Add(remove);
            AppRows.Children.Add(Row(program, heading: false, hover, original, remove));
        }
        // The keyboard goes to the next remove button, or the name box when none is left.
        if (focusRemoveAt >= 0)
        {
            if (removes.Count > 0) removes[Math.Min(focusRemoveAt, removes.Count - 1)].Focus(FocusState.Programmatic);
            else NewApp.Focus(FocusState.Programmatic);
        }
    }

    private static ToggleSwitch Switch(string name, bool on, bool enabled)
    {
        var toggle = new ToggleSwitch { IsOn = on, IsEnabled = enabled, OnContent = "", OffContent = "", MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(toggle, name);
        return toggle;
    }

    private static Grid Row(string name, bool heading, FrameworkElement? hover, FrameworkElement? original, FrameworkElement? remove)
    {
        var row = new Grid { MinHeight = heading ? 28 : 40, ColumnSpacing = 12 };
        foreach (GridLength width in new[] { new GridLength(1, GridUnitType.Star), new GridLength(120), new GridLength(120), new GridLength(44) })
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (heading) label.Style = (Style)Application.Current.Resources["ColumnHeading"];
        row.Children.Add(label);
        foreach ((FrameworkElement? part, int column) in new[] { (hover, 1), (original, 2), (remove, 3) })
        {
            if (part is null) continue;
            Grid.SetColumn(part, column);
            part.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(part);
        }
        return row;
    }
}
