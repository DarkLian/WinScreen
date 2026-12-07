using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using static WinScreen.Localization.UiText;

namespace WinScreen.Settings;

internal static class ColorText
{
    internal static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    internal static Color? Parse(string text) =>
        text.Trim() is { Length: 7 } hex && hex[0] == '#' && int.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out int rgb)
            ? Color.FromArgb(rgb >> 16 & 0xFF, rgb >> 8 & 0xFF, rgb & 0xFF) : null;

    internal static (float Hue, float Saturation, float Value) ToHsv(Color color)
    {
        float r = color.R / 255f, g = color.G / 255f, b = color.B / 255f;
        float most = Math.Max(r, Math.Max(g, b)), least = Math.Min(r, Math.Min(g, b)), range = most - least;
        float hue = range == 0 ? 0 : most == r ? 60 * ((g - b) / range % 6) : most == g ? 60 * ((b - r) / range + 2) : 60 * ((r - g) / range + 4);
        return (hue < 0 ? hue + 360 : hue, most == 0 ? 0 : range / most, most);
    }

    internal static Color FromHsv(float hue, float saturation, float value)
    {
        hue = (hue % 360 + 360) % 360;
        float chroma = value * saturation, x = chroma * (1 - Math.Abs(hue / 60 % 2 - 1)), m = value - chroma;
        (float r, float g, float b) = (int)(hue / 60) switch
        {
            0 => (chroma, x, 0f), 1 => (x, chroma, 0f), 2 => (0f, chroma, x), 3 => (0f, x, chroma), 4 => (x, 0f, chroma), _ => (chroma, 0f, x),
        };
        static int Byte(float part) => Math.Clamp((int)Math.Round(part * 255), 0, 255);
        return Color.FromArgb(Byte(r + m), Byte(g + m), Byte(b + m));
    }
}

// The colours Windows 11 offers under Personalization > Colors, in its order.
internal static class WindowsColors
{
    internal static readonly Color[] All = [.. new[]
    {
        0xFFB900, 0xFF8C00, 0xF7630C, 0xCA5010, 0xDA3B01, 0xEF6950, 0xD13438, 0xFF4343, 0xE74856,
        0xE81123, 0xEA005E, 0xC30052, 0xE3008C, 0xBF0077, 0xC239B3, 0x9A0089, 0x0078D4, 0x0063B1,
        0x8E8CD8, 0x6B69D6, 0x8764B8, 0x744DA9, 0xB146C2, 0x881798, 0x0099BC, 0x2D7D9A, 0x00B7C3,
        0x038387, 0x00B294, 0x018574, 0x00CC6A, 0x10893E, 0x7A7574, 0x5D5A58, 0x68768A, 0x515C6B,
        0x567C73, 0x486860, 0x498205, 0x107C10, 0x767676, 0x4C4A48, 0x69797E, 0x4A5459, 0x647C64,
        0x525E54, 0x847545, 0x7E735F,
    }.Select(rgb => Color.FromArgb(rgb >> 16 & 0xFF, rgb >> 8 & 0xFF, rgb & 0xFF))];
}

// Swatches to pick from, as in Windows' Colors page: a click or Enter takes one; the arrow keys move between them.
internal sealed class ColorGrid : Control
{
    internal const int Columns = 9, Cell = 44, Swatch = 40;
    private readonly Color[] _colors;
    private int _hot = -1, _focus;

    internal event Action<Color>? Chosen;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<Color?> Current { get; init; } = () => null;

    internal ColorGrid(Color[] colors)
    {
        _colors = colors;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.List;
        Size = new Size(Columns * Cell, Rows * Cell);
    }

    private int Rows => (_colors.Length + Columns - 1) / Columns;
    private int Unit(int value) => SettingsStyle.Unit(this, value);

    internal Rectangle CellOf(int index) =>
        new(index % Columns * Unit(Cell), index / Columns * Unit(Cell), Unit(Swatch), Unit(Swatch));

    private int At(Point point)
    {
        for (int index = 0; index < _colors.Length; index++)
            if (CellOf(index).Contains(point)) return index;
        return -1;
    }

