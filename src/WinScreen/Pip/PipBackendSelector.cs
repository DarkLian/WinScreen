using System.Diagnostics;
using System.Runtime.InteropServices;
using WinScreen.Settings;
using WinScreen.Windows;
using static WinScreen.Localization.UiText;

namespace WinScreen.Pip;

// UI thread only. DWM stays registered while a separate worker proves the first presentation.
internal sealed class PipBackendSelector : IPipRenderBackend
{
    private readonly DwmThumbnailBackend? _dwm;
    private readonly PipSource _source;
    private readonly nint _hwnd;
    private PipPreferences _preferences;
    private readonly PipBackendPolicy _policy = new();
    private IPipCaptureBackend? _advanced;
    private readonly Func<PipCaptureStart, IPipCaptureBackend> _createCapture;
    private bool _active, _disposed, _restart, _software, _warned;
    private bool _retiring;
    private bool _trySourceAdapter;
    private Rectangle _viewport, _crop;
    private Rectangle _visibleSource;
    private Size _client;
    private Rectangle? _selection;
    private byte _opacity;
    private bool _visible = true, _frozen;
    private ViewTurn _turn;
    // In the window's surface pixels; the capture gets them moved into its own, made again only when either changes.
    private Rectangle[] _covers = [], _captureCovers = [];
    private Point _captureCoversOrigin;
    private nint _monitor;
    private int _sourceHz, _targetHz;
    private long _lastDisplayCheck;
    private PipDiagnostics _lastDiagnostics = new();
    private readonly Queue<string> _failures = new();
    // Handed to the capture once it draws the view; whenever that capture ends, for whatever reason, so does this.
    private ViewRecording? _recording;
    internal event Action<string>? Problem;
    internal bool CaptureBorderVisible => _active && _advanced is { } capture &&
        Interlocked.Read(ref capture.Diagnostics.Received) > 0 && !capture.Diagnostics.CaptureBorderHidden;

    public PipBackendKind Kind => _active ? _advanced!.Kind : PipBackendKind.DwmThumbnail;
    public PipSessionState State => _disposed ? PipSessionState.Stopped : _active ? _advanced!.State :
        _policy.Pinned ? (_dwm is null ? PipSessionState.Failed : PipSessionState.Fallback) : _advanced is not null ? PipSessionState.Starting : PipSessionState.Compositor;
    // Existing UI uses DWM window-surface coordinates. WGC coordinates are translated at the boundary below.
    public Size SourceSize => _dwm?.SourceSize ?? _source.SurfaceSize;
    internal bool CanRetry => _policy.Pinned && _preferences.Backend != PipBackendPreference.Dwm &&
        (_advanced is null || _advanced.Completion.IsCompleted);

    internal Task Retirement => _advanced?.Completion ?? Task.CompletedTask;
    internal string StatusText => State switch
    {
        PipSessionState.Starting or PipSessionState.Recovering => T("pip.state.starting"),
        PipSessionState.SourcePaused => T("pip.state.noNewPicture"),
        PipSessionState.Fallback => T("pip.state.fallback"),
        PipSessionState.Failed or PipSessionState.Stopped => T("common.unavailable"),
        _ => T("pip.state.live"),
    };

    internal PipBackendSelector(WindowIdentity identity, nint destination, PipPreferences preferences,
        Func<PipCaptureStart, IPipCaptureBackend>? createCapture = null)
        : this(new WindowPipSource(identity), destination, preferences, createCapture)
    {
    }

    internal PipBackendSelector(PipSource source, nint destination, PipPreferences preferences,
        Func<PipCaptureStart, IPipCaptureBackend>? createCapture = null)
    {
        source.Require();
        _source = source; _hwnd = destination; _preferences = Effective(preferences);
        _createCapture = createCapture ?? (start => new WgcCaptureSession(start.Source, start.Destination,
            start.Client, start.Monitor, start.Preferences, start.SourceHz, start.TargetHz, start.Software, start.Covers));
        _opacity = _preferences.Alpha;
        if (source.IsWindow)
        {
            _dwm = new DwmThumbnailBackend(destination, source.Window);
            _dwm.SetOpacity(_opacity);
        }
        Diagnostics.Log.Event("capture.view", ("preference", _preferences.Backend), ("window", source.IsWindow),
            ("program", source.IsWindow ? Diagnostics.LogValue.ProgramOf(source.Window) : Diagnostics.LogValue.Program("")));
    }

    private enum AfterFailure { Recreate, Software, Compositor, Nothing }

