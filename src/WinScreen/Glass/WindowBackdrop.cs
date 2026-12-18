using Vortice.Direct3D11;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Windows;

namespace WinScreen.Glass;

// Another app's window, live behind Glass: the window the person chose (BackgroundWindows keeps it out of sight,
// parked, where it still draws), or once that is gone the app's largest window on screen, captured on the effect's own
// device at the window's own pace. The app's largest window is looked for again every two seconds while there is none,
// and once the one shown is minimized, hidden or moved to another desktop; until another is found the last frame stays.
internal sealed class WindowBackdrop(string file, nint own) : Backdrop
{
    private readonly string _program = BackdropText.WindowProgram(file);

    private const int LookAgainMilliseconds = 2000, CheckMilliseconds = 500, ChosenLookMilliseconds = 100;
    private nint _window;
    // The window chosen, while it is there: looked for often (one window, cheap), and its capture kept while it is
    // minimized. Restored out of sight, its frames came seconds later after a new capture; now at once.
    private bool _chosenThere, _capturingChosen;
    private int _gapFor;
    private long _lookedAt = long.MinValue / 2, _checkedAt = long.MinValue / 2;
    private bool _paused;
    private bool _mipsStale;
    private global::Windows.Graphics.DirectX.Direct3D11.IDirect3DDevice? _captureDevice;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    private global::Windows.Graphics.SizeInt32 _poolSize;

    internal nint Window => _window;

    public override bool AsksEachRefresh => !_paused && _window != 0;

    private int LookEvery => _chosenThere ? ChosenLookMilliseconds : LookAgainMilliseconds;

    public override int Wait => _window == 0 ? LookEvery : Timeout.Infinite;

    public override void Pause(bool paused) => _paused = paused;

    public override bool Update(ID3D11Device device, ID3D11DeviceContext context)
    {
        if (_window != 0 && Environment.TickCount64 - _checkedAt >= CheckMilliseconds)
        {
            _checkedAt = Environment.TickCount64;
            if (_capturingChosen ? BackgroundWindows.Chosen(file) != _window : !WindowStack.Shown(_window)) StopCapture();
        }
        if (_window == 0)
        {
            if (Environment.TickCount64 - _lookedAt < LookEvery) return false;
            _lookedAt = Environment.TickCount64;
            // The chosen window, waited for while it is minimized (it is restored as it is hidden), never swapped for another.
            nint? chosen = BackgroundWindows.Chosen(file);
            if (chosen == own) chosen = null;
            _chosenThere = chosen is not null;
            if ((chosen is { } window ? WindowStack.Shown(window) ? window : null : Find(_program, own)) is not { } found) return false;
            StartCapture(device, found);
            _capturingChosen = _chosenThere;
        }
        if (Hz != _gapFor) SetCaptureGap();
        Direct3D11CaptureFrame? next = null;
        while (_pool!.TryGetNextFrame() is { } newer)
        {
            next?.Dispose();
            next = newer;
        }
        if (next is null || _paused || User32.IsIconic(_window))
        {
            next?.Dispose();
            // Shown smaller now than when its last frame came (a still window sends no more): its smaller copies are made late.
            if (!_mipsStale || Detail <= 0 || View is null) return false;
            context.GenerateMips(View);
            _mipsStale = false;
            return true;
        }
        using (next)
        {
            var size = new Size(next.ContentSize.Width, next.ContentSize.Height);
            if (size.Width < 1 || size.Height < 1) return false;
            if (next.ContentSize.Width != _poolSize.Width || next.ContentSize.Height != _poolSize.Height)
            {
                _poolSize = next.ContentSize;
                _pool.Recreate(_captureDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _poolSize);
            }
            using ID3D11Texture2D frame = WgcInterop.Texture(next);
            (int width, int height) = ContentOverlay.Copyable(size, new Size((int)frame.Description.Width, (int)frame.Description.Height));
            if (Texture is null || Size != new Size(width, height)) Allocate(device, new Size(width, height));
            context.CopySubresourceRegion(Texture!, 0, 0, 0, 0, frame, 0, new Vortice.Mathematics.Box(0, 0, 0, width, height, 1));
            if (Detail > 0) context.GenerateMips(View!);
            _mipsStale = Detail <= 0;
        }
        return true;
    }

    // The app's largest window on screen, never the window under Glass itself.
    internal static nint? Find(string program, nint own)
    {
        StackedWindow? best = null;
        foreach (StackedWindow window in WindowStack.Read())
            if (window.Handle != own && string.Equals(WindowInfo.ProgramOf(window.Handle), program, StringComparison.OrdinalIgnoreCase) &&
                (best is null || Area(window.Bounds) > Area(best.Value.Bounds)))
                best = window;
        return best?.Handle;
    }

    private static long Area(Rectangle bounds) => (long)bounds.Width * bounds.Height;

    private void StartCapture(ID3D11Device device, nint window)
    {
        _captureDevice ??= WgcInterop.Device(device);
        GraphicsCaptureItem item;
        // Windows refuses some windows (another user's, a protected one): said as a background that can't be shown.
        try { item = WgcInterop.Item(window); }
        catch (Exception refused) when (refused is UnauthorizedAccessException or InvalidCastException or ArgumentException)
        {
            throw new NotSupportedException("Windows won't capture this window.", refused);
        }
        _poolSize = item.Size;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_captureDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _poolSize);
        _session = _pool.CreateCaptureSession(item);
        if (global::Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsCursorCaptureEnabled"))
            _session.IsCursorCaptureEnabled = false;
        CaptureBorder.TryHide(_session, wait: 0);
        _gapFor = 0;
        SetCaptureGap();
        _session.StartCapture();
        _window = window;
    }

    // Without it Windows sends about 60 frames a second, whatever the display's rate.
    private void SetCaptureGap()
    {
        _gapFor = Hz;
        if (Hz <= 0 || !WgcInterop.CaptureGapSupported || _session is not { } session) return;
        try { session.MinUpdateInterval = WgcInterop.CaptureGap(Hz); }
        catch (System.Runtime.InteropServices.COMException failure) { Diagnostics.Log.Swallowed(failure); }
    }

    private void StopCapture()
    {
        try { _session?.Dispose(); } catch (System.Runtime.InteropServices.COMException caught) { Diagnostics.Log.Swallowed(caught); }
        try { _pool?.Dispose(); } catch (System.Runtime.InteropServices.COMException caught) { Diagnostics.Log.Swallowed(caught); }
        (_session, _pool, _window, _capturingChosen) = (null, null, 0, false);
    }

    public override void Dispose()
    {
        StopCapture();
        _captureDevice?.Dispose();
        _captureDevice = null;
        base.Dispose();
    }
}
