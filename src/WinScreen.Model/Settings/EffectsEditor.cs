using WinScreen.Glass;
using static WinScreen.Localization.UiText;

namespace WinScreen.Settings;

// The Effects page's editing, apart from its controls. Its list holds Every app (App null) and the apps with their own
// background, Glass or Dark levels; the Background, Glass and Dark mode cards edit the one chosen, and the Background card
// the picture or video at ItemAt. Every change goes through change, which writes into the settings.
internal sealed class EffectsEditor(Func<AppSettings> current, Action<Action<AppSettings>> change)
{
    // Added here and not yet given anything of their own: listed until removed.
    private readonly List<string> _added = [];

    internal string? App { get; private set; }

    internal int ItemAt { get; private set; }

    // Files looked up and not found, marked in what is shown.
    internal HashSet<string> Gone { get; } = new(StringComparer.OrdinalIgnoreCase);

    private AppSettings Settings => current();

    internal static bool SameApp(string a, string b) =>
        string.Equals(BackgroundPreferences.ProgramKey(a), BackgroundPreferences.ProgramKey(b), StringComparison.OrdinalIgnoreCase);

    internal IReadOnlyList<string> Apps
    {
        get
        {
            var apps = new List<string>();
            foreach (string program in Settings.Backgrounds.Apps.Select(app => app.Program).Concat(Settings.Effects.Apps.Select(app => app.Program)).Concat(_added))
                if (!apps.Any(listed => SameApp(listed, program))) apps.Add(program);
            return apps;
        }
    }

    internal void Choose(string? app)
    {
        string? found = app is null ? null : Apps.FirstOrDefault(listed => SameApp(listed, app));
        if (found is null != App is null || found is not null && !SameApp(found, App!)) ItemAt = 0;
        App = found;
    }

    // After the settings changed elsewhere: the app chosen stays chosen while it is listed, and so does its item.
    internal void Keep()
    {
        if (App is not null && !Apps.Any(listed => SameApp(listed, App))) (App, ItemAt) = (null, 0);
        ItemAt = Math.Clamp(ItemAt, 0, Math.Max(0, Choice.Items.Count - 1));
    }

    // From a window's menu: its app chosen, listed with nothing of its own yet if it has nothing.
    internal void Show(string program)
    {
        string name = BackgroundPreferences.ProgramKey(program);
        if (name.Length == 0) return;
        if (!Apps.Any(listed => SameApp(listed, name))) _added.Add(name);
        Choose(name);
    }

    // A new app gets its own background, Glass and Dark levels at once, all as every app has them, so nothing changes until
    // they are changed.
    internal void Add(string typed)
    {
        string name = BackgroundPreferences.ProgramKey(typed);
        if (name.Length == 0) return;
        if (!Apps.Any(listed => SameApp(listed, name)))
        {
            change(settings =>
            {
                settings.Backgrounds = settings.Backgrounds with
                {
                    Apps = [.. settings.Backgrounds.Apps, new AppBackground { Program = name, Background = settings.Backgrounds.Everywhere }],
                };
                settings.Effects = settings.Effects with { Apps = [.. settings.Effects.Apps, settings.Effects.Main(name) with { OwnDark = true }] };
            });
            _added.Add(name);
        }
        Choose(name);
    }

    // The app chosen goes with all it has of its own; the one before it is chosen, or Every app, which stays.
    internal void Remove()
    {
        if (App is not { } app) return;
        int at = Apps.ToList().FindIndex(listed => SameApp(listed, app));
        change(settings =>
        {
            settings.Backgrounds = settings.Backgrounds with { Apps = [.. settings.Backgrounds.Apps.Where(entry => !SameApp(entry.Program, app))] };
            settings.Effects = settings.Effects with { Apps = [.. settings.Effects.Apps.Where(entry => !SameApp(entry.Program, app))] };
        });
        _added.RemoveAll(entry => SameApp(entry, app));
        IReadOnlyList<string> now = Apps;
        (App, ItemAt) = (at >= 1 && at - 1 < now.Count ? now[at - 1] : null, 0);
    }

    private void Listed(string program)
    {
        if (!_added.Any(listed => SameApp(listed, program))) _added.Add(program);
    }

    internal BackgroundChoice ChoiceOf(string? program) =>
        program is null ? Settings.Backgrounds.Everywhere : Settings.Backgrounds.OwnOf(program) ?? Settings.Backgrounds.Everywhere;

    internal BackgroundChoice Choice => ChoiceOf(App);

    internal bool OwnBackground => App is null || Settings.Backgrounds.OwnOf(App) is not null;

    internal BackgroundItem? Item => Choice.Items is { Count: > 0 } items ? items[Math.Clamp(ItemAt, 0, items.Count - 1)] : null;

    internal void ChooseItem(int at) => ItemAt = Math.Clamp(at, 0, Math.Max(0, Choice.Items.Count - 1));

