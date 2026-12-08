using static WinScreen.Localization.UiText;
using WinScreen.Tray;

namespace WinScreen.Pip;

// Tell me when it changes: the view watches its own picture (capture only) and says so once, on the view and as a
// notification, then stops watching. A minimized view has no capture, so it watches again once it is back.
public sealed partial class PipWindow
{
    private ChangeAlert? _changeAlert;
    private ToolStripMenuItem _alertItem = null!;

    internal ChangeAlert? ChangeAlert => _changeAlert;

    // Said as a notification even with notifications off: the person asked for it.
    internal event Action<string>? ChangeSeen;

    internal void WatchForChange(ChangeAlert? alert)
    {
        if (_changeAlert is { } old) old.Fired -= AlertFired;
        _changeAlert = alert;
        if (alert is not null) alert.Fired += AlertFired;
        _thumbnail?.Configure(BackendPreferences());
        _thumbnail?.Watch(alert);
        Diagnostics.Log.Event("view.alert", ("on", alert is not null), ("stops", alert?.What == Pip.ChangeAlert.Kind.StopsChanging),
            ("seconds", alert?.QuietSeconds ?? 0));
    }

    // On the capture's worker.
    private void AlertFired(ChangeAlert alert)
    {
        try { BeginInvoke(() => Alerted(alert)); }
        catch (Exception gone) when (gone is InvalidOperationException or ObjectDisposedException) { Diagnostics.Log.Swallowed(gone); }
    }

    private void Alerted(ChangeAlert alert)
    {
        if (_cleaned || IsDisposed || _changeAlert != alert) return;
        WatchForChange(null);
        bool stopped = alert.What == Pip.ChangeAlert.Kind.StopsChanging;
        Say(stopped ? T("pip.alert.saidStopped") : T("pip.alert.saidChanged"));
        ChangeSeen?.Invoke(string.Format(stopped ? T("pip.alert.stopped") : T("pip.alert.changed"), _origin.Title));
        Diagnostics.Log.Event("view.alerted", ("stops", stopped));
    }

    private ToolStripMenuItem BuildAlertItem()
    {
        _alertItem = new ToolStripMenuItem(T("pip.alert")).WithIcon(MenuParts.Bell);
        _alertItem.DropDownItems.Add(new ToolStripSeparator()); // Windows only draws the arrow with something inside.
        _alertItem.DropDownOpening += (_, _) => FillAlert();
        return _alertItem;
    }

    private static readonly int[] QuietChoices = [5, 15, 60];

    private void FillAlert()
    {
        foreach (ToolStripItem old in _alertItem.DropDownItems.Cast<ToolStripItem>().ToArray()) old.Dispose();
        _alertItem.DropDownItems.Clear();
        bool can = CanWatch;
        ToolStripMenuItem Choice(string text, ChangeAlert.Kind kind, int seconds)
        {
            bool on = _changeAlert is { } now && now.What == kind && now.QuietSeconds == seconds;
            return new ToolStripMenuItem(text, null, (_, _) => WatchForChange(on ? null : new ChangeAlert(kind, seconds)))
                { Checked = on, Enabled = can || on }.OneOf();
        }
        _alertItem.DropDownItems.Add(Choice(T("pip.alert.changes"), Pip.ChangeAlert.Kind.Changes, 0));
        foreach (int seconds in QuietChoices)
            _alertItem.DropDownItems.Add(Choice(string.Format(T("pip.alert.stops"), seconds), Pip.ChangeAlert.Kind.StopsChanging, seconds));
        if (_changeAlert is not null)
        {
            _alertItem.DropDownItems.Add(new ToolStripSeparator());
            _alertItem.DropDownItems.Add(T("pip.alert.off"), null, (_, _) => WatchForChange(null));
        }
        string note = !can && _changeAlert is null ? T("pip.alert.cant") : Frozen && _changeAlert is not null ? T("pip.alert.frozen") : T("pip.alert.once");
        _alertItem.DropDownItems.Add(new NoteRow(note));
    }

    // Capture draws the samples, as it does a recording.
    private bool CanWatch => _thumbnail is not null && CaptureRefusedBecause() is null;
}