    // Part of the screen has no compositor view, so capture is the only way to show it.
    private PipPreferences Effective(PipPreferences preferences)
    {
        PipPreferences valid = preferences.Validated();
        if (!_source.IsWindow) valid.Backend = PipBackendPreference.Wgc;
        return valid;
    }

    internal Rectangle Viewport => _viewport;

    public void SetViewport(Rectangle destination, Rectangle source)
    {
        _viewport = destination; _crop = source;
        _dwm?.SetViewport(destination, source);
        UpdateAdvanced();
    }
    public void SetOpacity(byte opacity) { _opacity = opacity; _dwm?.SetOpacity(opacity); _advanced?.SetOpacity(opacity); }
    public void SetVisible(bool visible) { _visible = visible; _dwm?.SetVisible(visible && !_active); _advanced?.SetVisible(visible); }
    internal bool CanFreeze => _active;

    public void SetFrozen(bool frozen)
    {
        _frozen = frozen;
        _advanced?.SetFrozen(frozen);
    }

    // Only capture can turn the picture; the compositor's thumbnail stays upright.
    public void SetTurn(ViewTurn turn)
    {
        _turn = turn;
        _advanced?.SetTurn(turn);
    }

    // Capture draws it; the compositor's thumbnail keeps the window's own colours.
    public void SetLook(ViewLook look)
    {
        _look = look;
        _advanced?.SetLook(look);
    }

    private ViewLook _look;

    internal void Watch(ChangeAlert? alert)
    {
        _alert = alert;
        _advanced?.SetWatch(alert);
    }

    private ChangeAlert? _alert;

    // In the surface's pixels, as the crop.
    internal void SetAreas(Rectangle[] areas)
    {
        if (areas.AsSpan().SequenceEqual(_areas)) return;
        _areas = areas;
        UpdateAdvanced();
    }

    private Rectangle[] _areas = [], _captureAreas = [];

    private Rectangle[] CaptureCovers()
    {
        if (_visibleSource.IsEmpty || !_source.IsMinimized)
            _visibleSource = _source.Whole(SourceSize);
        Point origin = _source.CaptureOrigin(_visibleSource);
        Rectangle[] moved = ViewCovers.Moved(_covers, new Point(-origin.X, -origin.Y));
        if (origin != _captureCoversOrigin || !moved.AsSpan().SequenceEqual(_captureCovers))
        {
            _captureCovers = moved;
            _captureCoversOrigin = origin;
        }
        return _captureCovers;
    }

    internal void SetCoverLook(Settings.CoverLook look)
    {
        if (look == _coverLook) return;
        _coverLook = look;
        UpdateAdvanced();
    }

    private Settings.CoverLook _coverLook = Settings.CoverLook.Default;

    internal void SetCovers(Rectangle[] covers)
    {
        if (covers.AsSpan().SequenceEqual(_covers)) return;
        _covers = covers;
        _dwm?.SetCovers(covers);
        UpdateAdvanced();
    }

    // The capture's frame (its pixels start at Origin in the surface), or null when Windows' thumbnail is what shows.
    internal (Task<Bitmap?> Picture, Point Origin)? TakePicture() =>
        _active && _advanced is { } capture ? (capture.TakePicture(), _source.CaptureOrigin(_visibleSource)) : null;

    internal void Record(ViewRecording? recording)
    {
        if (recording == _recording) return;
        EndRecording();
        if (recording is null) return;
        if (_disposed || _policy.Pinned && _advanced is null) { recording.Finish(); return; }
        _recording = recording;
        UpdateAdvanced();
    }

    private void EndRecording()
    {
        _recording?.Finish();
        _recording = null;
    }

    // Recording needs a capture: false when this view can't have one now.
    internal bool CanCapture => !_disposed && !(_policy.Pinned && (_advanced is null || _advanced.Completion.IsCompleted));

    public void SetSelection(Rectangle? selection)
    {
        _selection = selection;
        _dwm?.SetSelection(_active ? null : selection);
        _advanced?.SetSelection(selection);
    }

    internal void Configure(PipPreferences preferences)
    {
        PipPreferences next = Effective(preferences);
        bool restart = next.Backend != _preferences.Backend || next.PixelBudget != _preferences.PixelBudget ||
            next.RequireHiddenBorder != _preferences.RequireHiddenBorder;
        _preferences = next;
        if (!restart)
        {
            if (_opacity != next.Alpha) SetOpacity(next.Alpha);
            _advanced?.SetPacing(next.FrameRate, next.Scaling);
            return;
        }
        StartAgain();
    }

