using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using WinScreen.Link;
using WinScreen.Localization;
using WinScreen.Settings;
using WinScreen.SettingsApp.Pages;
using Rectangle = System.Drawing.Rectangle;

namespace WinScreen.SettingsApp;

// What each page gives the window: reading the settings again after WinScreen changed some, and what search finds.
internal interface ISettingsPage
{
    void Load();

    IEnumerable<(string Text, FrameworkElement Target)> Searchable { get; }
}

public sealed partial class SettingsWindow : Window
{
    // The page order is the old window's (and --settings-page's): General, Picture-in-Picture, Effects, Anchors,
    // Appearance, Mouse gestures, Toolbar, Actions and shortcuts, Apps, Saved setups. Pages not built yet are left out.
    private static readonly (int Index, Func<string> Title, string Glyph, Func<SettingsSession, UIElement> Make)[] PageKinds =
    [
        (0, () => UiText.T("settings.general"), "", session => new GeneralPage(session)),
        (1, () => UiText.T("pip.open"), "", session => new PipPage(session)),
        (2, () => UiText.T("settings.backgrounds"), "", session => new EffectsPage(session)),
        (3, () => UiText.T("anchors.settings.title"), "", session => new AnchorsPage(session)),
        (4, () => UiText.T("settings.customization"), "", session => new AppearancePage(session)),
        (5, () => UiText.T("gestures.title"), "", session => new GesturesPage(session)),
        (6, () => UiText.T("toolbar.settings.title"), "", session => new ToolbarPage(session)),
        (7, () => UiText.T("features.title"), "", session => new ActionsPage(session)),
        (8, () => UiText.T("settings.programs"), "", session => new AppsPage(session)),
        (9, () => UiText.T("settings.savedSetups"), "", session => new SetupsPage(session)),
    ];

    private const int EffectsPageIndex = 2;
    private const int OpenWidth = 1000, OpenHeight = 660, LeastWidth = 500, LeastHeight = 400;

    private readonly SettingsSession _session;
    private readonly bool _quiet;
    private readonly Dictionary<int, UIElement> _pages = [];
    private readonly HashSet<int> _stale = [];

    internal nint Handle { get; }

    // Closed while the program has another window open, it is only hidden.
    internal Func<bool> Hides { get; init; } = () => false;

    internal bool IsShown { get; private set; }

