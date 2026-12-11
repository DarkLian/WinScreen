namespace WinScreen.Settings;

public sealed record PipHoverPreferences
{
    // What older versions' Settings had: kept for whoever turned ChooseForMe off there. Nothing changes these five now.
    public bool ChooseForMe { get; init; } = true;

    public bool Browsers { get; init; }
    public bool Firefox { get; init; }

    public bool Electron { get; init; }
    public bool FileExplorer { get; init; }

    // Chosen from a view's menu: turned on, which also lets an app of no known kind have the helper, and turned off.
    public List<string> Programs { get; init; } = [];
    public List<string> OffPrograms { get; init; } = [];

    internal PipHoverPreferences With(string program, bool on)
    {
        static List<string> Set(List<string> list, string name, bool listed)
        {
            List<string> others = [.. list.Where(item => !item.Equals(name, StringComparison.OrdinalIgnoreCase))];
            return listed ? [.. others, name] : others;
        }
        return this with { Programs = Set(Programs, program, on), OffPrograms = Set(OffPrograms, program, !on) };
    }

    internal PipHoverPreferences Validated() => this with { Programs = Names(Programs), OffPrograms = Names(OffPrograms) };

    private static List<string> Names(List<string>? names) => (names ?? []).Where(value => !string.IsNullOrWhiteSpace(value))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
