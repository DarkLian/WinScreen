using System.Diagnostics;
using Windows.Foundation.Metadata;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinScreen.Settings;
using WinScreen.Windows;

namespace WinScreen.Pip;

// Free-threaded capture publishes only the newest owned frame. One worker owns all GPU operations.
internal sealed class WgcCaptureSession : IPipCaptureBackend
{
    private sealed class Frame(Direct3D11CaptureFrame value, int generation) : IDisposable
    {
        private Direct3D11CaptureFrame? _value = value;
        internal Direct3D11CaptureFrame Value => _value!;
        internal int Generation { get; } = generation;
        internal long Arrival { get; } = Stopwatch.GetTimestamp();
        public void Dispose() => Interlocked.Exchange(ref _value, null)?.Dispose();
    }
    private sealed record View(Size Client, Rectangle Destination, Rectangle Crop, byte Opacity,
        Rectangle? Selection, bool Visible, int SourceHz, int TargetHz, int FrameRate, PipScaling Scaling, ViewTurn Turn = default,
        ViewLook Look = default)
    {
        // In the capture's pixels. A new array each time they change, so the record tells a change by reference.
        public Rectangle[] Covers { get; init; } = [];
        // In the capture's pixels too: several parts side by side, or none.
        public Rectangle[] Areas { get; init; } = [];
        public Settings.CoverLook CoverLook { get; init; } = Settings.CoverLook.Default;
    }
    private readonly object _captureGate = new(), _viewGate = new();
    private readonly LatestFrame<Frame> _frames = new();
    private readonly PipWorkerSignal _wake = new();
    private readonly PipPreferences _preferences;
    private readonly PipSource _source;
    private readonly nint _destination, _monitor;
    private readonly bool _software;
    private readonly Thread _worker;
    private View _view;
    private bool _dirty = true;
    private volatile bool _stopping, _frozen;
    private bool _signalGone;
    private volatile PipSessionState _state = PipSessionState.Starting;
    private int _generation;
    private TaskCompletionSource<Bitmap?>? _pictureWanted;
    private ViewRecording? _recording;
    private ChangeAlert? _alert;
    private Size _sourceSize;
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Completion => _completion.Task;
    public PipDiagnostics Diagnostics { get; } = new();
    internal Exception? Failure { get; private set; }
    internal long Started { get; } = Stopwatch.GetTimestamp();
    private long _progress = Stopwatch.GetTimestamp();
    public long LastProgress => Interlocked.Read(ref _progress);

    internal WgcCaptureSession(WindowIdentity identity, nint destination, Size client, nint monitor,
        PipPreferences preferences, int sourceHz, int targetHz, bool software)
        : this(new WindowPipSource(identity), destination, client, monitor, preferences, sourceHz, targetHz, software)
    {
    }

    internal WgcCaptureSession(PipSource source, nint destination, Size client, nint monitor,
        PipPreferences preferences, int sourceHz, int targetHz, bool software, Rectangle[]? covers = null)
    {
        _source = source;
        _destination = destination;
        _monitor = monitor;
        _preferences = preferences;
        _software = software;
        _view = new(client, Rectangle.Empty, Rectangle.Empty, preferences.Alpha, null, true, sourceHz, targetHz,
            preferences.FrameRate, preferences.Scaling) { Covers = covers ?? [] };
        _worker = new Thread(Run) { IsBackground = true, Name = "WinScreen PiP capture" };
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();
    }

