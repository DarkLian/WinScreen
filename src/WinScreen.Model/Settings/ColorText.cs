namespace WinScreen.Settings;

internal static class ColorText
{
    internal static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    internal static Color? Parse(string text) =>
        text.Trim() is { Length: 7 } hex && hex[0] == '#' && hex.Skip(1).All(char.IsAsciiHexDigit) && int.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber,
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
