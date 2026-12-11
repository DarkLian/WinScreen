namespace WinScreen.Settings;

public enum PipHoverPreview { Off, WholeView, Lens }

public sealed record PipViewPreferences
{
    // Settings' choices for recordings; 0 is the view's own rate. 240 is left out: Windows' own encoder refuses it.
    internal static readonly int[] RecordingRates = [0, 24, 30, 60, 120, 144];

    public PipHoverPreview HoverPreview { get; init; }
    public int HoverDelayMilliseconds { get; init; } = 600;
    public bool MinimizeToTaskbar { get; init; } = true;
    public bool KeepMinimizedOriginalsOnTaskbar { get; init; } = true;
    public bool AlwaysShowTitleBar { get; init; }
    public bool KeepHiddenOnNewViews { get; init; } = true;
    public bool InteractiveOnNewViews { get; init; }
    // For window views; a display or region view starts hidden either way.
    public bool HideFromSharing { get; init; }
    // Capture also saves a file, as Windows' Snipping Tool does, or only saves it; null folder is Windows'
    // Screenshots folder.
    public bool SavePictures { get; init; } = true;
    public bool CopyPictures { get; init; } = true;
    public string? PictureFolder { get; init; }
    // Null is Windows' Screen Recordings folder under Videos, where the Snipping Tool saves.
    public string? RecordingFolder { get; init; }
    public bool RecordSound { get; init; } = true;
    // Frames a second for recordings; 0 is the view's own rate.
    public int RecordingFrameRate { get; init; }
    // How much Keep the last ... keeps, in steps of ten seconds.
    public int ReplaySeconds { get; init; } = 30;

    internal const int LeastReplaySeconds = 10, MostReplaySeconds = 600, ReplayStep = 10;

    internal PipViewPreferences Validated() => this with
    {
        HoverPreview = Enum.IsDefined(HoverPreview) ? HoverPreview : PipHoverPreview.Off,
        HoverDelayMilliseconds = Math.Clamp(HoverDelayMilliseconds, 250, 2000),
        CopyPictures = CopyPictures || !SavePictures, // One of the two.
        PictureFolder = string.IsNullOrWhiteSpace(PictureFolder) ? null : PictureFolder.Trim(),
        RecordingFolder = string.IsNullOrWhiteSpace(RecordingFolder) ? null : RecordingFolder.Trim(),
        RecordingFrameRate = RecordingRates.Contains(RecordingFrameRate) ? RecordingFrameRate : 0,
        ReplaySeconds = Math.Clamp((int)Math.Round(ReplaySeconds / (double)ReplayStep) * ReplayStep, LeastReplaySeconds, MostReplaySeconds),
    };
}