    internal void StartAgain()
    {
        UseDwm();
        EndRecording();
        _advanced?.Dispose();
        _retiring = _advanced is not null;
        _restart = _preferences.Backend != PipBackendPreference.Dwm;
        _software = false; _trySourceAdapter = false; _warned = false; _policy.Reset();
        SetOpacity(_preferences.Alpha);
    }

    private void UseDwm()
    {
        _dwm?.SetVisible(_visible);
        _active = false;
        _dwm?.SetSelection(_selection);
    }

    internal void Poll(Size client)
    {
        if (_disposed) return;
        _source.Require();
        _client = client;
        // Also in Standard mode: the display's rate is 60 until Windows has answered, and a recording keeps the rate its
        // first frame had, so the answer must be in before Record moves the view to capture. Until it is, every tick asks.
        if (Stopwatch.GetElapsedTime(_lastDisplayCheck).TotalSeconds >= 1)
        {
            if (PipDisplay.RefreshKnown(_hwnd).IsCompleted) _lastDisplayCheck = Stopwatch.GetTimestamp();
            nint monitor = Native.User32.MonitorFromWindow(_hwnd);
            _sourceHz = _source.RefreshRate; _targetHz = PipDisplay.CachedRefresh(_hwnd);
            if (_monitor != 0 && _monitor != monitor && _advanced is not null && !_policy.Pinned)
            {
                UseDwm(); EndRecording(); _advanced.Dispose(); _retiring = true; _restart = true;
            }
            _monitor = monitor;
        }
        if (_preferences.Backend == PipBackendPreference.Dwm && _advanced is null) return;
        if (_advanced is null && _preferences.Backend != PipBackendPreference.Dwm && !_policy.Pinned)
            Start();
        if (_advanced is not { } advanced) return;
        if (_retiring)
        {
            if (!advanced.Completion.IsCompleted) return;
            _advanced = null; _retiring = false;
            if (_restart && !_policy.Pinned) { _restart = false; Start(); }
            return;
        }
        if (!advanced.Completion.IsCompleted && Stopwatch.GetElapsedTime(advanced.LastProgress).TotalSeconds > 7)
        {
            UseDwm(); EndRecording(); advanced.Dispose(); _retiring = true; _restart = true;
            _lastDiagnostics = advanced.Diagnostics;
            _lastDiagnostics.Failure = "Capture/render worker exceeded its progress deadline.";
            Diagnostics.Log.Event("capture.hung", ("software", _software));
            // A hung driver cannot be forcibly disposed. Keep one retiring worker and never allocate another beside it.
            _policy.Pin(Stopwatch.GetTimestamp());
            if (!_warned && _dwm is not null) { _warned = true; Problem?.Invoke(T("errors.pip.advancedUnavailable")); }
            return;
        }
        if (advanced.State == PipSessionState.Failed && advanced.Completion.IsCompleted)
        {
            _lastDiagnostics = advanced.Diagnostics;
            UseDwm();
            EndRecording();
            if (_failures.Count == 4) _failures.Dequeue();
            _failures.Enqueue($"{_lastDiagnostics.Failure}\n{_lastDiagnostics.Exception?.StackTrace}");
            bool recreate = _policy.Fail(Stopwatch.GetTimestamp());
            _advanced = null;
            AfterFailure next = recreate ? AfterFailure.Recreate
                : !_software && _preferences.Backend == PipBackendPreference.Wgc ? AfterFailure.Software
                : _dwm is not null ? AfterFailure.Compositor : AfterFailure.Nothing;
            Diagnostics.Log.Event("capture.failed", ("software", _software), ("next", next),
                ("code", Diagnostics.LogValue.Code(_lastDiagnostics.Exception?.HResult ?? 0)));
            if (_lastDiagnostics.Exception is { } cause) Diagnostics.Log.Error("capture.failedBy", cause);
            if (recreate) { _trySourceAdapter = true; _restart = true; }
            else if (!_software && _preferences.Backend == PipBackendPreference.Wgc)
            {
                // WARP is only labelled usable after the same capture-to-present probe succeeds.
                _software = true; _policy.Reset(); _policy.Fail(Stopwatch.GetTimestamp()); _restart = true;
            }
            else
            {
                _restart = false;
                if (!_warned && _dwm is not null)
                {
                    _warned = true;
                    Problem?.Invoke(T("errors.pip.advancedUnavailable") + " " + _lastDiagnostics.Failure);
                }
            }
        }
        else if (advanced.Completion.IsCompleted)
        {
            UseDwm();
            EndRecording();
            _advanced = null;
        }
        else if (advanced.State is PipSessionState.Live or PipSessionState.SourcePaused)
        {
            if (!_active)
            {
                _dwm?.SetSelection(null);
                _dwm?.SetVisible(false);
                _active = true;
            }
        }
        if (_advanced is null && _restart && !_policy.Pinned) { _restart = false; Start(); }
        UpdateAdvanced();
    }

