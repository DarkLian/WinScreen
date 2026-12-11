using System.Collections.Concurrent;
using System.Text.Json;
using WinScreen.Link;
using WinScreen.Settings;
using WinScreen.Tray;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

/// <summary>
/// WinScreen's end of the link to its Settings program (P2-15 Stage 2), against a fake Settings in this process: the
/// client end the real one uses, on a pipe the host made. The host posts what it handles to "WinScreen's UI thread",
/// which here is the test's own thread, pumping while it waits.
/// </summary>
public sealed class SettingsLinkTests : IDisposable
{
    private readonly BlockingCollection<Action> _uiThread = [];
    private readonly ConcurrentQueue<SettingsMessage> _toSettings = new();
    private readonly List<AppSettings> _applied = [];
    private readonly List<(string Action, string? Json)> _runs = [];
    private readonly List<SettingsPlacement> _placements = [];
    private AppSettings _settings = new();
    private IReadOnlyList<HotkeyProblem> _problems = [];
    private Exception? _applyFails;
    private SettingsClient? _client;
    private string? _arguments;
    private readonly SettingsHost _host;

    public SettingsLinkTests()
    {
        var hooks = new SettingsHooks
        {
            Settings = () => _settings,
            Apply = settings =>
            {
                _applied.Add(settings);
                if (_applyFails is { } failure) throw failure;
                if (_problems.Count == 0) _settings = settings;
                return _problems;
            },
            Registered = command => command == AppCommand.TogglePin,
            StartsWithWindows = () => true,
            HotkeyFree = shortcut => shortcut != "Ctrl+Alt+K",
            Capabilities = () => new SettingsCapabilities(EnhancedHover: true, RefreshRate: 144),
            Run = (action, json) => _runs.Add((action, json)),
            Placement = _placements.Add,
            CountMatches = setup => setup.TitleContains == "Notes" ? 2 : 0,
        };
        _host = new SettingsHost(hooks, @"C:\Data", _uiThread.Add, StartFake);
    }

    private uint StartFake(string program, string arguments)
    {
        _arguments = arguments;
        return (uint)Environment.ProcessId;
    }

    // Started by Open, or by what start says (an info or update window).
    private void Connect(Func<bool>? start = null)
    {
        Assert.True((start ?? (() => _host.Open(page: 3)))());
        string pipe = Argument("--link");
        _client = new SettingsClient(pipe, (uint)Environment.ProcessId, Native.PipePeers.Server);
        _client.Received += _toSettings.Enqueue;
        Assert.True(_client.Connect(TimeSpan.FromSeconds(5)));
    }

    private string Argument(string name)
    {
        string[] parts = _arguments!.Split(' ');
        return parts[Array.IndexOf(parts, name) + 1];
    }

    private void Pump(Func<bool> until)
    {
        long end = Environment.TickCount64 + 5000;
        while (!until())
        {
            if (_uiThread.TryTake(out Action? action, 20)) action();
            Assert.True(Environment.TickCount64 < end, "The link never got there.");
        }
    }

    private SettingsMessage Next(string kind)
    {
        SettingsMessage? found = null;
        Pump(() =>
        {
            while (found is null && _toSettings.TryDequeue(out SettingsMessage? message))
                if (message.Kind == kind) found = message;
            return found is not null;
        });
        return found!;
    }

    private SettingsMessage Hello()
    {
        Connect();
        _client!.Send(new SettingsMessage(SettingsKind.Hello));
        return Next(SettingsKind.Settings);
    }

    public void Dispose()
    {
        _client?.Dispose();
        _host.Dispose();
    }

    [Fact]
    public void Settings_starts_with_the_link_its_parent_the_data_folder_and_the_page()
    {
        Connect();
        Assert.Equal(Environment.ProcessId.ToString(), Argument("--parent"));
        Assert.Equal("3", Argument("--page"));
        Assert.Contains("--data-folder \"C:\\Data\"", _arguments);
        Assert.DoesNotContain("--quiet", _arguments);
        Assert.StartsWith("WinScreen.Settings.", Argument("--link"));
    }

    [Fact]
    public void Hello_gets_the_whole_settings_what_only_WinScreen_knows_and_the_registered_shortcuts()
    {
        _settings = new AppSettings { DefaultOpacityPercent = 55 };
        SettingsMessage reply = Hello();
        AppSettings sent = AppSettings.Parse(reply.Json!);
        Assert.Equal(55, sent.DefaultOpacityPercent);
        Assert.True(sent.StartWithWindows); // From Windows, not the file.
        Assert.Equal(144, JsonSerializer.Deserialize<SettingsCapabilities>(reply.Text!)!.RefreshRate);
        Assert.Equal([nameof(AppCommand.TogglePin)], reply.List!);
    }

