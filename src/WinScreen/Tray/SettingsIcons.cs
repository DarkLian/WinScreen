using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using WinScreen.Link;
using WinScreen.Settings;

namespace WinScreen.Tray;

// The pictures the Settings program shows beside apps and commands, as the old Settings drew them: an app's own icon
// (ProgramIcons), a command's from WinScreen's menus and toolbar.
internal static class SettingsIcons
{
    internal const int MostNames = 500, ByTurn = 8;
    // A name from the link goes into a registry key's name, which takes at most 255 characters.
    private const int LongestName = 200;

    internal static AppIcon? Make(string name, int pixels)
    {
        if (name.Length is 0 or > LongestName || name.IndexOfAny(['\\', '/']) >= 0) return null;
        try
        {
            Image? picture = AppIcon.CommandOf(name) is { } command
                ? MenuParts.IconOf(command) is { } glyph ? ColorIcons.Of(glyph, Math.Clamp(pixels, 8, 128)) ?? MenuParts.Icon(glyph) : null
                : ProgramIcons.Of(name, Math.Clamp(pixels, 8, 128));
            if (picture is null) return null;
            using var stream = new MemoryStream();
            picture.Save(stream, ImageFormat.Png);
            return new AppIcon(name, Convert.ToBase64String(stream.ToArray()));
        }
        catch (Exception failure) when (failure is ArgumentException or ExternalException or IOException or UnauthorizedAccessException
                                            or System.Security.SecurityException)
        {
            Diagnostics.Log.Swallowed(failure);
            return null;
        }
    }
}
