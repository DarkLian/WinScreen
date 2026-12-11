using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Security.Principal;

namespace WinScreen.Tray;

public interface ITaskScheduler
{
    bool Exists(string name);
    void Create(string name, string xml);
    void Delete(string name);

    bool Run(string name) => false;

    // folder: removed in the same elevated step, so Windows asks once.
    bool DeleteAsAdministrator(string name, string? folder = null) => false;

    string? CommandOf(string name) => null;
}

internal sealed class SchtasksScheduler : ITaskScheduler
{
    public bool Exists(string name) => Run("/Query", "/TN", name) == 0;

    public void Create(string name, string xml)
    {
        string file = Path.Combine(Path.GetTempPath(), $"winscreen-task-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(file, xml, System.Text.Encoding.Unicode); // The encoding the XML says it has.
            if (Run("/Create", "/TN", name, "/XML", file, "/F") != 0)
                throw new IOException(Localization.UiText.T("errors.admin.task"));
        }
        finally { File.Delete(file); }
    }

    public void Delete(string name)
    {
        if (Exists(name) && Run("/Delete", "/TN", name, "/F") != 0)
            throw new IOException(Localization.UiText.T("errors.admin.task"));
    }

    public bool Run(string name) => Run("/Run", "/TN", name) == 0;

    // Windows asks the person first. Velopack ends an uninstall hook after 60 seconds, so this waits 20 at most; a
    // yes given later still removes the task.
    public bool DeleteAsAdministrator(string name, string? folder = null)
    {
        var deleting = Task.Run(() =>
        {
            try
            {
                using Process? process = Process.Start(folder is null
                    ? new ProcessStartInfo(SystemProgram("schtasks.exe"))
                    {
                        UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
                        Arguments = $"/Delete /TN \"{name}\" /F",
                    }
                    : new ProcessStartInfo(SystemProgram("cmd.exe"))
                    {
                        UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
                        Arguments = RemoveCommand(name, folder),
                    });
                return process is not null && process.WaitForExit(15000) && process.ExitCode == 0;
            }
            catch (Win32Exception failure) // Including "The operation was canceled by the user."
            {
                Diagnostics.Log.Swallowed(failure);
                return false;
            }
        });
        return deleting.Wait(TimeSpan.FromSeconds(20)) && deleting.Result;
    }

    // /s keeps cmd from taking the inner quotes apart. A copy whose program is running (the helper) can't lose that
    // program, and then stays whole: a half-deleted copy would lose its manifest. The folders above go once empty.
    internal static string RemoveCommand(string name, string folder) =>
        $"/d /s /c \"\"{SystemProgram("schtasks.exe")}\" /Delete /TN \"{name}\" /F" +
        $" & for /d %G in (\"{folder}\\*\") do @(del /f /q \"%G\\WinScreen.exe\" 2>nul & if not exist \"%G\\WinScreen.exe\" rmdir /s /q \"%G\")" +
        $" & rmdir \"{folder}\" 2>nul & rmdir /s /q \"{AdministratorData.Root}\" 2>nul & rmdir \"{Path.GetDirectoryName(folder)}\" 2>nul & exit /b 0\"";

    internal static string SystemProgram(string name) => Path.Combine(Environment.SystemDirectory, name);

    public string? CommandOf(string name)
    {
        if (Run(out string xml, "/Query", "/TN", name, "/XML") != 0) return null;
        try
        {
            var document = System.Xml.Linq.XDocument.Parse(xml);
            return document.Descendants().FirstOrDefault(element => element.Name.LocalName == "Command")?.Value.Trim();
        }
        catch (System.Xml.XmlException failure)
        {
            Diagnostics.Log.Swallowed(failure);
            return null;
        }
    }

    private static int Run(params string[] arguments) => Run(out _, arguments);

    private static int Run(out string output, params string[] arguments)
    {
        var start = new ProcessStartInfo("schtasks.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        return Run(start, 15000, out output);
    }

    // Some callers are on the UI thread: the limit holds even while the program never ends. Reading its output to
    // the end first would wait for that.
    internal static int Run(ProcessStartInfo start, int milliseconds, out string output)
    {
        output = "";
        try
        {
            using Process process = Process.Start(start)!;
            Task<string> read = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(milliseconds))
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception failure) when (failure is Win32Exception or InvalidOperationException) { Diagnostics.Log.Swallowed(failure); }
                return -1;
            }
            if (Task.WaitAll(new Task[] { read, error }, 1000)) output = read.Result;
            return process.ExitCode;
        }
        catch (Win32Exception) { return -1; }
    }
}

// How a helper was started: not at all, by the sign-in task, or by Windows asking the person.
internal enum HelperStart { None, ByTask, Asked }

internal static class Elevation
{
    // It doesn't ask again if Windows still said no.
    public const string ElevatedArgument = "--elevated";
    public const string AfterArgument = "--after";