    private int Chosen_ => Current() is { } current ? Array.FindIndex(_colors, color => color.ToArgb() == current.ToArgb()) : -1;

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? SettingsStyle.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int chosen = Chosen_;
        for (int index = 0; index < _colors.Length; index++)
        {
            Rectangle cell = CellOf(index);
            using (GraphicsPath path = SettingsStyle.Rounded(cell, Unit(4)))
            using (var fill = new SolidBrush(_colors[index]))
                g.FillPath(fill, path);
            if (index == chosen || index == _hot)
            {
                // A ring in the text colour, set off from the swatch by the card's colour, as Windows marks the one in use.
                using var gap = new Pen(Parent?.BackColor ?? SettingsStyle.Card, Unit(2));
                using var ring = new Pen(index == chosen ? SettingsStyle.Text : SettingsStyle.Secondary, Unit(2));
                Rectangle inner = Rectangle.Inflate(cell, -Unit(2), -Unit(2));
                using (GraphicsPath path = SettingsStyle.Rounded(inner, Unit(3))) g.DrawPath(gap, path);
                Rectangle outer = Rectangle.Inflate(cell, -Unit(1), -Unit(1));
                using (GraphicsPath path = SettingsStyle.Rounded(outer, Unit(4))) g.DrawPath(ring, path);
            }
            if (index == _focus && SettingsStyle.ShowsFocus(this))
                SettingsStyle.FocusRing(g, Rectangle.Inflate(cell, Unit(2), Unit(2)), Unit(6), this);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hot = At(e.Location);
        if (hot == _hot) return;
        _hot = hot;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hot = -1;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || At(e.Location) is not (>= 0 and var index)) return;
        _focus = index;
        Choose(index);
    }

    private void Choose(int index)
    {
        Chosen?.Invoke(_colors[index]);
        Invalidate();
        AccessibilityNotifyClients(AccessibleEvents.Selection, index);
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End || base.IsInputKey(keyData);

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        if (Chosen_ is >= 0 and var chosen) _focus = chosen;
        Invalidate();
        AccessibilityNotifyClients(AccessibleEvents.Focus, _focus);
    }

    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int to = e.KeyCode switch
        {
            Keys.Left => _focus - 1,
            Keys.Right => _focus + 1,
            Keys.Up => _focus - Columns,
            Keys.Down => _focus + Columns,
            Keys.Home => 0,
            Keys.End => _colors.Length - 1,
            _ => -1,
        };
        if (to >= 0 && to < _colors.Length)
        {
            _focus = to;
            Invalidate();
            AccessibilityNotifyClients(AccessibleEvents.Focus, _focus);
            e.Handled = true;
        }
        else if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            Choose(_focus);
            e.Handled = true;
        }
    }

    protected override AccessibleObject CreateAccessibilityInstance() => new GridAccessible(this);

    private sealed class GridAccessible(ColorGrid owner) : ControlAccessibleObject(owner)
    {
        public override int GetChildCount() => owner._colors.Length;
        public override AccessibleObject? GetChild(int index) => index >= 0 && index < owner._colors.Length ? new SwatchAccessible(owner, index) : null;
        public override AccessibleObject? GetFocused() => owner.Focused ? GetChild(owner._focus) : base.GetFocused();
        public override AccessibleObject? GetSelected() => owner.Chosen_ is >= 0 and var chosen ? GetChild(chosen) : null;
    }

    private sealed class SwatchAccessible(ColorGrid owner, int index) : AccessibleObject
    {
        public override string Name => ColorText.Hex(owner._colors[index]);
        public override AccessibleRole Role => AccessibleRole.ListItem;
        public override AccessibleObject Parent => owner.AccessibilityObject;
        public override Rectangle Bounds => owner.RectangleToScreen(owner.CellOf(index));
        public override AccessibleStates State =>
            AccessibleStates.Focusable | AccessibleStates.Selectable |
            (owner.Focused && owner._focus == index ? AccessibleStates.Focused : 0) |
            (owner.Chosen_ == index ? AccessibleStates.Selected : 0);
        public override string DefaultAction => T("settings.pin.colors.choose");
        public override void DoDefaultAction() => owner.Choose(index);
    }
}

// Hue across and saturation down, at full brightness, as in Windows' color picker; a click or drag picks.
internal sealed class ColorSpectrum : Control
{
    private Bitmap? _picture;
    private bool _held;
    internal float Hue { get; private set; }
    internal float Saturation { get; private set; }
    internal event Action? Moved;

