using System.Reflection;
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
    private static void Pump(int milliseconds)
    {
        long end = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < end) { Application.DoEvents(); Thread.Sleep(10); }
    }

    [Fact]
    public void The_tray_menu_opens_at_the_pointer_the_first_time_and_after()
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
                    MethodInfo show = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    MethodInfo down = typeof(NotifyIcon).GetMethod("OnMouseDown", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    ContextMenuStrip menu = tray.ContextMenuStrip!;
                    Rectangle area = Screen.PrimaryScreen!.WorkingArea;
                    var pointer = new Point(area.Right - 240, area.Bottom - 70);
                    Pump(1500);
                    var seen = new List<string>();
                    var placed = new List<bool>();
                    for (int time = 1; time <= 3; time++)
                    {
                        Cursor.Position = pointer;
                        Pump(100);
                        // As Windows tells the icon: the button down, then up, which shows the menu.
                        down.Invoke(tray, [new MouseEventArgs(MouseButtons.Right, 1, pointer.X, pointer.Y, 0)]);
                        Size before = menu.Size;
                        show.Invoke(tray, null);
                        Pump(400);
                        Rectangle shown = menu.Bounds;
                        seen.Add($"open {time}: {shown} for the pointer at {pointer}, its size before {before}");
                        menu.Close();
                        Pump(300);
                        placed.Add(Math.Abs(shown.Bottom - pointer.Y) <= 2 && Math.Abs(shown.Right - pointer.X) <= 2);
                    }
                    Assert.True(placed.All(at => at), string.Join("; ", seen));
                }
                finally { app.ExitThread(); }
            });
        }
        finally { Directory.Delete(folder, true); }
    }
}
