using System.Reflection;
using WinScreen.Localization;
using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

/// <summary>
/// Enhanced hover chosen with real clicks on a view's menu, in an app of no known kind: the first time it asks, and the
/// answer is kept for every view of that app, the ones already open included.
/// </summary>
[Trait("Category", "Interactive")]
public sealed class HoverChoiceTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string Program = "WinScreen.TestTarget";

    [NativeHoverFact]
    public void Turning_it_on_asks_once_and_is_kept_for_every_view_of_the_app()
    {
        Assert.True(PipEnhancedHover.Supported, "Build the native x64 helper before this test.");
        string folder = Directory.CreateTempSubdirectory("winscreen-hoverchoice-").FullName, file = Path.Combine(folder, "settings.json");
        using var first = new TargetProcess(new Rectangle(120, 140, 420, 300));
        using var second = new TargetProcess(new Rectangle(120, 480, 420, 300));
        PipHoverPreferences before = PipHoverApps.Preferences;
        Exception? failure = null;
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                UiText.Initialize("en");
                var settings = new AppSettings
                {
                    WelcomeShown = true, Notifications = NotificationMode.Problems, ShowToolbar = false, Language = "en",
                    Hotkeys = CommandCatalog.All.ToDictionary(command => command, _ => ""),
                };
                using var app = new TrayApplication(new WindowController([], new ChangeJournal(Path.Combine(folder, "journal.json"))), settings, file,
                    startup: Setup.OwnStartup());
                PipWindow Open(nint window, Point at)
                {
                    typeof(TrayApplication).GetMethod("Run", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(app, [AppCommand.OpenPip, window]);
                    var views = (Dictionary<nint, PipWindow>)typeof(TrayApplication).GetField("_pips", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(app)!;
                    PipWindow view = views[window];
                    view.Location = at;
                    Assert.True(Desktop.WaitFor(() => view.KeepsUpdating, 10000, Application.DoEvents), view.StateDescription);
                    view.SetInteractive(true);
                    return view;
                }
                try
                {
                    PipWindow one = Open(first.Handle, new Point(900, 140)), two = Open(second.Handle, new Point(900, 520));
                    ToolStripMenuItem Options(PipWindow view) => view.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>()
                        .Single(item => item.Text == UiText.T("menu.picture.options"));
                    ToolStripMenuItem Item(PipWindow view) => Support.MenuWalk.Item(view.ContextMenuStrip!, UiText.T("menu.view.hover"));
                    Point home = Desktop.CursorPosition();
                    var driver = new Thread(() =>
                    {
                        void On(Action action) => one.Invoke(action);
                        bool Checked(PipWindow view) => one.Invoke(() => Item(view).Checked);
                        nint Question() => User32.FindWindow(null, UiText.T("menu.view.hover"));
                        void Click()
                        {
                            Rectangle row = one.Invoke(() =>
                            {
                                ContextMenuStrip menu = one.ContextMenuStrip!;
                                if (!menu.Visible) menu.Show(one, new Point(20, 20));
                                ToolStripMenuItem options = Options(one);
                                if (!options.DropDown.Visible) options.ShowDropDown();
                                return options.DropDown.RectangleToScreen(Item(one).Bounds);
                            });
                            Thread.Sleep(300);
                            Desktop.SlideMouse(new Point(row.Left + row.Width / 3, row.Top + row.Height / 2));
                            Thread.Sleep(200);
                            Desktop.MouseButton(true); Thread.Sleep(40); Desktop.MouseButton(false);
                        }
                        void Answer(params Keys[] keys)
                        {
                            Assert.True(Desktop.WaitFor(() => Question() != 0, 3000), "Nothing asked.");
                            Assert.True(Desktop.WaitFor(() => User32.GetForegroundWindow() == Question(), 2000), "The question isn't in front: " + Desktop.FrontDescription());
                            Assert.False(one.Invoke(() => one.ContextMenuStrip!.Visible), "The menu stayed open over the question.");
                            foreach (Keys key in keys) { Desktop.Press(key); Thread.Sleep(100); }
                            Assert.True(Desktop.WaitFor(() => Question() == 0, 3000), "The question stayed.");
                            Thread.Sleep(200);
                        }
                        PipHoverPreferences Saved() => AppSettings.Load(file).PipHover;
                        try
                        {
                            Thread.Sleep(500);
                            Assert.False(Checked(one));
                            Click();
                            Answer(Keys.Escape);
                            Assert.False(Checked(one), "Turned on by Cancel.");
                            Assert.False(File.Exists(file) && Saved().Programs.Contains(Program), "Cancel was remembered.");

                            Click();
                            Answer(Keys.Enter); // OK has the focus first.
                            Assert.True(Desktop.WaitFor(() => Checked(one), 2000), "Not turned on.");
                            Assert.True(Checked(two), "The app's other view didn't follow.");
                            Assert.Equal([Program], Saved().Programs);

                            // Off, with the menu left open as for its other check marks.
                            Click();
                            Assert.True(Desktop.WaitFor(() => !Checked(one), 2000), "Not turned off.");
                            Assert.True(one.Invoke(() => one.ContextMenuStrip!.Visible), "The menu closed.");
                            Assert.False(Checked(two));
                            Assert.Equal([Program], Saved().OffPrograms);

                            Click();
                            Assert.True(Desktop.WaitFor(() => Checked(one), 2000), "Not turned on again.");
                            Assert.Equal((nint)0, Question());
                            On(() => one.ContextMenuStrip!.Close());

                            // The helper really gets in, and a view opened from now on starts with it.
                            Point middle = new(one.Left + one.Width / 2, one.Top + one.Height / 2);
                            Desktop.SlideMouse(middle);
                            int nudge = 2;
                            Assert.True(Desktop.WaitFor(() => one.LiveInteraction?.HoverStatus.StartsWith("active") == true, 5000,
                                () => { Desktop.NudgeMouse(nudge, 0); nudge = -nudge; Thread.Sleep(60); }), one.LiveInteraction?.HoverStatus ?? "no visit: " + one.NoVisitBecause);
                            output.WriteLine(one.LiveInteraction!.HoverStatus);
                            Assert.True(PipEnhancedHover.StartsOn(second.Handle));
                        }
                        catch (Exception e) { failure = e; }
                        finally
                        {
                            Desktop.MouseButton(false);
                            if (Question() is var left && left != 0) Desktop.PostMessage(left, User32.WM_CLOSE, 0, 0);
                            Desktop.MoveMouse(home);
                        }
                    });
                    driver.Start();
                    while (driver.IsAlive) { Application.DoEvents(); Thread.Sleep(5); }
                }
                finally { app.ExitThread(); Application.DoEvents(); }
            });
        }
        finally
        {
            PipHoverApps.Preferences = before;
            Directory.Delete(folder, true);
        }
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }
}
