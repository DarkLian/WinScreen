namespace WinScreen.Settings;

// Glass's levels as one value. The records that keep them (every app's, an app's own, a picture's own) store them as flat
// fields, as older copies read them; these are how code moves them about.
public readonly record struct GlassLevels(int PagePercent, int TextPercent, int FadeRangePercent, Glass.GlassText TextColor, int ShadowPercent,
    int ShadowWidth)
{
    public static GlassLevels Default => new(15, 100, 100, Glass.GlassText.AsItIs, 100, TextShadowLevels.Width);

    internal GlassLevels Validated() => new(
        Math.Clamp(PagePercent, 0, 100),
        Math.Clamp(TextPercent, 0, 100),
        Math.Clamp(FadeRangePercent, 1, EffectPreferences.MostFadeRange),
        Enum.IsDefined(TextColor) ? TextColor : Glass.GlassText.AsItIs,
        Math.Clamp(ShadowPercent, 0, 100),
        Math.Clamp(ShadowWidth, TextShadowLevels.Thinnest, TextShadowLevels.Widest));
}

// Dark mode's levels as one value: what white becomes, what black becomes, and how far colours go back to their own.
public readonly record struct DarkLevels(int PagePercent, int TextPercent, int ColorsPercent)
{
    public static DarkLevels Default => new(10, 100, 0);

    internal DarkLevels Validated() => new(
        Math.Clamp(PagePercent, 0, EffectPreferences.MostDarkPage),
        Math.Clamp(TextPercent, 0, 100),
        Math.Clamp(ColorsPercent, 0, 100));
}
