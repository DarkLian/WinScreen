using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using WinScreen.Link;
using WinScreen.Settings;

namespace WinScreen.SettingsApp;

// The pictures beside apps and commands, as the old Settings showed them. WinScreen draws them (AppIcon): the names of
// one moment are asked for together, at the size they are shown, and every picture waiting for one gets it when it
// comes. A name WinScreen had nothing for (an app not running and not found) shows a stand-in and is asked for again
// a while later, when it is shown again.
internal static class AppIcons
{
    internal const double Size = 20;
    private const long AgainAfterMilliseconds = 15000;

    private static readonly Dictionary<string, ImageSource> Known = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, ImageSource> StandIns = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, List<WeakReference<DependencyObject>>> Waiting = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, long> Asked = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<int, (double Size, HashSet<string> Names)> Unanswered = [];
    private static readonly Dictionary<double, List<string>> ToAsk = [];
    // What each picture shows now: a reused list row may have been given another name meanwhile.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DependencyObject, string> Wanted = [];
    private static SettingsSession? _session;
    private static DispatcherQueue? _ui;
    private static int _nextAsk;

    internal static void Start(SettingsSession session, DispatcherQueue ui) => (_session, _ui) = (session, ui);

    internal static Image For(string? name)
    {
        var picture = new Image { Width = Size, Height = Size, VerticalAlignment = VerticalAlignment.Center };
        if (!string.IsNullOrEmpty(name)) Show(name, Size, picture);
        return picture;
    }

    internal static Image For(AppCommand command) => For(AppIcon.Command(command));

    // For the list at the side: the glyph as WinScreen's menus colour it.
    internal static ImageIcon Glyph(string glyph, double size)
    {
        var picture = new ImageIcon { Width = size, Height = size };
        Show(AppIcon.Glyph(glyph[0]), size, picture);
        return picture;
    }

    // A picture in a list whose rows are reused: the one it showed before goes.
    internal static void Show(string? name, Image picture)
    {
        picture.Source = null;
        Wanted.AddOrUpdate(picture, "");
        if (!string.IsNullOrEmpty(name)) Show(name, Size, picture);
    }

    private static string Key(string name, double size) => size == Size ? name : size + "|" + name;

    private static void Set(DependencyObject picture, ImageSource source)
    {
        if (picture is Image image) image.Source = source;
        else if (picture is ImageIcon icon) icon.Source = source;
    }

    private static void Show(string name, double size, DependencyObject picture)
    {
        string key = Key(name, size);
        Wanted.AddOrUpdate(picture, key);
        if (Known.TryGetValue(key, out ImageSource? known))
        {
            Set(picture, known);
            return;
        }
        if (StandIns.TryGetValue(key, out ImageSource? standIn)) Set(picture, standIn);
        if (!Waiting.TryGetValue(key, out List<WeakReference<DependencyObject>>? waiting)) Waiting[key] = waiting = [];
        waiting.RemoveAll(one => !one.TryGetTarget(out _));
        waiting.Add(new WeakReference<DependencyObject>(picture));
        if (_session is null || _ui is null) return;
        if (Asked.TryGetValue(key, out long when) && (when == 0 || Environment.TickCount64 - when < AgainAfterMilliseconds)) return;
        Asked[key] = 0; // Asked, no answer yet.
        bool first = ToAsk.Count == 0;
        if (!ToAsk.TryGetValue(size, out List<string>? names)) ToAsk[size] = names = [];
        names.Add(name);
        if (first) _ui.TryEnqueue(DispatcherQueuePriority.Low, Ask);
    }

    private static void Ask()
    {
        if (_session is null || ToAsk.Count == 0) return;
        double scale = App.Window is { } window ? NativeMethods.GetDpiForWindow(window.Handle) / 96.0 : 1;
        foreach ((double size, List<string> names) in ToAsk)
        {
            int id = ++_nextAsk;
            Unanswered[id] = (size, new HashSet<string>(names, StringComparer.OrdinalIgnoreCase));
            _session.Send(new SettingsMessage(SettingsKind.IconsWanted, List: [.. names], Number: (int)Math.Round(size * Math.Max(1, scale)), Id: id));
        }
        ToAsk.Clear();
    }

    // last: the names of that question with no picture yet have none; they may be asked for again later.
    internal static async void Took(IReadOnlyList<AppIcon> icons, int id, bool last)
    {
        if (!Unanswered.TryGetValue(id, out (double Size, HashSet<string> Names) asked)) asked = (Size, []);
        foreach (AppIcon icon in icons)
            if (!icon.StandIn) asked.Names.Remove(icon.Name);
        if (last)
        {
            Unanswered.Remove(id);
            foreach (string name in asked.Names) Asked[Key(name, asked.Size)] = Environment.TickCount64;
        }
        foreach (AppIcon icon in icons)
        {
            try
            {
                var picture = new BitmapImage();
                using var stream = new InMemoryRandomAccessStream();
                await stream.WriteAsync(Convert.FromBase64String(icon.Png).AsBuffer());
                stream.Seek(0);
                await picture.SetSourceAsync(stream);
                string key = Key(icon.Name, asked.Size);
                // A stand-in shows while the app's own is waited for: its pictures keep waiting.
                if (icon.StandIn) StandIns[key] = picture;
                else Known[key] = picture;
                if (!Waiting.TryGetValue(key, out List<WeakReference<DependencyObject>>? waiting)) continue;
                if (!icon.StandIn) Waiting.Remove(key);
                foreach (WeakReference<DependencyObject> one in waiting)
                    if (one.TryGetTarget(out DependencyObject? shown) && Wanted.TryGetValue(shown, out string? wanted) && wanted == key) Set(shown, picture);
            }
            catch (Exception failure) when (failure is FormatException or System.Runtime.InteropServices.COMException)
            {
                Diagnostics.Log.Swallowed(failure);
            }
        }
    }
}

// Program="{Binding}" on an Image in a template: the app's picture, for lists of names such as a name box's suggestions.
public static partial class AppPicture
{
    public static readonly DependencyProperty ProgramProperty = DependencyProperty.RegisterAttached(
        "Program", typeof(string), typeof(AppPicture), new PropertyMetadata(null, (shown, change) =>
        {
            if (shown is Image picture) AppIcons.Show(change.NewValue as string, picture);
        }));

    public static string? GetProgram(DependencyObject shown) => (string?)shown.GetValue(ProgramProperty);

    public static void SetProgram(DependencyObject shown, string? value) => shown.SetValue(ProgramProperty, value);
}
