using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using WinScreen.Native;

namespace WinScreen.Tray;

internal static class MenuStyle
{
    internal static bool Dark => Application.IsDarkModeEnabled;

    internal static bool HighContrast => _contrastHere || SystemInformation.HighContrast;

    [ThreadStatic] private static bool _contrastHere;

    // For tests: on this thread only, until disposed.
    internal static IDisposable AsIfHighContrast()
    {
        _contrastHere = true;
        return new Restore();
    }

    private sealed class Restore : IDisposable
    {
        public void Dispose() => _contrastHere = false;
    }

    internal static void UseTheme(string theme)
    {
#pragma warning disable WFO5001 // WinForms marks dark mode as experimental; anything it doesn't draw dark stays readable.
        Application.SetColorMode(theme switch
        {
            "light" => SystemColorMode.Classic,
            "dark" => SystemColorMode.Dark,
            _ => SystemColorMode.System,
        });
#pragma warning restore WFO5001
    }

    internal static readonly string Face =
        FontFamily.Families.Any(family => family.Name == "Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
    // Windows 11's face for text of 12 pixels and less, a little taller and wider than the one for body text.
    internal static readonly string SmallFace =
        FontFamily.Families.Any(family => family.Name == "Segoe UI Variable Small") ? "Segoe UI Variable Small" : Face;
    internal static readonly Font Font = new(Face, 9.75f);
    internal static readonly Font TitleFont = new(Face, 9.75f, FontStyle.Bold);
    internal static readonly Font MenuFont = new(Face, 10.5f);
    internal static readonly Font MenuHeaderFont = new(Face, 9f);
    private static readonly Dictionary<(Font, int), Font> Fitted = [];

    // WinScreen's text is drawn at the system's DPI, so on a display at another scale the font is made that much larger
    // or smaller.
    internal static Font ForDpi(Font font, int dpi)
    {
        if (dpi <= 0 || Math.Abs(dpi - Native.DirectText.TypeDpi) < 0.5f) return font;
        if (!Fitted.TryGetValue((font, dpi), out Font? fitted))
            Fitted[(font, dpi)] = fitted = new Font(font.FontFamily, font.SizeInPoints * dpi / Native.DirectText.TypeDpi, font.Style);
        return fitted;
    }
    internal static readonly Font MenuTitleFont = new(
        FontFamily.Families.FirstOrDefault(family => family.Name.StartsWith("Segoe UI Variable Text Semib", StringComparison.Ordinal))?.Name ?? "Segoe UI Semibold", 10.5f);
    internal static Color Back => HighContrast ? SystemColors.Menu : Dark ? Color.FromArgb(44, 44, 44) : Color.FromArgb(249, 249, 249);
    internal static Color Text => HighContrast ? SystemColors.MenuText : Dark ? Color.FromArgb(255, 255, 255) : Color.FromArgb(27, 27, 27);
    internal static Color Muted => HighContrast ? SystemColors.MenuText : Dark ? Color.FromArgb(160, 160, 160) : Color.FromArgb(110, 110, 110);
    internal static Color Disabled => HighContrast ? SystemColors.GrayText : Dark ? Color.FromArgb(120, 120, 120) : Color.FromArgb(160, 160, 160);
    internal static Color Hover => HighContrast ? SystemColors.Menu : Dark ? Color.FromArgb(61, 61, 61) : Color.FromArgb(234, 234, 234);

    internal static bool Translucent => !HighContrast && Native.Translucency.On;
    internal static Color Ground => Translucent ? Color.Transparent : Back;
    internal static Color HoverWash => !Translucent ? Hover : Dark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(20, 0, 0, 0);
    internal static Color Tint => Dark ? Color.FromArgb(0xD8, 40, 40, 40) : Color.FromArgb(0xE0, 245, 245, 245);
    internal static Color Line => HighContrast ? SystemColors.MenuText : Dark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(222, 222, 222);
    internal static Color Accent => HighContrast ? SystemColors.Highlight : Dark ? Color.FromArgb(96, 205, 255) : Color.FromArgb(0, 95, 184);
    internal static Color AccentBack => HighContrast ? SystemColors.Menu : Dark ? Color.FromArgb(40, 62, 76) : Color.FromArgb(221, 235, 247);
}

internal sealed class MenuRenderer : ToolStripProfessionalRenderer
{
    internal static readonly MenuRenderer Instance = new();
    private static readonly ConditionalWeakTable<ToolStripDropDown, object> Styled = [];
    internal const string TitleName = "inputStatus";
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2;

