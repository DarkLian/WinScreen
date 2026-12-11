using Windows.ApplicationModel;

namespace WinScreen.Tray;

public interface IStoreStartup
{
    bool IsOn { get; }

    // Turned off in Windows' own list of startup apps: only there can it be turned on again.
    bool Blocked { get; }

    void Set(bool on);
}

// How WinScreen from the Microsoft Store starts with Windows: the task its package declares. What a packaged program
// writes to the Run key stays in its own private registry, where Windows doesn't look.
internal sealed class StoreStartup : IStoreStartup
{
    private const string TaskId = "WinScreenStartup"; // Also in tools\store\AppxManifest.xml.
    private const int AnswerMilliseconds = 2000;
    // What Windows last said, for when it doesn't answer in time: "off" would then be saved as the person's choice.
    private StartupTaskState _last = StartupTaskState.Disabled;

    public bool IsOn => State() is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;

    public bool Blocked => State() is StartupTaskState.DisabledByUser or StartupTaskState.DisabledByPolicy;

    public void Set(bool on) => Ask(async task =>
    {
        if (on) return await task.RequestEnableAsync();
        task.Disable();
        return task.State;
    });

    private StartupTaskState State() => Ask(task => Task.FromResult(task.State));

    private StartupTaskState Ask(Func<StartupTask, Task<StartupTaskState>> ask)
    {
        try
        {
            Task<StartupTaskState> answer = Task.Run(async () => await ask(await StartupTask.GetAsync(TaskId)));
            if (answer.Wait(AnswerMilliseconds)) return _last = answer.Result;
            Diagnostics.Log.Event("store.startupNoAnswer");
        }
        catch (AggregateException failure) { Diagnostics.Log.Swallowed(failure.InnerException ?? failure); }
        return _last;
    }
}

internal sealed class NoSignInTask : ITaskScheduler
{
    public bool Exists(string name) => false;
    public void Create(string name, string xml) { }
    public void Delete(string name) { }
}
