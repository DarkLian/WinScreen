using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;
using WinScreen.Glass;
using WinScreen.Link;
using WinScreen.Localization;
using WinScreen.Settings;

namespace WinScreen.SettingsApp.Pages;

// Apps, then the Background, Glass and Dark mode of the one chosen in their list, what is the same for every app,
// Areas to keep, Cover blur and Areas to cover. The editing itself is EffectsEditor's.
public sealed partial class EffectsPage : UserControl, ISettingsPage
{
    // The window the preview stands for, for fits that keep a picture's own size: 1280 wide, as the old window's.
    private const double PreviewScale = 480.0 / 1280;
    private const int MostTiles = 400;

    private readonly SettingsSession _session;
    private readonly EffectsEditor _editor;
    private readonly BackgroundPictures _pictures = new();
    private string[]? _running;
    // The chosen app's own background is on and would show: the preview takes files only then.
    private bool _backgroundOn;
    private string _appsShown = "", _previewShown = "";
    private bool _loading;

    internal EffectsPage(SettingsSession session)
    {
        _session = session;
        _editor = new EffectsEditor(() => session.Draft.Current, change => session.Change(change, this));
        InitializeComponent();
        PageParts.NameCardControls(Content);
        AutomationProperties.SetName(NewApp, UiText.T("programs.nameHint"));
        AddApp.Content = PageParts.ButtonText(UiText.T("common.add"));
        RemoveApp.Content = PageParts.ButtonText(UiText.T("common.remove"));
        ChooseFile.Content = PageParts.ButtonText(UiText.T("common.add"));
        RemoveItem.Content = PageParts.ButtonText(UiText.T("settings.backgrounds.clear"));
        RemoveKept.Content = PageParts.ButtonText(UiText.T("common.remove"));
        RemoveCovered.Content = PageParts.ButtonText(UiText.T("common.remove"));
        AutomationProperties.SetName(ChooseFile, UiText.T("settings.backgrounds.file") + ": " + PageParts.ButtonText(UiText.T("common.add")));
        AutomationProperties.SetName(RemoveItem, UiText.T("settings.backgrounds.file") + ": " + PageParts.ButtonText(UiText.T("settings.backgrounds.clear")));
        AutomationProperties.SetName(RemoveApp, UiText.T("settings.backgrounds.title") + ": " + PageParts.ButtonText(UiText.T("common.remove")));
        AutomationProperties.SetName(RemoveKept, UiText.T("settings.keptAreas.title") + ": " + PageParts.ButtonText(UiText.T("common.remove")));
        AutomationProperties.SetName(RemoveCovered, UiText.T("settings.coveredAreas.title") + ": " + PageParts.ButtonText(UiText.T("common.remove")));
        string[] textColors = [UiText.T("settings.effects.textColor.asItIs"), UiText.T("settings.effects.textColor.light"), UiText.T("settings.effects.textColor.dark")];
        GlassTextColor.ItemsSource = textColors;
        ItemTextColor.ItemsSource = textColors.ToArray();
        Fit.ItemsSource = new[]
        {
            UiText.T("settings.backgrounds.fill"), UiText.T("settings.backgrounds.fitWhole"), UiText.T("settings.backgrounds.stretch"),
            UiText.T("settings.backgrounds.tile"), UiText.T("settings.backgrounds.center"),
        };
        Order.ItemsSource = new[] { UiText.T("settings.backgrounds.order.inOrder"), UiText.T("settings.backgrounds.order.shuffle") };
        SwitchAt.ItemsSource = new[] { UiText.T("settings.backgrounds.switch.videoEnds"), UiText.T("settings.backgrounds.switch.timed") };
        Minutes.ItemsSource = BackgroundChoice.MinuteChoices.Select(minutes => minutes.ToString(System.Globalization.CultureInfo.CurrentCulture)).ToList();

        Load();
        Wire();
    }

    // Back from File Explorer, say, where a file may have been moved or put back.
    internal void CameBack() => _ = LookForGone();

