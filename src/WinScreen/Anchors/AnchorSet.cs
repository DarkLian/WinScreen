using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Settings;

namespace WinScreen.Anchors;

internal enum AnchorKind { Manual, Automatic }

// Columns start below the top of the screen, where a maximized window keeps its close button.
internal sealed class AnchorSet : IDisposable
{
    private const int Margin = 16;
    private const int FirstTop = 120;
    private const int Gap = 8;
    private const int PreviewDelay = 600;

    private sealed class Entry(AnchorButton button, AnchorKind kind)
    {
        public AnchorButton Button { get; } = button;
        public AnchorKind Kind { get; set; } = kind;
        public bool Automatic => Kind == AnchorKind.Automatic;
    }

    private readonly AnchorHost _host;
    private readonly Dictionary<nint, Entry> _entries = [];
    private readonly HashSet<nint> _dismissed = [];  // Automatic ones the person removed: not again until their window was in sight.
    private readonly HashSet<nint> _offTaskbar = [];
    private readonly HashSet<nint> _keepsTaskbar = [];  // Refused to give up their taskbar button once; not asked again.
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 500 };
    private AnchorPreferences _preferences = new();
    private List<nint> _recency = [];
    private bool _hidden, _automaticPaused, _disposed;

    public AnchorSet(AnchorHost? host = null)
    {
        _host = host ?? new AnchorHost();
        _watch.Tick += (_, _) =>
        {
            DropClosedWindows();
            Restyle();
            FollowDesktops();
        };
    }

    public bool HasManual(nint window) => _entries.TryGetValue(window, out Entry? entry) && !entry.Automatic;

    public bool HasAny(nint window) => _entries.ContainsKey(window);

    internal IReadOnlyCollection<nint> Automatic => [.. _entries.Where(pair => pair.Value.Automatic).Select(pair => pair.Key)];

    internal IReadOnlyCollection<AnchorButton> Buttons => [.. _entries.Values.Select(entry => entry.Button)];

    internal AnchorButton? ButtonOf(nint window) => _entries.TryGetValue(window, out Entry? entry) ? entry.Button : null;

    public bool Hidden
    {
        get => _hidden;
        set
        {
            if (_hidden == value) return;
            _hidden = value;
            foreach (Entry entry in _entries.Values.Where(entry => !entry.Button.IsDisposed))
                entry.Button.Visible = ShowsNow(entry);
            SyncTaskbar();  // No taskbar button and no Anchor in sight would leave the window hard to find.
        }
    }

    internal void Configure(AnchorPreferences preferences)
    {
        _preferences = preferences.Validated();
        Restyle();
        SyncTaskbar();
    }

    // The Anchor command: adds one, keeps an automatic one, or removes one the person added.
    public bool Toggle(nint window)
    {
        if (!_entries.TryGetValue(window, out Entry? entry))
        {
            Add(window, AnchorKind.Manual);
            return true;
        }
        if (entry.Automatic) return Keep(window);
        Remove(window, byPerson: true);
        return false;
    }

    internal bool Keep(nint window)
    {
        if (!_entries.TryGetValue(window, out Entry? entry) || !entry.Automatic) return false;
        entry.Kind = AnchorKind.Manual;
        Restyle();
        SyncTaskbar();
        return true;
    }

    public void RemoveManual(nint window)
    {
        if (HasManual(window)) Remove(window, byPerson: true);
    }

    internal void SyncAutomatic(IReadOnlyList<nint> covered)
    {
        _dismissed.IntersectWith(covered);
        List<nint> wanted = covered.Where(window => !_dismissed.Contains(window) && !HasManualOrGone(window))
            .Take(_preferences.MaxAutomatic).ToList();
        foreach ((nint window, Entry entry) in _entries.ToArray())
            if (entry.Automatic && !wanted.Contains(window))
                Remove(window, byPerson: false, restyle: false);

        foreach (nint window in wanted.Where(window => !_entries.ContainsKey(window)))
        {
            try { Add(window, AnchorKind.Automatic, restyle: false); }
            catch (Windows.WindowOperationException caught) { Diagnostics.Log.Swallowed(caught); }
        }

        _recency = wanted;
        Restyle();
    }

    private bool HasManualOrGone(nint window) =>
        _entries.TryGetValue(window, out Entry? entry) && (!entry.Automatic || entry.Button.IsDisposed);

    // A pause only hides them: what the person removed or dragged must still hold after a game.
    internal void PauseAutomatic(bool paused)
    {
        if (_automaticPaused == paused) return;
        _automaticPaused = paused;
        foreach (Entry entry in _entries.Values.Where(entry => entry.Automatic && !entry.Button.IsDisposed))
            entry.Button.Visible = ShowsNow(entry);
    }

    private void Add(nint window, AnchorKind kind, bool restyle = true)
    {
        Rectangle area = Screen.FromHandle(window).WorkingArea;
        int dpi = Dpi.Of(window);
        var button = new AnchorButton(window, Dpi.Scale(_preferences.Size, dpi), _host.Show)
        {
            PreviewDelay = _preferences.HoverPreview ? PreviewDelay : 0,
        };
        button.Location = StartPosition(window, area, dpi);
        var entry = new Entry(button, kind);
        _entries[window] = entry;
        // Close is how the person removes it (its menu, a middle click, Alt+F4); the form disposes itself after.
        button.FormClosed += (_, _) => Remove(window, byPerson: true, only: button, dispose: false);
        _host.Created?.Invoke(button.Handle);
        Style(entry);
        if (ShowsNow(entry)) button.Show();
        _watch.Enabled = true;
        if (!restyle) return;
        Restyle();
        SyncTaskbar();
    }

    // The one way an Anchor goes. Dispose doesn't raise FormClosed, so nothing here may rely on that handler.
    private void Remove(nint window, bool byPerson, AnchorButton? only = null, bool restyle = true, bool dispose = true)
    {
        if (!_entries.TryGetValue(window, out Entry? entry) || only is not null && !ReferenceEquals(entry.Button, only)) return;
        _entries.Remove(window);
        if (byPerson && entry.Automatic) _dismissed.Add(window);
        if (dispose && !entry.Button.IsDisposed) entry.Button.Dispose();
        _watch.Enabled = _entries.Count > 0;
        if (_disposed) return;
        if (restyle) Restyle();
        SyncTaskbar();
    }

    public void RemoveAll()
    {
        foreach (nint window in _entries.Keys.ToArray())
            Remove(window, byPerson: false, restyle: false);
        SyncTaskbar();
    }

    public void Dispose()
    {
        if (_disposed) return;
        RemoveAll();
        _disposed = true;
        _watch.Dispose();
    }

    private void SyncTaskbar()
    {
        if (_host.SetOffTaskbar is not { } set) return;
        HashSet<nint> wanted = _preferences.OffTaskbar && !_hidden
            ? [.. _entries.Where(pair => !pair.Value.Automatic && !pair.Value.Button.IsDisposed && pair.Value.Button.TargetAlive).Select(pair => pair.Key)]
            : [];
        foreach (nint window in _offTaskbar.Except(wanted).ToArray())
        {
            _offTaskbar.Remove(window);
            try { set(window, false); }
            catch (Windows.WindowOperationException caught) { Diagnostics.Log.Swallowed(caught); }
        }
        if (_host.IsOffTaskbar is { } isOff) _offTaskbar.RemoveWhere(window => wanted.Contains(window) && !isOff(window));
        _keepsTaskbar.IntersectWith(wanted);
        foreach (nint window in wanted.Except(_offTaskbar).Except(_keepsTaskbar).ToArray())
        {
            try
            {
                set(window, true);
                _offTaskbar.Add(window);
            }
            catch (Windows.WindowOperationException) { _keepsTaskbar.Add(window); }
        }
    }

    private bool ShowsNow(Entry entry) =>
        !_hidden && !(entry.Automatic && _automaticPaused) &&
        (_preferences.EveryDesktop || Native.VirtualDesktops.OnCurrentDesktop(entry.Button.Target));

    private void FollowDesktops()
    {
        if (_hidden || _preferences.EveryDesktop) return;
        foreach (Entry entry in _entries.Values.ToArray())
        {
            if (entry.Button.IsDisposed) continue;
            bool show = ShowsNow(entry);
            if (entry.Button.Visible != show) entry.Button.Visible = show;
        }
    }

    private void Restyle()
    {
        foreach (Entry entry in _entries.Values.ToArray())
            Style(entry);
    }

    private string? TitleOf(AnchorButton anchor)
    {
        if (anchor.Program is not { } program || !_entries.Values.Any(other => !ReferenceEquals(other.Button, anchor) &&
                !other.Button.IsDisposed && string.Equals(other.Button.Program, program, StringComparison.OrdinalIgnoreCase)))
            return null;
        string title = Windows.WindowInfo.Title(anchor.Target).Trim();
        return title.Length == 0 ? null : AnchorTitles.Short(title, Path.GetFileNameWithoutExtension(program), Describe(program));
    }

    private readonly Dictionary<string, string> _descriptions = new(StringComparer.OrdinalIgnoreCase);

    private string Describe(string program)
    {
        if (_descriptions.TryGetValue(program, out string? known)) return known;
        string name = "";
        try { name = System.Diagnostics.FileVersionInfo.GetVersionInfo(program).FileDescription ?? ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Log.Swallowed(e); }
        return _descriptions[program] = name;
    }

    private void Style(Entry entry)
    {
        AnchorButton anchor = entry.Button;
        if (anchor.IsDisposed) return;
        anchor.PreviewDelay = _preferences.HoverPreview ? PreviewDelay : 0;
        int rank = entry.Automatic ? _recency.IndexOf(anchor.Target) : -1;
        (double size, double opacity) = rank >= 0 && _preferences.RecencyEmphasis
            ? AnchorEmphasis.For(rank, _recency.Count)
            : (1.0, 1.0);
        // The anchor's own screen: it can be moved to another one than its window's.
        int full = Dpi.Scale(_preferences.Size, Dpi.Of(anchor.Handle));
        anchor.Apply((int)Math.Round(full * size), opacity, _preferences.Style,
            _host.HasStandIn(anchor.Target), _preferences.AvoidContent, TitleOf(anchor));
    }

    // Anchors are left out of screen capture while this is on, so the check sees what's under them. One Windows keeps
    // in the capture (No background on Windows 10) is judged by what is round it, not by its own icon.
    internal void AvoidContent(Func<Rectangle, bool[,]> busyCells)
    {
        foreach (AnchorButton anchor in _entries.Values.Where(entry => entry.Automatic && !entry.Button.Placed).Select(entry => entry.Button).ToArray())
        {
            Rectangle area = Screen.FromRectangle(anchor.Bounds).WorkingArea;
            List<Rectangle> seen = [.. _entries.Values.Select(other => other.Button)
                .Where(other => !other.IsDisposed && other.Visible && !other.OutOfCapture).Select(other => other.Bounds)];
            bool[,] cells = seen.Count == 0 ? busyCells(area) : PipGeometry.ReadAround(busyCells(area), area, seen);
            if (PipGeometry.CalmerSpot(cells, area, anchor.Bounds) is not { } spot)
                continue;
            var moved = new Rectangle(spot, anchor.Size);
            if (!_entries.Values.Any(other => !ReferenceEquals(other.Button, anchor) && other.Button.Bounds.IntersectsWith(moved)))
                anchor.Location = spot;
        }
    }

    private Point StartPosition(nint window, Rectangle area, int dpi)
    {
        if (_preferences.Side == AnchorSide.NearWindow && NearWindow(window, area, dpi) is { } near)
            return near;
        return FreePosition(area, dpi);
    }

    private Point? NearWindow(nint window, Rectangle area, int dpi)
    {
        if (!User32.GetWindowRect(window, out Rect bounds))
            return null;
        int size = Dpi.Scale(_preferences.Size, dpi), gap = Dpi.Scale(Gap, dpi);
        return AnchorGeometry.NearWindow(Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom), size, gap, area,
            candidate => !_entries.Values.Any(entry => entry.Button.Bounds.IntersectsWith(candidate)));
    }

    private Point FreePosition(Rectangle area, int dpi)
    {
        int size = Dpi.Scale(_preferences.Size, dpi);
        int step = size + Dpi.Scale(Gap, dpi);
        int margin = Dpi.Scale(Margin, dpi);
        bool leftSide = _preferences.Side == AnchorSide.Left;
        int columns = Math.Max(1, (area.Width - margin) / step);
        for (int column = 0; column < columns; column++)
        {
            int left = leftSide ? area.Left + margin + column * step : area.Right - size - margin - column * step;
            for (int top = area.Top + Dpi.Scale(FirstTop, dpi); top + size <= area.Bottom; top += step)
            {
                var candidate = new Rectangle(left, top, size, size);
                if (!_entries.Values.Any(entry => entry.Button.Bounds.IntersectsWith(candidate))) return candidate.Location;
            }
        }

        return new Point(Math.Max(area.Left, area.Right - size), Math.Max(area.Top, area.Bottom - size));
    }

    private void DropClosedWindows()
    {
        foreach ((nint window, Entry entry) in _entries.ToArray())
            if (entry.Button.IsDisposed || !entry.Button.TargetAlive)
                Remove(window, byPerson: false, restyle: false);

        _offTaskbar.RemoveWhere(window => !_entries.ContainsKey(window) && !User32.IsWindow(window));
        SyncTaskbar();
    }
}