    public static bool StartElevatedCopy(bool openSettings = false)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true, Verb = "runas",
                Arguments = $"{ElevatedArgument} {AfterArgument} {Environment.ProcessId}" +
                            (openSettings ? $" {SettingsPageArgument} 0" : ""),
            })?.Dispose();
            return true;
        }
        catch (Win32Exception) { return false; } // Including "The operation was canceled by the user."
    }

    public const string SettingsPageArgument = "--settings-page";

    public static bool StartFreshCopy(int settingsPage)
    {
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            foreach (string argument in new[] { ElevatedArgument, AfterArgument, Environment.ProcessId.ToString(),
                         SettingsPageArgument, settingsPage.ToString() })
                start.ArgumentList.Add(argument);
            using Process? copy = Process.Start(start);
            // The Settings it reopens comes in front, as this one was.
            if (copy is not null) Native.User32.AllowSetForegroundWindow((uint)copy.Id);
            return true;
        }
        catch (Win32Exception failure)
        {
            Diagnostics.Log.Swallowed(failure);
            return false;
        }
    }

    public static int? SettingsPage(IReadOnlyList<string> arguments)
    {
        int at = arguments.ToList().IndexOf(SettingsPageArgument);
        return at >= 0 && at + 1 < arguments.Count && int.TryParse(arguments[at + 1], out int page) && page >= 0 ? page : null;
    }

    public static int? WaitingFor(IReadOnlyList<string> arguments)
    {
        int at = arguments.ToList().IndexOf(AfterArgument);
        return at >= 0 && at + 1 < arguments.Count && int.TryParse(arguments[at + 1], out int id) ? id : null;
    }

    public static void WaitForExit(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            process.WaitForExit(15000);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { Diagnostics.Log.Swallowed(e); } // Gone already.
    }

    // Normal priority (tasks start lower otherwise), no time limit, and on battery too.
    public static string TaskXml(string command, string user, string arguments = "")
    {
        string who = SecurityElement.Escape(user), what = SecurityElement.Escape(command);
        string given = arguments.Length == 0 ? "" : $"<Arguments>{SecurityElement.Escape(arguments)}</Arguments>";
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Starts WinScreen as administrator when you sign in.</Description></RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{who}</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{who}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Author"><Exec><Command>{what}</Command>{given}</Exec></Actions>
            </Task>
            """;
    }

    public static string CurrentUser => WindowsIdentity.GetCurrent().Name;

    // The sign-in task runs as administrator without asking; otherwise Windows asks the person first.
    public static HelperStart StartHelper(ITaskScheduler tasks, ProtectedCopy? copy)
    {
        // The task only when it starts the protected copy of this very program and version: another copy (an installed
        // one, beside a portable one) would start its own helper, a stale copy an older one, and a task that starts a
        // program the person's programs can change is never run without asking. A copy with its data elsewhere (tests)
        // tells its helper where, which a task can't.
        string? dataFolder = Environment.GetEnvironmentVariable(AppRoles.DataFolderVariable);
        string? command = tasks.CommandOf(StartWithWindows.TaskName);
        if (dataFolder is null && string.Equals(Path.GetFileName(command), ProtectedCopy.StarterName, StringComparison.OrdinalIgnoreCase) &&
            copy?.Read(command) is { } copied && copied.Version == Updates.AppInfo.Version &&
            string.Equals(copied.Source, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) && tasks.Run(StartWithWindows.TaskName))
            return HelperStart.ByTask;
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true, Verb = "runas",
                Arguments = (AppRoles.HelperArgument + " " + DataFolderArguments()).Trim(),
            })?.Dispose();
            return HelperStart.Asked;
        }
        catch (Win32Exception) { return HelperStart.None; } // Including "The operation was canceled by the user."
    }

    // Windows gives a copy it starts the person's own environment, so a data folder elsewhere is passed as an argument.
    public static string DataFolderArguments() => DataFolderArguments(Environment.GetEnvironmentVariable(AppRoles.DataFolderVariable));

    // Backslashes before the closing quote are doubled, or Windows reads the last one as escaping the quote.
    internal static string DataFolderArguments(string? folder) =>
        folder is { Length: > 0 }
            ? $"{AppRoles.DataFolderArgument} \"{folder}{new string('\\', folder.Length - folder.TrimEnd('\\').Length)}\"" : "";

    // From a protected copy that can't run: the person's own copy is started as them, looking every two seconds for
    // about half a minute (at sign-in the shell may still be starting), as the helper does (StartOrdinaryCopy).
    public static void HandOverToOrdinaryCopy()
    {
        string ordinary = ProtectedCopy.Default.OrdinaryProgram(Environment.ProcessPath!);
        for (int look = 1; look <= 13; look++)
        {
            if (HelperLink.FindCopy(Hotkeys.HotkeyHost.WindowTitle, elevated: false) != 0) return;
            if (look % 3 == 1 && !File.Exists(ordinary)) return;
            if (look % 3 == 1) Native.UnelevatedStart.Run(ordinary, DataFolderArguments());
            Thread.Sleep(2000);
        }
    }

    public static bool StartSingleCopy()
    {
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            start.ArgumentList.Add(AppRoles.SingleArgument);
            start.ArgumentList.Add(ElevatedArgument);
            Process.Start(start)?.Dispose();
            return true;
        }
        catch (Win32Exception failure)
        {
            Diagnostics.Log.Swallowed(failure);
            return false;
        }
    }
}