    [Fact]
    public void A_change_is_applied_by_WinScreen_and_answered_with_its_problems()
    {
        Hello();
        AppSettings changed = _settings.Clone();
        changed.DefaultOpacityPercent = 30;
        _client!.Send(new SettingsMessage(SettingsKind.Apply, Json: JsonSerializer.Serialize(changed), Id: 7));
        SettingsMessage applied = Next(SettingsKind.Applied);
        Assert.Equal(7, applied.Id);
        Assert.Empty(JsonSerializer.Deserialize<HotkeyProblem[]>(applied.Json!)!);
        Assert.Equal(30, Assert.Single(_applied).DefaultOpacityPercent);

        _problems = [new HotkeyProblem(AppCommand.TogglePin, "taken")];
        _client.Send(new SettingsMessage(SettingsKind.Apply, Json: JsonSerializer.Serialize(changed), Id: 8));
        applied = Next(SettingsKind.Applied);
        Assert.Equal(8, applied.Id);
        Assert.Equal("taken", Assert.Single(JsonSerializer.Deserialize<HotkeyProblem[]>(applied.Json!)!).Message);
    }

    // Settings sends the whole settings back; Start with Windows as WinScreen sent it, with Run as administrator as it
    // was, is left alone (a copy with another data folder once tried to remove the person's own sign-in task).
    [Fact]
    public void Start_with_Windows_is_only_applied_when_it_or_Run_as_administrator_changed()
    {
        Hello();
        AppSettings same = _settings.Clone();
        same.StartWithWindows = true;
        same.DefaultOpacityPercent = 30;
        _client!.Send(new SettingsMessage(SettingsKind.Apply, Json: JsonSerializer.Serialize(same), Id: 1));
        Next(SettingsKind.Applied);
        Assert.Null(Assert.Single(_applied).StartWithWindows);

        AppSettings off = _settings.Clone();
        off.StartWithWindows = false;
        _client.Send(new SettingsMessage(SettingsKind.Apply, Json: JsonSerializer.Serialize(off), Id: 2));
        Next(SettingsKind.Applied);
        Assert.False(_applied[1].StartWithWindows);

        AppSettings elevated = _settings.Clone();
        elevated.StartWithWindows = true;
        elevated.RunAsAdministrator = !_settings.RunAsAdministrator;
        _client.Send(new SettingsMessage(SettingsKind.Apply, Json: JsonSerializer.Serialize(elevated), Id: 3));
        Next(SettingsKind.Applied);
        Assert.True(_applied[2].StartWithWindows);
    }

    // The settings file or the sign-in entry refused: Settings is told why, WinScreen goes on, and the next change is
    // applied as usual.
    [Fact]
    public void A_change_WinScreen_could_not_save_is_answered_with_why_and_WinScreen_goes_on()
    {
        Hello();
        AppSettings changed = _settings.Clone();
        changed.DefaultOpacityPercent = 30;
        _applyFails = new IOException("The settings file is in use.");
        _client!.Send(new SettingsMessage(SettingsKind.Apply, Json: JsonSerializer.Serialize(changed), Id: 1));
        SettingsMessage refused = Next(SettingsKind.Applied);
        Assert.Equal(1, refused.Id);
        Assert.Equal("The settings file is in use.", refused.Text);

        _applyFails = null;
        _client.Send(new SettingsMessage(SettingsKind.Apply, Json: JsonSerializer.Serialize(changed), Id: 2));
        SettingsMessage applied = Next(SettingsKind.Applied);
        Assert.Null(applied.Text);
        Assert.Equal(30, _settings.DefaultOpacityPercent);
    }

    [Fact]
    public void An_unreadable_change_is_not_applied()
    {
        Hello();
        _client!.Send(new SettingsMessage(SettingsKind.Apply, Json: "[1, 2", Id: 1));
        Next(SettingsKind.Applied);
        Assert.Empty(_applied);
    }

    [Fact]
    public void While_a_shortcut_box_listens_WinScreen_hands_it_the_shortcuts()
    {
        Hello();
        _client!.Send(new SettingsMessage(SettingsKind.CaptureBegin));
        Pump(() => _host.Capturing);
        _host.Captured("Ctrl+Alt+T");
        Assert.Equal("Ctrl+Alt+T", Next(SettingsKind.CaptureKey).Text);
        _client.Send(new SettingsMessage(SettingsKind.CaptureEnd));
        Pump(() => !_host.Capturing);
    }

