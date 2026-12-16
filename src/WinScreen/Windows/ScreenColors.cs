using WinScreen.Localization;
using WinScreen.Native;

namespace WinScreen.Windows;

public static class ScreenColors
{
    private const int Step = 8;

    internal static double Brightness(Color color) =>
        (.2126 * color.R + .7152 * color.G + .0722 * color.B) / 255;

    public static Color MostCommon(Rectangle area)
    {
        try
        {
            using var bitmap = new Bitmap(area.Width, area.Height);
            using (Graphics graphics = Graphics.FromImage(bitmap))
                graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
            return Commonest(bitmap, new Rectangle(Point.Empty, area.Size));
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.ExternalException or ArgumentException
                                      or InvalidOperationException)
        {
            throw new WindowOperationException(
                string.Format(UiText.T("errors.glass.sampleFailed"), e.Message));
        }
    }

    // The window's own pixels inside its frame, whatever covers it and without the screen around its invisible edges;
    // from the screen where Windows can't draw the window by itself (its picture comes back blank).
    public static Color MostCommonOf(nint window)
    {
        if (!WindowInfo.TryGetFrameBounds(window, out Rectangle frame, out Rectangle whole))
            throw new WindowOperationException(string.Format(UiText.T("errors.glass.sampleFailed"), ""));
        if (whole.Width > 0 && whole.Height > 0 && (long)whole.Width * whole.Height <= 67_108_864)
        {
            using var picture = new Bitmap(whole.Width, whole.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            bool drawn;
            using (Graphics graphics = Graphics.FromImage(picture))
            {
                nint context = graphics.GetHdc();
                try { drawn = User32.PrintWindow(window, context, PrintFullContent); }
                finally { graphics.ReleaseHdc(context); }
            }
            var inside = Rectangle.Intersect(new Rectangle(frame.X - whole.X, frame.Y - whole.Y, frame.Width, frame.Height), new Rectangle(Point.Empty, picture.Size));
            if (drawn && !inside.IsEmpty && !Plain(picture, inside)) return Commonest(picture, inside);
        }
        return MostCommon(frame);
    }

    private const uint PrintFullContent = 2;

    // One colour everywhere a sparse grid looks: what a window that can't be printed gives.
    private static bool Plain(Bitmap picture, Rectangle area)
    {
        Color first = picture.GetPixel(area.Left, area.Top);
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                if (picture.GetPixel(area.Left + x * (area.Width - 1) / 7, area.Top + y * (area.Height - 1) / 7).ToArgb() != first.ToArgb())
                    return false;
        return true;
    }

    private static Color Commonest(Bitmap bitmap, Rectangle area)
    {
        var counts = new Dictionary<int, int>();
        System.Drawing.Imaging.BitmapData bits = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size),
            System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            unsafe
            {
                for (int y = area.Top; y < area.Bottom; y += Step)
                {
                    int* row = (int*)((byte*)bits.Scan0 + (long)y * bits.Stride);
                    for (int x = area.Left; x < area.Right; x += Step)
                    {
                        // Opaque, as the screen gives it: a printed window's alpha isn't kept.
                        int color = row[x] | unchecked((int)0xFF000000);
                        counts[color] = counts.GetValueOrDefault(color) + 1;
                    }
                }
            }
        }
        finally { bitmap.UnlockBits(bits); }

        return Color.FromArgb(counts.MaxBy(pair => pair.Value).Key);
    }
}
