using System.Reflection;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

// A window view and its window have one look (owner, 18 Dec 2026): the window shows it while on screen, the view
// always, and a window its view keeps hidden gets it back when shown. Dark and Glass asked for on either one act on
// both; the window's own levels go with it.
[Trait("Category", "RealWindows")]
public sealed class ViewSharedLookTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static void OnUiThread(Action<Action<int>> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test(ms =>
                {
                    long end = Environment.TickCount64 + ms;
                    while (Environment.TickCount64 < end) { Application.DoEvents(); Thread.Sleep(5); }
                });
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private sealed class App(TrayApplication app, Action<int> pump)
    {
        private static readonly MethodInfo RunMethod = typeof(TrayApplication).GetMethod("Run", BindingFlags.Instance | BindingFlags.NonPublic)!;

        public void Run(AppCommand command, nint window)
        {
            RunMethod.Invoke(app, [command, window]);
            pump(400);
        }

        public PipWindow View(nint window) => Field<Dictionary<nint, PipWindow>>(app, "_pips")[window];

        public bool HasView(nint window) => Field<Dictionary<nint, PipWindow>>(app, "_pips").ContainsKey(window);

        public Glass.ContentEffects Content => Field<Glass.ContentEffects>(app, "_content");

        public bool Dark(nint window) => Content.Has(window, Glass.ContentLook.Dark);

        public bool Glassy(nint window) => Content.Has(window, Glass.ContentLook.Glass);

        public bool On(AppCommand command, nint window) => Field<CommandTable>(app, "_commands").IsOn(command, window);
    }

    private static void With(Action<App, TargetProcess, Action<int>> test)
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-sharedlook-").FullName;
        using var target = new TargetProcess(new Rectangle(260, 220, 460, 320), "E8E8E8,1E64C8", "Shared look");
        try
        {
            OnUiThread(pump =>
            {
                var controller = new WindowController([], new ChangeJournal(Path.Combine(folder, "journal.json")));
                var settings = new AppSettings
                {
                    Notifications = NotificationMode.Problems, WelcomeShown = true,
                    Effects = new EffectPreferences { LayeredGlass = true },
                    PipViews = new PipViewPreferences { KeepHiddenOnNewViews = true },
                };
                using var tray = new TrayApplication(controller, settings, Path.Combine(folder, "settings.json"), startup: Setup.OwnStartup());
                try { test(new App(tray, pump), target, pump); }
                finally { tray.ExitThread(); pump(300); }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    private static PipWindow OpenView(App app, nint window, Action<int> pump)
    {
        app.Run(AppCommand.OpenPip, window);
        PipWindow view = app.View(window);
        bool captures = Environment.OSVersion.Version.Build >= 22000;
        Assert.True(Desktop.WaitFor(() => view.KeepsUpdating && (view.CanTurn || !captures), 15000, () => pump(20)), view.DiagnosticSnapshot);
        return view;
    }

    [WgcFact]
    public void Dark_goes_from_the_window_to_its_view_and_back()
    {
        if (!Glass.ContentOverlay.GraphicsCardPresent) { Skipped.Because("Dark drawn by the graphics card is the one a view can hold."); return; }
        With((app, target, pump) =>
        {
            nint window = target.Handle;
            app.Run(AppCommand.ToggleDark, window);
            Assert.True(app.Dark(window), "The window didn't get Dark.");

            PipWindow view = OpenView(app, window, pump);
            Assert.True(view.KeepsUpdating, view.StateDescription);
            Assert.True(view.Look.Dark, "The view didn't take its window's Dark.");
            Assert.False(app.Dark(window), "A window hidden behind its view kept Dark of its own.");
            Assert.True(app.On(AppCommand.ToggleDark, window), "The window's Dark showed as off while its view held it.");

            // Asked for on the hidden window, it changes the view.
            app.Run(AppCommand.ToggleDark, window);
            Assert.False(view.Look.Dark, "Dark on the hidden window didn't reach its view.");
            app.Run(AppCommand.ToggleDark, window);
            Assert.True(view.Look.Dark);

            // Shown again, the window has it too; turned off on the window, the view follows.
            view.SetOriginalHidden(false);
            pump(500);
            Assert.True(app.Dark(window), "The window shown again didn't get its Dark back.");
            Assert.True(view.Look.Dark);
            app.Run(AppCommand.ToggleDark, window);
            Assert.False(app.Dark(window));
            Assert.False(view.Look.Dark, "The view kept Dark its window turned off.");

            // On again from the view's menu (the window's command), hidden once more, then the view closes: the window keeps it.
            app.Run(AppCommand.ToggleDark, window);
            Assert.True(view.Look.Dark && app.Dark(window));
            view.SetOriginalHidden(true);
            pump(500);
            Assert.True(view.KeepsUpdating && view.Look.Dark && !app.Dark(window), view.StateDescription);
            view.Close();
            pump(800);
            Assert.False(app.HasView(window));
            Assert.True(app.Dark(window), "The window didn't get its Dark back as its view closed.");
            output.WriteLine("Dark went window -> view -> window.");
        });
    }

    [WgcFact]
    public void Glass_and_its_levels_go_with_the_window_and_Restore_takes_both_away()
    {
        if (!Glass.ContentOverlay.GraphicsCardPresent) { Skipped.Because("Glass on a view needs a graphics card."); return; }
        With((app, target, pump) =>
        {
            nint window = target.Handle;
            app.Run(AppCommand.ToggleGlass, window);
            Assert.True(app.Glassy(window), "The window didn't get Glass.");
            var own = new Glass.ContentLevels(0.3f, 0.9f, 0.5f);
            app.Content.SetWindowLevels(window, own);

            PipWindow view = OpenView(app, window, pump);
            Assert.True(Desktop.WaitFor(() => view.UnderGlass, 3000, () => pump(20)), "The view didn't take its window's Glass.");
            output.WriteLine($"view: {view.StateDescription}; levels {app.Content.OwnLevelsOf(view.Handle)}; window glass {app.Glassy(window)}");
            Assert.False(app.Glassy(window));
            Assert.Equal(own, app.Content.OwnLevelsOf(view.Handle));

            // Shown, hidden and shown again: the levels go with the look each way.
            view.SetOriginalHidden(false);
            pump(800);
            Assert.True(app.Glassy(window), "The window shown again didn't get its Glass back.");
            Assert.Equal(own, app.Content.OwnLevelsOf(window));
            Assert.True(view.UnderGlass);
            view.SetOriginalHidden(true);
            pump(800);
            Assert.True(view.UnderGlass && !app.Glassy(window), view.StateDescription);
            Assert.Equal(own, app.Content.OwnLevelsOf(view.Handle));
            view.SetOriginalHidden(false);
            pump(800);
            Assert.True(app.Glassy(window));
            Assert.Equal(own, app.Content.OwnLevelsOf(window));

            // Dark asked for on the window replaces Glass in both, as it would on the window alone (which starts its
            // levels afresh too).
            app.Run(AppCommand.ToggleDark, window);
            Assert.True(view.Look.Dark && !view.UnderGlass && app.Dark(window), $"dark {view.Look.Dark}, glass {view.UnderGlass}");
            app.Run(AppCommand.ToggleGlass, window);
            Assert.True(view.UnderGlass && !view.Look.Dark && app.Glassy(window), $"dark {view.Look.Dark}, glass {view.UnderGlass}");

            // Restore window takes everything away; nothing is handed back on the way.
            app.Run(AppCommand.RestoreWindow, window);
            pump(500);
            Assert.False(app.HasView(window));
            Assert.False(app.Glassy(window), "Restore window left Glass the closing view handed back.");
        });
    }
}