    private MenuRenderer() : base(new Colors()) => RoundedEdges = false;

    internal static void Apply(ToolStripDropDown menu)
    {
        if (Styled.TryGetValue(menu, out _)) return;
        Styled.Add(menu, menu);
        menu.Renderer = Instance;
        menu.BackColor = MenuStyle.Back;
        menu.Font = MenuStyle.MenuFont;
        menu.ForeColor = MenuStyle.Text;
        if (menu is ToolStripDropDownMenu withMargin) withMargin.ShowCheckMargin = false;
        menu.Opening += (_, _) => Prepare(menu);
        menu.Opened += (_, _) => Round(menu);
        SubmenuEdge.Watch(menu);
        Prepare(menu);
        menu.HandleCreated += (_, _) => { if (Blurred.TryGetValue(menu, out StrongBox<Color?>? applied)) applied.Value = null; };
    }

    internal static void Restyle(ToolStripDropDown menu)
    {
        if (Styled.TryGetValue(menu, out _)) Prepare(menu);
    }

    private static readonly ConditionalWeakTable<ToolStripDropDown, StrongBox<Point>> Corners = [];
    private static readonly ConditionalWeakTable<ToolStripDropDown, object> Settling = [];

    // Changed while open, it keeps its size and place until done, then takes the size it ends at: the open menu took
    // each width its title was tried at as it was shortened, and flickered.
    internal static void Settle(ToolStripDropDown menu, Action change)
    {
        if (!menu.IsHandleCreated || !menu.Visible || Settling.TryGetValue(menu, out _))
        {
            change();
            return;
        }
        Settling.Add(menu, true);
        try { change(); }
        finally
        {
            Settling.Remove(menu);
            if (!menu.IsDisposed) menu.PerformLayout();
        }
    }

    // Where the menu's bottom-right corner stays as it moves or takes a new size, or null to let it go. Above and to
    // the left of the point, turned at a display's edge as Windows Forms turns a tray menu.
    internal static void HoldCorner(ToolStripDropDown menu, Point? corner)
    {
        Corners.Remove(menu);
        if (corner is not { } at) return;
        Corners.Add(menu, new StrongBox<Point>(at));
        if (menu.IsHandleCreated) User32.SetWindowPos(menu.Handle, 0, 0, 0, 0, 0, 0x1 | 0x4 | 0x10); // NOSIZE, NOZORDER, NOACTIVATE
    }

    // Windows leaves a few pixels between a submenu and its menu, and where a menu lay under that gap the pointer
    // crossing it chose that menu's row, closing the submenus. Moved before it shows, so nothing jumps.
    private sealed class SubmenuEdge : NativeWindow
    {
        private const int WM_WINDOWPOSCHANGING = 0x0046, WM_DPICHANGED = 0x02E0;
        private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2;
        private readonly ToolStripDropDown _menu;

        private SubmenuEdge(ToolStripDropDown menu) => _menu = menu;

