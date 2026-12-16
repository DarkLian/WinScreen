using static WinScreen.Localization.UiText;
using WinScreen.Tray;

namespace WinScreen.Pip;

// Brightness, contrast and Dark for the picture: drawn by capture, so the compositor's thumbnail shows the window's own
// colours meanwhile. Copies and recordings have them too.
public sealed partial class PipWindow
{
    private ViewLook _look;
    private ToolStripMenuItem _lookItem = null!;

    internal ViewLook Look => _look;

    private Func<string, (float Page, float Text, float Colors)> _darkLevelsOf = _ => (ViewLook.PageLevel, 1, 0);

    // Dark mode's page, text and keep-colours levels for an app (by name without ".exe"), so a view's Dark matches the
    // window's.
    internal void UseDarkLevels(Func<string, (float Page, float Text, float Colors)> levelsOf)
    {
        _darkLevelsOf = levelsOf;
        SetLook(_look);
    }

    internal void SetLook(ViewLook look)
    {
        (float page, float text, float colors) = _darkLevelsOf(_program);
        look = (look with { DarkPage = page, DarkText = text, DarkColors = colors }).Validated();
        if (look == _look) return;
        _look = look;
        _thumbnail?.SetLook(look);
        Diagnostics.Log.Event("view.look", ("brightness", look.Brightness), ("contrast", look.Contrast), ("dark", look.Dark));
    }

    // Dark mode's levels changed in Settings.
    internal void FollowDarkLevels() => SetLook(_look);

    private ToolStripMenuItem BuildLookItem()
    {
        _lookItem = new ToolStripMenuItem(T("pip.look")).WithIcon(MenuParts.Palette);
        _lookItem.DropDownItems.Add(new ToolStripSeparator()); // Windows only draws the arrow with something inside.
        _lookItem.DropDownOpening += (_, _) => FillLook();
        return _lookItem;
    }

    private void FillLook()
    {
        // Clear doesn't dispose; the rows are made again each time, so the old ones go.
        foreach (ToolStripItem old in _lookItem.DropDownItems.Cast<ToolStripItem>().ToArray()) old.Dispose();
        _lookItem.DropDownItems.Clear();
        var plain = StayingOpen.Keep(new ToolStripMenuItem(T("pip.look.reset")) { Enabled = !_look.IsPlain });
        void Change(ViewLook look)
        {
            SetLook(look);
            plain.Enabled = !_look.IsPlain;
        }
        var brightness = new OpacityRow(T("pip.look.brightness"), value => Change(_look with { Brightness = value }),
            -ViewLook.Most, ViewLook.Most) { Value = _look.Brightness };
        var contrast = new OpacityRow(T("pip.look.contrast"), value => Change(_look with { Contrast = value }),
            -ViewLook.Most, ViewLook.Most) { Value = _look.Contrast };
        var dark = StayingOpen.Keep(new ToolStripMenuItem(T("pip.look.dark"), MenuParts.Icon(ColorIcons.DarkMode), (sender, _) =>
        {
            Change(_look with { Dark = !_look.Dark });
            ((ToolStripMenuItem)sender!).Checked = _look.Dark;
        }) { Checked = _look.Dark });
        var glass = new ToolStripMenuItem(T("pip.look.glass"), MenuParts.Icon(ColorIcons.Glass), (_, _) => GlassAsked?.Invoke(this))
        {
            Checked = _underGlass, Enabled = _underGlass || CanHaveGlass,
        };
        plain.Click += (_, _) =>
        {
            Change(default);
            brightness.Value = contrast.Value = 0;
            dark.Checked = false;
        };
        // Only a captured picture can be drawn in other colors; one already changed can still go back.
        brightness.Enabled = contrast.Enabled = dark.Enabled = CanTurn;
        _lookItem.DropDownItems.AddRange([dark, glass, brightness, contrast, new ToolStripSeparator(), plain]);
    }
}
