using System.Text.Json.Serialization;

namespace WinScreen.Settings;

public sealed record PinBorderPreferences
{
    public string ColorHex { get; init; } = "#E82020";
    public int OpacityPercent { get; init; } = 100;
    public int Thickness { get; init; } = 3;

    public PinBorderPreferences Validated() => this with
    {
        ColorHex = ColorHex is { } text && ColorText.Parse(text) is { } color ? ColorText.Hex(color) : "#E82020",
        OpacityPercent = Math.Clamp(OpacityPercent, 0, 100),
        Thickness = Math.Clamp(Thickness, 1, 12),
    };

    [JsonIgnore]
    internal Color Color => ColorText.Parse(Validated().ColorHex) ?? Color.FromArgb(0xE8, 0x20, 0x20);
}