        internal static void Watch(ToolStripDropDown menu)
        {
            var edge = new SubmenuEdge(menu);
            // Made now: a menu made as it first opens is put in its place as it is made, before this could move it.
            edge.AssignHandle(menu.Handle);
            menu.HandleCreated += (_, _) => edge.AssignHandle(menu.Handle);
            menu.HandleDestroyed += (_, _) => edge.ReleaseHandle();
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct WindowPos
        {
            public nint Window, InsertAfter;
            public int X, Y, Width, Height;
            public uint Flags;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_WINDOWPOSCHANGING && m.LParam != 0 && Settling.TryGetValue(_menu, out _))
            {
                var position = System.Runtime.InteropServices.Marshal.PtrToStructure<WindowPos>(m.LParam);
                position.Flags |= SWP_NOSIZE | SWP_NOMOVE;
                System.Runtime.InteropServices.Marshal.StructureToPtr(position, m.LParam, false);
            }
            else if (m.Msg == WM_WINDOWPOSCHANGING && m.LParam != 0)
            {
                Hold(m.LParam);
                Meet(m.LParam);
            }
            base.WndProc(ref m);
            // On a display at another scale Windows Forms has just rescaled the fonts: set them for this display again.
            if (m.Msg == WM_DPICHANGED) Prepare(_menu);
        }

        private void Hold(nint place)
        {
            if (!Corners.TryGetValue(_menu, out StrongBox<Point>? corner) || !User32.GetWindowRect(_menu.Handle, out Rect now)) return;
            var position = System.Runtime.InteropServices.Marshal.PtrToStructure<WindowPos>(place);
            bool keepsSize = (position.Flags & SWP_NOSIZE) != 0;
            if (keepsSize && (position.Flags & SWP_NOMOVE) != 0) return;
            int width = keepsSize ? now.Right - now.Left : position.Width, height = keepsSize ? now.Bottom - now.Top : position.Height;
            Point at = corner.Value;
            Rectangle display = Screen.FromPoint(at).Bounds;
            position.X = at.X - width < display.Left ? at.X : at.X - width;
            position.Y = at.Y - height < display.Top ? at.Y : at.Y - height;
            position.Flags &= ~SWP_NOMOVE;
            System.Runtime.InteropServices.Marshal.StructureToPtr(position, place, false);
        }

        private void Meet(nint place)
        {
            if (_menu.OwnerItem?.Owner is not ToolStripDropDown { Visible: true, IsHandleCreated: true } parent) return;
            var position = System.Runtime.InteropServices.Marshal.PtrToStructure<WindowPos>(place);
            if ((position.Flags & SWP_NOMOVE) != 0 || position.Width <= 0) return;
            if (!User32.GetWindowRect(parent.Handle, out Rect from)) return;
            int most = MenuParts.Scale(8), x = position.X;
            if (x > from.Right && x - from.Right <= most) x = from.Right;
            else if (x + position.Width < from.Left && from.Left - (x + position.Width) <= most) x = from.Left - position.Width;
            if (x == position.X) return;
            position.X = x;
            System.Runtime.InteropServices.Marshal.StructureToPtr(position, place, false);
        }
    }

    // Measured at 100% from Windows 11's own menus. With icons: 14 px words, rows 31 px apart, icon 14 px and words 40
    // px in. Without icons or ticks: 13 px words, rows 28 px apart, words and headings 18 px in.
    private static void Prepare(ToolStripDropDown menu)
    {
        if (menu.BackColor != MenuStyle.Back) menu.BackColor = MenuStyle.Back;
        if (menu.ForeColor != MenuStyle.Text) menu.ForeColor = MenuStyle.Text;
        int gap = MenuParts.Scale(5), dpi = menu.DeviceDpi;
        bool icons = menu.Items.Cast<ToolStripItem>().Any(item => item.Image is not null ||
            item is ToolStripMenuItem { Checked: true } or ToolStripMenuItem { CheckOnClick: true });
        if (menu is ToolStripDropDownMenu withMargin && withMargin.ShowImageMargin != icons) withMargin.ShowImageMargin = icons;
        int inset = MenuParts.Scale(icons ? 8 : 13);
        // Beside icons the words are a size up, as in File Explorer's menu; a list of words alone is set a little
        // smaller.
        // At the size of the display the menu is on: Windows Forms rescales a menu's font when it moves to a display
        // at another scale, which a font in points doesn't need (it came out at 7 pt at 100% beside a 150% display).
        Font font = MenuStyle.ForDpi(icons ? MenuStyle.MenuFont : MenuStyle.Font, dpi);
        if (menu.Font != font) menu.Font = font;
        foreach (ToolStripItem item in menu.Items)
        {
            // A title is measured in the font it is drawn in, or a long one runs off the menu's edge.
            Font title = MenuStyle.ForDpi(MenuStyle.MenuTitleFont, dpi), header = MenuStyle.ForDpi(MenuStyle.MenuHeaderFont, dpi);
            if (item.Name == TitleName && item.Font != title) item.Font = title;
            else if (Equals(item.Tag, MenuParts.HeaderTag) && item.Font != header) item.Font = header;
            else if (item.Name != TitleName && !Equals(item.Tag, MenuParts.HeaderTag) && item.Font != font) item.Font = font;
            if (item is ToolStripMenuItem entry)
            {
                var padding = new Padding(0, gap, TextRoom(menu), gap);
                if (entry.Padding != padding) entry.Padding = padding;
                if (entry.HasDropDownItems) Apply(entry.DropDown);
            }
            else if (item is ToolStripLabel label && label.Padding.Left != inset)
                label.Padding = new Padding(inset, 0, 0, 0);
            else if (item is ToolStripControlHost host && host.Margin.Left != MenuParts.Scale(4))
                host.Margin = host.Margin with { Left = MenuParts.Scale(4) };
        }
        FitTitle(menu);
    }

