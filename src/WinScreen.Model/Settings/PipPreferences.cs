using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinScreen.Settings;

[JsonConverter(typeof(PipEnumConverter<PipBackendPreference>))]
public enum PipBackendPreference { Auto, Dwm, Wgc }
[JsonConverter(typeof(PipEnumConverter<PipScaling>))]
public enum PipScaling { Auto, Crisp, Smooth }

// Preferences, never a persisted hardware blacklist. Zero FPS follows the destination monitor.
public sealed class PipPreferences
{
    public PipBackendPreference Backend { get; set; } = PipBackendPreference.Auto;
    public int FrameRate { get; set; }
    public int OpacityPercent { get; set; } = 100;
    public PipScaling Scaling { get; set; }
    public bool ShowDiagnostics { get; set; } = true;
    internal bool RequireHiddenBorder { get; set; }
    public int PixelBudget { get; set; } = 8_294_400;
    public static readonly int[] FrameRates = [0, 15, 24, 30, 48, 60, 90, 120, 144, 165, 180, 200, 240, 280, 300, 360, 480];

    internal PipPreferences Validated() => new()
    {
        Backend = Enum.IsDefined(Backend) ? Backend : PipBackendPreference.Dwm,
        FrameRate = FrameRate == 0 ? 0 : Math.Clamp(FrameRate, 15, 480),
        OpacityPercent = Math.Clamp(OpacityPercent, 0, 100),
        Scaling = Enum.IsDefined(Scaling) ? Scaling : PipScaling.Auto,
        ShowDiagnostics = ShowDiagnostics,
        RequireHiddenBorder = RequireHiddenBorder,
        PixelBudget = Math.Clamp(PixelBudget, 65_536, 33_177_600),
    };

    internal byte Alpha => Math.Max((byte)Math.Round(OpacityPercent * 255.0 / 100), Windows.WindowOpacity.Minimum);

    internal PipPreferences With(PipOverrides overrides)
    {
        PipPreferences result = Validated();
        result.FrameRate = overrides.FrameRate ?? result.FrameRate;
        result.OpacityPercent = overrides.OpacityPercent ?? result.OpacityPercent;
        result.Scaling = overrides.Scaling ?? result.Scaling;
        return result.Validated();
    }
}

internal sealed record PipOverrides(int? FrameRate = null, int? OpacityPercent = null, PipScaling? Scaling = null,
    bool PositionLocked = false, bool ClickThrough = false, bool KeepAspectRatio = true, bool? TitleBarAlways = null,
    bool? HiddenFromSharing = null);

public sealed record PipCropShares(double X, double Y, double Width, double Height)
{
    internal PipCropShares? Validated() =>
        new[] { X, Y, Width, Height }.All(double.IsFinite) && X >= 0 && Y >= 0 && Width > 0 && Height > 0 &&
        X + Width <= 1.0001 && Y + Height <= 1.0001 ? this : null;

    internal static PipCropShares? Of(Rectangle crop, Size whole) => crop.IsEmpty || whole.Width <= 0 || whole.Height <= 0
        ? null
        : new PipCropShares((double)crop.X / whole.Width, (double)crop.Y / whole.Height,
            (double)crop.Width / whole.Width, (double)crop.Height / whole.Height).Validated();

    internal Rectangle Within(Size whole)
    {
        int left = (int)Math.Round(X * whole.Width), top = (int)Math.Round(Y * whole.Height);
        return new Rectangle(left, top, Math.Max(1, (int)Math.Round(Width * whole.Width)),
            Math.Max(1, (int)Math.Round(Height * whole.Height)));
    }
}

// A crop is in pixels of the source, with shares alongside it in newer files; older files have pixels only and keep
// working.
public sealed class PipPreset
{
    public const int NameLimit = 60;
    // A view's covers, its parts shown side by side, and how far its brightness and contrast go either way.
    internal const int MostCovers = 8, MostAreas = 4, MostLook = 100;

