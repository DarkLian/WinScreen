using System.Drawing.Text;
using WinScreen.Pip;
using Xunit;

namespace WinScreen.Tests;

// Copy text reads what a drag picked out of a view. A careful drag ends at the text's own edges, and Windows' text
// recognition read nothing at all from such a picture of ordinary 11-13 px window text (17 Dec 2026, every line of the
// set below, light and dark); with room around it, nearly all.
public sealed class PictureTextTests
{
    private static readonly string[] Lines = ["Invoice 4471 is due on 12 March", "Settings", "Meeting moved to 3:30 PM tomorrow"];

    [Theory]
    [InlineData(12f, false)]
    [InlineData(12f, true)]
    [InlineData(13f, false)]
    public async Task Text_picked_out_up_to_its_edges_is_read(float size, bool dark)
    {
        int read = 0;
        foreach (string line in Lines)
        {
            using Bitmap picture = Drawn(line, size, dark);
            string text;
            try { text = await PictureText.Read(picture); }
            catch (PictureText.NoReaderException) { return; } // No recognizer on this PC for its languages.
            if (Plain(text) == Plain(line)) read++;
        }
        Assert.True(read >= Lines.Length - 1, $"{read} of {Lines.Length} lines read");
    }

    [Fact]
    public void The_room_around_a_picture_is_its_background()
    {
        using Bitmap picture = Drawn("Settings", 12, dark: true);
        using Bitmap spaced = PictureText.Spaced(picture);
        Assert.True(spaced.Width >= picture.Width + 24 && spaced.Height >= picture.Height + 24);
        Assert.Equal(Color.FromArgb(32, 32, 32).ToArgb(), spaced.GetPixel(1, 1).ToArgb());
        // The border doesn't cost a picture its enlargement.
        Assert.Equal(2, PictureText.Scale(new Size(1180, 600), 10000, new Size(1212, 632)));
    }

    private static string Plain(string text) => new([.. text.Where(letter => !char.IsWhiteSpace(letter))]);

    // Only the text's own box, as a careful drag picks it.
    private static Bitmap Drawn(string text, float size, bool dark)
    {
        using var font = new Font("Segoe UI", size, GraphicsUnit.Pixel);
        Size measured = TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding);
        var picture = new Bitmap(measured.Width, measured.Height);
        using Graphics graphics = Graphics.FromImage(picture);
        Color back = dark ? Color.FromArgb(32, 32, 32) : Color.White, fore = dark ? Color.FromArgb(230, 230, 230) : Color.FromArgb(20, 20, 20);
        graphics.Clear(back);
        graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        TextRenderer.DrawText(graphics, text, font, Point.Empty, fore, back, TextFormatFlags.NoPadding);
        return picture;
    }
}
