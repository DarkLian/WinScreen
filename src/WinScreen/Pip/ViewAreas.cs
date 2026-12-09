namespace WinScreen.Pip;

// Several parts of one window in one view, side by side at the same scale: in a row or a column, whichever is closer
// to square, each centered across, a small gap between.
internal static class ViewAreas
{
    internal const int Most = Settings.PipPreset.MostAreas, Gap = 8;

    // In source pixels: the whole picture's size and each part's place in it.
    internal static (Size Whole, Rectangle[] Places) Layout(IReadOnlyList<Size> sizes)
    {
        if (sizes.Count == 0) return (Size.Empty, []);
        (Size row, Rectangle[] across) = Line(sizes, across: true);
        (Size column, Rectangle[] down) = Line(sizes, across: false);
        return Squareness(row) <= Squareness(column) ? (row, across) : (column, down);
    }

    private static double Squareness(Size size) =>
        size.Width <= 0 || size.Height <= 0 ? double.MaxValue : Math.Max(size.Width / (double)size.Height, size.Height / (double)size.Width);

    private static (Size, Rectangle[]) Line(IReadOnlyList<Size> sizes, bool across)
    {
        int along = sizes.Sum(size => across ? size.Width : size.Height) + Gap * (sizes.Count - 1);
        int thick = sizes.Max(size => across ? size.Height : size.Width);
        var places = new Rectangle[sizes.Count];
        int at = 0;
        for (int i = 0; i < sizes.Count; i++)
        {
            Size size = sizes[i];
            places[i] = across
                ? new Rectangle(at, (thick - size.Height) / 2, size.Width, size.Height)
                : new Rectangle((thick - size.Width) / 2, at, size.Width, size.Height);
            at += (across ? size.Width : size.Height) + Gap;
        }
        return (across ? new Size(along, thick) : new Size(thick, along), places);
    }

    // Each part's place in pixels of a destination the whole picture is fitted into, kept to its shape.
    internal static Rectangle[] Places(IReadOnlyList<Size> sizes, Rectangle destination)
    {
        (Size whole, Rectangle[] places) = Layout(sizes);
        if (whole.Width <= 0 || whole.Height <= 0 || destination.Width <= 0 || destination.Height <= 0) return [];
        double scale = Math.Min(destination.Width / (double)whole.Width, destination.Height / (double)whole.Height);
        double left = destination.X + (destination.Width - whole.Width * scale) / 2, top = destination.Y + (destination.Height - whole.Height * scale) / 2;
        return [.. places.Select(place =>
        {
            int x = (int)Math.Round(left + place.X * scale), y = (int)Math.Round(top + place.Y * scale);
            return Rectangle.FromLTRB(x, y, Math.Max(x + 1, (int)Math.Round(left + place.Right * scale)),
                Math.Max(y + 1, (int)Math.Round(top + place.Bottom * scale)));
        })];
    }

    // The parts of a picture taken from the view, side by side as the view shows them, black between.
    internal static Bitmap Compose(IReadOnlyList<Bitmap> parts)
    {
        (Size whole, Rectangle[] places) = Layout([.. parts.Select(part => part.Size)]);
        var picture = new Bitmap(Math.Max(1, whole.Width), Math.Max(1, whole.Height), System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using Graphics g = Graphics.FromImage(picture);
        g.Clear(Color.Black);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
        for (int i = 0; i < parts.Count; i++) g.DrawImage(parts[i], places[i]);
        return picture;
    }
}
