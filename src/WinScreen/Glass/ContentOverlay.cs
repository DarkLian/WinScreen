using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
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

internal enum ContentLook { Glass, Dark }

internal readonly record struct ContentLevels(float Background, float Text, float FadeRange = 1, bool Plain = false,
    GlassText TextColor = GlassText.AsItIs, float Shadow = 1, int ShadowWidth = Settings.TextShadowLevels.Width, float DarkPage = 0.1f, float DarkText = 1, float DarkColors = 0);

internal sealed unsafe class ContentOverlay : Form
{
    private const long NoRedirectionBitmap = 0x200000;
    internal const uint SoftwareRendererVendor = 0x1414; // Microsoft: the Basic Render Driver.
    private const uint OutOfContext = 0, LocationChange = 0x800B, Foreground = 0x0003, Reorder = 0x8004;
    private const uint MinimizeStart = 0x0016, MinimizeEnd = 0x0017, Cloaked = 0x8017, Uncloaked = 0x8018;

    private readonly nint _source;
    private readonly ContentLook _look;
    private readonly PageReader _page = new();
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
    private volatile bool _stopping;
    private long _retryAfter;
    private int _retryWait = RetryMilliseconds;
    private System.Windows.Forms.Timer? _retry;
    private volatile StrongBox<ContentLevels> _levels;
    private volatile bool _changed;
    private volatile Settings.KeptArea[] _kept;
    private volatile KeptAreaFollower? _follower;
    private volatile bool _leaveAlreadyDark;
    private volatile BackdropSet? _backdrop;
    private volatile BackdropChoice? _showing;
    private volatile int _showingAt = -1;
    private const int NoJump = -1, NextOne = int.MaxValue;
    private int _jump = NoJump;
    private volatile bool _hidden;
    private volatile bool _audible;
    private volatile bool _held;
    private Thread? _renderer;

    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private ID3D11ComputeShader? _stats, _composite, _backdropShader;
    private ID3D11Buffer? _options, _place;
    private ID3D11SamplerState? _edge, _repeat;
    private IDXGISwapChain1? _chain;
    private nint _composition, _target, _visual;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    internal bool BorderShown { get; private set; }
    private global::Windows.Graphics.DirectX.Direct3D11.IDirect3DDevice? _captureDevice;