    // A box keeps the keyboard when another app comes forward: WinScreen's shortcuts run there as usual.
    [Fact]
    public void Shortcuts_go_to_a_listening_box_only_while_Settings_is_in_front()
    {
        Hello();
        _client!.Send(new SettingsMessage(SettingsKind.CaptureBegin));
        Pump(() => _host.Capturing);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var settingsWindow = new Form(); // This process stands in for Settings.
            Assert.True(_host.TakesShortcutsFrom(settingsWindow.Handle));
        });
        Assert.False(_host.TakesShortcutsFrom(0));
        Assert.False(_host.TakesShortcutsFrom(Native.User32.GetShellWindow())); // Another program's window.
        _client.Send(new SettingsMessage(SettingsKind.CaptureEnd));
        Pump(() => !_host.Capturing);
    }

    [Fact]
    public void Whether_a_shortcut_is_free_is_WinScreens_to_say()
    {
        Hello();
        _client!.Send(new SettingsMessage(SettingsKind.IsHotkeyFree, Text: "Ctrl+Alt+K"));
        SettingsMessage taken = Next(SettingsKind.HotkeyFree);
        Assert.Equal("Ctrl+Alt+K", taken.Text);
        Assert.False(taken.Flag);
        _client.Send(new SettingsMessage(SettingsKind.IsHotkeyFree, Text: "Ctrl+Alt+J"));
        Assert.True(Next(SettingsKind.HotkeyFree).Flag);
    }

    [Fact]
    public void Only_windows_of_the_Settings_process_are_taken_from_it()
    {
        Hello();
        nint other = Native.User32.GetShellWindow(); // Explorer's.
        _client!.Send(new SettingsMessage(SettingsKind.Windows, Windows: [other, 0x7FFF_FFF0]));
        _client.Send(new SettingsMessage(SettingsKind.Page, Number: 2)); // After it, to know it was handled.
        Pump(() => _host.Page == 2);
        Assert.Empty(_host.Windows);
    }

    [Fact]
    public void Placement_buttons_and_answers_come_back_to_WinScreen()
    {
        Hello();
        var placement = new SettingsPlacement(10, 20, 900, 700, false);
        _client!.Send(new SettingsMessage(SettingsKind.Placement, Json: JsonSerializer.Serialize(placement)));
        _client.Send(new SettingsMessage(SettingsKind.Run, Text: SettingsAction.SaveDiagnostics));
        bool? answer = null;
        Assert.True(_host.Ask("Restart now?", yes => answer = yes));
        SettingsMessage ask = Next(SettingsKind.Ask);
        Assert.Equal("Restart now?", ask.Text);
        _client.Send(new SettingsMessage(SettingsKind.Answer, Id: ask.Id, Flag: true));
        Pump(() => answer is not null);
        Assert.True(answer);
        Assert.Equal(placement, Assert.Single(_placements));
        Assert.Equal(SettingsAction.SaveDiagnostics, Assert.Single(_runs).Action);
    }

    // The rule dialog asks on every key typed: each answer names the question it answers.
    [Fact]
    public void A_saved_setup_is_counted_against_the_open_windows_by_WinScreen()
    {
        Hello();
        _client!.Send(new SettingsMessage(SettingsKind.CountMatches, Json: JsonSerializer.Serialize(new ProgramSetup { Program = "notepad", TitleContains = "Notes" }), Id: 7));
        SettingsMessage answer = Next(SettingsKind.Matches);
        Assert.Equal((7, 2), (answer.Id, answer.Number));
        _client.Send(new SettingsMessage(SettingsKind.CountMatches, Json: JsonSerializer.Serialize(new ProgramSetup { Program = "notepad" }), Id: 8));
        answer = Next(SettingsKind.Matches);
        Assert.Equal((8, 0), (answer.Id, answer.Number));
    }

    [Fact]
    public void What_WinScreen_changed_itself_reaches_Settings_as_the_changed_parts_only()
    {
        Hello();
        _settings = _settings.Clone();
        _settings.HighlightPinned = !_settings.HighlightPinned;
        _host.SettingsChanged();
        SettingsMessage changed = Next(SettingsKind.Changed);
        var parts = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(changed.Json!)!;
        Assert.Equal([nameof(AppSettings.HighlightPinned)], parts.Keys);
        _host.SettingsChanged(); // Nothing new: nothing sent.
        _host.Theme(dark: true, highContrast: false);
        Assert.Equal("dark", Next(SettingsKind.Theme).Text);
    }

    [Fact]
    public void Closing_applies_the_change_Settings_still_had_and_ends_it()
    {
        Hello();
        Assert.True(OwnProcess.Is((uint)Environment.ProcessId));
        Assert.Equal((uint)Environment.ProcessId, SettingsHost.RunningProcess);
        var closing = new Thread(() =>
        {
            SpinWait.SpinUntil(() => _toSettings.Any(message => message.Kind == SettingsKind.Close), 5000);
            AppSettings last = _settings.Clone();
            last.DefaultOpacityPercent = 42;
            _client!.Send(new SettingsMessage(SettingsKind.Apply, Json: JsonSerializer.Serialize(last)));
            _client.Send(new SettingsMessage(SettingsKind.Closed));
        });
        closing.Start();
        bool ended = false;
        _host.Ended += () => ended = true;
        _host.Close(TimeSpan.FromSeconds(5)); // On the UI thread, which can't pump meanwhile.
        closing.Join();
        Assert.Equal(42, _settings.DefaultOpacityPercent);
        Assert.True(ended);
        Assert.False(_host.IsRunning);
        Assert.Equal(0u, SettingsHost.RunningProcess);
    }

    [Fact]
    public void A_dropped_link_leaves_nothing_behind()
    {
        Hello();
        IUpdateView update = _host.ShowUpdate()!;
        _client!.Send(new SettingsMessage(SettingsKind.CaptureBegin));
        Pump(() => _host.Capturing);
        bool ended = false;
        _host.Ended += () => ended = true;
        _client.Dispose();
        Pump(() => ended);
        Assert.False(_host.IsRunning);
        Assert.False(_host.Capturing);
        Assert.False(_host.IsShown);
        Assert.True(update.IsDisposed);
        Assert.Empty(_host.Windows);
        Assert.Equal(0u, SettingsHost.RunningProcess);
        Assert.False(_host.Ask("Restart now?", _ => { }));
    }

    // Ended before it ever said hello, and not closed by WinScreen: WinScreen says Settings couldn't open (there is no
    // other Settings to fall back on). Once it has answered, an end is not a failure to start.
    [Fact]
    public void A_program_that_ends_before_it_answers_could_not_open()
    {
        int failed = 0;
        _host.FailedToStart += () => failed++;
        Connect();
        bool ended = false;
        _host.Ended += () => ended = true;
        _client!.Dispose();
        Pump(() => ended);
        Assert.Equal(1, failed);

        ended = false;
        Hello();
        _client!.Dispose();
        Pump(() => ended);
        Assert.Equal(1, failed);
    }

    // Started for an info window, the program has no Settings window. What is sent before it says hello waits for it.
    // A button runs what WinScreen keeps for that window, and nothing once it closed.
    [Fact]
    public void An_info_window_starts_the_program_without_Settings_and_its_buttons_run_in_WinScreen()
    {
        int pressed = -1;
        Connect(() => _host.ShowInfo("Window information", "Title: Notes", [("Open file location", false), ("Copy", true)], index => pressed = index));
        Assert.Contains("--no-settings", _arguments);
        Assert.True(_host.IsRunning);
        Assert.False(_host.IsShown);
        _client!.Send(new SettingsMessage(SettingsKind.Hello));
        Next(SettingsKind.Settings);
        SettingsMessage info = Next(SettingsKind.ShowInfo);
        InfoContent content = JsonSerializer.Deserialize<InfoContent>(info.Json!)!;
        Assert.Equal(("Window information", "Title: Notes"), (content.Title, content.Text));
        Assert.Equal(["Open file location", "Copy"], content.Buttons);
        Assert.Equal([false, true], content.Enabled);
        _client.Send(new SettingsMessage(SettingsKind.InfoButton, Number: 1, Id: info.Id));
        Pump(() => pressed == 1);
        pressed = -1;
        _client.Send(new SettingsMessage(SettingsKind.InfoClosed, Id: info.Id));
        _client.Send(new SettingsMessage(SettingsKind.InfoButton, Number: 1, Id: info.Id));
        _client.Send(new SettingsMessage(SettingsKind.Page, Number: 7)); // After them, to know they were handled.
        Pump(() => _host.Page == 7);
        Assert.Equal(-1, pressed);
    }

    // Settings closed while an info or update window is open: the program stays, no box records any more, and Settings
    // opens again in it.
    [Fact]
    public void Settings_closed_with_another_window_open_leaves_the_program_running()
    {
        Hello();
        Assert.True(_host.IsShown);
        _client!.Send(new SettingsMessage(SettingsKind.CaptureBegin));
        Pump(() => _host.Capturing);
        _client.Send(new SettingsMessage(SettingsKind.SettingsClosed));
        Pump(() => !_host.IsShown);
        Assert.False(_host.Capturing);
        Assert.True(_host.IsRunning);
        Assert.True(_host.Open(page: 4));
        Assert.True(_host.IsShown);
        Assert.Equal(4, Next(SettingsKind.ShowPage).Number);
        Next(SettingsKind.Activate);
    }

    [Fact]
    public void A_second_open_brings_the_running_Settings_forward_on_the_page()
    {
        Hello();
        Assert.True(_host.Open(page: 5));
        Assert.Equal(5, Next(SettingsKind.ShowPage).Number);
        Next(SettingsKind.Activate);
    }

    // From a window's menu (Effects, then its background): Settings shows that app on the Effects page.
    [Fact]
    public void A_windows_background_is_shown_in_Settings()
    {
        Hello();
        _host.ShowBackgroundOf("Notes.exe");
        Assert.Equal("Notes.exe", Next(SettingsKind.ShowBackground).Text);
    }

    [Fact]
    public void Settings_that_could_not_start_leaves_nothing_behind()
    {
        var host = new SettingsHost(new SettingsHooks
        {
            Settings = () => new AppSettings(), Apply = _ => [], Registered = _ => false, StartsWithWindows = () => false,
            HotkeyFree = _ => true, Capabilities = () => new SettingsCapabilities(),
        }, @"C:\Data", _uiThread.Add, (_, _) => 0);
        Assert.False(host.Open());
        Assert.False(host.IsRunning);
        Assert.Equal(0u, SettingsHost.RunningProcess);
        host.Dispose();
    }

    // WinScreen's side of the picker, standing in for PipPickerOffer: each list has new row numbers.
    private sealed class FakePicker : IPickerOwner
    {
        internal readonly List<PickerChoice> Ran = [];
        internal readonly List<int> Removed = [];
        internal string? Refuse;
        internal int Lists;

        public PickerContent Sources()
        {
            Lists++;
            return new([new PickerRow(Lists * 10 + 1, "Notes", "notepad")], [new PickerRow(Lists * 10 + 2, "Display 1", "1920x1080", 1920, 1080)], []);
        }

        public Func<IReadOnlyList<PickerIcon>> Icons()
        {
            int row = Lists * 10 + 1;
            return () => [new PickerIcon(row, "iVBORw0KGgo=")];
        }

        public string? Check(PickerChoice choice) => Refuse;

        public void Run(PickerChoice choice) => Ran.Add(choice);

        public List<(int Row, bool Restore)> Previewed { get; } = [];
        public string? Preview(int row, bool restore)
        {
            Previewed.Add((row, restore));
            return row == 11 ? "Restore it first." : null;
        }
        public bool Minimized(int row) => row == 12;

        public void Remove(int row) => Removed.Add(row);
    }

    // Started for the picker, the program has no Settings window: the list goes once it says hello, the icons after it.
    // Asked again while it is open, it only comes forward.
    [Fact]
    public void The_picker_starts_the_program_and_gets_its_list_then_the_icons()
    {
        var picker = new FakePicker();
        int made = 0;
        Connect(() => _host.ShowPicker(() => { made++; return picker; }));
        Assert.Contains("--no-settings", _arguments);
        Assert.True(_host.PickerOpen);
        _client!.Send(new SettingsMessage(SettingsKind.Hello));
        Next(SettingsKind.Settings);
        PickerContent content = JsonSerializer.Deserialize<PickerContent>(Next(SettingsKind.PickerShow).Json!)!;
        Assert.Equal("Notes", content.Windows.Single().Name);
        Assert.Equal((1920, 1080), (content.Displays.Single().Width, content.Displays.Single().Height));
        Assert.Equal(content.Windows[0].Row, JsonSerializer.Deserialize<PickerIcon[]>(Next(SettingsKind.PickerIcons).Json!)!.Single().Row);
        Assert.True(_host.ShowPicker(() => { made++; return new FakePicker(); }));
        Assert.Null(Next(SettingsKind.PickerShow).Json);
        Assert.Equal(1, made);
    }

    // WinScreen checks a choice before anything opens: refused, the picker hears why with a fresh list and stays; allowed,
    // it is told to close and then WinScreen runs it. A preview that couldn't be shown and a forgotten saved source
    // come back as a fresh list too.
    [Fact]
    public void A_choice_is_checked_by_WinScreen_and_only_one_that_goes_ahead_closes_the_picker()
    {
        var picker = new FakePicker { Refuse = "That window is no longer available." };
        Connect(() => _host.ShowPicker(() => picker));
        _client!.Send(new SettingsMessage(SettingsKind.Hello));
        Next(SettingsKind.PickerShow);
        string Choice(int row, string how) => JsonSerializer.Serialize(new PickerChoice(row, how));
        _client.Send(new SettingsMessage(SettingsKind.PickerChoose, Json: Choice(11, PickerHow.Open)));
        SettingsMessage refused = Next(SettingsKind.PickerSources);
        Assert.Equal(picker.Refuse, refused.Text);
        Assert.Equal(21, JsonSerializer.Deserialize<PickerContent>(refused.Json!)!.Windows.Single().Row);
        Assert.Empty(picker.Ran);
        Assert.True(_host.PickerOpen);

        _client.Send(new SettingsMessage(SettingsKind.PickerPreview, Number: 11));
        Assert.Equal("Restore it first.", Next(SettingsKind.PickerSources).Text);
        // A minimized window: the picker is asked to offer Restore, and Restore previews it.
        _client.Send(new SettingsMessage(SettingsKind.PickerPreview, Number: 12));
        SettingsMessage minimized = Next(SettingsKind.PickerMinimized);
        Assert.Equal(12, minimized.Number);
        Assert.False(string.IsNullOrEmpty(minimized.Text));
        _client.Send(new SettingsMessage(SettingsKind.PickerPreview, Number: 12, Flag: true));
        _client.Send(new SettingsMessage(SettingsKind.PickerForget, Number: 22));
        Assert.Null(Next(SettingsKind.PickerSources).Text);
        Assert.Equal([(11, false), (12, true)], picker.Previewed);
        Assert.Equal([22], picker.Removed);
        _client.Send(new SettingsMessage(SettingsKind.PickerRefresh));
        Assert.Null(Next(SettingsKind.PickerSources).Text);

        picker.Refuse = null;
        _client.Send(new SettingsMessage(SettingsKind.PickerChoose, Json: JsonSerializer.Serialize(new PickerChoice(52, PickerHow.Area, [0, 0, 320, 240]))));
        Next(SettingsKind.PickerClose);
        Pump(() => picker.Ran.Count == 1);
        Assert.Equal([0, 0, 320, 240], picker.Ran[0].Area!);
        Assert.False(_host.PickerOpen);
        _client.Send(new SettingsMessage(SettingsKind.PickerChoose, Json: Choice(52, PickerHow.Open))); // Closed: nothing to answer it.
        _client.Send(new SettingsMessage(SettingsKind.Page, Number: 7));
        Pump(() => _host.Page == 7);
        Assert.Single(picker.Ran);
    }

    [Fact]
    public void A_picker_open_when_the_link_drops_leaves_nothing_behind()
    {
        Connect(() => _host.ShowPicker(() => new FakePicker()));
        _client!.Send(new SettingsMessage(SettingsKind.Hello));
        Next(SettingsKind.PickerShow);
        bool ended = false;
        _host.Ended += () => ended = true;
        _client.Dispose();
        Pump(() => ended);
        Assert.False(_host.PickerOpen);
        Assert.False(_host.IsRunning);
    }

    [Fact]
    public void A_message_survives_the_trip_and_nonsense_is_dropped()
    {
        var message = new SettingsMessage(SettingsKind.Windows, Text: "a \"b\"\nc", Windows: [1, 2], List: ["x"], Id: 3, Flag: true, Number: -1);
        SettingsMessage back = SettingsMessage.Decode(SettingsMessage.Encode(message))!;
        Assert.Equal(message.Text, back.Text);
        Assert.Equal(message.Windows, back.Windows);
        Assert.Equal((message.Id, message.Flag, message.Number), (back.Id, back.Flag, back.Number));
        Assert.Null(SettingsMessage.Decode(null));
        Assert.Null(SettingsMessage.Decode("not json"));
        Assert.Null(SettingsMessage.Decode("{\"Kind\":\"\"}"));
        Assert.Null(SettingsMessage.Decode("{\"Kind\":\"apply\",\"Json\":\"" + new string('x', 3 * 1024 * 1024) + "\"}"));
    }
}

