using System.Diagnostics;
using System.Text.Json;
using WinScreen.Link;
using WinScreen.Native;
using WinScreen.Settings;

namespace WinScreen.Tray;

// What the Settings program asks of WinScreen, answered on WinScreen's UI thread.
internal sealed class SettingsHooks
{
    public required Func<AppSettings> Settings { get; init; }
    public required Func<AppSettings, IReadOnlyList<HotkeyProblem>> Apply { get; init; }
    public required Func<AppCommand, bool> Registered { get; init; }
    public required Func<bool> StartsWithWindows { get; init; }
    public required Func<string, bool> HotkeyFree { get; init; }
    public required Func<SettingsCapabilities> Capabilities { get; init; }
    public Action<string, string?> Run { get; init; } = (_, _) => { };
    public Action<SettingsPlacement> Placement { get; init; } = _ => { };
    public Action CheckForUpdates { get; init; } = () => { };
    public Action RestartToUpdate { get; init; } = () => { };
    public Func<ProgramSetup, int> CountMatches { get; init; } = _ => 0;
    public Func<string, int, AppIcon?> Icon { get; init; } = (_, _) => null;
}

// WinScreen's side of the Settings program's picker ("Choose what to show"), one at a time.
internal interface IPickerOwner
{
    PickerContent Sources();
    // For the rows of the last Sources: what to run away from the UI thread, which answers hello meanwhile.
    Func<IReadOnlyList<PickerIcon>> Icons();
    // Null when the choice can go ahead; else why not.
    string? Check(PickerChoice choice);
    void Run(PickerChoice choice);
    // Null once shown; else why it couldn't be.
    string? Preview(int row, bool restore);
    bool Minimized(int row);
    void Remove(int row);
}

// WinScreen's end of its Settings program (WinScreen.Settings.exe in the Settings folder beside WinScreen.exe): one at
// a time, started for Settings or for an info or update window, gone when its last window closes, the link breaks,
// or WinScreen ends. Settings never reads the settings file; it gets the settings from here and sends back what it
// changed.
internal sealed class SettingsHost : IDisposable
{
    internal const string Folder = "Settings";
    internal const string ProgramName = "WinScreen.Settings.exe";

    // Read from hooks and any thread: the Settings process counts as WinScreen's own (OwnProcess).
    private static volatile uint s_running;

    private readonly SettingsHooks _hooks;
    private readonly Action<Action> _post;
    private readonly Func<string, string, uint> _start;
    private readonly string _dataFolder;
    private SettingsServer? _server;
    private Process? _process;
    private uint _child;
    private string _sent = "";
    private int _nextQuestion;
    private readonly Dictionary<int, Action<bool>> _questions = [];
    private readonly ManualResetEventSlim _closed = new(true);
    private volatile string? _closingApply;
    private volatile bool _closingImported;
    private bool _applying;
    private volatile bool _closing;
    // What is sent before Settings said hello waits for it: the link isn't there yet.
    private bool _greeted;
    private readonly List<SettingsMessage> _waiting = [];
    private int _nextInfo;
    private readonly Dictionary<int, Action<int>> _infoButtons = [];
    private RemoteUpdateView? _update;
    private IPickerOwner? _picker;
    private bool _previewing;

    // start: the program and its arguments; returns the process started, or 0. post: runs on WinScreen's UI thread.
    internal SettingsHost(SettingsHooks hooks, string dataFolder, Action<Action> post, Func<string, string, uint>? start = null)
    {
        _hooks = hooks;
        _dataFolder = dataFolder;
        _post = post;
        _start = start ?? StartProcess;
    }

    internal static uint RunningProcess => s_running;

    internal static string ProgramPath => Path.Combine(AppContext.BaseDirectory, Folder, ProgramName);

    internal bool IsRunning => _child != 0;

    // The Settings window is shown, not only an info or update window.
    internal bool IsShown { get; private set; }

    // A shortcut box in Settings is listening: WinScreen's own shortcuts go to it instead of running.
    internal bool Capturing { get; private set; }

    // Only while Settings is in front: a box keeps the keyboard when another app comes forward, and that app's shortcuts
    // must still work there (the old window took them only while it had the keyboard).
    internal bool TakesShortcutsFrom(nint foreground) => Capturing && BelongsToSettings(foreground);

    // Settings' windows that are shown, lowest first.
    internal IReadOnlyList<nint> Windows { get; private set; } = [];

    // The page Settings shows.
    internal int Page { get; private set; }

