using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using WinScreen.Link;
using WinScreen.Localization;
using WinScreen.Settings;

namespace WinScreen.SettingsApp.Pages;

// Every action in the groups the menus use, a card each with its shortcut changed right in its box, and the ways to act
// with the mouse, whose switches are on their own pages.
public sealed partial class ActionsPage : UserControl, ISettingsPage
{
    private const int GesturesPage = 5, AppearancePage = 4;
    private static readonly IReadOnlyDictionary<AppCommand, string> DefaultHotkeys = new AppSettings().Hotkeys;

    private enum Show { All, WithShortcut, NoShortcut, Changed, NotWorking }

    private sealed record ActionCard(AppCommand Command, SettingsCard Card, TextBox Box, Button Reset, TextBlock State, string Name);

    private sealed record MouseCard(SettingsCard Card, TextBlock State, string Name, Func<AppSettings, string> Gesture, Func<AppSettings, bool> On);

    private readonly SettingsSession _session;
    private readonly List<ActionCard> _actions = [];
    private readonly List<MouseCard> _mouse = [];
    private readonly Dictionary<ActionGroup, TextBlock> _headings = [];
    private readonly TextBlock _mouseHeading;
    private Dictionary<AppCommand, string> _problems = [];
    private ActionCard? _editing;
    private string _editingWas = "";
    private bool _listening;
    private bool _capturing;
    private bool _loading;

    internal event Action<int>? GoTo;

