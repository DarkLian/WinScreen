using static WinScreen.Localization.UiText;
using WinScreen.Settings;
using WinScreen.Tray;

namespace WinScreen.Pip;

// Brightness, contrast and Dark for the picture: drawn by capture, so the compositor's thumbnail shows the window's own
// colours meanwhile. Copies and recordings have them too. A window view's Dark and Glass are its window's: the menu asks
// for them on the window (SourceCommand), and WinScreen keeps the two the same (TrayApplication.ViewLooks).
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

    internal void SetDark(bool on) => SetLook(_look with { Dark = on });

    // The original is about to go out of sight, and has just come back: a window hidden this way can't have a look of
    // its own (both mark it by its alpha), so the view holds it meanwhile.
    internal event Action<PipWindow>? OriginalHiding;

    internal event Action<PipWindow>? OriginalShown;

    // Its Dark and Glass are the window's.
    internal bool SharesWindowLook => _origin.IsWindow && SourceCommand is not null;

    // A preset's Dark belongs to the window it was saved with, not to the window this view shows.
    private ViewLook LookFrom(ViewLook preset) => SharesWindowLook ? preset with { Dark = _look.Dark } : preset;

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
        bool shared = SharesWindowLook;
        // Dark is the window's: Original colors only takes brightness and contrast back.
        bool Plain() => shared ? _look.Brightness == 0 && _look.Contrast == 0 : _look.IsPlain;
        var plain = StayingOpen.Keep(new ToolStripMenuItem(T("pip.look.reset")) { Enabled = !Plain() });
        void Change(ViewLook look)
        {
            SetLook(look);
            plain.Enabled = !Plain();
        }
        var brightness = new OpacityRow(T("pip.look.brightness"), value => Change(_look with { Brightness = value }),
            -ViewLook.Most, ViewLook.Most) { Value = _look.Brightness };
        var contrast = new OpacityRow(T("pip.look.contrast"), value => Change(_look with { Contrast = value }),
            -ViewLook.Most, ViewLook.Most) { Value = _look.Contrast };
        var dark = StayingOpen.Keep(new ToolStripMenuItem(T("pip.look.dark"), MenuParts.Icon(ColorIcons.DarkMode), (sender, _) =>
        {
            if (shared) SourceCommand!(AppCommand.ToggleDark);
            else Change(_look with { Dark = !_look.Dark });
            ((ToolStripMenuItem)sender!).Checked = _look.Dark;
            plain.Enabled = !Plain();
        }) { Checked = _look.Dark });
        var glass = new ToolStripMenuItem(T("pip.look.glass"), MenuParts.Icon(ColorIcons.Glass), (_, _) =>
        {
            if (shared) SourceCommand!(AppCommand.ToggleGlass);
            else GlassAsked?.Invoke(this);
        })
        {
            Checked = _underGlass, Enabled = _underGlass || CanHaveGlass,
        };
        // The window's levels, or the view's while it holds the window's look.
        var levels = new ToolStripMenuItem(CommandCatalog.Name(AppCommand.GlassLevels),
            MenuParts.IconOf(AppCommand.GlassLevels) is { } glyph ? MenuParts.Icon(glyph) : null, (_, _) => SourceCommand!(AppCommand.GlassLevels))
        {
            Available = shared, Enabled = shared && SourceCommandCanRun?.Invoke(AppCommand.GlassLevels) != false,
        };
        plain.Click += (_, _) =>
        {
            Change(shared ? _look with { Brightness = 0, Contrast = 0 } : default);
            brightness.Value = contrast.Value = 0;
            dark.Checked = _look.Dark;
        };
        // Only a captured picture can be drawn in other colors; one already changed can still go back.
        brightness.Enabled = contrast.Enabled = dark.Enabled = CanTurn;
        _lookItem.DropDownItems.AddRange([dark, glass, levels, brightness, contrast, new ToolStripSeparator(), plain]);
    }
}