    public PipBackendKind Kind => _software ? PipBackendKind.WgcSoftware : PipBackendKind.WgcHardware;
    public PipSessionState State => _state;
    public Size SourceSize { get { lock (_viewGate) return _sourceSize; } }
    private void Change(Func<View, View> update)
    {
        lock (_viewGate)
        {
            View changed = update(_view);
            if (changed == _view || _stopping || _signalGone) return;
            _view = changed; _dirty = true;
            _wake.Set();
        }
    }
    public void SetClient(Size size) => Change(v => v with { Client = size });
    public void SetRefresh(int source, int target) => Change(v => v with { SourceHz = source, TargetHz = target });
    public void SetPacing(int frameRate, PipScaling scaling) => Change(v => v with { FrameRate = frameRate, Scaling = scaling });
    public void SetViewport(Rectangle destination, Rectangle source) => Change(v => v with { Destination = destination, Crop = source });
    public void SetOpacity(byte opacity) => Change(v => v with { Opacity = opacity });
    public void SetVisible(bool visible) => Change(v => v with { Visible = visible });
    public void SetSelection(Rectangle? selection) => Change(v => v with { Selection = selection });
    public void SetTurn(ViewTurn turn) => Change(v => v with { Turn = turn });
    public void SetLook(ViewLook look) => Change(v => v with { Look = look });
    public void SetCovers(Rectangle[] covers) => Change(v => v with { Covers = covers });
    public void SetCoverLook(Settings.CoverLook look) => Change(v => v with { CoverLook = look });
    public void SetAreas(Rectangle[] areas) => Change(v => v with { Areas = areas });

    // The frame the view shows (frozen or not), covers included; null once the capture has ended.
    public Task<Bitmap?> TakePicture()
    {
        lock (_viewGate)
        {
            if (_stopping || _signalGone) return Task.FromResult<Bitmap?>(null);
            _pictureWanted ??= new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _wake.Set();
            return _pictureWanted.Task;
        }
    }

    // This capture's frames go to the recording until it finishes or the capture ends, which finishes it.
    public void SetRecording(ViewRecording? recording)
    {
        lock (_viewGate)
        {
            if (_recording == recording) return;
            if (_stopping || _signalGone) { recording?.Finish(); return; }
            _recording?.Finish();
            _recording = recording;
            _wake.Set();
        }
    }

    // Samples of what the view shows go to the alert, twice a second, until another comes or none.
    public void SetWatch(ChangeAlert? alert) => Volatile.Write(ref _alert, alert);

    // The view goes on passing its state after the capture ends, as when the PC is locked; the worker's signal is
    // gone by then, and using it throws.
    public void SetFrozen(bool frozen)
    {
        lock (_viewGate)
        {
            if (_frozen == frozen) return;
            _frozen = frozen;
            if (!_stopping && !_signalGone) _wake.Set();
        }
    }