    // Its own starts as Every app's, so nothing changes until it is changed.
    internal void SetOwnBackground(bool on)
    {
        if (App is not { } program || on == (Settings.Backgrounds.OwnOf(program) is not null)) return;
        change(settings => settings.Backgrounds = on
            ? settings.Backgrounds with { Apps = [.. settings.Backgrounds.Apps, new AppBackground { Program = program, Background = settings.Backgrounds.Everywhere }] }
            : settings.Backgrounds with { Apps = [.. settings.Backgrounds.Apps.Where(entry => !SameApp(entry.Program, program))] });
        Listed(program);
        Keep();
    }

    internal void ChangeBackground(Func<BackgroundChoice, BackgroundChoice> changed)
    {
        if (!OwnBackground) return;
        string? app = App;
        change(settings => settings.Backgrounds = app is null
            ? settings.Backgrounds with { Everywhere = changed(settings.Backgrounds.Everywhere).Validated() }
            : settings.Backgrounds with
            {
                Apps = [.. settings.Backgrounds.Apps.Select(entry => SameApp(entry.Program, app) ? entry with { Background = changed(entry.Background).Validated() } : entry)],
            });
    }

    internal void ChangeItem(Func<BackgroundItem, BackgroundItem> changed)
    {
        int at = ItemAt;
        ChangeBackground(choice => choice.Items.Count == 0 ? choice : choice.WithItems(choice.Items.Select((item, index) => index == at ? changed(item) : item)));
    }

    // After the one shown, taking its fit so a set looks alike.
    internal void AddItem(string file)
    {
        if (!OwnBackground || file.Trim().Length == 0) return;
        BackgroundChoice choice = Choice;
        var added = new BackgroundItem { File = file.Trim(), Fit = Item?.Fit ?? BackdropFit.Fill };
        int at = choice.Items.Count == 0 ? 0 : Math.Clamp(ItemAt, 0, choice.Items.Count - 1) + 1;
        ChangeBackground(now => now.WithItems(now.Items.Take(at).Append(added).Concat(now.Items.Skip(at))));
        ItemAt = at;
    }

    internal void RemoveItem()
    {
        BackgroundChoice choice = Choice;
        if (!OwnBackground || choice.Items.Count == 0) return;
        int at = Math.Clamp(ItemAt, 0, choice.Items.Count - 1);
        ChangeBackground(now => now.WithItems(now.Items.Where((_, index) => index != at)));
        ItemAt = Math.Max(0, Math.Min(at, choice.Items.Count - 2));
    }

    internal void MoveItem(int by)
    {
        BackgroundChoice choice = Choice;
        int at = Math.Clamp(ItemAt, 0, Math.Max(0, choice.Items.Count - 1)), to = at + by;
        if (!OwnBackground || to < 0 || to >= choice.Items.Count) return;
        ChangeBackground(now =>
        {
            List<BackgroundItem> items = [.. now.Items];
            (items[at], items[to]) = (items[to], items[at]);
            return now.WithItems(items);
        });
        ItemAt = to;
    }

    // Every picture and video of the set takes the look of the one shown.
    internal void ApplyToAll()
    {
        int at = ItemAt;
        ChangeBackground(choice => choice.WithLookOf(at));
    }

    // The picture or video's own Glass levels, or the app's, which it uses until it has its own.
    internal ItemGlass ItemGlassShown => Item?.GlassLevels ?? ItemGlass.From(GlassShown);

    internal void SetItemOwnGlass(bool on)
    {
        if (Item is not { } item || on == item.GlassLevels is not null) return;
        ItemGlass from = ItemGlass.From(GlassShown);
        ChangeItem(shown => shown with { GlassLevels = on ? from : null });
    }

    internal void ChangeItemGlass(Func<ItemGlass, ItemGlass> changed)
    {
        if (Item?.GlassLevels is null) return;
        ChangeItem(item => item with { GlassLevels = changed(item.GlassLevels!) });
    }

    // Each part the app's own, or Every app's while it has none; for Every app, the levels every app starts from.
    internal AppGlassLevels GlassShown => App is null ? Settings.Effects.Main("") : Settings.Effects.LevelsOf(App);

    internal bool OwnGlass => App is null || Settings.Effects.OwnOf(App) is { OwnGlass: true };

    internal bool OwnDark => App is null || Settings.Effects.OwnOf(App) is { OwnDark: true };

    // Every app's levels, or the app's own while the part (Glass's or Dark's) is its own.
    internal void ChangeGlass(Func<AppGlassLevels, AppGlassLevels> changed, bool dark)
    {
        if (App is not { } app)
        {
            change(settings => settings.Effects = WithMain(settings.Effects, changed(settings.Effects.Main(""))));
            return;
        }
        if (!(dark ? OwnDark : OwnGlass)) return;
        change(settings => settings.Effects = settings.Effects with
        {
            Apps = [.. settings.Effects.Apps.Select(entry => SameApp(entry.Program, app) ? changed(entry) with { Program = entry.Program } : entry)],
        });
    }

