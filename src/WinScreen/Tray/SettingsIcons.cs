using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using WinScreen.Link;
using WinScreen.Settings;

namespace WinScreen.Tray;

// The pictures the Settings program shows beside apps and commands, as the old Settings drew them: an app's own icon
// (ProgramIcons), a command's from WinScreen's menus and toolbar (More where it has none, as on the toolbar), a page's
// glyph in the menus' colours. "a|b": the first of these apps found, for a row about several. An app not found gets a
// page, as a stand-in until it is found.
internal static class SettingsIcons
{
    internal const int MostNames = 500, ByTurn = 8;
    // A name from the link goes into a registry key's name, which takes at most 255 characters.
    private const int LongestName = 200;

    internal static AppIcon? Make(string name, int pixels)
    {
        if (name.Length is 0 or > LongestName || name.IndexOfAny(['\\', '/']) >= 0) return null;
        pixels = Math.Clamp(pixels, 8, 128);
        try
        {
            bool standIn = false;
            Image? picture = AppIcon.CommandOf(name) is { } command ? Glyph(MenuParts.IconOf(command) ?? MenuParts.More, pixels)
                : AppIcon.GlyphOf(name) is { } glyph ? Glyph(glyph, pixels, filled: true)
                : name.Split('|').Select(one => one.Length == 0 ? null : ProgramIcons.Of(one, pixels)).FirstOrDefault(found => found is not null);
            if (picture is null && AppIcon.CommandOf(name) is null && AppIcon.GlyphOf(name) is null)
                (picture, standIn) = (Glyph(MenuParts.Page, pixels), true);
            if (picture is null) return null;
            using var stream = new MemoryStream();
            picture.Save(stream, ImageFormat.Png);
            return new AppIcon(name, Convert.ToBase64String(stream.ToArray()), standIn);
        }
        catch (Exception failure) when (failure is ArgumentException or ExternalException or IOException or UnauthorizedAccessException
                                            or System.Security.SecurityException or InvalidOperationException)
        {
            Diagnostics.Log.Swallowed(failure);
            return null;
        }
    }

    private static Image? Glyph(char glyph, int pixels, bool filled = false) => ColorIcons.Of(glyph, pixels, filled) ?? MenuParts.Icon(glyph);
}
