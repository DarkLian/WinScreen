using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using WinScreen.Link;
using WinScreen.Settings;

namespace WinScreen.SettingsApp;

// This program's side of the link: the settings as WinScreen sent them, the person's changes applied once they settle
// (SettleMilliseconds, as the old Settings window), and what WinScreen says, handed to the UI thread.
internal sealed class SettingsSession : IDisposable
{
    internal const int SettleMilliseconds = 300;

    private readonly SettingsClient _client;
    private readonly ManualResetEventSlim _settingsArrived = new();
    private readonly ConcurrentQueue<SettingsMessage> _early = new();
    private DispatcherQueue? _ui;
    private DispatcherQueueTimer? _settle;
    private int _nextApply;
    private int _retry;
    private IReadOnlyList<HotkeyProblem> _refused = [];
    private bool _finished;

    private SettingsSession(SettingsClient client) => _client = client;

    internal SettingsDraft Draft { get; private set; } = null!;

    internal SettingsCapabilities Capabilities { get; private set; } = new();

    internal IReadOnlySet<string> Registered { get; private set; } = new HashSet<string>();

    // On the UI thread, once attached.
    internal event Action<SettingsMessage>? Received;

    // WinScreen's own changes were merged into the draft: what is shown must be read again.
    internal event Action? Merged;

    // The shortcuts WinScreen couldn't take, and why it couldn't save at all (null when it could).
    internal event Action<IReadOnlyList<HotkeyProblem>, string?>? Applied;

    // The person changed something on a page: other pages that show it read the settings again.
    internal event Action<object?>? ChangedHere;

    // Before the window exists, so its first frame already shows the settings.
    internal static SettingsSession? Connect(string pipe, uint parent)
    {
        var client = new SettingsClient(pipe, parent, NativeMethods.ServerOf);
        var session = new SettingsSession(client);
        client.Received += session.Arrived;
        client.ConnectionChanged += connected => { if (!connected && !session._finished) Environment.Exit(0); };
        if (!client.Connect(TimeSpan.FromSeconds(5)))
        {
            Diagnostics.Log.Event("settings.noLink");
            return null;
        }
        client.Send(new SettingsMessage(SettingsKind.Hello));
        if (session._settingsArrived.Wait(TimeSpan.FromSeconds(5))) return session;
        Diagnostics.Log.Event("settings.noSettings");
        client.Dispose();
        return null;
    }

    private void Arrived(SettingsMessage message)
    {
        if (message.Kind == SettingsKind.Settings && !_settingsArrived.IsSet && message.Json is { } json)
        {
            try
            {
                Draft = new SettingsDraft(json);
                Capabilities = Read<SettingsCapabilities>(message.Text) ?? new();
                Registered = new HashSet<string>(message.List ?? []);
            }
            catch (JsonException failure)
            {
                Diagnostics.Log.Error("settings.unreadable", failure);
                return;
            }
            _settingsArrived.Set();
            return;
        }
        if (_ui is { } ui) ui.TryEnqueue(() => Handle(message));
        else _early.Enqueue(message);
    }

    internal void Attach(DispatcherQueue ui)
    {
        _ui = ui;
        _settle = ui.CreateTimer();
        _settle.Interval = TimeSpan.FromMilliseconds(SettleMilliseconds);
        _settle.IsRepeating = false;
        _settle.Tick += (_, _) => Apply();
        while (_early.TryDequeue(out SettingsMessage? message)) Handle(message);
    }

    private void Handle(SettingsMessage message)
    {
        switch (message.Kind)
        {
            case SettingsKind.Changed when message.Json is { } changes:
                Draft.Merge(changes);
                if (message.List is { } registered) Registered = new HashSet<string>(registered);
                Merged?.Invoke();
                break;
            case SettingsKind.Applied:
                if (message.List is { } now) Registered = new HashSet<string>(now);
                IReadOnlyList<HotkeyProblem> problems = Read<HotkeyProblem[]>(message.Json) ?? [];
                if (message.Id == _retry && message.Id != 0)
                {
                    // The rest went again without the shortcuts: what was refused is still what to show.
                    problems = [.. _refused, .. problems];
                    _retry = 0;
                }
                else if (problems.Count > 0 && message.Id == _nextApply)
                {
                    Draft.ShortcutsRefused();
                    _refused = problems;
                    Merged?.Invoke();
                    bool again = Apply();
                    if (again) _retry = _nextApply;
                    Diagnostics.Log.Event("settings.refused", ("id", message.Id), ("problems", problems.Count), ("again", again));
                }
                Applied?.Invoke(problems, message.Text);
                break;
        }
        Received?.Invoke(message);
    }

    // The person changed something: it goes to WinScreen once nothing more changes for a moment.
    internal void Change(Action<AppSettings> change, object? from = null)
    {
        Draft.Change(change);
        _settle?.Stop();
        _settle?.Start();
        ChangedHere?.Invoke(from);
    }

    // imported: the settings came from a file (WinScreen keeps the old file aside first).
    internal bool Apply(bool imported = false)
    {
        _settle?.Stop();
        int parts = Draft.Touched.Count;
        if (Draft.Take() is not { } json) return false;
        // A new language or administrator restarts WinScreen, whose new Settings has to be able to come in front.
        NativeMethods.AllowSetForegroundWindow(App.Options.Parent);
        _client.Send(new SettingsMessage(SettingsKind.Apply, Json: json, Flag: imported, Id: ++_nextApply));
        Diagnostics.Log.Event("settings.apply", ("id", _nextApply), ("parts", parts));
        return true;
    }

    internal void Send(SettingsMessage message) => _client.Send(message);

    // The Settings window closed or was hidden: a change still settling goes first, then where the window was.
    internal void SettingsClosed(SettingsPlacement? placement)
    {
        if (_finished) return;
        Apply();
        if (placement is not null) _client.Send(new SettingsMessage(SettingsKind.Placement, Json: JsonSerializer.Serialize(placement)));
        _client.Send(new SettingsMessage(SettingsKind.SettingsClosed));
    }

    // The program's last window closed. Waits up to a second for what is still to go.
    internal void Finish()
    {
        if (_finished) return;
        Apply();
        _client.Send(new SettingsMessage(SettingsKind.Closed));
        _finished = true;
        _client.Dispose();
    }

    private static T? Read<T>(string? json) where T : class
    {
        if (json is null) return null;
        try { return JsonSerializer.Deserialize<T>(json); }
        catch (JsonException) { return null; }
    }

    public void Dispose() => _client.Dispose();
}