/// <summary>
/// WinScreen's side of the Settings program's picker (P2-15 Stage 6): a choice names a row of the last list only, and
/// is checked as the old picker checked it. Displays are this machine's; no window is offered.
/// </summary>
public sealed class PipPickerOfferTests
{
    private readonly List<string> _done = [];

    private Pip.PipPickerOffer Offer(List<PipSourceBookmark> saved) => new(_ => false, _ => false, () => saved)
    {
        OpenWindow = _ => _done.Add("window"),
        OpenDisplay = _ => _done.Add("display"),
        SelectRegion = _ => _done.Add("region"),
        OpenRegion = (_, region) => _done.Add($"area {region.X},{region.Y} {region.Width}x{region.Height}"),
        OpenBookmark = (bookmark, preview) => _done.Add((preview ? "preview " : "saved ") + bookmark.Name),
        Forget = name => _done.Add("forget " + name),
    };

    [Fact]
    public void A_choice_names_a_row_of_the_last_list_and_is_checked_as_the_old_picker_did()
    {
        Pip.PipPickerOffer offer = Offer([new PipSourceBookmark { Name = "Reference", Device = @"\\.\DISPLAY1" }]);
        PickerContent first = offer.Sources();
        Assert.Empty(first.Windows);
        PickerContent now = offer.Sources();
        Assert.NotNull(offer.Check(new PickerChoice(first.Displays[0].Row, PickerHow.Open))); // From a list shown before.
        PickerRow display = now.Displays[0];
        Assert.True(display.Width > 0 && display.Height > 0);
        Assert.Null(offer.Check(new PickerChoice(display.Row, PickerHow.Open)));
        Assert.Null(offer.Check(new PickerChoice(display.Row, PickerHow.Region)));
        Assert.Null(offer.Check(new PickerChoice(display.Row, PickerHow.Area, [0, 0, 320, 240])));
        Assert.NotNull(offer.Check(new PickerChoice(display.Row, PickerHow.Area, [0, 0, 0, 240])));
        Assert.NotNull(offer.Check(new PickerChoice(display.Row, PickerHow.Area)));
        PickerRow saved = now.Saved.Single();
        Assert.Equal("Reference", saved.Name);
        Assert.Null(offer.Check(new PickerChoice(saved.Row, PickerHow.Open)));
        Assert.NotNull(offer.Check(new PickerChoice(saved.Row, PickerHow.Region)));

        offer.Run(new PickerChoice(display.Row, PickerHow.Area, [-10, 0, 320, 240])); // Kept on the display.
        offer.Run(new PickerChoice(display.Row, PickerHow.Region));
        offer.Run(new PickerChoice(display.Row, PickerHow.Open));
        offer.Run(new PickerChoice(saved.Row, PickerHow.Open));
        Assert.Null(offer.Preview(saved.Row));
        Assert.NotNull(offer.Preview(9999));
        offer.Remove(saved.Row);
        offer.Remove(display.Row); // Not a saved source: nothing.
        Assert.Equal(["area 0,0 310x240", "region", "display", "saved Reference", "preview Reference", "forget Reference"], _done);
        Assert.Empty(offer.Icons()());
    }
}