    private void Start()
    {
        if (_disposed || _advanced is not null || _client.Width <= 0) return;
        _source.Require();
        try
        {
            _advanced = _createCapture(new(_source, _hwnd, _client,
                _trySourceAdapter ? _source.Monitor : _monitor,
                _preferences, _sourceHz, _targetHz, _software) { Covers = CaptureCovers() });
            Diagnostics.Log.Event("capture.started", ("software", _software), ("sourceAdapter", _trySourceAdapter),
                ("sourceHz", _sourceHz), ("targetHz", _targetHz));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ExternalException or NotSupportedException or InvalidOperationException)
        {
            Diagnostics.Log.Error("capture.startFailed", e);
            EndRecording();
            _policy.Pin(Stopwatch.GetTimestamp());
            _lastDiagnostics.Failure = $"{e.GetType().Name} 0x{e.HResult:X8}";
            if (!_warned && _dwm is not null) { _warned = true; Problem?.Invoke(T("errors.pip.advancedUnavailable")); }
        }
        UpdateAdvanced();
    }

    private void UpdateAdvanced()
    {
        if (_advanced is not { } advanced) return;
        advanced.SetClient(_client);
        advanced.SetRefresh(_sourceHz, _targetHz);
        advanced.SetOpacity(_opacity);
        advanced.SetSelection(_selection);
        advanced.SetVisible(_visible);
        advanced.SetFrozen(_frozen);
        advanced.SetTurn(_turn);
        advanced.SetLook(_look);
        advanced.SetWatch(_alert);
        advanced.SetRecording(_active ? _recording : null);
        // WGC starts at the extended frame bounds; DWM's surface can include invisible resize borders.
        // Translate the shared DWM crop once, so click and crop geometry remain in their existing coordinate space.
        if (_visibleSource.IsEmpty || !_source.IsMinimized)
            _visibleSource = _source.Whole(SourceSize);
        Point origin = _source.CaptureOrigin(_visibleSource);
        advanced.SetCoverLook(_coverLook);
        advanced.SetCovers(CaptureCovers());
        Rectangle captureCrop = _crop;
        captureCrop.Offset(-origin.X, -origin.Y);
        Rectangle[] areas = ViewCovers.Moved(_areas, new Point(-origin.X, -origin.Y));
        if (!areas.AsSpan().SequenceEqual(_captureAreas)) _captureAreas = areas;
        advanced.SetAreas(_captureAreas);
        advanced.SetViewport(_viewport, captureCrop);
    }

    internal bool Retry()
    {
        if (!_policy.Retry(Stopwatch.GetTimestamp(), Stopwatch.Frequency)) return false;
        _software = false; _trySourceAdapter = false; _warned = false; _restart = true;
        return true;
    }
    internal void DisplayChanged()
    {
        _lastDisplayCheck = 0;
        _monitor = -1;
        PipDisplay.InvalidateRefresh();
    }
    internal string Snapshot()
    {
        var diagnostic = _advanced?.Diagnostics ?? _lastDiagnostics;
        diagnostic.Source = SourceSize;
        if (Kind == PipBackendKind.DwmThumbnail) diagnostic.Target = _viewport.Size;
        string snapshot = diagnostic.Snapshot(Kind, State, _preferences.FrameRate, _sourceHz, _targetHz, _preferences.ShowDiagnostics);
        if (_lastDiagnostics.Failure is { } previous && _advanced is not null)
            snapshot += $"Previous failure: {previous}\n";
        if (_preferences.ShowDiagnostics && (_advanced?.Diagnostics.Exception ?? _lastDiagnostics.Exception) is { } failure)
            snapshot += $"Failure stack: {failure.StackTrace}\n";
        if (_preferences.ShowDiagnostics && _failures.Count > 0)
            snapshot += "Recovery history:\n" + string.Join("\n", _failures) + "\n";
        return snapshot;
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        EndRecording();
        _advanced?.Dispose();
        _dwm?.Dispose();
    }
}
