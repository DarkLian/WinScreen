using System.Runtime.InteropServices;

namespace WinScreen.Native;

// Windows' documented call moves only a program's own windows (others get "access denied"), so this uses Explorer's
// undocumented interface.
// Only an improvement, never the only way (INV-19): an unknown interface version or any failure leaves the window where
// it is, and nothing throws.
// Each move is checked: the desktop found must report the id asked for, and the documented question must then say the
// window is there.
// Recheck after each Windows feature update; a new version gets a new line in Known.
internal static unsafe partial class VirtualDesktopsInternal
{
    // Newest first. The id changes whenever the layout does, so the id that answers says which slots to call.
    // Only Measured versions are used: a wrong slot is an uncatchable call into the shell with the wrong arguments.
    internal static readonly (Guid Manager, int FindDesktop, string Windows, bool Measured)[] Known =
    [
        (new("53F5CA0B-158F-4124-900C-057158060B27"), 14, "Windows 11 24H2 and later (measured on 26300)", true),
        (new("A3175F2D-239C-4BD2-8AA0-EEBA8B0B138E"), 14, "Windows 11 22H2/23H2", false),
        (new("B2F925B9-5A0F-4D2E-9F4D-2B1507593C10"), 13, "Windows 11 21H2", false),
        (new("F31574D6-B682-4CDC-BD56-1827860ABEC6"), 12, "Windows 10 (measured on 19045)", true),
    ];

    private const int MoveViewToDesktop = 4; // The same slot in every version above.
    private const int GetViewForHwnd = 6; // In the view collection, unchanged across versions.
    private const int GetId = 4; // In a desktop, after IsViewVisible.
    private static readonly Guid ImmersiveShell = new("C2F03A33-21F5-47FA-B4BB-156362A2F239");
    private static readonly Guid ServiceProvider = new("6D5140C1-7436-11CE-8034-00AA006009FA");
    private static readonly Guid ManagerService = new("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
    private static readonly Guid ViewCollection = new("1841C6D7-4F9D-42C0-AF41-8747538F10E5");

    private static nint _manager, _views;
    private static int _findSlot;
    private static bool _tried;

    internal static bool Supported => Prepare();

    private static bool Prepare()
    {
        if (_tried) return _manager != 0 && _views != 0;
        _tried = true;
        try
        {
            Guid type = ImmersiveShell, wanted = ServiceProvider;
            nint provider;
            if (CoCreateInstance(&type, 0, 4, &wanted, &provider) != 0 || provider == 0) return Unsupported("no shell");
            try
            {
                var query = (delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, nint*, int>)(*(nint**)provider)[3];
                foreach ((Guid id, int find, _, bool measured) in Known)
                {
                    if (!measured) continue;
                    Guid service = ManagerService, iid = id;
                    nint manager;
                    if (query(provider, &service, &iid, &manager) == 0 && manager != 0)
                    {
                        _manager = manager;
                        _findSlot = find;
                        break;
                    }
                }
                Guid collection = ViewCollection;
                nint views;
                if (_manager != 0 && query(provider, &collection, &collection, &views) == 0 && views != 0) _views = views;
            }
            finally { Marshal.Release(provider); }
        }
        catch (Exception failure) when (failure is COMException or InvalidCastException)
        {
            Diagnostics.Log.Swallowed(failure);
        }
        return _manager != 0 && _views != 0 || Unsupported("unknown version");
    }

    private static bool Unsupported(string why)
    {
        Diagnostics.Log.Event("desktops.unsupported", ("build", Environment.OSVersion.Version.Build), ("noShell", why == "no shell"));
        return false;
    }

    internal static bool MoveTo(nint window, Guid desktop)
    {
        if (window == 0 || desktop == Guid.Empty) return false;
        if (VirtualDesktops.DesktopOf(window) == desktop) return true;
        if (!Prepare()) return false;
        int result = TryMove(window, desktop, out bool there);
        // Explorer restarted since the interfaces were made: they point at the old one, so they are made again once.
        if (!ShellGone(result)) return there;
        Forget();
        if (!Prepare()) return false;
        TryMove(window, desktop, out there);
        return there;
    }

    // The failing call's result, 0 when every call answered.
    private static int TryMove(nint window, Guid desktop, out bool there)
    {
        there = false;
        nint found = 0, view = 0;
        try
        {
            Guid wanted = desktop;
            var find = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)(*(nint**)_manager)[_findSlot];
            int finding = find(_manager, &wanted, &found);
            if (finding != 0 || found == 0) return finding;
            Guid reported;
            var id = (delegate* unmanaged[Stdcall]<nint, Guid*, int>)(*(nint**)found)[GetId];
            int asked = id(found, &reported);
            if (asked != 0) return asked;
            if (reported != desktop)
            {
                Mismatch();
                return 0;
            }
            var forWindow = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)(*(nint**)_views)[GetViewForHwnd];
            int viewing = forWindow(_views, window, &view);
            if (viewing != 0 || view == 0) return viewing;
            var move = (delegate* unmanaged[Stdcall]<nint, nint, nint, int>)(*(nint**)_manager)[MoveViewToDesktop];
            int result = move(_manager, view, found);
            there = result == 0 && VirtualDesktops.DesktopOf(window) == desktop;
            Diagnostics.Log.Event("desktops.moved", ("ok", there));
            return result;
        }
        finally
        {
            if (view != 0) Marshal.Release(view);
            if (found != 0) Marshal.Release(found);
        }
    }

    // The interface answered with another desktop's id: its layout isn't the expected one, so it isn't used again.
    private static void Mismatch()
    {
        Diagnostics.Log.Event("desktops.unsupported", ("build", Environment.OSVersion.Version.Build), ("noShell", false));
        Release();
    }

    // Asked for again at the next move.
    private static void Forget()
    {
        Diagnostics.Log.Event("desktops.shellGone");
        Release();
        _tried = false;
    }

    private static void Release()
    {
        if (_views != 0) Marshal.Release(_views);
        if (_manager != 0) Marshal.Release(_manager);
        _manager = 0;
        _views = 0;
    }

    // What a call through a proxy to an Explorer that has ended answers.
    internal static bool ShellGone(int result) => unchecked((uint)result) is
        0x80010108 or // RPC_E_DISCONNECTED
        0x800706BA or // RPC_S_SERVER_UNAVAILABLE
        0x800706BE or // RPC_S_CALL_FAILED
        0x80010007 or // RPC_E_SERVER_DIED
        0x80010012 or // RPC_E_SERVER_DIED_DNE
        0x800401FD; // CO_E_OBJNOTCONNECTED

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(Guid* type, nint outer, uint context, Guid* wanted, nint* instance);
}
