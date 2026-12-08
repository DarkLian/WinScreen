using System.Xml.Linq;
using Microsoft.Win32;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using Xunit;

namespace WinScreen.Tests;

/// <summary>How WinScreen starts at sign-in once it runs as administrator, checked against a stand-in Task Scheduler.</summary>
public sealed class AdministratorStartTests : IDisposable
{
    private readonly string _key = @"Software\WinScreenTests\Admin" + Guid.NewGuid().ToString("N");
    private readonly FakeTasks _tasks = new();
    private bool _elevated;

    private StartWithWindows Startup(bool asAdministrator) =>
        new(_key, _tasks, () => _elevated) { AsAdministrator = asAdministrator, Command = @"C:\Apps\Win Screen\WinScreen.exe" };

    private object? RunValue => new StartWithWindows(_key, _tasks).ReadValue();

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_key, throwOnMissingSubKey: false);

    /// <summary>
    /// A tray app a test makes with the real Run key and Task Scheduler changes how this PC's own WinScreen starts at
    /// sign-in when it saves Settings (23 Nov 2026), so every one is given <see cref="Setup.OwnStartup"/>.
    /// </summary>
    [Fact]
    public void Every_tray_app_a_test_makes_starts_with_windows_through_its_own_key()
    {
        var assembly = typeof(AdministratorStartTests).Assembly;
        var missing = new List<string>();
        int seen = 0;
        string made = "new Tray" + "Application("; // Not written whole, or this file would match itself.
        foreach (string name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("TestSource.", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            string text = reader.ReadToEnd();
            for (int at = text.IndexOf(made, StringComparison.Ordinal); at >= 0;
                 at = text.IndexOf(made, at + 1, StringComparison.Ordinal))
            {
                int depth = 0, end = at + made.Length - 1;
                do { depth += text[end] == '(' ? 1 : text[end] == ')' ? -1 : 0; end++; } while (depth > 0);
                seen++;
                if (!text[at..end].Contains("startup: Setup.OwnStartup()", StringComparison.Ordinal))
                    missing.Add($"{name["TestSource.".Length..]}: {text[at..end].ReplaceLineEndings(" ")}");
            }
        }
        Assert.True(seen > 10, $"Only {seen} tray apps found in the tests' sources.");
        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing));
    }

    private sealed class FakeTasks : ITaskScheduler
    {
        public Dictionary<string, string> Made { get; } = [];
        public bool Exists(string name) => Made.ContainsKey(name);
        public void Create(string name, string xml) => Made[name] = xml;
        public void Delete(string name) => Made.Remove(name);
        public List<string> AskedAsAdministrator { get; } = [];
        public List<string?> FoldersAsAdministrator { get; } = [];

        public bool DeleteAsAdministrator(string name, string? folder = null)
        {
            AskedAsAdministrator.Add(name);
            FoldersAsAdministrator.Add(folder);
            return Made.Remove(name);
        }

        public string? CommandOf(string name) =>
            Made.TryGetValue(name, out string? xml)
                ? XDocument.Parse(xml).Descendants().First(element => element.Name.LocalName == "Command").Value
                : null;
    }

    // The helper's sign-in task starts without asking, so it must not start a program the person's own programs can
    // replace (the installed one, under %LOCALAPPDATA%). It starts a copy of the program's folder under a folder only
    // administrators can change (Program Files; here a temporary one, not locked down). Owner, 8 Dec 2026.
    [Fact]
    public void The_helpers_task_starts_a_protected_copy_of_the_whole_program()
    {
        string work = Directory.CreateTempSubdirectory("winscreen-protected-").FullName;
        try
        {
            string install = Path.Combine(work, "install");
            Directory.CreateDirectory(Path.Combine(install, "runtimes"));
            string program = Path.Combine(install, "WinScreen.exe");
            File.WriteAllText(program, "program");
            File.WriteAllText(Path.Combine(install, "WinScreen.Hover.dll"), "helper");
            File.WriteAllText(Path.Combine(install, ProtectedCopy.StarterName), "starter");
            File.WriteAllText(Path.Combine(install, "runtimes", "native.dll"), "native");
            var copy = new ProtectedCopy(Path.Combine(work, "Administrator"), secure: false);
            _elevated = true;
            var admin = new StartWithWindows(_key, _tasks, () => _elevated, copy)
                { AsAdministrator = true, Command = program, Running = program, TaskArguments = AppRoles.HelperArgument };
            admin.IsOn = true;

            // The task starts the starter (a clean environment), which starts the copied program beside it.
            string? started = _tasks.CommandOf(StartWithWindows.TaskName);
            Assert.Equal(ProtectedCopy.StarterName, Path.GetFileName(started));
            ProtectedCopy.Manifest manifest = Assert.IsType<ProtectedCopy.Manifest>(copy.Read(started));
            Assert.Equal((WinScreen.Updates.AppInfo.Version, program), (manifest.Version, manifest.Source));
            string folder = Path.GetDirectoryName(started)!;
            Assert.StartsWith(copy.Root + Path.DirectorySeparatorChar, folder);
            Assert.True(File.Exists(Path.Combine(folder, "WinScreen.Hover.dll")));
            Assert.True(File.Exists(Path.Combine(folder, "runtimes", "native.dll")));
            Assert.True(admin.IsOurs(started));
            Assert.Equal(program, copy.OrdinaryProgram(started!));
            string copied = Path.Combine(folder, "WinScreen.exe");

            // The helper started at sign-in runs from the copy. It writes the same task, copies nothing, and
            // turning it off leaves its own folder: it runs from there.
            var fromCopy = new StartWithWindows(_key, _tasks, () => _elevated, copy)
                { AsAdministrator = true, Command = program, Running = copied, TaskArguments = AppRoles.HelperArgument };
            fromCopy.IsOn = true;
            Assert.Equal(started, _tasks.CommandOf(StartWithWindows.TaskName));
            // Settings saying one elevated copy, handed to that helper, never make it write a task for the installed
            // program: those settings are the person's programs' to write.
            fromCopy.TaskArguments = "";
            fromCopy.IsOn = true;
            Assert.False(_tasks.Exists(StartWithWindows.TaskName));
            fromCopy.TaskArguments = AppRoles.HelperArgument;
            fromCopy.IsOn = false;
            Assert.True(File.Exists(copied));
            Assert.Throws<IOException>(() => copy.Prepare(program, "0.0.1", copied)); // A copy never makes another.
            Assert.Throws<IOException>(() => copy.Prepare(Path.Combine(work, "other", "WinScreen.exe"), "1.0.0", program));

            // Again for the same version: the same copy, nothing made twice.
            admin.IsOn = true;
            Assert.Equal(started, _tasks.CommandOf(StartWithWindows.TaskName));
            Assert.Single(Directory.GetDirectories(copy.Root));
            // A build without the starter makes no helper task rather than one that starts the program directly.
            File.Delete(Path.Combine(install, ProtectedCopy.StarterName));
            new ProtectedCopy(copy.Root, secure: false).Remove(program);
            Assert.Throws<IOException>(() => { admin.IsOn = true; });
            File.WriteAllText(Path.Combine(install, ProtectedCopy.StarterName), "starter");
            new ProtectedCopy(copy.Root, secure: false).Remove(program);
            admin.IsOn = true;

            // The one elevated copy (no helper) updates itself where it is installed: its task starts the program.
            admin.TaskArguments = "";
            admin.IsOn = true;
            Assert.Equal(program, _tasks.CommandOf(StartWithWindows.TaskName));

            // Turned off: the task and the copies go.
            admin.TaskArguments = AppRoles.HelperArgument;
            admin.IsOn = true;
            admin.IsOn = false;
            Assert.False(_tasks.Exists(StartWithWindows.TaskName));
            Assert.False(Directory.Exists(copy.Root));
        }
        finally { Directory.Delete(work, recursive: true); }
    }

    // The task runs as administrator without asking, and any of the person's programs can set their environment and
    // run it: a profiler or startup hook named there would load into the helper before WinScreen's code runs. The
    // starter gives WinScreen.exe beside it an environment of its own. Here a copy of cmd.exe stands in for WinScreen
    // and writes the environment it got.
    [Fact]
    public void The_starter_hands_on_none_of_the_persons_runtime_settings()
    {
        string starter = Path.Combine(AppContext.BaseDirectory, ProtectedCopy.StarterName);
        if (!File.Exists(starter)) { Skipped.Because("The administrator starter wasn't built here (no C compiler)."); return; }
        string work = Directory.CreateTempSubdirectory("winscreen-starter-").FullName;
        try
        {
            File.Copy(starter, Path.Combine(work, ProtectedCopy.StarterName));
            File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Path.Combine(work, "WinScreen.exe"));
            string written = Path.Combine(work, "environment.txt");
            var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(work, ProtectedCopy.StarterName))
                { UseShellExecute = false, Arguments = $"/c set > \"{written}\"" };
            start.Environment["CORECLR_ENABLE_PROFILING"] = "1";
            start.Environment["CORECLR_PROFILER_PATH"] = @"C:\planted.dll";
            start.Environment["DOTNET_STARTUP_HOOKS"] = @"C:\planted.dll";
            start.Environment["WINSCREEN_DATA"] = @"C:\elsewhere";
            start.Environment["__COMPAT_LAYER"] = "RunAsInvoker";
            using (var process = System.Diagnostics.Process.Start(start)!)
                Assert.True(process.WaitForExit(10000) && process.ExitCode == 0);
            Assert.True(Desktop.WaitFor(() => File.Exists(written) && new FileInfo(written).Length > 0, 5000));
            Thread.Sleep(200);
            string[] names = [.. File.ReadAllLines(written).Select(line => line.Split('=')[0].ToUpperInvariant())];
            foreach (string planted in new[] { "CORECLR_ENABLE_PROFILING", "CORECLR_PROFILER_PATH", "DOTNET_STARTUP_HOOKS", "WINSCREEN_DATA", "__COMPAT_LAYER" })
                Assert.DoesNotContain(planted, names);
            Assert.Contains("SYSTEMROOT", names);
            Assert.Contains("LOCALAPPDATA", names);
            Assert.Contains($"PATH={Environment.SystemDirectory};{Path.GetDirectoryName(Environment.SystemDirectory)};{Environment.SystemDirectory}\\Wbem",
                File.ReadAllLines(written), StringComparer.OrdinalIgnoreCase);
        }
        finally { try { Directory.Delete(work, recursive: true); } catch (IOException) { } }
    }

    // The administrator helper deletes, moves and overwrites its log and journals. In the person's own data folder their
    // programs could swap the folder for a link, and the helper would do that to whatever it pointed at. Its files are in a
    // folder only administrators can change. One already there that isn't, or a link, is refused, never deleted:
    // deleting what someone else made is itself a way in.
    [Fact]
    public void The_helpers_folder_is_changed_by_administrators_alone_and_one_made_by_others_is_refused()
    {
        if (!Environment.IsPrivilegedProcess) { Skipped.Because("Making a folder that administrators own needs administrator rights."); return; }
        string work = Directory.CreateTempSubdirectory("winscreen-adminonly-").FullName;
        try
        {
            var person = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
            string made = Path.Combine(work, "made");
            AdminOnlyFolder.Make(made, person);
            Assert.True(AdminOnlyFolder.Locked(made));
            AdminOnlyFolder.Make(made, person); // Kept as it is.

            string planted = Path.Combine(work, "planted");
            Directory.CreateDirectory(planted); // Made by anyone, as the person's own programs could.
            File.WriteAllText(Path.Combine(planted, "keep.txt"), "x");
            Assert.False(AdminOnlyFolder.Locked(planted));
            Assert.Throws<IOException>(() => AdminOnlyFolder.Make(planted, person));
            Assert.True(File.Exists(Path.Combine(planted, "keep.txt")));

            string target = Path.Combine(work, "target"), link = Path.Combine(work, "linked");
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "keep.txt"), "x");
            using (var junction = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                       $"/d /c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false })!)
            {
                junction.WaitForExit(10000);
                Assert.Equal(0, junction.ExitCode);
            }
            Assert.True(AdminOnlyFolder.IsLink(link));
            Assert.Throws<IOException>(() => AdminOnlyFolder.Make(link, person));
            Assert.True(File.Exists(Path.Combine(target, "keep.txt")));
        }
        finally
        {
            string link = Path.Combine(work, "linked");
            if (Directory.Exists(link)) Directory.Delete(link);
            Directory.Delete(work, recursive: true);
        }
    }

    [Fact]
    public void Uninstalling_removes_the_protected_copy_with_the_task_in_one_ask()
    {
        string work = Directory.CreateTempSubdirectory("winscreen-protected-").FullName;
        try
        {
            string program = Path.Combine(work, "install", "WinScreen.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(program)!);
            File.WriteAllText(program, "program");
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(program)!, ProtectedCopy.StarterName), "starter");
            var copy = new ProtectedCopy(Path.Combine(work, "Administrator"), secure: false);
            _elevated = true;
            new StartWithWindows(_key, _tasks, () => _elevated, copy)
                { AsAdministrator = true, Command = program, Running = program, TaskArguments = AppRoles.HelperArgument }.IsOn = true;
            _elevated = false;
            new StartWithWindows(_key, _tasks, () => _elevated, copy) { Command = program }.TurnOffForUninstall();
            Assert.Equal([StartWithWindows.TaskName], _tasks.AskedAsAdministrator);
            Assert.Equal([copy.Root], _tasks.FoldersAsAdministrator);
            string command = SchtasksScheduler.RemoveCommand(StartWithWindows.TaskName, @"C:\P\W\A");
            Assert.StartsWith($"/d /s /c \"\"{Path.Combine(Environment.SystemDirectory, "schtasks.exe")}\" /Delete /TN \"WinScreen as administrator\" /F", command);
            Assert.Contains($"& rmdir /s /q \"{AdministratorData.Root}\" 2>nul", command); // The helper's own files go too.
            Assert.EndsWith("& rmdir \"C:\\P\\W\" 2>nul & exit /b 0\"", command);
        }
        finally { Directory.Delete(work, recursive: true); }
    }

    // Each end of the link between the ordinary copy and the helper checks the other is this program. The helper now runs
    // from its protected copy: that copy counts, of this version only (a copy left from before an update is stale and
    // must not stand in), and never another program that merely carries a manifest somewhere else.
    [Fact]
    public void Only_this_program_and_its_protected_copy_of_this_version_count_as_this_program()
    {
        string work = Directory.CreateTempSubdirectory("winscreen-protected-").FullName;
        try
        {
            string program = typeof(WinScreen.Updates.AppInfo).Assembly.Location; // Carries this version.
            string version = WinScreen.Updates.AppInfo.Version;
            var copy = new ProtectedCopy(Path.Combine(work, "Administrator"), secure: false);
            string current = Copied(copy, version, program), old = Copied(copy, "0.0.1", program);
            string elsewhere = Path.Combine(work, "elsewhere", "WinScreen.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(elsewhere)!);
            File.WriteAllText(Path.Combine(work, "elsewhere", ProtectedCopy.ManifestName),
                System.Text.Json.JsonSerializer.Serialize(new ProtectedCopy.Manifest(version, program)));

            Assert.True(copy.SameProgram(program, program, version));
            Assert.True(copy.SameProgram(current, program, version)); // The ordinary copy looks at the helper.
            Assert.True(copy.SameProgram(program, current, version)); // The helper looks at the ordinary copy.
            Assert.False(copy.SameProgram(old, program, version));
            Assert.False(copy.SameProgram(elsewhere, program, version));
            Assert.False(copy.SameProgram(Path.Combine(work, "other.exe"), program, version));
            Assert.Null(copy.Read(elsewhere));
            Assert.False(copy.IsStale(current));
            Assert.True(copy.IsStale(old)); // Updated since: the helper starts the ordinary copy and goes.
            string gone = Copied(copy, version, Path.Combine(work, "uninstalled", "WinScreen.exe"));
            Assert.True(copy.IsStale(gone)); // Its program was uninstalled: nothing to stand in for.
        }
        finally { Directory.Delete(work, recursive: true); }

        static string Copied(ProtectedCopy copy, string version, string source)
        {
            string folder = Path.Combine(copy.Root, ProtectedCopy.FolderName(source, version));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, ProtectedCopy.ManifestName),
                System.Text.Json.JsonSerializer.Serialize(new ProtectedCopy.Manifest(version, source)));
            return Path.Combine(folder, "WinScreen.exe");
        }
    }

    /// <summary>
    /// Uninstalling runs without administrator rights, which can't remove the sign-in task a copy running as
    /// administrator made, so it was left behind, starting a program that was gone (5 Dec 2026).
    /// </summary>
    [Fact]
    public void Uninstalling_asks_for_administrator_rights_to_remove_the_task()
    {
        _elevated = true;
        Startup(true).IsOn = true;
        _elevated = false;

        Startup(false).TurnOffForUninstall();

        Assert.False(_tasks.Exists(StartWithWindows.TaskName));
        Assert.Equal([StartWithWindows.TaskName], _tasks.AskedAsAdministrator);
        Assert.Null(RunValue);
    }

    [Fact]
    public void Uninstalling_as_administrator_removes_the_task_without_asking()
    {
        _elevated = true;
        Startup(true).IsOn = true;

        Startup(false).TurnOffForUninstall();

        Assert.False(_tasks.Exists(StartWithWindows.TaskName));
        Assert.Empty(_tasks.AskedAsAdministrator);
    }

    [Fact]
    public void Uninstalling_leaves_the_task_of_a_copy_elsewhere_and_asks_nothing()
    {
        _elevated = true;
        Startup(true).IsOn = true;
        _elevated = false;

        new StartWithWindows(_key, _tasks, () => _elevated) { Command = @"D:\Portable\WinScreen\WinScreen.exe" }.TurnOffForUninstall();

        Assert.True(_tasks.Exists(StartWithWindows.TaskName));
        Assert.Empty(_tasks.AskedAsAdministrator);
    }

    [Fact]
    public void Uninstalling_removes_the_Run_entry_and_asks_nothing_when_there_is_no_task()
    {
        Startup(false).IsOn = true;
        Assert.NotNull(RunValue);

        Startup(false).TurnOffForUninstall();

        Assert.Null(RunValue);
        Assert.Empty(_tasks.AskedAsAdministrator);
    }

    [Fact]
    public void As_administrator_it_starts_by_a_task_instead_of_the_Run_entry()
    {
        _elevated = true;
        Startup(false).IsOn = true;
        Assert.NotNull(RunValue);

        StartWithWindows admin = Startup(true);
        admin.IsOn = true;
        Assert.Null(RunValue);
        Assert.True(_tasks.Exists(StartWithWindows.TaskName));
        Assert.True(admin.IsOn);
    }

    [Fact]
    public void With_the_helper_chosen_the_task_starts_the_helper()
    {
        _elevated = true;
        StartWithWindows admin = Startup(true);
        admin.TaskArguments = AppRoles.HelperArgument;
        admin.IsOn = true;
        Assert.Contains("<Arguments>" + AppRoles.HelperArgument + "</Arguments>", _tasks.Made[StartWithWindows.TaskName]);
        Assert.Null(RunValue);
        Assert.True(admin.IsOn);
    }

    [Fact]
    public void Without_administrator_rights_nothing_an_administrator_copy_set_up_is_touched()
    {
        _elevated = true;
        Startup(true).IsOn = true;
        _elevated = false;

        Startup(true).IsOn = false;

        Assert.True(_tasks.Exists(StartWithWindows.TaskName));
        Assert.Null(RunValue);
    }

    [Fact]
    public void Turning_administrator_off_brings_back_the_Run_entry_and_removes_the_task()
    {
        _elevated = true;
        Startup(true).IsOn = true;

        Startup(false).IsOn = true;

        Assert.False(_tasks.Exists(StartWithWindows.TaskName));
        Assert.Equal("\"C:\\Apps\\Win Screen\\WinScreen.exe\"", RunValue);

        Startup(false).IsOn = false;
        Assert.Null(RunValue);
    }

    [Fact]
    public void The_task_starts_this_person_as_administrator_at_normal_priority()
    {
        XDocument task = XDocument.Parse(Elevation.TaskXml(@"C:\A & B\WinScreen.exe", @"PC\Ann <test>"));
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal("HighestAvailable", task.Descendants(ns + "RunLevel").Single().Value);
        Assert.Equal(@"PC\Ann <test>", task.Descendants(ns + "LogonTrigger").Single().Element(ns + "UserId")!.Value);
        Assert.Equal(@"C:\A & B\WinScreen.exe", task.Descendants(ns + "Command").Single().Value);
        Assert.Equal("4", task.Descendants(ns + "Priority").Single().Value);
        Assert.Equal("PT0S", task.Descendants(ns + "ExecutionTimeLimit").Single().Value);
        Assert.Equal("false", task.Descendants(ns + "DisallowStartIfOnBatteries").Single().Value);
    }

    /// <summary>
    /// Windows' own Task Scheduler takes the task as written. It needs administrator rights, so it runs only then,
    /// under a name of its own that is removed straight away.
    /// </summary>
    [Fact]
    public void The_real_Task_Scheduler_accepts_the_task()
    {
        if (!Native.ProcessInfo.SelfElevated) { Skipped.Because("Needs a shell running as administrator."); return; }
        const string name = "WinScreen test task";
        var tasks = new SchtasksScheduler();
        try
        {
            tasks.Create(name, Elevation.TaskXml(@"C:\Windows\System32\rundll32.exe", Elevation.CurrentUser));
            Assert.True(tasks.Exists(name));
        }
        finally { tasks.Delete(name); }
        Assert.False(tasks.Exists(name));
    }

    /// <summary>
    /// schtasks is asked from the UI thread (Settings, starting the helper). Its 15-second limit only began once its
    /// output had been read to the end, so a Task Scheduler that hung froze WinScreen for as long as it hung. A program
    /// that keeps writing for half a minute stands in for it; it is ended at the limit, with what it started.
    /// </summary>
    [Fact]
    public void A_program_that_doesnt_end_is_given_up_at_the_limit()
    {
        static System.Diagnostics.ProcessStartInfo Command(params string[] arguments)
        {
            var start = new System.Diagnostics.ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            return start;
        }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(-1, SchtasksScheduler.Run(Command("/c", "ping", "-n", "30", "127.0.0.1"), 500, out _));
        Assert.InRange(clock.ElapsedMilliseconds, 0, 5000);

        Assert.Equal(0, SchtasksScheduler.Run(Command("/c", "echo", "done"), 5000, out string output));
        Assert.Equal("done", output.Trim());
    }

    [Theory]
    [InlineData(new[] { "--elevated", "--after", "1234" }, 1234)]
    [InlineData(new[] { "--after" }, null)]
    [InlineData(new string[0], null)]
    public void A_copy_started_as_administrator_waits_for_the_one_before(string[] arguments, int? expected) =>
        Assert.Equal(expected, Elevation.WaitingFor(arguments));

    [Fact]
    public void Running_as_administrator_stays_with_this_computer_when_settings_move()
    {
        string file = Path.Combine(Path.GetTempPath(), $"winscreen-admin-transfer-{Guid.NewGuid():N}.json");
        try
        {
            SettingsTransfer.Export(new AppSettings { RunAsAdministrator = true }, file);
            Assert.DoesNotContain(nameof(AppSettings.RunAsAdministrator), File.ReadAllText(file));
            Assert.False(SettingsTransfer.Import(file, new AppSettings()).RunAsAdministrator);
        }
        finally { File.Delete(file); }
    }
}

/// <summary>
/// A Task Scheduler with no tasks, so tests of starting with Windows don't see the task a copy of WinScreen running as
/// administrator on this PC made.
/// </summary>
internal sealed class NoTasks : ITaskScheduler
{
    public static readonly NoTasks Instance = new();
    public bool Exists(string name) => false;
    public void Create(string name, string xml) { }
    public void Delete(string name) { }
}
