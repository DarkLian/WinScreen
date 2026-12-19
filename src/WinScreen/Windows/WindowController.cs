using static WinScreen.Localization.UiText;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using WinScreen.Native;

namespace WinScreen.Windows;

public sealed partial class WindowController(IEnumerable<string> excludedProcesses, ChangeJournal? journal = null)
{
    public const byte OpacityStep = 26;
    internal const string EnhancedHoverOwnerProperty = "WinScreen.EnhancedHoverOwner.v1";
    internal const string EnhancedHoverActiveProperty = "WinScreen.EnhancedHoverActive.v1";
    public const byte MinimumOpacity = WindowOpacity.Minimum;
    public const byte ClickThroughOpacity = 204;

    // Fully transparent. On some Windows 11 PCs even 1 of 255 showed as a faint ghost of the whole window (seen
    // without HDR; the cause isn't known). Views and captures still get the whole picture.
    private const byte HiddenOpacity = 0;
    private const byte UsableHiddenOpacity = 1;

    // A window with no opacity at all gets no clicks, so while it's being used through its view it's at the
    // least opacity that does. That's only while the pointer is on the view.
    private const int PinAttempts = 5;
    private const int PinRetryMilliseconds = 10;
    private const uint ResponsiveMilliseconds = 400;
    private const int CaptionMetric = 4, FrameMetric = 33, PaddingMetric = 92;
    private const int RollUpSlack = 24;

    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "TopLevelWindowForOverflowXamlIsland",
        "NotifyIconOverflowWindow", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "TaskListThumbnailWnd",
        "Windows.UI.Core.CoreWindow", "ForegroundStaging", "SystemTray_Main", "Shell_InputSwitchTopLevelWindow",
        "ControlCenterWindow", "Xaml_WindowedPopupClass", "EdgeUiInputTopWndClass", "tooltips_class32", "#32768",
        "IME", "MSCTFIME UI",
    };

    private static readonly HashSet<string> ShellPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SearchApp", "TextInputHost", "ShellHost",
        "LockApp",
    };

    private sealed class ChangedWindow
    {
        public required WindowIdentity Identity { get; init; }
        public long OwnedStyles { get; set; }
        public required long OriginalExStyle { get; init; }
        public required bool HadLayeredAttributes { get; init; }
        public uint OriginalColorKey { get; init; }
        public byte OriginalAlpha { get; init; }
        public uint OriginalLayeredFlags { get; init; }
        private const string CurrentState = "Current state: recovery puts back the original from OriginalExStyle and OwnedStyles.";

        [NotJournalled(CurrentState)] public bool Pinned { get; set; }
        [NotJournalled(CurrentState)] public bool Layered { get; set; }
        [NotJournalled(CurrentState)] public bool ClickThrough { get; set; }
        [NotJournalled("Current level: recovery puts back OriginalAlpha.")] public byte Alpha { get; set; } = 255;
        public bool Hidden { get; set; }
        [NotJournalled("An object in this process, gone after a crash; Hidden is journalled as Concealed.")]
        public object? ConcealmentOwner { get; set; }
        [NotJournalled("An object in this process, gone after a crash.")]
        public Action<bool>? ConcealmentYield { get; set; }
        [NotJournalled("An object in this process, gone after a crash.")]
        public Func<bool>? ConcealmentTakesBack { get; set; }
        [NotJournalled("Objects in this process, gone after a crash.")]
        public (object Owner, Action<bool>? Yield, Func<bool> Wants)? ReturnTo { get; set; }
        [NotJournalled("Lasts only while the pointer is over the window; recovery puts back OriginalAlpha.")]
        public bool SolidWhileHovered { get; set; }
        [NotJournalled("How a hidden window is hidden, gone with it: recovery puts back OriginalAlpha.")]
        public bool HiddenButUsable { get; set; }
        [NotJournalled("Recovery puts back OriginalAlpha and OwnedStyles, recorded before the lift, and a see-through window counts as concealed.")]
        public bool LiftedWhileCovered { get; set; }
        [NotJournalled("The colour key now set: recovery puts back OriginalColorKey and OriginalLayeredFlags, and OwnedStyles.")]
        public Color? GlassColor { get; set; }
        [NotJournalled(CurrentState)] public bool PinPaused { get; set; }
        [NotJournalled("Transient: times it is still to be asked to paint anew.")] public int RepaintsLeft { get; set; }
        public bool Cropped { get; set; }
        [NotJournalled("Windows 11's backdrop and corners a crop turned off; after a crash the app's own come back when it next opens.")]
        public (int Backdrop, int Corners)? LookBeforeCrop { get; set; }
        public bool FrameDrawingOff { get; set; }
        [NotJournalled("Transient: the part kept, to put back when the app replaces it with its own shape; recovery takes any shape away.")]
        public Rectangle? CropPart { get; set; }
        [NotJournalled("Transient: how often the part kept was put back since the crop was made.")]
        public int CropsPutBack { get; set; }
        [NotJournalled("Transient: the part kept, set aside while parked; after a crash the window comes back whole.")]
        public Rectangle? CropWhileParked { get; set; }
        [NotJournalled("Transient: rolled up before it was parked; after a crash the window comes back at its full height.")]
        public (WindowPlacement Before, WindowPlacement Rolled)? RollUpWhileParked { get; set; }
        [NotJournalled("Transient: how often another program took the pin away in the current run of takings.")]
        public int PinRestores { get; set; }
        [NotJournalled("Transient: when the current run of takings began.")]
        public long PinTakenSince { get; set; }
        [NotJournalled("Transient: the window's look didn't match the record on the last check.")]
        public bool LayerDriftSeen { get; set; }
        [NotJournalled("A level in between: recovery puts back OriginalAlpha.")] public byte AlphaBeforeHiding { get; set; } = 255;
        [NotJournalled("A level in between: recovery puts back OriginalAlpha.")] public byte? AlphaFromClickThrough { get; set; }
        public WindowPlacement? PlacementBeforePeek { get; set; }
        public WindowPlacement? PlacementBeforeRollUp { get; set; }
        public long BorderlessBits { get; set; }
        public WindowPlacement? PlacementBeforeBorderless { get; set; }
        public Point? BorderlessOrigin { get; set; }
        public bool BorderlessFilled { get; set; }
        public bool Parked { get; set; }
        [NotJournalled("Transient; the journal already records the original placement.")]
        public bool HoverParking { get; set; }
        [NotJournalled("Transient: a visit asked for it; given only while it is off screen.")]
        public bool ReachableWanted { get; set; }
        [NotJournalled("Transient: when a parked window was first seen on screen, not covering a monitor; 0 if not.")]
        public long LooseSince { get; set; }
        [NotJournalled("Transient: on the screen for a drag to end in it; the journal keeps its home and how it was hidden.")]
        public bool ShownForDrop { get; set; }
        [NotJournalled("Transient: shown for a drag but kept nearly see-through until a picture has grown into its place.")]
        public bool RevealHeld { get; set; }
        [NotJournalled("Transient: covered a monitor (full screen) since it was parked.")]
        public bool CoveredAMonitor { get; set; }
        [NotJournalled("Transient: when the app's other windows were last checked for the parked place.")]
        public long SiblingsCheckedAt { get; set; }
        public long? SwitcherBits { get; set; }
        public bool TaskbarButtonRemoved { get; set; }
        public int? OriginalDarkTitleBar { get; set; }
        public bool BorderHidden { get; set; }
        // Only in a record left by 1.1.2-beta.3, which disabled hidden originals (a disabled Chrome stops drawing
        // video): recovery enables the window again.
        public bool DisabledWhileHidden { get; set; }
    }

    private HashSet<string> _excluded = new(excludedProcesses, StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _included = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<nint, ChangedWindow> _changed = [];
    private readonly Lock _gate = new();
    private bool _recoveryBlocked;
    public string? RecoveryWarning { get; private set; }

    public bool RecoveryBlocked => _recoveryBlocked;

    public IReadOnlyList<string> RestoreFailures { get; private set; } = [];

    public byte DefaultOpacity
    {
        get => _defaultOpacity;
        set => _defaultOpacity = Math.Max(value, MinimumOpacity);
    }

    private byte _defaultOpacity = ClickThroughOpacity;

    public static int PercentOf(byte alpha) => WindowOpacity.PercentOf(alpha);

    internal Action<string, nint>? Checkpoint { get; set; }

    public int PendingRestores
    {
        get
        {
            lock (_gate) return _changed.Count;
        }
    }

    internal bool NeedsRecoveryWatcher
    {
        get { lock (_gate) return _changed.Values.Any(state => state.Hidden || state.LiftedWhileCovered || state.PlacementBeforePeek is not null); }
    }

    // An owner that gives way (a window cover) is told when another owner takes the window from it, and whether the
    // window stays drawn over (solid). Taken for the same kind of hiding, it passes over without being shown in between.
    // One that takes it back (takesBack, asked whether it still wants it) has it straight back when the taker shows it.
    internal void HideOwned(nint window, object owner, bool solid = false, Action<bool>? givesWay = null, Func<bool>? takesBack = null)
    {
        Action<bool>? yielded = null;
        bool failed = false;
        lock (_gate)
        {
            ChangedWindow state = Track(window);
            if (state.Hidden && !ReferenceEquals(state.ConcealmentOwner, owner))
            {
                if (state.ConcealmentYield is null || !state.Identity.Matches())
                    throw new WindowOperationException(T("errors.window.showFirst"));
                yielded = state.ConcealmentYield;
                if (!(solid && state.HiddenButUsable)) Show(window);
            }
            object? before = state.ConcealmentOwner;
            Action<bool>? beforeYield = state.ConcealmentYield;
            Func<bool>? beforeTakesBack = state.ConcealmentTakesBack;
            state.ConcealmentOwner = owner;
            state.ConcealmentYield = givesWay;
            state.ConcealmentTakesBack = takesBack;
            try
            {
                if (solid) ConcealSolid(window);
                else Hide(window);
                state.ReturnTo = yielded is not null && !solid && before is not null && beforeTakesBack is not null
                    ? (before, beforeYield, beforeTakesBack) : null;
            }
            catch (WindowOperationException) when (yielded is not null)
            {
                // Shown for the taker, which couldn't hide it: the one that gave way is told, and takes it back.
                state.ConcealmentOwner = state.Hidden ? before : null;
                state.ConcealmentYield = state.Hidden ? beforeYield : null;
                state.ConcealmentTakesBack = state.Hidden ? beforeTakesBack : null;
                failed = true;
                throw;
            }
            finally
            {
                if (failed && !state.Hidden)
                {
                    yielded!.Invoke(false);
                    ConcealmentEnded?.Invoke(window);
                }
            }
        }
        yielded?.Invoke(solid);
    }

    // From one owner to another with the window kept hidden all along, as a look's overlay leaves it to the covers'.
    internal bool HandOver(nint window, object from, object to, Action<bool>? givesWay = null, Func<bool>? takesBack = null)
    {
        lock (_gate)
        {
            if (!_changed.TryGetValue(window, out var state) || !state.Hidden || !state.Identity.Matches() ||
                !ReferenceEquals(state.ConcealmentOwner, from))
                return false;
            state.ConcealmentOwner = to;
            state.ConcealmentYield = givesWay;
            state.ConcealmentTakesBack = takesBack;
            return true;
        }
    }

    // After an owner showed its window again, so one that gave way can take it back.
    internal event Action<nint>? ConcealmentEnded;

    internal void ShowOwned(nint window, object owner, nint behind = 0)
    {
        lock (_gate)
        {
            _changed.TryGetValue(window, out var state);
            if (state is { Hidden: true } && !ReferenceEquals(state.ConcealmentOwner, owner))
                throw new WindowOperationException(T("errors.window.showFirst"));
            if (state is { Hidden: true, ReturnTo: { } back } && state.Identity.Matches() && back.Wants())
                PassBack(window, state, back);
            else
            {
                Show(window, behind);
                if (state is not null)
                {
                    state.ConcealmentOwner = null;
                    state.ConcealmentYield = null;
                    state.ConcealmentTakesBack = null;
                }
            }
        }
        ConcealmentEnded?.Invoke(window);
    }

    // Back to the owner it was taken from (a window cover), still out of sight. Shown first, it faded in unblurred
    // before the cover could draw over it again.
    private void PassBack(nint window, ChangedWindow state, (object Owner, Action<bool>? Yield, Func<bool> Wants) back)
    {
        if (state.Parked) Unpark(window);
        RestoreSwitcher(window, state);
        RestoreTaskbarButton(window, state);
        state.ReturnTo = null;
        state.ConcealmentOwner = back.Owner;
        state.ConcealmentYield = back.Yield;
        state.ConcealmentTakesBack = back.Wants;
        state.HiddenButUsable = true;
        Conceal(window, state);
        if (!state.Pinned) TrySetTopmost(window, false, state.Identity);
        SaveJournal();
    }

    internal bool IsConcealedBy(nint window, object owner)
    {
        lock (_gate) return _changed.TryGetValue(window, out var state) && state.Hidden &&
            state.Identity.Matches() && ReferenceEquals(state.ConcealmentOwner, owner);
    }

    public void SetExcluded(IEnumerable<string> programs)
    {
        lock (_gate)
            _excluded = new HashSet<string>(programs, StringComparer.OrdinalIgnoreCase);
    }

    public void SetIncluded(IEnumerable<string> programs)
    {
        lock (_gate)
            _included = new HashSet<string>(programs, StringComparer.OrdinalIgnoreCase);
    }

    public bool IsPinned(nint window)
    {
        lock (_gate)
            return _changed.TryGetValue(window, out ChangedWindow? state) && state.Identity.Matches() && state.Pinned;
    }

    public bool IsGlass(nint window)
    {
        lock (_gate)
            return _changed.TryGetValue(window, out ChangedWindow? state) && state.Identity.Matches() &&
                   state.GlassColor is not null;
    }

    // Works only where a program draws its most common colour exactly.
    public bool ToggleGlass(nint window)
    {
        lock (_gate)
        {
            ChangedWindow state = Track(window);
            Color? before = state.GlassColor;
            Color? after = null;
            if (before is null)
            {
                // Its colour is read off the screen, where a hidden window isn't.
                if (state.Hidden || state.PlacementBeforePeek is not null)
                    throw new WindowOperationException(T("errors.window.showFirst"));
                if (!User32.IsWindow(window))
                    throw Failure(T("actions.readPosition"), window);
                after = ScreenColors.MostCommonOf(window);
            }

            EnsureLayeringSafe(state);
            Prepare(window, state, User32.WS_EX_LAYERED);
            state.GlassColor = after;
            try
            {
                if (!state.Layered)
                {
                    WriteExStyle(window, ReadExStyle(window) | User32.WS_EX_LAYERED);
                    state.Layered = true;
                }

                WriteLayered(window, state, state.SolidWhileHovered ? (byte)255 : state.Alpha);
            }
            catch (WindowOperationException)
            {
                state.GlassColor = before;
                throw;
            }

            SaveJournal();
            return state.GlassColor is not null;
        }
    }

    public bool IsClickThrough(nint window)
    {
        lock (_gate)
            return _changed.TryGetValue(window, out ChangedWindow? state) && state.Identity.Matches() &&
                   state.ClickThrough;
    }

    public bool IsCropped(nint window)
    {
        lock (_gate)
            return _changed.TryGetValue(window, out ChangedWindow? state) && state.Identity.Matches() && state.Cropped;
    }

    // Asked before a part is chosen, so nothing is chosen only to be refused.
    public string? CropRefusal(nint window)
    {
        lock (_gate)
            return _changed.TryGetValue(window, out ChangedWindow? state) && state.Identity.Matches() ? CropRefusal(state) : null;
    }

    // A hidden window is parked out of sight, so a part chosen on screen would be a part of something else. One an
    // effect draws is where it shows, and the effect keeps to the part.
    private static string? CropRefusal(ChangedWindow state) =>
        state.PlacementBeforeBorderless is not null ? T("errors.borderless.disableFirst")
        : state.Hidden && !state.HiddenButUsable || state.PlacementBeforePeek is not null ? T("errors.window.showFirst")
        : null;

    // What the menus ask: true where the toggle would act, rolling down included.
    public bool CanRollUp(nint window) => IsRolledUp(window) || !StateSays(window, RollUpBlocked) && HasCaption(window);

    private static bool RollUpBlocked(ChangedWindow state) => state.Hidden && !state.HiddenButUsable ||
        state.PlacementBeforePeek is not null || state.Cropped || state.PlacementBeforeBorderless is not null;

    private static bool HasCaption(nint window) =>
        (User32.GetWindowLongPtr(window, User32.GWL_STYLE) & User32.WS_CAPTION) == User32.WS_CAPTION;

    private bool StateSays(nint window, Func<ChangedWindow, bool> says)
    {
        lock (_gate)
            return _changed.TryGetValue(window, out ChangedWindow? state) && state.Identity.Matches() && says(state);
    }

    // Hidden by WinScreen and not drawn again by an effect, or moved aside for a peek: nothing on screen to act on.
    public bool OutOfSight(nint window) => StateSays(window, state => state.Hidden && !state.HiddenButUsable || state.PlacementBeforePeek is not null);

    // The program isn't resized, so it keeps working as before.
    public void Crop(nint window, Rectangle part)
    {
        lock (_gate)
        {
            ChangedWindow state = Track(window);
            if (CropRefusal(state) is { } refused)
                throw new WindowOperationException(refused);
            if (!state.Cropped && WindowInfo.ShapeOf(window) is { } own && !WholeShape(window, own))
                throw new WindowOperationException(
                    string.Format(T("errors.crop.customShape"), WindowInfo.Title(window)));

            if (part.Width <= 0 || part.Height <= 0)
                throw new WindowOperationException(T("errors.crop.empty"));
            CropTo(window, state, part);
        }
    }

    // The part a window keeps, in its own pixels from its top-left corner, also while a view has it parked whole.
    internal Rectangle? CropOf(nint window)
    {
        lock (_gate)
            return _changed.TryGetValue(window, out ChangedWindow? state) && state.Identity.Matches()
                ? state.Cropped ? state.CropPart : state.CropWhileParked
                : null;
    }

    private void CropTo(nint window, ChangedWindow state, Rectangle part)
    {
        lock (_gate)
        {
            bool croppedBefore = state.Cropped;
            state.Cropped = true; // Recorded first, so a crash during the change can still be undone.
            try
            {
                Prepare(window, state);
                state.Identity.Require();
                nint region = User32.CreateRectRgn(part.Left, part.Top, part.Right, part.Bottom);
                if (User32.SetWindowRgn(window, region, true) == 0)
                {
                    User32.DeleteObject(region);
                    throw Failure(T("actions.crop"), window);
                }
                state.CropPart = part;
                state.CropsPutBack = 0;
                if (!croppedBefore) HideFrameLook(window, state);
                // Chrome answers its frame going off by dropping the shape, at once from the second crop on; on Windows
                // 11 it drops it even here, and StillCropped puts it back a moment later.
                if (state.FrameDrawingOff && WindowInfo.ShapeOf(window) != part)
                {
                    nint again = User32.CreateRectRgn(part.Left, part.Top, part.Right, part.Bottom);
                    if (User32.SetWindowRgn(window, again, true) == 0) User32.DeleteObject(again);
                }
                // Some apps put their own shape straight back (Windows Forms ones with a frame, for one), so a crop
                // that didn't stay is said to have failed rather than shown as on.
                if (WindowInfo.ShapeOf(window) is null && !state.FrameDrawingOff)
                    throw new WindowOperationException(string.Format(T("errors.crop.customShape"), WindowInfo.Title(window)));
            }
            catch (WindowOperationException)
            {
                state.Cropped = croppedBefore;
                // Nothing left behind: with its frame left off, Chrome kept a shape of its own over the whole window,
                // and every crop after was refused.
                if (!croppedBefore)
                {
                    state.CropPart = null;
                    if (User32.IsWindow(window))
                    {
                        if (state.FrameDrawingOff || state.LookBeforeCrop is not null) User32.SetWindowRgn(window, 0, true);
                        RestoreFrameLook(window, state);
                    }
                }
                TrySaveJournal();
                throw;
            }

            SaveJournal();
        }
    }

    // Chrome with its frame off keeps a shape of all of itself, or a maximized one of all but the edges Windows puts past
    // the screen: no shape of its own to lose.
    private static bool WholeShape(nint window, Rectangle shape)
    {
        if (!User32.GetWindowRect(window, out Rect r)) return false;
        var whole = new Rectangle(0, 0, r.Right - r.Left, r.Bottom - r.Top);
        if (shape == whole) return true;
        int edge = shape.Left;
        return User32.IsZoomed(window) && edge is > 0 and <= 16 && shape == Rectangle.Inflate(whole, -edge, -edge);
    }

    public void RemoveCrop(nint window)
    {
        lock (_gate)
        {
            if (!_changed.TryGetValue(window, out ChangedWindow? state) || !state.Cropped)
                return;

            ClearCrop(window, state);
            SaveJournal();
        }
    }

    private static void ClearCrop(nint window, ChangedWindow state)
    {
        EnsureResponsive(window);
        state.Identity.Require();
        if (User32.SetWindowRgn(window, 0, true) == 0)
            throw Failure(T("actions.uncrop"), window);
        state.Cropped = false;
        state.CropPart = null;
        RestoreFrameLook(window, state);
    }

    // Windows 11 still draws a window's backdrop (Mica), border and rounded corners over its whole size when only part
    // is kept, so the rest showed as a dark panel. They are off while cropped.
    private static void HideFrameLook(nint window, ChangedWindow state)
    {
        int backdrop = Dwmapi.DwmGetWindowAttribute(window, Dwmapi.DWMWA_SYSTEMBACKDROP_TYPE, out int b, sizeof(int)) == 0 ? b : 0;
        int corners = Dwmapi.DwmGetWindowAttribute(window, Dwmapi.DWMWA_WINDOW_CORNER_PREFERENCE, out int c, sizeof(int)) == 0 ? c : 0;
        state.LookBeforeCrop = (backdrop, corners);
        Dwmapi.DwmSetWindowAttribute(window, Dwmapi.DWMWA_SYSTEMBACKDROP_TYPE, Dwmapi.DWMSBT_NONE, sizeof(int));
        Dwmapi.DwmSetWindowAttribute(window, Dwmapi.DWMWA_WINDOW_CORNER_PREFERENCE, Dwmapi.DWMWCP_DONOTROUND, sizeof(int));
        Dwmapi.DwmSetWindowAttribute(window, Dwmapi.DWMWA_BORDER_COLOR, Dwmapi.DWMWA_COLOR_NONE, sizeof(int));
        StopFrameDrawing(window, state);
    }

    // Windows stops drawing the frame of a window with a shape, but not of one that draws its own title bar: a WinUI
    // one (Task Manager) showed its whole frame around the part kept, in the title bar's colour with its buttons, and
    // Chrome its accent line and shadow. Not with Windows' title bar: it would take on the old look and Windows puts its
    // own shape over the crop. Chrome answers by putting its own shape over the whole window; StillCropped puts the
    // part kept back. A minimized window can't be told apart, so it waits until it comes back.
    private static bool StopFrameDrawing(nint window, ChangedWindow state)
    {
        if (state.FrameDrawingOff || User32.IsIconic(window) || !DrawsOwnTitleBar(window) ||
            Dwmapi.DwmGetWindowAttribute(window, Dwmapi.DWMWA_NCRENDERING_ENABLED, out int drawn, sizeof(int)) != 0 || drawn == 0 ||
            Dwmapi.DwmSetWindowAttribute(window, Dwmapi.DWMWA_NCRENDERING_POLICY, Dwmapi.DWMNCRP_DISABLED, sizeof(int)) != 0)
            return false;
        state.FrameDrawingOff = true;
        return true;
    }

    private static bool DrawsOwnTitleBar(nint window)
    {
        var corner = new NativePoint();
        return User32.GetWindowRect(window, out Rect whole) && User32.ClientToScreen(window, ref corner) &&
            corner.Y - whole.Top < User32.GetSystemMetricsForDpi(CaptionMetric, User32.GetDpiForWindow(window)) / 2;
    }

    private static void RestoreFrameLook(nint window, ChangedWindow state)
    {
        if (state.FrameDrawingOff)
        {
            Dwmapi.DwmSetWindowAttribute(window, Dwmapi.DWMWA_NCRENDERING_POLICY, Dwmapi.DWMNCRP_USEWINDOWSTYLE, sizeof(int));
            state.FrameDrawingOff = false;
        }
        if (state.LookBeforeCrop is not { } look) return;
        state.LookBeforeCrop = null;
        Dwmapi.DwmSetWindowAttribute(window, Dwmapi.DWMWA_SYSTEMBACKDROP_TYPE, look.Backdrop, sizeof(int));
        Dwmapi.DwmSetWindowAttribute(window, Dwmapi.DWMWA_WINDOW_CORNER_PREFERENCE, look.Corners, sizeof(int));
        Dwmapi.DwmSetWindowAttribute(window, Dwmapi.DWMWA_BORDER_COLOR, Dwmapi.DWMWA_COLOR_DEFAULT, sizeof(int));
    }

    public bool IsRolledUp(nint window)
    {
        lock (_gate)
            return _changed.TryGetValue(window, out ChangedWindow? state) && state.Identity.Matches() &&
                   state.PlacementBeforeRollUp is not null && StillRolledUp(window, state);
    }

    // Maximized or made taller since, the roll-up is over: a maximized one gets its height back for when it's restored,
    // and a size the person chose is kept. Minimized still counts.
    private bool StillRolledUp(nint window, ChangedWindow state)
    {
        if (state.PlacementBeforeRollUp is null) return false;
        if (User32.IsIconic(window) || !User32.IsWindow(window)) return true;
        if (!User32.IsZoomed(window) && User32.GetWindowRect(window, out Rect now) &&
            now.Bottom - now.Top <= RolledHeight(window) + Dpi.Scale(RollUpSlack, Dpi.Of(window)))
            return true;
        if (!AnswersQuickly(window)) return true; // Hung: left as it is, and asked again on a later tick.
        Diagnostics.Log.Event("rollUp.ended", ("maximized", User32.IsZoomed(window)), ("program", Diagnostics.LogValue.ProgramOf(window)));
        try
        {
            RollDown(window, state);
        }
        catch (WindowOperationException failure) { Diagnostics.Log.Swallowed(failure); }
        state.PlacementBeforeRollUp = null;
        TrySaveJournal();
        return false;
    }

    private static int RolledHeight(nint window)
    {
        uint dpi = (uint)Dpi.Of(window);
        return User32.GetSystemMetricsForDpi(CaptionMetric, dpi) +
               2 * (User32.GetSystemMetricsForDpi(FrameMetric, dpi) + User32.GetSystemMetricsForDpi(PaddingMetric, dpi));
    }

    // Journalled, or a crash would leave the window that small. Windows that draw their own title bar or enforce a
    // minimum height can refuse, which is read back and reported.
    public bool ToggleRollUp(nint window)
    {
        lock (_gate)
        {
            ChangedWindow state = Track(window);
            if (state.PlacementBeforeRollUp is not null && StillRolledUp(window, state))
            {
                Prepare(window, state);
                RollDown(window, state);
                SaveJournal();
                return false;
            }

            if (RollUpBlocked(state))
                throw new WindowOperationException(T("errors.window.showNormally"));
            if (!HasCaption(window))
                throw new WindowOperationException(
                    string.Format(T("errors.rollUp.noCaption"), WindowInfo.Title(window)));

            // Only a window at its usual size can be rolled up, so a minimized or maximized one comes back to that
            // first; one that was maximized is maximized again when it's rolled down.
            bool wasMaximized = BringBackToNormal(window);
            state.PlacementBeforeRollUp = ReadPlacement(window);
            if (wasMaximized) state.PlacementBeforeRollUp = state.PlacementBeforeRollUp.Value with { ShowCommand = ShowMaximized };
            try
            {
                Prepare(window, state); // Journals where it came from before anything changes.
            }
            catch (WindowOperationException)
            {
                state.PlacementBeforeRollUp = null;
                TrySaveJournal();
                throw;
            }

            uint dpi = (uint)Dpi.Of(window);
            int height = RolledHeight(window);
            if (!User32.GetWindowRect(window, out Rect before))
                throw Failure(T("actions.readPosition"), window);
            const uint flags = User32.SWP_NOMOVE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE;
            state.Identity.Require();
            bool moved = User32.SetWindowPos(window, 0, 0, 0, before.Right - before.Left, height, flags);
            if (!moved || !User32.GetWindowRect(window, out Rect after) ||
                after.Bottom - after.Top > height + Dpi.Scale(RollUpSlack, (int)dpi))
            {
                RollDown(window, state);
                SaveJournal();
                throw new WindowOperationException(
                    string.Format(T("errors.rollUp.minimumHeight"), WindowInfo.Title(window)));
            }

            SaveJournal();
            return true;
        }
    }

    // Height only, so wherever it was moved since is kept.
    private void RollDown(nint window, ChangedWindow state)
    {
        if (state.PlacementBeforeRollUp is not { } before)
            return;
        WindowPlacement placement = ReadPlacement(window);
        // Made taller since by the person or the app: that size stays, there is nothing to give back.
        if (placement.ShowCommand != ShowMaximized && placement.ShowCommand != ShowMinimized &&
            placement.NormalPosition.Bottom - placement.NormalPosition.Top > RolledHeight(window) + Dpi.Scale(RollUpSlack, Dpi.Of(window)))
        {
            state.PlacementBeforeRollUp = null;
            return;
        }
        Rect normal = placement.NormalPosition;
        placement.NormalPosition = new Rect(normal.Left, normal.Top, normal.Right,
            normal.Top + before.NormalPosition.Bottom - before.NormalPosition.Top);
        if (before.ShowCommand == ShowMaximized && placement.ShowCommand != ShowMinimized)
            placement.ShowCommand = ShowMaximized;
        WritePlacement(window, placement);
        state.PlacementBeforeRollUp = null;
    }

    private const int ShowMinimized = 2, ShowMaximized = 3, RestoreToMaximized = 2;

    // Returns whether it was maximized (or minimized from maximized), so that can be put back later.
    private bool BringBackToNormal(nint window)
    {
        bool maximized = User32.IsZoomed(window) ||
                         (User32.IsIconic(window) && (ReadPlacement(window).Flags & RestoreToMaximized) != 0);
        if (!User32.IsIconic(window) && !User32.IsZoomed(window)) return false;
        EnsureResponsive(window);
        _changed[window].Identity.Require();
        for (int i = 0; i < 2 && (User32.IsIconic(window) || User32.IsZoomed(window)); i++)
            User32.ShowWindow(window, User32.SW_RESTORE); // Minimized from maximized takes two: back to maximized, then normal.
        if (User32.IsIconic(window) || User32.IsZoomed(window))
            throw new WindowOperationException(T("errors.window.showNormally"));
        return maximized;
    }

    public nint[] VisiblePinnedWindows()
    {
        lock (_gate)
        {
            return _changed
                .Where(pair =>
                    pair.Value is { Pinned: true, PinPaused: false, PlacementBeforePeek: null } &&
                    (!pair.Value.Hidden || pair.Value.HiddenButUsable) &&
                    pair.Value.Identity.Matches())
                .Select(pair => pair.Key)
                .ToArray();
        }
    }

    public void Refresh(Point cursor, bool opaqueOnHover, bool pausePinWhenMaximized)
    {
        var undone = new List<(nint Window, string Text)>();
        RefreshRecords(cursor, opaqueOnHover, pausePinWhenMaximized, undone);
        foreach ((nint window, string text) in undone) ChangeUndone?.Invoke(window, text);
    }

    public event Action<nint, string>? ChangeUndone;

    private void RefreshRecords(Point cursor, bool opaqueOnHover, bool pausePinWhenMaximized, List<(nint Window, string Text)> undone)
    {
        lock (_gate)
        {
            foreach ((nint window, ChangedWindow state) in _changed.ToArray())
            {
                if (!state.Identity.Matches())
                {
                    _changed.Remove(window);
                    continue;
                }

                if (state.PlacementBeforeRollUp is not null) StillRolledUp(window, state);
                if (state.BorderlessFilled) StillFilled(window, state);
                // What a window painted just as its frame went can be lost, leaving the part it grew by empty, with what
                // is behind showing there. Asked to paint again once Windows has settled it.
                if (state.RepaintsLeft > 0)
                {
                    state.RepaintsLeft--;
                    User32.RedrawWindow(window, 0, 0, User32.RDW_INVALIDATE | User32.RDW_ERASE | User32.RDW_ALLCHILDREN);
                }

                // Under Dark or Glass only the pin is the window's own to keep: its opacity is what hides it there.
                bool drawnByEffect = state.Hidden && state.HiddenButUsable;
                if (state.Hidden && !drawnByEffect || state.PlacementBeforePeek is not null)
                    continue;

                try
                {
                    if (!drawnByEffect)
                    {
                        if (StillLayered(window, state) is { } layer) undone.Add((window, layer));
                        StillCropped(window, state);
                        FollowHover(window, state, cursor, opaqueOnHover);
                    }
                    if (StillPinned(window, state) is { } pin) undone.Add((window, pin));
                    FollowMaximized(window, state, pausePinWhenMaximized);
                }
                catch (WindowOperationException caught)
                {
                    // Tried again on the next pass; nothing here is worth interrupting anyone for.
                    Diagnostics.Log.Swallowed(caught);
                }
            }
        }
    }

    private const int PinTakingsAllowed = 3;
    private const long PinTakingSpan = 10_000;

    // Put back unless the window now covers its display as the app's own full screen (WinScreen's own fill doesn't
    // count). A program that keeps taking it wins after a few tries rather than the two fighting forever, and the
    // person is told.
    private string? StillPinned(nint window, ChangedWindow state)
    {
        if (!state.Pinned || state.PinPaused || User32.IsIconic(window) || IsTopmost(window) || TopLayer.IsUnpinnedForNow(window)) return null;
        if (CoversItsDisplay(window) && !state.BorderlessFilled || !AnswersQuickly(window)) return null;
        long now = Environment.TickCount64;
        if (state.PinTakenSince == 0 || now - state.PinTakenSince > PinTakingSpan)
        {
            state.PinTakenSince = now;
            state.PinRestores = 0;
        }
        if (++state.PinRestores > PinTakingsAllowed)
        {
            state.Pinned = false;
            state.PinTakenSince = 0;
            Diagnostics.Log.Event("pin.lost", ("program", Diagnostics.LogValue.ProgramOf(window)));
            return string.Format(T("errors.pin.taken"), WindowInfo.Title(window));
        }
        try
        {
            SetTopmost(window, true, state.Identity);
            Diagnostics.Log.Event("pin.restored", ("program", Diagnostics.LogValue.ProgramOf(window)));
        }
        catch (WindowOperationException failure) { Diagnostics.Log.Swallowed(failure); }
        return null;
    }

    private static bool CoversItsDisplay(nint window) =>
        User32.GetWindowRect(window, out Rect r) &&
        Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom).Contains(Screen.FromHandle(window).Bounds);

    // The app rewrote its own transparency or click-through: WinScreen lets go rather than fight it or later put back
    // something the app now owns. Seen on two checks in a row, so a moment in passing doesn't count.
    private string? StillLayered(nint window, ChangedWindow state)
    {
        if (!state.Layered && !state.ClickThrough) return null;
        long style;
        try { style = ReadExStyle(window); }
        catch (WindowOperationException) { return null; }
        bool layerLost = state.Layered && (style & User32.WS_EX_LAYERED) == 0;
        bool throughLost = state.ClickThrough && (style & User32.WS_EX_TRANSPARENT) == 0;
        bool rewritten = false;
        if (state.Layered && !layerLost && User32.GetLayeredWindowAttributes(window, out _, out byte alpha, out uint flags))
        {
            byte expected = state.SolidWhileHovered ? (byte)255 : state.Alpha;
            rewritten = ((flags & User32.LWA_ALPHA) != 0 ? alpha : (byte)255) != expected ||
                        state.GlassColor is not null != ((flags & User32.LWA_COLORKEY) != 0);
        }
        if (!layerLost && !throughLost && !rewritten)
        {
            state.LayerDriftSeen = false;
            return null;
        }
        if (!state.LayerDriftSeen)
        {
            state.LayerDriftSeen = true;
            return null;
        }
        state.LayerDriftSeen = false;
        Diagnostics.Log.Event("layered.rewritten", ("layer", layerLost || rewritten), ("clickThrough", throughLost),
            ("program", Diagnostics.LogValue.ProgramOf(window)));
        if (layerLost || rewritten)
        {
            state.OwnedStyles &= ~User32.WS_EX_LAYERED; // Put back must leave the app's own layering alone.
            state.Layered = false;
            state.Alpha = 255;
            state.GlassColor = null;
            state.SolidWhileHovered = false;
            state.AlphaFromClickThrough = null;
        }
        if (throughLost)
        {
            state.OwnedStyles &= ~User32.WS_EX_TRANSPARENT;
            state.ClickThrough = false;
        }
        TrySaveJournal();
        return string.Format(T("errors.layered.rewritten"), WindowInfo.Title(window));
    }

    private const int MostCropsPutBack = 5;

    // A crop keeps its rectangle through a resize (one made from a control follows the control instead).
    private void StillCropped(nint window, ChangedWindow state)
    {
        if (!state.Cropped || User32.IsIconic(window)) return;
        Rectangle? found = WindowInfo.ShapeOf(window);
        if (found is null && state.FrameDrawingOff && state.CropPart is { } lost && state.CropsPutBack < MostCropsPutBack)
        {
            state.CropsPutBack++;
            nint region = User32.CreateRectRgn(lost.Left, lost.Top, lost.Right, lost.Bottom);
            if (User32.SetWindowRgn(window, region, true) == 0) User32.DeleteObject(region);
            Diagnostics.Log.Event("crop.putBack", ("program", Diagnostics.LogValue.ProgramOf(window)), ("times", state.CropsPutBack));
            found = WindowInfo.ShapeOf(window);
        }
        if (found is { } shape)
        {
            if (StopFrameDrawing(window, state)) TrySaveJournal();
            // Put back a few times only: an app that keeps replacing it is left with its own.
            if (state.FrameDrawingOff && state.CropPart is { } part && shape != part && state.CropsPutBack < MostCropsPutBack)
            {
                state.CropsPutBack++;
                nint region = User32.CreateRectRgn(part.Left, part.Top, part.Right, part.Bottom);
                if (User32.SetWindowRgn(window, region, true) == 0) User32.DeleteObject(region);
                Diagnostics.Log.Event("crop.putBack", ("program", Diagnostics.LogValue.ProgramOf(window)), ("times", state.CropsPutBack));
            }
            return;
        }
        state.Cropped = false;
        RestoreFrameLook(window, state);
        Diagnostics.Log.Event("crop.ended",("program", Diagnostics.LogValue.ProgramOf(window)));
    }

    private void FollowHover(nint window, ChangedWindow state, Point cursor, bool opaqueOnHover)
    {
        if (!state.Layered || !User32.GetWindowRect(window, out Rect r))
            return;

        // A click-through window is hovered to reach what's behind it, so it must stay see-through.
        bool solid = opaqueOnHover && !state.ClickThrough &&
                     Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom).Contains(cursor);
        if (solid != state.SolidWhileHovered)
        {
            WriteLayered(window, state, solid ? (byte)255 : state.Alpha);
            state.SolidWhileHovered = solid;
        }
    }

    private void FollowMaximized(nint window, ChangedWindow state, bool pausePinWhenMaximized)
    {
        if (!state.Pinned)
            return;

        bool pause = pausePinWhenMaximized && User32.IsZoomed(window);
        if (pause && !state.PinPaused)
        {
            Prepare(window, state, User32.WS_EX_TOPMOST);
            SetTopmost(window, false, state.Identity);
            state.PinPaused = true;
        }
        else if (!pause && state.PinPaused && User32.GetForegroundWindow() == window)
        {
            Prepare(window, state, User32.WS_EX_TOPMOST);
            SetTopmost(window, true, state.Identity);
            state.PinPaused = false;
        }
    }

    public bool CanControl(nint window) => Refusal(window) is null;

    public static bool IsShell(nint window) => window == User32.GetShellWindow() || window == User32.GetDesktopWindow() ||
                                               ShellClasses.Contains(WindowInfo.ClassName(window));

    public string? Refusal(nint window)
    {
        if (window == 0 || !User32.IsWindow(window))
            return T("errors.window.noSelection");
        if (window == User32.GetShellWindow() || window == User32.GetDesktopWindow() ||
            ShellClasses.Contains(WindowInfo.ClassName(window)))
            return T("errors.window.shell");

        User32.GetWindowThreadProcessId(window, out uint processId);
        if (OwnProcess.Is(processId))
            return T("errors.window.ownProcess");

        string program = WindowInfo.ProcessName(processId);
        if (ShellPrograms.Contains(program))
            return T("errors.window.shell");
        if (_excluded.Contains(program))
            return string.Format(
                T("errors.program.excluded"), program);
        if (_included.Count > 0 && !_included.Contains(program))
            return string.Format(
                T("errors.program.notIncluded"), program);
        return null;
    }

    public bool HasChanges(nint window)
    {
        lock (_gate)
            return _changed.TryGetValue(window, out ChangedWindow? state) && state.Identity.Matches();
    }

    public bool TogglePin(nint window)
    {
        lock (_gate)
        {
            ChangedWindow state = Track(window);
            bool pin = !state.Pinned;
            Prepare(window, state, User32.WS_EX_TOPMOST);
            // Hidden behind a view or tile, brought forward it would come out from behind it (its tile took that as the
            // person picking it): it is only marked on top here, and the pin check keeps it there once it is shown.
            if (pin && state.Hidden)
                SetTopmost(window, true, state.Identity);
            else if (pin)
                Pin(window, state.Identity);
            else
                SetTopmost(window, false, state.Identity);
            state.Pinned = pin;
            SaveJournal();
            return pin;
        }
    }

    public byte ChangeOpacity(nint window, int delta)
    {
        lock (_gate)
        {
            ChangedWindow state = Track(window);
            byte from = state.Hidden ? state.AlphaBeforeHiding : state.Alpha;
            byte alpha = (byte)Math.Clamp((from <= MinimumOpacity ? 0 : from) + delta, MinimumOpacity, 255);
            return Opacity(window, state, alpha);
        }
    }

    public byte SetOpacity(nint window, byte alpha)
    {
        lock (_gate)
            return Opacity(window, Track(window), Math.Max(alpha, MinimumOpacity));
    }

    public event Action<nint, byte>? OpacityChanged;

    // A hidden window keeps the opacity for when it's shown: given now, it showed the window through whatever hid it,
    // and under Dark or Glass the window lost its see-through.
    private byte Opacity(nint window, ChangedWindow state, byte alpha)
    {
        if (state.Hidden)
        {
            Prepare(window, state);
            state.Layered = true;
            state.AlphaBeforeHiding = alpha;
        }
        else ApplyAlpha(window, state, alpha);
        SaveJournal();
        OpacityChanged?.Invoke(window, alpha);
        return alpha;
    }

    public byte OpacityOf(nint window)
    {
        lock (_gate)
            return _changed.TryGetValue(window, out ChangedWindow? state) && state.Identity.Matches() && state.Layered
                ? (state.Hidden ? state.AlphaBeforeHiding : state.Alpha)
                : (byte)255;
    }

    // A window kept on top can't be at the bottom, so it stops being kept on top until it's put back.
    public void SendToBottom(nint window)
    {
        if (Refusal(window) is { } refusal)
            throw new WindowOperationException(refusal);
        if (OutOfSight(window))
            throw new WindowOperationException(T("errors.window.showFirst"));
        EnsureResponsive(window);
        lock (_gate)
        {
            // A pin paused while maximized has no topmost bit right now, but would come back on top once restored.
            bool pinned = _changed.TryGetValue(window, out ChangedWindow? known) && known.Identity.Matches() && known.Pinned;
            if (pinned || (User32.GetWindowLongPtr(window, User32.GWL_EXSTYLE) & User32.WS_EX_TOPMOST) != 0)
            {
                ChangedWindow state = Track(window);
                Prepare(window, state, User32.WS_EX_TOPMOST); // Recorded, so Put back makes it topmost again.
                SetTopmost(window, false, state.Identity);
                state.Pinned = false;
                state.PinPaused = false;
                SaveJournal();
            }
            const uint flags = User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE;
            if (!User32.SetWindowPos(window, User32.HWND_BOTTOM, 0, 0, 0, 0, flags))
                throw Failure(T("actions.move"), window);
        }
    }

    // On means at the default level, as the menu shows it: from any other level it goes there.
    public byte ToggleDefaultOpacity(nint window)
    {
        return SetOpacity(window, IsAtDefaultOpacity(window) ? (byte)255 : DefaultOpacity);
    }

    public bool IsAtDefaultOpacity(nint window) => OpacityOf(window) is var alpha && alpha < 255 && alpha == DefaultOpacity;

    public bool ToggleClickThrough(nint window)
    {
        lock (_gate)
        {
            ChangedWindow state = Track(window);
            bool on = !state.ClickThrough;
            if (on && !state.Layered)
            {
                ApplyAlpha(window, state, DefaultOpacity);
                state.AlphaFromClickThrough = state.Alpha;
            }

            Prepare(window, state, User32.WS_EX_TRANSPARENT);
            long style = ReadExStyle(window);
            WriteExStyle(window, on ? style | User32.WS_EX_TRANSPARENT : style & ~User32.WS_EX_TRANSPARENT);
            state.ClickThrough = on;
            if (!on)
            {
                // Takes back the transparency click-through added, unless the person has since chosen a level.
                if (state.AlphaFromClickThrough == state.Alpha)
                    ApplyAlpha(window, state, 255);
                state.AlphaFromClickThrough = null;
            }

            SaveJournal();
            return on;
        }
    }

    public int ClickThroughCount
    {
        get { lock (_gate) return _changed.Values.Count(state => state.ClickThrough && state.Identity.Matches()); }
    }

    public nint[] GlassWindows
    {
        get { lock (_gate) return [.. _changed.Where(pair => pair.Value.GlassColor is not null && pair.Value.Identity.Matches()).Select(pair => pair.Key)]; }
    }

    // A window already on top by itself isn't counted.
    public int PinnedCount
    {
        get { lock (_gate) return _changed.Values.Count(state => PinnedHere(state) && state.Identity.Matches()); }
    }

    private static bool PinnedHere(ChangedWindow state) => state.Pinned && (state.OriginalExStyle & User32.WS_EX_TOPMOST) == 0;

    public int TurnOffClickThroughEverywhere() =>
        Everywhere(state => state.ClickThrough, (window, state) =>
        {
            if (!state.Hidden)
            {
                ToggleClickThrough(window);
                return;
            }
            // Hidden for a view: the window must stay click-through while hidden, so only what it goes back to changes.
            bool brighter = state.AlphaFromClickThrough == state.AlphaBeforeHiding;
            if (brighter) state.AlphaBeforeHiding = 255;
            state.AlphaFromClickThrough = null;
            if (state.HiddenButUsable) WriteExStyle(window, ReadExStyle(window) & ~User32.WS_EX_TRANSPARENT);
            state.ClickThrough = false;
            if (brighter) OpacityChanged?.Invoke(window, 255);
        });

    public int UnpinEverywhere() =>
        Everywhere(PinnedHere, (window, state) =>
        {
            if (state.Hidden && !state.HiddenButUsable) state.Pinned = false; // Hidden for a view: it goes back unpinned when shown.
            else TogglePin(window);
        });

    private int Everywhere(Func<ChangedWindow, bool> wanted, Action<nint, ChangedWindow> change)
    {
        lock (_gate)
        {
            var problems = new List<string>();
            foreach ((nint window, ChangedWindow state) in _changed.ToArray())
            {
                if (!wanted(state) || !state.Identity.Matches()) continue;
                try { change(window, state); }
                catch (WindowOperationException failure) { problems.Add(WindowInfo.Title(window) + ": " + failure.Message); }
            }
            SaveJournal();
            RestoreFailures = problems;
            return problems.Count;
        }
    }

    public bool IsHidden(nint window)
    {
        lock (_gate)
            return _changed.TryGetValue(window, out ChangedWindow? state) && state.Identity.Matches() && state.Hidden;
    }

    public bool IsDrawnByEffect(nint window)
    {
        lock (_gate)
            return _changed.TryGetValue(window, out ChangedWindow? state) && state.Identity.Matches() && state.Hidden && state.HiddenButUsable;
    }

    public bool IsPeeking(nint window)
    {
        lock (_gate)
            return _changed.TryGetValue(window, out ChangedWindow? state) && state.Identity.Matches() &&
                   state.PlacementBeforePeek is not null;
    }

    // Windows stops repainting minimized and fully off-screen windows, which would freeze a live view of it.
    public void Hide(nint window)
    {
        lock (_gate)
        {
            ChangedWindow state = Track(window);
            if (state.Hidden)
                return;
            if (state.PlacementBeforeBorderless is not null)
                throw new WindowOperationException(T("errors.borderless.disableFirst"));
            EnsureLayeringSafe(state);
            EnsureResponsive(window); // Before anything in the record changes, so a hung window is left as it was.
            // Lifted while covered, it is see-through and on top already: it stays so, now hidden.
            bool lifted = TakeOverLift(state);
            if (!lifted) state.AlphaBeforeHiding = state.Layered ? state.Alpha : (byte)255;
            state.Hidden = true;
            try
            {
                Prepare(window, state, User32.WS_EX_LAYERED | User32.WS_EX_TRANSPARENT | User32.WS_EX_TOPMOST);
                Conceal(window, state);
            }
            catch (WindowOperationException)
            {
                NotHiddenAfterAll(window, state, lifted);
                throw;
            }
            LiftWhileHidden(window, state);
        }
    }

    // The app refused to become see-through: it mustn't stay recorded as hidden, or WinScreen would keep a recovery
    // record, and a watcher, for a window it never hid. A lifted window goes back to being recorded as lifted.
    private void NotHiddenAfterAll(nint window, ChangedWindow state, bool lifted)
    {
        state.Hidden = false;
        state.HiddenButUsable = false;
        state.LiftedWhileCovered = lifted;
        if (!lifted)
            try
            {
                RestoreBorder(window, state);
                if (!state.ClickThrough) WriteExStyle(window, ReadExStyle(window) & ~User32.WS_EX_TRANSPARENT);
            }
            catch (WindowOperationException caught) { Diagnostics.Log.Swallowed(caught); }
        try { SaveJournal(); }
        catch (WindowOperationException caught) { Diagnostics.Log.Swallowed(caught); }
    }

    // Left clickable and in its place in the stack, for an effect that draws it again on top. Recovery treats it like
    // any hidden window.
    public void ConcealSolid(nint window)
    {
        lock (_gate)
        {
            ChangedWindow state = Track(window);
            if (state.Hidden)
                return;
            EnsureLayeringSafe(state);
            EnsureResponsive(window); // Before anything in the record changes, so a hung window is left as it was.
            bool lifted = TakeOverLift(state);
            if (!lifted) state.AlphaBeforeHiding = state.Layered ? state.Alpha : (byte)255;
            state.Hidden = true;
            state.HiddenButUsable = true;
            try
            {
                Prepare(window, state, User32.WS_EX_LAYERED | User32.WS_EX_TRANSPARENT);
                Conceal(window, state);
            }
            catch (WindowOperationException)
            {
                NotHiddenAfterAll(window, state, lifted);
                throw;
            }
            if (lifted)
                User32.SetWindowPos(window, User32.HWND_NOTOPMOST, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        }
    }

    // behind: a window it goes just behind, before it fades in (kept on top while hidden, it would come back above all).
    public void Show(nint window, nint behind = 0)
    {
        lock (_gate)
        {
            if (!_changed.TryGetValue(window, out ChangedWindow? state) || !state.Hidden)
                return;

            bool parked = state.Parked;
            if (parked) Unpark(window);
            bool placed = behind != 0 && behind != window && !state.Pinned && User32.IsWindow(behind) &&
                (ReadExStyle(behind) & User32.WS_EX_TOPMOST) == 0 &&
                User32.SetWindowPos(window, behind, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
            RestoreSwitcher(window, state);
            RestoreTaskbarButton(window, state);
            if (parked)
            {
                // Let the app repaint at its restored placement while it remains fully transparent.
                User32.SendMessageTimeout(window, 0x000F, 0, 0, 2, 100, out _);
                Thread.Sleep(50);
                // The first step records what was put back above; the rest change nothing recovery reads (it puts back
                // OriginalAlpha), and each record is written through to the disk.
                for (int step = 1; step < 8; step++)
                {
                    ApplyAlpha(window, state, (byte)(state.AlphaBeforeHiding * step / 8), journal: step == 1);
                    Thread.Sleep(10);
                }
            }
            Reveal(window, state, keepPlace: placed);
            state.Hidden = false;
            state.HiddenButUsable = false;
            state.ReturnTo = null;
            SaveJournal();
        }
    }

    // Safe to call at any time, including during a crash.
    public int RestoreAll()
    {
        lock (_gate)
        {
            if (_recoveryBlocked)
                RecoverFromJournal(); // Whatever stopped it being read may have cleared.

            int failed = 0;
            var problems = new List<string>();
            foreach ((nint window, ChangedWindow state) in _changed.ToArray())
            {
                if (!state.Identity.Matches() || OutOfReach(state.Identity))
                {
                    _changed.Remove(window);
                    continue;
                }

                try
                {
                    Restore(window, state);
                    _changed.Remove(window);
                }
                catch (WindowOperationException failure)
                {
                    failed++;
                    problems.Add(WindowInfo.Title(window) + ": " + failure.Message);
                    Diagnostics.Log.Event("restore.failed", ("program", Diagnostics.LogValue.ProgramOf(window)),
                        ("class", Diagnostics.LogValue.ClassOf(window)), ("hidden", state.Hidden), ("parked", state.Parked));
                }
            }

            // A record that can't be cleared isn't a window left changed, so it can't hold up exit: the
            // next start finds its window restored or gone. While blocked, nothing has been changed at all.
            if (!_recoveryBlocked)
            {
                try
                {
                    SaveJournal();
                }
                catch (WindowOperationException failure)
                {
                    problems.Add(failure.Message);
                    Diagnostics.Log.Error("journal.saveFailed", failure);
                }
            }

            RestoreFailures = problems;
            return failed;
        }
    }

    // An administrator app's window, which the ordinary copy can't change: a record of one is of nothing it did (its
    // helper keeps its own), and putting it back failed every time, so WinScreen couldn't exit.
    private static bool OutOfReach(WindowIdentity identity)
    {
        if (ProcessInfo.SelfElevated || !ProcessInfo.IsElevated(identity.ProcessId)) return false;
        Diagnostics.Log.Event("restore.outOfReach", ("program", Diagnostics.LogValue.ProgramOf(identity.Window)));
        return true;
    }

    public void RecoverFromJournal()
    {
        if (journal is null)
            return;
        using Mutex recovery = RecoveryWatcher.ForRecovery(out bool held, journal.RecoveryMutex);
        if (!held)
        {
            _recoveryBlocked = true;
            RecoveryWarning = T("errors.recovery.busy");
            return;
        }
        try { RecoverJournalUnderLock(); }
        finally { recovery.ReleaseMutex(); }
    }

    private void RecoverJournalUnderLock()
    {
        lock (_gate)
        {
            var records = journal!.Load();
            _recoveryBlocked = journal.ReadFailed;
            if (records.Length > 0 || journal.ReadFailed || journal.DamagedBackup is not null)
                Diagnostics.Log.Event("journal.read", ("records", records.Length), ("readFailed", journal.ReadFailed),
                    ("damagedKept", journal.DamagedBackup is not null));
            if (_recoveryBlocked)
            {
                RecoveryWarning = string.Format(
                    T(
                        "errors.recovery.readFailed"),
                    journal.FilePath);
                return;
            }

            RecoveryWarning = journal.DamagedBackup is { } backup
                ? string.Format(
                    T(
                        "errors.recovery.damaged"),
                    backup)
                : null;

            foreach (WindowRecord record in records)
            {
                // Legacy records cannot distinguish a reused handle. Preserve them for diagnosis rather than
                // writing an unverifiable snapshot into a potentially unrelated application's window.
                var identity = new WindowIdentity((nint)record.Window, record.ProcessId, record.ThreadId,
                    record.ProcessStartTicks, record.IdentityToken);
                if (!identity.Matches())
                {
                    Diagnostics.Log.Event("journal.windowGone");
                    continue;
                }
                if (OutOfReach(identity)) continue;

                var state = new ChangedWindow
                {
                    Identity = identity,
                    Hidden = record.Concealed || WindowInfo.IsConcealed((nint)record.Window),
                    OwnedStyles = record.OwnedStyles,
                    OriginalExStyle = record.ExStyle,
                    HadLayeredAttributes = record.HadLayeredAttributes,
                    OriginalColorKey = record.ColorKey,
                    OriginalAlpha = record.Alpha,
                    OriginalLayeredFlags = record.LayeredFlags,
                    Pinned = true,
                    Cropped = record.Cropped,
                    FrameDrawingOff = record.FrameDrawingOff,
                    PlacementBeforePeek = record.Placement is null ? null : ToPlacement(record.Placement),
                    PlacementBeforeRollUp = record.RollUpPlacement is null ? null : ToPlacement(record.RollUpPlacement),
                    BorderlessBits = record.StyleBits,
                    PlacementBeforeBorderless = record.BorderlessPlacement is null ? null : ToPlacement(record.BorderlessPlacement),
                    BorderlessOrigin = record.BorderlessOrigin is { } origin ? new Point(origin[0], origin[1]) : null,
                    BorderlessFilled = record.BorderlessFilled,
                    Parked = record.Parked,
                    SwitcherBits = record.SwitcherBits,
                    TaskbarButtonRemoved = record.TaskbarButtonRemoved,
                    OriginalDarkTitleBar = record.OriginalDarkTitleBar,
                    BorderHidden = record.BorderHidden,
                    DisabledWhileHidden = record.DisabledWhileHidden,
                };
                _changed[(nint)record.Window] = state;
            }

            int recovered = _changed.Count;
            int failed = RestoreAll();
            if (recovered > 0) Diagnostics.Log.Event("journal.recovered", ("windows", recovered), ("failed", failed));
            if (failed > 0)
                RecoveryWarning =
                    string.Format(
                        T("errors.recovery.pendingCount"),
                        failed) +
                    Environment.NewLine + string.Join(Environment.NewLine, RestoreFailures);
        }
    }

    private bool _anythingConcealed;

    public event Action<bool>? ConcealmentChanged;

    private void SaveJournal()
    {
        PublishGestureState();
        if (_recoveryBlocked)
            throw new WindowOperationException(RecoveryWarning!);
        try
        {
            journal?.Save(_changed.Where(pair => pair.Value.Identity.Matches())
                .Select(pair => ToRecord(pair.Key, pair.Value)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new WindowOperationException(
                string.Format(T("errors.recovery.saveFailed"), e.Message));
        }

        // After the save, so a watcher that starts now already has this window to recover.
        bool concealed = NeedsRecoveryWatcher;
        if (concealed != _anythingConcealed)
        {
            _anythingConcealed = concealed;
            ConcealmentChanged?.Invoke(concealed);
        }
    }

    private void TrySaveJournal()
    {
        try
        {
            SaveJournal();
        }
        catch (WindowOperationException caught)
        {
            // The failure on its way to the person matters more than this one.
            Diagnostics.Log.Swallowed(caught);
        }
    }

    private static WindowRecord ToRecord(nint window, ChangedWindow state)
    {
        return new WindowRecord(window, state.Identity.ProcessId, state.OriginalExStyle, state.HadLayeredAttributes,
            state.OriginalColorKey,
            state.OriginalAlpha, state.OriginalLayeredFlags,
            state.PlacementBeforePeek is { } p ? FromPlacement(p) : null, state.Cropped)
        {
            Concealed = state.Hidden,
            IdentityToken = state.Identity.Token, ProcessStartTicks = state.Identity.ProcessStartTicks,
            ThreadId = state.Identity.ThreadId, OwnedStyles = state.OwnedStyles,
            RollUpPlacement = state.PlacementBeforeRollUp is { } rolled ? FromPlacement(rolled) : null,
            StyleBits = state.BorderlessBits,
            BorderlessPlacement = state.PlacementBeforeBorderless is { } borderless ? FromPlacement(borderless) : null,
            BorderlessOrigin = state.BorderlessOrigin is { } origin ? [origin.X, origin.Y] : null,
            BorderlessFilled = state.BorderlessFilled,
            Parked = state.Parked,
            SwitcherBits = state.SwitcherBits,
            TaskbarButtonRemoved = state.TaskbarButtonRemoved,
            OriginalDarkTitleBar = state.OriginalDarkTitleBar,
            BorderHidden = state.BorderHidden,
            DisabledWhileHidden = state.DisabledWhileHidden,
            FrameDrawingOff = state.FrameDrawingOff,
        };
    }

    private static int[] FromPlacement(WindowPlacement p) =>
    [
        p.Flags, p.ShowCommand, p.MinimizedPosition.X, p.MinimizedPosition.Y, p.MaximizedPosition.X,
        p.MaximizedPosition.Y,
        p.NormalPosition.Left, p.NormalPosition.Top, p.NormalPosition.Right, p.NormalPosition.Bottom,
    ];

    private static WindowPlacement ToPlacement(int[] v) => new()
    {
        Length = Marshal.SizeOf<WindowPlacement>(),
        Flags = v[0],
        ShowCommand = v[1],
        MinimizedPosition = new NativePoint { X = v[2], Y = v[3] },
        MaximizedPosition = new NativePoint { X = v[4], Y = v[5] },
        NormalPosition = new Rect(v[6], v[7], v[8], v[9]),
    };

    private void FinishPeek(nint window, ChangedWindow state)
    {
        if (state.PlacementBeforePeek is not { } placement)
            return;

        state.Identity.Require();
        var failures = new List<string>();
        if (state.Parked)
        {
            User32.SendMessageTimeout(window, 0x001F /* WM_CANCELMODE */, 0, 0, 2, 30, out _);
            // Only enhanced sessions leave this marker after a crash. Ordinary recovery keeps its
            // existing message semantics; no blanket leave is sent to the source's child windows.
            nint owner = User32.GetProp(window, EnhancedHoverOwnerProperty);
            if (owner != 0)
            {
                User32.SendMessageTimeout(window, 0x02A3 /* WM_MOUSELEAVE */, 0, 0, 2, 30, out _);
                if (User32.GetProp(window, EnhancedHoverOwnerProperty) == owner)
                {
                    User32.RemoveProp(window, EnhancedHoverOwnerProperty);
                    if (User32.GetProp(window, EnhancedHoverActiveProperty) == owner) User32.RemoveProp(window, EnhancedHoverActiveProperty);
                }
            }
        }
        // Full screen now, it may have gone so while parked and will go back to the parked spot when it leaves.
        bool fullScreen = state.Parked && User32.GetWindowRect(window, out Rect shown) && FillsAMonitor(
            Rectangle.FromLTRB(shown.Left, shown.Top, shown.Right, shown.Bottom), Screen.AllScreens.Select(screen => screen.Bounds).ToArray());
        Attempt("peek-pin", () => SetTopmost(window, state.Pinned, state.Identity));
        Attempt("peek-placement", () => WritePlacement(window, placement));
        Attempt("peek-putBack", () => PutBackAfterParking(window, state));
        if (state.Hidden)
            Attempt("peek-hide", () =>
            {
                Conceal(window, state);
                LiftWhileHidden(window, state);
            });
        if (User32.GetWindowRect(window, out Rect back))
            Diagnostics.Log.Event("window.unparked", PlaceFields(window, Rectangle.FromLTRB(back.Left, back.Top, back.Right, back.Bottom),
                ("wasParked", state.Parked), ("maximized", placement.ShowCommand == ShowMaximized), ("fullScreen", fullScreen),
                ("failed", failures.Count > 0)));
        if (failures.Count > 0)
            throw new WindowOperationException(string.Join(Environment.NewLine, failures));
        if (fullScreen) WatchForReturn(window, placement);
        state.PlacementBeforePeek = null;
        state.Parked = false;
        state.HoverParking = false;
        state.ReachableWanted = false;
        state.CoveredAMonitor = false;
        state.LooseSince = 0;

        void Attempt(string step, Action action)
        {
            try
            {
                state.Identity.Require();
                Checkpoint?.Invoke(step, window);
                action();
            }
            catch (WindowOperationException e)
            {
                failures.Add(e.Message);
            }
        }
    }

    // Windows passes presses through a window at level 0, page, title bar and buttons alike, so one an effect draws
    // again gets the faintest level above it.
    private void Conceal(nint window, ChangedWindow state)
    {
        ApplyAlpha(window, state, state.HiddenButUsable ? UsableHiddenOpacity : HiddenOpacity);
        if (state.HiddenButUsable && !state.ClickThrough)
            WriteExStyle(window, ReadExStyle(window) & ~User32.WS_EX_TRANSPARENT);
        else
            WriteExStyle(window, ReadExStyle(window) | User32.WS_EX_TRANSPARENT);
        HideBorder(window, state);
    }

    // Windows 11's thin window border doesn't fade with the window, so it's taken off while hidden. Windows can't say
    // what colour an app chose for it, so it goes back to the default.
    private static void HideBorder(nint window, ChangedWindow state)
    {
        if (state.BorderHidden || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        state.BorderHidden = true; // Recorded first, so recovery puts it back even if this is the last thing that happens.
        if (Dwmapi.DwmSetWindowAttribute(window, Dwmapi.DWMWA_BORDER_COLOR, Dwmapi.DWMWA_COLOR_NONE, sizeof(int)) != 0)
            state.BorderHidden = false;
    }

    private static void RestoreBorder(nint window, ChangedWindow state)
    {
        if (!state.BorderHidden) return;
        Dwmapi.DwmSetWindowAttribute(window, Dwmapi.DWMWA_BORDER_COLOR, Dwmapi.DWMWA_COLOR_DEFAULT, sizeof(int));
        state.BorderHidden = false;
    }

    // Not while the app has a dialog of its own up over it: the app disabled it for that and enables it when the dialog
    // closes.
    private static void EnableAgain(nint window, ChangedWindow state)
    {
        nint popup = User32.GetLastActivePopup(window);
        bool dialogUp = popup != 0 && popup != window && User32.IsWindowVisible(popup) && User32.IsWindowEnabled(popup);
        if (!dialogUp && !User32.IsWindowEnabled(window))
        {
            EnsureResponsive(window); // A hung app: this step fails like the others and is tried again.
            User32.EnableWindow(window, true);
        }
        state.DisabledWhileHidden = false;
    }

    // keepPlace: already put where it goes in the order. Taking "on top" off raises a window to the top of the others,
    // even one that isn't on top.
    private void Reveal(nint window, ChangedWindow state, bool keepPlace = false)
    {
        state.SolidWhileHovered = false;
        RestoreBorder(window, state);
        if (state.Layered || state.AlphaBeforeHiding != 255) // Never made see-through: nothing to put back.
            ApplyAlpha(window, state, state.AlphaBeforeHiding);
        if (!state.ClickThrough)
            WriteExStyle(window, ReadExStyle(window) & ~User32.WS_EX_TRANSPARENT);
        if (state.Pinned) return;
        if (keepPlace && !IsTopmost(window)) TopLayer.PinChanged(window, false);
        else TrySetTopmost(window, false, state.Identity);
    }

    // Chromium and Electron apps stop drawing once covered, which would freeze their view. A hidden window can't be
    // seen or clicked, so keeping it above others costs nothing. Not Pinned: the person didn't pin it, and a refusal
    // isn't worth stopping for.
    private static void LiftWhileHidden(nint window, ChangedWindow state)
    {
        if (!state.Pinned)
            TrySetTopmost(window, true, state.Identity);
    }

    // Windows can ignore topmost for a background window, so it's brought forward for a moment if needed and the focus
    // goes back.
    private static void TrySetTopmost(nint window, bool topmost, WindowIdentity identity)
    {
        try
        {
            SetTopmost(window, topmost, identity);
            return;
        }
        catch (WindowOperationException caught)
        {
            // Fall through to bringing it forward.
            Diagnostics.Log.Swallowed(caught);
        }

        nint previous = User32.GetForegroundWindow();
        try
        {
            for (int attempt = 0; attempt < PinAttempts && User32.GetForegroundWindow() != window; attempt++)
            {
                User32.SetForegroundWindow(window);
                if (User32.GetForegroundWindow() != window)
                    Thread.Sleep(PinRetryMilliseconds);
            }

            SetTopmost(window, topmost, identity);
        }
        catch (WindowOperationException caught)
        {
            // Owned in the journal, so Restore all windows and crash recovery still put it right.
            Diagnostics.Log.Swallowed(caught);
        }
        finally
        {
            if (previous != 0 && previous != window)
                User32.SetForegroundWindow(previous);
        }
    }

    private void Move(nint window, Point position)
    {
        EnsureResponsive(window);
        _changed[window].Identity.Require();
        const uint flags = User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE;
        if (!User32.SetWindowPos(window, 0, position.X, position.Y, 0, 0, flags))
            throw Failure(T("actions.move"), window);
    }

    private static WindowPlacement ReadPlacement(nint window)
    {
        var placement = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
        if (!User32.GetWindowPlacement(window, ref placement))
            throw Failure(T("actions.readPosition"), window);
        return placement;
    }

    private void WritePlacement(nint window, WindowPlacement placement)
    {
        EnsureResponsive(window);
        _changed[window].Identity.Require();
        const int showNormal = 1;
        // Hidden by its own app (gone to the tray) while WinScreen had it: put back where it was, still hidden.
        if (!User32.IsWindowVisible(window))
            placement.ShowCommand = User32.SW_HIDE;
        else if (placement.ShowCommand == showNormal)
            placement.ShowCommand = User32.SW_SHOWNOACTIVATE;
        if (!User32.SetWindowPlacement(window, ref placement))
            throw Failure(T("actions.restorePosition"), window);
    }

    private void Restore(nint window, ChangedWindow state)
    {
        state.Identity.Require();
        var failures = new List<string>();
        if (state.PlacementBeforePeek is not null)
            Attempt("restore-placement", () => FinishPeek(window, state));
        if (state.PlacementBeforeRollUp is not null)
            Attempt("restore-rollup", () => RollDown(window, state));
        if (state.Cropped)
            Attempt("restore-crop", () => ClearCrop(window, state));
        if (state.PlacementBeforeBorderless is not null)
            Attempt("restore-borderless", () => RemoveBorderless(window, state));
        if (state.SwitcherBits is not null)
            Attempt("restore-switcher", () => RestoreSwitcher(window, state));
        if (state.TaskbarButtonRemoved)
            Attempt("restore-taskbar", () => RestoreTaskbarButton(window, state));
        if (state.OriginalDarkTitleBar is not null)
            Attempt("restore-titlebar", () => RestoreTitleBar(window, state));
        if (state.BorderHidden)
            Attempt("restore-border", () => RestoreBorder(window, state));
        if (state.DisabledWhileHidden)
            Attempt("restore-enabled", () => EnableAgain(window, state));
        bool restoredAttributes = !state.HadLayeredAttributes;
        if ((state.OwnedStyles & User32.WS_EX_LAYERED) != 0 && state.HadLayeredAttributes)
            Attempt("restore-alpha", () =>
            {
                state.Identity.Require();
                if (!User32.SetLayeredWindowAttributes(window, state.OriginalColorKey, state.OriginalAlpha,
                        state.OriginalLayeredFlags))
                    throw Failure(T("actions.restoreOpacity"), window);
                restoredAttributes = true;
            });
        Attempt("restore-styles", () =>
        {
            long mask = state.OwnedStyles & ~User32.WS_EX_TOPMOST;
            if (mask != 0)
                WriteExStyle(window, (ReadExStyle(window) & ~mask) | (state.OriginalExStyle & mask));
            state.OwnedStyles &= restoredAttributes ? ~mask : ~(mask & ~User32.WS_EX_LAYERED);
            state.Layered = (state.OriginalExStyle & User32.WS_EX_LAYERED) != 0;
            state.Alpha = state.OriginalAlpha;
            state.ClickThrough = (state.OriginalExStyle & User32.WS_EX_TRANSPARENT) != 0;
            state.GlassColor = null;
            state.SolidWhileHovered = false;
        });
        if ((state.OwnedStyles & User32.WS_EX_TOPMOST) != 0)
            Attempt("restore-pin", () =>
            {
                SetTopmost(window, (state.OriginalExStyle & User32.WS_EX_TOPMOST) != 0, state.Identity);
                state.OwnedStyles &= ~User32.WS_EX_TOPMOST;
                state.Pinned = (state.OriginalExStyle & User32.WS_EX_TOPMOST) != 0;
                state.PinPaused = false;
            });
        if (failures.Count > 0)
            throw new WindowOperationException(string.Join(Environment.NewLine, failures));
        state.Hidden = false;
        state.HiddenButUsable = false;
        state.LiftedWhileCovered = false;
        state.ConcealmentOwner = null;
        state.ConcealmentYield = null;
        state.ConcealmentTakesBack = null;
        state.ReturnTo = null;

        void Attempt(string step, Action action)
        {
            try
            {
                state.Identity.Require();
                Checkpoint?.Invoke(step, window);
                action();
            }
            catch (WindowOperationException e)
            {
                failures.Add(e.Message);
            }
        }
    }

    public bool RestoreWindow(nint window)
    {
        lock (_gate)
        {
            if (!_changed.TryGetValue(window, out var state))
                return true;
            if (!state.Identity.Matches() || OutOfReach(state.Identity))
                _changed.Remove(window);
            else
            {
                try
                {
                    Restore(window, state);
                    _changed.Remove(window);
                }
                catch (WindowOperationException failure)
                {
                    RestoreFailures = [WindowInfo.Title(window) + ": " + failure.Message];
                    SaveJournal();
                    return false;
                }
            }

            SaveJournal();
            return true;
        }
    }

    private void Prepare(nint window, ChangedWindow state, long styles = 0, bool journal = true)
    {
        state.Identity.Require();
        journal |= (state.OwnedStyles & styles) != styles;
        state.OwnedStyles |= styles;
        if (journal) SaveJournal(); // Must succeed before the first native change, including its intent/owned bits.
        EnsureResponsive(window);
        Checkpoint?.Invoke("before-mutation", window);
    }

    private ChangedWindow Track(nint window)
    {
        if (Refusal(window) is { } refusal)
            throw new WindowOperationException(refusal);
        if (_recoveryBlocked)
            throw new WindowOperationException(RecoveryWarning!);

        if (_changed.TryGetValue(window, out ChangedWindow? existing))
        {
            if (existing.Identity.Matches())
                return existing;
            _changed.Remove(window);
        }

        var identity = WindowIdentity.Capture(window);
        long style = ReadExStyle(window);
        bool layered = (style & User32.WS_EX_LAYERED) != 0;
        uint key = 0, flags = 0;
        byte alpha = 255;
        bool hadAttributes = layered && User32.GetLayeredWindowAttributes(window, out key, out alpha, out flags);
        identity.Require(); // The snapshot must belong to the same lifetime as its recovery identity.

        var state = new ChangedWindow
        {
            Identity = identity,
            OriginalExStyle = style,
            HadLayeredAttributes = hadAttributes,
            OriginalColorKey = key,
            OriginalAlpha = alpha,
            OriginalLayeredFlags = flags,
            Pinned = (style & User32.WS_EX_TOPMOST) != 0,
        };
        if (hadAttributes && (flags & User32.LWA_ALPHA) != 0)
        {
            state.Layered = true;
            state.Alpha = alpha;
        }

        _changed[window] = state;
        return state;
    }

    private void ApplyAlpha(nint window, ChangedWindow state, byte alpha, bool journal = true)
    {
        EnsureLayeringSafe(state);
        Prepare(window, state, User32.WS_EX_LAYERED, journal);
        // Some apps (Qt ones, among others) drop the style again when they maximize or restore, even while hidden; it
        // is put back, or every later step, closing the view included, fails.
        long style = ReadExStyle(window);
        if (!state.Layered || (style & User32.WS_EX_LAYERED) == 0)
        {
            WriteExStyle(window, style | User32.WS_EX_LAYERED);
            // Some apps (WPF ones, among others) manage this style themselves and drop it again at once: then there
            // is no way to make them see-through, and saying so beats a failed system call.
            if ((ReadExStyle(window) & User32.WS_EX_LAYERED) == 0)
                throw new WindowOperationException(T("errors.opacity.refused"));
            state.Layered = true;
        }

        WriteLayered(window, state, state.SolidWhileHovered && !state.Hidden ? (byte)255 : alpha);
        state.Alpha = alpha;
    }

    private static void EnsureLayeringSafe(ChangedWindow state)
    {
        if ((state.OriginalExStyle & User32.WS_EX_LAYERED) != 0 && !state.HadLayeredAttributes)
            throw new WindowOperationException(
                T("errors.opacity.customTransparency"));
    }

    private void WriteLayered(nint window, ChangedWindow state, byte alpha)
    {
        state.Identity.Require();
        uint flags = User32.LWA_ALPHA;
        uint key = 0;
        if (state.GlassColor is { } color)
        {
            flags |= User32.LWA_COLORKEY;
            key = (uint)(color.R | color.G << 8 | color.B << 16);
        }

        if (!User32.SetLayeredWindowAttributes(window, key, alpha, flags))
            throw Failure(T("actions.changeOpacity"), window);
    }

    // Windows can report success for HWND_TOPMOST on a background window and ignore it (Windows 11 26H2), so the window
    // is brought forward first and the result read back.
    public static void Pin(nint window)
    {
        Pin(window, WindowIdentity.Capture(window));
    }

    private static void Pin(nint window, WindowIdentity identity)
    {
        EnsureResponsive(window);
        for (int attempt = 0; attempt < PinAttempts; attempt++)
        {
            identity.Require();
            if (User32.GetForegroundWindow() != window)
                User32.SetForegroundWindow(window);

            if (User32.GetForegroundWindow() == window)
            {
                SetTopmost(window, true, identity);
                TopLayer.Raise(window); // Still under the taskbar, so its icons can be reached.
                return;
            }

            Thread.Sleep(PinRetryMilliseconds);
        }

        throw new WindowOperationException(string.Format(
            T("errors.pin.foregroundDenied"),
            WindowInfo.Title(window)));
    }

    private static bool IsTopmost(nint window) => (ReadExStyle(window) & User32.WS_EX_TOPMOST) != 0;

    private static void SetTopmost(nint window, bool topmost, WindowIdentity identity)
    {
        EnsureResponsive(window);
        identity.Require();
        const uint flags = User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE;
        nint after = topmost ? User32.HWND_TOPMOST : User32.HWND_NOTOPMOST;
        if (!User32.SetWindowPos(window, after, 0, 0, 0, 0, flags))
            throw Failure(topmost ? T("actions.pin") : T("actions.unpin"), window);
        if (IsTopmost(window) != topmost)
            throw new WindowOperationException(string.Format(T("errors.window.changeIgnored"),
                topmost ? T("actions.pin") : T("actions.unpin"), WindowInfo.Title(window)));
        TopLayer.PinChanged(window, topmost);
    }

    private static long ReadExStyle(nint window)
    {
        nint style = User32.GetWindowLongPtr(window, User32.GWL_EXSTYLE);
        if (style == 0 && Marshal.GetLastPInvokeError() != 0)
            throw Failure(T("actions.read"), window);
        return style;
    }

    private void WriteExStyle(nint window, long style)
    {
        EnsureResponsive(window);
        _changed[window].Identity.Require();
        nint previous = User32.SetWindowLongPtr(window, User32.GWL_EXSTYLE, (nint)style);
        if (previous == 0 && Marshal.GetLastPInvokeError() != 0)
            throw Failure(T("actions.change"), window);

        const uint flags = User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE | User32.SWP_FRAMECHANGED;
        _changed[window].Identity.Require();
        if (!User32.SetWindowPos(window, 0, 0, 0, 0, 0, flags | User32.SWP_NOZORDER))
            throw Failure(T("actions.refreshFrame"), window);
    }

    private static WindowOperationException Failure(string action, nint window)
    {
        string reason = new Win32Exception(Marshal.GetLastPInvokeError()).Message;
        return new WindowOperationException(string.Format(T("errors.window.operationFailed"), action,
            WindowInfo.Title(window), reason));
    }

    // Asked before changing a window from a query or the periodic refresh, so a hung app never holds WinScreen up; they
    // try again later.
    private static bool AnswersQuickly(nint window) => AnswersWithin(window, 100);

    internal static bool AnswersWithin(nint window, uint milliseconds) =>
        User32.SendMessageTimeout(window, 0, 0, 0, 0x3, milliseconds, out _) != 0;

    private static void EnsureResponsive(nint window)
    {
        if (User32.SendMessageTimeout(window, 0, 0, 0, 0x3, ResponsiveMilliseconds, out _) == 0)
            throw new WindowOperationException(T("errors.window.unresponsive"));
    }
}

public static class WindowInfo
{
    public enum CaptionButton { Minimize = 2, Maximize = 3, Close = 5 }

    // Where Windows draws the button, which is where a person sees it: an app's own hit-test can follow an older,
    // narrower layout and say "minimize" over the drawn maximize button.
    public static Rectangle? CaptionButtonBounds(nint window, CaptionButton button)
    {
        const int size = 4 + 16 + 6 * 4 + 6 * 16; // TITLEBARINFOEX: size, title bar, six states, six rectangles
        nint buffer = Marshal.AllocHGlobal(size);
        try
        {
            for (int i = 0; i < size; i += 4) Marshal.WriteInt32(buffer, i, 0);
            Marshal.WriteInt32(buffer, 0, size);
            if (User32.SendMessageTimeout(window, 0x033F /* WM_GETTITLEBARINFOEX */, 0, buffer, 0x2, 100, out _) == 0) return null;
            int at = 4 + 16 + 6 * 4 + (int)button * 16;
            int left = Marshal.ReadInt32(buffer, at), top = Marshal.ReadInt32(buffer, at + 4);
            int right = Marshal.ReadInt32(buffer, at + 8), bottom = Marshal.ReadInt32(buffer, at + 12);
            return right > left && bottom > top ? Rectangle.FromLTRB(left, top, right, bottom) : null;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    // Read as an administrator app's can be: its module list (Process.MainModule) is closed to a copy without the rights.
    public static string ExecutablePath(nint window)
    {
        User32.GetWindowThreadProcessId(window, out uint pid);
        return ProcessInfo.PathOf(pid);
    }

    public static (string Label, string Value)[] Facts(nint window)
    {
        uint thread = User32.GetWindowThreadProcessId(window, out uint processId);
        string frame = TryGetFrameBounds(window, out Rectangle bounds, out _)
            ? $"{bounds.Width}×{bounds.Height} @ {bounds.Left}, {bounds.Top}"
            : T("common.unavailable");
        string path = ExecutablePath(window);
        Screen screen = Screen.FromHandle(window);
        return
        [
            (T("window.info.title"), Title(window)),
            (T("window.info.program"), ProcessName(processId)),
            (T("window.info.path"), path.Length > 0 ? path : T("common.unavailable")),
            (T("window.info.hwnd"), $"0x{window:X}"),
            (T("window.info.processId"), processId.ToString()),
            (T("window.info.threadId"), thread.ToString()),
            (T("window.info.class"), ClassName(window)),
            (T("window.info.frame"), frame),
            (T("window.info.display"), $"{screen.DeviceName} ({screen.Bounds.Width}×{screen.Bounds.Height})"),
            (T("pip.scaling"), $"{Dpi.Of(window) * 100 / Dpi.Default}%"),
            (T("window.info.elevated"), ProcessInfo.IsElevated(processId) ? T("common.yes") : T("common.no")),
        ];
    }

    // How most games run today. A maximized window has a title bar and leaves the taskbar alone, so it doesn't count.
    public static bool FillsMonitor(nint window)
    {
        if (window == 0 || WindowController.IsShell(window) || User32.IsIconic(window) ||
            (User32.GetWindowLongPtr(window, User32.GWL_STYLE) & User32.WS_CAPTION) == User32.WS_CAPTION ||
            !User32.GetWindowRect(window, out Rect r))
            return false;
        return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom).Contains(Screen.FromHandle(window).Bounds);
    }

    public static bool IsAvailable(nint window)
    {
        if (!User32.IsWindowVisible(window) || User32.IsIconic(window))
            return false;
        return Dwmapi.DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) != 0 || cloaked == 0;
    }

    public static unsafe string Title(nint window)
    {
        char* buffer = stackalloc char[256];
        int length = User32.GetWindowText(window, buffer, 256);
        return new string(buffer, 0, length);
    }

    public static unsafe string ClassName(nint window)
    {
        char* buffer = stackalloc char[256];
        int length = User32.GetClassName(window, buffer, 256);
        return new string(buffer, 0, length);
    }

    public static string ProgramOf(nint window)
    {
        User32.GetWindowThreadProcessId(window, out uint processId);
        return ProcessName(processId);
    }

    public static bool IsMainWindow(nint window)
    {
        return User32.IsWindowVisible(window)
               && User32.GetWindow(window, User32.GW_OWNER) == 0
               && (User32.GetWindowLongPtr(window, User32.GWL_EXSTYLE) & User32.WS_EX_TOOLWINDOW) == 0
               && Title(window).Length > 0;
    }

    public static bool IsOwnedBy(nint window, nint owner)
    {
        for (int depth = 0; depth < 8 && window != 0; depth++)
        {
            window = User32.GetWindow(window, User32.GW_OWNER);
            if (window == owner) return true;
        }
        return false;
    }

    // A view's source is at 0. Glass and Dark leave the window at 1, still taking presses, and draw it again on top, so
    // for everything else it is an ordinary window.
    public static bool IsHiddenForView(nint window)
    {
        return (User32.GetWindowLongPtr(window, User32.GWL_EXSTYLE) & User32.WS_EX_LAYERED) != 0
               && User32.GetLayeredWindowAttributes(window, out _, out byte alpha, out uint flags)
               && (flags & User32.LWA_ALPHA) != 0
               && alpha == 0;
    }

    public static bool IsConcealed(nint window)
    {
        return (User32.GetWindowLongPtr(window, User32.GWL_EXSTYLE) & User32.WS_EX_LAYERED) != 0
               && User32.GetLayeredWindowAttributes(window, out _, out byte alpha, out uint flags)
               && (flags & User32.LWA_ALPHA) != 0
               && alpha <= 1;
    }

    public static Rectangle? ShapeOf(nint window)
    {
        return User32.GetWindowRgnBox(window, out Rect box) == 0
            ? null
            : Rectangle.FromLTRB(box.Left, box.Top, box.Right, box.Bottom);
    }

    // Without the invisible resize margins GetWindowRect counts.
    public static bool TryGetFrameBounds(nint window, out Rectangle bounds, out Rectangle whole)
    {
        bounds = whole = Rectangle.Empty;
        if (!User32.GetWindowRect(window, out Rect r))
            return false;

        whole = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        bounds = Dwmapi.DwmGetWindowAttribute(window, Dwmapi.DWMWA_EXTENDED_FRAME_BOUNDS, out Rect frame,
            Marshal.SizeOf<Rect>()) == 0
            ? Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom)
            : whole;
        return true;
    }

    // Preview coordinates start at the GetWindowRect corner, but the size Windows reports for them is only the frame's,
    // so this deliberately reaches past sourceSize: clipping to it would lose the right and bottom edges.
    public static Rectangle VisiblePart(nint window, Size sourceSize)
    {
        var all = new Rectangle(Point.Empty, sourceSize);
        if (User32.IsIconic(window) || !TryGetFrameBounds(window, out Rectangle frame, out Rectangle whole))
            return all;

        frame.Offset(-whole.Left, -whole.Top);
        return frame.Width > 0 && frame.Height > 0 ? frame : all;
    }

    // GetWindowRect also counts a normal window's invisible resize margins, and knows nothing of a crop.
    public static bool TryGetVisibleBounds(nint window, out Rectangle bounds)
    {
        if (!TryGetFrameBounds(window, out bounds, out Rectangle whole))
            return false;

        if (ShapeOf(window) is { } shape)
        {
            shape.Offset(whole.Location);
            bounds = Rectangle.Intersect(bounds, shape);
        }

        return !bounds.IsEmpty;
    }

    // Asked many times a second (the toolbar every 60 ms, the mouse hook): the path costs one call, where Process reads
    // every process on the PC. Process stays for the few it can't open (System), and says the same: the file name
    // without ".exe".
    public static string ProcessName(uint processId)
    {
        if (ProcessInfo.PathOf(processId) is { Length: > 0 } path)
        {
            string file = Path.GetFileName(path);
            return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
        }
        try
        {
            using Process process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return "";
        }
    }
}