    internal bool Maximized => AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };

    internal FrameworkElement Over => Root;

    internal SettingsWindow(SettingsSession session, int page, bool quiet)
    {
        _session = session;
        _quiet = quiet;
        InitializeComponent();
        Handle = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
        Title = UiText.T("settings.window.title");
        string icon = Path.Combine(AppContext.BaseDirectory, "WinScreen.ico");
        AppWindow.SetIcon(icon);
        TitleIcon.Source = new BitmapImage(new Uri(icon));
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            double scale = NativeMethods.GetDpiForWindow(Handle) / 96.0;
            presenter.PreferredMinimumWidth = (int)(LeastWidth * scale);
            presenter.PreferredMinimumHeight = (int)(LeastHeight * scale);
        }
        Place();
        Root.ActualThemeChanged += (_, _) => FollowTheme();
        Root.Loaded += (_, _) => Root.XamlRoot.Changed += (_, _) => FitColumn(PageArea, null!); // Another display's scale.
        foreach ((int index, Func<string> title, string glyph, _) in PageKinds)
            PageList.MenuItems.Add(new NavigationViewItem { Content = title(), Tag = index, Icon = AppIcons.Glyph(glyph, 16) }); // In colour, as the old window's list.
        ShowPage(page);
        ApplyLook();
        FollowTheme();

        session.Received += Received;
        session.Merged += () =>
        {
            ApplyLook();
            _stale.Clear();
            foreach (UIElement shown in _pages.Values) (shown as ISettingsPage)?.Load();
        };
        // Other pages read the settings again when next shown: a slider dragged on one page changes them many times a second.
        session.ChangedHere += from =>
        {
            foreach ((int index, UIElement built) in _pages)
                if (!ReferenceEquals(built, from)) _stale.Add(index);
        };
        session.Applied += (problems, failed) =>
            ShowStatus(failed ?? (problems.Count == 0 ? null : string.Join(Environment.NewLine, problems.Select(problem => problem.Message))));
        AppWindow.Closing += (_, args) =>
        {
            Leave();
            if (!Hides()) return;
            args.Cancel = true;
            AppWindow.Hide();
        };
        // Closed by WinScreen (close) or by Windows too, not only from its title bar.
        Closed += (_, _) => Leave();
        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated)
                foreach (EffectsPage page in _pages.Values.OfType<EffectsPage>()) page.CameBack();
        };
        AppWindow.Changed += (_, _) => RememberNormal();
        RememberNormal();
    }

    internal void Show()
    {
        IsShown = true;
        if (_quiet) AppWindow.Show(activateWindow: false);
        else Activate();
        // Its first showing can come out maximized (Windows 11 build 26300, placed and restored before); a second
        // restore holds.
        if (!_openMaximized && AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized } presenter)
            presenter.Restore(activateWindow: !_quiet);
    }

    // Opened again while hidden: as it was left, on the page asked for. WinScreen's activate follows.
    internal void ShowAgain(int page)
    {
        ShowPage(page);
        if (IsShown) return;
        IsShown = true;
        AppWindow.Show();
    }

    internal void BringForward()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
        NativeMethods.SetForegroundWindow(Handle);
    }

    // Where it was last, if that is still on a screen; otherwise 1000 x 660 centred on its display.
    private void Place()
    {
        double scale = NativeMethods.GetDpiForWindow(Handle) / 96.0;
        SettingsPlacement? last = _session.Draft.Current.SettingsWindowPlacement?.OnScreen(WorkAreas());
        if (last is null)
        {
            RectInt32 area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            int width = Math.Min((int)(OpenWidth * scale), area.Width), height = Math.Min((int)(OpenHeight * scale), area.Height);
            AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
            return;
        }
        _normal = new RectInt32(last.X, last.Y, last.Width, last.Height);
        AppWindow.MoveAndResize(_normal.Value);
        _openMaximized = last.Maximized;
        if (last.Maximized && AppWindow.Presenter is OverlappedPresenter presenter) presenter.Maximize();
    }

    // FindAll's list can't be enumerated (InvalidCastException, then the program ends); by index it works.
    private static List<Rectangle> WorkAreas()
    {
        IReadOnlyList<DisplayArea> areas = DisplayArea.FindAll();
        var found = new List<Rectangle>(areas.Count);
        for (int i = 0; i < areas.Count; i++)
        {
            RectInt32 area = areas[i].WorkArea;
            found.Add(new Rectangle(area.X, area.Y, area.Width, area.Height));
        }
        return found;
    }

    private RectInt32? _normal;
    private bool _openMaximized;

    // Where it is when neither maximized nor minimized: what comes back next time.
    private void RememberNormal()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
            _normal = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
    }

    private SettingsPlacement? Placement() =>
        _normal is { } normal
            ? new SettingsPlacement(normal.X, normal.Y, normal.Width, normal.Height,
                AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized })
            : null;

    // Closed or hidden: a change still settling goes, then where it was. Shortcut capture ends, and a dialog open in it
    // goes as Cancel (hidden, nobody could answer it, and the next would wait for it).
    private void Leave()
    {
        if (!IsShown) return;
        IsShown = false;
        foreach (ActionsPage actions in _pages.Values.OfType<ActionsPage>()) actions.Leave();
        Dialogs.HideIn(Root.XamlRoot);
        Search.Text = "";
        _session.SettingsClosed(Placement());
    }

    private void ShowPage(int index)
    {
        var item = PageList.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(item => (int)item.Tag == index)
                   ?? PageList.MenuItems.OfType<NavigationViewItem>().First();
        PageList.SelectedItem = item;
        Open((int)item.Tag);
    }

    private void PageChosen(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem { Tag: int index }) Open(index);
    }

    private void Open(int index)
    {
        if (!_pages.TryGetValue(index, out UIElement? page))
        {
            _pages[index] = page = PageKinds.First(kind => kind.Index == index).Make(_session);
            if (page is ActionsPage actions) actions.GoTo += ShowPage;
        }
        if (_stale.Remove(index)) (page as ISettingsPage)?.Load();
        if (ReferenceEquals(PageHost.Content, page)) return;
        PageHost.Content = page;
        PageTitle.Text = PageKinds.First(kind => kind.Index == index).Title();
        PageScroll.ChangeView(null, 0, null, disableAnimation: true);
        _session.Send(new SettingsMessage(SettingsKind.Page, Number: index));
    }

    // Windows 11 Settings: the title and every card start at one left edge, the column at most PageColumnWidth wide and
    // centred, at least Side from either edge, starting on a whole pixel at any scale. Set as widths, not left to
    // alignment: a page wider than the column then can't move off it.
    private const double Side = 36;

    private void FitColumn(object sender, SizeChangedEventArgs args)
    {
        double room = PageArea.ActualWidth;
        double width = Math.Max(0, Math.Min((double)Application.Current.Resources["PageColumnWidth"], room - 2 * Side));
        double scale = Root.XamlRoot?.RasterizationScale ?? 1;
        width = Math.Floor(width * scale) / scale;
        double left = Math.Round((room - width) / 2 * scale) / scale;
        PageTitle.Width = PageHost.Width = Status.Width = width;
        PageTitle.Margin = new Thickness(left, 24, 0, 4);
        PageScroll.Padding = new Thickness(left, 0, 0, 36);
        Status.Margin = new Thickness(left, 0, 0, 12);
    }

    private void ApplyLook() => Look.Apply(this, Root, Backing, _session.Draft.Current);

    private void FollowTheme() => Look.FollowTheme(this, Root);

    internal void LookChanged() => ApplyLook();

    internal void ShowStatus(string? text)
    {
        Status.Message = text ?? "";
        Status.Severity = InfoBarSeverity.Informational;
        Status.IsOpen = !string.IsNullOrEmpty(text);
    }

    private void Received(SettingsMessage message)
    {
        switch (message.Kind)
        {
            case SettingsKind.Theme:
                Look.Theme(Root, _session.Draft.Current, message);
                break;
            case SettingsKind.ShowBackground when message.Text is { Length: > 0 } program:
                ShowPage(EffectsPageIndex);
                if (_pages.TryGetValue(EffectsPageIndex, out UIElement? page) && page is EffectsPage effects) ScrollTo(effects.ShowBackgroundOf(program), focus: false);
                break;
        }
    }

    private readonly List<(string Text, int Page, FrameworkElement Target)> _found = [];

    private void SearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        _found.Clear();
        string text = sender.Text.Trim();
        if (text.Length > 0)
            foreach ((int index, _, _, _) in PageKinds)
            {
                if (!_pages.TryGetValue(index, out UIElement? page)) _pages[index] = page = PageKinds.First(kind => kind.Index == index).Make(_session);
                foreach ((string name, FrameworkElement target) in ((ISettingsPage)page).Searchable)
                    if (name.Contains(text, StringComparison.CurrentCultureIgnoreCase)) _found.Add((name, index, target));
            }
        sender.ItemsSource = _found.Select(found => found.Text).Distinct().ToList();
        // The first match is shown as typing goes on, and the keyboard stays in the box.
        if (_found.Count > 0) Reveal(_found[0], focus: false);
    }

    private void SearchChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is string text && _found.FirstOrDefault(found => found.Text == text) is { Target: not null } chosen) Reveal(chosen, focus: true);
    }

    private void SearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is null && _found.Count > 0) Reveal(_found[0], focus: true);
    }

    private void Reveal((string Text, int Page, FrameworkElement Target) found, bool focus)
    {
        ShowPage(found.Page);
        ScrollTo(found.Target, focus);
    }

    // After the page is laid out (a page just opened isn't yet), and as a scroll of its own: opening a page scrolls it to
    // the top, and the last scroll asked for wins.
    private void ScrollTo(FrameworkElement target, bool focus) =>
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            PageScroll.UpdateLayout();
            if (PageScroll.Content is UIElement content)
            {
                double top = target.TransformToVisual(content).TransformPoint(new global::Windows.Foundation.Point(0, 0)).Y;
                PageScroll.ChangeView(null, Math.Max(0, top - PageScroll.ViewportHeight * 0.2), null, disableAnimation: true);
            }
            if (focus) target.Focus(FocusState.Programmatic);
        });
}
