namespace WinScreen.Pip;

internal enum PipBackendKind { DwmThumbnail, WgcHardware, WgcSoftware }
// Compositor: Windows owns the picture, so WinScreen can't say whether it's current.
internal enum PipSessionState { Starting, Live, SourcePaused, Recovering, Fallback, Stopped, Failed, Compositor }

// Rendering only: source identity, journal, input and window ownership stay in PipWindow.
internal interface IPipRenderBackend : IDisposable
{
    PipBackendKind Kind { get; }
    PipSessionState State { get; }
    Size SourceSize { get; }
    void SetViewport(Rectangle destination, Rectangle source);
    void SetOpacity(byte opacity);
    void SetVisible(bool visible);
    void SetSelection(Rectangle? selection);
}

internal sealed record PipCaptureStart(PipSource Source, nint Destination, Size Client,
    nint Monitor, Settings.PipPreferences Preferences, int SourceHz, int TargetHz, bool Software)
{
    // From the first frame on, never drawn without them.
    public Rectangle[] Covers { get; init; } = [];
}

// DWM never implements a fabricated frame stream.
internal interface IPipCaptureBackend : IPipRenderBackend
{
    Task Completion { get; }
    PipDiagnostics Diagnostics { get; }
    long LastProgress { get; }
    void SetClient(Size client);
    void SetRefresh(int source, int target);

    void SetPacing(int frameRate, Settings.PipScaling scaling) { }

    // Frozen, the last frame stays and new ones are let go; the picture is still drawn again as the view changes.
    void SetFrozen(bool frozen) { }

    void SetTurn(ViewTurn turn) { }

    void SetLook(ViewLook look) { }

    // In the capture's pixels: blacked out of everything drawn or copied.
    void SetCovers(Rectangle[] covers) { }

    // How covers blur, as Settings sets it.
    void SetCoverLook(Settings.CoverLook look) { }

    Task<Bitmap?> TakePicture() => Task.FromResult<Bitmap?>(null);

    void SetWatch(ChangeAlert? alert) { }

    // In the capture's pixels: several parts side by side; fewer than two, the crop alone.
    void SetAreas(Rectangle[] areas) { }

    // Its frames go to the recording; ending, the capture finishes it.
    void SetRecording(ViewRecording? recording) => recording?.Finish();
}
