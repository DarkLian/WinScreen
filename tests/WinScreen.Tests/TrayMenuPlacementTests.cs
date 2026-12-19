using System.Reflection;
using System.Runtime.InteropServices;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

// Owner, 19 Dec: the first time the tray menu opened after WinScreen started, it stood well above the pointer; after
// that it opened where it should. Opened as a right-click on the icon does, its corner should be at the pointer.
[Trait("Category", "RealWindows")]
public sealed class TrayMenuPlacementTests
{
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, uint data, nint extra);
    [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(ref IconId id, out Native.Rect rect);
    [StructLayout(LayoutKind.Sequential)] private struct IconId { public int Size; public nint Window; public uint Id; public Guid Item; }

    private static void Pump(int milliseconds)
    {
        long end = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < end) { Application.DoEvents(); Thread.Sleep(5); }
    }

    // A last window in another process: filling the menu asks it for its icon, and while the menu waited for the answer
    // Windows showed it, before it had its size.
    private static void WithApp(Action<NotifyIcon, ContextMenuStrip> test) => WithApp((tray, menu, _) => test(tray, menu));

    private static void WithApp(Action<NotifyIcon, ContextMenuStrip, nint> test)
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-traymenu-").FullName;
        using var target = new TargetProcess(new Rectangle(300, 220, 420, 300), "C86432");
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                Desktop.GainForegroundRights();
                Desktop.Activate(target.Handle);
                var settings = new AppSettings { WelcomeShown = true, Notifications = NotificationMode.Problems, ShowToolbar = false };
                using var app = new TrayApplication(new WindowController([]), settings, Path.Combine(folder, "settings.json"), startup: Setup.OwnStartup());
                try
                {
                    var tray = (NotifyIcon)typeof(TrayApplication).GetField("_tray", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(app)!;
                    Owners.AddOrUpdate(tray, app);
                    Pump(1500);
                    test(tray, tray.ContextMenuStrip!, target.Handle);
                }
                finally { app.ExitThread(); }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    private static bool AtPointer(Rectangle shown, Point pointer) =>
        Math.Abs(shown.Bottom - pointer.Y) <= 2 && Math.Abs(shown.Right - pointer.X) <= 2;

    // Owner, 20 Dec 2026: what people open the tray menu for stays on top; putting things back for every window goes
    // under All windows, always all there, and the app's own help under Help, as in a view's menu.
    [Fact]
    public void The_tray_menu_keeps_its_main_rows_and_groups_the_rest()
    {
        WithApp((tray, menu, target) =>
        {
            MethodInfo show = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic)!;
            show.Invoke(tray, null);
            Pump(400);
            try
            {
                string T(string key) => Localization.UiText.T(key);
                string[] top = [.. menu.Items.OfType<ToolStripMenuItem>().Where(item => item.Available).Select(item => item.Text!)];
                // Owner, 20 Dec 2026: Open views right below New view, the last window with no heading (none when
                // there is none), and the screen's own two under All windows.
                string[] main = [T("menu.tray.newView"), T("tray.openViews"), T("tray.allWindows"), T("settings.title"), T("menu.help"), T("app.exit")];
                Assert.Equal(main, top.Where(main.Contains));
                Assert.Equal(main.Length + 1, top.Length); // The window last in front, the target here.
                Assert.Equal(WindowInfo.Title(target), top[2]);
                Assert.DoesNotContain(menu.Items.OfType<ToolStripLabel>(), item => item.Available);
                ToolStripItem[] shown = [.. menu.Items.Cast<ToolStripItem>().Where(item => item.Available)];
                for (int index = 1; index < shown.Length; index++)
                    Assert.False(shown[index] is ToolStripSeparator && shown[index - 1] is ToolStripSeparator, "Two lines in a row.");

                ToolStripMenuItem Group(string key) => menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == T(key));
                Assert.Equal([T("pip.views.empty")], Group("tray.openViews").DropDownItems.OfType<ToolStripMenuItem>()
                    .Where(item => item.Available && item.Text != T("pip.bookmarks.title")).Select(item => item.Text));
                ToolStripMenuItem all = Group("tray.allWindows");
                Assert.Equal([CommandCatalog.Name(AppCommand.PrivacyScreen), CommandCatalog.Name(AppCommand.CoverScreen), T("window.restoreAll"),
                        .. CommandCatalog.Everywhere.Select(CommandCatalog.Name)],
                    all.DropDownItems.OfType<ToolStripMenuItem>().Where(item => item.Available).Select(item => item.Text));
                // Nothing to put back here: every row still shows, greyed where it has nothing to do.
                Assert.False(all.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == CommandCatalog.Name(AppCommand.UnpinEverywhere)).Enabled);
                Assert.Equal([T("app.saveDiagnostics"), T("app.about")],
                    Group("menu.help").DropDownItems.OfType<ToolStripMenuItem>().Where(item => item.Available && item.Text != T("updates.check")).Select(item => item.Text));
            }
            finally { menu.Close(); }
        });
    }

    // Owner, 20 Dec 2026: "Last result" with the whole message in it widened the menu. Now Warning, only after a
    // warning, and the message only when it is clicked.
    [Fact]
    public void Warning_shows_only_after_a_warning_and_keeps_the_menu_narrow()
    {
        WithApp((tray, menu, _) =>
        {
            string T(string key) => Localization.UiText.T(key);
            MethodInfo show = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic)!;
            object app = Owners.TryGetValue(tray, out object? owner) ? owner : throw new InvalidOperationException();
            ToolStripMenuItem? Warning() => menu.Items.OfType<ToolStripMenuItem>().SingleOrDefault(item => item.Available && item.Text == T("tray.warning"));
            int Open() { show.Invoke(tray, null); Pump(400); return menu.Width; }
            void Close() { menu.Close(); Pump(150); }

            int narrow = Open();
            Assert.Null(Warning());
            Close();
            Invoke(app, "Confirm", "Window blurred", "Notes");
            Open();
            Assert.Null(Warning()); // Something that worked isn't a warning.
            Close();
            string longText = string.Concat(Enumerable.Repeat("A long reason why it couldn't be done. ", 8));
            Invoke(app, "Alert", "Couldn't do it", longText, ToolTipIcon.Warning);
            int width = Open();
            try
            {
                Assert.NotNull(Warning());
                Assert.True(width <= narrow + 2, $"The menu widened from {narrow} to {width} px.");
            }
            finally { Close(); }
        });
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NotifyIcon, object> Owners = [];

    private static void Invoke(object app, string name, params object[] arguments) =>
        typeof(TrayApplication).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(method => method.Name == name && method.GetParameters().Length == (name == "Alert" ? 3 : 2)).Invoke(app, arguments);

    [Fact]
    public void The_tray_menu_opens_at_the_pointer_the_first_time_and_after()
    {
        WithApp((tray, menu) =>
        {
            MethodInfo show = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Rectangle area = Screen.PrimaryScreen!.WorkingArea;
            var pointer = new Point(area.Right - 240, area.Bottom - 70);
            var seen = new List<string>();
            var placed = new List<bool>();
            for (int time = 1; time <= 3; time++)
            {
                Cursor.Position = pointer;
                Pump(100);
                Size before = menu.Size;
                show.Invoke(tray, null); // As the icon does when the right button is let go.
                Pump(400);
                Rectangle shown = menu.Bounds;
                seen.Add($"open {time}: {shown} for the pointer at {pointer}, its size before {before}");
                menu.Close();
                Pump(300);
                placed.Add(AtPointer(shown, pointer));
            }
            Assert.True(placed.All(at => at), string.Join("; ", seen));
        });
    }

    private static Rectangle? IconRect(NotifyIcon tray)
    {
        var window = (NativeWindow)typeof(NotifyIcon).GetField("_window", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tray)!;
        uint id = Convert.ToUInt32(typeof(NotifyIcon).GetField("_id", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tray)!);
        var identifier = new IconId { Size = Marshal.SizeOf<IconId>(), Window = window.Handle, Id = id };
        return Shell_NotifyIconGetRect(ref identifier, out Native.Rect r) == 0 ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : null;
    }

    private static Point Middle(Rectangle r) => new(r.Left + r.Width / 2, r.Top + r.Height / 2);

    private static void LeftClick(Point at)
    {
        Cursor.Position = at;
        Pump(300);
        mouse_event(2, 0, 0, 0, 0); Pump(80); mouse_event(4, 0, 0, 0, 0);
    }

    /// <summary>
    /// A real right-click on the icon, in the hidden icons if Windows put it there, as the owner opens the menu. The
    /// one above, which calls the icon's own code, didn't find it: there the menu wasn't filled as the click came.
    /// </summary>
    [Fact]
    public void A_right_click_on_the_icon_opens_the_menu_at_the_pointer_the_first_time_and_after()
    {
        WithApp((tray, menu) =>
        {
            var seen = new List<string>();
            var placed = new List<bool>();
            for (int time = 1; time <= 2; time++)
            {
                Rectangle icon = IconRect(tray) ?? throw new InvalidOperationException("Windows gave no place for the icon.");
                // The button that shows the hidden icons stands in for one among them.
                Rectangle shelf = icon;
                bool hidden = icon.Top >= Screen.PrimaryScreen!.WorkingArea.Bottom && icon.Width < 36;
                if (hidden)
                {
                    LeftClick(Middle(shelf));
                    Pump(900);
                    icon = IconRect(tray) ?? throw new InvalidOperationException("The icon wasn't among the hidden icons.");
                }
                Point pointer = Middle(icon);
                Cursor.Position = pointer;
                Pump(500);
                mouse_event(8, 0, 0, 0, 0); Pump(80); mouse_event(16, 0, 0, 0, 0);
                Assert.True(Desktop.WaitFor(() => menu.Visible, 2000, Application.DoEvents), $"Open {time}: no menu.");
                Pump(500);
                Rectangle shown = menu.Bounds;
                seen.Add($"open {time}: {shown} for the pointer at {pointer}{(hidden ? " in the hidden icons" : "")}");
                placed.Add(AtPointer(shown, pointer));
                menu.Close();
                Pump(300);
                if (hidden && IconRect(tray) is { } still && still != shelf)
                {
                    LeftClick(Middle(shelf));
                    Assert.True(Desktop.WaitFor(() => IconRect(tray) == shelf, 2000, Application.DoEvents), "The hidden icons stayed open.");
                }
                Pump(600);
            }
            Assert.True(placed.All(at => at), string.Join("; ", seen));
        });
    }
}
