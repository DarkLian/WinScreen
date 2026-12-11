using Windows.Foundation.Metadata;
using Windows.Graphics.Capture;
using Windows.Security.Authorization.AppCapabilityAccess;
using WinScreen.Native;

namespace WinScreen.Pip;

// Newer Windows lets an app ask to leave off the yellow capture border, and the person can refuse in Windows Settings.
// Asked once, off the UI thread (not from the Store: AskOn); the border stays whenever the answer isn't a plain yes.
internal static class CaptureBorder
{
    private const string SessionType = "Windows.Graphics.Capture.GraphicsCaptureSession";
    private const string AccessType = "Windows.Graphics.Capture.GraphicsCaptureAccess";
    private const int AnswerWaitMilliseconds = 1000;
    private static readonly object Gate = new();
    private static Task<bool>? _answer;
    private static SynchronizationContext? _askOn;

    // Windows' yes, come after captures may have started with the border.
    internal static event Action? Allowed;

    internal static bool Wanted { get; set; } = true;

    internal static Func<Task<bool>> Ask { get; set; } = AskWindows;

    internal static Func<bool> Supported { get; set; } = () =>
        ApiInformation.IsPropertyPresent(SessionType, "IsBorderRequired") && ApiInformation.IsTypePresent(AccessType);

    // Call before StartCapture, off the UI thread (wait 0 on it). Any doubt keeps the border.
    internal static bool TryHide(GraphicsCaptureSession session, int wait = AnswerWaitMilliseconds) =>
        TryHide(value => session.IsBorderRequired = value, wait);

    internal static bool TryHide(Action<bool> setBorderRequired, int wait = AnswerWaitMilliseconds)
    {
        if (!Wanted || !Supported()) return false;
        Task<bool> answer = Prepare();
        try
        {
            // A slow answer keeps the border for this view rather than holding up the picture; later views use it.
            if (!answer.Wait(wait) || !answer.Result) return false;
            setBorderRequired(false);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    internal static Task<bool> Prepare()
    {
        lock (Gate)
        {
            if (_answer is not null) return _answer;
            if (_askOn is { } later)
            {
                _answer = AskOn(later);
                _answer.ContinueWith(answer => { if (answer.Result) later.Post(_ => Allowed?.Invoke(), null); },
                    CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
                return _answer;
            }
            return _answer = StorePackage.Installed && SynchronizationContext.Current is { } ui ? AskOn(ui) : Task.Run(Ask);
        }
    }

    // The Store edition: Windows asks the person, so not at start but when a view or an effect first wants the border
    // gone (owner, 12 Dec 2026). An answer given before is taken as it is.
    internal static void AskWhenNeeded(SynchronizationContext ui, Func<bool?> earlier)
    {
        lock (Gate)
        {
            _askOn = ui;
            if (_answer is null && earlier() is bool known) _answer = Task.FromResult(known);
        }
    }

    internal static bool? EarlierAnswer()
    {
        try
        {
            return AppCapability.Create("graphicsCaptureWithoutBorder").CheckAccess() switch
            {
                AppCapabilityAccessStatus.Allowed => true,
                AppCapabilityAccessStatus.UserPromptRequired => null,
                _ => false,
            };
        }
        catch (Exception failure)
        {
            Diagnostics.Log.Swallowed(failure);
            return null;
        }
    }

    // An app from the Store isn't simply allowed: Windows asks the person, once, which needs the thread WinScreen's
    // windows are on.
    private static Task<bool> AskOn(SynchronizationContext ui)
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(async _ => answer.SetResult(await Ask()), null);
        return answer.Task;
    }

    internal static void Forget()
    {
        lock (Gate) { _answer = null; _askOn = null; }
    }

    private static async Task<bool> AskWindows()
    {
        try
        {
            // The administrator helper only looks: WinScreen itself asks.
            if (StorePackage.Installed && ProcessInfo.SelfElevated)
                return AppCapability.Create("graphicsCaptureWithoutBorder").CheckAccess() == AppCapabilityAccessStatus.Allowed;
            AppCapabilityAccessStatus status =
                await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless).AsTask();
            if (StorePackage.Installed) Diagnostics.Log.Event("store.captureBorder", ("answer", status));
            return status == AppCapabilityAccessStatus.Allowed;
        }
        catch (Exception failure)
        {
            if (StorePackage.Installed) Diagnostics.Log.Swallowed(failure);
            return false;
        }
    }
}