    internal ColorSpectrum()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.Graphic;
        Size = new Size(320, 180);
    }

    private int Unit(int value) => SettingsStyle.Unit(this, value);

    internal void Show(float hue, float saturation)
    {
        (Hue, Saturation) = (hue, saturation);
        Invalidate();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        _picture?.Dispose();
        _picture = null;
    }

    private Bitmap Picture()
    {
        if (_picture is { } picture && picture.Size == ClientSize) return picture;
        _picture?.Dispose();
        int width = Math.Max(1, ClientSize.Width), height = Math.Max(1, ClientSize.Height);
        var made = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        BitmapData bits = made.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var row = new int[width];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
                row[x] = ColorText.FromHsv(360f * x / width, 1 - y / (float)Math.Max(1, height - 1), 1).ToArgb();
            System.Runtime.InteropServices.Marshal.Copy(row, 0, bits.Scan0 + y * bits.Stride, width);
        }
        made.UnlockBits(bits);
        return _picture = made;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? SettingsStyle.Page);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath path = SettingsStyle.Rounded(new Rectangle(Point.Empty, ClientSize), Unit(4)))
        using (var brush = new TextureBrush(Picture()))
            g.FillPath(brush, path);
        var point = new PointF(Hue / 360 * Width, (1 - Saturation) * (Height - 1));
        float outer = Unit(8);
        using (var white = new Pen(Color.White, Unit(2))) g.DrawEllipse(white, point.X - outer, point.Y - outer, outer * 2, outer * 2);
        using (var dark = new Pen(Color.FromArgb(0x80, 0, 0, 0), 1)) g.DrawEllipse(dark, point.X - outer - 1.5f, point.Y - outer - 1.5f, outer * 2 + 3, outer * 2 + 3);
        if (SettingsStyle.ShowsFocus(this))
            SettingsStyle.FocusRing(g, new Rectangle(0, 0, Width, Height), Unit(6), this);
    }

    private void Pick(Point at)
    {
        Hue = Math.Clamp(at.X / (float)Math.Max(1, Width), 0, 1) * 359.9f;
        Saturation = 1 - Math.Clamp(at.Y / (float)Math.Max(1, Height - 1), 0, 1);
        Invalidate();
        Moved?.Invoke();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        _held = Capture = true;
        Pick(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_held) Pick(e.Location);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _held = Capture = false;
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        (float hue, float saturation) = e.KeyCode switch
        {
            Keys.Left => ((Hue + 355) % 360, Saturation),
            Keys.Right => ((Hue + 5) % 360, Saturation),
            Keys.Up => (Hue, Math.Min(1, Saturation + 0.05f)),
            Keys.Down => (Hue, Math.Max(0, Saturation - 0.05f)),
            _ => (-1f, -1f),
        };
        if (hue < 0) return;
        (Hue, Saturation) = (hue, saturation);
        Invalidate();
        Moved?.Invoke();
        e.Handled = true;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _picture?.Dispose();
        base.Dispose(disposing);
    }
}

// Windows' "Pick a color", in Settings' look: the spectrum, a brightness slider and the colour as #RRGGBB.
internal sealed class ColorPickerDialog : ThemedDialog
{
    private readonly ColorSpectrum _spectrum = new();
    private readonly NumericUpDown _brightness = new() { Minimum = 0, Maximum = 100, Width = 70 };
    private readonly TextBox _hex = new() { Width = 120 };
    private bool _showing;

    internal Color Chosen { get; private set; }

    internal ColorPickerDialog(Color start) : base(T("settings.pin.colors.pick"))
    {
        Chosen = start;
        _spectrum.AccessibleName = T("settings.pin.colors.pick");
        Whole(_spectrum);
        Row(T("settings.pin.colors.brightness"), new NumberSlider(_brightness) { AccessibleName = T("settings.pin.colors.brightness") });
        Row(T("settings.pin.color"), new InputFrame(_hex) { Width = 130, Swatch = () => Chosen });
        Buttons(T("settings.pin.colors.done"), T("common.cancel"));
        ShowColor(start, true);
        _spectrum.Moved += () => Take(ColorText.FromHsv(_spectrum.Hue, _spectrum.Saturation, (float)_brightness.Value / 100), false);
        _brightness.ValueChanged += (_, _) =>
        {
            if (!_showing) Take(ColorText.FromHsv(_spectrum.Hue, _spectrum.Saturation, (float)_brightness.Value / 100), false);
        };
        _hex.TextChanged += (_, _) =>
        {
            if (!_showing && ColorText.Parse(_hex.Text) is { } typed) Take(typed, true, keepText: true);
        };
    }

    private void Take(Color color, bool moveSpectrum, bool keepText = false)
    {
        Chosen = color;
        ShowColor(color, moveSpectrum, keepText);
    }

    private void ShowColor(Color color, bool moveSpectrum, bool keepText = false)
    {
        _showing = true;
        try
        {
            (float hue, float saturation, float value) = ColorText.ToHsv(color);
            if (moveSpectrum) _spectrum.Show(hue, saturation);
            _brightness.Value = (decimal)Math.Round(value * 100);
            if (!keepText) _hex.Text = ColorText.Hex(color);
            _hex.Parent?.Invalidate();
        }
        finally { _showing = false; }
    }
}
