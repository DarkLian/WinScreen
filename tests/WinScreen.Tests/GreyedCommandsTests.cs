using System.Reflection;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

// Owner, 20 Dec 2026: Effect settings needs Glass or Dark mode on, yet it wasn't greyed without them; Pause background
// the same. Each greyed item is one its command would refuse or do nothing for; one that is on stays usable, to turn
// it off.
[Trait("Category", "RealWindows")]
public sealed class GreyedCommandsTests
{
    private static void Pump(int milliseconds)
    {
        long end = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < end) { Application.DoEvents(); Thread.Sleep(5); }
    }

    private static readonly MethodInfo RunMethod = typeof(TrayApplication).GetMethod("Run", BindingFlags.Instance | BindingFlags.NonPublic,
        [typeof(AppCommand), typeof(nint)])!;

    [Fact]
    public void The_window_menu_greys_what_its_command_would_refuse_and_offers_it_again_once_it_can()
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-greyed-").FullName;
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
                    ContextMenuStrip menu = tray.ContextMenuStrip!;
                    MethodInfo show = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    Pump(1500);
                    void Run(AppCommand command)
                    {
                        RunMethod.Invoke(app, [command, target.Handle]);
                        Pump(600);
                    }
                    // Read from the tray menu's last window, filled again each time the menu opens.
                    Dictionary<AppCommand, ToolStripMenuItem> Open()
                    {
                        Desktop.Activate(target.Handle);
                        Pump(300);
                        show.Invoke(tray, null);
                        Pump(300);
                        try
                        {
                            ToolStripMenuItem window = menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Available && item.Text == WindowInfo.Title(target.Handle));
                            return MenuWalk.All(window.DropDownItems).OfType<ToolStripMenuItem>().Where(item => item.Tag is AppCommand)
                                .GroupBy(item => (AppCommand)item.Tag!).ToDictionary(group => group.Key, group => group.First());
                        }
                        finally { menu.Close(); }
                    }

                    // With no title bar or borders there is nothing to roll up or take away; it can still fill a display.
                    Dictionary<AppCommand, ToolStripMenuItem> items = Open();
                    Assert.False(items[AppCommand.ToggleRollUp].Enabled, "Roll up offered on a window with no title bar.");
                    Assert.False(items[AppCommand.ToggleBorderless].Enabled, "Borderless offered on a window with no frame.");
                    Assert.True(items[AppCommand.ToggleBorderlessFill].Enabled);
                    target.UseFrame();

                    items = Open();
                    Assert.False(items[AppCommand.GlassLevels].Enabled, "Effect settings without Glass or Dark mode.");
                    Assert.False(items[AppCommand.PauseBackground].Enabled, "Pause background with no background.");
                    Assert.False(items[AppCommand.RestorePlacement].Enabled, "Restore position with nothing to go back to.");
                    foreach (AppCommand usable in new[] { AppCommand.ToggleDark, AppCommand.ToggleCrop, AppCommand.ToggleRollUp, AppCommand.ToggleBorderless,
                                 AppCommand.KeepAreas, AppCommand.AlignTopLeft, AppCommand.RestoreWindow })
                        if (items.TryGetValue(usable, out ToolStripMenuItem? item)) Assert.True(item.Enabled, $"{usable} greyed on a plain window.");

                    // Pressed from its key all the same, it still says why.
                    Run(AppCommand.GlassLevels);
                    Assert.Contains(Localization.UiText.T("errors.effects.glassFirst"),
                        (string?)typeof(TrayApplication).GetField("_lastStatus", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(app) ?? "");

                    Run(AppCommand.ToggleDark);
                    items = Open();
                    Assert.True(items[AppCommand.ToggleDark].Checked, "Dark mode didn't come on.");
                    Assert.True(items[AppCommand.GlassLevels].Enabled, "Effect settings greyed with Dark mode on.");
                    Assert.False(items[AppCommand.PauseBackground].Enabled, "Pause background under Dark mode, which has no background.");
                    Run(AppCommand.ToggleDark);
                    Assert.False(Open()[AppCommand.GlassLevels].Enabled, "Effect settings still offered once Dark mode was off.");

                    // Borderless and crop or roll up don't go together; Borderless itself stays usable, to take it back.
                    Run(AppCommand.ToggleBorderless);
                    items = Open();
                    Assert.True(items[AppCommand.ToggleBorderless].Checked, "Not borderless.");
                    Assert.True(items[AppCommand.ToggleBorderless].Enabled);
                    Assert.False(items[AppCommand.ToggleCrop].Enabled, "Crop offered on a borderless window, which it refuses.");
                    Assert.False(items[AppCommand.ToggleRollUp].Enabled, "Roll up offered on a borderless window, which it refuses.");
                    Run(AppCommand.ToggleBorderless);
                    items = Open();
                    Assert.True(items[AppCommand.ToggleCrop].Enabled && items[AppCommand.ToggleRollUp].Enabled, "Still greyed with the frame back.");

                    Run(AppCommand.AlignTopLeft);
                    Assert.True(Open()[AppCommand.RestorePlacement].Enabled, "Restore position greyed after a move.");
                }
                finally { app.ExitThread(); }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_toolbar_greys_its_buttons_as_the_menu_does()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            bool canOpen = false;
            using var bar = new WindowToolbar(_ => true, (_, _) => false, (_, _) => { })
                { CanRun = (command, _) => command != AppCommand.GlassLevels || canOpen };
            bar.Configure(new ToolbarPreferences());
            var buttons = (Dictionary<AppCommand, Button>)typeof(WindowToolbar).GetField("_buttons", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(bar)!;
            MethodInfo showStates = typeof(WindowToolbar).GetMethod("ShowStates", BindingFlags.Instance | BindingFlags.NonPublic)!;
            showStates.Invoke(bar, null);
            Assert.False(buttons[AppCommand.GlassLevels].Enabled);
            Assert.True(buttons[AppCommand.ToggleGlass].Enabled);
            canOpen = true;
            showStates.Invoke(bar, null);
            Assert.True(buttons[AppCommand.GlassLevels].Enabled);
        });
    }
}