    public string Name { get; set; } = "";
    public int CropX { get; set; }
    public int CropY { get; set; }
    public int CropWidth { get; set; }
    public int CropHeight { get; set; }
    public int LongSide { get; set; }
    public string? Device { get; set; }
    public double Left { get; set; }
    public double Top { get; set; }
    public int? FrameRate { get; set; }
    public int? OpacityPercent { get; set; }
    public PipScaling? Scaling { get; set; }
    public PipCropShares? CropShares { get; set; }
    public bool? PositionLocked { get; set; }
    public bool? TitleBarAlways { get; set; }
    // Quarter turns clockwise, then mirrored; left out (null) when upright.
    public int? Turns { get; set; }
    public bool? Mirrored { get; set; }
    public bool? KeepAspectRatio { get; set; }
    // A saved source's view, in screen pixels: it comes back exactly there on the display it was saved on.
    public int? ViewX { get; set; }
    public int? ViewY { get; set; }
    public int? ViewWidth { get; set; }
    public int? ViewHeight { get; set; }
    // Parts hidden in the view, as shares of the whole source; null leaves a view's own covers as they are.
    public List<PipCropShares>? Covers { get; set; }
    // Left out of screen sharing and screenshots; null leaves the view's own choice as it is.
    public bool? HiddenFromSharing { get; set; }
    // Colours as the view draws them (ViewLook); left out when plain.
    public int? Brightness { get; set; }
    public int? Contrast { get; set; }
    public bool? Dark { get; set; }
    // More parts shown beside the crop, as shares of the whole source (ViewAreas); null for the crop alone.
    public List<PipCropShares>? Areas { get; set; }

    [JsonIgnore]
    internal Rectangle? ViewBounds => ViewX is { } x && ViewY is { } y && ViewWidth is > 0 and { } width && ViewHeight is > 0 and { } height
        ? new Rectangle(x, y, width, height) : null;

    [JsonIgnore]
    public Rectangle Crop => CropWidth > 0 && CropHeight > 0
        ? new Rectangle(CropX, CropY, CropWidth, CropHeight)
        : Rectangle.Empty;

    internal Rectangle CropFor(Size whole) =>
        CropShares is { } shares && whole.Width > 0 && whole.Height > 0 ? shares.Within(whole) : Crop;

    internal PipPreset? Validated()
    {
        string name = (Name ?? "").Trim();
        if (name.Length == 0) return null;
        return new PipPreset
        {
            Name = name.Length > NameLimit ? name[..NameLimit] : name,
            CropX = CropX, CropY = CropY, CropWidth = Math.Max(0, CropWidth), CropHeight = Math.Max(0, CropHeight),
            LongSide = Math.Clamp(LongSide, 0, 16384),
            Device = Device,
            Left = double.IsFinite(Left) ? Math.Clamp(Left, 0, 1) : 0,
            Top = double.IsFinite(Top) ? Math.Clamp(Top, 0, 1) : 0,
            FrameRate = FrameRate is { } rate ? (rate == 0 ? 0 : Math.Clamp(rate, 15, 480)) : null,
            OpacityPercent = OpacityPercent is { } opacity ? Math.Clamp(opacity, 0, 100) : null,
            Scaling = Scaling is { } scaling && Enum.IsDefined(scaling) ? scaling : null,
            CropShares = CropShares?.Validated(),
            PositionLocked = PositionLocked,
            TitleBarAlways = TitleBarAlways,
            Turns = ((Turns ?? 0) % 4 + 4) % 4 is var turns and not 0 ? turns : null,
            Mirrored = Mirrored == true ? true : null,
            KeepAspectRatio = KeepAspectRatio,
            ViewX = ViewBounds?.X, ViewY = ViewBounds?.Y,
            ViewWidth = ViewBounds is { } bounds ? Math.Min(bounds.Width, 16384) : null,
            ViewHeight = ViewBounds is { } tall ? Math.Min(tall.Height, 16384) : null,
            Covers = Covers?.Select(cover => cover?.Validated()).OfType<PipCropShares>().Take(MostCovers).ToList(),
            HiddenFromSharing = HiddenFromSharing,
            Brightness = Math.Clamp(Brightness ?? 0, -MostLook, MostLook) is var brightness and not 0 ? brightness : null,
            Contrast = Math.Clamp(Contrast ?? 0, -MostLook, MostLook) is var contrast and not 0 ? contrast : null,
            Dark = Dark == true ? true : null,
            Areas = Areas?.Select(area => area?.Validated()).OfType<PipCropShares>().Take(MostAreas - 1).ToList() is { Count: > 0 } areas ? areas : null,
        };
    }
}

