using System.Text.Json;
using WinScreen.Settings;
using WinScreen.Windows;

namespace WinScreen.Glass;

// A window's Dark or Glass, and its covers, as WinScreen exited or restarted for an update, to turn on again at the next start for the
// same window (its identity mark stays on it). Never after a crash or a sign-out: nothing is written then, and a new
// session's windows don't match.
// Covered, CoveredParts: the window was covered whole or in its app's parts (WindowCovers), which come back whatever
// Bring back says.
internal sealed record SavedEffect(long Window, uint ProcessId, uint ThreadId, long ProcessStartTicks, long Token, EffectLook Look,
    ContentLevels? Levels, BackgroundChoice? Background, int Showing, bool Covered = false, bool CoveredParts = false)
{
    internal WindowIdentity Identity => new((nint)Window, ProcessId, ThreadId, ProcessStartTicks, Token);

    internal static SavedEffect Of(WindowIdentity identity, EffectLook look, ContentLevels? levels, BackgroundChoice? background, int showing,
        bool covered = false, bool coveredParts = false) =>
        new(identity.Window, identity.ProcessId, identity.ThreadId, identity.ProcessStartTicks, identity.Token, look, levels, background, showing,
            covered, coveredParts);
}

internal static class EffectSession
{
    public static void Save(string path, IReadOnlyCollection<SavedEffect> effects)
    {
        try
        {
            if (effects.Count == 0)
            {
                File.Delete(path);
                return;
            }
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(effects));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Diagnostics.Log.Error("effects.saveFailed", failure);
        }
    }

    // Read once and gone, so a later start never brings them back again.
    public static SavedEffect[] TakeOut(string path)
    {
        try
        {
            if (!File.Exists(path)) return [];
            string text = File.ReadAllText(path);
            File.Delete(path);
            return JsonSerializer.Deserialize<SavedEffect[]>(text) ?? [];
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Diagnostics.Log.Error("effects.readFailed", failure);
            return [];
        }
    }
}
