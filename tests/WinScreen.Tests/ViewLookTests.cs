using System.Numerics;
using WinScreen.Pip;
using WinScreen.Settings;
using Xunit;

namespace WinScreen.Tests;

// 8 Dec 2026, owner: brightness, contrast and Dark for a view's picture only, the window keeping its own colors.
public sealed class ViewLookTests
{
    private static Vector3 Grey(float level) => new(level);

    [Fact]
    public void A_plain_look_leaves_every_color_as_it_is()
    {
        var plain = new ViewLook();
        Assert.True(plain.IsPlain);
        foreach (Vector3 color in new[] { Grey(0), Grey(0.5f), Grey(1), new Vector3(0.9f, 0.2f, 0.1f) })
            Assert.Equal(color, plain.Apply(color));
    }

    [Fact]
    public void Dark_turns_a_white_page_dark_grey_black_text_light_and_keeps_a_color_its_own()
    {
        var dark = new ViewLook(Dark: true);
        Assert.Equal(25f / 255, dark.Apply(Grey(1)).X, 3);
        Assert.Equal(1f, dark.Apply(Grey(0)).X, 3);
        Vector3 red = dark.Apply(new Vector3(0.8f, 0.1f, 0.1f));
        Assert.True(red.X > red.Y + 0.3f && red.X > red.Z + 0.3f, red.ToString());
    }

    [Fact]
    public void Brightness_lifts_or_lowers_the_middle_and_contrast_spreads_or_gathers_it()
    {
        Assert.True(new ViewLook(Brightness: 60).Apply(Grey(0.3f)).X > 0.45f);
        Assert.True(new ViewLook(Brightness: -60).Apply(Grey(0.3f)).X < 0.2f);
        Assert.Equal(0f, new ViewLook(Brightness: 100).Apply(Grey(0)).X);
        Assert.Equal(1f, new ViewLook(Brightness: -100).Apply(Grey(1)).X);
        Assert.True(new ViewLook(Contrast: 50).Apply(Grey(0.7f)).X > 0.85f);
        Assert.InRange(new ViewLook(Contrast: -50).Apply(Grey(0.9f)).X, 0.69f, 0.71f);
        Assert.Equal(0.5f, new ViewLook(Contrast: 100).Apply(Grey(0.5f)).X, 4);
        Assert.Equal(new ViewLook(100, -100), new ViewLook(400, -250).Validated());
    }

    [Fact]
    public void A_picture_taken_from_the_view_has_its_look_pixel_by_pixel()
    {
        var look = new ViewLook(30, 20, true);
        using var picture = new Bitmap(16, 8, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 16; x++) picture.SetPixel(x, y, Color.FromArgb(x * 16, y * 32, (x + y) * 10));
        look.ApplyTo(picture);
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 16; x++)
            {
                // Dark reads the five pixels across, as the view does at 1:1.
                Vector3 across = Vector3.Zero;
                for (int k = -2; k <= 2; k++)
                {
                    int at = Math.Clamp(x + k, 0, 15);
                    across += new Vector3(at * 16, y * 32, (at + y) * 10);
                }
                Vector3 expected = look.Apply(new Vector3(x * 16, y * 32, (x + y) * 10) / 255f, across / 5 / 255f) * 255f;
                Color actual = picture.GetPixel(x, y);
                Assert.InRange(actual.R, expected.X - 1, expected.X + 1);
                Assert.InRange(actual.G, expected.Y - 1, expected.Y + 1);
                Assert.InRange(actual.B, expected.Z - 1, expected.Z + 1);
            }
    }

    [Fact]
    public void A_preset_keeps_a_look_within_bounds_and_leaves_a_plain_one_out()
    {
        PipPreset kept = new PipPreset { Name = "look", Brightness = 250, Contrast = -30, Dark = true }.Validated()!;
        Assert.Equal(new ViewLook(100, -30, true), kept.Look);
        PipPreset plain = new PipPreset { Name = "plain", Brightness = 0, Dark = false }.Validated()!;
        Assert.Null(plain.Brightness);
        Assert.Null(plain.Dark);
        Assert.True(plain.Look.IsPlain);
    }
}