/// <summary>
/// A window from the picker's list opens (1.7.0-beta.2 said every window was unavailable: listed windows were only
/// observed, and the check wanted them marked), and once closed it is unavailable.
/// </summary>
[Trait("Category", "RealWindows")]
public sealed class PipPickerWindowTests
{
    [Fact]
    public void A_listed_window_opens_and_a_closed_one_is_unavailable()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var window = new Form { Text = "Picker window " + Guid.NewGuid().ToString("N"), StartPosition = FormStartPosition.Manual,
                Location = new Point(120, 120), Size = new Size(320, 240) };
            window.Show();
            Application.DoEvents();
            var opened = new List<nint>();
            var offer = new Pip.PipPickerOffer(candidate => candidate == window.Handle, _ => false, () => [])
            {
                OpenWindow = opened.Add, OpenDisplay = _ => { }, SelectRegion = _ => { }, OpenRegion = (_, _) => { },
                OpenBookmark = (_, _) => { }, Forget = _ => { },
            };
            PickerRow row = Assert.Single(offer.Sources().Windows);
            Assert.Equal(window.Text, row.Name);
            Assert.Null(offer.Check(new PickerChoice(row.Row, PickerHow.Open)));
            Assert.NotNull(offer.Check(new PickerChoice(row.Row, PickerHow.Region))); // Not a display.
            offer.Run(new PickerChoice(row.Row, PickerHow.Open));
            Assert.Equal([window.Handle], opened);