    internal ActionsPage(SettingsSession session)
    {
        _session = session;
        InitializeComponent();
        PageParts.NameCardControls(Content);
        SearchBox.PlaceholderText = UiText.T("actions.search");
        AutomationProperties.SetName(SearchBox, UiText.T("actions.search"));
        Filter.ItemsSource = new[] { UiText.T("actions.filter.all"), UiText.T("actions.filter.shortcut"), UiText.T("actions.filter.noShortcut"), UiText.T("actions.filter.changed"), UiText.T("actions.filter.problems") };
        Filter.SelectedIndex = 0;
        AutomationProperties.SetName(Filter, UiText.T("actions.filter"));

        foreach (ActionGroup group in Enum.GetValues<ActionGroup>())
        {
            var heading = new TextBlock { Text = CommandCatalog.GroupName(group), Style = (Style)Application.Current.Resources["SectionHeading"] };
            _headings[group] = heading;
            Groups.Children.Add(heading);
            foreach (AppCommand command in CommandCatalog.All.Where(command => CommandCatalog.GroupOf(command) == group))
                Groups.Children.Add(MakeAction(command).Card);
        }
        _mouseHeading = new TextBlock { Text = UiText.T("actions.group.mouse"), Style = (Style)Application.Current.Resources["SectionHeading"] };
        Groups.Children.Add(_mouseHeading);
        MakeMouse(UiText.T("features.moveResize"), settings => string.Format(UiText.T("features.dragShortcut"), settings.ModifierKey == ModifierKey.Win ? "Win" : "Alt"),
            settings => settings.ModifierDrag, GesturesPage);
        MakeMouse(UiText.T("features.windowMenu"), settings => settings.WindowMenuGesture switch
        {
            WindowMenuGesture.CtrlShiftRightClick => UiText.T("gestures.menu.ctrlShiftRight"),
            WindowMenuGesture.CtrlMiddleClick => UiText.T("gestures.menu.ctrlMiddle"),
            _ => UiText.T("gestures.menu.ctrlRight"),
        }, settings => settings.WindowMenu, GesturesPage);
        MakeMouse(UiText.T("features.opacityWheel"), _ => UiText.T("features.wheelShortcut"), settings => settings.OpacityWheel, AppearancePage);
        Load();

        Sheet.Toggled += (_, _) => Change(settings => settings.ShortcutSheet = Sheet.IsOn);
        SearchBox.TextChanged += (_, _) => ShowFound();
        SearchBox.PreviewKeyDown += ListenForSearch;
        SearchBox.LostFocus += (_, _) => StopListening();
        PressKeys.Click += (_, _) =>
        {
            _listening = true;
            SearchBox.Text = "";
            SearchBox.PlaceholderText = UiText.T("actions.pressKeys.listening");
            SearchBox.Focus(FocusState.Programmatic);
            Capture();
        };
        // The list closes first: rows coming and going under it as it closed could leave it open.
        Filter.SelectionChanged += (_, _) =>
        {
            Filter.IsDropDownOpen = false;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ShowFound);
        };
        ResetAll.Click += async (_, _) =>
        {
            if (!await Dialogs.Ask(this, UiText.T("actions.resetAll"), UiText.T("actions.resetAll.ask"))) return;
            foreach (ActionCard action in _actions) SetShortcut(action, DefaultHotkeys.GetValueOrDefault(action.Command, ""));
        };
        _session.Received += Received;
        _session.Applied += (problems, _) =>
        {
            _problems = problems.GroupBy(problem => problem.Command).ToDictionary(same => same.Key, same => same.First().Message);
            ShowStates();
        };
        Unloaded += (_, _) => Leave();
    }

    // Left for another page, or Settings closed or hidden: no box records.
    internal void Leave()
    {
        _editing = null;
        StopListening();
        Capture();
    }

    public IEnumerable<(string Text, FrameworkElement Target)> Searchable =>
    [
        (UiText.T("features.title"), SearchBox), (UiText.T("actions.sheet"), Sheet), (UiText.T("actions.resetAll"), ResetAll),
        .. _actions.Select(action => (action.Name, (FrameworkElement)action.Box)),
    ];

    public void Load()
    {
        _loading = true;
        try
        {
            AppSettings settings = _session.Draft.Current;
            Sheet.IsOn = settings.ShortcutSheet;
            // A shortcut is whole as soon as it is pressed, so a box always shows the settings' own, refused ones put back too.
            foreach (ActionCard action in _actions) action.Box.Text = settings.Hotkeys.GetValueOrDefault(action.Command, "");
            ShowStates();
        }
        finally { _loading = false; }
    }

    private ActionCard MakeAction(AppCommand command)
    {
        string name = CommandCatalog.Name(command).Replace("&", "");
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        header.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        if (CommandCatalog.IsExperimental(command))
            header.Children.Add(new Border
            {
                Child = new TextBlock { Text = UiText.T("common.experimental"), Style = (Style)Application.Current.Resources["CardNote"] },
                Padding = new Thickness(6, 1, 6, 2), CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center,
                Style = (Style)Application.Current.Resources["Tag"],
            });
        var box = new TextBox { IsReadOnly = true, Width = 170, IsSpellCheckEnabled = false };
        AutomationProperties.SetName(box, name);
        var reset = new Button
        {
            Content = new FontIcon { Glyph = "", FontSize = 14 }, Padding = new Thickness(8, 6, 8, 6), Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetName(reset, $"{name}: {UiText.T("actions.reset")}");
        var state = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, MaxWidth = 190, TextWrapping = TextWrapping.Wrap };
        var parts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        parts.Children.Add(state);
        parts.Children.Add(box);
        parts.Children.Add(reset);
        var card = new SettingsCard { Header = header, Content = parts };
        AutomationProperties.SetName(card, name);
        var action = new ActionCard(command, card, box, reset, state, name);
        _actions.Add(action);

        box.GotFocus += (_, _) =>
        {
            _editing = action;
            _editingWas = box.Text;
            Capture();
        };
        box.LostFocus += (_, _) =>
        {
            if (ReferenceEquals(_editing, action)) _editing = null;
            Capture();
        };
        box.PreviewKeyDown += (_, args) => CaptureKey(action, args);
        reset.Click += (_, _) => SetShortcut(action, DefaultHotkeys.GetValueOrDefault(command, ""));
        return action;
    }

    private void MakeMouse(string name, Func<AppSettings, string> gesture, Func<AppSettings, bool> on, int page)
    {
        var state = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var go = new Button { Content = PageParts.ButtonText(UiText.T("actions.goToSetting")) };
        AutomationProperties.SetName(go, $"{name}: {UiText.T("actions.goToSetting")}");
        go.Click += (_, _) => GoTo?.Invoke(page);
        var parts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        parts.Children.Add(state);
        parts.Children.Add(go);
        var card = new SettingsCard { Header = name, Content = parts };
        _mouse.Add(new MouseCard(card, state, name, gesture, on));
        Groups.Children.Add(card);
    }

    private static (bool Control, bool Alt, bool Shift, bool Win) Held()
    {
        static bool Down(VirtualKey key) => NativeMethods.KeyDown((int)key);
        return (Down(VirtualKey.Control), Down(VirtualKey.Menu), Down(VirtualKey.Shift), Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows));
    }

    private static bool IsModifier(VirtualKey key) => key is VirtualKey.Control or VirtualKey.Shift or VirtualKey.Menu or VirtualKey.LeftWindows
        or VirtualKey.RightWindows or VirtualKey.LeftControl or VirtualKey.RightControl or VirtualKey.LeftShift or VirtualKey.RightShift
        or VirtualKey.LeftMenu or VirtualKey.RightMenu;

    // The keys pressed in a box are its new shortcut; Esc puts back what it had, Delete takes it away.
    private void CaptureKey(ActionCard action, KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.Tab) return;
        args.Handled = true;
        (bool control, bool alt, bool shift, bool win) = Held();
        bool held = control || alt || shift || win;
        if (!held && args.Key == VirtualKey.Escape) { SetShortcut(action, _editingWas); ShowNote(null); return; }
        if (!held && args.Key == VirtualKey.Enter) return;
        if (!held && args.Key is VirtualKey.Delete or VirtualKey.Back) { SetShortcut(action, ""); ShowNote(null); return; }
        if (IsModifier(args.Key)) return;
        int key = (int)args.Key;
        bool usable = control || alt || win || ShortcutText.IsFunctionKey(key);
        if (usable) SetShortcut(action, ShortcutText.Format(key, control, alt, shift, win));
        ShowNote(usable ? null : UiText.T("hotkeys.modifierRequired"));
    }

    private void SetShortcut(ActionCard action, string shortcut)
    {
        if (action.Box.Text == shortcut && _session.Draft.Current.Hotkeys.GetValueOrDefault(action.Command, "") == shortcut) return;
        action.Box.Text = shortcut;
        _problems.Remove(action.Command);
        Change(settings => settings.Hotkeys[action.Command] = shortcut);
        ShowStates();
    }

    private void ListenForSearch(object sender, KeyRoutedEventArgs args)
    {
        if (!_listening) return;
        args.Handled = true;
        if (IsModifier(args.Key)) return;
        (bool control, bool alt, bool shift, bool win) = Held();
        if (args.Key == VirtualKey.Escape && !(control || alt || shift || win)) { StopListening(); return; }
        int key = (int)args.Key;
        if (!win && !control && !alt && !ShortcutText.IsFunctionKey(key)) return;
        StopListening();
        SearchBox.Text = ShortcutText.Format(key, control, alt, shift, win);
        SearchBox.SelectionStart = SearchBox.Text.Length;
    }

    private void StopListening()
    {
        if (!_listening) return;
        _listening = false;
        SearchBox.PlaceholderText = UiText.T("actions.search");
        Capture();
    }

    // WinScreen hands its own shortcuts over while a box records or Press keys listens. Focus is reported late (a box
    // can say it lost the keyboard after Press keys began), so what is sent follows the state, not each event.
    private void Capture()
    {
        bool wanted = _listening || _editing is not null;
        if (wanted == _capturing) return;
        _capturing = wanted;
        _session.Send(new SettingsMessage(wanted ? SettingsKind.CaptureBegin : SettingsKind.CaptureEnd));
    }

    // One of WinScreen's own shortcuts, pressed while a box records: Windows gives it to WinScreen, which sends it here.
    private void Received(SettingsMessage message)
    {
        switch (message.Kind)
        {
            case SettingsKind.CaptureKey when message.Text is { Length: > 0 } shortcut:
                if (_listening)
                {
                    StopListening();
                    SearchBox.Text = shortcut;
                }
                else if (_editing is { } action && action.Box.FocusState != FocusState.Unfocused)
                {
                    SetShortcut(action, shortcut);
                    ShowNote(null);
                }
                break;
            case SettingsKind.HotkeyFree when message.Text == SearchBox.Text.Trim() && Shown() == 0:
                ShowNote(string.Format(message.Flag ? UiText.T("actions.keys.free") : UiText.T("actions.keys.taken"), message.Text));
                break;
        }
    }

    private string StateOf(AppCommand command, string shortcut, AppSettings settings) =>
        _problems.GetValueOrDefault(command) ??
        (CommandCatalog.IsExperimental(command) && !settings.ExperimentalFeatures ? UiText.T("actions.state.experimental") :
         shortcut.Length == 0 ? UiText.T("features.unassigned") :
         _session.Registered.Contains(command.ToString()) ? UiText.T("actions.registered") : UiText.T("actions.unavailable"));

    private bool NotWorking(AppCommand command, string shortcut) =>
        _problems.ContainsKey(command) || shortcut.Length > 0 && !_session.Registered.Contains(command.ToString());

    private bool Changed(AppCommand command, string shortcut) => shortcut != DefaultHotkeys.GetValueOrDefault(command, "");

    private string AlsoIn(AppCommand command, AppSettings settings)
    {
        var places = new List<string>();
        if (CommandCatalog.InWindowMenu(command)) places.Add(UiText.T("actions.place.windowMenu"));
        if (CommandCatalog.ForView(command)) places.Add(UiText.T("actions.place.viewMenu"));
        if (CommandCatalog.InTrayMenu(command)) places.Add(UiText.T("actions.place.tray"));
        if (settings.ShowToolbar)
        {
            List<AppCommand> bar = settings.Toolbar.Buttons;
            if (bar.Contains(command) ||
                command is AppCommand.OpacityUp or AppCommand.OpacityDown && bar.Contains(AppCommand.ToggleDefaultOpacity) ||
                CommandCatalog.ArrangeMenu.Contains(command) && bar.Contains(AppCommand.Arrange))
                places.Add(UiText.T("actions.place.toolbar"));
        }
        if (command == AppCommand.ShowWindowMenu && settings.WindowMenu) places.Add(_mouse[1].Gesture(settings));
        if (command is AppCommand.OpacityUp or AppCommand.OpacityDown && settings.OpacityWheel) places.Add(UiText.T("features.wheelShortcut"));
        return places.Count == 0 ? UiText.T("actions.alsoIn.none")
            : string.Format(UiText.T("actions.alsoIn"), string.Join(UiText.T("actions.alsoIn.separator"), places));
    }

    private void ShowStates()
    {
        AppSettings settings = _session.Draft.Current;
        foreach (ActionCard action in _actions)
        {
            string shortcut = action.Box.Text;
            action.State.Text = StateOf(action.Command, shortcut, settings);
            action.State.Style = (Style)Application.Current.Resources[_problems.ContainsKey(action.Command) ? "ProblemNote" : "CardNote"];
            action.Card.Description = AlsoIn(action.Command, settings);
            action.Reset.Visibility = Changed(action.Command, shortcut) ? Visibility.Visible : Visibility.Collapsed;
        }
        foreach (MouseCard mouse in _mouse)
        {
            mouse.Card.Description = mouse.Gesture(settings);
            mouse.State.Text = mouse.On(settings) ? UiText.T("features.enabled") : UiText.T("features.disabled");
            mouse.State.Style = (Style)Application.Current.Resources["CardNote"];
        }
        ResetAll.IsEnabled = _actions.Any(action => Changed(action.Command, action.Box.Text));
        ShowFound();
    }

    private int Shown() => _actions.Count(action => action.Card.Visibility == Visibility.Visible) + _mouse.Count(mouse => mouse.Card.Visibility == Visibility.Visible);

    // Searching by keys compares keys, so Ctrl+Alt+T never finds Ctrl+Alt+Shift+T.
    private void ShowFound()
    {
        AppSettings settings = _session.Draft.Current;
        string query = SearchBox.Text.Trim();
        bool byKeys = ShortcutText.TryParse(query, out uint modifiers, out int key);
        var filter = (Show)Math.Max(0, Filter.SelectedIndex);
        bool Found(params string[] values) => query.Length == 0 || values.Any(value => value.Contains(query, StringComparison.CurrentCultureIgnoreCase));
        foreach (ActionCard action in _actions)
        {
            string shortcut = action.Box.Text;
            bool shown = filter switch
            {
                Show.WithShortcut => shortcut.Length > 0,
                Show.NoShortcut => shortcut.Length == 0,
                Show.Changed => Changed(action.Command, shortcut),
                Show.NotWorking => NotWorking(action.Command, shortcut),
                _ => true,
            } && (byKeys
                ? ShortcutText.TryParse(shortcut, out uint theirs, out int theirKey) && theirs == modifiers && theirKey == key
                : Found(action.Name, shortcut, action.State.Text));
            action.Card.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        }
        foreach (MouseCard mouse in _mouse)
        {
            bool on = mouse.On(settings);
            bool shown = filter switch { Show.All => true, Show.WithShortcut => on, Show.NoShortcut => !on, _ => false } && !byKeys &&
                         Found(mouse.Name, mouse.Gesture(settings), mouse.State.Text);
            mouse.Card.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        }
        foreach ((ActionGroup group, TextBlock heading) in _headings)
            heading.Visibility = _actions.Any(action => CommandCatalog.GroupOf(action.Command) == group && action.Card.Visibility == Visibility.Visible)
                ? Visibility.Visible : Visibility.Collapsed;
        _mouseHeading.Visibility = _mouse.Any(mouse => mouse.Card.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;

        if (Shown() > 0) ShowNote(Note.Tag as string == "problem" ? Note.Text : null);
        else if (byKeys)
        {
            ShowNote(null);
            _session.Send(new SettingsMessage(SettingsKind.IsHotkeyFree, Text: query));
        }
        else ShowNote(UiText.T("actions.search.none"));
    }

    private void ShowNote(string? text)
    {
        Note.Text = text ?? "";
        Note.Tag = text == UiText.T("hotkeys.modifierRequired") ? "problem" : null;
        Note.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Change(Action<AppSettings> change)
    {
        if (!_loading) _session.Change(change, this);
    }
}
