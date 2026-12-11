using Microsoft.Win32;

namespace WinScreen.Tray;

// A start as administrator is a scheduled task instead of a Run entry, which only an elevated copy can set up or take
// away. The helper's task starts a protected copy (ProtectedCopy); with real Task Scheduler and no copy given, the one
// under Program Files.
public sealed class StartWithWindows(string keyPath = StartWithWindows.RunKey, ITaskScheduler? tasks = null,
    Func<bool>? elevated = null, ProtectedCopy? copy = null, IStoreStartup? store = null)
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string TaskName = "WinScreen as administrator";
    private const string ValueName = "WinScreen";

    private readonly ITaskScheduler _tasks = tasks ?? new SchtasksScheduler();
    private readonly ProtectedCopy? _copy = copy ?? (tasks is null ? ProtectedCopy.Default : null);

    internal ProtectedCopy? Copy => _copy;

    internal ITaskScheduler Tasks => _tasks;
    private readonly Func<bool> _elevated = elevated ?? (() => Native.ProcessInfo.SelfElevated);

    public bool AsAdministrator { get; set; }

    // The installed program, also when this copy runs from the protected copy (the helper started at sign-in).
    internal string Command { get; init; } = ProtectedCopy.Default.OrdinaryProgram(Environment.ProcessPath ?? "WinScreen.exe");

    // The program running now: only it is ever copied, and its own copy is never removed from under it.
    internal string Running { get; init; } = Environment.ProcessPath ?? "WinScreen.exe";

    public string TaskArguments { get; set; } = "";

    // The task is the elevated helper's to make or take away; this copy only writes the Run entry.
    public bool TaskByHelper { get; set; }

    internal object? ReadValue()
    {
        if (store is not null) return store.IsOn ? true : null;
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath);
        return key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    internal void RestoreValue(object? value)
    {
        if (store is not null)
        {
            store.Set(value is not null);
            return;
        }
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath);
        if (value is null) key.DeleteValue(ValueName, throwOnMissingValue: false);
        else key.SetValue(ValueName, value);
    }

    internal static StartWithWindows ForThisCopy() => Native.StorePackage.Installed
        ? new StartWithWindows(tasks: new NoSignInTask(), store: new StoreStartup()) : new StartWithWindows();

    internal bool Blocked => store?.Blocked == true;

    // As saved, when WinScreen starts. Not from the Store: there Windows keeps the choice, and the saved one may be that
    // of an installed copy sharing these settings, which would then start beside this one.
    internal void Follow(bool? saved)
    {
        if (store is null && saved is { } on) IsOn = on;
    }

    // What to keep in the settings: from the Store as it was, or an installed copy sharing them would follow it.
    internal bool? ToSave(bool? chosen, bool? before) => store is null ? chosen : before;

    internal bool ByTask => _tasks.Exists(TaskName);

    public bool IsOn
    {
        get => ReadValue() is not null || ByTask;
        set
        {
            if (store is not null)
            {
                store.Set(value);
                return;
            }
            // Without administrator rights the task can be neither made nor removed, so what a copy running as
            // administrator set up stays as it is until one runs again.
            if (AsAdministrator && !_elevated()) return;
            bool byTask = value && AsAdministrator;
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
            {
                if (value && !byTask) key.SetValue(ValueName, $"\"{Command}\"");
                else key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            if (TaskByHelper && !_elevated()) return;
            // A helper Windows started without asking (from the copy) never writes a task for a program outside the
            // copy: settings the person's programs can write would otherwise have it make one. The one elevated copy's
            // task is left to a copy Windows elevated with the person's yes.
            if (byTask && _copy?.Read(Running) is not null && TaskArguments != AppRoles.HelperArgument)
            {
                if (_tasks.Exists(TaskName)) _tasks.Delete(TaskName);
                return;
            }
            if (byTask) _tasks.Create(TaskName, Elevation.TaskXml(TaskCommand(), Elevation.CurrentUser, TaskArguments));
            else
            {
                if (_tasks.Exists(TaskName)) _tasks.Delete(TaskName);
                _copy?.Remove(Running);
            }
        }
    }

    // The helper's task starts the starter in the protected copy. The one elevated copy (no helper) updates itself where
    // it is installed, which a copy under Program Files couldn't, so its task starts the program itself, as before
    // (owner, 8 Dec 2026). A build without the starter makes no helper task rather than a weaker one.
    private string TaskCommand()
    {
        if (_copy is null || TaskArguments != AppRoles.HelperArgument) return Command;
        string program = _copy.Prepare(Command, Updates.AppInfo.Version, Running);
        string starter = Path.Combine(Path.GetDirectoryName(program)!, ProtectedCopy.StarterName);
        return File.Exists(starter) ? starter : throw new IOException(Localization.UiText.T("errors.admin.task"));
    }

    // A task that starts this program, or a protected copy made from it.
    internal bool IsOurs(string? command) =>
        string.Equals(command, Command, StringComparison.OrdinalIgnoreCase) ||
        _copy?.Read(command) is { } copied && string.Equals(copied.Source, Command, StringComparison.OrdinalIgnoreCase);

    // The uninstaller runs without administrator rights, which can't remove the task, so Windows is asked for them,
    // and only for a task that starts this program: a copy elsewhere keeps its own.
    public void TurnOffForUninstall()
    {
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        if (!IsOurs(_tasks.CommandOf(TaskName))) return;
        if (_elevated())
        {
            _tasks.Delete(TaskName);
            _copy?.Remove(Running);
        }
        else _tasks.DeleteAsAdministrator(TaskName, _copy?.Root);
    }
}