            PickerRow again = Assert.Single(offer.Sources().Windows);
            window.Close();
            Application.DoEvents();
            Assert.NotNull(offer.Check(new PickerChoice(again.Row, PickerHow.Open)));
            Assert.NotNull(offer.Preview(again.Row));
        });
    }
}

/// <summary>
/// What the Settings program asks icons for is only names: one too long for a registry key, or with a path in it, gets
/// nothing (a 260-character app name ended WinScreen before), and a command gets its menu icon.
/// </summary>
public sealed class SettingsIconsTests
{
    [Fact]
    public void A_name_no_app_can_have_gets_nothing_and_a_command_gets_its_icon()
    {
        Assert.Null(Tray.SettingsIcons.Make(new string('a', 300), 20));
        Assert.Null(Tray.SettingsIcons.Make(@"..\..\Windows\notepad", 20));
        Assert.Null(Tray.SettingsIcons.Make("", 20));
        AppIcon? pin = Tray.SettingsIcons.Make(AppIcon.Command(AppCommand.TogglePin), 20);
        Assert.NotNull(pin);
        Assert.True(Convert.FromBase64String(pin!.Png).Length > 0);
        Assert.Equal(AppCommand.TogglePin, AppIcon.CommandOf(pin.Name));
        Assert.Null(AppIcon.CommandOf("command:NoSuchCommand"));
    }

