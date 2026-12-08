using System.Runtime.InteropServices;

namespace WinScreen.Native;

[StructLayout(LayoutKind.Sequential)]
internal struct Size32
{
    public int Width, Height;
}

// DWM_THUMBNAIL_PROPERTIES: dwmapi.h declares it with one-byte packing.
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct DwmThumbnailProperties
{
    public uint Flags;
    public Rect Destination;
    public Rect Source;
    public byte Opacity;
    public int Visible;
    public int SourceClientAreaOnly;
}

internal static partial class Dwmapi
{
    public const uint DWM_TNP_RECTDESTINATION = 0x1;
    public const uint DWM_TNP_RECTSOURCE = 0x2;
    public const uint DWM_TNP_OPACITY = 0x4;
    public const uint DWM_TNP_VISIBLE = 0x8;
    public const int DWMWA_NCRENDERING_ENABLED = 1;
    public const int DWMWA_NCRENDERING_POLICY = 2;
    public const int DWMNCRP_USEWINDOWSTYLE = 0;
    public const int DWMNCRP_DISABLED = 1;
    public const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    public const int DWMWA_CLOAKED = 14;
    public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    public const int DWMWCP_DONOTROUND = 1;
    public const int DWMWA_BORDER_COLOR = 34;
    public const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    public const int DWMSBT_NONE = 1;
    public const int DWMWA_CAPTION_COLOR = 35;
    public const int DWMWA_TEXT_COLOR = 36;
    public const int DWMWA_COLOR_DEFAULT = unchecked((int)0xFFFFFFFF);
    public const int DWMWA_COLOR_NONE = unchecked((int)0xFFFFFFFE);

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmSetIconicThumbnail(nint window, nint bitmap, uint flags);

    // Waits for the next composed frame, so a window just hidden is gone from what the screen reads give.
    [LibraryImport("dwmapi.dll")]
    public static partial int DwmFlush();

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmSetIconicLivePreviewBitmap(nint window, nint bitmap, nint offset, uint flags);
    public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmRegisterThumbnail(nint hwndDestination, nint hwndSource, out nint thumbnail);

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmUnregisterThumbnail(nint thumbnail);

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmUpdateThumbnailProperties(nint thumbnail, ref DwmThumbnailProperties properties);

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmQueryThumbnailSourceSize(nint thumbnail, out Size32 size);

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmGetWindowAttribute(nint window, int attribute, out Rect value, int size);

    [LibraryImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    public static partial int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
