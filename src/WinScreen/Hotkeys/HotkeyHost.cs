using System.ComponentModel;
using System.Runtime.InteropServices;
using WinScreen.Native;

namespace WinScreen.Hotkeys;

// Answers WM_CLOSE, so an ordinary close request (taskkill /im WinScreen.exe) shuts WinScreen down cleanly.
public sealed class HotkeyHost : NativeWindow, IDisposable
{
    public const string WindowTitle = "WinScreen.HotkeyHost";

    private readonly List<int> _registered = [];
    private readonly Dictionary<int, (uint Modifiers, Keys Key)> _bindings = [];
    private readonly Dictionary<int, int> _dispatch = [];
    private int _nextId = 0x4000;

    // The administrator helper's title differs, so the command line finds the ordinary copy.
    public HotkeyHost(string title = WindowTitle)
    {
        CreateHandle(new CreateParams { Caption = title });
    }

    public event Action<int>? Pressed;
    public event Action? CloseRequested;

    internal Func<nint, nint?>? CopyDataReceived { get; set; }

    internal event Action? OpenSettingsRequested;

    internal bool IsRegistered(int command) => _dispatch.ContainsValue(command);

    // No program holds it, WinScreen included.
    internal bool FreeToUse(uint modifiers, Keys key)
    {
        const int Probe = 0xBFF0;
        if (!User32.RegisterHotKey(Handle, Probe, modifiers | User32.MOD_NOREPEAT, (uint)key)) return false;
        User32.UnregisterHotKey(Handle, Probe);
        return true;
    }

    public bool TryRegister(int id, uint modifiers, Keys key, out string? failure)
    {
        if (User32.RegisterHotKey(Handle, id, modifiers | User32.MOD_NOREPEAT, (uint)key))
        {
            _registered.Add(id);
            _bindings[id] = (modifiers, key);
            _dispatch[id] = id;
            failure = null;
            return true;
        }

        failure = new Win32Exception(Marshal.GetLastPInvokeError()).Message;
        return false;
    }

    public void UnregisterAll()
    {
        foreach (int id in _registered)
            User32.UnregisterHotKey(Handle, id);
        _registered.Clear();
        _bindings.Clear();
        _dispatch.Clear();
    }

    // Windows takes an app's own hotkey numbers up to 0xBFFF only: past it every shortcut would be refused as taken, after
    // some hundreds of registrations in one run.
    private int NextId()
    {
        while (_registered.Contains(_nextId)) _nextId = _nextId >= 0xbffe ? 0x4000 : _nextId + 1;
        int id = _nextId;
        _nextId = _nextId >= 0xbffe ? 0x4000 : _nextId + 1;
        return id;
    }

    internal IReadOnlyList<int> RegisterAvailable(IReadOnlyDictionary<int, (uint Modifiers, Keys Key)> desired)
    {
        UnregisterAll();
        var conflicts = new List<int>();
        foreach (var (command, combination) in desired)
        {
            int nativeId = NextId();
            if (!User32.RegisterHotKey(Handle, nativeId, combination.Modifiers | User32.MOD_NOREPEAT,
                    (uint)combination.Key))
            {
                conflicts.Add(command);
                continue;
            }

            _registered.Add(nativeId);
            _bindings[nativeId] = combination;
            _dispatch[nativeId] = command;
        }

        return conflicts;
    }

    // New combinations are reserved while every old binding stays active; preferences are committed before obsolete
    // bindings are released. mayBeTaken: the commands that go without their combination when another program has it.
    internal bool TryReplaceBindings(IReadOnlyDictionary<int, (uint Modifiers, Keys Key)> desired, Func<int, bool> mayBeTaken,
        Action persist, out IReadOnlyList<int> conflicts)
    {
        var reserved = new List<int>();
        var dispatch = new Dictionary<int, int>();
        var problems = new List<int>();
        var used = new HashSet<(uint, Keys)>();
        foreach (var (command, combination) in desired)
        {
            if (!used.Add(combination))
            {
                problems.Add(command);
                continue;
            }

            int nativeId = _bindings.FirstOrDefault(pair => pair.Value == combination).Key;
            if (nativeId == 0)
            {
                nativeId = NextId();
                if (!User32.RegisterHotKey(Handle, nativeId, combination.Modifiers | User32.MOD_NOREPEAT,
                        (uint)combination.Key))
                {
                    if (!mayBeTaken(command)) problems.Add(command);
                    continue;
                }

                reserved.Add(nativeId);
            }

            dispatch[nativeId] = command;
        }

        if (problems.Count > 0)
        {
            foreach (int id in reserved) User32.UnregisterHotKey(Handle, id);
            conflicts = problems;
            return false;
        }

        try
        {
            persist();
        }
        catch
        {
            foreach (int id in reserved) User32.UnregisterHotKey(Handle, id);
            throw;
        }

        foreach (int obsolete in _registered.Where(id => !dispatch.ContainsKey(id)).ToArray())
            User32.UnregisterHotKey(Handle, obsolete);
        _registered.Clear();
        _bindings.Clear();
        _dispatch.Clear();
        foreach (var (nativeId, command) in dispatch)
        {
            _registered.Add(nativeId);
            _bindings[nativeId] = desired[command];
            _dispatch[nativeId] = command;
        }

        conflicts = [];
        return true;
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case User32.WM_HOTKEY:
                if (_dispatch.TryGetValue(m.WParam.ToInt32(), out int command))
                    Pressed?.Invoke(command);
                break;
            case User32.WM_CLOSE:
                CloseRequested?.Invoke();
                return;
            case User32.WM_COPYDATA when CopyDataReceived?.Invoke(m.LParam) is { } answer:
                m.Result = answer;
                return;
            case var message when message == Tray.Launch.OpenSettings && message != 0:
                OpenSettingsRequested?.Invoke();
                return;
            case var message when message == Tray.Launch.Close && message != 0:
                CloseRequested?.Invoke();
                return;
        }

        base.WndProc(ref m);
    }

    public void Dispose()
    {
        UnregisterAll();
        DestroyHandle();
    }
}