    public IEnumerable<(string Text, FrameworkElement Target)> Searchable =>
    [
        (UiText.T("settings.backgrounds.title"), AppList), (UiText.T("settings.backgrounds.file"), ChooseFile),
        (UiText.T("settings.apps.ownBackground"), OwnBackground), (UiText.T("settings.backgrounds.fit").TrimEnd(':', '：'), Fit),
        (UiText.T("settings.backgrounds.sound").TrimEnd(':', '：'), Sound), (UiText.T("settings.backgrounds.speed").TrimEnd(':', '：'), Speed),
        (UiText.T("settings.backgrounds.brightness").TrimEnd(':', '：'), Brightness), (UiText.T("settings.backgrounds.ownGlass"), ItemOwnGlass),
        (UiText.T("settings.backgrounds.order").TrimEnd(':', '：'), BackgroundCard), (UiText.T("settings.apps.ownGlass"), GlassPage),
        (UiText.T("settings.effects.background").TrimEnd(':', '：'), GlassPage), (UiText.T("settings.effects.text").TrimEnd(':', '：'), GlassText),
        (UiText.T("settings.effects.fade").TrimEnd(':', '：'), GlassFade), (UiText.T("settings.effects.textColor").TrimEnd(':', '：'), GlassTextColor),
        (UiText.T("settings.effects.shadow").TrimEnd(':', '：'), GlassShadow), (UiText.T("settings.effects.shadowWidth").TrimEnd(':', '：'), GlassShadowWidth),
        (UiText.T("settings.apps.ownDark"), DarkPage), (UiText.T("settings.dark.page").TrimEnd(':', '：'), DarkPage),
        (UiText.T("settings.dark.text").TrimEnd(':', '：'), DarkText), (UiText.T("settings.dark.colors").TrimEnd(':', '：'), DarkColors),
        (UiText.T("settings.effects.layeredGlass"), LayeredGlass), (UiText.T("settings.dark.detect"), DetectDark),
        (UiText.T("settings.dark.followsWindows"), FollowsWindows),
        (UiText.T("settings.effects.clickWatch"), ClickWatch), (UiText.T("settings.effects.bringBack"), BringBack),
        (UiText.T("settings.backgrounds.soundInFront"), SoundInFront),
        (UiText.T("settings.backgrounds.pauseFullScreen"), PauseFullScreen), (UiText.T("settings.backgrounds.pauseSaver"), PauseSaver),
        (UiText.T("settings.keptAreas.title"), KeptList),
        (UiText.T("settings.coverBlur.strength").TrimEnd(':', '：'), BlurStrength), (UiText.T("settings.coverBlur.tint").TrimEnd(':', '：'), TintBox),
        (UiText.T("settings.coverBlur.tintAmount").TrimEnd(':', '：'), TintAmount),
        (UiText.T("settings.coveredAreas.title"), CoveredList),
    ];

    public void Load()
    {
        _editor.Keep();
        Show();
        _ = LookForGone();
    }

    // From a window's menu: its app chosen; what to bring into view.
    internal FrameworkElement ShowBackgroundOf(string program)
    {
        _editor.Show(program);
        Show();
        return BackgroundHeading;
    }

