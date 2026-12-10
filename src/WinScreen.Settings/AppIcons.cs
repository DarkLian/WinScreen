using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using WinScreen.Link;
using WinScreen.Settings;

namespace WinScreen.SettingsApp;

// The pictures beside apps and commands, as the old Settings showed them. WinScreen draws them (AppIcon): the names of
// one moment are asked for together, and every picture waiting for one gets it when it comes. A name WinScreen had
// nothing for (an app not running and not found) is asked for again a while later, when it is shown again.
internal static class AppIcons
{
    internal const double Size = 20;
    private const long AgainAfterMilliseconds = 15000;

    private static readonly Dictionary<string, ImageSource> Known = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, List<WeakReference<Image>>> Waiting = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, long> Asked = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<int, HashSet<string>> Unanswered = [];
    private static readonly List<string> ToAsk = [];
    private static SettingsSession? _session;
    private static DispatcherQueue? _ui;
    private static int _nextAsk;

    internal static void Start(SettingsSession session, DispatcherQueue ui) => (_session, _ui) = (session, ui);

    internal static Image For(string? name)
    {
        var picture = new Image { Width = Size, Height = Size, VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center };
        if (!string.IsNullOrEmpty(name)) Show(name, picture);
        return picture;
    }

    internal static Image For(AppCommand command) => For(AppIcon.Command(command));

    private static void Show(string name, Image picture)
    {
        if (Known.TryGetValue(name, out ImageSource? known))
        {
            picture.Source = known;
            return;
        }
        if (!Waiting.TryGetValue(name, out List<WeakReference<Image>>? waiting)) Waiting[name] = waiting = [];
        waiting.RemoveAll(one => !one.TryGetTarget(out _));
        waiting.Add(new WeakReference<Image>(picture));
        if (_session is null || _ui is null) return;
        if (Asked.TryGetValue(name, out long when) && (when == 0 || Environment.TickCount64 - when < AgainAfterMilliseconds)) return;
        Asked[name] = 0; // Asked, no answer yet.
        ToAsk.Add(name);
        if (ToAsk.Count == 1) _ui.TryEnqueue(DispatcherQueuePriority.Low, Ask);
    }

    private static void Ask()
    {
        if (_session is null || ToAsk.Count == 0) return;
        double scale = App.Window is { } window ? NativeMethods.GetDpiForWindow(window.Handle) / 96.0 : 1;
        int id = ++_nextAsk;
        Unanswered[id] = new HashSet<string>(ToAsk, StringComparer.OrdinalIgnoreCase);
        _session.Send(new SettingsMessage(SettingsKind.IconsWanted, List: [.. ToAsk], Number: (int)Math.Round(Size * Math.Max(1, scale)), Id: id));
        ToAsk.Clear();
    }

    // last: the names of that question with no picture yet have none; they may be asked for again later.
    internal static async void Took(IReadOnlyList<AppIcon> icons, int id, bool last)
    {
        Unanswered.TryGetValue(id, out HashSet<string>? open);
        foreach (AppIcon icon in icons) open?.Remove(icon.Name);
        if (last && open is not null)
        {
            Unanswered.Remove(id);
            foreach (string name in open) Asked[name] = Environment.TickCount64;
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
                Known[icon.Name] = picture;
                if (!Waiting.Remove(icon.Name, out List<WeakReference<Image>>? waiting)) continue;
                foreach (WeakReference<Image> one in waiting)
                    if (one.TryGetTarget(out Image? shown)) shown.Source = picture;
            }
            catch (Exception failure) when (failure is FormatException or System.Runtime.InteropServices.COMException)
            {
                Diagnostics.Log.Swallowed(failure);
            }
        }
    }
}
