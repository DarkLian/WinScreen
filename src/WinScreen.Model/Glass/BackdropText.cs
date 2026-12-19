using System.Drawing;
using System.Globalization;

namespace WinScreen.Glass;

internal static class BackdropText
{
    internal static readonly string[] Pictures = [".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff"];
    internal static readonly string[] Animations = [".gif"];
    internal static readonly string[] Videos = [".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm"];

    // Another app's window shown live behind Glass: "window:" and the app's name without ".exe", then, for the window
    // the person chose, "|" and what tells that window apart (WinScreen's, read only by WinScreen; a file name has no
    // "|"). Once that window is gone, the app's largest window shows.
    internal const string WindowPrefix = "window:";

    private const char WindowMark = '|';

    internal static bool IsWindowText(string? file) => file?.TrimStart().StartsWith(WindowPrefix, StringComparison.OrdinalIgnoreCase) == true;

    internal static string WindowProgram(string file)
    {
        string rest = file.Trim()[WindowPrefix.Length..];
        int mark = rest.IndexOf(WindowMark);
        return WithoutExe(mark < 0 ? rest : rest[..mark]);
    }

    // What tells the chosen window apart, or null for the app's largest window.
    internal static string? WindowMarkOf(string file)
    {
        int mark = file.IndexOf(WindowMark);
        return mark < 0 || mark == file.Length - 1 ? null : file[(mark + 1)..].Trim();
    }

    // The chosen window's handle, process and the marker WinScreen put on it (WindowIdentity), which goes with the window.
    internal static (nint Window, uint Process, long Token)? WindowMarkParts(string file)
    {
        const NumberStyles hex = NumberStyles.AllowHexSpecifier;
        CultureInfo culture = CultureInfo.InvariantCulture;
        return WindowMarkOf(file)?.Split(',') is [var handle, var process, _, _, var token] &&
               long.TryParse(handle, hex, culture, out long window) && uint.TryParse(process, culture, out uint pid) &&
               long.TryParse(token, hex, culture, out long mark) && window != 0 && mark != 0
            ? ((nint)window, pid, mark) : null;
    }

    internal const string WindowMarkProperty = "WinScreen.WindowIdentity.v1";

    internal static string WindowText(string program, string? mark = null) =>
        WindowPrefix + WithoutExe(program) + (string.IsNullOrWhiteSpace(mark) ? "" : WindowMark + mark.Trim());

    private static string WithoutExe(string program)
    {
        string name = program.Trim();
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4].TrimEnd() : name;
    }

    // A file on this PC or a share, as against a link or a window.
    internal static bool IsFileText(string? file) => !string.IsNullOrWhiteSpace(file) && !IsLinkText(file) && !IsWindowText(file);

    internal static bool IsLinkText(string? file) =>
        Uri.TryCreate(file?.Trim(), UriKind.Absolute, out Uri? link) && (link.Scheme == Uri.UriSchemeHttps || link.Scheme == Uri.UriSchemeHttp);

    // Opened without the person typing it (an imported file), a link or a share reaches the network: Windows signs in
    // to a share on its own.
    internal static bool IsRemoteText(string? file)
    {
        string text = file?.Trim() ?? "";
        if (IsLinkText(text) || text.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return true;
        if (text.StartsWith(@"\\?\", StringComparison.Ordinal) || text.StartsWith(@"\\.\", StringComparison.Ordinal)) return false;
        return text.StartsWith(@"\\", StringComparison.Ordinal) || text.StartsWith("//", StringComparison.Ordinal) ||
               Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) && uri.IsUnc;
    }

    // A link's kind is its path's extension; one without a picture's extension (a stream, say) is taken as a video.
    internal static bool IsVideoText(string file)
    {
        string kind = Kind(file);
        return Videos.Contains(kind) || IsLinkText(file) && !Pictures.Contains(kind) && !Animations.Contains(kind);
    }

    internal static string Kind(string file) =>
        (IsLinkText(file) ? Path.GetExtension(new Uri(file.Trim()).AbsolutePath) : Path.GetExtension(file)).ToLowerInvariant();

    // A file that can be chosen or dropped as a background.
    internal static bool Takes(string file)
    {
        string kind = Path.GetExtension(file).ToLowerInvariant();
        return Pictures.Contains(kind) || Animations.Contains(kind) || Videos.Contains(kind);
    }

    // Where the picture goes in a window of the given size, in the window's pixels. A tiled picture repeats from there.
    internal static RectangleF Place(BackdropFit fit, Size picture, Size window)
    {
        if (picture.Width <= 0 || picture.Height <= 0) return RectangleF.Empty;
        float scale = fit switch
        {
            BackdropFit.Fill => Math.Max(window.Width / (float)picture.Width, window.Height / (float)picture.Height),
            BackdropFit.Fit => Math.Min(window.Width / (float)picture.Width, window.Height / (float)picture.Height),
            _ => 1,
        };
        if (fit == BackdropFit.Stretch) return new RectangleF(0, 0, window.Width, window.Height);
        if (fit == BackdropFit.Tile) return new RectangleF(0, 0, picture.Width, picture.Height);
        float width = picture.Width * scale, height = picture.Height * scale;
        return new RectangleF((window.Width - width) / 2, (window.Height - height) / 2, width, height);
    }
}
