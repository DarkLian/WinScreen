using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using WinScreen.Settings;

namespace WinScreen.Diagnostics;

internal static class DiagnosticsFile
{
    internal const string FolderName = "diagnostics";
    internal const string FileName = "WinScreen-diagnostics.zip";

    // Only choices from a fixed set: never text a person typed or picked from their PC.
    private static readonly HashSet<string> KeptText = [nameof(AppSettings.Language), nameof(AppSettings.Theme)];

    // helperFolder: where the administrator helper keeps its log (Tray.AdministratorData), the data folder by default.
    public static string Save(string dataFolder, AppSettings settings, IReadOnlyList<string>? logFiles = null, string? helperFolder = null)
    {
        Log.Event("diagnostics.saved");
        StartupFacts.LogNow(); // The facts again, in case the start of this session has rolled out of the log.
        Log.Flush(TimeSpan.FromSeconds(2));
        logFiles ??= [.. Log.Files, .. new[] { DiagnosticLog.OlderOf(DiagnosticLog.HelperFileName), DiagnosticLog.HelperFileName }
            .Select(name => Path.Combine(helperFolder ?? dataFolder, name))
            .Concat(new[] { DiagnosticLog.OlderOf(DiagnosticLog.SettingsFileName), DiagnosticLog.SettingsFileName }.Select(name => Path.Combine(dataFolder, name)))
            .Where(file => File.Exists(file) && !Log.Files.Contains(file, StringComparer.OrdinalIgnoreCase))];

        string folder = Path.Combine(dataFolder, FolderName);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, FileName), temporary = path + ".tmp";
        File.Delete(temporary);
        try
        {
            using (ZipArchive zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                foreach (string file in logFiles)
                {
                    FileStream source;
                    // A log can roll over between the listing and here.
                    try { source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
                    catch (FileNotFoundException gone) { Log.Swallowed(gone); continue; }
                    using (source)
                    using (Stream entry = zip.CreateEntry(Path.GetFileName(file)).Open())
                        source.CopyTo(entry);
                }
                using var writer = new StreamWriter(zip.CreateEntry("settings.json").Open());
                writer.Write(Shrunk(settings));
            }
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temporary); }
            catch (Exception left) when (left is IOException or UnauthorizedAccessException) { Log.Swallowed(left); }
            throw;
        }
        return path;
    }

    internal static string Shrunk(AppSettings settings) =>
        Shrink(JsonSerializer.SerializeToNode(settings), null, inHotkeys: false)!.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

    private static JsonNode? Shrink(JsonNode? node, string? key, bool inHotkeys)
    {
        switch (node)
        {
            case JsonObject item:
                var kept = new JsonObject();
                foreach ((string name, JsonNode? value) in item)
                    kept[name] = Shrink(value, name, inHotkeys || name == nameof(AppSettings.Hotkeys) && key is null);
                return kept;
            case JsonArray list when key == nameof(ToolbarPreferences.Buttons):
                // Command names: fixed by WinScreen.
                return new JsonArray([.. list.Select(value => value is JsonValue name && name.TryGetValue(out string? text) ? JsonValue.Create(text) : null)]);
            case JsonArray list:
                return new JsonObject { ["count"] = list.Count };
            case JsonValue value when value.GetValueKind() == JsonValueKind.String:
                return inHotkeys || key is not null && KeptText.Contains(key) ? value.DeepClone() : JsonValue.Create("(text)");
            default:
                return node?.DeepClone();
        }
    }
}