// A damaged saved view is dropped: it must never cost the rest of the settings.
internal sealed class SavedViewConverter : JsonConverter<PipPreset>
{
    public override PipPreset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        try { return document.RootElement.Deserialize<PipPreset>()?.Validated(); }
        catch (JsonException) { return null; }
    }

    public override void Write(Utf8JsonWriter writer, PipPreset value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value);
}

// One damaged preset is skipped: it must never cost the rest of the settings.
internal sealed class PipPresetListConverter : JsonConverter<List<PipPreset>>
{
    public override List<PipPreset> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var presets = new List<PipPreset>();
        if (document.RootElement.ValueKind != JsonValueKind.Array) return presets;
        foreach (JsonElement element in document.RootElement.EnumerateArray())
        {
            try
            {
                if (element.Deserialize<PipPreset>()?.Validated() is { } preset)
                    presets.Add(preset);
            }
            catch (JsonException caught)
            {
                Diagnostics.Log.Swallowed(caught);
            }
        }

        return presets;
    }

    public override void Write(Utf8JsonWriter writer, List<PipPreset> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (PipPreset preset in value)
            JsonSerializer.Serialize(writer, preset);
        writer.WriteEndArray();
    }
}

// An unknown choice must not discard unrelated settings or opt a previous install into capture.
internal sealed class PipEnumConverter<T> : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        T fallback = typeof(T) == typeof(PipBackendPreference) ? (T)(object)PipBackendPreference.Dwm : default;
        if (reader.TokenType == JsonTokenType.String && Enum.TryParse(reader.GetString(), true, out T value) &&
            Enum.IsDefined(value)) return value;
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int number) &&
            Enum.IsDefined(typeof(T), number)) return (T)Enum.ToObject(typeof(T), number);
        if (reader.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject) reader.Skip();
        return fallback;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

internal sealed class PipPreferencesConverter : JsonConverter<PipPreferences>
{
    public override PipPreferences Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return new() { Backend = PipBackendPreference.Dwm };
        int Number(string name, int fallback) => root.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : fallback;
        T Choice<T>(string name, T fallback) where T : struct, Enum
        {
            if (!root.TryGetProperty(name, out var value)) return fallback;
            if (value.ValueKind == JsonValueKind.String && Enum.TryParse(value.GetString(), true, out T choice) &&
                Enum.IsDefined(choice)) return choice;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && Enum.IsDefined(typeof(T), number))
                return (T)Enum.ToObject(typeof(T), number);
            return typeof(T) == typeof(PipBackendPreference) ? (T)(object)PipBackendPreference.Dwm : default;
        }
        return new PipPreferences
        {
            Backend = Choice(nameof(PipPreferences.Backend), PipBackendPreference.Auto),
            FrameRate = Number(nameof(PipPreferences.FrameRate), 0),
            OpacityPercent = Number(nameof(PipPreferences.OpacityPercent), 100),
            Scaling = Choice(nameof(PipPreferences.Scaling), PipScaling.Auto),
            ShowDiagnostics = !root.TryGetProperty(nameof(PipPreferences.ShowDiagnostics), out var diagnostics) || diagnostics.ValueKind != JsonValueKind.False,
            PixelBudget = Number(nameof(PipPreferences.PixelBudget), 8_294_400),
        }.Validated();
    }
    public override void Write(Utf8JsonWriter writer, PipPreferences value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options);
}
