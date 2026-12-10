using System.Drawing.Drawing2D;
using WinScreen.Settings;
using WinScreen.Tray;
using WinScreen.Windows;

namespace WinScreen.Pip;

internal sealed class PipSourceRow(object source)
{
    internal object Source { get; set; } = source;

    internal string Name => Source switch
    {
        PipChoice choice => choice.Title,
        PipSourceBookmark bookmark => bookmark.Name,
        _ => "",
    };

    internal string Detail => Source switch
    {
        PipChoice { Device: null } window => window.Minimized ? window.Program + " " + Localization.UiText.T("pip.sources.minimized") : window.Program,
        PipChoice display => display.Program,
        PipSourceBookmark bookmark => bookmark.Device,
        _ => "",
    };

    public override string ToString() => Name + ", " + Detail;
}

// Not a list view: Windows paints a list view's chosen row itself, over an owner-drawn one, once the window is in front.
internal sealed class PipSourceRows : ThemedList
{
    private const int Tall = 58;
    private readonly Dictionary<(string Program, int Size), Image?> _programs = [];

    public PipSourceRows() => ItemHeight = Unit(Tall);

    private int Unit(int value) => SettingsStyle.Unit(this, value);

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        ItemHeight = Unit(Tall);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ItemHeight = Unit(Tall);
    }

    // The same room ListRows.Background leaves round a row.
    private Rectangle Inner(Rectangle bounds) =>
        new(bounds.Left + Unit(2), bounds.Top + Unit(1), bounds.Width - Unit(4), bounds.Height - Unit(2));

    private Rectangle Spot(Rectangle row)
    {
        int size = Unit(28);
        return new Rectangle(row.Right - Unit(10) - size, row.Top + (row.Height - size) / 2, size, size);
    }

    internal Rectangle RemoveSpot(int index) => Spot(Inner(GetItemRectangle(index)));

    protected override void DrawRow(Graphics g, Rectangle row, int index)
    {
        if (Items[index] is not PipSourceRow item) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        int left = row.Left + Unit(12), size = Unit(24);
        if (Picture(item.Source, size) is { } picture)
            g.DrawImage(picture, new Rectangle(left, row.Top + (row.Height - size) / 2, size, size));
        left += size + Unit(12);
        int right = row.Right - Unit(12);
        if (item.Source is PipSourceBookmark && (index == SelectedIndex || index == Hot))
        {
            Rectangle remove = Spot(row);
            if (MenuParts.Icon(MenuParts.Close, SettingsStyle.Secondary) is { } close)
                g.DrawImage(close, new Rectangle(remove.Left + (remove.Width - Unit(14)) / 2, remove.Top + (remove.Height - Unit(14)) / 2, Unit(14), Unit(14)));
            right = remove.Left - Unit(4);
        }
        int half = row.Top + row.Height / 2;
        const TextFormatFlags Line = TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        Native.DirectText.DrawText(g, item.Name, Font, new Rectangle(left, row.Top, right - left, half - row.Top + Unit(1)),
            Enabled ? SettingsStyle.Text : SettingsStyle.Disabled, Line | TextFormatFlags.Bottom);
        Native.DirectText.DrawText(g, item.Detail, SettingsStyle.CaptionFont, new Rectangle(left, half + Unit(2), right - left, row.Bottom - half - Unit(2)),
            Enabled ? SettingsStyle.Secondary : SettingsStyle.Disabled, Line | TextFormatFlags.Top);
        if (index == SelectedIndex && SettingsStyle.ShowsFocus(this)) SettingsStyle.FocusRing(g, row, Unit(4), this);
    }

    private Image? Picture(object source, int size) => source switch
    {
        PipSourceBookmark => ColorIcons.Of(MenuParts.Star, size),
        PipChoice { Device: not null } => ColorIcons.Of(MenuParts.Monitor, size),
        PipChoice window => Program(window, size) ?? ColorIcons.Of(MenuParts.Page, size),
        _ => null,
    };

    private Image? Program(PipChoice window, int size)
    {
        if (_programs.TryGetValue((window.Program, size), out Image? made)) return made;
        return _programs[(window.Program, size)] = ProgramIcon(window.Window, size);
    }

    internal static Image? ProgramIcon(nint window, int size)
    {
        Image? picture = null;
        try
        {
            string path = WindowInfo.ExecutablePath(window);
            if (path.Length > 0 && Icon.ExtractAssociatedIcon(path) is { } icon)
                using (icon)
                using (var sized = new Icon(icon, size, size))
                    picture = sized.ToBitmap();
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or
                                      System.Runtime.InteropServices.ExternalException or WindowOperationException)
        {
            Diagnostics.Log.Swallowed(e);
        }
        return picture;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (Image? picture in _programs.Values) picture?.Dispose();
            _programs.Clear();
        }
        base.Dispose(disposing);
    }
}
