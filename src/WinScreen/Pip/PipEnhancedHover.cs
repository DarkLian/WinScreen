using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using WinScreen.Native;
using WinScreen.Windows;

namespace WinScreen.Pip;

// After visit startup, the input worker owns the native session.
internal sealed class PipEnhancedHover(WindowIdentity sourceIdentity) : IDisposable
{
    // A native thread has one activation slot. Refuse competing views rather than replacing their target.
    private static readonly HashSet<uint> Threads = [];
    private nint _module, _hook, _target;
    private nint _attempted;
    private uint _thread;
    private WindowIdentity? _identity;
    private long _renewed;
    private long _installedAt;
    private long _activationStarted;
    private nint _marker;
    private volatile bool _disabled;
    private bool _disarmed, _leaveSent;
    private RenewHook? _renew;
    private StopHook? _stop;
    private InspectHook? _inspect;
    internal long Filtered { get; private set; }
    internal string Status { get; private set; } = "inactive";

    internal bool Installed => _hook != 0 && !_disarmed && !_disabled;
    internal double InstallMilliseconds { get; private set; }
    internal double UninstallMilliseconds { get; private set; }

    internal static bool Supported =>
        RuntimeInformation.OSArchitecture == Architecture.X64 &&
        RuntimeInformation.ProcessArchitecture == Architecture.X64 && File.Exists(HoverHelper.Location);

    internal static (PipHoverApp App, bool Native) Describe(nint window)
    {
        (PipHoverApp app, bool native, _, _) = Look(window);
        return (app, native);
    }

