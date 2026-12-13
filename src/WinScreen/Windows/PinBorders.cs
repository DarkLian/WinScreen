using WinScreen.Native;
using WinScreen.Settings;

namespace WinScreen.Windows;

public sealed class PinBorders : IDisposable
{
    private readonly Dictionary<nint, PinBorder> _borders = [];
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
    private PinBorderPreferences _preferences = new();

    // What Dark or Glass draws over the window, or 0: it has to be the one just above the window, so the border goes
    // just above it instead.
    internal Func<nint, nint> OverlayOf { get; set; } = _ => 0;

    public void Configure(PinBorderPreferences preferences)
    {
        _preferences = preferences.Validated();
        foreach (PinBorder border in _borders.Values) border.Configure(_preferences);
    }

    public PinBorders()
    {
        _timer.Tick += (_, _) => FollowAll();
    }

    public void Show(IReadOnlyCollection<nint> windows)
    {
        foreach ((nint window, PinBorder border) in _borders.ToArray())
        {
            if (!windows.Contains(window))
            {
                _borders.Remove(window);
                border.Dispose();
            }
        }

        foreach (nint window in windows)
        {
            if (!_borders.ContainsKey(window))
            {
                PinBorder border;
                // The window can close between the caller's check and this.
                try { border = new PinBorder(window, target => OverlayOf(target)); }
                catch (WindowOperationException gone)
                {
                    Diagnostics.Log.Swallowed(gone);
                    continue;
                }
                border.Configure(_preferences);
                _borders[window] = border;
            }
        }

        _timer.Enabled = _borders.Count > 0;
    }

    internal Rectangle? BoundsOf(nint window) =>
        _borders.TryGetValue(window, out PinBorder? border) && border.Visible ? border.Bounds : null;

    public void Dispose()
    {
        Show([]);
        _timer.Dispose();
    }

    private void FollowAll()
    {
        foreach (PinBorder border in _borders.Values)
            border.Follow();
    }
}

internal sealed class PinBorder : Form
{
    private PinBorderPreferences _preferences = new();
    private int _lastDpi;

    private const uint LocationChange = 0x800B, OutOfContext = 0;

    private readonly nint _target;
    private readonly Func<nint, nint> _overlayOf;
    private readonly WindowIdentity _identity;
    private readonly User32.WinEventProc _moved;
    private nint _hook;

    // The timer keeps up with order, hiding and scale; a move is followed as Windows reports it, frame by frame.
    public PinBorder(nint target, Func<nint, nint>? overlayOf = null)
    {
        _target = target;
        _overlayOf = overlayOf ?? (_ => 0);
        _identity = WindowIdentity.Capture(target);
        _moved = OnMoved;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(232, 32, 32);
        Text = "WinScreen pin border";
        _ = Handle;
        Follow();
        User32.GetWindowThreadProcessId(target, out uint process);
        _hook = User32.SetWinEventHook(LocationChange, LocationChange, 0,
            System.Runtime.InteropServices.Marshal.GetFunctionPointerForDelegate(_moved), process, 0, OutOfContext);
    }

    private void OnMoved(nint hook, uint kind, nint window, int item, int child, uint thread, uint time)
    {
        if (window == _target && item == 0 && child == 0 && !IsDisposed) Follow();
    }

    // On the thread that made it: UnhookWinEvent works only there.
    protected override void Dispose(bool disposing)
    {
        if (disposing && _hook != 0)
        {
            User32.UnhookWinEvent(_hook);
            _hook = 0;
        }
        base.Dispose(disposing);
        GC.KeepAlive(_moved);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams parameters = base.CreateParams;
            parameters.ExStyle |= (int)(User32.WS_EX_LAYERED | User32.WS_EX_TRANSPARENT | User32.WS_EX_NOACTIVATE
                                        | User32.WS_EX_TOOLWINDOW | User32.WS_EX_TOPMOST);
            return parameters;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        User32.SetLayeredWindowAttributes(Handle, 0, 255, User32.LWA_ALPHA);
    }

    public void Follow()
    {
        if (!_identity.Matches() || !WindowInfo.IsAvailable(_target) ||
            !WindowInfo.TryGetVisibleBounds(_target, out Rectangle bounds))
        {
            Hide();
            return;
        }

        int dpi = Dpi.Of(_target);
        if (Bounds != bounds || dpi != _lastDpi)
        {
            _lastDpi = dpi;
            Bounds = bounds;
            CutOutTheMiddle(bounds.Size);
        }

        if (!Visible)
            Show();

        StayJustAboveTarget();
    }

    private void CutOutTheMiddle(Size size)
    {
        int thickness = Dpi.Scale(_preferences.Thickness, _lastDpi == 0 ? 96 : _lastDpi);
        var whole = new Rectangle(Point.Empty, size);
        var frame = new Region(whole);
        frame.Exclude(Rectangle.Inflate(whole, -thickness, -thickness));

        Region? previous = Region;
        Region = frame;
        previous?.Dispose();
    }

    internal void Configure(PinBorderPreferences preferences)
    {
        _preferences = preferences.Validated();
        BackColor = _preferences.Color;
        User32.SetLayeredWindowAttributes(Handle, 0, Math.Max((byte)Math.Round(_preferences.OpacityPercent * 255 / 100.0), WindowController.MinimumOpacity), User32.LWA_ALPHA);
        CutOutTheMiddle(Size);
    }

    // Just above rather than above everything, so a pinned window under another one doesn't show through.
    private void StayJustAboveTarget()
    {
        nint overlay = _overlayOf(_target);
        nint above = User32.GetWindow(overlay != 0 && User32.IsWindowVisible(overlay) ? overlay : _target, User32.GW_HWNDPREV);
        if (above == Handle)
            return;

        nint insertAfter = above == 0 ? User32.HWND_TOPMOST : above;
        if (insertAfter == User32.HWND_TOPMOST) TopLayer.Raise(Handle);
        else User32.SetWindowPos(Handle, insertAfter, 0, 0, 0, 0,
            User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
    }
}