    private void Wire()
    {
        AppList.SelectionChanged += (_, _) =>
        {
            if (_loading || AppList.SelectedIndex < 0) return;
            IReadOnlyList<string> apps = _editor.Apps;
            _editor.Choose(AppList.SelectedIndex == 0 || AppList.SelectedIndex > apps.Count ? null : apps[AppList.SelectedIndex - 1]);
            Show();
        };
        AppList.KeyDown += (_, args) =>
        {
            if (args.Key != VirtualKey.Delete || _editor.App is null) return;
            args.Handled = true;
            Edit(_editor.Remove);
        };
        NewApp.TextChanged += (sender, args) =>
        {
            AddApp.IsEnabled = sender.Text.Trim().Length > 0;
            PageParts.Suggest(sender, args, ref _running);
        };
        NewApp.QuerySubmitted += (sender, args) => AddTyped(args.ChosenSuggestion as string ?? sender.Text);
        AddApp.Click += (_, _) => AddTyped(NewApp.Text);
        RemoveApp.Click += (_, _) =>
        {
            Edit(_editor.Remove);
            if (!RemoveApp.IsEnabled) AppList.Focus(FocusState.Programmatic); // Back at Every app, which stays.
        };

        OwnBackground.Toggled += (_, _) => Edit(() => _editor.SetOwnBackground(OwnBackground.IsOn));
        Preview.Tapped += (_, _) => _ = ChooseFiles();
        Preview.DragOver += (_, args) =>
            args.AcceptedOperation = _backgroundOn && args.DataView.Contains(StandardDataFormats.StorageItems) ? DataPackageOperation.Copy : DataPackageOperation.None;
        Preview.Drop += async (_, args) =>
        {
            if (!_backgroundOn || !args.DataView.Contains(StandardDataFormats.StorageItems)) return;
            IReadOnlyList<IStorageItem> items = await args.DataView.GetStorageItemsAsync();
            if (items is [{ Path: { Length: > 0 } file }] && BackdropText.Takes(file)) Edit(() => _editor.AddItem(file));
        };
        ChooseFile.Click += (_, _) => _ = ChooseFiles();
        AddLink.Click += async (_, _) =>
        {
            if (await Dialogs.Link(this) is { } link) Edit(() => _editor.AddItem(link));
        };
        // Chosen in WinScreen's picker, which knows the windows; the item comes back for the app shown now.
        AddWindow.Click += (_, _) => _session.Send(new SettingsMessage(SettingsKind.Run, Text: SettingsAction.PickBackgroundWindow));
        void Picked(SettingsMessage message)
        {
            if (message.Kind == SettingsKind.WindowPicked && message.Text is { } window && BackdropText.IsWindowText(window) && _backgroundOn)
                Edit(() =>
                {
                    if (!_editor.ReplaceClosedWindow(window)) _editor.AddItem(window);
                });
        }
        Loaded += (_, _) => _session.Received += Picked;
        Unloaded += (_, _) => _session.Received -= Picked;
        RemoveItem.Click += (_, _) => Edit(_editor.RemoveItem);
        ItemUp.Click += (_, _) => Edit(() => _editor.MoveItem(-1));
        ItemDown.Click += (_, _) => Edit(() => _editor.MoveItem(1));
        ItemList.SelectionChanged += (_, _) =>
        {
            if (_loading || ItemList.SelectedIndex < 0) return;
            _editor.ChooseItem(ItemList.SelectedIndex);
            Show();
        };
        ItemList.KeyDown += (_, args) =>
        {
            if (args.Key != VirtualKey.Delete || ItemList.SelectedIndex < 0) return;
            args.Handled = true;
            Edit(_editor.RemoveItem);
        };
        Order.SelectionChanged += (_, _) => Chosen(Order, at => _editor.ChangeBackground(choice => choice with { Order = (BackdropOrder)at }));
        SwitchAt.SelectionChanged += (_, _) => Chosen(SwitchAt, at => _editor.ChangeBackground(choice => choice with { Switch = (BackdropSwitch)at }));
        Minutes.SelectionChanged += (_, _) =>
            Chosen(Minutes, at => _editor.ChangeBackground(choice => choice with { PictureMinutes = BackgroundChoice.MinuteChoices[at] }));
        Fit.SelectionChanged += (_, _) => Chosen(Fit, at => _editor.ChangeItem(item => item with { Fit = (BackdropFit)at }));
        Sound.Changed += value => Edit(() => _editor.ChangeItem(item => item with { Volume = value }));
        Speed.Changed += value => Edit(() => _editor.ChangeItem(item => item with { Speed = value }));
        Brightness.Changed += value => Edit(() => _editor.ChangeItem(item => item with { Brightness = value }));
        ItemOwnGlass.Toggled += (_, _) => Edit(() => _editor.SetItemOwnGlass(ItemOwnGlass.IsOn));
        ItemPage.Changed += value => Edit(() => _editor.ChangeItemGlass(glass => glass with { PagePercent = value }));
        ItemText.Changed += value => Edit(() => _editor.ChangeItemGlass(glass => glass with { TextPercent = value }));
        ItemFade.Changed += value => Edit(() => _editor.ChangeItemGlass(glass => glass with { FadeRangePercent = EffectPreferences.FadeStored(value) }));
        ItemTextColor.SelectionChanged += (_, _) => Chosen(ItemTextColor, at => _editor.ChangeItemGlass(glass => glass with { TextColor = (GlassText)at }));
        ItemShadow.Changed += value => Edit(() => _editor.ChangeItemGlass(glass => glass with { ShadowPercent = value }));
        ItemShadowWidth.Changed += value => Edit(() => _editor.ChangeItemGlass(glass => glass with { ShadowWidth = value }));
        ApplyAll.Click += (_, _) => Edit(_editor.ApplyToAll);

        OwnGlass.Toggled += (_, _) => Edit(() => _editor.SetOwnPart(OwnGlass.IsOn, dark: false));
        OwnDark.Toggled += (_, _) => Edit(() => _editor.SetOwnPart(OwnDark.IsOn, dark: true));
        GlassPage.Changed += value => Glass(levels => levels with { BackgroundPercent = value });
        GlassText.Changed += value => Glass(levels => levels with { TextPercent = value });
        GlassFade.Changed += value => Glass(levels => levels with { FadeRangePercent = EffectPreferences.FadeStored(value) });
        GlassTextColor.SelectionChanged += (_, _) => Chosen(GlassTextColor, at => _editor.ChangeGlass(levels => levels with { TextColor = (GlassText)at }, dark: false));
        GlassShadow.Changed += value => Glass(levels => levels with { ShadowPercent = value });
        GlassShadowWidth.Changed += value => Glass(levels => levels with { ShadowWidth = value });
        DarkPage.Changed += value => Edit(() => _editor.ChangeGlass(levels => levels with { DarkPagePercent = value }, dark: true));
        DarkText.Changed += value => Edit(() => _editor.ChangeGlass(levels => levels with { DarkTextPercent = value }, dark: true));
        DarkColors.Changed += value => Edit(() => _editor.ChangeGlass(levels => levels with { DarkColorsPercent = value }, dark: true));

        LayeredGlass.Toggled += (_, _) =>
        {
            Change(settings => settings.Effects = settings.Effects with { LayeredGlass = LayeredGlass.IsOn });
            if (!_loading) Show();
        };
        DetectDark.Toggled += (_, _) => Change(settings => settings.DetectAlreadyDark = DetectDark.IsOn);
        FollowsWindows.Toggled += (_, _) => Change(settings => settings.DarkFollowsWindows = FollowsWindows.IsOn);
        ClickWatch.Toggled += (_, _) => Change(settings => settings.StopEffectsWithoutClicks = ClickWatch.IsOn);
        BringBack.Toggled += (_, _) => Change(settings => settings.BringBackEffects = BringBack.IsOn);
        SoundInFront.Toggled += (_, _) => Change(settings => settings.Backgrounds = settings.Backgrounds with { SoundOnlyInFront = SoundInFront.IsOn });
        PauseFullScreen.Toggled += (_, _) => Change(settings => settings.Backgrounds = settings.Backgrounds with { PauseInFullScreen = PauseFullScreen.IsOn });
        PauseSaver.Toggled += (_, _) => Change(settings => settings.Backgrounds = settings.Backgrounds with { PauseOnBatterySaver = PauseSaver.IsOn });
        BlurStrength.Changed += value => ChangeBlur(effects => effects with { CoverStrengthPercent = value });
        TintAmount.Changed += value => ChangeBlur(effects => effects with { CoverTintPercent = value });
        TintBox.TextChanged += (_, _) =>
        {
            if (!_loading && ColorText.Parse(TintBox.Text) is { } color) ChangeBlur(effects => effects with { CoverTintHex = ColorText.Hex(color) });
        };
        TintColors.Click += async (_, _) =>
        {
            if (await Dialogs.PickColor(this, ColorText.Parse(TintBox.Text) ?? System.Drawing.Color.Black) is { } picked) TintBox.Text = ColorText.Hex(picked);
        };
        BlurSample.SizeChanged += (_, _) => ShowBlur();

        KeptList.SelectionChanged += (_, _) => RemoveKept.IsEnabled = KeptList.SelectedIndex >= 0;
        KeptList.KeyDown += (_, args) =>
        {
            if (args.Key != VirtualKey.Delete || KeptList.SelectedIndex < 0) return;
            args.Handled = true;
            RemoveKeptChosen();
        };
        RemoveKept.Click += (_, _) => RemoveKeptChosen();

        CoveredList.SelectionChanged += (_, _) => RemoveCovered.IsEnabled = CoveredList.SelectedIndex >= 0;
        CoveredList.KeyDown += (_, args) =>
        {
            if (args.Key != VirtualKey.Delete || CoveredList.SelectedIndex < 0) return;
            args.Handled = true;
            RemoveCoveredChosen();
        };
        RemoveCovered.Click += (_, _) => RemoveCoveredChosen();
    }

