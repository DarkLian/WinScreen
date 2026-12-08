namespace WinScreen.Pip;

// Tells once when a view's picture changes, or when it has stopped changing for a while. The capture's worker hands
// in a small copy of what the view shows twice a second, three levels a cell (blue, green, red: blue turning to red
// can keep its brightness); a cell counts as changed past a few levels in any of them, and the
// picture only with enough cells: a blinking caret or the pointer doesn't count. A picture that can't change for
// now (its window minimized, the view frozen) is never taken as still.
internal sealed class ChangeAlert
{
    internal enum Kind { Changes, StopsChanging }

    internal const int Period = 500, SampleSide = 64, CellLevels = 12, LeastCells = 5;
    internal const double CellShare = 0.002;

    private byte[]? _baseline;
    private Size _size;
    private int _shape;
    private long _changedAt;
    private bool _sawChange, _fired;
    private int _changedRuns;

    internal ChangeAlert(Kind kind, int quietSeconds = 0)
    {
        What = kind;
        QuietSeconds = kind == Kind.StopsChanging ? Math.Max(1, quietSeconds) : 0;
    }

    internal Kind What { get; }
    internal int QuietSeconds { get; }

    // Raised once, on the capture's worker.
    internal event Action<ChangeAlert>? Fired;

    // The small copy's size for a picture of this size: its long side SampleSide cells.
    internal static Size SampleSize(Size shown)
    {
        if (shown.Width <= 0 || shown.Height <= 0) return Size.Empty;
        return shown.Width >= shown.Height
            ? new Size(SampleSide, Math.Max(1, (int)Math.Round(SampleSide * shown.Height / (double)shown.Width)))
            : new Size(Math.Max(1, (int)Math.Round(SampleSide * shown.Width / (double)shown.Height)), SampleSide);
    }

    internal void Sampled(byte[] levels, Size size, bool paused, int shape = 0)
    {
        if (Feed(levels, size, Environment.TickCount64, paused, shape)) Fired?.Invoke(this);
    }

    // What part of the window a sample shows, and what covers it: the view's own pan, zoom, crop, areas and covers.
    internal static int ShapeOf(Rectangle crop, Rectangle[] areas, Rectangle[] covers)
    {
        var shape = new HashCode();
        shape.Add(crop);
        foreach (Rectangle area in areas) shape.Add(area);
        shape.Add(areas.Length);
        foreach (Rectangle cover in covers) shape.Add(cover);
        shape.Add(covers.Length);
        return shape.ToHashCode();
    }

    // True the one time it fires. now is in milliseconds. shape: ShapeOf the sample. A new shape is the person changing
    // the view, not the window changing: the alert is about the window. That sample is the baseline, and the quiet time
    // goes on.
    internal bool Feed(byte[] levels, Size size, long now, bool paused, int shape = 0)
    {
        if (_fired) return false;
        if (paused)
        {
            _changedAt = now;
            _changedRuns = 0;
            return false;
        }
        if (_baseline is not null && shape != _shape)
        {
            _baseline = levels;
            _size = size;
            _shape = shape;
            _changedRuns = 0;
            return false;
        }
        if (_baseline is null || size != _size || levels.Length != _baseline.Length)
        {
            _baseline = levels;
            _size = size;
            _shape = shape;
            _changedAt = now;
            _changedRuns = 0;
            return false;
        }
        bool differs = Differs(_baseline, levels);
        if (What == Kind.Changes)
        {
            // Twice in a row: a flicker that goes again isn't a change.
            _changedRuns = differs ? _changedRuns + 1 : 0;
            return _fired = _changedRuns >= 2;
        }
        if (differs)
        {
            _baseline = levels;
            _changedAt = now;
            _sawChange = true;
            return false;
        }
        return _fired = _sawChange && now - _changedAt >= QuietSeconds * 1000L;
    }

    internal static bool Differs(byte[] before, byte[] after)
    {
        int cells = Math.Min(before.Length, after.Length) / 3;
        int changed = 0, needed = Math.Max(LeastCells, (int)Math.Ceiling(cells * CellShare));
        for (int i = 0; i < cells * 3; i += 3)
            if ((Math.Abs(before[i] - after[i]) > CellLevels || Math.Abs(before[i + 1] - after[i + 1]) > CellLevels ||
                 Math.Abs(before[i + 2] - after[i + 2]) > CellLevels) && ++changed >= needed) return true;
        return false;
    }
}
