using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Windows;
using static Vortice.Direct3D11.D3D11;
using static Vortice.DXGI.DXGI;

namespace WinScreen.Glass;

// None: no look, only covers (WindowCovers); the window itself shows wherever nothing covers it.
internal enum ContentLook { Glass, Dark, None }

// What a window's covers hide: its app's covered parts, or the whole client area when it has none.
internal sealed record WindowCover(Settings.KeptArea[] Parts);

// The levels as the shaders take them, 0 to 1 (fade range up to 6.5); from the settings' percentages in one place.
internal readonly record struct ContentLevels(float Background, float Text, float FadeRange = 1, bool Plain = false,
    GlassText TextColor = GlassText.AsItIs, float Shadow = 1, int ShadowWidth = Settings.TextShadowLevels.Width, float DarkPage = 0.1f, float DarkText = 1, float DarkColors = 0)
{
    internal static ContentLevels Of(Settings.GlassLevels glass, Settings.DarkLevels dark) => new ContentLevels(0, 0).WithGlass(glass).WithDark(dark);

    internal ContentLevels WithGlass(Settings.GlassLevels glass) => this with
    {
        Background = glass.PagePercent / 100f, Text = glass.TextPercent / 100f, FadeRange = glass.FadeRangePercent / 100f,
        TextColor = glass.TextColor, Shadow = glass.ShadowPercent / 100f, ShadowWidth = glass.ShadowWidth,
    };

    internal ContentLevels WithDark(Settings.DarkLevels dark) => this with
    {
        DarkPage = dark.PagePercent / 100f, DarkText = dark.TextPercent / 100f, DarkColors = dark.ColorsPercent / 100f,
    };
}

internal sealed unsafe class ContentOverlay : Form
{
    private const long NoRedirectionBitmap = 0x200000;
    internal const uint SoftwareRendererVendor = 0x1414; // Microsoft: the Basic Render Driver.
    private const uint OutOfContext = 0, LocationChange = 0x800B, Foreground = 0x0003, Reorder = 0x8004;
    private const uint MinimizeStart = 0x0016, MinimizeEnd = 0x0017, Cloaked = 0x8017, Uncloaked = 0x8018;

    private readonly nint _source;
    private readonly ContentLook _look;
    private readonly AutoResetEvent _arrived = new(false);
    private readonly ManualResetEvent _stop = new(false);
    private readonly DeadlineTimer _deadline = new();
    private readonly WaitHandle[] _untimed, _timed;
    private volatile int _refresh = 60;
    private bool _refreshAsked;
    private readonly User32.WinEventProc _eventProc;
    private readonly List<nint> _hooks = [];
    private const uint NextBelow = 2; // GW_HWNDNEXT
    private const uint PreviousAbove = 3; // GW_HWNDPREV
    private const int RetryMilliseconds = 500, LongestRetryMilliseconds = 5000;
    private const int KeptAskEvery = 100, CoverWait = 30;
    private const float MovingMargin = 8;
    private volatile bool _stopping;
    private long _retryAfter;
    private int _retryWait = RetryMilliseconds;
    private System.Windows.Forms.Timer? _retry;
    private volatile StrongBox<ContentLevels> _levels;
    private volatile bool _changed;
    private volatile Settings.KeptArea[] _kept;
    private volatile KeptAreaFollower? _follower;
    private volatile WindowCover? _cover;
    private volatile KeptAreaFollower? _coverFollower;
    private CoverBlur? _blur;
    private volatile bool _drawsWindow;
    private volatile bool _retired;
    private int _drawing;
    private readonly List<(int Drawing, Action Then)> _afterDrawn = [];
    private System.Windows.Forms.Timer? _afterDrawnLate;
    private long _keptAskedAt;
    private volatile bool _leaveAlreadyDark;
    private volatile BackdropSet? _backdrop;
    private volatile BackdropPlayer? _player;
    private int _jump = BackdropPlayer.NoJump;
    private volatile bool _hidden;
    private volatile bool _audible;
    private volatile bool _held;
    private Thread? _renderer;

    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private EffectPasses? _passes;
    private bool _drawsIntoChain;
    private IDXGISwapChain1? _chain;
    private nint _composition, _target, _visual;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    internal bool BorderShown { get; private set; }
    private global::Windows.Graphics.DirectX.Direct3D11.IDirect3DDevice? _captureDevice;

    public ContentOverlay(nint source, ContentLook look, ContentLevels levels, bool leaveAlreadyDark = true, BackdropSet? backdrop = null,
        Settings.KeptArea[]? kept = null, WindowCover? cover = null)
    {
        _cover = cover;
        _source = source;
        _look = look;
        _levels = new(levels);
        _leaveAlreadyDark = leaveAlreadyDark;
        _backdrop = backdrop;
        _kept = kept ?? [];
        _eventProc = OnWindowEvent;
        _untimed = [_arrived, _stop];
        _timed = [_arrived, _stop, _deadline.Handle];
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = "WinScreen effect";
    }

    public event Action<string>? Failed;

    // The graphics card was reset or removed (a driver update, a hang Windows recovered from): the effect can start again.
    public event Action? DeviceLost;

    private volatile bool _loseDevice;

    // For tests: the next pass fails as a reset graphics card does.
    internal void LoseDevice()
    {
        _loseDevice = true;
        Wake();
    }

    private const int DeviceRemoved = unchecked((int)0x887A0005), DeviceHung = unchecked((int)0x887A0006), DeviceReset = unchecked((int)0x887A0007);