    private void Edit(Action edit)
    {
        if (_loading) return;
        edit();
        Show();
    }

    private void Chosen(ComboBox box, Action<int> chosen)
    {
        if (box.SelectedIndex >= 0) Edit(() => chosen(box.SelectedIndex));
    }

    private void Glass(Func<AppGlassLevels, AppGlassLevels> changed) => Edit(() => _editor.ChangeGlass(changed, dark: false));

    private void Change(Action<AppSettings> change)
    {
        if (!_loading) _session.Change(change, this);
    }

    private void AddTyped(string typed)
    {
        PageParts.Emptied(NewApp);
        Edit(() => _editor.Add(typed));
    }

    private void RemoveKeptChosen()
    {
        if (KeptList.SelectedIndex < 0) return;
        int at = KeptList.SelectedIndex;
        bool hadKeyboard = RemoveKept.FocusState != FocusState.Unfocused;
        Edit(() => _editor.RemoveKept(_session.Draft.Current.KeptAreas.Apps[at].Program));
        int left = _session.Draft.Current.KeptAreas.Apps.Count;
        if (left > 0) KeptList.SelectedIndex = Math.Min(at, left - 1);
        if (hadKeyboard && !RemoveKept.IsEnabled) KeptList.Focus(FocusState.Programmatic);
    }