    internal event Action? Ended;

    // The program ended before it ever answered, and nobody closed it: it couldn't open.
    internal event Action? FailedToStart;

    internal bool Open(int page = 0, bool quietly = false)
    {
        if (_child != 0)
        {
            User32.AllowSetForegroundWindow(_child);
            Deliver(new SettingsMessage(SettingsKind.ShowPage, Number: page));
            Deliver(new SettingsMessage(SettingsKind.Activate));
            IsShown = true;
            return true;
        }
        if (!Start(page, quietly, settings: true)) return false;
        IsShown = true;
        return true;
    }

    // settings: with the Settings window; without, the program waits for the window it is started for.
    private bool Start(int page, bool quietly, bool settings)
    {
        string pipe = "WinScreen.Settings." + Guid.NewGuid().ToString("N");
        var server = new SettingsServer(pipe, PipePeers.Client);
        server.Received += message => Receive(server, message);
        server.ConnectionChanged += connected => { if (!connected) _post(() => End(server)); };
        server.Start();
        string arguments = $"--link {pipe} --parent {Environment.ProcessId} --data-folder \"{_dataFolder}\" --page {page}" +
                           (quietly ? " --quiet" : "") + (settings ? "" : " --no-settings");
        uint child = _start(ProgramPath, arguments);
        if (child == 0)
        {
            server.Dispose();
            Diagnostics.Log.Event("settings.startFailed");
            return false;
        }
        _server = server;
        _child = child;
        s_running = child;
        _closed.Reset();
        _sent = "";
        _greeted = false;
        Page = page;
        server.Expect(child);
        if (!quietly) User32.AllowSetForegroundWindow(child);
        Diagnostics.Log.Event("settings.started", ("process", (int)child));
        return true;
    }