    private static EffectPreferences WithMain(EffectPreferences effects, AppGlassLevels levels) => effects with
    {
        BackgroundPercent = levels.BackgroundPercent, TextPercent = levels.TextPercent, FadeRangePercent = levels.FadeRangePercent,
        TextColor = levels.TextColor, ShadowPercent = levels.ShadowPercent, ShadowWidth = levels.ShadowWidth,
        DarkPagePercent = levels.DarkPagePercent, DarkTextPercent = levels.DarkTextPercent, DarkColorsPercent = levels.DarkColorsPercent,
    };

    // A part made the app's own starts as Every app's, so nothing changes until it is changed. With neither part its own,
    // the app stays listed until it is removed.
    internal void SetOwnPart(bool on, bool dark)
    {
        if (App is not { } program || on == (dark ? OwnDark : OwnGlass)) return;
        change(settings =>
        {
            AppGlassLevels? own = settings.Effects.OwnOf(program);
            AppGlassLevels main = settings.Effects.Main(program), next = own ?? main with { OwnGlass = false };
            next = dark ? next.WithDarkOf(main) with { OwnDark = on } : next.WithGlassOf(main) with { OwnGlass = on };
            List<AppGlassLevels> apps = [.. settings.Effects.Apps];
            int at = own is null ? apps.Count : apps.IndexOf(own);
            if (own is not null) apps.RemoveAt(at);
            if (next.OwnGlass || next.OwnDark) apps.Insert(at, next);
            settings.Effects = settings.Effects with { Apps = apps };
        });
        Listed(program);
    }

    // A file by its name, a link as it is, and either marked when it can't be found; a chosen window marked once closed.
    internal string NameOf(string file)
    {
        if (BackdropText.IsLinkText(file)) return file.Trim();
        if (BackdropText.IsWindowText(file))
            return string.Format(Gone.Contains(file) ? T("settings.backgrounds.windowClosed") : T("settings.backgrounds.windowName"), BackdropText.WindowProgram(file));
        string name = Path.GetFileName(file);
        return Gone.Contains(file) ? string.Format(T("settings.backgrounds.missing"), name) : name;
    }

    internal string ItemText(BackgroundItem item) =>
        item.Volume > 0 && BackdropText.IsVideoText(item.File) ? string.Format(T("settings.backgrounds.withSound"), NameOf(item.File), item.Volume) : NameOf(item.File);

    internal string DetailOf(string? program)
    {
        if (program is not null && Settings.Backgrounds.OwnOf(program) is null) return T("settings.apps.everyBackground");
        IReadOnlyList<BackgroundItem> items = ChoiceOf(program).Items;
        if (items.Count == 0) return program is null ? T("settings.backgrounds.none") : T("settings.backgrounds.appNone");
        return items.Count == 1 ? ItemText(items[0]) : string.Format(T("settings.backgrounds.andMore"), NameOf(items[0].File), items.Count - 1);
    }

    // Every window chosen, to look up whether it is still open.
    internal IEnumerable<string> ChosenWindows =>
        Settings.Backgrounds.Everywhere.Items.Concat(Settings.Backgrounds.Apps.SelectMany(app => app.Background.Items)).Select(item => item.File)
            .Where(file => BackdropText.WindowMarkParts(file) is not null).Distinct(StringComparer.OrdinalIgnoreCase);

    // A window picked in place of the one shown, once that has closed: kept where it was, with its fit and levels.
    internal bool ReplaceClosedWindow(string window)
    {
        if (!OwnBackground || Item is not { } shown || !BackdropText.IsWindowText(shown.File) || !Gone.Contains(shown.File)) return false;
        ChangeItem(item => item with { File = window.Trim() });
        return true;
    }

    // Every file chosen on this PC or a share, to look up whether it is still there.
    internal IEnumerable<string> Files =>
        Settings.Backgrounds.Everywhere.Items.Concat(Settings.Backgrounds.Apps.SelectMany(app => app.Background.Items)).Select(item => item.File)
            .Where(BackdropText.IsFileText).Distinct(StringComparer.OrdinalIgnoreCase);

    // Where a file picker starts: by the one shown, or else by any other, as backgrounds tend to be kept together.
    internal IEnumerable<string> Folders =>
        new[] { Choice, Settings.Backgrounds.Everywhere }.Concat(Settings.Backgrounds.Apps.Select(app => app.Background)).SelectMany(choice => choice.Items)
            .Select(item => item.File).Where(BackdropText.IsFileText)
            .Select(Path.GetDirectoryName).OfType<string>().Where(folder => folder.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);

    // Areas to keep: each app's areas go together.
    internal void RemoveKept(string program) => change(settings => settings.KeptAreas = settings.KeptAreas.Without([program]));

    internal void RemoveCovered(string program) => change(settings => settings.CoveredAreas = settings.CoveredAreas.Without([program]));
}
