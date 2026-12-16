using static WinScreen.Localization.UiText;
using WinScreen.Settings;

namespace WinScreen.Pip;

// A name for something of the view's (a preset, a saved source), asked on the view's own display.
internal sealed class ViewNameDialog : ThemedDialog
{
    private readonly TextBox _name = new() { Width = 320, MaxLength = PipPreset.NameLimit };
    private readonly CheckBox? _option;
    private readonly Rectangle _area;

    private ViewNameDialog(string title, string? option, Rectangle area) : base(title)
    {
        _area = area;
        StartPosition = FormStartPosition.Manual;
        _name.AccessibleName = T("pip.bookmarks.name");
        Row(T("pip.bookmarks.name"), _name);
        if (option is not null)
        {
            _option = new CheckBox { Text = option, AutoSize = true, Checked = true };
            Whole(_option);
        }
        Buttons(T("common.save"), T("common.cancel"));
        ActiveControl = _name;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ThemedDialog.CenterIn(this, _area);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
    }

    // The name and the option, or null when nothing was saved.
    internal static (string Name, bool Option)? Ask(Control view, string title, string? option = null)
    {
        using var dialog = new ViewNameDialog(title, option, Screen.FromControl(view).WorkingArea);
        if (dialog.ShowDialog() != DialogResult.OK || dialog._name.Text.Trim().Length == 0) return null;
        return (dialog._name.Text.Trim(), dialog._option?.Checked ?? false);
    }

    internal static ViewNameDialog ForTest(Control view, string title, string? option = null) =>
        new(title, option, Screen.FromControl(view).WorkingArea);
}