    // General's Help opens the guide in WinScreen's language; a language without one of its own gets the English one.
    [Theory]
    [InlineData("en", "docs/USER_GUIDE.md")]
    [InlineData("zh-Hans", "docs/translations/USER_GUIDE.zh-CN.md")]
    [InlineData("zh-Hant", "docs/translations/USER_GUIDE.zh-TW.md")]
    [InlineData("fr", "docs/USER_GUIDE.md")]
    public void Help_is_the_guide_in_the_language_shown(string language, string guide) =>
        Assert.Equal("https://github.com/DarkLian/WinScreen/blob/main/" + guide, Updates.ProjectPages.UserGuide(language).AbsoluteUri);

    // The side list's pages show their glyphs in colour; Window menu has the toolbar's picture, not none; an app that
    // can't be found shows a stand-in, marked so Settings asks for its own picture again later.
    [Fact]
    public void A_page_glyph_and_the_window_menu_get_pictures_and_an_unknown_app_a_stand_in()
    {
        AppIcon? home = Tray.SettingsIcons.Make(AppIcon.Glyph(MenuParts.Home), 16);
        Assert.NotNull(home);
        Assert.False(home!.StandIn);
        Assert.Equal(MenuParts.Home, AppIcon.GlyphOf(home.Name));
        // As Windows Settings' own: the drawing reaches the edges of the size asked for.
        using (var stream = new MemoryStream(Convert.FromBase64String(Tray.SettingsIcons.Make(AppIcon.Glyph(MenuParts.Apps), 20)!.Png)))
        using (var apps = new Bitmap(stream))
            Assert.True(apps.Size == new Size(20, 20) && apps.GetPixel(1, 5).A > 200 && apps.GetPixel(18, 14).A > 200, "The icon leaves room around itself.");
        Assert.Null(AppIcon.GlyphOf("glyph:XYZW"));
        Assert.Null(AppIcon.GlyphOf("glyph:E80F0"));

        AppIcon? menu = Tray.SettingsIcons.Make(AppIcon.Command(AppCommand.ShowWindowMenu), 20);
        Assert.NotNull(menu);
        Assert.False(menu!.StandIn);

        AppIcon? unknown = Tray.SettingsIcons.Make("NoAppIsCalledThis" + Guid.NewGuid().ToString("N"), 20);
        Assert.NotNull(unknown);
        Assert.True(unknown!.StandIn);
        Assert.True(Convert.FromBase64String(unknown.Png).Length > 0);
    }

    // Each button on Settings' Toolbar page shows a picture with something drawn in it.
    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(30)]
    public void Every_toolbar_button_gets_a_picture_with_something_in_it(int pixels)
    {
        foreach (AppCommand command in CommandCatalog.ToolbarButtons)
        {
            AppIcon? icon = Tray.SettingsIcons.Make(AppIcon.Command(command), pixels);
            Assert.True(icon is not null, command.ToString());
            using var stream = new MemoryStream(Convert.FromBase64String(icon!.Png));
            using var picture = new Bitmap(stream);
            int drawn = 0;
            for (int x = 0; x < picture.Width; x++)
                for (int y = 0; y < picture.Height; y++)
                    if (picture.GetPixel(x, y).A > 40) drawn++;
            Assert.True(drawn > pixels, $"{command} at {pixels}: {drawn} pixels drawn");
        }
    }
}
