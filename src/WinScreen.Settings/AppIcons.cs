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
// a while later, when it is shown again. A name that got no answer at all (a reply lost) is asked for again soon.
internal static class AppIcons
{
    internal const double Size = 20;
    private const long AgainAfterMilliseconds = 15000;
    private const int MostTries = 3;
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(1), GiveUpAfter = TimeSpan.FromSeconds(10);

    private static readonly Dictionary<string, ImageSource> Known = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, ImageSource> StandIns = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, List<WeakReference<DependencyObject>>> Waiting = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, long> Asked = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<int, (double Size, HashSet<string> Names, HashSet<string> Silent)> Unanswered = [];
    private static readonly Dictionary<string, int> Tries = new(StringComparer.OrdinalIgnoreCase);
    // Each question's size, for a reply that comes after it was given up on.
    private static readonly Dictionary<int, double> SizeOf = [];
    private static readonly HashSet<DispatcherQueueTimer> Timers = [];
    private static readonly Dictionary<double, List<string>> ToAsk = [];
    // What each picture shows now: a reused list row may have been given another name meanwhile. Kept on the element:
    // its C# object may be collected and made anew while it is on screen.
    private static readonly DependencyProperty WantedProperty =
        DependencyProperty.RegisterAttached("Wanted", typeof(string), typeof(AppPicture), new PropertyMetadata(null));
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
        picture.SetValue(WantedProperty, "");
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
        picture.SetValue(WantedProperty, key);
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
        Queue(name, size);
    }

    private static void Queue(string name, double size)
    {
        Asked[Key(name, size)] = 0; // Asked, no answer yet.
        bool first = ToAsk.Count == 0;
        if (!ToAsk.TryGetValue(size, out List<string>? names)) ToAsk[size] = names = [];
        names.Add(name);
        if (first) _ui?.TryEnqueue(DispatcherQueuePriority.Low, Ask);
    }

    private static void Later(TimeSpan wait, Action then)
    {
        if (_ui is null) return;
        DispatcherQueueTimer timer = _ui.CreateTimer();
        timer.Interval = wait;
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Timers.Remove(timer);
            then();
        };
        Timers.Add(timer);
        timer.Start();
    }

    private static void Ask()
    {
        if (_session is null || ToAsk.Count == 0) return;
        double scale = App.Window is { } window ? NativeMethods.GetDpiForWindow(window.Handle) / 96.0 : 1;
        foreach ((double size, List<string> names) in ToAsk)
        {
            int id = ++_nextAsk;
            Unanswered[id] = (size, new HashSet<string>(names, StringComparer.OrdinalIgnoreCase), new HashSet<string>(names, StringComparer.OrdinalIgnoreCase));
            SizeOf[id] = size;
            _session.Send(new SettingsMessage(SettingsKind.IconsWanted, List: [.. names], Number: (int)Math.Round(size * Math.Max(1, scale)), Id: id));
            Later(GiveUpAfter, () => Answered(id));
        }
        ToAsk.Clear();
    }

    // The names of that question with no picture yet have none for now; one with no answer at all is asked for again.
    private static void Answered(int id)
    {
        if (!Unanswered.Remove(id, out var asked)) return;
        foreach (string name in asked.Names) Asked[Key(name, asked.Size)] = Environment.TickCount64;
        List<string> again = [];
        foreach (string name in asked.Silent)
        {
            string key = Key(name, asked.Size);
            int tries = Tries.GetValueOrDefault(key) + 1;
            if (tries >= MostTries || !Waiting.TryGetValue(key, out var waiting) || !waiting.Exists(one => one.TryGetTarget(out _))) continue;
            Tries[key] = tries;
            again.Add(name);
        }
        if (again.Count > 0) Later(RetryAfter, () => { foreach (string name in again) if (!Known.ContainsKey(Key(name, asked.Size))) Queue(name, asked.Size); });
    }

    // last: the names of that question with no picture yet have none; they may be asked for again later.
    internal static async void Took(IReadOnlyList<AppIcon> icons, int id, bool last)
    {
        if (!Unanswered.TryGetValue(id, out var asked)) asked = (SizeOf.GetValueOrDefault(id, Size), [], []);
        foreach (AppIcon icon in icons)
        {
            asked.Silent.Remove(icon.Name);
            if (!icon.StandIn) asked.Names.Remove(icon.Name);
        }
        if (last) Answered(id);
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
                    if (one.TryGetTarget(out DependencyObject? shown) && shown.GetValue(WantedProperty) as string == key) Set(shown, picture);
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