    private static (PipHoverApp App, bool Native, string Program, bool Never) Look(nint window)
    {
        User32.GetWindowThreadProcessId(window, out uint pid);
        try
        {
            using var process = Process.GetProcessById((int)pid);
            nint root = User32.GetAncestor(window, User32.GA_ROOT);
            string program = process.ProcessName, rootClass = WindowInfo.ClassName(root);
            bool electron = HasElectronLayout(Path.GetDirectoryName(process.MainModule!.FileName) ?? "");
            return (PipHoverApps.Classify(program, rootClass, electron, PipHoverApps.Preferences.Programs, HasWindowsControls(root)),
                Kernel32.IsWow64Process2(process.Handle, out ushort machine, out _) && machine == 0, program,
                Compatibility.AppProfiles.NeverHover(program, rootClass, electron));
        }
        catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return (PipHoverApp.None, false, "", true);
        }
    }

    internal static Compatibility.DragHandOver DragsOf(nint window)
    {
        User32.GetWindowThreadProcessId(window, out uint pid);
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return Compatibility.AppProfiles.DragsOf(process.ProcessName,
                WindowInfo.ClassName(User32.GetAncestor(window, User32.GA_ROOT)),
                HasElectronLayout(Path.GetDirectoryName(process.MainModule!.FileName) ?? ""));
        }
        catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return Compatibility.DragHandOver.None;
        }
    }

    private static bool HasWindowsControls(nint root) => ChildWindows.Of(root, 200)
        .Any(child => User32.IsWindowVisible(child) && Compatibility.AppProfiles.IsWindowsControl(WindowInfo.ClassName(child)));

    // Electron keeps an app's files in "resources" as "app" or "app.asar": beside the program, or one folder down when
    // each version has a folder of its own.
    internal static bool HasElectronLayout(string folder)
    {
        static bool Has(string place) =>
            File.Exists(Path.Combine(place, "resources", "app.asar")) || Directory.Exists(Path.Combine(place, "resources", "app"));
        if (folder.Length == 0 || !Directory.Exists(folder)) return false;
        return Has(folder) || Directory.EnumerateDirectories(folder).Take(64).Any(Has);
    }

    // Whether a view's menu offers it. Offering isn't loading: an app of no known kind gets the helper only once chosen.
    internal static bool CanOffer(nint window) => Supported && Look(window) is (_, Native: true, _, Never: false);

    internal static bool AsksFirst(nint window) =>
        Look(window) is var look && PipHoverApps.AsksFirst(look.App, PipHoverApps.Preferences, look.Program);

    internal static bool StartsOn(nint window)
    {
        if (window == 0 || !Supported) return false;
        (PipHoverApp app, bool native, string program, _) = Look(window);
        return native && PipHoverApps.StartsOn(app, PipHoverApps.Preferences, program);
    }

    internal void Update(nint target)
    {
        if (_disabled) { Dispose(); return; }
        if (!_disarmed && (target == _target || target == _attempted)) return;
        Dispose();
        if (_hook != 0) return;
        _attempted = target;
        if (target == 0) return;
        if (RuntimeInformation.OSArchitecture != Architecture.X64 || RuntimeInformation.ProcessArchitecture != Architecture.X64) { Status = "unavailable: requires native x64 Windows"; return; }
        uint thread = User32.GetWindowThreadProcessId(target, out _);
        // Another view lets go of the thread when its visit ends: asked again on every move, before the costly checks.
        lock (Threads) if (Threads.Contains(thread)) { _attempted = 0; Status = "unavailable: thread already in use"; return; }
        try
        {
            var (app, native) = Describe(target);
            if (app == PipHoverApp.None) { Status = "unavailable: application not enabled"; return; }
            if (!native) { Status = "unavailable: target architecture"; return; }
            if (HoverHelper.Location is not { } path || !File.Exists(path)) { Status = "unavailable: helper missing"; return; }
            lock (Threads)
            {
                if (!Threads.Add(thread)) { _attempted = 0; Status = "unavailable: thread already in use"; return; }
                _thread = thread;
            }
            _identity = WindowIdentity.Capture(target);
            _activationStarted = Stopwatch.GetTimestamp();
            _module = NativeLibrary.Load(path);
            if (Marshal.GetDelegateForFunctionPointer<ReadVersion>(NativeLibrary.GetExport(_module, "ApiVersion"))() != 2)
                throw new EntryPointNotFoundException("Incompatible hover helper API.");
            var install = Marshal.GetDelegateForFunctionPointer<InstallHook>(NativeLibrary.GetExport(_module, "Start"));
            _renew = Marshal.GetDelegateForFunctionPointer<RenewHook>(NativeLibrary.GetExport(_module, "Renew"));
            _stop = Marshal.GetDelegateForFunctionPointer<StopHook>(NativeLibrary.GetExport(_module, "Stop"));
            _inspect = Marshal.GetDelegateForFunctionPointer<InspectHook>(NativeLibrary.GetExport(_module, "Inspect"));
            if (_disabled) { Dispose(); return; }
            sourceIdentity.Require();
            _marker = (nint)(BitConverter.ToInt64(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)) | 1);
            if (!User32.SetProp(sourceIdentity.Window, WindowController.EnhancedHoverOwnerProperty, _marker) ||
                !User32.SetProp(sourceIdentity.Window, WindowController.EnhancedHoverActiveProperty, _marker))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (_disabled) { Dispose(); return; }
            long start = Stopwatch.GetTimestamp();
            _hook = install(thread, target, _identity.Token, sourceIdentity.Window, _marker);
            InstallMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (_hook == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            _target = target;
            _disarmed = _leaveSent = false;
            _installedAt = Environment.TickCount64;
            Renew();
        }
        catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException or
            DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or WindowOperationException or IOException or UnauthorizedAccessException)
        {
            Dispose();
            _attempted = target;
            Status = e is Win32Exception native ? $"failed: Win32 {native.NativeErrorCode}" : $"failed: {e.GetType().Name}";
        }
    }

    internal void Renew()
    {
        if (_hook == 0) return;
        if (_disabled || _disarmed) return;
        if (_identity?.StillThere() != true || User32.IsHungAppWindow(_target)) { GiveUp(); return; }
        if (Environment.TickCount64 - _renewed < 500) return;
        Filtered = _renew!(_hook);
        _renewed = Environment.TickCount64;
        long point = _inspect!(_hook, 1);
        if (_inspect(_hook, 2) == 0)
        {
            if (Environment.TickCount64 - _installedAt > 1500) { GiveUp(); Status = "failed: target helper did not respond"; }
            else Status = "installed; awaiting target";
            return;
        }
        long samples = _inspect(_hook, 3), ticks = _inspect(_hook, 4), frequency = _inspect(_hook, 5), maximum = _inspect(_hook, 6);
        string timing = samples == 0 ? "unsampled" : $"mean={ticks * 1_000_000.0 / frequency / samples:F2}us max={maximum * 1_000_000.0 / frequency:F2}us n={samples}";
        long readyAt = _inspect(_hook, 7);
        double activation = readyAt == 0 ? 0 : Stopwatch.GetElapsedTime(_activationStarted, readyAt).TotalMilliseconds;
        Status = $"active; filtered={Filtered} moves={_inspect(_hook, 0)} point={(short)point},{(short)(point >> 16)} native({timing}) activation={activation:F3}ms";
    }

    // Not again until the target changes: each try is another load in the other app.
    private void GiveUp()
    {
        nint target = _target;
        Dispose();
        _attempted = target;
    }

    // UI teardown can disarm without racing the worker's native context and module lifetime.
    internal void Deactivate()
    {
        _disabled = true;
        ClearMarker(WindowController.EnhancedHoverActiveProperty);
        var identity = _identity;
        if (identity?.StillThere() == true) User32.PostMessage(identity.Window, 0x2A3, 0, 0);
    }

    private void ClearMarker(string property)
    {
        nint marker = Interlocked.CompareExchange(ref _marker, 0, 0);
        if (marker != 0 && sourceIdentity.StillThere() && User32.GetProp(sourceIdentity.Window, property) == marker)
            User32.RemoveProp(sourceIdentity.Window, property);
    }

    public void Dispose()
    {
        ClearMarker(WindowController.EnhancedHoverActiveProperty);
        if (_hook != 0)
        {
            // A helper that never answered swallowed nothing: the app had its own leaves.
            bool answered = _inspect!(_hook, 2) != 0;
            long start = Stopwatch.GetTimestamp();
            bool removed = _stop!(_hook);
            UninstallMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            _disarmed = true;
            if (!_leaveSent && answered && _identity?.StillThere() == true)
            {
                if (User32.SendMessageTimeout(_identity.Window, 0x2A3, 0, 0, 2, 30, out _) == 0)
                    User32.PostMessage(_identity.Window, 0x2A3, 0, 0);
                _leaveSent = true;
            }
            if (!removed) { Status = "failed: unhook"; return; } // Disarmed; retain context/module for a later retry.
            _hook = 0;
        }
        ClearMarker(WindowController.EnhancedHoverOwnerProperty);
        _marker = 0;
        if (_module != 0) { NativeLibrary.Free(_module); _module = 0; }
        if (_thread != 0) { lock (Threads) Threads.Remove(_thread); _thread = 0; }
        _identity = null;
        _target = 0;
        _attempted = 0;
        _renewed = 0;
        _disarmed = _leaveSent = false;
        Status = "inactive";
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)] private delegate nint InstallHook(uint thread, nint target, long token, nint source, nint marker);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long RenewHook(nint session);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)] private delegate bool StopHook(nint session);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long InspectHook(nint session, int point);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint ReadVersion();
}