    public ContentOverlay(nint source, ContentLook look, ContentLevels levels, bool leaveAlreadyDark = true, BackdropSet? backdrop = null,
        Settings.KeptArea[]? kept = null)
    {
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

    // With the file or link that couldn't be opened or stopped playing, and whether it is a file that isn't there.
    public event Action<string, bool>? BackdropFailed;

    public event Action? CameForward;

    // Whether this window or one it owns is the one in front, each time another window comes to the front;
    // WinScreen's own windows (its menus, Settings) change nothing.
    public event Action<bool>? FrontChanged;

    public BackdropSet? Background => _backdrop;

    // The one of the set showing now.
    public BackdropChoice? Showing => _showing;

    public int ShowingAt => _showing is null ? -1 : _showingAt;

    // One of the set now, or its next one for null.
    public void Jump(int? index)
    {
        Interlocked.Exchange(ref _jump, index ?? NextOne);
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

    public void SetOpacity(byte alpha)
    {
        if (IsHandleCreated) User32.SetLayeredWindowAttributes(Handle, 0, alpha, User32.LWA_ALPHA);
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
        if (_stopping || IsDisposed)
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
        _stats = _device!.CreateComputeShader(StatsCode.Value);
        _composite = _device.CreateComputeShader(CompositeCode.Value);
        _backdropShader = _device.CreateComputeShader(BackdropCode.Value);
        _options = _device.CreateBuffer(new BufferDescription((uint)sizeof(Options), BindFlags.ConstantBuffer, ResourceUsage.Default));
        _place = _device.CreateBuffer(new BufferDescription(48, BindFlags.ConstantBuffer, ResourceUsage.Default));
        _edge = _device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp));
        _repeat = _device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Wrap));

        using var factory = CreateDXGIFactory1<IDXGIFactory2>();
        _chain = factory.CreateSwapChainForComposition(_device, new SwapChainDescription1
        {
            Width = (uint)size.Width, Height = (uint)size.Height, Format = Format.R8G8B8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0), BufferUsage = Usage.RenderTargetOutput, BufferCount = 2,
            SwapEffect = SwapEffect.FlipSequential, Scaling = Scaling.Stretch, AlphaMode = AlphaMode.Premultiplied,
        });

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
        ID3D11Texture2D? cache = null, tiles = null, output = null, staging = null, final = null;
        ID3D11ShaderResourceView? cacheView = null, outputRead = null;
        ID3D11RenderTargetView? cacheTarget = null;
        ID3D11UnorderedAccessView? tilesView = null, outputView = null, finalView = null;
        Backdrop? backdrop = null, leaving = null, rereading = null;
        BackdropChoice? left = null;
        BackdropSet? shown = null;
        var turns = new Turns();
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
                TimeSpan wait = Milliseconds(backdrop?.Wait ?? Timeout.Infinite);
                if (backdrop is { AsksEachRefresh: true }) wait = Sooner(wait, TimeSpan.FromSeconds(1.0 / hz));
                // Nothing could be opened: a drive or the internet may come back, so it is tried again now and then.
                if (backdrop is null && !_hidden && !_held && turns.RetryAt != long.MaxValue)
                    wait = Milliseconds((int)Math.Clamp(turns.RetryAt - Environment.TickCount64, 1, int.MaxValue));
                // Hidden or held, nothing changes until it shows again.
                if (backdrop is not null && !_hidden && !_held && turns.ChangeAt != long.MaxValue)
                    wait = Sooner(wait, Milliseconds((int)Math.Clamp(turns.ChangeAt - Environment.TickCount64, 1, int.MaxValue)));
                if (WaitForWork(wait) == 1)
                    break;

                bool redraw = false;
                bool changed = _changed;
                _changed = false;
                BackdropSet? chosen = _backdrop;
                // A new fit, volume, speed, order, switch or minutes is taken as it is: opening the file again would start
                // a video over.
                if (!Equals(chosen, shown))
                {
                    if (!(chosen?.SameItems(shown) ?? shown is null))
                    {
                        backdrop?.Dispose();
                        leaving?.Dispose();
                        leaving = null;
                        turns = new Turns(chosen is { Items.Count: > 0 } && _look == ContentLook.Glass
                            ? new BackdropSequence(chosen.Items.Count, chosen.Order, Random.Shared) : null);
                        backdrop = chosen is null ? null : OpenNext(chosen, turns);
                        if (chosen is null && _showing is not null)
                        {
                            changed |= _showing.Glass is not null;
                            _showing = null;
                            _showingAt = -1;
                        }
                    }
                    else if (chosen is not null && shown is not null)
                    {
                        // What shows plays on; a new order or switch is for the ones after it.
                        if (chosen.Order != shown.Order && turns.Sequence is not null)
                        {
                            turns.Sequence = new BackdropSequence(chosen.Items.Count, chosen.Order, Random.Shared);
                            if (turns.Showing >= 0) turns.Sequence.After(turns.Showing);
                        }
                        if (backdrop is not null && turns.Showing >= 0)
                        {
                            BackdropChoice now = chosen.Items[turns.Showing];
                            changed |= now.Glass != _showing?.Glass;
                            _showing = now;
                            if (chosen.PlaysOnce != shown.PlaysOnce) backdrop.PlayOnce(chosen.PlaysOnce);
                            // New minutes count from now, so the one showing isn't cut off.
                            if (turns.Seen && (chosen.Minutes != shown.Minutes || chosen.Switch != shown.Switch))
                                turns.Since = Environment.TickCount64;
                            turns.ChangeAt = chosen.StayMilliseconds(now) is { } stay ? turns.Since + stay : long.MaxValue;
                        }
                    }
                    shown = chosen;
                    redraw = true;
                }
                if (backdrop is null && shown is not null && !_hidden && !_held && Environment.TickCount64 >= turns.RetryAt)
                {
                    turns.Failed = 0;
                    backdrop = OpenNext(shown, turns);
                }
                int jump = shown is { Items.Count: > 1 } && !_hidden && !_held ? Interlocked.Exchange(ref _jump, NoJump) : NoJump;
                bool jumped = jump == NextOne || jump >= 0 && jump < shown!.Items.Count && jump != turns.Showing;
                if (jumped && jump != NextOne) turns.Sequence?.Ask(jump);
                // The next of a set: the video played through, or its time is up. The last one's picture stays until the
                // next has one, so no plain Glass shows in between.
                if (backdrop is not null && shown is { Items.Count: > 1 } && !_hidden && !_held &&
                    (jumped || backdrop.Ended || Environment.TickCount64 >= turns.ChangeAt))
                {
                    if (backdrop.View is not null)
                    {
                        leaving?.Dispose();
                        (leaving, left) = (backdrop, _showing);
                        leaving.Sound(0);
                        leaving.Pause(true);
                    }
                    else backdrop.Dispose();
                    backdrop = OpenNext(shown, turns);
                    redraw = true;
                }
                // A new fit, or another display, may need more or less of a picture than was kept.
                if (backdrop is { View: not null } && leaving is null && _showing is { } wanted && AgainFrom(backdrop, wanted, turns) is { } again)
                {
                    (leaving, left) = (backdrop, wanted);
                    backdrop = rereading = again;
                }
                if (backdrop is not null)
                {
                    try
                    {
                        backdrop.Pause(_hidden || _held);
                        backdrop.Sound(_audible && !_hidden && !_held ? _showing?.Volume ?? 0 : 0);
                        backdrop.Speed(_showing?.Speed ?? 100);
                        if (backdrop.Update(_device!, _context!))
                        {
                            redraw = true;
                            turns.Failed = 0;
                            turns.RetryWait = Turns.FirstRetry;
                            // Its time counts from when it shows, not from when its link was asked for.
                            if (!turns.Seen)
                            {
                                turns.Seen = true;
                                turns.Since = Environment.TickCount64;
                                if (shown is not null && _showing is { } item)
                                    turns.ChangeAt = shown.StayMilliseconds(item) is { } stay ? turns.Since + stay : long.MaxValue;
                            }
                        }
                        if (backdrop is VideoBackdrop { Failed: true }) throw new NotSupportedException();
                        if (leaving is not null && backdrop.View is not null)
                        {
                            leaving.Dispose();
                            leaving = null;
                            rereading = null;
                            redraw = true;
                        }
                    }
                    catch (Exception failure) when (ReferenceEquals(backdrop, rereading) && leaving is not null &&
                                                    failure is NotSupportedException)
                    {
                        // What shows stays when its file can't be read again for a new fit or display.
                        Diagnostics.Log.Swallowed(failure);
                        backdrop.Dispose();
                        (backdrop, leaving, rereading) = (leaving, null, null);
                    }
                    catch (Exception failure) when (failure is SharpGen.Runtime.SharpGenException or COMException or NotSupportedException
                                                        or InvalidOperationException or ArgumentException)
                    {
                        Diagnostics.Log.Error("effect.backdropFailed", failure);
                        backdrop.Dispose();
                        Report(_showing, failure);
                        turns.Failed++;
                        // With others in the set, the next one shows instead.
                        backdrop = shown is null ? null : OpenNext(shown, turns);
                        redraw = true;
                    }
                }
                if (backdrop is null && leaving is not null)
                {
                    leaving.Dispose();
                    leaving = null;
                    redraw = true;
                }

                // OpenNext asks for its own levels to be drawn after this pass took the request: taken here, or a still
                // window kept the last one's levels until it drew again.
                if (_changed)
                {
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
                        // for that keeps a followed video from lagging a frame behind while the page moves.
                        if (_follower is { Holding: true, Moving: true } follower)
                        {
                            follower.WaitFor(follower.Ask(), 10);
                            _changed = false;
                        }
                        var content = new Size(next.ContentSize.Width, next.ContentSize.Height);
                        if (content.Width >= 16 && content.Height >= 16)
                        {
                            if (content != size)
                            {
                                size = content;
                                DisposeAll(cache, tiles, output, staging, final, cacheView, cacheTarget, outputRead, tilesView, outputView, finalView);
                                int columns = size.Width / PageReader.Tile, rows = size.Height / PageReader.Tile;
                                cache = _device!.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)size.Width, (uint)size.Height, 1, 1,
                                    BindFlags.ShaderResource | BindFlags.RenderTarget));
                                cacheView = _device.CreateShaderResourceView(cache);
                                cacheTarget = _device.CreateRenderTargetView(cache);
                                tiles = _device.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, (uint)columns, (uint)rows, 1, 1, BindFlags.UnorderedAccess));
                                tilesView = _device.CreateUnorderedAccessView(tiles);
                                staging = _device.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, (uint)columns, (uint)rows, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
                                output = _device.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm, (uint)size.Width, (uint)size.Height, 1, 1, BindFlags.UnorderedAccess | BindFlags.ShaderResource));
                                outputView = _device.CreateUnorderedAccessView(output);
                                outputRead = _device.CreateShaderResourceView(output);
                                final = null;
                                finalView = null;
                                // A lost graphics card fails here and at Present without throwing: the effect would stay frozen.
                                _chain!.ResizeBuffers(2, (uint)size.Width, (uint)size.Height, Format.R8G8B8A8_UNorm, SwapChainFlags.None).CheckError();
                                _pool.Recreate(_captureDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, next.ContentSize);
                                _page.Reset();
                                Size newSize = size;
                                Post(() => { if (!IsDisposed) ClientSize = newSize; });
                            }

                            using (var texture = WgcInterop.Texture(next))
                            {
                                // Just after the window grew, a frame says it holds more than its surface, which still has the
                                // pool's old size: a copy past the surface's edge is undefined (D3D11 drops it, and a blank frame
                                // showed). What the surface has is copied and the rest shows the page until the next frame.
                                (int width, int height) = Copyable(size, new Size((int)texture.Description.Width, (int)texture.Description.Height));
                                if (width < size.Width || height < size.Height)
                                {
                                    (float r, float g, float b) = _page.Page;
                                    _context!.ClearRenderTargetView(cacheTarget!, new Vortice.Mathematics.Color4(r, g, b, 1));
                                }
                                _context!.CopySubresourceRegion(cache, 0, 0, 0, 0, texture, 0, new Vortice.Mathematics.Box(0, 0, 0, width, height, 1));
                            }
                            Process(size, cacheView!, tilesView!, tiles!, staging!, outputView!);
                            Frames++;
                            drawn = true;
                            redraw = true;
                            changed = false;
                        }
                    }

                if (changed && drawn)
                {
                    Process(size, cacheView!, tilesView!, tiles!, staging!, outputView!);
                    redraw = true;
                }

                // Only a window with a background needs somewhere to put the two together.
                if ((leaving ?? backdrop)?.View is null)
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
                    Present(size, output!, outputRead!, final, finalView, leaving ?? backdrop, leaving is not null ? left : _showing);
            }
        }
        catch (Exception failure) when (failure is SharpGen.Runtime.SharpGenException or COMException or ObjectDisposedException or InvalidOperationException)
        {
            if (!_stopping)
                Post(() => Failed?.Invoke(Localization.UiText.T("errors.glass.stopped")));
        }
        finally
        {
            backdrop?.Dispose();
            leaving?.Dispose();
            DisposeAll(cache, tiles, output, staging, final, cacheView, cacheTarget, outputRead, tilesView, outputView, finalView);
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

    private static TimeSpan Milliseconds(int wait) => wait == Timeout.Infinite ? Timeout.InfiniteTimeSpan : TimeSpan.FromMilliseconds(wait);

    private static TimeSpan Sooner(TimeSpan wait, TimeSpan other) =>
        wait == Timeout.InfiniteTimeSpan ? other : other == Timeout.InfiniteTimeSpan || wait < other ? wait : other;

    internal static (int Width, int Height) Copyable(Size content, Size surface) =>
        (Math.Min(content.Width, surface.Width), Math.Min(content.Height, surface.Height));

    // Where the drawing thread is in a set: which shows, when the next is due, how many failed in a row, and when to try
    // again once none opened, each time after twice as long.
    private sealed class Turns(BackdropSequence? sequence = null)
    {
        public BackdropSequence? Sequence = sequence;
        public int Showing = -1;
        public bool Seen;
        public (Backdrop? Backdrop, BackdropFit Fit, Size Displays) Asked;
        public long Since;
        public const int FirstRetry = 5_000, LongestRetry = 300_000;
        public int RetryWait = FirstRetry;
        public long RetryAt = long.MaxValue;
        public long ChangeAt = long.MaxValue;
        public int Failed;
    }

    private Backdrop? OpenNext(BackdropSet set, Turns turns)
    {
        turns.Seen = false;
        turns.RetryAt = long.MaxValue;
        while (turns.Sequence is { } sequence && turns.Failed < set.Items.Count)
        {
            turns.Showing = sequence.Next();
            BackdropChoice item = set.Items[turns.Showing];
            _showingAt = turns.Showing;
            // Its own Glass levels are drawn from the next frame on, which a still window doesn't send.
            if (item.Glass != _showing?.Glass) _changed = true;
            _showing = item;
            turns.Since = Environment.TickCount64;
            turns.ChangeAt = set.StayMilliseconds(item) is { } stay ? turns.Since + stay : long.MaxValue;
            try
            {
                return Backdrop.Open(item, once: set.PlaysOnce);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException
                                                or NotSupportedException or ExternalException)
            {
                Diagnostics.Log.Error("effect.backdropFailed", failure);
                Report(item, failure);
                turns.Failed++;
            }
        }
        if (_showing?.Glass is not null) _changed = true;
        _showing = null;
        turns.ChangeAt = long.MaxValue;
        if (turns.Sequence is not null)
        {
            turns.RetryAt = Environment.TickCount64 + turns.RetryWait;
            turns.RetryWait = Math.Min(turns.RetryWait * 2, Turns.LongestRetry);
        }
        return null;
    }

    // What shows isn't asked about again until the fit or the displays change.
    private static Backdrop? AgainFrom(Backdrop backdrop, BackdropChoice item, Turns turns)
    {
        var asked = (backdrop, item.Fit, SystemInformation.VirtualScreen.Size);
        if (turns.Asked == asked) return null;
        turns.Asked = asked;
        try
        {
            return backdrop.Again(item);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException
                                            or NotSupportedException or ExternalException)
        {
            Diagnostics.Log.Swallowed(failure);
            return null;
        }
    }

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

    private void Present(Size size, ID3D11Texture2D output, ID3D11ShaderResourceView outputRead, ID3D11Texture2D? final,
        ID3D11UnorderedAccessView? finalView, Backdrop? backdrop, BackdropChoice? item)
    {
        var context = _context!;
        ID3D11Texture2D shown = output;
        if (backdrop?.View is { } picture && item is { } choice && final is not null && finalView is not null)
        {
            RectangleF place = BackdropChoice.Place(choice.Fit, backdrop.Size, size);
            float detail = choice.Fit == BackdropFit.Tile ? 0
                : MathF.Max(0, MathF.Log2(MathF.Max(backdrop.Size.Width / place.Width, backdrop.Size.Height / place.Height)));
            (float pr, float pg, float pb) = _page.Page;
            var where = new Place
            {
                X = place.X, Y = place.Y, Width = place.Width, Height = place.Height,
                Tile = choice.Fit == BackdropFit.Tile ? 1 : 0, Detail = detail, Brightness = Math.Clamp(choice.Brightness, 0, 100) / 100f,
                PageR = pr, PageG = pg, PageB = pb,
                Flip = Flips(Effective()) ? 1 : 0,
            };
            context.UpdateSubresource(in where, _place!);
            context.CSSetShader(_backdropShader);
            context.CSSetConstantBuffer(0, _place);
            context.CSSetShaderResource(0, outputRead);
            context.CSSetShaderResource(1, picture);
            context.CSSetSampler(0, _edge);
            context.CSSetSampler(1, _repeat);
            context.CSSetUnorderedAccessView(0, finalView);
            context.Dispatch((uint)(size.Width + 15) / 16, (uint)(size.Height + 15) / 16, 1);
            context.CSSetUnorderedAccessView(0, null);
            context.CSSetShaderResource(0, null);
            context.CSSetShaderResource(1, null);
            shown = final;
        }
        using (var back = _chain!.GetBuffer<ID3D11Texture2D>(0))
            context.CopyResource(back, shown);
        _chain.Present(0, PresentFlags.None).CheckError(); // Covered (occluded) is a success code and passes.
        Presents++;
    }

    private void Process(Size size, ID3D11ShaderResourceView cacheView, ID3D11UnorderedAccessView tilesView, ID3D11Texture2D tiles,
        ID3D11Texture2D staging, ID3D11UnorderedAccessView outputView)
    {
        var context = _context!;
        int columns = size.Width / PageReader.Tile, rows = size.Height / PageReader.Tile;
        context.CSSetShader(_stats);
        context.CSSetShaderResource(0, cacheView);
        context.CSSetUnorderedAccessView(0, tilesView);
        context.Dispatch((uint)columns, (uint)rows, 1);
        context.CSSetUnorderedAccessView(0, null);
        context.CSSetShaderResource(0, null);
        // This frame's own page colour. A still window sends a single frame, so it can't lag behind. The statistics
        // are small and take well under a millisecond, so waiting for them is cheap.
        context.CopyResource(staging, tiles);
        ReadPage(staging, columns, rows);

        (float pr, float pg, float pb) = _page.Page;
        ContentLevels levels = Effective();
        bool dark = _look == ContentLook.Dark;
        var options = new Options
        {
            Background = dark ? levels.DarkPage : levels.Background, Text = dark ? levels.DarkText : levels.Text,
            FadeRange = dark ? levels.DarkColors : levels.FadeRange, Shadow = dark || levels.Plain ? 0 : levels.Shadow,
            Mode = dark ? 2 : levels.Plain ? 1 : 0, AlreadyDark = _leaveAlreadyDark && _page.AlreadyDark ? 1 : 0,
            PageR = pr, PageG = pg, PageB = pb, Flip = Flips(levels) ? 1 : 0,
        };
        Settings.KeptArea[] kept = _kept;
        Rectangle?[]? places = _follower?.PlacesFor(kept);
        float scale = User32.GetDpiForWindow(_source) is var dpi and > 0 ? dpi / 96f : 1;
        int count = 0;
        for (int i = 0; i < kept.Length; i++)
        {
            if (count == Options.MostAreas) break;
            Rectangle place = places?[i] is { } now ? Rectangle.Intersect(now, new Rectangle(Point.Empty, size)) : kept[i].In(size, scale);
            if (place.IsEmpty) continue;
            options.Areas[count * 4] = place.Left;
            options.Areas[count * 4 + 1] = place.Top;
            options.Areas[count * 4 + 2] = place.Right;
            options.Areas[count * 4 + 3] = place.Bottom;
            count++;
        }
        options.KeptCount = count;
        options.ShadowWidth = levels.ShadowWidth * scale;
        context.UpdateSubresource(in options, _options!);
        context.CSSetConstantBuffer(0, _options);
        context.CSSetShaderResource(0, cacheView);
        context.CSSetShader(_composite);
        context.CSSetUnorderedAccessView(0, outputView);
        context.Dispatch((uint)(size.Width + 15) / 16, (uint)(size.Height + 15) / 16, 1);
        context.CSSetUnorderedAccessView(0, null);
        context.CSSetShaderResource(0, null);
    }

    private TileStats[] _tileStats = [];

    // Compiled once a run, not once a window: the code doesn't depend on the device.
    private static readonly Lazy<byte[]> StatsCode = new(() => Compiled(ContentShaders.Stats, "Stats", "stats")),
        CompositeCode = new(() => Compiled(ContentShaders.Composite, "Composite", "composite")),
        BackdropCode = new(() => Compiled(ContentShaders.Backdrop, "Backdrop", "backdrop"));

    private static byte[] Compiled(string source, string entry, string name)
    {
        // d3dcompiler_47 from System32 only, never one beside the program.
        Pip.D3D11Renderer.EnsureCompiler();
        return Compiler.Compile(source, entry, name, "cs_5_0").ToArray();
    }

    private void ReadPage(ID3D11Texture2D staging, int columns, int rows)
    {
        MappedSubresource map = _context!.Map(staging, 0, MapMode.Read);
        // Reused: at 1440p a frame's tiles are about 300 KB, a large-object allocation every frame otherwise.
        if (_tileStats.Length < columns * rows) _tileStats = new TileStats[columns * rows];
        TileStats[] stats = _tileStats;
        try
        {
            for (int y = 0; y < rows; y++)
            {
                var row = (Half*)((byte*)map.DataPointer + y * map.RowPitch);
                for (int x = 0; x < columns; x++)
                {
                    float a = (float)row[x * 4 + 3];
                    bool busy = a >= 1.5f;
                    stats[y * columns + x] = new TileStats((float)row[x * 4], (float)row[x * 4 + 1], (float)row[x * 4 + 2], busy ? a - 2 : a, busy);
                }
            }
        }
        finally
        {
            _context.Unmap(staging, 0);
        }

        _page.Read(stats.AsSpan(0, columns * rows));
    }

    // The window's levels, or the ones of the picture or video showing when it has its own.
    private ContentLevels Effective()
    {
        ContentLevels levels = _levels.Value;
        if (_look != ContentLook.Glass || levels.Plain || _showing?.Glass is not { } own) return levels;
        return levels with { Background = own.Page, Text = own.Text, FadeRange = own.FadeRange, TextColor = own.TextColor, Shadow = own.Shadow, ShadowWidth = own.ShadowWidth };
    }

    private bool Flips(ContentLevels levels) => _look == ContentLook.Glass && !levels.Plain && levels.TextColor switch
    {
        GlassText.Light => _page.Light,
        GlassText.Dark => !_page.Light,
        _ => false,
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct Place
    {
        public float X, Y, Width, Height;
        public float Tile, Detail, Brightness, Unused2;
        public float PageR, PageG, PageB, Flip;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct Options
    {
        public float Background, Text, FadeRange, Shadow;
        public const int MostAreas = 8;
        public float Mode, AlreadyDark, KeptCount, ShadowWidth;
        public float PageR, PageG, PageB, Flip;
        public fixed float Areas[MostAreas * 4];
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
        foreach (nint hook in _hooks)
            if (hook != 0)
                User32.UnhookWinEvent(hook);
        _hooks.Clear();
        _follower?.Dispose();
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
        _options?.Dispose();
        _place?.Dispose();
        _edge?.Dispose();
        _repeat?.Dispose();
        _backdropShader?.Dispose();
        _stats?.Dispose();
        _composite?.Dispose();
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
