namespace WinScreen.Glass;

internal static class BackdropText
{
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
}
