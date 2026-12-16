using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace WinScreen.Pip;

// Text in a picture, read by Windows' own text recognition, in the person's languages.
internal static class PictureText
{
    internal sealed class NoReaderException() : Exception("No text recognition for the person's languages.");

    // Empty when there's no text. Throws NoReaderException when Windows has no recognizer for the person's languages.
    internal static async Task<string> Read(Bitmap picture)
    {
        OcrEngine[] engines = Engines();
        if (engines.Length == 0) throw new NoReaderException();
        // Text drawn up to the picture's edges, as a careful drag around it leaves it, is not read at all.
        using Bitmap spaced = Spaced(picture);
        // Enlarged by the picture's own size, as before the border.
        double scale = Scale(picture.Size, (int)OcrEngine.MaxImageDimension, spaced.Size);
        string best = await ReadAll(engines[0], spaced, scale).ConfigureAwait(false);
        // Chinese or Japanese is read only by its own recognizer, and the first of the person's languages may be another.
        foreach (OcrEngine other in engines.Skip(1))
        {
            string read = await ReadAll(other, spaced, scale).ConfigureAwait(false);
            if (read.Count(WrittenTogether) > Math.Max(1, best.Count(WrittenTogether))) best = read;
        }
        return best;
    }

    private static async Task<string> ReadAll(OcrEngine engine, Bitmap picture, double scale)
    {
        string plain = await ReadWith(engine, picture, contrast: false, scale).ConfigureAwait(false);
        if (Letters(plain) >= 3) return plain;
        // A busy background, such as a video behind Glass: grey and steeper contrast find more.
        string steep = await ReadWith(engine, picture, contrast: true, scale).ConfigureAwait(false);
        return Letters(steep) > Letters(plain) ? steep : plain;
    }

    // One for each of the person's languages Windows can read, the first first; else English.
    private static OcrEngine[] Engines()
    {
        var engines = new List<OcrEngine>();
        if (OcrEngine.TryCreateFromUserProfileLanguages() is { } first) engines.Add(first);
        foreach (string tag in global::Windows.System.UserProfile.GlobalizationPreferences.Languages)
        {
            var language = new global::Windows.Globalization.Language(tag);
            if (!OcrEngine.IsLanguageSupported(language) || engines.Any(engine => SameScript(engine.RecognizerLanguage, language))) continue;
            if (OcrEngine.TryCreateFromLanguage(language) is { } engine) engines.Add(engine);
        }
        if (engines.Count == 0 && OcrEngine.TryCreateFromLanguage(new global::Windows.Globalization.Language("en-US")) is { } english)
            engines.Add(english);
        return [.. engines];
    }

    private static bool SameScript(global::Windows.Globalization.Language one, global::Windows.Globalization.Language other) =>
        one.LanguageTag.Equals(other.LanguageTag, StringComparison.OrdinalIgnoreCase) || one.Script == other.Script && one.Script != "Latn";

    private static int Letters(string text) => text.Count(char.IsLetterOrDigit);

    // The picture with a border of its own background colour around it.
    internal static Bitmap Spaced(Bitmap picture)
    {
        const int border = 16;
        var spaced = new Bitmap(picture.Width + border * 2, picture.Height + border * 2, PixelFormat.Format32bppArgb);
        using Graphics graphics = Graphics.FromImage(spaced);
        graphics.Clear(EdgeColor(picture));
        graphics.DrawImage(picture, new Rectangle(border, border, picture.Width, picture.Height), 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel);
        return spaced;
    }

    // The colour most of the picture's edge has, to the nearest few steps.
    internal static Color EdgeColor(Bitmap picture)
    {
        var counts = new Dictionary<int, (int Count, Color Color)>();
        void Count(int x, int y)
        {
            Color color = picture.GetPixel(x, y);
            int key = color.R >> 3 << 10 | color.G >> 3 << 5 | color.B >> 3;
            counts[key] = (counts.GetValueOrDefault(key).Count + 1, Color.FromArgb(255, color));
        }
        int stepX = Math.Max(1, picture.Width / 200), stepY = Math.Max(1, picture.Height / 200);
        for (int x = 0; x < picture.Width; x += stepX) { Count(x, 0); Count(x, picture.Height - 1); }
        for (int y = 0; y < picture.Height; y += stepY) { Count(0, y); Count(picture.Width - 1, y); }
        return counts.Count == 0 ? Color.White : counts.Values.MaxBy(entry => entry.Count).Color;
    }

    private static async Task<string> ReadWith(OcrEngine engine, Bitmap picture, bool contrast, double scale)
    {
        using SoftwareBitmap bitmap = Prepared(picture, contrast, scale);
        OcrResult result = await engine.RecognizeAsync(bitmap);
        return Joined(result.Lines.Select(line => line.Words.Select(word => word.Text)));
    }

    // Small text reads better larger: a picture under 1200 pixels across, twice. Never past what the recognizer takes,
    // for what it is given (read).
    internal static double Scale(Size picture, int most, Size read) =>
        Math.Min(Math.Max(picture.Width, picture.Height) < 1200 ? 2 : 1, most / (double)Math.Max(read.Width, read.Height));

    internal static Size ReadingSize(Size picture, int most) => Scaled(picture, Scale(picture, most, picture));

    private static Size Scaled(Size picture, double scale) =>
        new(Math.Max(1, (int)(picture.Width * scale)), Math.Max(1, (int)(picture.Height * scale)));

    private static SoftwareBitmap Prepared(Bitmap picture, bool contrast, double scale)
    {
        Size size = Scaled(picture.Size, scale);
        using var ready = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using (Graphics graphics = Graphics.FromImage(ready))
        {
            graphics.Clear(Color.White);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using var look = new ImageAttributes();
            if (contrast)
            {
                const float k = 1.8f, grey = k / 3;
                look.SetColorMatrix(new ColorMatrix(
                [
                    [grey, grey, grey, 0, 0], [grey, grey, grey, 0, 0], [grey, grey, grey, 0, 0], [0, 0, 0, 1, 0],
                    [-0.4f, -0.4f, -0.4f, 0, 1],
                ]));
            }
            look.SetWrapMode(WrapMode.TileFlipXY);
            graphics.DrawImage(picture, new Rectangle(Point.Empty, size), 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel, look);
        }
        BitmapData bits = ready.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var bytes = new byte[size.Width * 4 * size.Height];
            for (int y = 0; y < size.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(bits.Scan0 + y * bits.Stride, bytes, y * size.Width * 4, size.Width * 4);
            return SoftwareBitmap.CreateCopyFromBuffer(CryptographicBuffer.CreateFromByteArray(bytes), BitmapPixelFormat.Bgra8,
                size.Width, size.Height, BitmapAlphaMode.Premultiplied);
        }
        finally { ready.UnlockBits(bits); }
    }

    // Words with a space between them, except between Chinese or Japanese characters, which are written without.
    internal static string Joined(IEnumerable<IEnumerable<string>> lines)
    {
        var text = new StringBuilder();
        foreach (IEnumerable<string> line in lines)
        {
            if (text.Length > 0) text.AppendLine();
            string? before = null;
            foreach (string word in line)
            {
                if (word.Length == 0) continue;
                if (before is not null && !(WrittenTogether(before[^1]) && WrittenTogether(word[0]))) text.Append(' ');
                text.Append(word);
                before = word;
            }
        }
        return text.ToString();
    }

    private static bool WrittenTogether(char letter) =>
        letter is >= '⺀' and <= '鿿' or >= '豈' and <= '﫿' or >= '＀' and <= '￯';
}