    private void Run()
    {
        GraphicsCaptureItem? item = null;
        IDirect3DDevice? winrtDevice = null;
        Direct3D11CaptureFramePool? pool = null;
        GraphicsCaptureSession? session = null;
        D3D11Renderer? renderer = null;
        // The newest frame let go while frozen: Windows sends one only when the window changes, so a window that
        // changed while frozen and then kept still would otherwise stay old in the view after it is unfrozen.
        Frame? held = null;
        int closed = 0;
        void Closed(GraphicsCaptureItem _, object __)
        {
            lock (_viewGate)
            {
                if (_stopping) return;
                Interlocked.Exchange(ref closed, 1); _wake.Set();
            }
        }
        void Arrived(Direct3D11CaptureFramePool sender, object _)
        {
            // Recreate waits for in-flight callbacks. A callback must never wait for the worker's
            // recreation gate, or each waits for the other. The next arrival supplies a fresh frame.
            if (!Monitor.TryEnter(_captureGate)) return;
            try
            {
                if (_stopping) return;
                try
                {
                    Direct3D11CaptureFrame? newest = null;
                    try
                    {
                        // Pool has three slots; never turn a busy producer into an unbounded drain loop.
                        for (int i = 0; i < 3; i++)
                        {
                            var next = sender.TryGetNextFrame();
                            if (next is null) break;
                            Interlocked.Increment(ref Diagnostics.Received);
                            newest?.Dispose();
                            if (newest is not null) Interlocked.Increment(ref Diagnostics.Dropped);
                            newest = next;
                        }
                        if (newest is null) return;
                        Diagnostics.LastArrival = Stopwatch.GetTimestamp();
                        _frames.Publish(new Frame(newest, _generation));
                        newest = null;
                        _wake.Set();
                    }
                    finally { newest?.Dispose(); }
                }
                catch (Exception e)
                {
                    Failure = e;
                    Diagnostics.Exception = e;
                    Diagnostics.Failure = $"Capture callback: {e.GetType().Name} 0x{e.HResult:X8}";
                    _state = PipSessionState.Failed;
                    _wake.Set();
                }
            }
            finally { Monitor.Exit(_captureGate); }
        }
        try
        {
            _source.Require();
            if (!ApiInformation.IsMethodPresent("Windows.Graphics.Capture.Direct3D11CaptureFramePool", "CreateFreeThreaded") ||
                !GraphicsCaptureSession.IsSupported()) throw new NotSupportedException("Windows Graphics Capture unavailable.");
            renderer = new D3D11Renderer(_destination, _monitor, _preferences, Diagnostics, _software);
            winrtDevice = WgcInterop.Device(renderer.Device);
            _source.Require();
            item = _source.CreateItem();
            SizeInt32 size = item.Size;
            if (size.Width <= 0 || size.Height <= 0 || (long)size.Width * size.Height > 67_108_864)
                throw new InvalidOperationException("Invalid capture item dimensions.");
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, size);
            session = pool.CreateCaptureSession(item);
            if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsCursorCaptureEnabled"))
                session.IsCursorCaptureEnabled = _source.ShowsCursor;
            Diagnostics.CaptureBorderHidden = CaptureBorder.TryHide(session);
            if (_preferences.RequireHiddenBorder && !Diagnostics.CaptureBorderHidden)
                throw new InvalidOperationException("A concealed source requires borderless capture.");
            item.Closed += Closed;
            pool.FrameArrived += Arrived;
            var pacer = new PipFramePacer(Stopwatch.Frequency, 60);
            int previousRate = -1, previousSourceHz = -1;
            long cachedTimestamp = 0, cachedArrival = 0;
            long? mismatchedSince = null;
            // The first picture is waited for from the start, or from when a minimized window was last restored.
            long waitingSince = Started;
            bool newCachedFrame = false, needsPresent = false, everPresented = false, readingBack = false;
            // Recording: a frame is drawn for it when the picture changes, at most at its rate; it repeats the last one
            // meanwhile.
            ViewRecording? recordingFor = null;
            bool recordPending = false;
            long lastRecorded = 0;
            ChangeAlert? sampledFor = null;
            long lastSampled = 0;
            int sampledShape = 0;
            session.StartCapture();
            while (!_stopping && Volatile.Read(ref closed) == 0 && _state != PipSessionState.Failed)
            {
                ViewRecording? recordingNow = Volatile.Read(ref _recording);
                _wake.Wait(needsPresent || readingBack || _frames.HasPending ? Math.Max(1, 1000 / Math.Max(15, previousRate))
                    : recordingNow is not null ? Math.Max(1, 500 / recordingNow.Rate) : 100);
                if (_stopping || Volatile.Read(ref closed) != 0) break;
                View view;
                bool dirty;
                lock (_viewGate) { view = _view; dirty = _dirty; _dirty = false; }
                int viewRate = view.FrameRate == 0 ? view.TargetHz : view.FrameRate;
                renderer.ViewScaling = view.Scaling;
                renderer.Turn = view.Turn;
                renderer.Look = view.Look;
                renderer.Areas = view.Areas;
                if (_software) viewRate = Math.Min(viewRate, 30);
                // A recording asked to be faster than the view makes the capture as fast while it records: capture only
                // makes new frames at its own pace, and the recording would repeat them.
                int rate = recordingNow is { RequestedRate: > 0 } asking && asking.RequestedRate > viewRate
                    ? (_software ? Math.Max(viewRate, Math.Min(asking.RequestedRate, 30)) : asking.RequestedRate) : viewRate;
                if (rate != previousRate || view.SourceHz != previousSourceHz)
                {
                    pacer.SetRate(rate);
                    if (renderer.Capabilities.MinUpdateIntervalSupported)
                        session.MinUpdateInterval = WgcInterop.CaptureGap(Math.Max(rate, view.SourceHz));
                    previousRate = rate; previousSourceHz = view.SourceHz;
                }
                bool sourcePaused = _source.IsMinimized;
                if (sourcePaused) waitingSince = Stopwatch.GetTimestamp();
                bool ready = renderer.ReadyForWork(), submitted = false;
                if (renderer.SetCovers(view.Covers, view.CoverLook)) { submitted = true; needsPresent = true; recordPending = true; }
                // Retain the capture buffer until EndWork has flushed its copy commands.
                Frame? taken = ready ? _frames.Take() : null;
                // A session started while frozen still takes its first frame, so there is a picture to keep.
                if (_frozen && renderer.HasFrame)
                {
                    if (taken is not null) { held?.Dispose(); held = taken; }
                    taken = null;
                }
                else if (taken is null)
                {
                    if (ready) { taken = held; held = null; }
                }
                else { held?.Dispose(); held = null; }
                using Frame? owned = taken;
                if (owned is not null && owned.Generation == _generation)
                {
                    var frame = owned.Value;
                    SizeInt32 content = frame.ContentSize;
                    if (sourcePaused || content.Width <= 0 || content.Height <= 0)
                    {
                        Interlocked.Increment(ref Diagnostics.Dropped);
                    }
                    else if (content.Width != size.Width || content.Height != size.Height)
                    {
                        // Discard this frame: its surface may still have the old allocation size.
                        owned.Dispose();
                        lock (_captureGate)
                        {
                            _generation++;
                            _frames.Take()?.Dispose();
                            if (content.Width <= 0 || content.Height <= 0 ||
                                content.Width > 16384 || content.Height > 16384 || (long)content.Width * content.Height > 67_108_864)
                                throw new InvalidOperationException("Invalid resized capture dimensions.");
                            size = content;
                            pool.Recreate(winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, size);
                        }
                    }
                    else
                    {
                        using var texture = WgcInterop.Texture(frame);
                        var description = texture.Description;
                        if (content.Width > description.Width || content.Height > description.Height)
                        {
                            // Recreate can race the compositor's resize. ContentSize alone does not
                            // prove that this surface belongs to the new allocation generation.
                            Interlocked.Increment(ref Diagnostics.Dropped);
                            mismatchedSince ??= Stopwatch.GetTimestamp();
                            if (Stopwatch.GetElapsedTime(mismatchedSince.Value).TotalSeconds > 5)
                                throw new TimeoutException("Capture surfaces never reached their reported content size.");
                        }
                        else
                        {
                            mismatchedSince = null;
                            if (newCachedFrame) Interlocked.Increment(ref Diagnostics.Dropped);
                            renderer.Cache(texture, new Size(content.Width, content.Height));
                            submitted = true;
                            lock (_viewGate) _sourceSize = renderer.SourceSize;
                            cachedTimestamp = frame.SystemRelativeTime.Ticks;
                            cachedArrival = owned.Arrival;
                            newCachedFrame = true;
                            needsPresent = true;
                            recordPending = true;
                        }
                    }
                }
                needsPresent |= dirty;
                if (ready && renderer.HasFrame && view.Visible && needsPresent && view.Destination.Width > 0 &&
                    view.Destination.Height > 0 && (dirty || pacer.Accept(Stopwatch.GetTimestamp())))
                {
                    bool presented = renderer.Render(view.Client, PipRenderGeometry.Fitted(view.Client, view.Destination), view.Crop, view.Opacity,
                        view.Selection, cachedTimestamp, newCachedFrame, true, cachedArrival);
                    submitted = true;
                    if (presented)
                    {
                        if (newCachedFrame) Diagnostics.Accepted++;
                        everPresented = true;
                        needsPresent = false;
                        newCachedFrame = false;
                        _state = PipSessionState.Live;
                        if (_software) Diagnostics.Capabilities = renderer.Capabilities with { WarpUsable = true };
                    }
                }
                TaskCompletionSource<Bitmap?>? wanted;
                lock (_viewGate) wanted = _pictureWanted;
                if (wanted is not null && renderer.HasFrame)
                {
                    if (!readingBack)
                    {
                        renderer.BeginReadBack();
                        readingBack = submitted = true;
                    }
                    else if (renderer.TryReadBack() is { } picture)
                    {
                        lock (_viewGate) _pictureWanted = null;
                        readingBack = false;
                        if (!wanted.TrySetResult(picture)) picture.Dispose();
                    }
                }
                ViewRecording? recording;
                lock (_viewGate)
                {
                    if (_recording is { Finished: true }) _recording = null;
                    recording = _recording;
                }
                if (recording != recordingFor)
                {
                    renderer.StopRecording();
                    recordingFor = recording;
                    recordPending = true;
                }
                recordPending |= dirty;
                if (recording is not null && renderer.HasFrame)
                {
                    renderer.CollectRecording(recording);
                    // A little early is fine: the recording takes the newest frame at each of its own ticks.
                    if (ready && recordPending && Stopwatch.GetTimestamp() - lastRecorded >= recording.Period * 3 / 4)
                    {
                        int recordRate = recording.RequestedRate > 0 ? recording.RequestedRate : viewRate;
                        if (renderer.DrawRecording(recording.FrameSize(renderer.Shown(view.Crop), recordRate), view.Crop))
                        {
                            recordPending = false;
                            lastRecorded = Stopwatch.GetTimestamp();
                            submitted = true;
                        }
                    }
                }
                ChangeAlert? alert = Volatile.Read(ref _alert);
                if (alert != sampledFor)
                {
                    renderer.StopSampling();
                    sampledFor = alert;
                }
                if (alert is not null && renderer.HasFrame)
                {
                    // A window that can't change now (minimized) or a frozen picture is never taken as still.
                    if (renderer.CollectSample() is { } levels)
                        alert.Sampled(levels, renderer.SampleSize, sourcePaused || _frozen, sampledShape);
                    if (ready && Stopwatch.GetElapsedTime(lastSampled).TotalMilliseconds >= ChangeAlert.Period &&
                        renderer.DrawSample(ChangeAlert.SampleSize(view.Areas.Length > 1 ? renderer.Shown(view.Crop)
                            : PipRenderGeometry.Crop(view.Crop, renderer.SourceSize).Size), view.Crop))
                    {
                        lastSampled = Stopwatch.GetTimestamp();
                        sampledShape = ChangeAlert.ShapeOf(view.Crop, view.Areas, view.Covers);
                        submitted = true;
                    }
                }
                if (submitted) renderer.EndWork();
                if (!everPresented && Stopwatch.GetElapsedTime(waitingSince).TotalSeconds > 5)
                    throw new TimeoutException("No presentable WGC frame within five seconds.");
                if (everPresented && (sourcePaused || Stopwatch.GetElapsedTime(Diagnostics.LastArrival).TotalSeconds > 2))
                    _state = PipSessionState.SourcePaused;
                Diagnostics.QueueDrops = _frames.Dropped;
                Interlocked.Exchange(ref _progress, Stopwatch.GetTimestamp());
            }
            if (Volatile.Read(ref closed) != 0 && !_stopping) throw new InvalidOperationException("Capture item closed.");
        }
        catch (Exception e)
        {
            Failure = e;
            Diagnostics.Exception = e;
            int reason = 0;
            try { if (renderer is not null) reason = renderer.RemovedReason; } catch (Exception caught) { WinScreen.Diagnostics.Log.Swallowed(caught); }
            Diagnostics.Failure = $"{e.GetType().Name} 0x{e.HResult:X8}; device 0x{reason:X8}";
            _state = PipSessionState.Failed;
        }
        finally
        {
            lock (_captureGate) _stopping = true;
            lock (_viewGate)
            {
                _recording?.Finish();
                _recording = null;
            }
            void Release(Action dispose)
            {
                try { dispose(); }
                catch (Exception e)
                {
                    Diagnostics.Failure ??= $"Teardown: {e.GetType().Name} 0x{e.HResult:X8}";
                }
            }
            if (pool is not null) Release(() => pool.FrameArrived -= Arrived);
            if (item is not null) Release(() => item.Closed -= Closed);
            Release(() => session?.Dispose());
            Release(_frames.Dispose);
            Release(() => held?.Dispose());
            Release(() => pool?.Dispose());
            Release(() => winrtDevice?.Dispose());
            Release(() => renderer?.Dispose());
            if (_state != PipSessionState.Failed) _state = PipSessionState.Stopped;
            lock (_viewGate)
            {
                _signalGone = true;
                _wake.Dispose();
                _pictureWanted?.TrySetResult(null);
                _pictureWanted = null;
            }
            _completion.TrySetResult();
        }
    }

    public void Dispose()
    {
        lock (_viewGate)
        {
            if (_stopping) return;
            _stopping = true;
            if (!_signalGone) _wake.Set();
        }
        // The HWND owner never waits on capture callbacks, GPU submission, or a driver.
    }
}
