using System.Diagnostics;
using static WinScreen.Localization.UiText;

namespace WinScreen.Settings;

// Only Delete deletes: Enter, Esc, closing it and running out of time all keep everything.
internal sealed class UninstallQuestion : ThemedDialog
{
    private readonly Stopwatch _shown = new();
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 200 };
    private readonly TimeSpan _time;
    private readonly PlainButton _keep;

    internal UninstallQuestion(TimeSpan time) : base("WinScreen")
    {
        _time = time;
        ShowInTaskbar = true; // Windows keeps it behind when the uninstaller isn't the program in front.
        Heading(T("uninstall.question"));
        Note(T("uninstall.help"));
        AddAction(T("uninstall.delete"), primary: false, () => DialogResult = DialogResult.Yes);
        _keep = Buttons(KeepText(time));
        _keep.AccessibleName = T("uninstall.keep"); // Not read out again each second.
        ActiveControl = _keep;
        _tick.Tick += (_, _) =>
        {
            if (_shown.Elapsed >= _time) DialogResult = DialogResult.Cancel;
            else _keep.Text = KeepText(_time - _shown.Elapsed);
        };
    }

    internal static bool Delete(TimeSpan time)
    {
        using var question = new UninstallQuestion(time);
        return question.ShowDialog() == DialogResult.Yes;
    }

    private static string KeepText(TimeSpan left) => $"{T("uninstall.keep")} ({Math.Ceiling(left.TotalSeconds):0})";

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _keep.MinimumSize = _keep.Size; // It stays as wide as its first, longest text.
        _shown.Start();
        _tick.Start();
        Activate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tick.Dispose();
        base.Dispose(disposing);
    }
}