    private void RemoveCoveredChosen()
    {
        if (CoveredList.SelectedIndex < 0) return;
        int at = CoveredList.SelectedIndex;
        bool hadKeyboard = RemoveCovered.FocusState != FocusState.Unfocused;
        Edit(() => _editor.RemoveCovered(_session.Draft.Current.CoveredAreas.Apps[at].Program));
        int left = _session.Draft.Current.CoveredAreas.Apps.Count;
        if (left > 0) CoveredList.SelectedIndex = Math.Min(at, left - 1);
        if (hadKeyboard && !RemoveCovered.IsEnabled) CoveredList.Focus(FocusState.Programmatic);
    }

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    private void Show()
    {
        bool was = _loading;
        _loading = true;
        try
        {
            ShowApps();
            ShowBackground();
            ShowGlass();
            ShowEveryApp();
            ShowKept();
            ShowCovered();
        }
        finally { _loading = was; }
    }

    private void ShowApps()
    {
        IReadOnlyList<string> apps = _editor.Apps;
        (string Name, string Detail, string File)[] rows =
        [
            (UiText.T("settings.backgrounds.everyApp"), _editor.DetailOf(null), _editor.ChoiceOf(null).File),
            .. apps.Select(app => (app, _editor.DetailOf(app), _editor.ChoiceOf(app).File)),
        ];
        bool first = true;
        string shown = string.Join("\n", rows.Select(row => row.Name + "\t" + row.Detail + "\t" + row.File));
        if (shown != _appsShown)
        {
            _appsShown = shown;
            AppList.Items.Clear();
            foreach ((string name, string detail, string file) in rows)
            {
                AppList.Items.Add(AppRow(name, detail, file, every: first));
                first = false;
            }
        }
        int at = _editor.App is null ? 0 : 1 + apps.ToList().FindIndex(app => EffectsEditor.SameApp(app, _editor.App));
        if (AppList.SelectedIndex != at) AppList.SelectedIndex = at;
        RemoveApp.IsEnabled = _editor.App is not null;
    }