internal static class AnchorTitles
{
    public static string Short(string title, params string[] program)
    {
        foreach (string separator in new[] { " - ", " \u2014 ", " \u2013 ", " | " })
        {
            int at = title.LastIndexOf(separator, StringComparison.Ordinal);
            if (at > 0 && LooksLikeProgram(title[(at + separator.Length)..], program))
                return title[..at].Trim();
        }
        return title;
    }

    private static bool LooksLikeProgram(string tail, string[] names)
    {
        static string Plain(string text) => new([.. text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);
        string a = Plain(tail);
        return a.Length > 0 && names.Select(Plain).Any(b => b.Length > 0 && (a.Contains(b) || b.Contains(a)));
    }
}

internal static class AnchorGeometry
{
    public static Point? NearWindow(Rectangle window, int size, int gap, Rectangle area, Func<Rectangle, bool> isFree)
    {
        int left = window.Right + gap;
        if (left + size > area.Right)
            left = Math.Max(area.Left, window.Right - size - gap);
        for (int top = Math.Max(window.Top, area.Top); top + size <= area.Bottom; top += size + gap)
        {
            var candidate = new Rectangle(left, top, size, size);
            if (isFree(candidate))
                return candidate.Location;
        }

        return null;
    }
}

internal static class AnchorEmphasis
{
    private const double SmallestSize = 0.7;
    private const double FaintestOpacity = 0.6;

    public static (double Size, double Opacity) For(int rank, int count)
    {
        if (count <= 1) return (1, 1);
        double age = (double)Math.Clamp(rank, 0, count - 1) / (count - 1);
        return (1 - age * (1 - SmallestSize), 1 - age * (1 - FaintestOpacity));
    }
}
