using static WinScreen.Localization.UiText;
using System.Runtime.InteropServices;
using WinScreen.Anchors;
using WinScreen.Dark;
using WinScreen.Hotkeys;
using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Windows;
using WinScreen.Updates;
using WinScreen.Link;

namespace WinScreen.Tray;

public sealed partial class TrayApplication : ApplicationContext
{
    private const int MenuTextLimit = 60;
    private const int BalloonMilliseconds = 3000;
    private const int HookSilenceSeconds = 2;

    private readonly WindowController _windows;
    private readonly WindowPlacer _placer;
    private readonly CommandTable _commands;
    private readonly Dictionary<int, (CommandLineExit Exit, long At)> _commandLineResults = [];
    private int _commandLineTicket;
    private readonly MouseGestures _modifierDrag;
    private nint _hookForeground;
    private bool _hookForegroundExcluded;
    private Point _hookCursor;
    private long _hookAwayAt; // When the person was last seen away (Stopwatch ticks), so coming back isn't a dropped hook.
    private bool _hookReported;
    private readonly AppSettings _settings;
    private readonly string _settingsPath;
    private readonly HotkeyHost _hotkeys;
    private readonly NotifyIcon _tray = new();
    private readonly StartWithWindows _startup;
    private readonly DarkMode _dark = new();
    private readonly AnchorSet _anchors = new();
    private readonly AutomaticAnchors _automaticAnchors;
    private readonly RecoveryWatcher _recoveryWatcher;
    private readonly AppRole _role;
    private HelperLink.OrdinaryEnd? _helper;
    private HelperLink.HelperEnd? _ordinary;
    private System.Windows.Forms.Timer? _helperCheck;
    private int _helperStarts;
    private readonly Glass.ContentEffects _content;
    private readonly PinBorders _borders = new();
    private readonly ActionFlash _flash = new();
    private readonly SnapPreview _snapPreview = new();
    private ShortcutSheet? _shortcutSheet;
    private readonly Dictionary<nint, ShrinkTile> _shrunk = [];
    private readonly Dictionary<nint, PipWindow> _pips = [];
    private readonly List<PipWindow> _viewsInOrder = [];
    private readonly System.Windows.Forms.Timer _menuGuard = new() { Interval = 100 };
    private readonly Dictionary<nint, WindowIdentity> _setupDone = [];
    private readonly Dictionary<nint, WindowIdentity> _setupNone = [];
    private readonly SavedViews _savedViews = new();
    private readonly Dictionary<nint, long> _setupRetryAt = [];
    // So a new window can draw before it's judged dark.
    private readonly Dictionary<nint, long> _setupFirstSeen = [];
    // What a setup couldn't do the first time, tried once more; and what was said about it, said once.
    private readonly Dictionary<nint, HashSet<SetupPart>> _setupLeft = [];
    private readonly Dictionary<nint, HashSet<string>> _setupTold = [];
    private const long NewWindowDrawsWithin = 6000;
    private readonly ToolStripMenuItem _targetTitle = new();
    private readonly ToolStripMenuItem _statusItem = new();
    private string _lastStatus = T("tray.noActions");
    private WindowIdentity? _lastIdentity;
    private nint _menuWindow;
    private WindowIdentity? _menuIdentity;
    private nint _croppingWindow;
    private readonly WindowToolbar _toolbar;
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 250 };
    private readonly ProgramSound _sound;
    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 30_000 };
    private readonly AutomaticUpdates _updates;
    private bool _updatesWereOn;
    private SettingsWindow? _settingsWindow;
    private SettingsHost? _settingsHost;
    private PipSourcePicker? _picker;
    // A crop or the areas kept as they are: one choice over a window at a time.
    private Form? _cropping;
    private WindowMenuHost? _windowMenu;

    internal TrayApplication(WindowController windows, AppSettings settings, string settingsPath, ProgramSound? sound = null,
        int? settingsPage = null, AppRole? role = null, StartWithWindows? startup = null)
    {
        // Tests pass a key and task list of their own: this PC's sign-in entry and task are the person's.
        _startup = startup ?? new StartWithWindows();
        _role = role ?? (ProcessInfo.SelfElevated ? AppRole.Elevated : AppRole.Ordinary);
        _hotkeys = new HotkeyHost(AppRoles.HostTitle(_role));
        _recoveryWatcher = _role == AppRole.Helper ? new RecoveryWatcher([AppRoles.HelperArgument]) : new RecoveryWatcher();
        AskToRestart = (views, changed) => AskInSettings(T("settings.language.restart"), views, changed, () => RestartForLanguage(asked: true));
        AskToRestartAsAdministrator = (views, changed) =>
            AskInSettings(T("settings.admin.restart"), views, changed, () => RestartAsAdministrator(asked: true));
        _windows = windows;
        _sound = sound ?? new ProgramSound(Native.AudioSessions.Instance, null);
        _placer = new WindowPlacer(windows);
        _commands = new CommandTable(CommandAreas());
        _modifierDrag = new MouseGestures(CanDrag, _placer.Remember);
        _settings = settings;
        Pip.PipHoverApps.Preferences = settings.PipHover;
        Pip.PipOriginalApps.Programs = settings.PipOriginalPrograms;
        _settingsPath = settingsPath;
        // Update news stays out of Last result, where it could replace a failure someone needs to read.
        _updates = new AutomaticUpdates(RehearsedUpdate.Version is { } rehearsed ? _ => new RehearsedUpdate(rehearsed) : VelopackUpdateSession.Create, message =>
        {
            if (_settings.Notifications == NotificationMode.All)
                Balloon(T("updates.title"), message, ToolTipIcon.None);
        }, TellAboutVersion);
        _toolbar = new WindowToolbar(CanUseToolbar, IsOn, IsAvailable, Run) { OpenMenu = ShowToolbarMenu, ByPosition = ToolbarByPosition };
        _ = _toolbar.Handle;
        _updates.Progress += step =>
        {
            if (!_toolbar.IsHandleCreated || _toolbar.IsDisposed) return;
            try { _toolbar.BeginInvoke(() => ShowUpdateProgress(step)); }
            catch (InvalidOperationException closing) { Diagnostics.Log.Swallowed(closing); }
        };
        _modifierDrag.MenuEligible = CanOpenWindowMenu;
        // A hook lost in the middle of a drag is put back at once, not at the watch's next look two seconds later.
        _modifierDrag.HookSilent = () => _toolbar.BeginInvoke(() => { if (_modifierDrag.Active) _modifierDrag.Reinstall(); });
        _modifierDrag.MenuRequested = (window, point) => _toolbar.BeginInvoke(() =>
        {
            Diagnostics.Log.Event("menu.gesture", ("outcome", MenuGestureOutcome.Claimed), ("decidedMs", _modifierDrag.LastMenuDecision.TotalMilliseconds),
                ("program", Diagnostics.LogValue.ProgramOf(window)));
            ShowWindowMenu(window, point);
        });
        _modifierDrag.MenuTurnedAway = window => _toolbar.BeginInvoke(() =>
            Diagnostics.Log.Event("menu.gesture", ("outcome", MenuGestureOutcome.TurnedAway), ("decidedMs", _modifierDrag.LastMenuDecision.TotalMilliseconds),
                ("program", Diagnostics.LogValue.ProgramOf(window)), ("class", Diagnostics.LogValue.ClassOf(window))));
        _modifierDrag.OutsidePressed = point => _toolbar.BeginInvoke(() => _windowMenu?.OutsidePress(point));
        _dark.Ignore(_toolbar.Handle);
        _ = _flash.Handle;
        _dark.Ignore(_flash.Handle);
        _ = _snapPreview.Handle;
        _dark.Ignore(_snapPreview.Handle);
        _modifierDrag.SnapPreview = area => _toolbar.BeginInvoke(() => _snapPreview.ShowAt(area));
        _dark.Notice += text => Alert(T("window.dark"), text, ToolTipIcon.Info);
        _modifierDrag.OpacityEligible = CanChangeOpacity;
        _modifierDrag.OpacityRequested = (window, steps) =>
        {
            WindowIdentity identity;
            try { identity = WindowIdentity.Capture(window); }
            catch (WindowOperationException) { return; }
            _shortcutSheet?.Cancel();
            _toolbar.BeginInvoke(() =>
            {
                if (!_settings.OpacityWheel || !identity.Matches() || !CanChangeOpacity(window)) return;
                try { ShowOpacity(window, _windows.ChangeOpacity(window, steps * WindowController.OpacityStep)); }
                catch (Exception failure) when (IsExpected(failure)) { Alert(T("errors.operation.title"), failure.Message); }
            });
        };
        _windows.ConcealmentChanged += _recoveryWatcher.Follow;
        _content = new Glass.ContentEffects(_windows);
        _borders.OverlayOf = window => _content.OverlayOf(window) is var overlay and not 0 ? overlay : _dark.OverlayOf(window);
        _content.Problem += text => Alert(T("errors.operation.title"), text);
        _windows.ChangeUndone += (_, text) => Alert(T("errors.operation.title"), text, ToolTipIcon.Info);
        _content.Created += handle => _dark.Ignore(handle);
        _content.LevelsChanged += () => _dark.SetLevels(_content.LevelsOf);
        _dark.SetLevels(_content.LevelsOf);
        _automaticAnchors = new AutomaticAnchors(_anchors, CanHaveAutomaticAnchor, () => Paused || FullScreenNow() != FullScreenState.None,
            _windows.LiftedWhileCovered);
        _anchors.Created += _dark.Ignore;
        _anchors.HasView = _pips.ContainsKey;
        _anchors.SetOffTaskbar = (window, off) =>
        {
            if (off) _windows.TakeOffTaskbar(window);
            else _windows.PutBackOnTaskbar(window);
        };
        _anchors.IsOffTaskbar = _windows.IsOffTaskbar;
        _anchors.ShowRequested += window =>
        {
            if (_pips.TryGetValue(window, out var pip)) pip.GoToSource();
            else if (!WindowInfo.IsHiddenForView(window))
            {
                if (User32.IsIconic(window)) User32.ShowWindow(window, User32.SW_RESTORE);
                User32.SetForegroundWindow(window);
            }
        };

        _hotkeys.Pressed += id =>
        {
            // Pressed in one of Settings' shortcut boxes, it is the shortcut being typed there, not a command.
            if (_settingsHost is { } host && host.TakesShortcutsFrom(User32.GetForegroundWindow()))
            {
                host.Captured(_settings.Hotkeys.GetValueOrDefault((AppCommand)id, ""));
                return;
            }
            if (_settingsWindow is { IsDisposed: false } settings &&
                settings.TakeShortcut(_settings.Hotkeys.GetValueOrDefault((AppCommand)id, "")))
                return;
            Run((AppCommand)id, TargetOf(User32.GetForegroundWindow()));
        };
        _hotkeys.CloseRequested += ExitThread;
        // WinScreen started again, from its shortcut or the taskbar.
        if (_role != AppRole.Helper)
        {
            Launch.LetIn(_hotkeys.Handle);
            _hotkeys.OpenSettingsRequested += () => _toolbar.BeginInvoke(() => OpenSettings());
        }
        // A command from the command line runs just after its message is answered, never inside it (see CommandLine).
        _hotkeys.CopyDataReceived = data =>
        {
            if (CommandLine.Received(data) is { } request)
            {
                int ticket = ++_commandLineTicket;
                _toolbar.BeginInvoke(() => RunFromCommandLine(request.Command, request.Target,
                    exit => _commandLineResults[ticket] = (exit, Environment.TickCount64)));
                return ticket;
            }
            if (CommandLine.AskedFor(data) is { } asked)
            {
                // A result nobody has asked for in a minute belongs to a script that gave up.
                foreach (int stale in _commandLineResults.Where(pair => Environment.TickCount64 - pair.Value.At > 60000).Select(pair => pair.Key).ToArray())
                    _commandLineResults.Remove(stale);
                return _commandLineResults.Remove(asked, out var result) ? (int)result.Exit : CommandLine.Pending;
            }
            return null;
        };

        _tray.Icon = LoadIcon();
        _tray.Text = "WinScreen";
        _tray.BalloonTipClicked += (_, _) =>
        {
            Action? action = _balloonAction;
            _balloonAction = null;
            action?.Invoke();
        };
        _tray.ContextMenuStrip = BuildMenu();
        // A view being used directly has its original under it, ready for clicks. Opening WinScreen's own
        // menu or Settings ends that first, and they stay above every view.
        _tray.ContextMenuStrip.Opening += (_, _) => EndVisits();
        WinScreen.Windows.TopLayer.Above = AppWindowsAbove;
        // A backstop for anything lifted to the top while the menu is open, by WinScreen or anyone else.
        _menuGuard.Tick += (_, _) => WinScreen.Windows.TopLayer.KeepAbove();
        _tray.ContextMenuStrip.Opened += (_, _) => _menuGuard.Start();
        _tray.ContextMenuStrip.Closed += (_, _) =>
        {
            if (_windowMenu is not { IsDisposed: false }) _menuGuard.Stop();
            WinScreen.Windows.TopLayer.KeepAbove();
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                OpenSettings();
        };
        _tray.Visible = _role != AppRole.Helper; // The helper speaks through the ordinary copy's icon.
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += FollowWindowsTheme;
        Microsoft.Win32.SystemEvents.SessionEnding += PutBackForSessionEnd;
        Microsoft.Win32.SystemEvents.SessionEnded += FinishRecordings;
        // A replay left by a WinScreen that ended without its own exit.
        if (_role != AppRole.Helper) _ = Task.Run(() => Pip.PipWindow.ClearOldReplays());
        ShowStatus();

        bool firstRun = !_settings.WelcomeShown;
        IReadOnlyList<HotkeyProblem> problems = StartUp();
        if (_role != AppRole.Helper)
        {
            if (!firstRun)
                problems = problems.Where(problem => !TypesTextByDefault(problem.Command)).ToArray();
            if (problems.Count > 0)
                Alert(T("hotkeys.someUnavailable"), Describe(problems));
            else if (firstRun)
                Balloon(T("app.running"), T("tray.welcome"),
                    ToolTipIcon.None);
            OfferWhatsNew(firstRun);
        }
        if (_windows.RecoveryWarning is { } warning)
            Alert(T("recovery.attention"), warning);

        _watch.Tick += (_, _) => Watch();
        _watch.Start();
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = 6 * 60 * 60 * 1000;
            await _updates.Check();
        };
        if (_role != AppRole.Helper) _updateTimer.Start(); // The ordinary copy updates both.
        // The ordinary copy shows it. The helper only watches the keys while an administrator app is in front, where
        // Windows keeps them from the ordinary copy.
        if (_role != AppRole.Helper)
            _shortcutSheet = new ShortcutSheet(_toolbar,
                () => _settings.ShortcutSheet && FullScreenPolicy.ShowsShortcutSheet(FullScreenNow(), _settings.PauseInFullScreen),
                () => ShortcutSheetContents.Of(_settings, command => _hotkeys.IsRegistered((int)command))) { Opened = _dark.Ignore };
        else
            _shortcutSheet = new ShortcutSheet(_toolbar,
                () => _settings.ShortcutSheet && User32.GetForegroundWindow() is var front && front != 0 && CanReach(front), () => [])
                { Elsewhere = show => _ordinary?.Send(new HelperLink.Message(HelperLink.Sheet, Text: show ? "show" : "hide")) };
        if (_role == AppRole.Helper) StartAsHelper();
        else if (HelperWanted) StartHelper();

        if (settingsPage is { } page)
        {
            var reopen = new System.Windows.Forms.Timer { Interval = 300 };
            reopen.Tick += (_, _) =>
            {
                reopen.Dispose();
                OpenSettings(page: page);
            };
            reopen.Start();
        }
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        var newView = new ToolStripMenuItem(T("menu.tray.newView"), MenuParts.Icon(MenuParts.NewWindow),
            (_, _) => Run(AppCommand.PickPipSource, 0));
        menu.Items.Add(newView);
        ToolStripLabel viewsStart = MenuParts.Header(T("tray.openViews")), viewsEnd = MenuParts.Header(T("tray.lastWindow"));
        menu.Items.Add(viewsStart);
        menu.Items.Add(viewsEnd);
        _targetTitle.Image = MenuParts.Icon(MenuParts.Page);
        menu.Items.Add(_targetTitle);
        var builder = CreateWindowMenuBuilder(() => _menuIdentity);
        builder.Populate(_targetTitle.DropDownItems);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(T("window.restoreAll"), MenuParts.Icon(MenuParts.Undo), (_, _) => Run(AppCommand.RestoreAll, 0)));
        var everywhere = CommandCatalog.Everywhere.ToDictionary(command => command, command =>
            new ToolStripMenuItem(CommandCatalog.Name(command), MenuParts.IconOf(command) is { } glyph ? MenuParts.Icon(glyph) : null,
                (_, _) => Run(command, 0)));
        foreach (ToolStripMenuItem item in everywhere.Values) menu.Items.Add(item);
        _statusItem.Image = MenuParts.Icon(MenuParts.Warning);
        menu.Items.Add(_statusItem);
        _statusItem.Click += (_, _) =>
            ThemedMessage.Show(null, _lastStatus, "WinScreen");
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(T("settings.title"), MenuParts.Icon(MenuParts.Settings), (_, _) => OpenSettings()));
        var check = new ToolStripMenuItem(T("updates.check"), MenuParts.Icon(MenuParts.Sync), async (_, _) => await CheckForUpdates());
        var restart = new ToolStripMenuItem(T("updates.restart"), MenuParts.Icon(MenuParts.Sync), (_, _) => RestartToUpdate()) { Visible = false };
        menu.Opening += (_, _) => { restart.Visible = _updates.Ready; check.Visible = !restart.Visible; };
        menu.Items.Add(check);
        menu.Items.Add(restart);
        menu.Items.Add(new ToolStripMenuItem(T("whatsNew.open"), MenuParts.Icon(MenuParts.News), (_, _) => ShowWhatsNew()));
        menu.Items.Add(new ToolStripMenuItem(T("app.saveDiagnostics"), MenuParts.Icon(MenuParts.Save), (_, _) => SaveDiagnostics()));
        menu.Items.Add(new ToolStripMenuItem(T("app.about"), MenuParts.Icon(MenuParts.Info), (_, _) => ThemedMessage.Show(null,
            string.Format(T("app.version"), AppInfo.Version), "WinScreen")));
        menu.Items.Add(new ToolStripMenuItem(T("app.exit"), MenuParts.Icon(MenuParts.Power), (_, _) => ExitThread()));

        void Ticks()
        {
            builder.Refresh(_targetTitle.DropDownItems);
            everywhere[AppCommand.ClickThroughOffEverywhere].Available = AnyClickThrough;
            everywhere[AppCommand.UnpinEverywhere].Available = _windows.PinnedCount > 0 || HelperCount(1) > 0;
            everywhere[AppCommand.HideAnchors].Checked = _anchors.Hidden;
            everywhere[AppCommand.HideToolbar].Checked = _toolbarHidden;
        }
        StayingOpen.Follow(menu, Ticks);
        menu.Opening += (_, _) =>
        {
            _menuIdentity = _lastIdentity?.IsSameWindow() == true ? _lastIdentity : null;
            if (_menuIdentity is { } selected)
            {
                try { _menuIdentity = WindowIdentity.Capture(selected.Window); }
                catch (WindowOperationException) { _menuIdentity = null; }
            }
            _menuWindow = _menuIdentity?.Window ?? 0;
            _targetTitle.Text = _menuWindow == 0 ? T("tray.noTarget") : MenuText(WindowInfo.Title(_menuWindow));
            _targetTitle.Enabled = _menuWindow != 0;
            ShowTargetIcon();
            builder.Refresh(_targetTitle.DropDownItems);
            newView.ShortcutKeyDisplayString = MenuHotkey(AppCommand.PickPipSource);
            foreach ((AppCommand command, ToolStripMenuItem item) in everywhere)
                item.ShortcutKeyDisplayString = MenuHotkey(command);
            everywhere[AppCommand.ClickThroughOffEverywhere].Available = AnyClickThrough;
            everywhere[AppCommand.UnpinEverywhere].Available = _windows.PinnedCount > 0 || HelperCount(1) > 0;
            everywhere[AppCommand.HideAnchors].Checked = _anchors.Hidden;
            everywhere[AppCommand.HideToolbar].Checked = _toolbarHidden;
            _statusItem.Available = _lastStatus != T("tray.noActions");
            for (int index = menu.Items.IndexOf(viewsEnd) - 1; index > menu.Items.IndexOf(viewsStart); index--)
            {
                ToolStripItem old = menu.Items[index];
                menu.Items.RemoveAt(index);
                old.Dispose();
            }
            int at = menu.Items.IndexOf(viewsEnd);
            foreach (ToolStripItem item in ViewItems()) menu.Items.Insert(at++, item);
        };
        MenuRenderer.Apply(menu);
        return menu;
    }

    private Bitmap? _targetIcon;

    private void ShowTargetIcon()
    {
        Bitmap? icon = _menuWindow == 0 ? null : WindowIcons.Of(_menuWindow, MenuParts.Scale(16));
        _targetTitle.Image = icon ?? MenuParts.Icon(MenuParts.Page);
        _targetIcon?.Dispose();
        _targetIcon = icon;
    }

    private string? MenuHotkey(AppCommand command) =>
        _settings.Hotkeys.TryGetValue(command, out string? keys) && !string.IsNullOrWhiteSpace(keys) ? keys : null;

    private WindowMenuBuilder CreateWindowMenuBuilder(Func<WindowIdentity?> target) => new(target,
        Run, (window, bounds) => RunOnDisplay(AppCommand.ToggleBorderlessFill, window, bounds), IsAvailable,
        (command, window) => command == AppCommand.RestoreWindow ||
                             FullScreenDecision(command, window) == FullScreenAction.Run && _windows.CanControl(window),
        IsOn, () => Alert(T("errors.operation.title"),
            T("errors.window.targetUnavailable")))
        {
            MoveToDisplay = (window, device) => Attempt(() => _placer.MoveToDisplay(window, device)),
            ResizeTo = (window, size) => Attempt(() => ResizeWindow(window, size)),
            Hotkey = command => MenuHotkey(command) ?? "",
            OpacityPercent = window => WindowController.PercentOf(_windows.OpacityOf(window)),
            // The helper only says whether an administrator window is see-through.
            AtDefaultOpacity = window => HelperSaysOn(AppCommand.ToggleDefaultOpacity, window) ?? _windows.IsAtDefaultOpacity(window),
            SetOpacityPercent = (window, percent) => Attempt(() =>
            {
                if (FullScreenDecision(AppCommand.OpacityUp, window) != FullScreenAction.Run || !_windows.CanControl(window)) return;
                byte alpha = (byte)Math.Round(percent * 255 / 100.0);
                // An administrator app's window is its helper's, as the menu's commands are.
                if (!CanReach(window))
                {
                    if (_helper is { Connected: true } link) link.Send(new HelperLink.Message(HelperLink.Opacity, alpha, window));
                    return;
                }
                _windows.SetOpacity(window, alpha);
            }),
        };

    private void ShowWindowMenu(nint window, Point point)
    {
        if (!CanOpenWindowMenu(window))
        {
            Diagnostics.Log.Event("menu.notOpened", ("allowed", false), ("program", Diagnostics.LogValue.ProgramOf(window)));
            return;
        }
        ShowHostedMenu(window, point, AppCommand.ShowWindowMenu, (menu, builder) =>
        {
            menu.Items.Add(new ToolStripMenuItem(MenuText(WindowInfo.Title(window))) { Enabled = false, Name = MenuRenderer.TitleName });
            menu.Items.Add(new ToolStripSeparator());
            builder.Populate(menu.Items);
        });
    }

    // Held by a window of its own that takes the keyboard, so it stays open whatever happens to the toolbar meanwhile.
    private void ShowHostedMenu(nint window, Point point, AppCommand asked, Action<ContextMenuStrip, WindowMenuBuilder> fill)
    {
        if (_windowMenu is { IsDisposed: false } || FullScreenDecision(asked, window) != FullScreenAction.Run)
        {
            Diagnostics.Log.Event("menu.notOpened", ("alreadyOpen", _windowMenu is { IsDisposed: false }), ("fullScreen", FullScreenNow()));
            return;
        }
        Attempt(() =>
        {
            WindowIdentity identity = WindowIdentity.Capture(window);
            var menu = new ContextMenuStrip();
            var builder = CreateWindowMenuBuilder(() => identity);
            fill(menu, builder);
            builder.Refresh(menu.Items);
            MenuRenderer.Apply(menu);
            StayingOpen.Follow(menu, () => builder.Refresh(menu.Items));
            var host = new WindowMenuHost(menu, point);
            _windowMenu = host;
            // A keyboard-opened menu normally needs no mouse hook. If Windows refuses activation,
            // borrow the same shared hook only until that fallback menu closes.
            host.FallbackOpened = () => FollowModifierHook(User32.GetForegroundWindow());
            _modifierDrag.MenuVisible = true;
            host.FormClosed += (_, _) =>
            {
                _windowMenu = null;
                _modifierDrag.MenuVisible = false;
                if (_tray.ContextMenuStrip?.Visible != true) _menuGuard.Stop();
                WinScreen.Windows.TopLayer.KeepAbove(); // Pins again at once what the menu needed unpinned.
            };
            host.Popup.Opened += (_, _) => { WinScreen.Windows.TopLayer.KeepAbove(); _menuGuard.Start(); };
            host.Open();
        });
    }

    private void ShowToolbarMenu(AppCommand command, nint window, Point point)
    {
        if (command == AppCommand.Arrange)
        {
            ShowHostedMenu(window, point, AppCommand.Arrange, (menu, builder) => builder.PopulateArrange(menu.Items));
            return;
        }
        if (command == AppCommand.ToggleDefaultOpacity)
        {
            ShowHostedMenu(window, point, command, (menu, builder) => builder.PopulateOpacity(menu.Items));
            return;
        }
        IReadOnlySet<AppCommand> onBar = _toolbar.ShownButtons;
        ShowHostedMenu(window, point, AppCommand.ShowWindowMenu, (menu, builder) =>
        {
            builder.Populate(menu.Items);
            WindowMenuBuilder.LeaveOut(menu.Items, onBar);
        });
    }

    private List<ToolStripItem> ViewItems()
    {
        var items = new List<ToolStripItem>();
        foreach (PipWindow view in _viewsInOrder)
        {
            var item = new ToolStripMenuItem(view.MenuTitle).WithIcon(MenuParts.Monitor);
            if (view.IsSuspended)
                item.DropDownItems.Add(T("pip.restoreView"), null, (_, _) => view.ResumeView());
            if (view.SourceIsWindow)
                item.DropDownItems.Add(T("pip.goToOriginal"), null, (_, _) => view.GoToSource());
            if (view.Overrides.ClickThrough)
                item.DropDownItems.Add(T("pip.reenableClicks"), null,
                    (_, _) => view.Overrides = view.Overrides with { ClickThrough = false });
            if (view.CanRetryCapture)
                item.DropDownItems.Add(T("pip.backend.retry"), null, (_, _) => view.RetryCapture());
            item.DropDownItems.Add(T("common.close"), null, (_, _) => view.Close());
            items.Add(item);
        }
        // Administrator apps' views are the helper's: what is done here, it does.
        foreach (HelperLink.HelperView view in HelperViews)
        {
            var item = new ToolStripMenuItem(MenuText(view.Title)).WithIcon(MenuParts.Monitor);
            nint handle = (nint)view.Handle;
            if (view.Suspended)
                item.DropDownItems.Add(T("pip.restoreView"), null, (_, _) => RunHelperViewAction(handle, "resume"));
            if (view.SourceIsWindow)
                item.DropDownItems.Add(T("pip.goToOriginal"), null, (_, _) => RunHelperViewAction(handle, "goTo"));
            if (view.ClickThrough)
                item.DropDownItems.Add(T("pip.reenableClicks"), null, (_, _) => RunHelperViewAction(handle, "clicks"));
            if (view.CanRetry)
                item.DropDownItems.Add(T("pip.backend.retry"), null, (_, _) => RunHelperViewAction(handle, "retry"));
            item.DropDownItems.Add(T("common.close"), null, (_, _) => RunHelperViewAction(handle, "close"));
            items.Add(item);
        }
        foreach (var (source, tile) in _shrunk)
        {
            var item = new ToolStripMenuItem(MenuText(tile.Text) + " - " + T("pip.state.originalHidden"));
            item.DropDownItems.Add(T("window.show"), null, (_, _) => { tile.BringBack = true; tile.Close(); });
            items.Add(item);
        }
        foreach (nint source in _content.Sources)
        {
            var item = new ToolStripMenuItem(MenuText(WindowInfo.Title(source)) + " - " + T("settings.effects.title"));
            item.DropDownItems.Add(T("window.restore"), null, (_, _) => Run(AppCommand.RestoreWindow, source));
            items.Add(item);
        }
        // The helper's, for administrator apps: shown here, done there.
        foreach (HelperLink.HelperItem tile in _helperState?.Tiles ?? [])
        {
            var item = new ToolStripMenuItem(MenuText(tile.Title) + " - " + T("pip.state.originalHidden"));
            item.DropDownItems.Add(T("window.show"), null, (_, _) => RunHelperViewAction((nint)tile.Source, "showTile"));
            items.Add(item);
        }
        foreach (HelperLink.HelperItem effect in _helperState?.Effects ?? [])
        {
            var item = new ToolStripMenuItem(MenuText(effect.Title) + " - " + T("settings.effects.title"));
            item.DropDownItems.Add(T("window.restore"), null, (_, _) => Run(AppCommand.RestoreWindow, (nint)effect.Source));
            items.Add(item);
        }
        if (items.Count == 0)
            items.Add(new ToolStripMenuItem(T("pip.views.empty")) { Enabled = false });
        if (_settings.PipBookmarks.Count > 0)
        {
            var saved = new ToolStripMenuItem(T("pip.bookmarks.title")).WithIcon(MenuParts.Star);
            foreach (PipSourceBookmark bookmark in _settings.PipBookmarks)
                saved.DropDownItems.Add(bookmark.Name.Replace("&", "&&"), null, (_, _) => OpenBookmark(bookmark));
            items.Add(saved);
        }
        return items;
    }

    // A hotkey that can't be used is reported and the rest carries on: at startup nothing is running that a refusal
    // could protect.
    private IReadOnlyList<HotkeyProblem> StartUp()
    {
        // The helper takes no hotkeys: the ordinary copy has them, and hands it what is for administrator apps.
        List<HotkeyProblem> problems = [];
        if (_role != AppRole.Helper)
        {
            problems = ReadHotkeys(_settings, out var desired);
            foreach (AppCommand command in _hotkeys.RegisterAvailable(desired).Cast<AppCommand>())
                problems.Add(Taken(command, _settings));
        }

        try
        {
            _startup.AsAdministrator = _settings.RunAsAdministrator;
            _startup.TaskArguments = HelperChosen ? AppRoles.HelperArgument : "";
            if (_settings.StartWithWindows is { } startup) _startup.IsOn = startup;
            if (_role != AppRole.Helper)
            {
                _settings.WelcomeShown = true;
                SaveSettings(_settings);
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException
                                            or System.Security.SecurityException)
        {
            Alert(T("errors.settings.saveFailed"), failure.Message);
        }

        ApplyPreferences(_settings.ExperimentalFeatures);
        return problems;
    }

    private IReadOnlyList<HotkeyProblem> Apply(AppSettings settings)
    {
        bool experimentalBefore = _settings.ExperimentalFeatures;
        string themeBefore = _settings.Theme;
        List<HotkeyProblem> problems = ReadHotkeys(settings, out var desired);
        if (problems.Count > 0)
            return problems;

        object? startupValue = _startup.ReadValue();
        bool adminChanged = settings.RunAsAdministrator != _settings.RunAsAdministrator;
        bool startupChanged = settings.StartWithWindows is { } requestedStartup &&
            (adminChanged || requestedStartup != (startupValue is not null));
        if (!_hotkeys.TryReplaceBindings(desired, () =>
            {
                try
                {
                    if (settings.Imported && File.Exists(_settingsPath))
                    {
                        File.Copy(_settingsPath, _settingsPath + ".before-import-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"));
                        BackupFiles.Prune(_settingsPath, ".before-import-");
                    }
                    _startup.AsAdministrator = settings.RunAsAdministrator;
                    _startup.TaskByHelper = _helper is not null;
                    if (startupChanged) _startup.IsOn = settings.StartWithWindows!.Value;
                    settings.Save(_settingsPath);
                }
                catch
                {
                    _startup.AsAdministrator = _settings.RunAsAdministrator;
                    if (startupChanged) _startup.RestoreValue(startupValue);
                    throw;
                }
            }, out var conflicts))
            return conflicts.Cast<AppCommand>().Select(command => Taken(command, settings)).ToArray();

        AppSettings before = _settings.Clone();
        _settings.CopyFrom(settings);
        _setupNone.Clear();
        RulesChanged();
        ApplyPreferences(experimentalBefore, before);
        Native.Translucency.Allowed = _settings.MenuTransparency;
        if (_settings.Theme != themeBefore) ChangeTheme();
        if (_helper is not null && !HelperWanted) StopHelper();
        else _helper?.Send(new HelperLink.Message(HelperLink.SettingsSaved));
        if (adminChanged && HelperWanted)
            _toolbar.BeginInvoke(StartHelper);
        else if (adminChanged && _settings.RunAsAdministrator && !ProcessInfo.SelfElevated)
            _toolbar.BeginInvoke(() => RestartAsAdministrator()); // After Settings has finished saving.
        else if (_settings.Language != before.Language)
            _toolbar.BeginInvoke(() => RestartForLanguage());
        return [];
    }

    // As RestartForLanguage: the elevated copy can't be called back once started, so the windows go back first, once
    // the person agrees to it. Later leaves the setting on for the next start.
    private void RestartAsAdministrator(bool asked = false)
    {
        int views = _viewsInOrder.Count, changed = _windows.PendingRestores;
        if (!asked && views + changed > 0 && !AskToRestartAsAdministrator(views, changed))
            return;
        CloseSettings();
        if (!TakeEverythingAwayForExit())
        {
            Alert(T("recovery.attention"), T("errors.app.exitRestoreFailed") + Environment.NewLine +
                string.Join(Environment.NewLine, _windows.RestoreFailures));
            return;
        }
        _restarting = true;
        if (StartElevated())
        {
            ExitThread();
            return;
        }
        _restarting = false;
        _settings.RunAsAdministrator = false;
        _startup.AsAdministrator = false;
        try { _settings.Save(_settingsPath); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { Diagnostics.Log.Swallowed(failure); }
        if (_settingsWindow is { IsDisposed: false } open) open.LoadValues(_settings);
        Alert(T("settings.admin"), T("settings.admin.declined"), ToolTipIcon.Info);
    }

    internal Func<int, int, bool> AskToRestart { get; init; }

    internal Func<int, bool> StartCopy { get; init; } = Elevation.StartFreshCopy;

    internal Func<bool> StartElevated { get; init; } = () => Elevation.StartElevatedCopy();

    internal Func<int, int, bool> AskToRestartAsAdministrator { get; init; }

    // The new Settings answers later: the restart goes on then (yes), and false is returned now.
    private bool AskInSettings(string question, int views, int changed, Action yes)
    {
        string text = string.Format(question, views, changed);
        if (_settingsHost is { IsRunning: true } host && host.Ask(text, agreed => { if (agreed) yes(); })) return false;
        return ThemedMessage.Show(_settingsWindow is { IsDisposed: false } owner ? owner : null, text, "WinScreen", okCancel: true) == DialogResult.OK;
    }

    private bool _restarting;

    internal bool Exiting { get; private set; }

    // A new language needs a new start, which goes the way exit does: every view closes and every window is put back
    // first; if one can't be, WinScreen stays running and says so.
    private void RestartForLanguage(bool asked = false)
    {
        int page = _settingsHost is { IsShown: true } host ? host.Page : _settingsWindow is { IsDisposed: false } open ? open.PageIndex : 0;
        int views = _viewsInOrder.Count, changed = _windows.PendingRestores;
        if (!asked && views + changed > 0 && !AskToRestart(views, changed))
            return;
        Diagnostics.Log.Event("app.restarting", ("views", views), ("windows", changed));
        CloseSettings();
        if (!TakeEverythingAwayForExit())
        {
            Alert(T("recovery.attention"), T("errors.app.exitRestoreFailed") + Environment.NewLine +
                string.Join(Environment.NewLine, _windows.RestoreFailures));
            return;
        }
        _restarting = true;
        if (!StartCopy(page))
        {
            _restarting = false;
            Alert(T("errors.operation.title"), T("errors.app.restartFailed"));
            return;
        }
        ExitThread();
    }

    // Settings sets its colours as it is made, so it is opened again on the same page, once the save that changed the
    // look is done.
    private void ChangeTheme()
    {
        bool darkBefore = MenuStyle.Dark;
        MenuStyle.UseTheme(_settings.Theme);
        _settingsHost?.Theme(MenuStyle.Dark, SystemInformation.HighContrast);
        if (MenuStyle.Dark != darkBefore) ReopenSettings();
    }

    private void ReopenSettings()
    {
        if (_settingsWindow is not { IsDisposed: false, IsHandleCreated: true } old) return;
        old.BeginInvoke(() =>
        {
            if (old.IsDisposed || old.MadeDark == MenuStyle.Dark) return;
            bool active = Form.ActiveForm == old;
            // Showing a minimized window, or a maximized one, always takes the keyboard. So one minimized, or filling
            // the screen behind what is being used, is made again when it is next brought back instead.
            if (old.WindowState == FormWindowState.Minimized || old.FillsScreen && !active)
            {
                ReopenWhenBack(old);
                return;
            }
            int page = old.PageIndex;
            FormWindowState state = old.WindowState;
            Rectangle bounds = state == FormWindowState.Normal ? old.Bounds : old.RestoreBounds;
            SettingsWindow.UnsavedEdits? unsaved = old.Unsaved(); // Windows can change its look while changes wait to be saved.
            // Made again behind whatever is being used when Windows changed its look, rather than taking the keyboard.
            old.Close();
            OpenSettings(bounds, page, reopening: true, unsaved, quietly: !active, state);
        });
    }

    private bool _reopenWhenBack;

    private void ReopenWhenBack(SettingsWindow old)
    {
        if (_reopenWhenBack) return;
        _reopenWhenBack = true;
        void Back(object? sender, EventArgs e)
        {
            // Back from the taskbar or brought forward; one still in the background waits again if it fills the screen.
            if (old.IsDisposed || old.WindowState == FormWindowState.Minimized) return;
            old.Activated -= Back;
            old.SizeChanged -= Back;
            _reopenWhenBack = false;
            ReopenSettings();
        }
        old.Activated += Back;
        old.SizeChanged += Back;
        old.FormClosed += (_, _) => _reopenWhenBack = false;
    }

    private void RememberPlacement(SettingsWindow window)
    {
        if (!window.IsHandleCreated) return;
        Rectangle normal = window.WindowState == FormWindowState.Normal ? window.Bounds : window.RestoreBounds;
        RememberPlacement(new SettingsPlacement(normal.X, normal.Y, normal.Width, normal.Height, window.FillsScreen));
    }

    private void RememberPlacement(SettingsPlacement placement)
    {
        if (placement == _settings.SettingsWindowPlacement) return;
        _settings.SettingsWindowPlacement = placement;
        try { _settings.Save(_settingsPath); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { Diagnostics.Log.Swallowed(failure); }
    }

    // Apps save where their windows are as the session ends, so everything goes back now, as at exit, whatever goes
    // wrong with one. A sign-out called off after this leaves WinScreen running with its views, tiles, effects and
    // Anchors closed.
    private void PutBackForSessionEnd(object? sender, Microsoft.Win32.SessionEndingEventArgs e)
    {
        if (_toolbar.InvokeRequired)
        {
            _toolbar.Invoke(() => PutBackForSessionEnd(sender, e));
            return;
        }
        // Settings first, as at exit: closing it applies a change still settling.
        CloseSettings();
        int failed = 0;
        foreach (WindowPart part in PutBackOrder.Exit) failed += TakeAwayEverywhere(part);
        Diagnostics.Log.Event("app.sessionEnding", ("failed", failed));
    }

    // Signing out or shutting down may end WinScreen without its own exit: recordings are completed first.
    private static void FinishRecordings(object? sender, Microsoft.Win32.SessionEndedEventArgs e)
    {
        Pip.ViewRecording.FinishAll(TimeSpan.FromSeconds(5));
        Pip.PipWindow.ClearOldReplays(ownToo: true);
    }

    private void FollowWindowsTheme(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category != Microsoft.Win32.UserPreferenceCategory.General || _settings.Theme is "light" or "dark") return;
        if (MenuStyle.Dark == _wasDark) return;
        _wasDark = MenuStyle.Dark;
        ReopenSettings();
    }

    private bool _wasDark = MenuStyle.Dark;

    // With the settings in effect before, only parts whose settings changed are touched: Settings applies each change
    // as it is made, and resetting the toolbar or every view for an unrelated switch would be felt.
    // Each part is applied on its own, so one that fails doesn't leave the others as they were.
    private void ApplyPreferences(bool experimentalBefore, AppSettings? before = null)
    {
        bool Changed<T>(Func<AppSettings, T> part) => before is null ||
            System.Text.Json.JsonSerializer.Serialize(part(before)) != System.Text.Json.JsonSerializer.Serialize(part(_settings));
        void Part(Action apply)
        {
            try { apply(); }
            catch (Exception failure) when (IsExpected(failure)) { Alert(T("errors.operation.title"), failure.Message); }
        }
        bool experimentalChanged = before is null || experimentalBefore != _settings.ExperimentalFeatures;
        _hookForeground = 0;
        Part(() =>
        {
            _windows.SetExcluded(_settings.ExcludedPrograms);
            _windows.SetIncluded(_settings.IncludedPrograms);
            _windows.DefaultOpacity = _settings.DefaultAlpha;
            _dark.DetectAlreadyDark = _settings.DetectAlreadyDark;
        _content.LeaveAlreadyDark = _settings.DetectAlreadyDark;
        });
        if (Changed(settings => settings.PinBorder)) Part(() => _borders.Configure(_settings.PinBorder));
        Part(() => _toolbar.Enable(_settings.ShowToolbar && !_toolbarHidden));
        if (Changed(settings => settings.Toolbar) || experimentalChanged) Part(() => _toolbar.Configure(_settings.Toolbar));
        if (Changed(settings => settings.Anchors)) Part(() =>
        {
            _anchors.Configure(_settings.Anchors);
            _automaticAnchors.Configure(_settings.Anchors.Automatic, _settings.Anchors.AvoidContent);
        });
        if (Changed(settings => settings.Effects)) Part(() => _content.SetLevels(_settings.Effects.LevelsFor));
        if (Changed(settings => settings.Backgrounds))
        {
            Settings.BackgroundPreferences backgrounds = _settings.Backgrounds;
            Part(() =>
            {
                _content.SoundOnlyInFront = backgrounds.SoundOnlyInFront;
                _content.SetBackgrounds(backgrounds.For);
            });
        }
        if (Changed(settings => settings.KeptAreas))
        {
            KeptAreaPreferences kept = _settings.KeptAreas;
            Part(() => _content.SetKeptAreas(kept.For));
        }
        if (Changed(settings => settings.HideCaptureBorder)) Part(() =>
        {
            if (_settings.HideCaptureBorder && !Pip.CaptureBorder.Wanted) Pip.CaptureBorder.Forget(); // Ask again: the Windows setting may have changed.
            Pip.CaptureBorder.Wanted = _settings.HideCaptureBorder;
            if (Pip.CaptureBorder.Wanted && Pip.CaptureBorder.Supported()) _ = Pip.CaptureBorder.Prepare();
        });
        Part(() =>
        {
            // A copy that can't install (a portable one) tells instead (D14). Off means no network at all.
            bool looking = _settings.Updates != UpdateMode.Off;
            bool installing = _settings.Updates == UpdateMode.Install && VelopackUpdateSession.IsInstalled;
            if (looking && !_updatesWereOn)
                _updateTimer.Interval = 30_000;
            _updatesWereOn = looking;
            _updates.SetEnabled(installing);
            _updates.SetTelling(looking && !installing);
        });
        Pip.PipHoverApps.Preferences = _settings.PipHover;
        Pip.PipOriginalApps.Programs = _settings.PipOriginalPrograms;
        bool pipChanged = Changed(settings => settings.Pip), viewsChanged = Changed(settings => settings.PipViews);
        foreach (PipWindow pip in _viewsInOrder.ToArray())
        {
            if (pipChanged) Part(() => pip.ApplyPipPreferences(_settings.Pip));
            if (viewsChanged) Part(() => pip.ApplyViewPreferences(_settings.PipViews));
            if (!experimentalChanged) continue;
            Part(() =>
            {
                // Ends direct use, unless this kind of app may be used without the switch; then it only loses
                // Enhanced hover and middle-click scrolling.
                pip.AllowInteractive = _settings.ExperimentalFeatures;
                pip.AllowSwitcherHiding = _settings.ExperimentalFeatures;
            });
        }

        if (experimentalBefore && !_settings.ExperimentalFeatures && _windows.EndSwitcherHiding() > 0)
            Alert(T("recovery.attention"), T("errors.recovery.someFailed"));
    }

    private static List<HotkeyProblem> ReadHotkeys(AppSettings settings,
        out Dictionary<int, (uint Modifiers, Keys Key)> desired)
    {
        desired = [];
        var problems = new List<HotkeyProblem>();
        var used = new Dictionary<(uint, Keys), AppCommand>();
        foreach (AppCommand command in CommandCatalog.All)
        {
            if (CommandCatalog.IsExperimental(command) && !settings.ExperimentalFeatures)
                continue; // Keep the saved choice without reserving a disabled command's keys.
            string value = settings.Hotkeys.GetValueOrDefault(command, "");
            if (value.Length == 0)
                continue;

            string name = CommandCatalog.Name(command);
            if (!HotkeyText.TryParse(value, out uint modifiers, out Keys key))
                problems.Add(new HotkeyProblem(command,
                    string.Format(T("errors.hotkeys.invalid"), name, value)));
            else if (used.TryGetValue((modifiers, key), out AppCommand first))
                problems.Add(new HotkeyProblem(command,
                    string.Format(T("errors.hotkeys.duplicate"), CommandCatalog.Name(first), name, value)));
            else if (HotkeyText.TypedText(modifiers, key) is { } typed)
                problems.Add(new HotkeyProblem(command,
                    string.Format(T("errors.hotkeys.typesText"), name, value,
                        typed)));
            else
            {
                used[(modifiers, key)] = command;
                desired[(int)command] = (modifiers, key);
            }
        }

        return problems;
    }

    private bool TypesTextByDefault(AppCommand command)
    {
        string value = _settings.Hotkeys.GetValueOrDefault(command, "");
        return value.Length > 0 && value == new AppSettings().Hotkeys.GetValueOrDefault(command) &&
               HotkeyText.TryParse(value, out uint modifiers, out Keys key) && HotkeyText.TypedText(modifiers, key) is not null;
    }

    private static HotkeyProblem Taken(AppCommand command, AppSettings settings) => new(command,
        string.Format(T("hotkeys.conflict"), $"{settings.Hotkeys[command]} ({CommandCatalog.Name(command)})"));

    private static string Describe(IEnumerable<HotkeyProblem> problems) =>
        string.Join(Environment.NewLine, problems.Select(problem => problem.Message));

    private bool CanHaveAutomaticAnchor(nint window) =>
        WindowInfo.IsMainWindow(window) && _windows.CanControl(window) && (!WindowInfo.IsHiddenForView(window) || _windows.IsLiftedWhileCovered(window)) &&
        (!_windows.IsHidden(window) || _windows.IsDrawnByEffect(window)) && _settings.Anchors.Allows(WindowInfo.ProgramOf(window)) &&
        CanReach(window);

    private bool Paused => _settings.PauseInFullScreen && FullScreenNow() != FullScreenState.None;

    // A window WinScreen filled itself with Fill display is not a game to step back for. Nor is one of WinScreen's own
    // windows in front (a menu it opened): Windows can go on calling the filled window behind it full screen, which
    // closed the menu the moment it opened.
    private FullScreenState FullScreenNow() =>
        FullScreenPolicy.Seen(FullScreen.Current(), User32.GetForegroundWindow(), window => _windows.FilledByWinScreen(window) || IsOwn(window));

    private static bool IsOwn(nint window) => OwnProcess.Owns(window);

    private bool FillsLikeAGame(nint window) =>
        !User32.IsZoomed(window) && WindowInfo.FillsMonitor(window) && !_windows.FilledByWinScreen(window);

    private FullScreenAction FullScreenDecision(AppCommand command, nint window)
    {
        bool targetHasView = command switch
        {
            AppCommand.OpenPip => _pips.ContainsKey(window),
            AppCommand.ToggleShrink => _shrunk.ContainsKey(window),
            AppCommand.ToggleAnchor => _anchors.Has(window),
            _ => false,
        };
        return FullScreenPolicy.Decide(command, FullScreenNow(), _settings.PauseInFullScreen,
            targetHasView, _viewsInOrder.Count > 0, _windows.IsBorderless(window));
    }

    private bool CanUseToolbar(nint window)
    {
        // An administrator app's window would refuse every button, so the bar doesn't offer them.
        return !Paused && _windows.CanControl(window) && CanReach(window) &&
               !(_ruleOf.TryGetValue(window, out var rule) && rule.NoToolbar && _setupDone.GetValueOrDefault(window)?.Matches() == true);
    }

    private bool ToolbarByPosition(nint window) =>
        _ruleOf.TryGetValue(window, out var rule) && rule.ToolbarByPosition && !rule.NoToolbar &&
        _setupDone.GetValueOrDefault(window)?.Matches() == true;

    private bool IsAvailable(AppCommand command) =>
        _settings.ExperimentalFeatures || !CommandCatalog.IsExperimental(command);

    private bool IsOn(AppCommand command, nint window) => HelperSaysOn(command, window) ?? _commands.IsOn(command, window);

    private nint TargetOf(nint foreground)
    {
        foreach ((nint source, PipWindow view) in _pips)
            if (view.IsHandleCreated && view.Handle == foreground)
                return source;
        foreach ((nint source, ShrinkTile tile) in _shrunk)
            if (tile.IsHandleCreated && tile.Handle == foreground)
                return source;
        return foreground;
    }

    private void Watch()
    {
        _sound.Reapply();
        _recoveryWatcher.Follow(_windows.NeedsRecoveryWatcher || _sound.AnyMuted);
        nint foreground = User32.GetForegroundWindow();
        _savedViews.ConcealIfLeft(foreground);
        if (_content.Count > 0) _content.DropClosed();
        if (_windows.CanControl(foreground))
        {
            if (_lastIdentity is null || _lastIdentity.Window != foreground || !_lastIdentity.IsSameWindow())
            {
                try
                {
                    _lastIdentity = WindowIdentity.Observe(foreground);
                }
                catch (WindowOperationException)
                {
                    _lastIdentity = null;
                }
            }

            ApplySavedSetup(foreground);
        }
        if (_role != AppRole.Helper) WatchForHelper(_lastIdentity?.Window ?? 0);

        FollowModifierHook(foreground);
        FollowCropControls();
        _windows.Refresh(Cursor.Position, _settings.OpaqueOnHover, _settings.PausePinWhenMaximized);
        // Dialogs and Settings have no guard of their own, and a window unpinned while they were open is pinned again here.
        if (WinScreen.Windows.TopLayer.AnyUnpinnedForNow || AppWindowsAbove().Any()) WinScreen.Windows.TopLayer.KeepAbove();
        FollowLookPresses();
        FollowBackgroundPause();
        _borders.Show(_settings.HighlightPinned ? _windows.VisiblePinnedWindows() : []);
    }

    // With the feature off this is one comparison, and the hook's absence is the point: nothing runs behind a game.
    private void FollowModifierHook(nint foreground)
    {
        _modifierDrag.OpacityWheelEnabled = _settings.OpacityWheel;
        bool fallbackMenu = _windowMenu is { IsDisposed: false, NeedsHook: true };
        if (!_settings.ModifierDrag && !_settings.WindowMenu && !_settings.OpacityWheel && !fallbackMenu)
        {
            _modifierDrag.SetActive(false);
            return;
        }

        if (foreground != _hookForeground)
        {
            _hookForeground = foreground;
            _hookForegroundExcluded = foreground != 0 && IsDragExcluded(foreground);
        }

        _modifierDrag.Key = _settings.ModifierKey;
        _modifierDrag.MoveEnabled = _settings.ModifierDrag;
        _modifierDrag.SnapEnabled = _settings.SnapWhileDragging;
        _modifierDrag.MenuEnabled = _settings.WindowMenu;
        _modifierDrag.MenuGesture = _settings.WindowMenuGesture;
        _modifierDrag.OpacityWheelEnabled = _settings.OpacityWheel;
        string program = WindowInfo.ProgramOf(foreground);
        bool programExcluded = !_settings.Allows(program);
        bool menuExcluded = programExcluded ||
                            _settings.WindowMenuExclusions.Contains(program, StringComparer.OrdinalIgnoreCase);
        bool away = FullScreen.IsAway();
        if (away) _hookAwayAt = System.Diagnostics.Stopwatch.GetTimestamp();
        FullScreenState fullScreen = FullScreenNow();
        bool fillsScreen = FillsLikeAGame(foreground);
        bool run = ModifierHookPolicy.ShouldRun(
            (_settings.ModifierDrag && !_hookForegroundExcluded) ||
            ((_settings.WindowMenu || fallbackMenu) && !menuExcluded) ||
            (_settings.OpacityWheel && !programExcluded),
            fullScreen, fillsScreen, false, away, _settings.PauseInFullScreen);
        if (!run && _windowMenu is { IsDisposed: false }) _windowMenu.Close();
        Point cursor = Cursor.Position;
        // Windows drops a slow hook without saying so. Input with no callback means it has, so put it back, ending
        // any drag it was in the middle of (its release will never be seen).
        // An ordinary copy's hook isn't told about input aimed at an administrator window, nor about any input while one
        // is in front, so silence there is expected.
        bool silent = ModifierHookPolicy.LooksDropped(_modifierDrag.Active, cursor != _hookCursor,
            System.Diagnostics.Stopwatch.GetElapsedTime(_modifierDrag.LastCallback), System.Diagnostics.Stopwatch.GetElapsedTime(_hookAwayAt),
            _modifierDrag.Active && cursor != _hookCursor && (foreground == 0 || CanReach(foreground)) &&
            CanReach(User32.GetAncestor(User32.WindowFromPoint(new NativePoint { X = cursor.X, Y = cursor.Y }), User32.GA_ROOT)),
            TimeSpan.FromSeconds(HookSilenceSeconds));
        _hookCursor = cursor;
        bool wasActive = _modifierDrag.Active;
        try
        {
            if (silent) _modifierDrag.Reinstall();
            _modifierDrag.SetActive(run);
            _hookReported = false;
            // What stopped the gestures, for a press that did nothing.
            if (wasActive && !_modifierDrag.Active)
                Diagnostics.Log.Event("hook.gestures.paused", ("fullScreen", fullScreen), ("fillsScreen", fillsScreen), ("away", away),
                    ("excluded", menuExcluded), ("program", Diagnostics.LogValue.ProgramOf(foreground)), ("class", Diagnostics.LogValue.ClassOf(foreground)));
        }
        catch (System.ComponentModel.Win32Exception failure)
        {
            if (!_hookReported)
                Alert(T("errors.operation.title"), failure.Message);
            _hookReported = true;
        }
    }

    private bool IsDragExcluded(nint window)
    {
        string program = WindowInfo.ProgramOf(window);
        return !_settings.Allows(program) ||
               _settings.ModifierExclusions.Contains(program, StringComparer.OrdinalIgnoreCase);
    }

    // Asked inside the mouse hook, only for a press with the modifier held, so it can afford these calls.
    private bool CanDrag(nint window)
    {
        // A maximized window can be dragged out of maximized; one that fills the screen without being maximized is
        // a game or a full-screen app.
        if (!CanGesture(window) || User32.IsIconic(window) || FillsLikeAGame(window) && _settings.PauseInFullScreen)
            return false;
        // CanGesture has already turned away administrator apps.
        return !_settings.ModifierExclusions.Contains(WindowInfo.ProgramOf(window), StringComparer.OrdinalIgnoreCase);
    }

    private bool CanGesture(nint window)
    {
        if (_windows.Refusal(window) is not null || _windows.GestureBlocked(window)) return false;
        return CanReach(window);
    }

    // Windows only lets an app reach an administrator app's windows when it runs as administrator too.
    private bool CanReach(nint window)
    {
        if (_role == AppRole.Elevated) return true;
        User32.GetWindowThreadProcessId(window, out uint process);
        // The toolbar asks every 60 ms for the window in front; a process's elevation never changes.
        if (_reachChecked is not { } known || known.Process != process || Environment.TickCount64 - known.At > ReachRecheckMilliseconds)
            _reachChecked = known = new ReachChecked(process, ProcessInfo.IsElevated(process), Environment.TickCount64);
        return AppRoles.Reaches(_role, known.Elevated);
    }

    private const int ReachRecheckMilliseconds = 2000;
    // Read by the mouse hook's thread too: a reference is swapped whole, where a struct copy could be torn.
    private sealed record ReachChecked(uint Process, bool Elevated, long At);
    private volatile ReachChecked? _reachChecked;

    private bool CanOpenWindowMenu(nint window) => _windows.Refusal(window) is null && !_windows.GestureBlocked(window) &&
        CanReach(window) && !User32.IsIconic(window) && !FullScreenBlocks(window) && !_settings.WindowMenuExclusions.Contains(WindowInfo.ProgramOf(window),
            StringComparer.OrdinalIgnoreCase);

    private bool CanChangeOpacity(nint window) => !FullScreenBlocks(window) &&
        !FullScreen.IsAway() && !User32.IsIconic(window) && CanGesture(window);

    // A game in exclusive full screen always; any full-screen app or one that fills its display like a game only while
    // the full-screen pause is on.
    private bool FullScreenBlocks(nint window)
    {
        FullScreenState state = FullScreenNow();
        return state == FullScreenState.Exclusive || _settings.PauseInFullScreen &&
            (state != FullScreenState.None || WindowInfo.FillsMonitor(window) && !_windows.FilledByWinScreen(window));
    }

    // Only the first time a window comes forward unless the rule says every time: pinning needs a window that is
    // forward, and whatever the person changes after that must stay changed. A window no rule is for is looked at again
    // when its title changes.
    private void ApplySavedSetup(nint window)
    {
        // Runs four times a second, so a window already looked at, or no saved setups at all, costs nothing.
        bool cameForward = window != _setupForeground;
        _setupForeground = window;
        if (_settings.SavedSetups.Count == 0 || Paused || !WindowInfo.IsMainWindow(window) || !CanReach(window) ||
            _setupRetryAt.GetValueOrDefault(window) > Environment.TickCount64)
            return;
        if (_setupDone.TryGetValue(window, out var done) && done.Matches() &&
            !(cameForward && ((_ruleOf.TryGetValue(window, out var applied) && applied.EveryTime) || _ruleRenewed.Contains(window))))
            return;
        if (_setupNone.TryGetValue(window, out var none) && none.Matches() &&
            _setupNoneTitle.GetValueOrDefault(window) == WindowInfo.Title(window))
            return;
        foreach (var stale in _setupDone.Where(pair => !pair.Value.Matches()).Select(pair => pair.Key).ToArray())
        {
            _setupDone.Remove(stale);
            _setupRetryAt.Remove(stale);
            _setupFirstSeen.Remove(stale);
            _setupLeft.Remove(stale);
            _setupTold.Remove(stale);
            _ruleOf.Remove(stale);
            _ruleRenewed.Remove(stale);
        }
        foreach (var stale in _setupNone.Where(pair => !pair.Value.Matches()).Select(pair => pair.Key).ToArray())
        {
            _setupNone.Remove(stale);
            _setupNoneTitle.Remove(stale);
        }
        // A window that closed before its setup was done never reaches _setupDone: its timings go with it.
        foreach (nint gone in _setupFirstSeen.Keys.Concat(_setupRetryAt.Keys).Where(handle => !User32.IsWindow(handle)).Distinct().ToArray())
        {
            _setupFirstSeen.Remove(gone);
            _setupRetryAt.Remove(gone);
        }
        foreach (nint gone in _setupTold.Keys.Concat(_setupLeft.Keys).Where(known => !User32.IsWindow(known)).ToArray())
        {
            _setupLeft.Remove(gone);
            _setupTold.Remove(gone);
        }

        if (_settings.SetupForWindow(window) is not { } setup)
        {
            try
            {
                _setupNone[window] = WindowIdentity.Observe(window);
                _setupNoneTitle[window] = WindowInfo.Title(window);
            }
            catch (WindowOperationException caught) { Diagnostics.Log.Swallowed(caught); }
            return;
        }
        // A new window may not have drawn yet: Chrome shows a blank dark frame first, which Dark took for a window
        // already dark. The setup waits for it a few seconds.
        long now = Environment.TickCount64;
        if (!_setupFirstSeen.TryGetValue(window, out long firstSeen)) _setupFirstSeen[window] = firstSeen = now;
        if (setup.Dark && now - firstSeen < NewWindowDrawsWithin &&
            DarkLook(window) == Look.None && _dark.LooksDark(window))
        {
            _setupRetryAt[window] = now + 500;
            return;
        }
        try
        {
            var identity = WindowIdentity.Capture(window);
            bool again = _setupLeft.Remove(window, out HashSet<SetupPart>? left);
            var refused = new HashSet<SetupPart>();
            var problems = new List<string>();
            Do(SetupPart.Pin, setup.Pinned && !_windows.IsPinned(window), () => _windows.TogglePin(window));
            Do(SetupPart.Opacity, setup.Alpha < 255, () => _windows.SetOpacity(window, setup.Alpha));
            // Borderless before the place: it keeps the inside of the window where it is, so the frame moves when it goes.
            Do(SetupPart.Borderless, setup.Borderless && !_windows.IsBorderless(window), () => _windows.ToggleBorderless(window, false, null));
            Do(SetupPart.Display, !string.IsNullOrEmpty(setup.Display) &&
                Screen.AllScreens.Any(screen => string.Equals(screen.DeviceName, setup.Display, StringComparison.OrdinalIgnoreCase)),
                () => _placer.MoveToDisplay(window, setup.Display!));
            Do(SetupPart.Place, setup.Place is not null, () => _placer.Align(window, setup.Place!.Value));
            Do(SetupPart.Dark, setup.Dark && DarkLook(window) == Look.None, () => ToggleDark(window));
            Do(SetupPart.Anchor, setup.Anchor && !_anchors.Has(window), () => _anchors.Toggle(window));
            Do(SetupPart.View, true, () => RestoreSavedView(window, setup));

            // One part refused doesn't hold back the others. It may only have been the window starting up, so it is
            // tried once more, then said, once.
            void Do(SetupPart part, bool wanted, Action action)
            {
                identity.Require();
                if (!wanted || left?.Contains(part) == false) return;
                try { action(); }
                catch (Exception failure) when (IsExpected(failure))
                {
                    Diagnostics.Log.Event("rule.partRefused", ("part", part), ("again", again), ("program", Diagnostics.LogValue.ProgramOf(window)));
                    refused.Add(part);
                    problems.Add(failure.Message);
                }
            }
            if (refused.Count > 0 && !again)
            {
                _setupLeft[window] = refused;
                _setupRetryAt[window] = Environment.TickCount64 + 5000;
                return;
            }
            if (problems.Where(problem => Told(window, problem)).ToArray() is { Length: > 0 } news)
                Alert(T("errors.operation.title"), string.Join(Environment.NewLine, news));
            _setupDone[window] = identity;
            _ruleOf[window] = setup;
            _ruleRenewed.Remove(window);
            _setupRetryAt.Remove(window);
            Diagnostics.Log.Event("rule.applied", ("program", Diagnostics.LogValue.ProgramOf(window)), ("narrowed", setup.Narrowed),
                ("everyTime", setup.EveryTime));
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _setupRetryAt[window] = Environment.TickCount64 + 5000;
            if (Told(window, failure.Message)) Alert(T("errors.operation.title"), failure.Message);
        }
    }

    private enum SetupPart { Pin, Opacity, Borderless, Display, Place, Dark, Anchor, View }

    // Whether this hasn't been said about the window before.
    private bool Told(nint window, string problem)
    {
        if (!_setupTold.TryGetValue(window, out HashSet<string>? told)) _setupTold[window] = told = [];
        return told.Add(problem);
    }

    private readonly Dictionary<nint, ProgramSetup> _ruleOf = [];
    private readonly HashSet<nint> _ruleRenewed = [];

    // A window whose rule changed follows at once in what it asks of the toolbar, and gets the rest the next time it
    // comes forward; what the old rule did stays, like any other change the person can undo.
    private void RulesChanged()
    {
        foreach ((nint window, ProgramSetup old) in _ruleOf.ToArray())
        {
            if (!_setupDone.TryGetValue(window, out var done) || !done.Matches())
                continue;
            ProgramSetup? now = _settings.SetupForWindow(window);
            if (now is null)
            {
                _ruleOf.Remove(window);
                _setupDone.Remove(window);
                _ruleRenewed.Remove(window);
                continue;
            }
            _ruleOf[window] = now;
            if (System.Text.Json.JsonSerializer.Serialize(now) == System.Text.Json.JsonSerializer.Serialize(old)) continue;
            _ruleRenewed.Add(window);
            _setupTold.Remove(window);
        }
    }
    private readonly Dictionary<nint, string> _setupNoneTitle = [];
    private nint _setupForeground;

    // A view that keeps updating doesn't hide its source yet: this window just opened and the person is about to use
    // it.
    private void RestoreSavedView(nint window, ProgramSetup setup)
    {
        if (!_savedViews.ShouldOpen(setup, _pips.ContainsKey(window)))
            return;
        // Its saved Keep hidden decides, not the default for new views: kept, it hides once the person leaves the
        // window.
        if (OpenViewOf(window, hideOriginal: false) is not { IsDisposed: false } pip)
            return;
        pip.ApplyPreset(setup.View!);
        _savedViews.Opened(setup);
        if (setup.ViewKeepsUpdating)
            _savedViews.ConcealOnLeaving(window, pip);
    }

    private void SaveSetup(nint window)
    {
        string program = WindowInfo.ProgramOf(window);
        var setup = new ProgramSetup
        {
            Program = program,
            ExecutablePath = WindowInfo.ExecutablePath(window),
            Pinned = _windows.IsPinned(window),
            Alpha = _windows.OpacityOf(window),
            Dark = _dark.IsDark(window) || _content.Has(window, Glass.ContentLook.Dark),
        };
        if (_pips.TryGetValue(window, out PipWindow? view))
        {
            setup.View = view.CurrentPreset(program).Validated();
            setup.ViewKeepsUpdating = view.KeepsUpdating;
        }

        List<ProgramSetup> before = _settings.SavedSetups.ToList();
        // The program-wide rule is replaced; rules for some of its windows (by title or class) are left alone, and
        // what only a rule can say (place, display, Borderless, Anchor, toolbar, every time) carries over.
        bool Replaced(ProgramSetup saved) => !saved.Narrowed &&
            ((!string.IsNullOrEmpty(setup.ExecutablePath) && string.Equals(saved.ExecutablePath, setup.ExecutablePath,
                 StringComparison.OrdinalIgnoreCase)) ||
             (string.IsNullOrEmpty(saved.ExecutablePath) && string.Equals(saved.Program, program, StringComparison.OrdinalIgnoreCase)));
        if (_settings.SavedSetups.FirstOrDefault(Replaced) is { } old)
        {
            (setup.Place, setup.Display, setup.Borderless, setup.Anchor, setup.NoToolbar, setup.ToolbarByPosition, setup.EveryTime, setup.Off) =
                (old.Place, old.Display, old.Borderless, old.Anchor, old.NoToolbar, old.ToolbarByPosition, old.EveryTime, old.Off);
        }
        bool hadSetup = _settings.SavedSetups.RemoveAll(Replaced) > 0;
        if (!setup.ChangesAnything && !hadSetup)
        {
            Alert(T("setups.nothingToRemember"), T("setups.changeWindowFirst"), ToolTipIcon.Info);
            return;
        }

        if (setup.ChangesAnything)
            _settings.SavedSetups.Add(setup);
        try
        {
            SaveSettings(_settings);
        }
        catch
        {
            _settings.SavedSetups = before;
            throw;
        }

        _setupNone.Clear();
        _setupLeft.Remove(window);
        _setupDone[window] = WindowIdentity.Capture(window);
        if (_settingsWindow is { IsDisposed: false } open) open.SetupsChanged();
        Confirm(setup.ChangesAnything ? T("setups.saved") : T("setups.removed"),
            setup.ChangesAnything ? setup.ToString() : program);
    }

    private void Shrink(nint window)
    {
        if (_shrunk.TryGetValue(window, out var existing))
        {
            existing.BringBack = true;
            existing.Close();
            return;
        }

        if (_pips.TryGetValue(window, out var preview))
        {
            preview.Close();
            if (!preview.IsDisposed) return;
        }
        // The tile hides the window, which an effect can't share, so Dark or Glass is off while it's a tile and comes
        // back when the person brings the window back.
        Glass.ContentLook? look = _content.Has(window, Glass.ContentLook.Dark) ? Glass.ContentLook.Dark
            : _content.Has(window, Glass.ContentLook.Glass) ? Glass.ContentLook.Glass : null;
        _content.TurnOff(window);
        if (_content.Has(window)) return;
        var tile = new ShrinkTile(window, _windows);
        _shrunk[window] = tile;
        tile.FormClosed += (_, _) =>
        {
            _shrunk.Remove(window);
            if (look is not { } back || !tile.BringBack || !User32.IsWindow(window) || _content.Has(window))
                return;
            try { _content.Toggle(window, back); }
            catch (WindowOperationException failure) { Alert(T("errors.operation.title"), failure.Message); }
        };
        tile.Problem += text => Alert(T("errors.operation.title"), text);
        tile.ShowOnTop();
        if (!tile.IsDisposed)
            _dark.Ignore(tile.Handle);
    }

    private void ToggleCrop(nint window)
    {
        if (_windows.IsCropped(window))
        {
            _windows.RemoveCrop(window);
            return;
        }
        if (_windows.IsHidden(window) || _windows.IsPeeking(window))
            throw new WindowOperationException(T("errors.window.showFirst"));
        // A part is chosen over the window as it is on screen, which a minimized window isn't, so it comes back first.
        if (User32.IsIconic(window))
            User32.ShowWindow(window, User32.SW_RESTORE);

        if (_cropping is { IsDisposed: false } || !User32.GetWindowRect(window, out Rect r))
            return;

        var overlay = new CropOverlay(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
        var identity = WindowIdentity.Capture(window);
        overlay.Chosen += part =>
        {
            // The overlay has already closed by now; only a cancelled selection has stopped being current.
            if (_cropping != overlay) return;
            _cropping = null;
            _croppingWindow = 0;
            try
            {
                identity.Require();
                _windows.Crop(window, part);
                RememberCropControl(window, overlay.ChosenElement, identity);
                User32.SetForegroundWindow(window);
            }
            catch (Exception failure) when (IsExpected(failure))
            {
                Alert(T("errors.operation.title"), failure.Message);
            }
        };
        _cropping = overlay;
        _croppingWindow = window;
        try
        {
            overlay.ShowOnTop();
        }
        catch
        {
            CancelCrop();
            throw;
        }
    }

    // Off this thread, as an app can be slow to answer: each area marked over a control is saved as following it.
    private void DescribeKeptAreas(nint window, string program, Rectangle frame, List<(KeptArea Area, Rectangle Part)> fresh)
    {
        if (fresh.Count == 0) return;
        Task.Run(() =>
        {
            KeptArea Describe((KeptArea Area, Rectangle Part) pair) =>
                Glass.KeptAreaFollower.Described(pair.Area, window, new Rectangle(pair.Part.Location + (Size)frame.Location, pair.Part.Size));
            var described = fresh.Select(pair => (pair.Area, Now: Describe(pair))).ToList();
            // A browser builds its accessibility tree once first asked, and can answer with only part of it.
            if (described.Any(pair => pair.Now == pair.Area))
            {
                Thread.Sleep(500);
                described = [.. described.Zip(fresh, (was, pair) => was.Now != was.Area ? was : (was.Area, Describe(pair)))];
            }
            described = [.. described.Where(pair => pair.Now != pair.Area)];
            if (described.Count == 0 || !_toolbar.IsHandleCreated) return;
            _toolbar.BeginInvoke(() =>
            {
                List<KeptArea> now = [.. _settings.KeptAreas.For(program)];
                bool changed = false;
                foreach ((KeptArea was, KeptArea follows) in described)
                {
                    int at = now.IndexOf(was);
                    if (at < 0 || now.Contains(follows)) continue;
                    now[at] = follows;
                    changed = true;
                }
                Diagnostics.Log.Event("keptAreas.follow", ("controls", described.Count), ("saved", changed));
                if (!changed) return;
                KeptAreaPreferences before = _settings.KeptAreas;
                try
                {
                    _settings.KeptAreas = before.With(program, now);
                    SaveSettings(_settings);
                    _content.SetKeptAreas(_settings.KeptAreas.For);
                    if (_settingsWindow is { IsDisposed: false } open) open.KeptAreasChanged();
                }
                catch (Exception failure) when (IsExpected(failure))
                {
                    _settings.KeptAreas = before;
                    Diagnostics.Log.Swallowed(failure);
                }
            });
        });
    }

    private void KeepAreas(nint window)
    {
        if (_windows.IsHidden(window) && !_windows.IsDrawnByEffect(window) || _windows.IsPeeking(window))
            throw new WindowOperationException(T("errors.window.showFirst"));
        if (User32.IsIconic(window))
            User32.ShowWindow(window, User32.SW_RESTORE);
        string program = WindowInfo.ProgramOf(window);
        if (_cropping is { IsDisposed: false } || program.Length == 0 || !WindowInfo.TryGetFrameBounds(window, out Rectangle frame, out _))
            return;

        float scale = User32.GetDpiForWindow(window) is var dpi and > 0 ? dpi / 96f : 1;
        var whole = new Rectangle(Point.Empty, frame.Size);
        List<(KeptArea Area, Rectangle Shown)> marked = _settings.KeptAreas.For(program)
            .Select(area => (area, Rectangle.Intersect(area.In(frame.Size, scale), whole))).ToList();
        var overlay = new KeptAreaOverlay(frame, marked.Select(area => area.Shown), KeptAreaPreferences.MostPerApp);
        var identity = WindowIdentity.Capture(window);
        overlay.Done += areas =>
        {
            if (_cropping != overlay) return;
            _cropping = null;
            _croppingWindow = 0;
            KeptAreaPreferences before = _settings.KeptAreas;
            // An area left as it was keeps the control it follows.
            List<KeptArea> chosen = areas.Select(area => marked.FirstOrDefault(old => old.Shown == area).Area ?? KeptArea.Of(area, frame.Size, scale)).ToList();
            try
            {
                identity.Require();
                _settings.KeptAreas = before.With(program, chosen);
                SaveSettings(_settings);
                _content.SetKeptAreas(_settings.KeptAreas.For);
                if (_settingsWindow is { IsDisposed: false } open) open.KeptAreasChanged();
                User32.SetForegroundWindow(window);
                // Areas marked before areas could follow a control are asked about too: saving again upgrades them.
                DescribeKeptAreas(window, program, frame, chosen.Zip(areas).Where(pair => !pair.First.Follows).ToList());
            }
            catch (Exception failure) when (IsExpected(failure))
            {
                _settings.KeptAreas = before;
                Alert(T("errors.operation.title"), failure.Message);
                return;
            }
            // Colour-key Glass can't leave a part solid, so the window moves to the same look drawn by the effect.
            if (areas.Count == 0 || GlassLook(window) != Look.ColorGlass || !Glass.ContentOverlay.GraphicsCardPresent) return;
            try { SwitchLook(window, Look.ColorGlass, Look.None, Look.PlainGlass, replace: true); }
            catch (Exception failure) when (IsExpected(failure)) { Alert(T("errors.operation.title"), failure.Message); }
        };
        _cropping = overlay;
        _croppingWindow = window;
        try
        {
            overlay.ShowOnTop();
        }
        catch
        {
            CancelCrop();
            throw;
        }
    }

    private Settings.GlassLevelsWindow? _glassLevels;
    // As chosen in the panel; what it shows is ContentEffects' own.
    private readonly Dictionary<nint, BackgroundChoice> _ownBackgrounds = [];

    private void SetWindowBackground(nint window, BackgroundChoice? own)
    {
        foreach (nint gone in _ownBackgrounds.Keys.Where(known => !_content.HasOwnBackground(known)).ToArray()) _ownBackgrounds.Remove(gone);
        if (own is null) _ownBackgrounds.Remove(window);
        else _ownBackgrounds[window] = own;
        _content.SetWindowBackground(window, own is null ? null : own.Backdrop ?? new Glass.BackdropSet([]));
    }

    private void OpenGlassLevels(nint window)
    {
        bool dark = DarkLook(window) != Look.None;
        if (!dark && GlassLook(window) != Look.LayeredGlass)
            throw new WindowOperationException(T("errors.effects.glassFirst"));
        string program = WindowInfo.ProgramOf(window);
        if (program.Length == 0) return;
        if (_glassLevels is { IsDisposed: false } open) open.Close();
        Glass.ContentLevels now = _content.LevelsOf(window);
        var levels = new AppGlassLevels
        {
            Program = program, BackgroundPercent = (int)Math.Round(now.Background * 100), TextPercent = (int)Math.Round(now.Text * 100),
            FadeRangePercent = (int)Math.Round(now.FadeRange * 100), TextColor = now.TextColor,
            ShadowPercent = (int)Math.Round(now.Shadow * 100), ShadowWidth = now.ShadowWidth,
            DarkPagePercent = (int)Math.Round(now.DarkPage * 100), DarkTextPercent = (int)Math.Round(now.DarkText * 100),
            DarkColorsPercent = (int)Math.Round(now.DarkColors * 100),
        };
        var identity = WindowIdentity.Capture(window);
        BackgroundChoice saved = _settings.Backgrounds.OwnOf(program) ?? _settings.Backgrounds.Everywhere;
        var panel = new Settings.GlassLevelsWindow(program, levels, _content.HasOwnBackground(window) ? _ownBackgrounds.GetValueOrDefault(window, saved) : saved, new GlassPanelActions(
            changed => { if (identity.Matches()) _content.SetWindowLevels(window, changed.Levels); },
            changed => { if (identity.Matches()) SetWindowBackground(window, changed); })
        {
            Save = (glass, background) => SaveAppGlass(window, program, glass, background, dark),
            Reset = () =>
            {
                _content.SetWindowLevels(window, null);
                SetWindowBackground(window, null);
                return (_settings.Effects.LevelsOf(program), _settings.Backgrounds.OwnOf(program) ?? _settings.Backgrounds.Everywhere);
            },
            StillOn = () => identity.Matches() && (dark ? DarkLook(window) != Look.None : GlassLook(window) == Look.LayeredGlass),
            Showing = () => _content.ShowingAt(window),
            Show = index => _content.ShowBackground(window, index),
        }, _content.HasOwnLevels(window), _content.HasOwnBackground(window), dark);
        panel.FormClosed += (_, _) => { if (_glassLevels == panel) _glassLevels = null; };
        _glassLevels = panel;
        panel.ShowAt(Cursor.Position);
    }

    // Settings on the Backgrounds page with the app chosen, listed even when it has nothing of its own yet.
    private void OpenBackgroundOf(string program)
    {
        if (_role == AppRole.Helper)
        {
            _ordinary?.Send(new HelperLink.Message(HelperLink.OpenSettings, Text: program));
            return;
        }
        OpenSettings();
        if (program.Length == 0) return;
        if (_settingsHost is { IsShown: true } host) host.ShowBackgroundOf(program);
        else _settingsWindow?.ShowBackgroundOf(program);
    }

    private bool _batterySaverUnknown;

    // Held still behind a full-screen game, or while Windows saves battery, as the person chose.
    private void FollowBackgroundPause()
    {
        if (_content.Count == 0) return;
        BackgroundPreferences backgrounds = _settings.Backgrounds;
        // A window with Glass that is itself full screen is the one being watched: its background goes on.
        _content.Hold(backgrounds.PauseInFullScreen && FullScreenNow() != FullScreenState.None && !_content.Has(User32.GetForegroundWindow()) ||
                      backgrounds.PauseOnBatterySaver && BatterySaverOn());
    }

    private bool BatterySaverOn()
    {
        if (_batterySaverUnknown) return false;
        try { return global::Windows.System.Power.PowerManager.EnergySaverStatus == global::Windows.System.Power.EnergySaverStatus.On; }
        catch (Exception failure) when (failure is COMException or InvalidOperationException or TypeInitializationException)
        {
            _batterySaverUnknown = true; // Asked once: a PC that can't say won't start saying.
            Diagnostics.Log.Swallowed(failure);
            return false;
        }
    }

    private void SaveAppGlass(nint window, string program, AppGlassLevels? levels, BackgroundChoice? background, bool dark = false)
    {
        EffectPreferences before = _settings.Effects;
        BackgroundPreferences beforeBackgrounds = _settings.Backgrounds;
        try
        {
            if (levels is not null) _settings.Effects = before.WithPart(program, levels, dark);
            if (background is not null) _settings.Backgrounds = beforeBackgrounds.With(program, background);
            SaveSettings(_settings);
            if (levels is not null)
            {
                _content.SetLevels(_settings.Effects.LevelsFor);
                _content.SetWindowLevels(window, null);
                if (_settingsWindow is { IsDisposed: false } open) open.AppGlassChanged(program);
            }
            if (background is not null)
            {
                _content.SetBackgrounds(_settings.Backgrounds.For);
                SetWindowBackground(window, null); // The same as its app's now, so nothing is opened again.
                if (_settingsWindow is { IsDisposed: false } open) open.BackgroundsSaved(backgrounds => backgrounds.With(program, background));
            }
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _settings.Effects = before;
            _settings.Backgrounds = beforeBackgrounds;
            Alert(T("errors.operation.title"), failure.Message);
        }
    }

    private void EndVisits()
    {
        foreach (PipWindow view in _viewsInOrder.ToArray())
            if (!view.IsDisposed) view.EndVisit();
    }

    // Lowest first.
    private IEnumerable<nint> AppWindowsAbove()
    {
        if (_settingsHost is { IsRunning: true } host)
            foreach (nint window in host.Windows) yield return window;
        // Maximized it fills the screen, so it stays with ordinary windows instead of over every view.
        if (_settingsWindow is { IsDisposed: false, Visible: true, IsHandleCreated: true, FillsScreen: false } settings)
        {
            yield return settings.Handle;
            foreach (Form owned in settings.OwnedForms)
                if (owned.Visible && owned.IsHandleCreated) yield return owned.Handle;
        }
        foreach (Form dialog in Application.OpenForms.Cast<Form>().ToArray())
            if (dialog is ThemedDialog or InfoWindow && dialog is { IsDisposed: false, Visible: true, IsHandleCreated: true })
                yield return dialog.Handle;
        foreach (PipWindow view in _viewsInOrder)
            if (!view.IsDisposed)
            {
                foreach (nint window in view.PickerWindows) yield return window;
                foreach (nint window in WinScreen.Windows.TopLayer.OpenDropDowns(view.ContextMenuStrip))
                    yield return window;
            }
        if (_windowMenu is { IsDisposed: false })
            foreach (nint window in WinScreen.Windows.TopLayer.OpenDropDowns(_windowMenu.Popup))
                yield return window;
        foreach (nint window in WinScreen.Windows.TopLayer.OpenDropDowns(_tray.ContextMenuStrip))
            yield return window;
    }

    // The WinUI Settings (P2-15) until it is the default: with WINSCREEN_NEW_SETTINGS=1 and its program installed.
    private static bool NewSettings =>
        Environment.GetEnvironmentVariable("WINSCREEN_NEW_SETTINGS") == "1" && SettingsHost.Available;

    private SettingsHost SettingsHostNow() => _settingsHost ??= new SettingsHost(new SettingsHooks
    {
        Settings = () => _settings,
        Apply = Apply,
        Registered = command => _hotkeys.IsRegistered((int)command),
        StartsWithWindows = () => _startup.IsOn,
        HotkeyFree = shortcut => HotkeyText.TryParse(shortcut, out uint modifiers, out Keys key) && _hotkeys.FreeToUse(modifiers, key),
        Capabilities = () => new SettingsCapabilities(Pip.PipEnhancedHover.Supported, Pip.PipDisplay.CachedRefresh(_toolbar.Handle),
            VelopackUpdateSession.IsConfigured, VelopackUpdateSession.IsInstalled, ProcessInfo.CanElevate, Pip.PictureShelf.DefaultFolder(),
            _updates.Ready, Pip.PictureShelf.DefaultRecordingFolder(), new PipHoverPreferences
            {
                Browsers = Pip.PipHoverApps.Recommended(Pip.PipHoverApp.Browser), Firefox = Pip.PipHoverApps.Recommended(Pip.PipHoverApp.Firefox),
                Electron = Pip.PipHoverApps.Recommended(Pip.PipHoverApp.Electron),
                FileExplorer = Pip.PipHoverApps.Recommended(Pip.PipHoverApp.FileExplorer),
            }),
        Run = RunFromSettings,
        Placement = RememberPlacement,
        CheckForUpdates = () => _ = CheckForUpdates(),
        RestartToUpdate = RestartToUpdate,
        CountMatches = RuleDialog.OpenWindowsMatching,
    }, Path.GetDirectoryName(_settingsPath)!, action => _toolbar.BeginInvoke(action));

    // Buttons in Settings that do something of WinScreen's.
    private void RunFromSettings(string action, string? argument)
    {
        switch (action)
        {
            case SettingsAction.WhatsNew: ShowWhatsNew(); break;
            case SettingsAction.SaveDiagnostics: SaveDiagnostics(); break;
            case SettingsAction.RestartAsAdministrator: RestartAsAdministrator(); break;
            case SettingsAction.OpenPictureFolder when argument is { Length: > 0 } folder: Pip.PictureShelf.OpenFolder(folder); break;
        }
    }

    // Closing applies a change still settling.
    private void CloseSettings()
    {
        _settingsHost?.Close(TimeSpan.FromSeconds(1));
        if (_settingsWindow is { IsDisposed: false } settings) settings.Close();
    }

    private void OpenSettings(Rectangle? bounds = null, int page = 0, bool reopening = false, SettingsWindow.UnsavedEdits? unsaved = null,
        bool quietly = false, FormWindowState state = FormWindowState.Normal)
    {
        if (_role == AppRole.Helper)
        {
            _ordinary?.Send(new HelperLink.Message(HelperLink.OpenSettings)); // Settings are the ordinary copy's.
            return;
        }
        if (_settingsHost is { IsRunning: true } || NewSettings && _settingsWindow is not { IsDisposed: false })
        {
            if (_settingsHost is not { IsShown: true } && !reopening) EndVisits();
            SettingsHostNow().Open(page, quietly);
            return;
        }
        if (_settingsWindow is { IsDisposed: false })
        {
            if (_settingsWindow.IsHandleCreated && _settingsWindow.WindowState == FormWindowState.Minimized)
                User32.ShowWindow(_settingsWindow.Handle, User32.SW_RESTORE);
            _settingsWindow.Activate();
            return;
        }

        if (bounds is null && !reopening &&
            _settings.SettingsWindowPlacement?.OnScreen(Screen.AllScreens.Select(screen => screen.WorkingArea)) is { } last)
        {
            bounds = last.Bounds;
            if (last.Maximized) state = FormWindowState.Maximized;
        }

        // A view being used is put back to watching when Settings opens, but not when Settings is only made again in
        // the other colours: nothing was asked of the view.
        if (!reopening) EndVisits();
        _settingsWindow = new SettingsWindow(_settings, _startup, Apply, command => _hotkeys.IsRegistered((int)command))
            {
                TopMost = !quietly, PageIndex = page, Quiet = quietly, UpdateReady = () => _updates.Ready, RestartToUpdate = RestartToUpdate,
                CheckForUpdates = () => _ = CheckForUpdates(),
            };
        _settingsWindow.TakeUnsaved(unsaved);
        if (bounds is { } where) { _settingsWindow.StartPosition = FormStartPosition.Manual; _settingsWindow.Bounds = where; }
        SettingsWindow opened = _settingsWindow;
        opened.FormClosing += (_, _) => RememberPlacement(opened);
        _settingsWindow.Show();
        // Only once shown: a state set before is lost as Settings is shown. Never reached quietly (see ReopenSettings).
        if (state == FormWindowState.Maximized) _settingsWindow.WindowState = FormWindowState.Maximized;
        if (!quietly) _settingsWindow.Activate();
    }

    private void SaveDiagnostics()
    {
        try
        {
            string data = Path.GetDirectoryName(_settingsPath)!;
            string path = Diagnostics.DiagnosticsFile.Save(data, _settings, helperFolder: AdministratorData.Folder(data));
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose();
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Diagnostics.Log.Error("diagnostics.saveFailed", failure);
            Alert(T("errors.operation.title"), failure.Message);
        }
    }

    private IUpdateView? _updateWindow;

    private IUpdateView ShowUpdateWindow()
    {
        if (_updateWindow is not { IsDisposed: false } window)
        {
            if (NewSettings && SettingsHostNow().ShowUpdate() is { } inSettings) window = inSettings;
            else
            {
                var form = new UpdateWindow();
                form.FormClosed += (_, _) => { if (_updateWindow == form) _updateWindow = null; };
                form.Show();
                window = form;
            }
            _updateWindow = window;
            window.Say(T("updates.checking"), UpdateWindow.Busy);
        }
        window.BringForward();
        return window;
    }

    // A check the person asked for shows in its own window, step by step, rather than in notifications.
    private async Task CheckForUpdates()
    {
        IUpdateView window = ShowUpdateWindow();
        bool rehearsed = RehearsedUpdate.Version is not null;
        if (!rehearsed && !VelopackUpdateSession.IsConfigured)
        {
            window.Say(T("updates.repositoryRequired"));
            return;
        }
        if (!rehearsed && !VelopackUpdateSession.IsInstalled)
        {
            window.Say(T("updates.checking"), UpdateWindow.Busy);
            (string? version, bool failed) = await _updates.LookNow();
            if (window.IsDisposed) return;
            if (version is null) window.Say(failed ? T("updates.checkFailed") : T("updates.upToDate"));
            else window.Offer(string.Format(T("updates.outPortable"), version), T("updates.openPage"), () => OpenReleasePage(version));
            return;
        }
        if (!_updates.Ready)
        {
            window.Say(T("updates.checking"), UpdateWindow.Busy);
            string result = await _updates.CheckNow();
            if (window.IsDisposed) return;
            if (!_updates.Ready)
            {
                window.Say(result);
                return;
            }
        }
        OfferRestart(window);
    }

    private void OfferRestart(IUpdateView window) =>
        window.Offer(string.Format(T("updates.readyNamed"), _updates.ReadyVersion ?? ""), T("updates.restartNow"), RestartToUpdate);

    private void ShowUpdateProgress(UpdateProgress step)
    {
        if (_updateWindow is not { IsDisposed: false } window || _updates.Ready) return;
        switch (step.Stage)
        {
            case UpdateStage.Checking: window.Say(T("updates.checking"), UpdateWindow.Busy); break;
            case UpdateStage.Downloading: window.Say(string.Format(T("updates.downloading"), step.Version, step.Percent), step.Percent); break;
            case UpdateStage.Verifying: window.Say(string.Format(T("updates.verifying"), step.Version), UpdateWindow.Busy); break;
        }
    }

    // Shown even with notifications off: telling is what the person chose.
    private void TellAboutVersion(string version)
    {
        bool installed = VelopackUpdateSession.IsInstalled;
        Balloon(T("updates.title"), string.Format((installed ? T("updates.available") : T("updates.availablePortable")), version),
            ToolTipIcon.Info, installed ? () => _ = DownloadToldVersion() : () => OpenReleasePage(version));
    }

    // WinScreen often starts at sign-in with nobody watching, so never a window by itself.
    private void OfferWhatsNew(bool firstRun)
    {
        string version = AppInfo.Version;
        if (WhatsNew.ShouldOffer(version, _settings.LastSeenVersion, firstRun, WhatsNew.Published) && _settings.Notifications == NotificationMode.All)
            Balloon(T("updates.title"), string.Format(T("whatsNew.offer"), version), ToolTipIcon.Info, ShowWhatsNew);
        string? remembered = WhatsNew.Remember(version, _settings.LastSeenVersion, WhatsNew.Published);
        if (_settings.LastSeenVersion == remembered) return;
        _settings.LastSeenVersion = remembered;
        try { _settings.Save(_settingsPath); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { Diagnostics.Log.Swallowed(failure); }
    }

    private bool _restartForUpdate;

    internal void RestartToUpdate() => RestartToUpdate(asked: false);

    private void RestartToUpdate(bool asked)
    {
        if (!_updates.Ready) return;
        int views = _viewsInOrder.Count, changed = _windows.PendingRestores;
        if (!asked && views + changed > 0 && !AskInSettings(T("updates.restart.ask"), views, changed, () => RestartToUpdate(asked: true)))
            return;
        Diagnostics.Log.Event("app.restartingToUpdate", ("views", views), ("windows", changed));
        _restartForUpdate = true;
        ExitThread();
        if (!Exiting) _restartForUpdate = false; // Something couldn't be put back: still running, still waiting.
    }

    private Task DownloadToldVersion() => CheckForUpdates();

    private void OpenReleasePage(string version)
    {
        try
        {
            if (VelopackUpdateSession.Repository is not { } repository) return;
            using var browser = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                UpdateNews.ReleasePage(repository, version).AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception failure) when (failure is InvalidDataException or System.ComponentModel.Win32Exception)
        {
            Diagnostics.Log.Swallowed(failure);
        }
    }

    protected override void ExitThreadCore()
    {
        // Settings first, while everything it puts into effect is still there: closing it applies a change still
        // settling.
        CloseSettings();
        // Windows go back first: if that fails WinScreen stays running, with its views still in place.
        if (!TakeEverythingAwayForExit())
        {
            Alert(T("recovery.attention"),
                T(
                    "errors.app.exitRestoreFailed") +
                Environment.NewLine + string.Join(Environment.NewLine, _windows.RestoreFailures));
            return;
        }

        _updateTimer.Dispose();
        _menuGuard.Dispose();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= FollowWindowsTheme;
        Microsoft.Win32.SystemEvents.SessionEnding -= PutBackForSessionEnd;
        Microsoft.Win32.SystemEvents.SessionEnded -= FinishRecordings;
        _watch.Dispose();
        _borders.Dispose();
        _dark.Dispose();
        _automaticAnchors.Dispose();
        _recoveryWatcher.Dispose();
        _anchors.Dispose();
        _windowMenu?.Close();
        _modifierDrag.Dispose();
        foreach (Form form in Application.OpenForms.Cast<Form>().ToArray())
            form.Close();
        // The views have let go of their recordings; each file is completed before WinScreen goes.
        if (!Pip.ViewRecording.FinishAll(TimeSpan.FromSeconds(10))) Diagnostics.Log.Event("recording.unfinishedAtExit");
        Pip.PipWindow.ClearOldReplays(ownToo: true);
        _shortcutSheet?.Dispose();
        _toolbar.Dispose();
        _flash.Dispose();
        _snapPreview.Dispose();
        // A restart starts the new copy before this one is gone: an update installed now would replace the files
        // it runs from. It installs at the next ordinary exit instead.
        if (!_restarting) Task.Run(() => _updates.ApplyOnExit(_restartForUpdate)).GetAwaiter().GetResult();
        _updates.Dispose();
        _helperCheck?.Dispose();
        _helper?.Dispose(); // Its helper sees the link close, puts its windows back and goes.
        _ordinary?.Dispose();
        _hotkeys.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        Exiting = true;
        base.ExitThreadCore();
    }

    private void Run(AppCommand command, nint window)
        => RunOnDisplay(command, window, null);

    private static void LogCommand(AppCommand command, nint window, CommandOutcome outcome) =>
        Diagnostics.Log.Event("command", ("name", command), ("outcome", outcome),
            ("program", window == 0 ? Diagnostics.LogValue.Program("") : Diagnostics.LogValue.ProgramOf(window)));

    // The view of the window, or the view itself: a region or display view is no window's view.
    private PipWindow? ViewOf(nint window) =>
        window == 0 ? null : _pips.TryGetValue(window, out PipWindow? own) ? own
            : _viewsInOrder.FirstOrDefault(each => each.IsHandleCreated && each.Handle == window);

    // A view doesn't take the focus, so a key pressed for it usually finds another window in front, often one with no
    // view (its original is hidden): then the view under the pointer, its title bar included, or else the one the
    // pointer was last on. A minimized view is nowhere, so its key brings back the one minimized last.
    private PipWindow? ViewFor(AppCommand command, nint window) => ViewTarget(command, window).Own;

    // An administrator app's view is the helper's, which the ordinary copy knows from what the helper last said: the
    // same steps choose between its views and the helper's.
    private (PipWindow? Own, nint Helpers) ViewTarget(AppCommand command, nint window)
    {
        if (ViewOf(window) is { } view) return (view, 0);
        HelperLink.HelperView[] helpers = HelperViews;
        if (window != 0 && helpers.FirstOrDefault(each => each.Handle == window || each.Source == window) is { } ofWindow)
            return (null, (nint)ofWindow.Handle);
        if (ViewUnderPointer() is { } pointed) return (pointed, 0);
        nint under = UnderPointer();
        if (under != 0 && _helper is { Connected: true } link)
        {
            User32.GetWindowThreadProcessId(under, out uint process);
            if (process == link.Peer && helpers.Any(each => each.Handle == under)) return (null, under);
        }
        if (command == AppCommand.ViewMinimize)
        {
            PipWindow? own = _viewsInOrder.Where(each => each.IsSuspended).MaxBy(each => each.SuspendedAt);
            HelperLink.HelperView? helperMinimized = helpers.Where(each => each.Suspended).MaxBy(each => each.SuspendedAt);
            if (own is not null || helperMinimized is not null)
                return helperMinimized is null || own is not null && own.SuspendedAt >= helperMinimized.SuspendedAt
                    ? (own, 0) : (null, (nint)helperMinimized.Handle);
        }
        PipWindow? last = _viewsInOrder.Where(each => !each.IsSuspended && each.PointedAt > 0).MaxBy(each => each.PointedAt);
        HelperLink.HelperView? lastHelpers = helpers.Where(each => !each.Suspended && each.PointedAt > 0).MaxBy(each => each.PointedAt);
        return lastHelpers is null || last is not null && last.PointedAt >= lastHelpers.PointedAt ? (last, 0) : (null, (nint)lastHelpers.Handle);
    }

    private PipWindow? ViewUnderPointer() => ViewOf(UnderPointer()) is { } view && view.Handle == UnderPointer() ? view : null;

    private static nint UnderPointer()
    {
        Point point = Cursor.Position;
        return User32.GetAncestor(User32.WindowFromPoint(new NativePoint { X = point.X, Y = point.Y }), User32.GA_ROOTOWNER);
    }

    // The view is WinScreen's own, so the checks for other programs' windows don't apply; full screen doesn't either,
    // as the view is what the key was for.
    private CommandOutcome RunOnView(AppCommand command, CommandDefinition definition, nint window)
    {
        (PipWindow? own, nint helpers) = ViewTarget(command, window);
        if (helpers != 0 && _helper is { Connected: true } link)
        {
            LogCommand(command, window, CommandOutcome.Started);
            Diagnostics.Log.Event("command.forwarded", ("name", command));
            return SendToHelper(link, command, helpers) ? CommandOutcome.Started : CommandOutcome.Failed;
        }
        if (own is null)
        {
            // An administrator app's view is its helper's.
            if (window != 0 && !CanReach(window) && _helper is { Connected: true } helper && User32.IsWindow(window))
            {
                LogCommand(command, window, CommandOutcome.Started);
                return SendToHelper(helper, command, window) ? CommandOutcome.Started : CommandOutcome.Failed;
            }
            LogCommand(command, window, CommandOutcome.Refused);
            nint under = UnderPointer();
            Point pointer = Cursor.Position;
            // Which of "the pointer was on no view" and "the view under it wasn't found" it was.
            Diagnostics.Log.Event("command.noView", ("front", Diagnostics.LogValue.ClassOf(window)), ("underPointer", Diagnostics.LogValue.ClassOf(under)),
                ("underProgram", Diagnostics.LogValue.ProgramOf(under)), ("views", _viewsInOrder.Count),
                ("pointerOnAView", _viewsInOrder.Any(each => each.Visible && each.Bounds.Contains(pointer))),
                ("pointedBefore", _viewsInOrder.Any(each => each.PointedAt > 0)));
            // In a full-screen game the key was the game's.
            if (_role != AppRole.Helper && FullScreenNow() == FullScreenState.None)
                Alert(CommandCatalog.Name(command), T("pip.commands.noView"), ToolTipIcon.Info);
            return CommandOutcome.Refused;
        }
        LogCommand(command, window, CommandOutcome.Started);
        try
        {
            definition.Run(window, null);
            return CommandOutcome.Started;
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            LogCommand(command, window, CommandOutcome.Failed);
            Diagnostics.Log.Error("command.failed", failure);
            Alert(T("errors.operation.title"), failure.Message);
            return CommandOutcome.Failed;
        }
    }

    // The one way every command runs, from hotkeys, menus and the toolbar: the checks in a fixed order, then the
    // command's definition.
    private CommandOutcome RunOnDisplay(AppCommand command, nint window, Rectangle? display)
    {
        if (!_commands.TryGet(command, out CommandDefinition definition))
            return CommandOutcome.Refused;
        switch (definition.Target)
        {
            case CommandTarget.EveryWindow:
                if (_role == AppRole.Helper && _wantedOn is { } wanted && IsHidden(command) is { } now && now == wanted)
                    return CommandOutcome.Started; // Already as the ordinary copy has it.
                LogCommand(command, 0, CommandOutcome.Started);
                definition.Run(0, null);
                // Administrator apps' windows are the helper's: it does the same for them. A hide is sent as where it
                // ended, so a helper started since then can't end up the other way.
                _helper?.Send(new HelperLink.Message(HelperLink.Run, (int)command, Text: IsHidden(command) switch { true => "on", false => "off", _ => null }));
                return CommandOutcome.Started;
            case CommandTarget.UnderPointer:
                definition.Run(0, null);
                return CommandOutcome.Started;
            case CommandTarget.View:
                return RunOnView(command, definition, window);
        }
        if (command == AppCommand.RestoreWindow &&
            (window == 0 || !_windows.CanControl(window)) && _lastIdentity?.IsSameWindow() == true)
        {
            if (window == 0 || OwnProcess.Owns(window)) window = _lastIdentity.Window;
        }

        if (definition.Target != CommandTarget.NoWindow && window != 0 && !CanReach(window))
        {
            // An administrator app's window, from the ordinary copy: its helper runs the command there.
            if (_helper is { Connected: true } helper && User32.IsWindow(window))
            {
                LogCommand(command, window, CommandOutcome.Started);
                Diagnostics.Log.Event("command.forwarded", ("name", command));
                return SendToHelper(helper, command, window, display) ? CommandOutcome.Started : CommandOutcome.Failed;
            }
            // The helper is asked only for administrator apps' windows; anything else is the ordinary copy's.
            if (_role == AppRole.Helper)
            {
                LogCommand(command, window, CommandOutcome.Refused);
                return CommandOutcome.Refused;
            }
        }

        bool recovery = definition.Recovers;
        switch (recovery ? FullScreenAction.Run : FullScreenDecision(command, window))
        {
            case FullScreenAction.CloseLatestView:
                LogCommand(command, window, CommandOutcome.ClosedLatestView);
                _viewsInOrder[^1].Close();
                return CommandOutcome.ClosedLatestView;
            case FullScreenAction.ExplainExclusive:
                LogCommand(command, window, CommandOutcome.ExclusiveFullScreen);
                Alert(T("errors.operation.title"), T("errors.fullScreen.exclusiveView"));
                return CommandOutcome.ExclusiveFullScreen;
            case FullScreenAction.Refuse:
                LogCommand(command, window, CommandOutcome.PausedInFullScreen);
                Alert(T("errors.operation.title"), T("errors.fullScreen.paused"));
                return CommandOutcome.PausedInFullScreen;
        }

        if (definition.Target == CommandTarget.NoWindow) window = 0;
        else if (!recovery && _windows.Refusal(window) is { } refusal)
        {
            LogCommand(command, window, CommandOutcome.Refused);
            Alert(T("errors.operation.title"), refusal);
            return CommandOutcome.Refused;
        }

        if (!recovery && !IsAvailable(command))
        {
            LogCommand(command, window, CommandOutcome.NotTurnedOn);
            Alert(T("errors.operation.title"), T("errors.experimental.enableFirst"));
            return CommandOutcome.NotTurnedOn;
        }

        LogCommand(command, window, CommandOutcome.Started);
        try
        {
            definition.Run(window, display);
            return CommandOutcome.Started;
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            LogCommand(command, window, CommandOutcome.Failed);
            Diagnostics.Log.Error("command.failed", failure);
            Alert(T("errors.operation.title"), failure.Message);
            return CommandOutcome.Failed;
        }
    }

    private IEnumerable<PipWindow> ClickThroughViews() => _viewsInOrder.Where(view => view.Overrides.ClickThrough);

    // The helper's windows and views count too: the ordinary copy's tray is the way back for both.
    private bool AnyClickThrough => _windows.ClickThroughCount > 0 || ClickThroughViews().Any() || HelperCount(0) > 0 ||
                                    HelperViews.Any(view => view.ClickThrough);

    // They only take things away, so they work at any time.
    private void RunEverywhere(AppCommand command)
    {
        string name = CommandCatalog.Name(command);
        switch (command)
        {
            case AppCommand.ClickThroughOffEverywhere:
                // A click-through view takes no click and never comes to the front: this is its way back too.
                foreach (PipWindow view in ClickThroughViews().ToArray()) view.Overrides = view.Overrides with { ClickThrough = false };
                Report(_windows.TurnOffClickThroughEverywhere(), T("everywhere.clickThroughOff.done"));
                break;
            case AppCommand.UnpinEverywhere:
                Report(_windows.UnpinEverywhere(), T("everywhere.unpin.done"));
                break;
            case AppCommand.HideAnchors:
                _anchors.Hidden = !_anchors.Hidden;
                Done(_anchors.Hidden ? T("everywhere.anchors.hidden") : T("everywhere.anchors.shown"));
                break;
            case AppCommand.HideToolbar:
                _toolbarHidden = !_toolbarHidden;
                _toolbar.Enable(_settings.ShowToolbar && !_toolbarHidden);
                Done(_toolbarHidden ? T("everywhere.toolbar.hidden") : T("everywhere.toolbar.shown"));
                break;
        }

        void Report(int failed, string done)
        {
            if (failed > 0)
                Alert(T("errors.recovery.someFailed"), string.Format(T("errors.window.changeRefusedCount"), failed) +
                    Environment.NewLine + string.Join(Environment.NewLine, _windows.RestoreFailures));
            else
                Done(done);
        }

        // Both copies run it: the ordinary copy says it's done, once.
        void Done(string text)
        {
            if (_role != AppRole.Helper) Confirm(name, text);
        }
    }

    private bool _toolbarHidden;

    private bool? IsHidden(AppCommand command) => command switch
    {
        AppCommand.HideAnchors => _anchors.Hidden,
        AppCommand.HideToolbar => _toolbarHidden,
        _ => null,
    };

    private void Attempt(Action action)
    {
        try
        {
            action();
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            Diagnostics.Log.Error("action.failed", failure);
            Alert(T("errors.operation.title"), failure.Message);
        }
    }

    private void ShowArrangeMenu(nint window) =>
        ShowHostedMenu(window, Cursor.Position, AppCommand.Arrange, (menu, builder) => builder.PopulateArrange(menu.Items));

    private void PlaceExactly(nint window)
    {
        if (!WindowInfo.TryGetFrameBounds(window, out Rectangle frame, out _))
            return;
        var identity = WindowIdentity.Capture(window);
        using var dialog = new PlacementDialog(CommandCatalog.Name(AppCommand.PlaceExactly), frame);
        if (dialog.ShowDialog() == DialogResult.OK)
        {
            identity.Require();
            _placer.SetFrame(window, dialog.Frame);
        }
    }

    private void ShowWindowInfo(nint window)
    {
        string text = WindowUtilities.Information(window);
        string path = WindowInfo.ExecutablePath(window);
        ShowInfo(CommandCatalog.Name(AppCommand.ShowWindowInfo), text,
            (T("window.openLocation"), () => WindowUtilities.OpenLocation(window), path.Length > 0),
            (T("common.copy"), () => WindowUtilities.CopyText(text), true));
    }

    // Facts in a window of their own, which nothing waits on: the new Settings program's while it is tried.
    private void ShowInfo(string title, string text, params (string Text, Action Click, bool Enabled)[] actions)
    {
        if (NewSettings && SettingsHostNow().ShowInfo(title, text, [.. actions.Select(action => (action.Text, action.Enabled))],
                index => { if (index >= 0 && index < actions.Length && actions[index].Enabled) actions[index].Click(); }))
            return;
        new InfoWindow(title, text, actions).ShowInFront();
    }

    private void ShowWhatsNew()
    {
        (string title, string text) = WhatsNew.Content();
        ShowInfo(title, text);
    }

    private PipWindow? OpenViewOf(nint window, bool hideOriginal = true)
    {
        if (_shrunk.TryGetValue(window, out var tile))
        {
            tile.Close();
            if (!tile.IsDisposed) throw new WindowOperationException(T("errors.window.showFirst"));
        }
        WindowIdentity identity = WindowIdentity.Capture(window);
        // Asked before the effect goes: Cancel leaves Dark or Glass on.
        if (User32.IsIconic(window) && ThemedMessage.Show(null, string.Format(T("pip.sources.restoreWarning"), WindowInfo.Title(window)),
            T("pip.open"), okCancel: true) != DialogResult.OK)
            return null;
        identity.Require();
        _content.TurnOff(window);
        if (_content.Has(window)) throw new WindowOperationException(T("errors.window.showFirst"));
        var pip = new PipWindow(window, _windows);
        _pips[window] = pip;
        pip.FormClosed += (_, _) => { _pips.Remove(window); _sound.Unmute(window); };
        pip.SoundState = () => _sound.State(window);
        pip.SetSound = on => on ? _sound.Mute(window) : _sound.Unmute(window);
        OpenView(pip);
        if (hideOriginal && _settings.PipViews.KeepHiddenOnNewViews && !pip.IsDisposed) pip.HideOriginalByDefault();
        return pip;
    }

    // Where views put their pictures and text, as Settings says; tests give their own.
    internal Pip.PictureShelf Pictures
    {
        get => field ??= new Pip.PictureShelf
        {
            Saves = () => _settings.PipViews.SavePictures,
            Copies = () => _settings.PipViews.Validated().CopyPictures,
            Folder = () => _settings.PipViews.Validated().PictureFolder,
            RecordingFolder = () => _settings.PipViews.Validated().RecordingFolder,
            RecordsSound = () => _settings.PipViews.RecordSound,
            RecordingRate = () => _settings.PipViews.Validated().RecordingFrameRate,
            ReplaySeconds = () => _settings.PipViews.Validated().ReplaySeconds,
        };
        set;
    }

    private void OpenView(PipWindow pip)
    {
        pip.Pictures = Pictures;
        pip.AllowInteractive = _settings.ExperimentalFeatures;
        pip.AllowSwitcherHiding = _settings.ExperimentalFeatures;
        _viewsInOrder.Add(pip);
        pip.FormClosed += (_, _) => _viewsInOrder.Remove(pip);
        pip.Problem += text => Alert(T("errors.operation.title"), text);
        pip.ShowInfo = ShowInfo;
        pip.Notice += text => Alert(T("pip.open"), text, ToolTipIcon.Info);
        // Asked for on the view itself, so said even with notifications off.
        pip.ChangeSeen += text => { Remember(T("pip.open"), text); Balloon(T("pip.open"), text, ToolTipIcon.Info); };
        pip.AlwaysShowOriginal += ShowOriginalFor;
        pip.Hotkey = MenuHotkey;
        pip.Presets = () => _settings.PipPresets;
        pip.PresetSaved += preset => ChangePresets(presets =>
        {
            presets.RemoveAll(saved => string.Equals(saved.Name, preset.Name, StringComparison.CurrentCultureIgnoreCase));
            presets.Add(preset);
        });
        pip.PresetRemoved += name => ChangePresets(presets =>
            presets.RemoveAll(saved => string.Equals(saved.Name, name, StringComparison.CurrentCultureIgnoreCase)));
        pip.SourceBookmarkSaved += bookmark => ChangeBookmarks(bookmarks =>
        {
            bookmarks.RemoveAll(saved => string.Equals(saved.Name, bookmark.Name, StringComparison.CurrentCultureIgnoreCase));
            bookmarks.Add(bookmark);
        });
        pip.ApplyPipPreferences(_settings.Pip);
        pip.ApplyViewPreferences(_settings.PipViews);
        pip.ShowOnTop();
        if (pip.IsDisposed) return;
        _dark.Ignore(pip.Handle);
        if (_settings.PipAutoMove)
            pip.SetAutoMove(true);
        if (_settings.ExperimentalFeatures && _settings.PipMiddleClickScroll)
            pip.SetMiddleClickScroll(true);
    }

    private void ChangePresets(Action<List<PipPreset>> change)
    {
        List<PipPreset> before = _settings.PipPresets.ToList();
        change(_settings.PipPresets);
        try
        {
            SaveSettings(_settings);
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _settings.PipPresets = before;
            Alert(T("errors.settings.saveFailed"), failure.Message);
        }
    }

    private void OpenScreenView(ScreenPipSource source)
    {
        try
        {
            OpenView(new PipWindow(source, _windows));
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            Alert(T("errors.operation.title"), failure.Message);
        }
    }

    private void ShowOriginalFor(string program)
    {
        if (_settings.PipOriginalPrograms.Contains(program, StringComparer.OrdinalIgnoreCase)) return;
        var draft = _settings.Clone();
        draft.PipOriginalPrograms.Add(program);
        // One or the other, as in Settings: nothing is sent to a program whose original is shown.
        draft.PipHover.Programs.RemoveAll(name => name.Equals(program, StringComparison.OrdinalIgnoreCase));
        try { SaveSettings(draft); _settings.CopyFrom(draft); _settingsHost?.SettingsChanged(); }
        catch (Exception failure) when (IsExpected(failure)) { Alert(T("errors.settings.saveFailed"), failure.Message); return; }
        Pip.PipOriginalApps.Programs = _settings.PipOriginalPrograms;
        Pip.PipHoverApps.Preferences = _settings.PipHover;
        // An open Settings window saves its own list with its next change, so it must show this one too.
        if (_settingsWindow is { IsDisposed: false } open) open.AddOriginalProgram(program);
    }

    private void ChangeBookmarks(Action<List<PipSourceBookmark>> change)
    {
        var draft = _settings.Clone();
        change(draft.PipBookmarks);
        try { SaveSettings(draft); _settings.CopyFrom(draft); _settingsHost?.SettingsChanged(); }
        catch (Exception failure) when (IsExpected(failure)) { Alert(T("errors.settings.saveFailed"), failure.Message); }
    }

    private void OpenBookmark(PipSourceBookmark bookmark, bool previewOnly = false)
    {
        if (FullScreenDecision(AppCommand.PickPipSource, 0) != FullScreenAction.Run)
        {
            Alert(T("errors.operation.title"), T("errors.fullScreen.paused"));
            return;
        }
        Attempt(() =>
        {
            ResolvedBookmark resolved = bookmark.Resolve(Screen.AllScreens.Select(screen =>
                new BookmarkDisplay(screen.DeviceName, screen.Bounds, screen.Primary)).ToArray())
                ?? throw new WindowOperationException(T("errors.pip.displayUnavailable"));
            // Only on the display it was saved on, unchanged, is the view's saved place still the same spot.
            bool sameDisplay = !resolved.NeedsPreview && !previewOnly;
            if (!sameDisplay)
            {
                using var preview = new PipBookmarkPreview(bookmark);
                if (preview.ShowDialog() != DialogResult.OK || preview.Selection is not { } selected) return;
                resolved = selected;
            }
            var source = new ScreenPipSource(resolved.Display.Device, resolved.Region);
            source.Require();
            if (source.Screen.Bounds != resolved.Display.Bounds)
                throw new WindowOperationException(T("errors.pip.displayUnavailable"));
            var view = new PipWindow(source, _windows);
            OpenView(view);
            if (bookmark.View is not { } preset || view.IsDisposed) return;
            view.ApplyPreset(preset);
            if (sameDisplay && preset.ViewBounds is { } exact) view.PlaceExactly(exact);
        });
    }

    private bool Pickable(nint window) => _windows.CanControl(window) && !_pips.ContainsKey(window) &&
                                          !HelperViews.Any(view => view.Source == window);

    private bool PickedThroughHelper(nint window) => !CanReach(window) && _helper is { Connected: true };

    private void ShowPicker()
    {
        if (_picker is { IsDisposed: false })
        {
            _picker.Activate();
            return;
        }
        if (NewSettings && SettingsHostNow().ShowPicker(() => new PipPickerOffer(Pickable, PickedThroughHelper, () => _settings.PipBookmarks)
            {
                OpenWindow = window => Run(AppCommand.OpenPip, window),
                OpenDisplay = device => OpenScreenView(new ScreenPipSource(device, null)),
                SelectRegion = device => Attempt(() => SelectRegion(device)),
                OpenRegion = (device, bounds) => OpenScreenView(new ScreenPipSource(device, bounds)),
                OpenBookmark = (bookmark, previewOnly) => OpenBookmark(bookmark, previewOnly),
                Forget = name => ChangeBookmarks(bookmarks =>
                    bookmarks.RemoveAll(bookmark => string.Equals(bookmark.Name, name, StringComparison.CurrentCultureIgnoreCase))),
            }))
            return;

        var picker = new PipSourcePicker(Pickable) { Bookmarks = () => _settings.PipBookmarks, ThroughHelper = PickedThroughHelper };
        picker.WindowChosen += window =>
        {
            if (picker.ChosenWindowMatches) Run(AppCommand.OpenPip, window);
            else Alert(T("errors.operation.title"), T("errors.window.targetUnavailable"));
        };
        picker.ScreenChosen += device => OpenScreenView(new ScreenPipSource(device, null));
        picker.RegionWanted += device => Attempt(() => SelectRegion(device));
        picker.RegionChosen += (device, bounds) => OpenScreenView(new ScreenPipSource(device, bounds));
        picker.BookmarkChosen += bookmark => OpenBookmark(bookmark);
        picker.BookmarkPreviewRequested += bookmark => OpenBookmark(bookmark, previewOnly: true);
        picker.BookmarkRemoved += name => ChangeBookmarks(bookmarks =>
            bookmarks.RemoveAll(bookmark => string.Equals(bookmark.Name, name, StringComparison.CurrentCultureIgnoreCase)));
        _picker = picker;
        picker.FormClosed += (_, _) => _picker = null;
        picker.Show();
        picker.Activate();
    }

    private void SelectRegion(string device)
    {
        if (_cropping is { IsDisposed: false })
            return;
        var source = new ScreenPipSource(device, null);
        source.Require();
        Rectangle selectedDisplay = source.Screen.Bounds;
        var overlay = new CropOverlay(source.Screen.Bounds);
        overlay.Chosen += part =>
        {
            if (_cropping != overlay) return;
            _cropping = null;
            Attempt(() =>
            {
                source.Require();
                if (source.Screen.Bounds != selectedDisplay) throw new WindowOperationException(T("errors.pip.displayUnavailable"));
                OpenScreenView(new ScreenPipSource(device, part));
            });
        };
        _cropping = overlay;
        try
        {
            overlay.ShowOnTop();
        }
        catch
        {
            CancelCrop();
            throw;
        }
    }

    private static bool IsExpected(Exception failure) => failure is WindowOperationException or IOException
        or UnauthorizedAccessException or System.Security.SecurityException or ExternalException;

    private enum Look { None, FilterDark, ContentDark, ColorGlass, LayeredGlass, PlainGlass }

    private Look DarkLook(nint window) =>
        _dark.IsDark(window) ? Look.FilterDark : _content.Has(window, Glass.ContentLook.Dark) ? Look.ContentDark : Look.None;

    private Look GlassLook(nint window) =>
        _windows.IsGlass(window) ? Look.ColorGlass :
        _content.Has(window, Glass.ContentLook.Glass) ? _content.IsPlain(window) ? Look.PlainGlass : Look.LayeredGlass : Look.None;

    // Glass goes first: the two can't share a window.
    private void ToggleDark(nint window) => SwitchLook(window, DarkLook(window), GlassLook(window),
        Glass.ContentOverlay.GraphicsCardPresent ? Look.ContentDark : Look.FilterDark);

    // Plain Glass is the colour-key kind's look, drawn by the effect when the app has areas kept as they are.
    private void ToggleGlass(nint window) => SwitchLook(window, GlassLook(window), DarkLook(window),
        !Glass.ContentOverlay.GraphicsCardPresent ? Look.ColorGlass : _settings.Effects.LayeredGlass ? Look.LayeredGlass :
        _settings.KeptAreas.For(WindowInfo.ProgramOf(window)).Count > 0 ? Look.PlainGlass : Look.ColorGlass);

    // When the new look fails or is refused the old one is put back, so a window never ends up with both, and never
    // loses one for nothing.
    // With replace, the current look is swapped for the wanted one, and put back if that fails.
    private void SwitchLook(nint window, Look current, Look other, Look wanted, bool replace = false)
    {
        if (replace && current != Look.None)
        {
            SetLook(window, current, false);
            try { SetLook(window, wanted, true); }
            catch (Exception failure) when (IsExpected(failure))
            {
                SetLook(window, current, true);
                throw;
            }
            if (GlassLook(window) != wanted && DarkLook(window) != wanted) SetLook(window, current, true);
            return;
        }
        if (current != Look.None)
        {
            SetLook(window, current, false);
            return;
        }
        // Hidden behind a view or tile: both looks work from what is on screen, where it isn't.
        if (_windows.IsHidden(window) && !_content.Has(window))
            throw new WindowOperationException(T("errors.window.showFirst"));
        if (other != Look.None)
        {
            SetLook(window, other, false);
            if (Has(other)) throw new WindowOperationException(T("errors.effects.otherStayed"));
        }
        try
        {
            SetLook(window, wanted, true);
            if (Has(wanted)) return;
        }
        catch (Exception failure) when (IsExpected(failure) && other != Look.None)
        {
            PutBack(failure.Message);
            throw;
        }
        if (other != Look.None) PutBack(null); // Refused without an error, as Dark is for a window that is dark already.

        bool Has(Look look) => look is Look.FilterDark or Look.ContentDark ? DarkLook(window) == look : GlassLook(window) == look;

        void PutBack(string? problem)
        {
            try { SetLook(window, other, true); }
            catch (Exception failure) when (IsExpected(failure))
            {
                throw new WindowOperationException(problem is null ? failure.Message : problem + Environment.NewLine + failure.Message);
            }
        }
    }

    private void SetLook(nint window, Look look, bool on)
    {
        switch (look)
        {
            case Look.FilterDark:
                if (_dark.IsDark(window) != on) _dark.Toggle(window);
                break;
            case Look.ContentDark:
                if (on && !_content.Has(window, Glass.ContentLook.Dark) && _dark.RefusesAsAlreadyDark(window)) break;
                if (on != _content.Has(window, Glass.ContentLook.Dark)) _content.Toggle(window, Glass.ContentLook.Dark);
                break;
            case Look.LayeredGlass:
                if (on != _content.Has(window, Glass.ContentLook.Glass)) _content.Toggle(window, Glass.ContentLook.Glass);
                break;
            case Look.PlainGlass:
                if (on != _content.Has(window, Glass.ContentLook.Glass)) _content.Toggle(window, Glass.ContentLook.Glass, plain: true);
                break;
            case Look.ColorGlass:
                if (_windows.IsGlass(window) != on) _windows.ToggleGlass(window);
                break;
        }
        // Which kind ran, and what became of the original: hidden under the effect, and whether it still takes presses.
        Diagnostics.Log.Event("effect", ("look", look), ("on", on), ("program", Diagnostics.LogValue.ProgramOf(window)),
            ("concealed", WindowInfo.IsConcealed(window)),
            ("clickThrough", (User32.GetWindowLongPtr(window, User32.GWL_EXSTYLE) & User32.WS_EX_TRANSPARENT) != 0));
    }

    private readonly PressWatch _pressWatch = new();

    // The watchdog (INV-18): a look whose window lets presses through, or catches them itself, for a second is turned
    // off, and the person is told. Colour-key Glass is left out: Windows passes presses on its see-through colour by design.
    private void FollowLookPresses()
    {
        if (!_settings.StopEffectsWithoutClicks)
        {
            _pressWatch.Clear();
            return;
        }
        if (_content.Count == 0 && !_dark.Targets.Any()) return;
        var answers = _content.Sources.Select(window => (window, PressWatch.TakesPresses(window, _content.OverlayOf(window), _windows)))
            .Concat(_dark.Targets.Select(window => (window, PressWatch.TakesPresses(window, _dark.OverlayOf(window), _windows))))
            .ToList();
        foreach (nint window in _pressWatch.Check(answers, Environment.TickCount64))
        {
            Look look = DarkLook(window) is var dark and not Look.None ? dark : GlassLook(window);
            if (look is Look.None or Look.ColorGlass) continue;
            try { SetLook(window, look, false); }
            catch (Exception failure) when (IsExpected(failure))
            {
                Diagnostics.Log.Swallowed(failure);
                continue;
            }
            Diagnostics.Log.Event("effect.watchdog", ("look", look), ("program", Diagnostics.LogValue.ProgramOf(window)));
            Alert(T("errors.operation.title"), string.Format(T("errors.effects.stoppedPresses"), WindowInfo.Title(window)));
        }
    }

    private void ShowOpacity(nint window, byte alpha)
    {
        if (WindowInfo.TryGetVisibleBounds(window, out Rectangle bounds))
            _flash.ShowOver(bounds, string.Format(T("window.opacity.percent"), WindowController.PercentOf(alpha)));
    }

    private void Confirm(string title, string text)
    {
        Remember(title, text);
        if (_settings.Notifications == NotificationMode.All)
            Balloon(title, text, ToolTipIcon.None);
    }

    // Shown unless notifications are off, or it would look like nothing happened. A helper's go to the ordinary copy,
    // which decides.
    private void Alert(string title, string text, ToolTipIcon icon = ToolTipIcon.Warning)
    {
        Remember(title, text);
        if (_role == AppRole.Helper || _settings.Notifications != NotificationMode.Off)
            Balloon(title, text, icon);
    }

    private void Remember(string title, string text)
    {
        _lastStatus = title + ": " + text;
        ShowStatus();
    }

    private void ShowStatus() => _statusItem.Text = string.Format(T("tray.result"), MenuText(_lastStatus));

    // Windows reports a click on any balloon the same way, so each balloon sets this, and one without an action clears
    // it: a later error can't open an earlier offer.
    private Action? _balloonAction;

    private void Balloon(string title, string text, ToolTipIcon icon, Action? onClick = null)
    {
        if (_role == AppRole.Helper)
        {
            // No icon of its own: the ordinary copy shows it.
            if (_ordinary?.Send(new HelperLink.Message(HelperLink.Alert, Title: title, Text: text, Icon: (int)icon)) != true)
                Diagnostics.Log.Event("helper.alertLost");
            else
                Diagnostics.Log.Event("notice.forwarded");
            return;
        }
        _balloonAction = onClick;
        _tray.ShowBalloonTip(BalloonMilliseconds, title, string.IsNullOrEmpty(text) ? " " : text, icon);
    }

    // "&" would otherwise vanish as a shortcut mark.
    private static string MenuText(string text)
    {
        string flat = text.ReplaceLineEndings(" ");
        if (flat.Length > MenuTextLimit)
        {
            int end = char.IsHighSurrogate(flat[MenuTextLimit - 1]) ? MenuTextLimit - 1 : MenuTextLimit;
            flat = flat[..end] + "…";
        }

        return flat.Replace("&", "&&");
    }

    private void CancelCrop()
    {
        var overlay = _cropping;
        _cropping = null;
        _croppingWindow = 0;
        overlay?.Close();
    }

    // One for every window: a form never disposes the icon it is given.
    private static readonly Lazy<Icon> s_icon = new(() =>
        (Environment.ProcessPath is { } path ? Icon.ExtractAssociatedIcon(path) : null) ?? SystemIcons.Application);

    internal static Icon LoadIcon() => s_icon.Value;
}