    private uint StartProcess(string program, string arguments)
    {
        try
        {
            Process process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false })!;
            process.EnableRaisingEvents = true;
            // Gone before it ever connected (or after a crash): nothing else would tell.
            process.Exited += (_, _) => _post(() => { if (_process == process) End(_server); });
            _process = process;
            return (uint)process.Id;
        }
        catch (Exception failure) when (failure is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            Diagnostics.Log.Error("settings.startFailed", failure);
            return 0;
        }
    }

    private void Receive(SettingsServer from, SettingsMessage message)
    {
        // While WinScreen waits for Settings to close (on its own UI thread), the last change and the end come here.
        if (_closing && message.Kind == SettingsKind.Apply) (_closingApply, _closingImported) = (message.Json, message.Flag);
        if (message.Kind == SettingsKind.Closed) _closed.Set();
        _post(() => { if (from == _server) Handle(message); });
    }

    private void Handle(SettingsMessage message)
    {
        switch (message.Kind)
        {
            case SettingsKind.Hello:
                SendSettings();
                Diagnostics.Log.Event("settings.greeted");
                _greeted = true;
                foreach (SettingsMessage waiting in _waiting) Send(waiting);
                _waiting.Clear();
                break;
            case SettingsKind.Apply when !_closing && message.Json is { } json:
                IReadOnlyList<HotkeyProblem> problems = ApplyFrom(json, message.Flag, out string? failed);
                Send(new SettingsMessage(SettingsKind.Applied, Text: failed, Json: JsonSerializer.Serialize(problems), List: Registered(), Id: message.Id));
                break;
            case SettingsKind.CaptureBegin:
                Capturing = true;
                break;
            case SettingsKind.CaptureEnd:
                Capturing = false;
                break;
            case SettingsKind.IsHotkeyFree when message.Text is { } shortcut:
                Send(new SettingsMessage(SettingsKind.HotkeyFree, Text: shortcut, Flag: _hooks.HotkeyFree(shortcut)));
                break;
            case SettingsKind.Windows:
                Windows = [.. (message.Windows ?? []).Select(window => (nint)window).Where(BelongsToSettings)];
                break;
            case SettingsKind.Placement when message.Json is { } json:
                if (Read<SettingsPlacement>(json) is { } placement) _hooks.Placement(placement);
                break;
            case SettingsKind.Run when message.Text is { } action:
                _hooks.Run(action, message.Json);
                break;
            case SettingsKind.Page:
                Page = message.Number;
                break;
            case SettingsKind.Answer:
                if (_questions.Remove(message.Id, out Action<bool>? answered)) answered(message.Flag);
                break;
            case SettingsKind.CheckForUpdates:
                _hooks.CheckForUpdates();
                break;
            case SettingsKind.RestartToUpdate:
                _hooks.RestartToUpdate();
                break;
            case SettingsKind.SettingsClosed:
                IsShown = false;
                Capturing = false;
                break;
            case SettingsKind.InfoButton:
                if (_infoButtons.TryGetValue(message.Id, out Action<int>? pressed)) pressed(message.Number);
                break;
            case SettingsKind.InfoClosed:
                _infoButtons.Remove(message.Id);
                break;
            case SettingsKind.UpdateAction:
                _update?.Run();
                break;
            case SettingsKind.UpdateClosed:
                if (_update is { } closed) closed.IsDisposed = true;
                _update = null;
                break;
            case SettingsKind.PickerRefresh when _picker is { } picker:
                SendSources(picker, null);
                break;
            case SettingsKind.PickerChoose when _picker is { } picker && message.Json is { } json:
                if (Read<PickerChoice>(json) is not { } choice) break;
                string? refused = picker.Check(choice);
                Diagnostics.Log.Event("picker.choice", ("open", choice.How == PickerHow.Open), ("refused", refused is not null));
                if (refused is not null)
                {
                    SendSources(picker, refused);
                    break;
                }
                _picker = null;
                Send(new SettingsMessage(SettingsKind.PickerClose));
                picker.Run(choice);
                break;
            case SettingsKind.PickerPreview when _picker is { } picker && !_previewing:
                if (!message.Flag && picker.Minimized(message.Number))
                {
                    Send(new SettingsMessage(SettingsKind.PickerMinimized, Text: Localization.UiText.T("pip.sources.previewMinimized"), Number: message.Number));
                    break;
                }
                // A preview waits for its window to close, and messages go on arriving meanwhile.
                _previewing = true;
                string? problem;
                try { problem = picker.Preview(message.Number, message.Flag); }
                finally { _previewing = false; }
                if (problem is not null && _picker == picker) SendSources(picker, problem);
                break;
            case SettingsKind.PickerForget when _picker is { } picker:
                picker.Remove(message.Number);
                SendSources(picker, null);
                break;
            case SettingsKind.PickerClosed:
                _picker = null;
                break;
            case SettingsKind.CountMatches when message.Json is { } json:
                if (Read<ProgramSetup>(json) is { } setup)
                    Send(new SettingsMessage(SettingsKind.Matches, Number: _hooks.CountMatches(setup), Id: message.Id));
                break;
            case SettingsKind.IconsWanted when message.List is { Length: > 0 } names:
                SendIcons(_server, [.. names.Take(SettingsIcons.MostNames)], 0, message.Number, message.Id);
                break;
        }
    }

    // imported: from a settings file; WinScreen keeps the file it had aside first.
    // failed: why the settings couldn't be saved (a file or the sign-in entry refused); Settings shows it, as the old
    // window did, and its next change tries again.
    private IReadOnlyList<HotkeyProblem> ApplyFrom(string json, bool imported, out string? failed)
    {
        failed = null;
        AppSettings settings;
        try { settings = AppSettings.Parse(json); }
        catch (JsonException failure)
        {
            Diagnostics.Log.Error("settings.unreadable", failure);
            return [];
        }
        settings.Imported = imported;
        // Settings sends everything back. Start with Windows as it was is not asked for: WinScreen would otherwise set
        // up its sign-in entry again, and a copy without administrator rights can't remove another copy's task.
        if (settings.StartWithWindows == _hooks.StartsWithWindows() && settings.RunAsAdministrator == _hooks.Settings().RunAsAdministrator)
            settings.StartWithWindows = null;
        IReadOnlyList<HotkeyProblem> problems;
        // Settings' own change isn't sent back to it as a change of WinScreen's.
        _applying = true;
        try { problems = _hooks.Apply(settings); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Diagnostics.Log.Error("settings.applyFailed", failure);
            failed = failure.Message;
            return [];
        }
        finally { _applying = false; }
        if (problems.Count == 0) _sent = Serialized(WithStartup(_hooks.Settings()));
        return problems;
    }

    private AppSettings WithStartup(AppSettings settings)
    {
        AppSettings copy = settings.Clone();
        copy.StartWithWindows = _hooks.StartsWithWindows();
        return copy;
    }

    // Only Settings' own windows: a handle from the link never names a window of another program.
    private bool BelongsToSettings(nint window) =>
        User32.IsWindow(window) && User32.GetWindowThreadProcessId(window, out uint process) != 0 && process == _child;

    private void SendSettings()
    {
        _sent = Serialized(WithStartup(_hooks.Settings()));
        Send(new SettingsMessage(SettingsKind.Settings, Json: _sent, Text: JsonSerializer.Serialize(_hooks.Capabilities()), List: Registered()));
    }

    // WinScreen changed settings itself (a rule saved from a window's menu, the helper's save): Settings merges them.
    internal void SettingsChanged()
    {
        if (_child == 0 || _sent.Length == 0 || _applying) return;
        string now = Serialized(WithStartup(_hooks.Settings()));
        string changes = AppSettings.Changes(_sent, now);
        _sent = now;
        if (changes != "{}") Send(new SettingsMessage(SettingsKind.Changed, Json: changes, List: Registered()));
    }

    internal void Theme(bool dark, bool highContrast) =>
        Deliver(new SettingsMessage(SettingsKind.Theme, Text: dark ? "dark" : "light", Flag: highContrast));

    internal void ShowBackgroundOf(string program) => Deliver(new SettingsMessage(SettingsKind.ShowBackground, Text: program));

    // The window chosen for Settings' Add a window, as a background's item.
    internal void WindowPicked(string item) => Deliver(new SettingsMessage(SettingsKind.WindowPicked, Text: item));

    internal void UpdateState(bool ready) => Deliver(new SettingsMessage(SettingsKind.UpdateState, Text: ready ? "ready" : ""));

    // Facts in a window of the Settings program, started for it if it isn't running. pressed: the button's index.
    internal bool ShowInfo(string title, string text, IReadOnlyList<(string Text, bool Enabled)> buttons, Action<int> pressed)
    {
        if (_child == 0 && !Start(0, quietly: false, settings: false)) return false;
        User32.AllowSetForegroundWindow(_child);
        int id = ++_nextInfo;
        _infoButtons[id] = pressed;
        var content = new InfoContent(title, text, [.. buttons.Select(button => button.Text)], [.. buttons.Select(button => button.Enabled)]);
        Deliver(new SettingsMessage(SettingsKind.ShowInfo, Json: JsonSerializer.Serialize(content), Id: id));
        return true;
    }

    // The update window of the Settings program, one at a time; null when the program couldn't start.
    internal IUpdateView? ShowUpdate()
    {
        if (_update is null && _child == 0 && !Start(0, quietly: false, settings: false)) return null;
        User32.AllowSetForegroundWindow(_child);
        Deliver(new SettingsMessage(SettingsKind.UpdateShow));
        return _update ??= new RemoteUpdateView(this);
    }

    private sealed class RemoteUpdateView(SettingsHost host) : IUpdateView
    {
        private Action? _run;

        public bool IsDisposed { get; set; }

        public void Say(string text, int? percent = null)
        {
            _run = null;
            if (!IsDisposed) host.Deliver(new SettingsMessage(SettingsKind.UpdateSay, Text: text, Number: percent ?? 0, Flag: percent is not null));
        }

        public void Offer(string text, string action, Action run)
        {
            _run = run;
            if (!IsDisposed) host.Deliver(new SettingsMessage(SettingsKind.UpdateOffer, Text: text, List: [action]));
        }

        public void BringForward()
        {
            if (!IsDisposed) host.ShowUpdate();
        }

        internal void Run() => _run?.Invoke();
    }

    internal bool PickerOpen => _picker is not null;

    // The picker in the Settings program, started for it if it isn't running; an open one comes forward as it is.
    internal bool ShowPicker(Func<IPickerOwner> make)
    {
        if (_child == 0 && !Start(0, quietly: false, settings: false)) return false;
        User32.AllowSetForegroundWindow(_child);
        if (_picker is not null)
        {
            Deliver(new SettingsMessage(SettingsKind.PickerShow));
            return true;
        }
        Diagnostics.Log.Event("picker.show", ("started", !_greeted));
        IPickerOwner picker = make();
        _picker = picker;
        Deliver(new SettingsMessage(SettingsKind.PickerShow, Json: JsonSerializer.Serialize(picker.Sources())));
        // Icons after the rows, which show without them; made while the program starts, if it is starting.
        SendIcons(picker);
        return true;
    }

    private void SendSources(IPickerOwner picker, string? problem)
    {
        Send(new SettingsMessage(SettingsKind.PickerSources, Text: problem, Json: JsonSerializer.Serialize(picker.Sources())));
        SendIcons(picker);
    }

    private void SendIcons(IPickerOwner picker)
    {
        if (_picker != picker) return;
        Func<IReadOnlyList<PickerIcon>> make = picker.Icons();
        Task.Run(() =>
        {
            string icons = JsonSerializer.Serialize(make());
            _post(() => { if (_picker == picker) Deliver(new SettingsMessage(SettingsKind.PickerIcons, Json: icons)); });
        });
    }

    // A few at a time, each turn on the UI thread its own message: a file's icon can take a while to read. The last
    // says so (Flag), and Settings asks again later for the names it got nothing for.
    private void SendIcons(SettingsServer? server, string[] names, int from, int pixels, int id)
    {
        if (server is null || server != _server) return;
        string[] turn = names[from..Math.Min(names.Length, from + SettingsIcons.ByTurn)];
        AppIcon[] made = [.. turn.Select(name => _hooks.Icon(name, pixels)).OfType<AppIcon>()];
        bool last = from + turn.Length >= names.Length;
        Send(new SettingsMessage(SettingsKind.Icons, Json: JsonSerializer.Serialize(made), Flag: last, Id: id));
        if (!last) _post(() => SendIcons(server, names, from + turn.Length, pixels, id));
    }

    // A shortcut pressed while a box listens.
    internal void Captured(string shortcut) => Send(new SettingsMessage(SettingsKind.CaptureKey, Text: shortcut));

    // Over Settings; never answered when Settings closes first.
    internal bool Ask(string question, Action<bool> answer)
    {
        if (_child == 0) return false;
        int id = ++_nextQuestion;
        _questions[id] = answer;
        User32.AllowSetForegroundWindow(_child);
        Deliver(new SettingsMessage(SettingsKind.Ask, Text: question, Id: id));
        return true;
    }

    // On exit, restart and session end: Settings applies a change still settling and closes. The change it sends is
    // applied here, on the caller's thread, since the UI thread is the one waiting.
    internal void Close(TimeSpan wait)
    {
        if (_child == 0) return;
        _closing = true;
        _closingApply = null;
        if (Send(new SettingsMessage(SettingsKind.Close))) _closed.Wait(wait);
        if (_closingApply is { } json) ApplyFrom(json, _closingImported, out _); // Closing: nobody left to tell.
        _closing = false;
        End(_server, endProcess: true);
    }

    private bool Send(SettingsMessage message) => _server?.Send(message) == true;

    private void Deliver(SettingsMessage message)
    {
        if (_child == 0) return;
        if (_greeted) Send(message);
        else _waiting.Add(message);
    }

    // Before an update or uninstall replaces the program folder: a Settings left by a WinScreen that ended without it
    // (it follows its WinScreen out on its own, but may still be on its way) must not hold its files.
    internal static void EndLeftOver()
    {
        foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ProgramName)))
            using (process)
            {
                try
                {
                    if (!string.Equals(process.MainModule?.FileName, ProgramPath, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!process.WaitForExit(2000)) process.Kill();
                }
                catch (Exception failure) when (failure is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    Diagnostics.Log.Swallowed(failure);
                }
            }
    }

    private void End(SettingsServer? server, bool endProcess = false)
    {
        if (server is null || server != _server) return;
        bool failed = !_greeted && !endProcess && !_closing;
        uint child = _child;
        Process? process = _process;
        _server = null;
        _process = null;
        _child = 0;
        s_running = 0;
        Capturing = false;
        IsShown = false;
        _greeted = false;
        _waiting.Clear();
        _infoButtons.Clear();
        if (_update is { } update) update.IsDisposed = true;
        _update = null;
        _picker = null;
        Windows = [];
        _questions.Clear();
        _closed.Set();
        server.Dispose();
        if (endProcess && process is { HasExited: false })
        {
            // Settings had its second to close; a hung one must not keep files of the program folder open.
            try { process.Kill(); }
            catch (Exception failure) when (failure is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                Diagnostics.Log.Swallowed(failure);
            }
        }
        process?.Dispose();
        Diagnostics.Log.Event("settings.ended", ("process", (int)child), ("answered", !failed));
        Ended?.Invoke();
        if (failed) FailedToStart?.Invoke();
    }

    private string[] Registered() =>
        [.. CommandCatalog.All.Where(_hooks.Registered).Select(command => command.ToString())];

    private static string Serialized(AppSettings settings) => JsonSerializer.Serialize(settings);

    private static T? Read<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json); }
        catch (JsonException) { return null; }
    }

    public void Dispose() => End(_server, endProcess: true);
}
