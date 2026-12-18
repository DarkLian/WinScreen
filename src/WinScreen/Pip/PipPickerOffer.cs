using System.Drawing.Imaging;
using WinScreen.Link;
using WinScreen.Settings;
using WinScreen.Tray;
using WinScreen.Windows;
using static WinScreen.Localization.UiText;

namespace WinScreen.Pip;

// WinScreen's side of the Settings program's picker: what it lists, kept by row so a choice names only a row, and what
// each choice does, with the old PipSourcePicker's checks.
internal sealed class PipPickerOffer(Func<nint, bool> allowed, Func<nint, bool> throughHelper, Func<IReadOnlyList<PipSourceBookmark>> bookmarks)
    : IPickerOwner
{
    private const int IconSize = 32;
    private readonly Dictionary<int, object> _rows = [];
    // A display's size as listed, for its exact area.
    private readonly Dictionary<int, Size> _listed = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> _icons = new(StringComparer.OrdinalIgnoreCase);
    private int _next;

    public required Action<nint> OpenWindow { get; init; }
    public required Action<string> OpenDisplay { get; init; }
    public required Action<string> SelectRegion { get; init; }
    public required Action<string, Rectangle> OpenRegion { get; init; }
    public required Action<PipSourceBookmark, bool> OpenBookmark { get; init; }
    public required Action<string> Forget { get; init; }

    // Windows only, chosen for this rather than for a view.
    public string? Title { get; init; }

    private bool Helped(PipChoice choice) => choice is { Window: not 0, Device: null } && throughHelper(choice.Window);

    // Numbers never come back: a choice from a list shown before this one names nothing.
    public PickerContent Sources()
    {
        _rows.Clear();
        _listed.Clear();
        PickerRow Row(object source, int width = 0, int height = 0)
        {
            int row = ++_next;
            _rows[row] = source;
            if (width > 0) _listed[row] = new Size(width, height);
            var shown = new PipSourceRow(source);
            return new PickerRow(row, shown.Name, shown.Detail, width, height);
        }
        PickerRow[] windows = [.. PipSourceList.Windows(allowed).Select(choice => Row(choice))];
        if (Title is not null) return new PickerContent(windows, [], [], Title);
        PickerRow[] displays = [.. PipSourceList.Screens().Select(choice =>
        {
            Screen? screen = Screen.AllScreens.FirstOrDefault(screen => screen.DeviceName == choice.Device);
            return Row(choice, screen?.Bounds.Width ?? 0, screen?.Bounds.Height ?? 0);
        })];
        PickerRow[] saved = [.. bookmarks().Select(bookmark => Row(bookmark))];
        return new PickerContent(windows, displays, saved);
    }

    public Func<IReadOnlyList<PickerIcon>> Icons()
    {
        (int Row, PipChoice Choice)[] windows = [.. _rows.Where(pair => pair.Value is PipChoice { Window: not 0 })
            .Select(pair => (pair.Key, (PipChoice)pair.Value))];
        return () =>
        {
            var icons = new List<PickerIcon>();
            foreach ((int row, PipChoice choice) in windows)
                if (_icons.GetOrAdd(choice.Program, _ => Png(choice.Window)) is { } png)
                    icons.Add(new PickerIcon(row, png));
            return icons;
        };
    }

    private static string? Png(nint window)
    {
        using Image? picture = PipSourceRows.ProgramIcon(window, IconSize);
        if (picture is null) return null;
        using var stream = new MemoryStream();
        picture.Save(stream, ImageFormat.Png);
        return Convert.ToBase64String(stream.ToArray());
    }

    // Listed, a window is only observed; chosen, it is still the one listed and is marked, as the old picker did when a
    // row was selected. The administrator helper marks the windows it opens.
    private PipChoice? Confirmed(int row, PipChoice choice)
    {
        if (choice.Device is not null || Helped(choice)) return choice;
        if (choice.Identity?.IsSameWindow() != true) return null;
        try
        {
            var marked = choice with { Identity = WindowIdentity.Capture(choice.Window) };
            _rows[row] = marked;
            return marked;
        }
        catch (WindowOperationException) { return null; }
    }

    public string? Check(PickerChoice choice)
    {
        string gone = T("errors.window.targetUnavailable");
        if (!_rows.TryGetValue(choice.Row, out object? source)) return gone;
        if (source is PipSourceBookmark) return choice.How == PickerHow.Open ? null : gone;
        var picked = (PipChoice)source;
        if (choice.How != PickerHow.Open && picked.Device is null) return gone;
        if (Confirmed(choice.Row, picked) is not { } confirmed || !PipSourcePreview.StillValid(confirmed, allowed, Helped(confirmed))) return gone;
        if (choice.How == PickerHow.Area && (choice.Area is not [_, _, > 0, > 0] ||
            new ScreenPipSource(picked.Device!, null).Screen.Bounds.Size != _listed.GetValueOrDefault(choice.Row)))
            return gone;
        return null;
    }

    // After Check, and once the picker was told to close.
    public void Run(PickerChoice choice)
    {
        switch (_rows.GetValueOrDefault(choice.Row))
        {
            case PipSourceBookmark bookmark:
                OpenBookmark(bookmark, false);
                break;
            case PipChoice { Device: { } device } when choice.How == PickerHow.Region:
                SelectRegion(device);
                break;
            case PipChoice { Device: { } device } when choice.How == PickerHow.Area && choice.Area is [var left, var top, var width, var height]:
                Rectangle display = new ScreenPipSource(device, null).Screen.Bounds;
                Rectangle region = Rectangle.Intersect(new Rectangle(left, top, width, height), new Rectangle(Point.Empty, display.Size));
                if (region.Width > 0 && region.Height > 0) OpenRegion(device, region);
                break;
            case PipChoice { Device: { } device }:
                OpenDisplay(device);
                break;
            case PipChoice window:
                OpenWindow(window.Window);
                break;
        }
    }

    public bool Minimized(int row) => _rows.GetValueOrDefault(row) is PipChoice { Device: null } window && Native.User32.IsIconic(window.Window);

    public string? Preview(int row, bool restore = false)
    {
        switch (_rows.GetValueOrDefault(row))
        {
            case PipSourceBookmark bookmark:
                OpenBookmark(bookmark, true);
                return null;
            case PipChoice listed:
                return Confirmed(row, listed) is { } choice && PipSourcePreview.StillValid(choice, allowed, Helped(choice))
                    ? PipSourcePreview.Show(null, choice, Helped(choice), restore)
                    : T("errors.window.targetUnavailable");
            default:
                return T("errors.window.targetUnavailable");
        }
    }

    public void Remove(int row)
    {
        if (_rows.GetValueOrDefault(row) is PipSourceBookmark bookmark) Forget(bookmark.Name);
    }
}
