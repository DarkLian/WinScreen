using System.Drawing.Drawing2D;
using System.Drawing.Text;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using Xunit;

namespace WinScreen.Tests;

// A cover's blur must leave text of any size unreadable: checked with Windows' own text recognition, the one Copy text
// uses, which first reads the same text plain. The blur made on the processor (pictures made without capture, the
// screen's covers) here; the graphics card's in ViewCoverRenderingTests.
public sealed class CoverBlurTests
{
    internal const string Secret = "Account 4417 2290";

    internal static Bitmap Text(int size)
    {
        using var font = new Font("Segoe UI", size, GraphicsUnit.Pixel);
        Size measured = TextRenderer.MeasureText(Secret, font);
        var picture = new Bitmap(measured.Width + 80, measured.Height + 60, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using Graphics graphics = Graphics.FromImage(picture);
        graphics.Clear(Color.White);
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.DrawString(Secret, font, Brushes.Black, 40, 30);
        return picture;
    }

    // Null when this PC has no text recognition for its languages or English.
    internal static async Task<string?> Read(Bitmap picture)
    {
        try { return await PictureText.Read(picture); }
        catch (PictureText.NoReaderException) { return null; }
    }

    internal static void AssertUnreadable(string read)
    {
        string digits = new([.. read.Where(char.IsDigit)]);
        Assert.False(digits.Contains("4417") || digits.Contains("2290") || digits.Length >= 3, $"Read through the blur: \"{read}\"");
    }

    [Theory]
    [InlineData(14, 1f)]
    [InlineData(24, 1f)]
    [InlineData(48, 1f)]
    [InlineData(24, 1.5f)]
    [InlineData(48, 1.5f)]
    [InlineData(96, 1.5f)]
    [InlineData(48, 1.75f)]
    [InlineData(48, 2f)]
    [InlineData(96, 2f)]
    public async Task Text_under_a_cover_blurred_on_the_processor_cannot_be_read(int size, float scale)
    {
        using Bitmap picture = Text(size);
        string? plain = await Read(picture);
        if (plain is null) { Skipped.Because("Windows has no text recognition here."); return; }
        Assert.Contains("4417", plain.Replace(" ", ""));
        CoverBlur.Blur(picture, [new Rectangle(Point.Empty, picture.Size)], scale, CoverLook.Default);
        AssertUnreadable(await Read(picture) ?? "");
    }

    [Fact]
    public void Only_the_covered_part_changes()
    {
        using Bitmap picture = Text(24);
        using Bitmap before = (Bitmap)picture.Clone();
        var cover = new Rectangle(40, 20, 60, 30);
        CoverBlur.Blur(picture, [cover], 1, CoverLook.Default);
        int changed = 0;
        for (int y = 0; y < picture.Height; y++)
            for (int x = 0; x < picture.Width; x++)
            {
                bool same = picture.GetPixel(x, y) == before.GetPixel(x, y);
                if (!cover.Contains(x, y)) Assert.True(same, $"({x},{y}) outside the cover changed");
                else if (!same) changed++;
            }
        Assert.True(changed > cover.Width * cover.Height / 4);
    }

    // 18 Dec 2026, owner: the blur's strength (no lowest limit) and a tint are set in Settings → Effects.
    [Fact]
    public void A_weaker_blur_keeps_more_of_the_picture_and_a_full_tint_is_its_colour()
    {
        using Bitmap plain = Text(48);
        double Changed(CoverLook look)
        {
            using var picture = (Bitmap)plain.Clone();
            CoverBlur.Blur(picture, [new Rectangle(Point.Empty, picture.Size)], 1, look);
            double total = 0;
            for (int y = 0; y < picture.Height; y += 2)
                for (int x = 0; x < picture.Width; x += 2)
                    total += Math.Abs(picture.GetPixel(x, y).R - plain.GetPixel(x, y).R);
            return total;
        }
        double light = Changed(CoverLook.Default with { StrengthPercent = 0 }), usual = Changed(CoverLook.Default),
            heavy = Changed(CoverLook.Default with { StrengthPercent = 100 });
        Assert.True(light < usual && usual < heavy, $"{light} {usual} {heavy}");

        using var tinted = (Bitmap)plain.Clone();
        CoverBlur.Blur(tinted, [new Rectangle(Point.Empty, tinted.Size)], 1, new CoverLook(60, Color.FromArgb(20, 120, 220), 100));
        Assert.Equal(Color.FromArgb(255, 20, 120, 220), tinted.GetPixel(tinted.Width / 2, tinted.Height / 2));
        using var half = (Bitmap)plain.Clone();
        CoverBlur.Blur(half, [new Rectangle(0, 0, 10, 10)], 1, new CoverLook(60, Color.Black, 50));
        Assert.InRange(half.GetPixel(2, 2).R, 120, 135); // White page, half black.
    }

    [Fact]
    public void The_blur_s_settings_are_kept_in_range()
    {
        EffectPreferences read = AppSettings.Parse("""
            {"Effects":{"CoverStrengthPercent":250,"CoverTintHex":"blue","CoverTintPercent":-4}}
            """).Effects;
        Assert.Equal(new CoverLook(100, Color.FromArgb(255, 0, 0, 0), 0), read.Cover);
        Assert.Equal("#000000", read.CoverTintHex);
        Assert.Equal(CoverLook.Default, new AppSettings().Effects.Cover);
        Assert.Equal(16f, CoverLook.Default.Step(1), 3);
        Assert.Equal(2f, (CoverLook.Default with { StrengthPercent = 0 }).Step(1), 3);
        Assert.Equal(96f, (CoverLook.Default with { StrengthPercent = 100 }).Step(1.5f), 3);
    }
}
