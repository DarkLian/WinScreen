using System.Text.Json;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using WinScreen.Link;

namespace WinScreen.SettingsApp;

// The program's windows: Settings, info windows, the update window and the picker. It runs while one of them is open: Settings
// closed with another still open is only hidden (its pages hold handlers on the session), and shown again as it was.
// WinScreen is told which are shown, Settings aside, for its top layer.
internal sealed class ProgramWindows
{
    private readonly SettingsSession _session;
    private readonly List<InfoWindow> _infos = [];
    private readonly DispatcherQueueTimer _report;
    private long[] _reported = [];
    private bool _ending, _ended;

    internal SettingsWindow? Settings { get; private set; }

    internal UpdateWindow? Update { get; private set; }

    internal PickerWindow? Picker { get; private set; }

    internal ProgramWindows(SettingsSession session, DispatcherQueue ui)
    {
        _session = session;
        session.Received += Received;
        AppIcons.Start(session, ui);
        _report = ui.CreateTimer();
        _report.Interval = TimeSpan.FromMilliseconds(250);
        _report.Tick += (_, _) => ReportWindows();
        _report.Start();
        // Started for a window that never came: nothing would end it but WinScreen.
        DispatcherQueueTimer nothing = ui.CreateTimer();
        nothing.Interval = TimeSpan.FromSeconds(10);
        nothing.IsRepeating = false;
        nothing.Tick += (_, _) => { if (Settings is null && !OthersOpen) End(); };
        nothing.Start();
    }

    private bool OthersOpen => Update is not null || Picker is not null || _infos.Count > 0;

    internal void OpenSettings(int page, bool quiet)
    {
        if (Settings is { } open)
        {
            open.ShowAgain(page);
            return;
        }
        var settings = new SettingsWindow(_session, page, quiet) { Hides = () => OthersOpen };
        Settings = settings;
        settings.Closed += (_, _) =>
        {
            if (Settings == settings) Settings = null;
            Gone();
        };
        settings.Show();
        ReportWindows();
    }

    internal void LookChanged()
    {
        Settings?.LookChanged();
        Update?.Window.LookChanged();
        Picker?.Window.LookChanged();
        foreach (InfoWindow info in _infos) info.Window.LookChanged();
    }

    private void Received(SettingsMessage message)
    {
        switch (message.Kind)
        {
            case SettingsKind.ShowPage:
                OpenSettings(message.Number, quiet: false);
                break;
            case SettingsKind.Activate:
                Settings?.BringForward();
                break;
            case SettingsKind.Ask when message.Text is { } question:
                _ = Ask(message.Id, question);
                break;
            case SettingsKind.ShowInfo when Read<InfoContent>(message.Json) is { } content:
                var info = new InfoWindow(_session, message.Id, content);
                _infos.Add(info);
                info.Window.Closed += (_, _) =>
                {
                    _infos.Remove(info);
                    Gone();
                };
                info.Window.BringForward();
                ReportWindows();
                break;
            case SettingsKind.UpdateShow:
                if (Update is null)
                {
                    var update = new UpdateWindow(_session);
                    Update = update;
                    update.Window.Closed += (_, _) =>
                    {
                        if (Update == update) Update = null;
                        Gone();
                    };
                }
                Update.Window.BringForward();
                ReportWindows();
                break;
            case SettingsKind.UpdateSay when message.Text is { } text:
                Update?.Say(text, message.Flag ? message.Number : null);
                break;
            case SettingsKind.UpdateOffer when message.Text is { } text && message.List is [var action, ..]:
                Update?.Offer(text, action);
                break;
            case SettingsKind.PickerShow:
                if (Picker is null && Read<PickerContent>(message.Json) is { } offered)
                {
                    var picker = new PickerWindow(_session, offered);
                    Picker = picker;
                    picker.Window.Closed += (_, _) =>
                    {
                        if (Picker == picker) Picker = null;
                        Gone();
                    };
                    ReportWindows();
                }
                Picker?.BringForward();
                break;
            case SettingsKind.PickerSources when Read<PickerContent>(message.Json) is { } sources:
                Picker?.Sources(sources, message.Text);
                break;
            case SettingsKind.PickerMinimized when message.Text is { } said:
                Picker?.Minimized(message.Number, said);
                break;
            case SettingsKind.PickerIcons when Read<PickerIcon[]>(message.Json) is { } icons:
                Picker?.Icons(icons);
                break;
            case SettingsKind.PickerClose:
                Picker?.Window.Close();
                break;
            case SettingsKind.Icons when Read<AppIcon[]>(message.Json) is { } icons:
                AppIcons.Took(icons, message.Id, message.Flag);
                break;
            case SettingsKind.Close:
                CloseAll();
                break;
        }
    }

    // Over the update window (Restart now asks first when views are open), else Settings when it is shown, else the newest
    // info window. With none, the answer is no. Asked because views are open, so Settings goes over them meanwhile.
    private async Task Ask(int id, string question)
    {
        SettingsWindow? settings = Update is null && Settings is { IsShown: true } shown ? shown : null;
        SmallWindow? small = settings is null ? Update?.Window ?? _infos.LastOrDefault()?.Window : null;
        FrameworkElement? over = settings?.Over ?? small?.Over;
        settings?.BringForward();
        bool onTop = settings is not null && NativeMethods.PutOnTop(settings.Handle);
        Action putBack = small?.MakeRoom(560, 360) ?? (() => { });
        bool yes;
        try { yes = over is not null && await Dialogs.Ask(over, "WinScreen", question); }
        finally
        {
            putBack();
            if (onTop) NativeMethods.TakeOffTop(settings!.Handle);
        }
        if (yes) NativeMethods.AllowSetForegroundWindow(App.Options.Parent); // A yes can restart WinScreen.
        _session.Send(new SettingsMessage(SettingsKind.Answer, Id: id, Flag: yes));
    }

    // A window closed: with no other open, a hidden Settings goes too and the program ends.
    private void Gone()
    {
        if (_ending) return;
        ReportWindows();
        if (OthersOpen || Settings is { IsShown: true }) return;
        _ending = true;
        Settings?.Close();
        End();
    }

    // WinScreen is ending, restarting or updating: Settings applies a change still settling, then every window goes.
    private void CloseAll()
    {
        _ending = true;
        Settings?.Close();
        Update?.Window.Close();
        Picker?.Window.Close();
        foreach (InfoWindow info in _infos.ToArray()) info.Window.Close();
        End();
    }

    private void End()
    {
        if (_ended) return;
        _ended = true;
        _ending = true;
        _report.Stop();
        _session.Finish();
        Application.Current.Exit();
    }

    // Settings is an ordinary window (UI_ELEMENTS "What stays above what"), and so is what it owns, such as a file picker.
    private void ReportWindows()
    {
        nint below = Settings?.Handle ?? 0;
        long[] now = [.. NativeMethods.OwnWindowsLowestFirst().Where(window => below == 0 || NativeMethods.RootOwner((nint)window) != below)];
        if (now.SequenceEqual(_reported)) return;
        _reported = now;
        _session.Send(new SettingsMessage(SettingsKind.Windows, Windows: now));
    }

    private static T? Read<T>(string? json) where T : class
    {
        if (json is null) return null;
        try { return JsonSerializer.Deserialize<T>(json); }
        catch (JsonException) { return null; }
    }
}