    // Whose it is, with its icon (Every app: a sign for all of them), and its file, with a small picture of it.
    private ListViewItem AppRow(string name, string detail, string file, bool every)
    {
        var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 6, 0, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AppIcons.Size) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(every ? new FontIcon { Glyph = "\uE71D", FontSize = 16, VerticalAlignment = VerticalAlignment.Center } : AppIcons.For(name));
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock { Text = detail, Style = (Style)Application.Current.Resources["CardNote"], TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(words, 1);
        row.Children.Add(words);
        var image = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var thumbnail = new Border { Style = (Style)Application.Current.Resources["Thumbnail"], Child = image };
        Grid.SetColumn(thumbnail, 2);
        row.Children.Add(thumbnail);
        if (file.Length > 0 && !_editor.Gone.Contains(file)) _ = Thumbnail(image, file);
        var item = new ListViewItem { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(item, name + ", " + detail);
        return item;
    }

    private async Task Thumbnail(Image image, string file)
    {
        if (await _pictures.Of(file, 160) is { } picture) image.Source = picture.Source;
    }

    private void ShowBackground()
    {
        string name = _editor.App ?? UiText.T("settings.backgrounds.everyApp");
        BackgroundHeading.Text = string.Format(UiText.T("settings.effects.backgroundFor"), name);
        GlassHeading.Text = string.Format(UiText.T("settings.effects.glassFor"), name);
        DarkHeading.Text = string.Format(UiText.T("settings.effects.darkFor"), name);
        // Without fading Glass only plain Glass shows a background, and only apps with areas to keep get that.
        AppSettings settings = _session.Draft.Current;
        bool works = settings.Effects.LayeredGlass || (_editor.App is { } program ? settings.KeptAreas.For(program).Count > 0 : settings.KeptAreas.Apps.Count > 0);
        BackgroundFadeOff.Visibility = Shown(!works);
        OwnBackgroundCard.IsEnabled = works;
        bool own = _backgroundOn = _editor.OwnBackground && works;
        OwnBackgroundCard.Visibility = Shown(_editor.App is not null);
        OwnBackground.IsOn = own;

        BackgroundChoice choice = _editor.Choice;
        IReadOnlyList<BackgroundItem> items = choice.Items;
        BackgroundItem? item = _editor.Item;
        bool chosen = item is not null, several = items.Count > 1;
        bool video = chosen && BackdropText.IsVideoText(item!.File);
        ChooseFile.IsEnabled = AddLink.IsEnabled = AddWindow.IsEnabled = own;
        RemoveItem.IsEnabled = own && chosen;
        // The list shows from the first item on, so one picture, video or window reads the same as several.
        ItemUp.Visibility = ItemDown.Visibility = Shown(items.Count > 0);
        ItemUp.IsEnabled = own && _editor.ItemAt > 0;
        ItemDown.IsEnabled = own && _editor.ItemAt < items.Count - 1;
        FileDetail.Text = _editor.DetailOf(_editor.App);
        string[] texts = [.. items.Select(_editor.ItemText)];
        if (ItemList.ItemsSource is not string[] listed || !listed.SequenceEqual(texts)) ItemList.ItemsSource = texts;
        if (items.Count > 0 && ItemList.SelectedIndex != _editor.ItemAt) ItemList.SelectedIndex = _editor.ItemAt;
        ItemFrame.Visibility = Shown(items.Count > 0);
        ItemList.IsEnabled = own;
        foreach (SettingsCard card in new[] { OrderCard, SwitchCard, MinutesCard, ApplyAllCard })
        {
            card.Visibility = Shown(several);
            card.IsEnabled = own;
        }
        Order.SelectedIndex = (int)choice.Order;
        SwitchAt.SelectedIndex = (int)choice.Switch;
        // The nearest choice to a number from elsewhere.
        Minutes.SelectedIndex = Array.IndexOf(BackgroundChoice.MinuteChoices,
            BackgroundChoice.MinuteChoices.MinBy(minutes => Math.Abs(minutes - choice.PictureMinutes)));
        BackgroundItem shown = item ?? new BackgroundItem();
        Fit.SelectedIndex = (int)shown.Fit;
        Sound.Value = shown.Volume;
        Speed.Value = Math.Clamp(shown.Speed, BackgroundItem.SlowestSpeed, BackgroundItem.FastestSpeed);
        Brightness.Value = Math.Clamp(shown.Brightness, BackgroundItem.DimmestBrightness, 100);
        FitCard.IsEnabled = BrightnessCard.IsEnabled = own && chosen;
        SoundCard.IsEnabled = own && video;
        SpeedCard.IsEnabled = own && (video || chosen && BackdropText.Kind(item!.File) == ".gif");

        ItemOwnGlassCard.Visibility = Shown(chosen);
        ItemOwnGlassCard.IsEnabled = own && settings.Effects.LayeredGlass;
        ItemOwnGlass.IsOn = item?.GlassLevels is not null;
        // Only while it has its own: otherwise they would repeat the Glass levels below.
        ItemGlassCards.Visibility = Shown(item?.GlassLevels is not null);
        foreach (SettingsCard card in ItemGlassCards.Children.OfType<SettingsCard>()) card.IsEnabled = own && settings.Effects.LayeredGlass;
        ItemGlass glass = _editor.ItemGlassShown;
        ItemPage.Value = glass.PagePercent;
        ItemText.Value = glass.TextPercent;
        ItemFade.Value = EffectPreferences.FadeShown(glass.FadeRangePercent);
        ItemTextColor.SelectedIndex = (int)glass.TextColor;
        ItemShadow.Value = Math.Clamp(glass.ShadowPercent, 0, 100);
        ItemShadowWidth.Value = Math.Clamp(glass.ShadowWidth, TextShadowLevels.Thinnest, TextShadowLevels.Widest);
        ShowPreview(item, own);
    }

    // With nothing chosen, a link or a file that is gone, it says so; otherwise a window over the picture, placed by its fit.
    private void ShowPreview(BackgroundItem? item, bool own)
    {
        Preview.Opacity = own ? 1 : 0.5;
        string? empty = item is null ? UiText.T("settings.backgrounds.drop")
            : BackdropText.IsLinkText(item.File) ? string.Format(UiText.T("settings.backgrounds.linkPreview"), item.File.Trim())
            : BackdropText.IsWindowText(item.File) ? string.Format(_editor.Gone.Contains(item.File)
                ? UiText.T("settings.backgrounds.windowClosedPreview") : UiText.T("settings.backgrounds.windowPreview"), BackdropText.WindowProgram(item.File))
            : _editor.Gone.Contains(item.File) ? string.Format(UiText.T("settings.backgrounds.missingPreview"), Path.GetFileName(item.File))
            : null;
        PreviewEmpty.Visibility = PreviewDash.Visibility = Shown(empty is not null);
        PreviewWindow.Visibility = Shown(empty is null);
        PreviewText.Text = empty ?? "";
        AutomationProperties.SetHelpText(Preview, empty ?? Path.GetFileName(item!.File));
        string key = empty is null ? item!.File + "|" + item.Fit : "";
        if (key == _previewShown) return;
        _previewShown = key;
        PreviewPicture.Children.Clear();
        if (empty is null) _ = DrawPicture(item!, key);
    }

    private async Task DrawPicture(BackgroundItem item, string key)
    {
        if (await _pictures.Of(item.File, 720) is not { } picture || key != _previewShown) return;
        var window = new System.Drawing.Size(1280, (int)(Preview.Height / PreviewScale));
        System.Drawing.RectangleF place = BackdropText.Place(item.Fit, new System.Drawing.Size(picture.Width, picture.Height), window);
        double left = place.X * PreviewScale, top = place.Y * PreviewScale, width = place.Width * PreviewScale, height = place.Height * PreviewScale;
        if (width <= 0 || height <= 0) return;
        PreviewPicture.Clip = new RectangleGeometry { Rect = new global::Windows.Foundation.Rect(0, 0, Preview.Width, Preview.Height) };
        int across = item.Fit == BackdropFit.Tile ? (int)Math.Ceiling(Preview.Width / width) : 1;
        int down = item.Fit == BackdropFit.Tile ? (int)Math.Ceiling(Preview.Height / height) : 1;
        if (across * down > MostTiles) (across, down) = (1, 1);
        for (int x = 0; x < across; x++)
            for (int y = 0; y < down; y++)
            {
                var image = new Image { Source = picture.Source, Width = width, Height = height, Stretch = Stretch.Fill };
                Canvas.SetLeft(image, left + x * width);
                Canvas.SetTop(image, top + y * height);
                PreviewPicture.Children.Add(image);
            }
    }

    private async Task ChooseFiles()
    {
        if (!_backgroundOn || App.Window is not { } window) return;
        string[] pictures = [.. BackdropText.Pictures, .. BackdropText.Animations];
        var picker = new FileOpenPicker(window.AppWindow.Id);
        picker.FileTypeChoices.Add(UiText.T("settings.backgrounds.files"), [.. pictures, .. BackdropText.Videos]);
        picker.FileTypeChoices.Add(UiText.T("settings.backgrounds.pictures"), pictures);
        picker.FileTypeChoices.Add(UiText.T("settings.backgrounds.videos"), [.. BackdropText.Videos]);
        string[] folders = [.. _editor.Folders];
        // A folder on a share that is gone takes seconds to say so.
        if (await Task.Run(() => folders.FirstOrDefault(Directory.Exists)) is { } folder) picker.SuggestedFolder = folder;
        IReadOnlyList<PickFileResult> chosen = await picker.PickMultipleFilesAsync();
        if (chosen.Count == 0) return;
        foreach (PickFileResult file in chosen) _editor.AddItem(file.Path);
        Show();
    }

    // Away from the UI thread, once each time: a file on a share that is gone takes seconds to say so.
    private async Task LookForGone()
    {
        string[] files = [.. _editor.Files], windows = [.. _editor.ChosenWindows];
        HashSet<string> gone = await Task.Run(() => files.Where(file => !File.Exists(file)).ToHashSet(StringComparer.OrdinalIgnoreCase));
        gone.UnionWith(windows.Where(NativeMethods.WindowClosed));
        if (gone.SetEquals(_editor.Gone)) return;
        _editor.Gone.Clear();
        _editor.Gone.UnionWith(gone);
        _pictures.Forget();
        _previewShown = "";
        _appsShown = "";
        Show();
    }

    private void ShowGlass()
    {
        bool app = _editor.App is not null;
        OwnGlassCard.Visibility = OwnDarkCard.Visibility = Shown(app);
        GlassGpuNote.Visibility = DarkGpuNote.Visibility = Shown(!app);
        OwnGlass.IsOn = _editor.OwnGlass;
        OwnDark.IsOn = _editor.OwnDark;
        AppGlassLevels shown = _editor.GlassShown;
        GlassPage.Value = shown.BackgroundPercent;
        GlassText.Value = shown.TextPercent;
        GlassFade.Value = EffectPreferences.FadeShown(shown.FadeRangePercent);
        GlassTextColor.SelectedIndex = (int)shown.TextColor;
        GlassShadow.Value = Math.Clamp(shown.ShadowPercent, 0, 100);
        GlassShadowWidth.Value = Math.Clamp(shown.ShadowWidth, TextShadowLevels.Thinnest, TextShadowLevels.Widest);
        DarkPage.Value = Math.Clamp(shown.DarkPagePercent, 0, EffectPreferences.MostDarkPage);
        DarkText.Value = Math.Clamp(shown.DarkTextPercent, 0, 100);
        DarkColors.Value = Math.Clamp(shown.DarkColorsPercent, 0, 100);
        // Levels are for fading Glass only: the other kinds show the page colour or nothing.
        bool fades = _session.Draft.Current.Effects.LayeredGlass;
        GlassFadeOff.Visibility = Shown(!fades);
        OwnGlassCard.IsEnabled = fades;
        foreach (SettingsCard card in new[] { GlassPageCard, GlassTextCard, GlassFadeCard, GlassTextColorCard, GlassShadowCard, GlassShadowWidthCard })
            card.IsEnabled = _editor.OwnGlass && fades;
        foreach (SettingsCard card in new[] { DarkPageCard, DarkTextCard, DarkColorsCard }) card.IsEnabled = _editor.OwnDark;
    }

    private void ShowEveryApp()
    {
        AppSettings settings = _session.Draft.Current;
        LayeredGlass.IsOn = settings.Effects.LayeredGlass;
        DetectDark.IsOn = settings.DetectAlreadyDark;
        FollowsWindows.IsOn = settings.DarkFollowsWindows;
        ClickWatch.IsOn = settings.StopEffectsWithoutClicks;
        BringBack.IsOn = settings.BringBackEffects;
        SoundInFront.IsOn = settings.Backgrounds.SoundOnlyInFront;
        PauseFullScreen.IsOn = settings.Backgrounds.PauseInFullScreen;
        PauseSaver.IsOn = settings.Backgrounds.PauseOnBatterySaver;
        CoverLook look = settings.Effects.Cover;
        BlurStrength.Value = look.StrengthPercent;
        TintAmount.Value = look.TintPercent;
        if (ColorText.Parse(TintBox.Text) != look.Tint) TintBox.Text = ColorText.Hex(look.Tint);
        ShowBlur();
    }

    // Only the swatch and the preview: a slider being dragged is never set from here.
    private void ChangeBlur(Func<EffectPreferences, EffectPreferences> change)
    {
        if (_loading) return;
        Change(settings => settings.Effects = change(settings.Effects));
        ShowBlur();
    }

    private int _blurShown;

    // The sample's right part blurred on the processor as covers blur at this display's scaling: the same steps as the
    // graphics card's blur, so close to what covers show.
    private async void ShowBlur()
    {
        int asked = ++_blurShown;
        CoverLook look = _session.Draft.Current.Effects.Cover;
        TintSwatch.Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(255, look.Tint.R, look.Tint.G, look.Tint.B));
        if (BlurSample.XamlRoot is not { } root || BlurSample.ActualWidth < 1) return;
        try
        {
            var render = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
            await render.RenderAsync(BlurSample);
            if (asked != _blurShown) return;
            byte[] bytes = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(await render.GetPixelsAsync());
            if (asked != _blurShown) return;
            int width = render.PixelWidth, height = render.PixelHeight;
            if (width < 2 || height < 2 || bytes.Length < width * height * 4) return;
            int[] pixels = new int[width * height];
            Buffer.BlockCopy(bytes, 0, pixels, 0, pixels.Length * 4);
            int left = (int)Math.Round(width * (1 - BlurShown.Width / BlurSample.ActualWidth));
            var part = new System.Drawing.Rectangle(left, 0, width - left, height);
            CoverPixels.Blur(pixels, width, height, width, part, (float)root.RasterizationScale, look);
            var shown = new Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap(part.Width, part.Height);
            using (Stream into = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsStream(shown.PixelBuffer))
                for (int y = 0; y < part.Height; y++)
                {
                    byte[] row = new byte[part.Width * 4];
                    Buffer.BlockCopy(pixels, (y * width + left) * 4, row, 0, row.Length);
                    into.Write(row);
                }
            shown.Invalidate();
            BlurShown.Source = shown;
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Diagnostics.Log.Swallowed(failure);
        }
    }

    private void ShowCovered()
    {
        string[] texts = [.. _session.Draft.Current.CoveredAreas.Apps.Select(app => $"{app.Program} ({app.Areas.Count})")];
        if (CoveredList.ItemsSource is not string[] listed || !listed.SequenceEqual(texts)) CoveredList.ItemsSource = texts;
        CoveredList.Visibility = Shown(texts.Length > 0);
        CoveredEmpty.Visibility = Shown(texts.Length == 0);
        RemoveCovered.IsEnabled = CoveredList.SelectedIndex >= 0;
    }

    private void ShowKept()
    {
        string[] texts = [.. _session.Draft.Current.KeptAreas.Apps.Select(app => $"{app.Program} ({app.Areas.Count})")];
        if (KeptList.ItemsSource is not string[] listed || !listed.SequenceEqual(texts)) KeptList.ItemsSource = texts;
        KeptList.Visibility = Shown(texts.Length > 0);
        KeptEmpty.Visibility = Shown(texts.Length == 0);
        RemoveKept.IsEnabled = KeptList.SelectedIndex >= 0;
    }
}
