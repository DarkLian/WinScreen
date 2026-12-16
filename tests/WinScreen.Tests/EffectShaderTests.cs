using WinScreen.Glass;
using WinScreen.Tests.Support;
using Xunit;

namespace WinScreen.Tests;

// What Dark's and Glass's shaders compute, on Windows' software renderer: no graphics card needed, so these run in
// every logic run. The real-window checks (`ContentEffectTests`) still need one.
public sealed class EffectShaderTests
{
    private const int Width = 64, Height = 48;
    private static readonly ContentLevels Glass = new(0.15f, 1, Shadow: 0);
    private static readonly ContentLevels Dark = new(0.15f, 1);

    private static EffectFrame DarkFrame(ContentLevels? levels = null, bool leaveDark = true, params Rectangle[] kept) =>
        new(ContentLook.Dark, levels ?? Dark, leaveDark, kept, 1);

    private static EffectFrame GlassFrame(ContentLevels? levels = null, params Rectangle[] kept) =>
        new(ContentLook.Glass, levels ?? Glass, true, kept, 1);

    private static void Near(int expected, int actual, int within = 1) =>
        Assert.True(Math.Abs(expected - actual) <= within, $"expected {expected}±{within}, was {actual}");

    // A white page with a black bar of "text" across its middle.
    private static Color[,] Page(Color page, Color text) =>
        WarpPasses.Filled(Width, Height, page, (x, y) => y is >= 20 and < 24 && x is >= 8 and < 56 ? text : null);

    [Fact]
    public void Dark_turns_white_into_its_page_level_and_black_into_its_text_level()
    {
        using var warp = new WarpPasses();
        Rgba[,] shown = warp.Process(Page(Color.White, Color.Black), DarkFrame());
        Rgba page = shown[2, 2], text = shown[30, 21];
        Near(26, page.R);
        Assert.Equal(page.R, page.G);
        Assert.Equal(page.R, page.B);
        Assert.Equal(255, page.A);
        Assert.Equal(new Rgba(255, 255, 255, 255), text);

        shown = warp.Process(Page(Color.White, Color.Black), DarkFrame(Dark with { DarkPage = 0.3f, DarkText = 0.8f }));
        Near(77, shown[2, 2].R);
        Near(204, shown[30, 21].R);
    }

    [Fact]
    public void Dark_keeps_a_colours_hue_and_keep_colours_brings_it_back_as_it_was()
    {
        using var warp = new WarpPasses();
        Color[,] window = WarpPasses.Filled(Width, Height, Color.White, (x, y) => x is >= 20 and < 40 && y is >= 10 and < 30 ? Color.Red : null);
        Rgba flipped = warp.Process(window, DarkFrame())[30, 20];
        Assert.True(flipped.R > flipped.G + 60 && flipped.G == flipped.B, $"red stays red after flipping: {flipped}");

        Rgba kept = warp.Process(window, DarkFrame(Dark with { DarkColors = 1 }))[30, 20];
        Assert.Equal(new Rgba(255, 0, 0, 255), kept);
    }

    [Fact]
    public void A_dark_page_is_left_as_it_is_unless_asked_and_a_light_one_is_flipped()
    {
        using var warp = new WarpPasses();
        Color darkPage = Color.FromArgb(13, 13, 13);
        Color[,] window = Page(darkPage, Color.White);
        Rgba[,] left = warp.Process(window, DarkFrame());
        Assert.Equal(new Rgba(13, 13, 13, 255), left[2, 2]);
        Assert.Equal(new Rgba(255, 255, 255, 255), left[30, 21]);

        warp.Passes.ResetPage();
        Rgba[,] flipped = warp.Process(window, DarkFrame(leaveDark: false));
        Assert.True(flipped[2, 2].R > 200, $"a dark page flipped turns light: {flipped[2, 2]}");
    }

    [Fact]
    public void A_kept_area_is_shown_as_it_is_under_Dark_and_Glass()
    {
        using var warp = new WarpPasses();
        var area = Rectangle.FromLTRB(4, 4, 12, 12);
        Color[,] window = Page(Color.White, Color.Black);
        Assert.Equal(new Rgba(255, 255, 255, 255), warp.Process(window, DarkFrame(kept: area))[6, 6]);
        Assert.Equal(new Rgba(255, 255, 255, 255), warp.Process(window, GlassFrame(kept: area))[6, 6]);
        Assert.NotEqual(255, warp.Process(window, GlassFrame(kept: area))[20, 6].A);
    }