    private static readonly ConditionalWeakTable<ToolStripItem, StrongBox<(string Full, string Shown)>> FullTitles = [];

    // A window's title never widens its menu: a video page's long title made the menu twice as wide as its commands.
    // A view sets its title again each time its menu opens, and was built with none: any text but the one cut here is
    // the new whole title.
    private static void FitTitle(ToolStripDropDown menu)
    {
        if (menu.Items[TitleName] is not { } title) return;
        StrongBox<(string Full, string Shown)> kept = FullTitles.GetValue(title, _ => new(("", "")));
        string now = title.Text ?? "";
        if (now != kept.Value.Shown) kept.Value = (now, now);
        string full = kept.Value.Full;
        try { Fit(title, full, menu); }
        finally { kept.Value = (full, title.Text ?? ""); }
    }

    private static void Fit(ToolStripItem title, string full, ToolStripDropDown menu)
    {
        title.Text = "";
        int room = menu.GetPreferredSize(Size.Empty).Width;
        title.Text = full;
        if (menu.GetPreferredSize(Size.Empty).Width <= room) return;
        int fits = 0, over = full.Length;
        while (over - fits > 1)
        {
            int length = (fits + over) / 2;
            title.Text = Shortened(full, length);
            if (menu.GetPreferredSize(Size.Empty).Width <= room) fits = length; else over = length;
        }
        title.Text = Shortened(full, Math.Max(fits, 1));
    }

    private static string Shortened(string text, int length)
    {
        if (char.IsHighSurrogate(text[length - 1])) length--;
        return text[..length].TrimEnd().TrimEnd('&') + "…"; // Never half of an && that stands for &.
    }

    private static int IconRoom => MenuParts.Scale(10);

    private static int TextRoom(ToolStrip? menu) => MenuParts.Scale(menu is ToolStripDropDownMenu { ShowImageMargin: false } ? 7 : 4);

    private static readonly ConditionalWeakTable<ToolStripDropDown, StrongBox<Color?>> Blurred = [];

    private static void Round(ToolStripDropDown menu)
    {
        if (!menu.IsHandleCreated) return;
        int round = DWMWCP_ROUND;
        Dwmapi.DwmSetWindowAttribute(menu.Handle, DWMWA_WINDOW_CORNER_PREFERENCE, in round, sizeof(int)); // Windows 11; refused before it.
        Color? tint = MenuStyle.Translucent ? MenuStyle.Tint : null;
        StrongBox<Color?> applied = Blurred.GetValue(menu, _ => new StrongBox<Color?>(null));
        if (applied.Value == tint) return;
        applied.Value = tint;
        Native.Translucency.Apply(menu.Handle, tint);
        menu.Invalidate(true);
    }

