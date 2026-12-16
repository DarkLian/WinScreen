using System.Drawing.Imaging;
using System.Numerics;

namespace WinScreen.Pip;

// How the view draws its picture's colours: brightness and contrast from -100 to 100, and Dark, which turns a light
// page dark and keeps colours as they are, at the levels Dark mode has for the window's app. The window itself never
// changes.
internal readonly record struct ViewLook(int Brightness = 0, int Contrast = 0, bool Dark = false, float DarkPage = ViewLook.PageLevel,
    float DarkText = 1, float DarkColors = 0)
{
    internal const float PageLevel = 25f / 255;

    internal const int Most = Settings.PipPreset.MostLook;

    internal bool IsPlain => Brightness == 0 && Contrast == 0 && !Dark;

    internal ViewLook Validated() => new(Math.Clamp(Brightness, -Most, Most), Math.Clamp(Contrast, -Most, Most), Dark,
        Math.Clamp(DarkPage, 0, 1), Math.Clamp(DarkText, 0, 1), Math.Clamp(DarkColors, 0, 1));

    // The shader's look: brightness and contrast as -1 to 1, Dark as 1.
    internal Vector4 ForShader => new(Brightness / (float)Most, Contrast / (float)Most, Dark ? 1 : 0, 0);

    internal Vector4 DarkForShader => new(DarkPage, DarkText, DarkColors, 0);

    // As PipShaders' Looked, for pictures taken from the view.
    internal Vector3 Apply(Vector3 c) => Apply(c, c);

    // across: the five pixels across it, where the picture is the window's at 1:1 (as the view reads them there).
    internal Vector3 Apply(Vector3 c, Vector3 across)
    {
        if (Dark) c = Darkened(c, across, DarkPage, DarkText, DarkColors);
        if (Brightness != 0)
        {
            float power = MathF.Pow(2, -1.5f * Brightness / Most);
            c = new Vector3(MathF.Pow(Math.Clamp(c.X, 0, 1), power), MathF.Pow(Math.Clamp(c.Y, 0, 1), power), MathF.Pow(Math.Clamp(c.Z, 0, 1), power));
        }
        if (Contrast != 0)
        {
            float factor = Contrast >= 0 ? 1 + 2f * Contrast / Most : 1 + (float)Contrast / Most;
            c = Vector3.Clamp((c - new Vector3(0.5f)) * factor + new Vector3(0.5f), Vector3.Zero, Vector3.One);
        }
        return c;
    }

    private static readonly Vector3 Weights = new(0.3f, 0.59f, 0.11f);

    // ContentShaders' Darkened, with the pixel's own colour standing for its neighbours.
    internal static Vector3 Darkened(Vector3 c, float page, float top, float keep) => Darkened(c, c, page, top, keep);

    internal static Vector3 Darkened(Vector3 c, Vector3 across, float page, float top, float keep)
    {
        Vector3 hue = across - new Vector3(Vector3.Dot(across, Weights));
        float light = Vector3.Dot(c, Weights);
        float coloured = SmoothStep(0.04f, 0.12f, hue.Length());
        Vector3 turned = Vector3.Clamp(Vector3.Lerp(Vector3.One - c + 2 * hue, c + new Vector3(1 - 2 * light), coloured), Vector3.Zero, Vector3.One);
        float vivid = SmoothStep(0.10f, 0.30f, hue.Length());
        Vector3 kept = Vector3.Clamp(c * MathF.Max(1, 0.45f / MathF.Max(light, 0.02f)), Vector3.Zero, Vector3.One);
        return Vector3.Lerp(new Vector3(page) + turned * (top - page), kept, keep * vivid);
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // In place; a plain look leaves the picture alone.
    internal unsafe void ApplyTo(Bitmap picture)
    {
        if (IsPlain) return;
        BitmapData bits = picture.LockBits(new Rectangle(Point.Empty, picture.Size), ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
        try
        {
            ViewLook look = this;
            Parallel.For(0, picture.Height, y =>
            {
                byte* row = (byte*)bits.Scan0 + (long)y * bits.Stride;
                // Read before any is changed: each pixel's Dark looks at the two either side.
                var before = new Vector3[bits.Width];
                for (int x = 0; x < bits.Width; x++) before[x] = new Vector3(row[x * 4 + 2], row[x * 4 + 1], row[x * 4]) / 255f;
                for (int x = 0; x < bits.Width; x++, row += 4)
                {
                    Vector3 across = Vector3.Zero;
                    for (int k = -2; k <= 2; k++) across += before[Math.Clamp(x + k, 0, bits.Width - 1)];
                    Vector3 c = look.Apply(before[x], across / 5) * 255f + new Vector3(0.5f);
                    row[2] = (byte)c.X;
                    row[1] = (byte)c.Y;
                    row[0] = (byte)c.Z;
                }
            });
        }
        finally { picture.UnlockBits(bits); }
    }
}
