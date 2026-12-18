namespace WinScreen.Settings;

// How every cover blurs (views, windows, the screen, the privacy screen, pictures): its strength, the pixels one step of
// the blur spans at 100% scaling (2 at 0%, 16 at the default 60%, 64 at 100%), and a colour mixed in.
public readonly record struct CoverLook(int StrengthPercent, Color Tint, int TintPercent)
{
    internal const int DefaultStrength = 60;

    public static CoverLook Default => new(DefaultStrength, Color.FromArgb(0, 0, 0), 0);

    // scale is the display's DPI over 96.
    internal float Step(float scale) => MathF.Pow(2, 1 + 5 * Math.Clamp(StrengthPercent, 0, 100) / 100f) * Math.Max(0.5f, scale);

    internal float TintAmount => Math.Clamp(TintPercent, 0, 100) / 100f;
}

// The blur on the processor, for pictures made without the graphics card and Settings' preview. pixels are 32-bit
// BGRA rows (0xAARRGGBB), stride in pixels; only part changes, read with a margin around it, and comes out solid.
internal static class CoverPixels
{
    internal static void Blur(int[] pixels, int width, int height, int stride, Rectangle part, float scale, CoverLook look)
    {
        var whole = new Rectangle(0, 0, width, height);
        Rectangle area = Rectangle.Intersect(part, whole);
        if (area.Width <= 0 || area.Height <= 0) return;
        int step = Math.Max(1, (int)MathF.Round(look.Step(scale)));
        Rectangle read = Rectangle.Intersect(Rectangle.Inflate(area, step * 2, step * 2), whole);
        int smallWidth = (read.Width + step - 1) / step, smallHeight = (read.Height + step - 1) / step;
        float[] r = new float[smallWidth * smallHeight], g = new float[r.Length], b = new float[r.Length];
        for (int sy = 0; sy < smallHeight; sy++)
            for (int sx = 0; sx < smallWidth; sx++)
            {
                int left = read.X + sx * step, top = read.Y + sy * step;
                int right = Math.Min(left + step, read.Right), bottom = Math.Min(top + step, read.Bottom);
                float rs = 0, gs = 0, bs = 0;
                for (int y = top; y < bottom; y++)
                    for (int x = left; x < right; x++)
                    {
                        int c = pixels[y * stride + x];
                        rs += c >> 16 & 0xFF; gs += c >> 8 & 0xFF; bs += c & 0xFF;
                    }
                float count = (right - left) * (bottom - top);
                int at = sy * smallWidth + sx;
                (r[at], g[at], b[at]) = (rs / count, gs / count, bs / count);
            }
        Smooth(r, smallWidth, smallHeight);
        Smooth(g, smallWidth, smallHeight);
        Smooth(b, smallWidth, smallHeight);
        float amount = look.TintAmount;
        float tr = look.Tint.R * amount, tg = look.Tint.G * amount, tb = look.Tint.B * amount, keep = 1 - amount;
        for (int y = area.Top; y < area.Bottom; y++)
        {
            float fy = Math.Clamp((y - read.Y + 0.5f) / step - 0.5f, 0, smallHeight - 1);
            int y0 = (int)fy, y1 = Math.Min(y0 + 1, smallHeight - 1);
            float wy = fy - y0;
            for (int x = area.Left; x < area.Right; x++)
            {
                float fx = Math.Clamp((x - read.X + 0.5f) / step - 0.5f, 0, smallWidth - 1);
                int x0 = (int)fx, x1 = Math.Min(x0 + 1, smallWidth - 1);
                float wx = fx - x0;
                float Mix(float[] c) =>
                    (c[y0 * smallWidth + x0] * (1 - wx) + c[y0 * smallWidth + x1] * wx) * (1 - wy) +
                    (c[y1 * smallWidth + x0] * (1 - wx) + c[y1 * smallWidth + x1] * wx) * wy;
                int red = (int)(Mix(r) * keep + tr + 0.5f), green = (int)(Mix(g) * keep + tg + 0.5f), blue = (int)(Mix(b) * keep + tb + 0.5f);
                pixels[y * stride + x] = unchecked((int)0xFF000000) | Math.Min(255, red) << 16 | Math.Min(255, green) << 8 | Math.Min(255, blue);
            }
        }
    }

    // A 5 by 5 tent over the small picture, as the graphics card's blur takes five steps across: one step alone leaves
    // word shapes.
    private static void Smooth(float[] channel, int width, int height)
    {
        float[] result = new float[channel.Length];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float sum = 0, total = 0;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        float w = (3 - Math.Abs(dx)) * (3 - Math.Abs(dy));
                        sum += channel[Math.Clamp(y + dy, 0, height - 1) * width + Math.Clamp(x + dx, 0, width - 1)] * w;
                        total += w;
                    }
                result[y * width + x] = sum / total;
            }
        Array.Copy(result, channel, channel.Length);
    }
}
