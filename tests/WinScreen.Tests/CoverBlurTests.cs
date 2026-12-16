using System.Drawing.Drawing2D;
using System.Drawing.Text;
using WinScreen.Pip;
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
    [InlineData(48, 2f)]
    [InlineData(96, 2f)]
    public async Task Text_under_a_cover_blurred_on_the_processor_cannot_be_read(int size, float scale)
    {
        using Bitmap picture = Text(size);
        string? plain = await Read(picture);
        if (plain is null) { Skipped.Because("Windows has no text recognition here."); return; }
        Assert.Contains("4417", plain.Replace(" ", ""));
        CoverBlur.Blur(picture, [new Rectangle(Point.Empty, picture.Size)], scale);
        AssertUnreadable(await Read(picture) ?? "");
    }

    [Fact]
    public void Only_the_covered_part_changes()
    {
        using Bitmap picture = Text(24);
        using Bitmap before = (Bitmap)picture.Clone();
        var cover = new Rectangle(40, 20, 60, 30);
        CoverBlur.Blur(picture, [cover]);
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
}