    private int? DeviceLostBy(Exception failure)
    {
        int code = failure is SharpGen.Runtime.SharpGenException sharp ? sharp.ResultCode.Code : failure.HResult;
        if (code is DeviceRemoved or DeviceHung or DeviceReset) return (_device?.DeviceRemovedReason.Code is { } reason && reason != 0) ? reason : code;
        try { return _device?.DeviceRemovedReason.Code is { } reason && reason != 0 ? reason : null; }
        catch (ObjectDisposedException) { return null; }
    }

    // With the file or link that couldn't be opened or stopped playing, and whether it is a file that isn't there.
    public event Action<string, bool>? BackdropFailed;

    public event Action? CameForward;

    // Whether this window or one it owns is the one in front, each time another window comes to the front;
    // WinScreen's own windows (its menus, Settings) change nothing.
    public event Action<bool>? FrontChanged;

    public BackdropSet? Background => _backdrop;

    // The one of the set showing now.
    public BackdropChoice? Showing => _player?.Showing;

    public int ShowingAt => _player?.ShowingAt ?? -1;

    // One of the set now, or its next one for null.
    public void Jump(int? index)
    {
        Interlocked.Exchange(ref _jump, index ?? BackdropPlayer.NextOne);
        Wake();
    }

    public nint Source => _source;

    public ContentLook Look => _look;

    internal long Frames { get; private set; }

    internal long Presents { get; private set; }

    internal int Restacks { get; private set; }

