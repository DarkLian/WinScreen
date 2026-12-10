using System.Text.Json;
using System.Text.Json.Nodes;
using WinScreen.Settings;

namespace WinScreen.Link;

// The Settings program's copy of the settings while it is open. What the person changes goes to WinScreen whole when
// taken (once it has settled); what WinScreen changed itself (a rule saved from a window's menu, the helper's save) is
// merged in, except the top-level parts the person changed since the last apply: those go with the next one and win.
internal sealed class SettingsDraft
{
    // The settings as WinScreen has them, as far as Settings knows.
    private string _theirs;

    internal SettingsDraft(string json)
    {
        _theirs = JsonSerializer.Serialize(AppSettings.Parse(json));
        Current = AppSettings.Parse(_theirs);
    }

    internal AppSettings Current { get; private set; }

    internal bool Pending => Touched.Count > 0;

    // The top-level settings the person changed since the last apply.
    internal IReadOnlyCollection<string> Touched =>
        [.. JsonNode.Parse(AppSettings.Changes(_theirs, JsonSerializer.Serialize(Current)))!.AsObject().Select(part => part.Key)];

    internal void Change(Action<AppSettings> change) => change(Current);

    // The whole settings to apply, or null when nothing changed.
    internal string? Take()
    {
        string now = JsonSerializer.Serialize(Current);
        if (AppSettings.Changes(_theirs, now) == "{}") return null;
        _theirs = now;
        return now;
    }

    // WinScreen didn't take what was applied (a shortcut another program holds): its settings are what it kept.
    internal void Refused(string theirs) => _theirs = JsonSerializer.Serialize(AppSettings.Parse(theirs));

    // changes: the top-level settings WinScreen changed, as AppSettings.Changes gives them.
    internal void Merge(string changes)
    {
        HashSet<string> touched = [.. Touched];
        JsonObject kept = [];
        foreach ((string part, JsonNode? value) in JsonNode.Parse(changes)!.AsObject())
            if (!touched.Contains(part)) kept[part] = value?.DeepClone();
        _theirs = AppSettings.WithChanges(_theirs, changes);
        Current = AppSettings.Parse(AppSettings.WithChanges(JsonSerializer.Serialize(Current), kept.ToJsonString()));
    }
}
