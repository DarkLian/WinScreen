using System.Reflection;
using System.Text.Json;

namespace WinScreen.Updates;

// Carried inside the program: no network.
internal static class WhatsNew
{
    private static Dictionary<string, Dictionary<string, string[]>>? _notes;

    internal static string Core(string version) => version.Split('+')[0].Split('-')[0];

    internal static string[]? For(string version, string language)
    {
        Dictionary<string, Dictionary<string, string[]>> notes = _notes ??= Load();
        if (!notes.TryGetValue(Core(version), out Dictionary<string, string[]>? languages)) return null;
        return languages.TryGetValue(language, out string[]? lines) ? lines : languages.GetValueOrDefault("en");
    }

    // Settings from before this kept no version, and come from an update.
    internal static bool ShouldOffer(string current, string? lastSeen, bool firstRun, bool published) =>
        published && !firstRun && (lastSeen is null || Newer(current, lastSeen)) && For(current, "en") is not null;

    // Only a published copy records itself: a local build of a release's betas must not make the published release look
    // already seen. An installed and a portable copy share the settings, so an older one run in between says nothing
    // and keeps the newer version.
    internal static string? Remember(string current, string? lastSeen, bool published) =>
        published && (lastSeen is null || !Newer(lastSeen, current)) ? current : lastSeen;

    private static bool Newer(string version, string than) =>
        Version.TryParse(Core(version), out Version? one) && Version.TryParse(Core(than), out Version? other)
            ? one > other
            : Core(version) != Core(than);

    internal static bool Published => typeof(WhatsNew).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Any(metadata => metadata.Key == "ReleaseType" && metadata.Value == "release");

    internal static (string Title, string Text) Content()
    {
        string version = AppInfo.Version;
        string[]? lines = For(version, Localization.UiText.Language);
        return (string.Format(Localization.UiText.T("whatsNew.title"), Core(version)),
            lines is null ? Localization.UiText.T("whatsNew.none") : Text(lines));
    }

    // A line starting "# " heads a group (New features, Changes, Bug fixes); the others are its points.
    internal static string Text(string[] lines) => string.Join(Environment.NewLine, lines.Select((line, index) =>
        line.StartsWith("# ", StringComparison.Ordinal) ? (index > 0 ? Environment.NewLine : "") + line[2..] : "• " + line));

    private static Dictionary<string, Dictionary<string, string[]>> Load()
    {
        using Stream? stream = typeof(WhatsNew).Assembly.GetManifestResourceStream("WinScreen.WhatsNew");
        if (stream is null) return [];
        return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string[]>>>(stream) ?? [];
    }
}