    private static long _allRestacks;
    internal static long AllRestacks => Interlocked.Read(ref _allRestacks);

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams parameters = base.CreateParams;
            parameters.ExStyle |= (int)(NoRedirectionBitmap | User32.WS_EX_TOOLWINDOW | User32.WS_EX_NOACTIVATE |
                                        User32.WS_EX_TRANSPARENT | User32.WS_EX_LAYERED);
            // Over a pinned window it is made always on top: Windows can refuse to make it so later.
            if (_source != 0 && IsTopmost(_source)) parameters.ExStyle |= (int)User32.WS_EX_TOPMOST;
            return parameters;
        }
    }

    // A still window sends no new frame, so a change redraws the last one.
    public void SetLevels(ContentLevels levels)
    {
        _levels = new(levels);
        _changed = true;
        Wake();
    }

    public void SetKept(Settings.KeptArea[] kept)
    {
        _kept = kept;
        if (_renderer is not null) FollowControls(kept);
        _changed = true;
        Wake();
    }

    public void SetLeaveAlreadyDark(bool leave)
    {
        if (_leaveAlreadyDark == leave) return;
        _leaveAlreadyDark = leave;
        _changed = true;
        Wake();
    }

    public void SetBackdrop(BackdropSet? backdrop)
    {
        _backdrop = backdrop;
        Wake();
    }

    public void SetAudible(bool audible)
    {
        if (_audible == audible) return;
        _audible = audible;
        Wake();
    }

    // Held: videos and moving pictures stop where they are, as for a full-screen game.
    public void SetHeld(bool held)
    {
        if (_held == held) return;
        _held = held;
        Wake();
    }

    // Covers alone stay solid unless they draw the window: the window under them isn't hidden, and would show through.
    public void SetOpacity(byte alpha)
    {
        if (IsHandleCreated && (_look != ContentLook.None || _drawsWindow)) User32.SetLayeredWindowAttributes(Handle, 0, alpha, User32.LWA_ALPHA);
    }

    internal bool DrawsWindow => _drawsWindow;

    // Covers alone: the window drawn whole from its capture, so it can be hidden under it and never show before the
    // covers catch up. At the window's opacity while drawn, solid otherwise.
    internal void DrawWindow(bool draws, byte opacity = 255)
    {
        if (_look != ContentLook.None) return;
        _drawsWindow = draws;
        Interlocked.Increment(ref _drawing);
        if (IsHandleCreated) User32.SetLayeredWindowAttributes(Handle, 0, draws ? opacity : (byte)255, User32.LWA_ALPHA);
        _changed = true;
        Wake();
    }

    // On this thread: then runs here once a frame drawn as things are now is on the screen, or after half a second
    // without one (a minimized window draws none), or when the overlay closes.
    internal void AfterDrawn(Action then)
    {
        if (_stopping || IsDisposed)
        {
            then();
            return;
        }
        lock (_afterDrawn) _afterDrawn.Add((Volatile.Read(ref _drawing), then));
        _changed = true;
        Wake();
        if (_afterDrawnLate is null)
        {
            _afterDrawnLate = new System.Windows.Forms.Timer { Interval = 500 };
            _afterDrawnLate.Tick += (_, _) => RunAfterDrawn(int.MaxValue);
        }
        _afterDrawnLate.Stop();
        _afterDrawnLate.Start();
    }

    private void RunAfterDrawn(int drawn)
    {
        List<Action> due;
        lock (_afterDrawn)
        {
            due = [.. _afterDrawn.Where(item => item.Drawing <= drawn).Select(item => item.Then)];
            _afterDrawn.RemoveAll(item => item.Drawing <= drawn);
            if (_afterDrawn.Count == 0) _afterDrawnLate?.Stop();
        }
        foreach (Action then in due) then();
    }

    // Left on the screen as it is a moment longer, while another overlay takes the window over: it no longer follows
    // the window, so the two don't fight over the place just above it.
    internal void Retire()
    {
        _retired = true;
        foreach (nint hook in _hooks)
            if (hook != 0)
                User32.UnhookWinEvent(hook);
        _hooks.Clear();
        _retry?.Stop();
    }

    public WindowCover? Cover => _cover;

    public void SetCover(WindowCover? cover)
    {
        _cover = cover;
        if (_renderer is not null) FollowCoverControls(cover);
        _changed = true;
        Wake();
    }

    public void Start()
    {
        if (!WindowInfo.TryGetFrameBounds(_source, out Rectangle frame, out _))
            throw new WindowOperationException(Localization.UiText.T("errors.glass.unavailable"));
        Bounds = frame;
        _ = Handle;
        User32.SetLayeredWindowAttributes(Handle, 0, 255, User32.LWA_ALPHA);
        try
        {
            CreateDevice(frame.Size);
            if (_look == ContentLook.None) ShowCoversBeforeFirstFrame(frame);
        }
        catch (Exception failure) when (failure is SharpGen.Runtime.SharpGenException or COMException or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            Diagnostics.Log.Error("effect.deviceFailed", failure);
            Release();
            throw new WindowOperationException(Localization.UiText.T("errors.glass.unavailable"));
        }

        Show();
        Follow();
        User32.GetWindowThreadProcessId(_source, out uint process);
        nint callback = Marshal.GetFunctionPointerForDelegate(_eventProc);
        _hooks.Add(User32.SetWinEventHook(LocationChange, LocationChange, 0, callback, process, 0, OutOfContext));
        _hooks.Add(User32.SetWinEventHook(MinimizeStart, MinimizeEnd, 0, callback, process, 0, OutOfContext));
        _hooks.Add(User32.SetWinEventHook(Cloaked, Uncloaked, 0, callback, process, 0, OutOfContext));
        _hooks.Add(User32.SetWinEventHook(Foreground, Foreground, 0, callback, 0, 0, OutOfContext));
        _hooks.Add(User32.SetWinEventHook(Reorder, Reorder, 0, callback, 0, 0, OutOfContext));
        _renderer = new Thread(Render) { IsBackground = true, Name = "WinScreen effect" };
        _renderer.Start();
        FollowControls(_kept);
        FollowCoverControls(_cover);
    }

    // Until the first frame there is nothing to blur: the covered parts are solid grey, so the window never shows there.
    private void ShowCoversBeforeFirstFrame(Rectangle frame)
    {
        Rectangle[] parts = CoverPlaces(frame.Size);
        using var back = _chain!.GetBuffer<ID3D11Texture2D>(0);
        using ID3D11RenderTargetView target = _device!.CreateRenderTargetView(back);
        _context!.ClearRenderTargetView(target, new Vortice.Mathematics.Color4(0, 0, 0, 0));
        if (parts.Length > 0)
        {
            using var clearing = _context.QueryInterface<ID3D11DeviceContext1>();
            clearing.ClearView(target, new Vortice.Mathematics.Color4(0.5f, 0.5f, 0.5f, 1),
                [.. parts.Select(part => new Vortice.RawRect(part.Left, part.Top, part.Right, part.Bottom))]);
        }
        _chain.Present(0, PresentFlags.None).CheckError();
    }

    private void FollowCoverControls(WindowCover? cover)
    {
        if (_stopping) return;
        Settings.KeptArea[] parts = cover?.Parts ?? [];
        if (_coverFollower is null && parts.Any(area => area.Follows))
            _coverFollower = new KeptAreaFollower(_source, () =>
            {
                _changed = true;
                Wake();
            });
        _coverFollower?.SetAreas(parts);
    }

    // Where the covers are now, in the window's frame (the captured picture's pixels).
    internal Rectangle[] CoverPlaces(Size size)
    {
        if (_cover is not { } cover || size.IsEmpty) return [];
        var whole = new Rectangle(Point.Empty, size);
        if (cover.Parts.Length == 0)
        {
            if (!WindowInfo.TryGetFrameBounds(_source, out Rectangle frame, out _) || !User32.GetClientRect(_source, out Rect client)) return [whole];
            var corner = new NativePoint();
            if (!User32.ClientToScreen(_source, ref corner)) return [whole];
            var area = new Rectangle(corner.X - frame.X, corner.Y - frame.Y, client.Right - client.Left, client.Bottom - client.Top);
            area = Rectangle.Intersect(area, whole);
            return area.Width > 0 && area.Height > 0 ? [area] : [whole];
        }
        KeptAreaFollower? follower = _coverFollower;
        Rectangle?[]? places = follower?.PlacesFor(cover.Parts);
        Rectangle?[]? before = follower is { Moving: true } ? follower.MovedFrom(cover.Parts) : null;
        float scale = User32.GetDpiForWindow(_source) is var dpi and > 0 ? dpi / 96f : 1;
        int margin = (int)MathF.Ceiling(MovingMargin * scale);
        var result = new List<Rectangle>(cover.Parts.Length);
        for (int i = 0; i < cover.Parts.Length; i++)
        {
            Rectangle place = places?[i] is { } now
                ? Rectangle.Intersect(before is null ? now : Widened(now, before[i], margin), whole)
                : cover.Parts[i].In(size, scale);
            if (!place.IsEmpty) result.Add(place);
        }
        return [.. result];
    }

    // A followed part while its control moves: where it was, where the app says it is, as far again beyond, and a
    // margin, so a frame that the app's answer is a little ahead of or behind still has it covered.
    internal static Rectangle Widened(Rectangle now, Rectangle? before, int margin)
    {
        Rectangle wide;
        if (before is not { IsEmpty: false } was) wide = now;
        else if (now.IsEmpty) wide = was;
        else
        {
            var ahead = new Rectangle(2 * now.X - was.X, 2 * now.Y - was.Y, now.Width, now.Height);
            wide = Rectangle.Union(Rectangle.Union(was, now), ahead);
        }
        if (wide.IsEmpty) return wide;
        wide.Inflate(margin, margin);
        return wide;
    }

    // On this thread only, as Start and Stop are.
    private void FollowControls(Settings.KeptArea[] kept)
    {
        if (_stopping) return;
        if (_follower is null && kept.Any(area => area.Follows))
            _follower = new KeptAreaFollower(_source, () =>
            {
                _changed = true;
                Wake();
            });
        _follower?.SetAreas(kept);
    }

    // Where each kept area is now, in the window's frame, for a test or a window's menu; null when none follows a control.
    internal Rectangle?[]? KeptPlaces => _follower?.PlacesFor(_kept);

    private void OnWindowEvent(nint hook, uint kind, nint window, int item, int child, uint thread, uint time)
    {
        if (kind == Reorder || kind == Foreground || window == _source)
            Follow();
        if (kind == Foreground && window == _source && !_stopping)
            CameForward?.Invoke();
        if (kind == Foreground && !_stopping && WindowInFront(_source, window) is { } front)
            FrontChanged?.Invoke(front);
    }

    // The window itself or one it owns, such as its dialog: another window of the same app is another page or video, as
    // every Chrome window is one app. Null when that can't be said: nothing in front, or a window of WinScreen's own.
    internal static bool? WindowInFront(nint source) => WindowInFront(source, User32.GetForegroundWindow());

    private static bool? WindowInFront(nint source, nint front)
    {
        if (front == 0 || User32.GetWindowThreadProcessId(front, out uint shown) == 0 || Windows.OwnProcess.Is(shown))
            return null;
        // Owners, not GA_ROOTOWNER: that follows only popups, and a dialog with a title bar isn't one.
        for (int step = 0; front != 0 && step < 32; step++, front = User32.GetWindow(User32.GetAncestor(front, User32.GA_ROOT), GW_OWNER))
            if (User32.GetAncestor(front, User32.GA_ROOT) == source) return true;
        return false;
    }

    private const uint GW_OWNER = 4;

    private void Follow()
    {
        if (_stopping || _retired || IsDisposed)
            return;
        // On another virtual desktop the window is still visible to Windows, only cloaked. The overlay, a tool window, shows
        // on every desktop, so it goes too, or the window's last picture stayed on the desktop in front.
        if (!User32.IsWindow(_source) || User32.IsIconic(_source) || !User32.IsWindowVisible(_source) || IsCloaked(_source))
        {
            Hide();
            Hidden(true);
            return;
        }
        Hidden(false);
        LookUpRefresh();

        if (WindowInfo.TryGetFrameBounds(_source, out Rectangle frame, out _) && frame.Location != Location)
            Location = frame.Location;
        if (!Visible)
            Show();
        bool topmost = IsTopmost(_source);
        bool raised = IsTopmost(Handle);
        // Already just above the window, in the same band: leave the order alone. Every change of order is reported
        // to the whole desktop, this method's own included, so changing it anyway made it run again without end.
        // Hidden windows in between don't count: Windows keeps an input method's window right under ours.
        if (topmost == raised && NextShown(Handle) == _source)
        {
            _retryWait = RetryMilliseconds;
            return;
        }
        // Each try is reported back as a change of order, so a try that can't succeed came straight back, hundreds of
        // times a second, and Windows dropped the gesture hook for the stalled thread.
        if (Environment.TickCount64 < _retryAfter)
        {
            RetryLater();
            return;
        }
        Restacks++;
        Interlocked.Increment(ref _allRestacks);
        nint wasNext = NextShown(Handle), wasAbove = PreviousShown(_source);
        // The overlay goes to the window, never the window to the overlay: moving the window under the overlay sent it
        // down the stack, below other windows.
        if (topmost != raised)
            User32.SetWindowPos(Handle, topmost ? User32.HWND_TOPMOST : User32.HWND_NOTOPMOST, 0, 0, 0, 0,
                User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        nint above = PreviousShown(_source);
        if (above != Handle)
        {
            // Nothing above in its own band (the window is the band's first): the top of that band. Placing it after a
            // window of the other band would move it into that band.
            bool sameBand = above != 0 && IsTopmost(above) == topmost;
            User32.SetWindowPos(Handle, sameBand ? above : topmost ? User32.HWND_TOPMOST : User32.HWND_TOP, 0, 0, 0, 0,
                User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        }
        bool InBand() => IsTopmost(Handle) == topmost;
        bool InPlace() => InBand() && NextShown(Handle) == _source;
        if (InPlace()) return;
        // Windows doesn't let a program that isn't in front put a window at the top, or make it always on top, as after a
        // toolbar button, which never takes the focus: the overlay stayed where it was made, under other windows. Going
        // lower is always allowed, so the overlay goes just under the window, into its band, and the window just under
        // the overlay: the window moves one place, past its own overlay, and nothing else changes. Only once the overlay
        // is in that band: under one that isn't always on top, a pinned window lost its pin.
        User32.SetWindowPos(Handle, _source, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        if (InBand())
            User32.SetWindowPos(_source, Handle, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        else
            User32.SetWindowPos(Handle, User32.HWND_TOP, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        nint between = NextShown(Handle);
        if (InPlace())
        {
            // What came between, for a report of the window flickering: moving the window itself is the last resort.
            Diagnostics.Log.Event("effect.raisedPastWindow", ("ok", true), ("next", Diagnostics.LogValue.ClassOf(wasNext)),
                ("nextOwned", wasNext != 0 && WindowInfo.IsOwnedBy(wasNext, _source)), ("above", Diagnostics.LogValue.ClassOf(wasAbove)),
                ("aboveOwned", wasAbove != 0 && WindowInfo.IsOwnedBy(wasAbove, _source)), ("topmost", topmost),
                ("aboveTopmost", wasAbove != 0 && IsTopmost(wasAbove)), ("front", Diagnostics.LogValue.ClassOf(User32.GetForegroundWindow())));
            return;
        }

        if (_retryWait == RetryMilliseconds)
            Diagnostics.Log.Event("effect.raisedPastWindow", ("ok", false), ("topmost", topmost), ("inBand", InBand()),
                ("between", Diagnostics.LogValue.ClassOf(between)), ("program", Diagnostics.LogValue.ProgramOf(between)));
        _retryAfter = Environment.TickCount64 + _retryWait;
        _retryWait = Math.Min(_retryWait * 2, LongestRetryMilliseconds);
        RetryLater();
    }

    private static bool IsCloaked(nint window) =>
        Dwmapi.DwmGetWindowAttribute(window, Dwmapi.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static bool IsTopmost(nint window) => (User32.GetWindowLongPtr(window, User32.GWL_EXSTYLE) & User32.WS_EX_TOPMOST) != 0;

    private void RetryLater()
    {
        if (_retry is null)
        {
            _retry = new System.Windows.Forms.Timer();
            _retry.Tick += RetryFollow;
        }
        if (_retry.Enabled) return;
        _retry.Interval = (int)Math.Clamp(_retryAfter - Environment.TickCount64 + 10, 10, LongestRetryMilliseconds);
        _retry.Start();
    }

    // A video behind a minimised window, or one on another desktop, stops playing.
    private void Hidden(bool hidden)
    {
        if (_hidden == hidden) return;
        _hidden = hidden;
        Wake();
    }

    // On this thread only. The window's display, which a move can change; until Windows says its rate, 60.
    private void LookUpRefresh()
    {
        if (_stopping || IsDisposed) return;
        Task<int> known = PipDisplay.RefreshKnown(_source);
        if (!known.IsCompleted && !_refreshAsked)
        {
            _refreshAsked = true;
            known.ContinueWith(_ => Post(() => { _refreshAsked = false; LookUpRefresh(); }), TaskScheduler.Default);
        }
        int hz = known.IsCompletedSuccessfully ? known.Result : 60;
        if (hz == _refresh) return;
        _refresh = hz;
        Wake();
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_DISPLAYCHANGE = 0x007E;
        if (m.Msg == WM_DISPLAYCHANGE)
        {
            PipDisplay.InvalidateRefresh();
            LookUpRefresh();
        }
        base.WndProc(ref m);
    }

    // Capture and the follower call this from threads of their own, which can be just past the check as Dispose
    // closes the event.
    private void Wake()
    {
        if (_stopping) return;
        try { _arrived.Set(); }
        catch (ObjectDisposedException late) { Diagnostics.Log.Swallowed(late); }
    }

    private void RetryFollow(object? sender, EventArgs e)
    {
        _retry?.Stop();
        Follow();
    }

    private nint PreviousShown(nint window)
    {
        nint above = User32.GetWindow(window, PreviousAbove);
        while (above != 0 && above != Handle && !User32.IsWindowVisible(above)) above = User32.GetWindow(above, PreviousAbove);
        return above;
    }

    private static nint NextShown(nint window)
    {
        nint below = User32.GetWindow(window, NextBelow);
        while (below != 0 && !User32.IsWindowVisible(below)) below = User32.GetWindow(below, NextBelow);
        return below;
    }

    internal static bool GraphicsCardPresent => GraphicsCard.Value;

    private static readonly Lazy<bool> GraphicsCard = new(() =>
    {
        try
        {
            using IDXGIFactory1 factory = CreateDXGIFactory1<IDXGIFactory1>();
            if (factory.EnumAdapters1(0, out IDXGIAdapter1? adapter).Failure || adapter is null) return false;
            using (adapter) return adapter.Description1.VendorId != SoftwareRendererVendor;
        }
        catch (SharpGen.Runtime.SharpGenException failure)
        {
            Diagnostics.Log.Swallowed(failure);
            return false;
        }
    });

    private void CreateDevice(Size size)
    {
        // Video support lets a video play behind Glass; without it Glass still works.
        if (D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport,
                [FeatureLevel.Level_11_0], out _device, out _, out _context).Failure)
            D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0],
                out _device, out _, out _context).CheckError();
        // Without a graphics card, Windows offers its software renderer as hardware. The effect starts on it but
        // shows nothing, so refuse instead.
        using (IDXGIDevice graphics = _device!.QueryInterface<IDXGIDevice>())
        using (IDXGIAdapter adapter = graphics.GetAdapter())
            if (adapter.Description.VendorId == SoftwareRendererVendor)
                throw new NotSupportedException();
        if (_look != ContentLook.None) _passes = new EffectPasses(_device!, _context!);

        using var factory = CreateDXGIFactory1<IDXGIFactory2>();
        SwapChainDescription1 chain = new()
        {
            Width = (uint)size.Width, Height = (uint)size.Height, Format = Format.R8G8B8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0), BufferUsage = Usage.RenderTargetOutput | Usage.UnorderedAccess, BufferCount = 2,
            SwapEffect = SwapEffect.FlipSequential, Scaling = Scaling.Stretch, AlphaMode = AlphaMode.Premultiplied,
        };
        // Drawing the last pass straight into the swap chain saves a copy of the whole window; a driver may refuse it.
        try
        {
            _chain = factory.CreateSwapChainForComposition(_device, chain);
            _drawsIntoChain = true;
        }
        catch (SharpGen.Runtime.SharpGenException refused)
        {
            Diagnostics.Log.Swallowed(refused);
            _chain = factory.CreateSwapChainForComposition(_device, chain with { BufferUsage = Usage.RenderTargetOutput });
        }

        using var dxgi = _device.QueryInterface<IDXGIDevice>();
        Guid iid = new("C37EA93A-E7AA-450D-B16F-9746CB0407F3");
        Marshal.ThrowExceptionForHR(WinRt.DCompositionCreateDevice(dxgi.NativePointer, in iid, out _composition));
        nint target = 0, visual = 0;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)Slot(_composition, 6))(_composition, Handle, 1, &target));
        _target = target;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_composition, 7))(_composition, &visual));
        _visual = visual;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(_visual, 15))(_visual, _chain.NativePointer));
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(_target, 3))(_target, _visual));
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int>)Slot(_composition, 3))(_composition));

        if (!GraphicsCaptureSession.IsSupported())
            throw new NotSupportedException();
        _captureDevice = WgcInterop.Device(_device);
        GraphicsCaptureItem item = WgcInterop.Item(_source);
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_captureDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
        _pool.FrameArrived += (_, _) => { Wake(); };
        _session = _pool.CreateCaptureSession(item);
        if (global::Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsCursorCaptureEnabled"))
            _session.IsCursorCaptureEnabled = false;
        BorderShown = !Pip.CaptureBorder.TryHide(_session, wait: 0); // The effect sits on the window, so a border would frame it.
        _session.StartCapture();
    }

    private static nint Slot(nint com, int index) => (*(nint**)com)[index];

    private void Render()
    {
        var size = Size.Empty;
        ID3D11Texture2D? cache = null, final = null;
        ID3D11ShaderResourceView? cacheView = null;
        ID3D11RenderTargetView? cacheTarget = null;
        ID3D11UnorderedAccessView? finalView = null;
        var player = _player = new BackdropPlayer(_look == ContentLook.Glass, (item, once) => Backdrop.Open(item, once, _source), Report,
            () => SystemInformation.VirtualScreen.Size);
        bool drawn = false;
        int gapFor = 0;
        try
        {
            while (true)
            {
                int hz = _refresh;
                if (hz != gapFor)
                {
                    gapFor = hz;
                    SetCaptureGap(hz);
                }
                TimeSpan wait = player.Wait(hz, _hidden, _held);
                if (WaitForWork(wait) == 1)
                    break;

                if (_loseDevice) throw new SharpGen.Runtime.SharpGenException(new SharpGen.Runtime.Result(DeviceReset));
                bool changed = _changed;
                _changed = false;
                bool redraw = player.Choose(_backdrop);
                int jump = player.HasSet && !_hidden && !_held ? Interlocked.Exchange(ref _jump, BackdropPlayer.NoJump) : BackdropPlayer.NoJump;
                redraw |= player.Turn(_hidden, _held, jump);
                redraw |= player.Update(_device!, _context!, _hidden, _held, _audible, (item, backdrop) => Detail(item, backdrop, size));
                // A new item's own levels are drawn after this pass took the request: taken here, or a still window kept the
                // last one's levels until it drew again.
                if (player.LevelsChanged || _changed)
                {
                    player.LevelsChanged = false;
                    _changed = false;
                    changed = true;
                }

                Direct3D11CaptureFrame? next = null;
                while (_pool!.TryGetNextFrame() is { } newer)
                {
                    next?.Dispose();
                    next = newer;
                }

                if (next is not null)
                    using (next)
                    {
                        // A scrolled page's frame comes before the app says where its controls went: waiting a little
                        // for that keeps a followed video from lagging a frame behind while the page moves. A still page
                        // is asked now and then, so the first frames of a scroll aren't left to the follower's own round.
                        if (_follower is { Holding: true } follower)
                        {
                            long now = Environment.TickCount64;
                            if (follower.Moving)
                            {
                                follower.WaitFor(follower.Ask(), 10);
                                _keptAskedAt = now;
                                _changed = false;
                            }
                            else if (now - _keptAskedAt >= KeptAskEvery)
                            {
                                follower.Ask();
                                _keptAskedAt = now;
                            }
                        }
                        // A cover is placed for every frame before it shows: privacy before smoothness.
                        if (_coverFollower is { Holding: true } coverFollower)
                        {
                            coverFollower.WaitFor(coverFollower.Ask(), CoverWait);
                            _changed = false;
                        }
                        var content = new Size(next.ContentSize.Width, next.ContentSize.Height);
                        if (content.Width >= 16 && content.Height >= 16)
                        {
                            if (content != size)
                            {
                                size = content;
                                DisposeAll(cache, final, cacheView, cacheTarget, finalView);
                                cache = _device!.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)size.Width, (uint)size.Height, 1, 1,
                                    BindFlags.ShaderResource | BindFlags.RenderTarget));
                                cacheView = _device.CreateShaderResourceView(cache);
                                cacheTarget = _device.CreateRenderTargetView(cache);
                                if (_look != ContentLook.None) _passes!.Resize(size);
                                final = null;
                                finalView = null;
                                // A lost graphics card fails here and at Present without throwing: the effect would stay frozen.
                                _chain!.ResizeBuffers(2, (uint)size.Width, (uint)size.Height, Format.R8G8B8A8_UNorm, SwapChainFlags.None).CheckError();
                                _pool.Recreate(_captureDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, next.ContentSize);
                                Size newSize = size;
                                Post(() => { if (!IsDisposed) ClientSize = newSize; });
                            }

                            using (var texture = WgcInterop.Texture(next))
                            {
                                // Just after the window grew, a frame says it holds more than its surface, which still has the
                                // pool's old size: a copy past the surface's edge is undefined (D3D11 drops it, and a blank frame
                                // showed). What the surface has is copied and the rest shows the page until the next frame.
                                (int width, int height) = Copyable(size, new Size((int)texture.Description.Width, (int)texture.Description.Height));
                                if ((width < size.Width || height < size.Height) && _look != ContentLook.None)
                                {
                                    (float r, float g, float b) = _passes!.Page;
                                    _context!.ClearRenderTargetView(cacheTarget!, new Vortice.Mathematics.Color4(r, g, b, 1));
                                }
                                _context!.CopySubresourceRegion(cache, 0, 0, 0, 0, texture, 0, new Vortice.Mathematics.Box(0, 0, 0, width, height, 1));
                            }
                            Process(size, cacheView!);
                            Frames++;
                            drawn = true;
                            redraw = true;
                            changed = false;
                        }
                    }

                if (changed && drawn)
                {
                    Process(size, cacheView!);
                    redraw = true;
                }

                // Only a window with a background needs somewhere to put the two together, unless it goes straight
                // into the swap chain.
                if (player.Drawn?.View is null || _drawsIntoChain)
                {
                    DisposeAll(final, finalView);
                    final = null;
                    finalView = null;
                }
                else if (drawn && final is null)
                {
                    final = _device!.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm, (uint)size.Width, (uint)size.Height, 1, 1, BindFlags.UnorderedAccess));
                    finalView = _device.CreateUnorderedAccessView(final);
                }
                if (drawn && redraw)
                    Present(size, cache!, cacheView!, final, finalView, player.Drawn, player.DrawnItem);
            }
        }
        catch (Exception failure) when (failure is SharpGen.Runtime.SharpGenException or COMException or ObjectDisposedException or InvalidOperationException)
        {
            if (_stopping) { }
            else if (DeviceLostBy(failure) is { } code)
            {
                Diagnostics.Log.Event("effect.deviceLost", ("code", Diagnostics.LogValue.Code(code)));
                Post(() => DeviceLost?.Invoke());
            }
            else Post(() => Failed?.Invoke(Localization.UiText.T("errors.glass.stopped")));
        }
        finally
        {
            player.Dispose();
            DisposeAll(cache, final, cacheView, cacheTarget, finalView);
            if (Interlocked.Exchange(ref _renderEnd, RenderEnded) == RenderHandedOver)
                Release();
        }
    }

    // On the drawing thread: Release waits for it before the session goes.
    private void SetCaptureGap(int hz)
    {
        if (!WgcInterop.CaptureGapSupported || _session is not { } session) return;
        try { session.MinUpdateInterval = WgcInterop.CaptureGap(hz); }
        catch (COMException failure) { Diagnostics.Log.Swallowed(failure); }
    }

    // 1 for a stop.
    private int WaitForWork(TimeSpan wait)
    {
        if (wait == Timeout.InfiniteTimeSpan) return WaitHandle.WaitAny(_untimed);
        try
        {
            _deadline.Arm(wait);
        }
        catch (System.ComponentModel.Win32Exception failure)
        {
            Diagnostics.Log.Swallowed(failure);
            return WaitHandle.WaitAny(_untimed, wait);
        }
        return WaitHandle.WaitAny(_timed);
    }

    internal static (int Width, int Height) Copyable(Size content, Size surface) =>
        (Math.Min(content.Width, surface.Width), Math.Min(content.Height, surface.Height));

    private void Report(BackdropChoice? item, Exception failure)
    {
        if (item is null || _stopping) return;
        // Looked at away from the drawing thread and the one that answers clicks: a share that is gone takes seconds to
        // say so.
        Exception cause = failure.InnerException ?? failure;
        _ = Task.Run(() =>
        {
            bool missing = cause is FileNotFoundException or DirectoryNotFoundException || item.IsMissing;
            if (!_stopping) Post(() => BackdropFailed?.Invoke(item.File, missing));
        });
    }

    // From the drawing thread: the window can lose its handle between a check and the call.
    private void Post(Action action)
    {
        try { BeginInvoke(action); }
        catch (InvalidOperationException closed) { Diagnostics.Log.Swallowed(closed); }
    }

    private void Present(Size size, ID3D11Texture2D cache, ID3D11ShaderResourceView cacheView, ID3D11Texture2D? final, ID3D11UnorderedAccessView? finalView,
        Backdrop? backdrop, BackdropChoice? item)
    {
        var context = _context!;
        int drawing = Volatile.Read(ref _drawing);
        using (var back = _chain!.GetBuffer<ID3D11Texture2D>(0))
        {
            Rectangle[] covers = CoverPlaces(size);
            using ID3D11RenderTargetView? target = covers.Length > 0 || _look == ContentLook.None ? _device!.CreateRenderTargetView(back) : null;
            if (_look == ContentLook.None)
            {
                context.ClearRenderTargetView(target!, new Vortice.Mathematics.Color4(0, 0, 0, 0));
                if (_drawsWindow) (_blur ??= new CoverBlur(_device!)).Copy(context, cacheView, size, target!, size);
            }
            else if (backdrop?.View is { } picture && item is { } choice && (_drawsIntoChain || finalView is not null))
            {
                RectangleF place = BackdropChoice.Place(choice.Fit, backdrop.Size, size);
                using ID3D11UnorderedAccessView? into = _drawsIntoChain ? _device!.CreateUnorderedAccessView(back) : null;
                _passes!.Combine(picture, place, choice.Fit == BackdropFit.Tile, Detail(choice, backdrop, size), Math.Clamp(choice.Brightness, 0, 100) / 100f,
                    EffectPasses.TextColorOf(_look, Effective()), into ?? finalView!);
                if (into is null) context.CopyResource(back, final);
            }
            else context.CopyResource(back, _passes!.Output);
            if (covers.Length > 0)
            {
                // Over a look, the blur is of what the look shows, so a cover matches the window around it; alone, of the
                // window itself, made solid as the window under it isn't hidden.
                float scale = User32.GetDpiForWindow(_source) is var dpi and > 0 ? dpi / 96f : 1;
                _blur ??= new CoverBlur(_device!);
                _blur.Draw(context, _look == ContentLook.None ? cache : back, size, target!, size, covers, Point.Empty, scale,
                    solid: _look == ContentLook.None);
            }
        }
        _chain.Present(0, PresentFlags.None).CheckError(); // Covered (occluded) is a success code and passes.
        Presents++;
        bool waiting;
        lock (_afterDrawn) waiting = _afterDrawn.Count > 0;
        if (waiting) Post(() => RunAfterDrawn(drawing));
    }

    // How much smaller the picture shows than it is kept, as a mip level; a tiled one shows its own pixels.
    private static float Detail(BackdropChoice choice, Backdrop backdrop, Size window)
    {
        if (choice.Fit == BackdropFit.Tile || window.IsEmpty || backdrop.Size.IsEmpty) return 0;
        RectangleF place = BackdropChoice.Place(choice.Fit, backdrop.Size, window);
        return MathF.Max(0, MathF.Log2(MathF.Max(backdrop.Size.Width / place.Width, backdrop.Size.Height / place.Height)));
    }

    private void Process(Size size, ID3D11ShaderResourceView cacheView)
    {
        if (_look == ContentLook.None) return;
        Settings.KeptArea[] kept = _kept;
        Rectangle?[]? places = _follower?.PlacesFor(kept);
        float scale = User32.GetDpiForWindow(_source) is var dpi and > 0 ? dpi / 96f : 1;
        var areas = new List<Rectangle>(kept.Length);
        for (int i = 0; i < kept.Length && areas.Count < EffectPasses.MostAreas; i++)
        {
            Rectangle place = places?[i] is { } now ? Rectangle.Intersect(now, new Rectangle(Point.Empty, size)) : kept[i].In(size, scale);
            if (!place.IsEmpty) areas.Add(place);
        }
        _passes!.Process(cacheView, new EffectFrame(_look, Effective(), _leaveAlreadyDark, areas, scale));
    }

    // The window's levels, or the ones of the picture or video showing when it has its own.
    private ContentLevels Effective()
    {
        ContentLevels levels = _levels.Value;
        if (_look != ContentLook.Glass || levels.Plain || _player?.Showing?.Glass is not { } own) return levels;
        return levels.WithGlass(own);
    }

    private static void DisposeAll(params IDisposable?[] items)
    {
        foreach (IDisposable? item in items)
            item?.Dispose();
    }

    // The caller reveals the window.
    public void Stop()
    {
        if (_stopping)
            return;
        _stopping = true;
        _retry?.Dispose();
        _afterDrawnLate?.Dispose();
        RunAfterDrawn(int.MaxValue);
        foreach (nint hook in _hooks)
            if (hook != 0)
                User32.UnhookWinEvent(hook);
        _hooks.Clear();
        _follower?.Dispose();
        _coverFollower?.Dispose();
        _stop.Set();
        if (_renderer is null || _renderer.Join(2000))
            Release();
        else
        {
            // Still inside a driver or Media Foundation call: whichever of the two finishes last lets the device go.
            Diagnostics.Log.Event("effect.renderOverran");
            if (Interlocked.Exchange(ref _renderEnd, RenderHandedOver) == RenderEnded)
                Release();
        }
        Close();
    }

    private const int RenderRunning = 0, RenderEnded = 1, RenderHandedOver = 2;
    private int _renderEnd = RenderRunning;

    private void Release()
    {
        try { _session?.Dispose(); } catch (COMException caught) { Diagnostics.Log.Swallowed(caught); }
        try { _pool?.Dispose(); } catch (COMException caught) { Diagnostics.Log.Swallowed(caught); }
        _session = null;
        _pool = null;
        // It holds the graphics device and the driver's threads, and a garbage collection can be a long way off.
        _captureDevice?.Dispose();
        _captureDevice = null;
        if (_visual != 0) Marshal.Release(_visual);
        if (_target != 0) Marshal.Release(_target);
        if (_composition != 0) Marshal.Release(_composition);
        _visual = _target = _composition = 0;
        _chain?.Dispose();
        _blur?.Dispose();
        _blur = null;
        _passes?.Dispose();
        _passes = null;
        _context?.ClearState();
        _context?.Dispose();
        _device?.Dispose();
        _chain = null;
        _context = null;
        _device = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Stop();
            // A drawing thread still stuck in a driver waits on them, and the capture can still signal a frame until
            // that thread lets it go; the finalizer closes them then.
            if (Volatile.Read(ref _renderEnd) != RenderHandedOver)
            {
                _arrived.Dispose();
                _stop.Dispose();
                _deadline.Dispose();
            }
            GC.KeepAlive(_eventProc);
        }

        base.Dispose(disposing);
    }
}