    [Fact]
    public void Glass_leaves_the_page_at_its_level_and_text_solid()
    {
        using var warp = new WarpPasses();
        Rgba[,] shown = warp.Process(Page(Color.White, Color.Black), GlassFrame());
        Rgba page = shown[2, 2];
        Near(38, page.A);
        Near(38, page.R);
        Assert.Equal(new Rgba(0, 0, 0, 255), shown[30, 21]);
    }

    [Fact]
    public void Glass_fades_a_colour_less_the_farther_it_is_from_the_page()
    {
        using var warp = new WarpPasses();
        int[] greys = [250, 235, 220, 200, 170, 120];
        Color[,] window = WarpPasses.Filled(Width, Height, Color.White,
            (x, y) => y is >= 30 and < 40 && x / 8 < greys.Length ? Color.FromArgb(greys[x / 8], greys[x / 8], greys[x / 8]) : null);
        Rgba[,] shown = warp.Process(window, GlassFrame());
        int previous = shown[2, 2].A;
        for (int i = 0; i < greys.Length; i++)
        {
            int alpha = shown[i * 8 + 4, 35].A;
            Assert.True(alpha >= previous, $"grey {greys[i]}: alpha {alpha} after {previous}");
            previous = alpha;
        }
        Assert.Equal(255, previous);
    }

    [Fact]
    public void Plain_glass_makes_only_the_page_colour_see_through()
    {
        using var warp = new WarpPasses();
        Color[,] window = WarpPasses.Filled(Width, Height, Color.White, (x, y) => x == 30 && y == 20 ? Color.FromArgb(250, 250, 250) : null);
        Rgba[,] shown = warp.Process(window, GlassFrame(Glass with { Plain = true }));
        Assert.Equal(new Rgba(0, 0, 0, 0), shown[2, 2]);
        Assert.Equal(new Rgba(250, 250, 250, 255), shown[30, 20]);
    }

    [Fact]
    public void Light_text_turns_a_light_page_dark_before_it_fades()
    {
        using var warp = new WarpPasses();
        Rgba[,] shown = warp.Process(Page(Color.White, Color.Black), GlassFrame(Glass with { TextColor = GlassText.Light }));
        Assert.True(warp.Passes.Light);
        Near(4, shown[2, 2].R);
        Near(38, shown[2, 2].A);
        Assert.True(shown[30, 21].R > 240, $"black text turns light: {shown[30, 21]}");
    }

    [Fact]
    public void The_text_shadow_keeps_the_page_solid_next_to_text_and_nowhere_else()
    {
        using var warp = new WarpPasses();
        Rgba[,] shown = warp.Process(Page(Color.White, Color.Black), GlassFrame(Glass with { Shadow = 1, ShadowWidth = 3 }));
        Assert.True(shown[30, 18].A > 150, $"just above the text: {shown[30, 18]}");
        Near(38, shown[30, 8].A);
    }

    [Fact]
    public void The_page_is_its_most_common_plain_colour()
    {
        using var warp = new WarpPasses();
        Color blue = Color.FromArgb(30, 60, 200);
        warp.Process(WarpPasses.Filled(Width, Height, blue, (x, y) => x < 16 ? Color.White : null), GlassFrame());
        (float r, float g, float b) = warp.Passes.Page;
        Near(30, (int)Math.Round(r * 255));
        Near(60, (int)Math.Round(g * 255));
        Near(200, (int)Math.Round(b * 255));
    }

    [Fact]
    public void A_picture_shows_through_the_page_and_the_page_colour_around_it()
    {
        using var warp = new WarpPasses();
        warp.Process(Page(Color.White, Color.Black), GlassFrame());
        var picture = warp.Picture(WarpPasses.Filled(4, 4, Color.Red));
        Rgba[,] shown = warp.Combine(picture, new RectangleF(0, 0, 32, Height), tile: false, brightness: 1, flip: false);
        Rgba inside = shown[10, 2], outside = shown[50, 2], text = shown[30, 21];
        Near(255, inside.R, 2);
        Near(38, inside.G, 2);
        Assert.Equal(255, inside.A);
        Assert.Equal(new Rgba(255, 255, 255, 255), outside);
        Assert.Equal(new Rgba(0, 0, 0, 255), text);

        shown = warp.Combine(picture, new RectangleF(0, 0, 4, 4), tile: true, brightness: 0.5f, flip: false);
        Near(38 + (int)(0.85 * 0.5 * 255), shown[50, 2].R, 3);
    }

}
