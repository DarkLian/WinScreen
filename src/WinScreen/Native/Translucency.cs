using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WinScreen.Native;

internal static class Translucency
{
    private const int WCA_ACCENT_POLICY = 19, ACCENT_DISABLED = 0, ACCENT_ENABLE_ACRYLICBLURBEHIND = 4, DRAW_ALL_BORDERS = 0x2;
    private static bool _on;
    private static long _readAt = -100_000; // Long enough ago that the first look reads it.

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy { public int State, Flags, GradientColor, AnimationId; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CompositionData { public int Attribute; public nint Data; public int Size; }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(nint window, ref CompositionData data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(nint window, in Margins margins);

    internal static bool Allowed { get; set; } = true;

    internal static bool On => Allowed && WindowsOn;

    // Whether Windows blurs behind a window now: Windows 11 with Transparency effects on, and neither high contrast nor
    // energy saver, which turn it off, nor a remote session, where it may not. Read afresh each time.
    internal static bool BlursBehind() =>
        ReadWindowsOn() && !SystemInformation.HighContrast && !SystemInformation.TerminalServerSession && !EnergySaverOn;

    private static bool EnergySaverOn
    {
        get
        {
            try { return global::Windows.System.Power.PowerManager.EnergySaverStatus == global::Windows.System.Power.EnergySaverStatus.On; }
            catch (Exception e) when (e is COMException or TypeLoadException or UnauthorizedAccessException)
            {
                Diagnostics.Log.Swallowed(e);
                return true;
            }
        }
    }

    private static bool WindowsOn
    {
        get
        {
            if (Environment.TickCount64 - _readAt < 2000) return _on;
            _readAt = Environment.TickCount64;
            return _on = ReadWindowsOn();
        }
    }

    private static bool ReadWindowsOn()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return Environment.OSVersion.Version.Build >= 22000 && key?.GetValue("EnableTransparency") is int value && value != 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }

    internal static void Apply(nint window, Color? tint)
    {
        var accent = new AccentPolicy
        {
            State = tint is null ? ACCENT_DISABLED : ACCENT_ENABLE_ACRYLICBLURBEHIND, Flags = DRAW_ALL_BORDERS,
            GradientColor = tint is { } color ? color.A << 24 | color.B << 16 | color.G << 8 | color.R : 0,
        };
        // The see-through parts only let the blur through where the frame reaches; all of the window, while blurred.
        int all = tint is null ? 0 : -1;
        try { DwmExtendFrameIntoClientArea(window, new Margins { Left = all, Right = all, Top = all, Bottom = all }); }
        catch (DllNotFoundException caught) { Diagnostics.Log.Swallowed(caught); }
        Accent(window, accent);
    }

    // Windows' own blur of what is behind the window, with no colour of its own, where the window's pixels are
    // see-through. The frame isn't extended: should Windows stop blurring, those pixels are black, not see-through.
    internal static void BlurBehind(nint window) => Accent(window, new AccentPolicy { State = ACCENT_ENABLE_ACRYLICBLURBEHIND });

    internal static void NoBlur(nint window) => Accent(window, new AccentPolicy { State = ACCENT_DISABLED });

    private static void Accent(nint window, AccentPolicy accent)
    {
        int size = Marshal.SizeOf<AccentPolicy>();
        nint data = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, data, false);
            var attribute = new CompositionData { Attribute = WCA_ACCENT_POLICY, Data = data, Size = size };
            SetWindowCompositionAttribute(window, ref attribute);
        }
        catch (EntryPointNotFoundException caught) { Diagnostics.Log.Swallowed(caught); } // Not in this Windows: the window stays solid.
        finally { Marshal.FreeHGlobal(data); }
    }
}