    private static GraphicsPath Rounded(Rectangle area, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(area.Left, area.Top, d, d, 180, 90);
        path.AddArc(area.Right - d, area.Top, d, d, 270, 90);
        path.AddArc(area.Right - d, area.Bottom - d, d, d, 0, 90);
        path.AddArc(area.Left, area.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        e.Graphics.CompositingMode = CompositingMode.SourceCopy;
        using var brush = new SolidBrush(MenuStyle.Ground);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
        e.Graphics.CompositingMode = CompositingMode.SourceOver;
    }

    // DirectWrite: see-through where it should be over a translucent menu, which Windows' own text drawing isn't. Words
    // set from the left may run a little past the room Windows measured.
    private static void DrawWords(ToolStripItemTextRenderEventArgs e)
    {
        Rectangle area = e.TextRectangle;
        if ((e.TextFormat & (TextFormatFlags.Right | TextFormatFlags.HorizontalCenter)) == 0 && e.Item is not null)
            area.Width = Math.Max(area.Width, e.Item.Width - area.Left);
        Native.DirectText.DrawText(e.Graphics, e.Text, e.TextFont ?? MenuStyle.MenuFont, area, e.TextColor, e.TextFormat);
    }

    // A row that is a control of its own starts beside the icons, so its icon is drawn here.
    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        int size = MenuParts.Scale(16);
        foreach (OpacityRow row in e.ToolStrip.Items.OfType<OpacityRow>())
        {
            if (!row.Available || row.Image is null) continue;
            var at = new Rectangle(MenuParts.Scale(15), row.Bounds.Top + (OpacityRow.TitleHeight - size) / 2, size, size);
            if (row.Enabled) { e.Graphics.DrawImage(row.Image, at); continue; }
            using Image faded = CreateDisabledImage(row.Image);
            e.Graphics.DrawImage(faded, at);
        }
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(MenuStyle.Line);
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Enabled || !(e.Item.Selected || e.Item is ToolStripMenuItem { DropDown.Visible: true })) return;
        var area = new Rectangle(MenuParts.Scale(4), 0, e.Item.Width - MenuParts.Scale(8), e.Item.Height);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using GraphicsPath path = Rounded(area, MenuParts.Scale(4));
        using var brush = new SolidBrush(MenuStyle.HoverWash);
        e.Graphics.FillPath(brush, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        // Centred on the whole row, as the icon and the arrow are; Windows places the words a little high.
        bool shortcut = e.Item is ToolStripMenuItem { ShortcutKeyDisplayString: { } shown } && e.Text == shown;
        int shift = shortcut || e.Item is ToolStripLabel ? 0 : TextRoom(e.ToolStrip);
        e.TextRectangle = new Rectangle(e.TextRectangle.Left + shift, 0, e.TextRectangle.Width, e.Item.Height);
        e.TextFormat = (e.TextFormat & ~(TextFormatFlags.Top | TextFormatFlags.Bottom)) | TextFormatFlags.VerticalCenter;
        if (e.Item is NoteRow note)
        {
            e.TextColor = MenuStyle.Muted;
            DrawWords(e);
            if (note.How.Length == 0) return;
            var how = new Rectangle(note.HowLeft, 0, Math.Max(0, e.Item.Width - note.HowLeft), e.Item.Height);
            Native.DirectText.DrawText(e.Graphics, note.How, e.TextFont ?? MenuStyle.MenuFont, how, MenuStyle.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            return;
        }
        if (e.Item is ToolStripLabel) e.TextColor = MenuStyle.Muted;
        else if (e.Item.Name == TitleName)
        {
            // Drawn here: a line that can't be chosen would otherwise be greyed like an unavailable command.
            Native.DirectText.DrawText(e.Graphics, e.Text, MenuStyle.ForDpi(MenuStyle.MenuTitleFont, e.ToolStrip?.DeviceDpi ?? 0), e.TextRectangle, MenuStyle.Text, e.TextFormat);
            return;
        }
        else if (!e.Item.Enabled) e.TextColor = MenuStyle.Disabled;
        else if (e.Item is ToolStripMenuItem { ShortcutKeyDisplayString: { } keys } && e.Text == keys) e.TextColor = MenuStyle.Muted;
        else if (e.Item is ToolStripMenuItem { Checked: true }) e.TextColor = MenuStyle.Accent;
        else e.TextColor = MenuStyle.Text;
        DrawWords(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        Rectangle r = Centred(e.ImageRectangle, e.Item);
        Rectangle box = Rectangle.Inflate(r, MenuParts.Scale(3), MenuParts.Scale(3));
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath path = Rounded(box, MenuParts.Scale(4)))
        using (var back = new SolidBrush(MenuStyle.AccentBack))
            e.Graphics.FillPath(back, path);
        if (e.Item.Image is not null) return;
        if (MenuParts.IsOneOf(e.Item))
        {
            float size = MenuParts.Scale(6);
            using var dot = new SolidBrush(e.Item.Enabled ? MenuStyle.Accent : MenuStyle.Disabled);
            e.Graphics.FillEllipse(dot, r.Left + (r.Width - size) / 2f, r.Top + (r.Height - size) / 2f, size, size);
            return;
        }
        using var pen = new Pen(e.Item.Enabled ? MenuStyle.Accent : MenuStyle.Disabled, MenuParts.Scale(2) * 0.8f)
            { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        e.Graphics.DrawLines(pen,
        [
            new PointF(r.Left + r.Width * 0.22f, r.Top + r.Height * 0.52f),
            new PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.72f),
            new PointF(r.Left + r.Width * 0.80f, r.Top + r.Height * 0.30f),
        ]);
    }

    // Windows puts an icon a little high.
    private static Rectangle Centred(Rectangle image, ToolStripItem? item) =>
        item is null ? image : image with { X = image.X + IconRoom, Y = (item.Height - image.Height) / 2 };

    protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
    {
        if (e.Image is null || e.Item is null) { base.OnRenderItemImage(e); return; }
        Rectangle r = Centred(e.ImageRectangle, e.Item);
        Image image = MenuParts.ForCurrentTheme(e.Image);
        if (e.Item.Enabled || e.Item.Name == TitleName) { e.Graphics.DrawImage(image, r); return; } // A title's app in its colours.
        using Image faded = CreateDisabledImage(image);
        e.Graphics.DrawImage(faded, r);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(MenuStyle.Line);
        int y = e.Item.Height / 2;
        e.Graphics.DrawLine(pen, MenuParts.Scale(8), y, e.Item.Width - MenuParts.Scale(8), y);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        if (e.Direction != ArrowDirection.Right && e.Direction != ArrowDirection.Left) { base.OnRenderArrow(e); return; }
        Rectangle area = e.ArrowRectangle;
        float half = MenuParts.Scale(4), x = area.Left + area.Width / 2f, y = (e.Item?.ContentRectangle is { } row ? row.Top + row.Height / 2f : area.Top + area.Height / 2f);
        float tip = e.Direction == ArrowDirection.Right ? half / 2 : -half / 2;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(e.Item is { Enabled: false } ? MenuStyle.Disabled : MenuStyle.Muted, Math.Max(1f, MenuParts.Scale(1) * 1.1f))
            { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        e.Graphics.DrawLines(pen, [new PointF(x - tip, y - half), new PointF(x + tip, y), new PointF(x - tip, y + half)]);
    }

    private sealed class Colors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => MenuStyle.Back;
        public override Color MenuBorder => MenuStyle.Line;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => MenuStyle.Hover;
        public override Color ImageMarginGradientBegin => MenuStyle.Back;
        public override Color ImageMarginGradientMiddle => MenuStyle.Back;
        public override Color ImageMarginGradientEnd => MenuStyle.Back;
        public override Color SeparatorDark => MenuStyle.Line;
        public override Color SeparatorLight => MenuStyle.Line;
        public override Color CheckBackground => MenuStyle.AccentBack;
        public override Color CheckSelectedBackground => MenuStyle.AccentBack;
        public override Color CheckPressedBackground => MenuStyle.AccentBack;
    }
}
