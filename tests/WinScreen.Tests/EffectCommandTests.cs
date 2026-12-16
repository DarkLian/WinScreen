using System.Reflection;
using WinScreen.Glass;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

// What is saved for the next start, as it is written and read back.
public sealed class EffectSessionTests
{
    [Fact]
    public void Saved_effects_come_back_once_with_their_own_levels_and_background()
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-effects-").FullName;
        string path = Path.Combine(folder, "effects-at-exit.json");
        var background = new BackgroundChoice().WithItems([new BackgroundItem { File = @"C:\a\sea.mp4", Volume = 40 }, new BackgroundItem { File = @"C:\a\hills.jpg" }]);
        var levels = new ContentLevels(0.4f, 0.9f, 2, TextColor: GlassText.Light, Shadow: 0.5f, ShadowWidth: 4, DarkPage: 0.2f);
        var identity = new WindowIdentity(0x1234, 55, 66, 777, 99);
        SavedEffect[] effects =
        [
            SavedEffect.Of(identity, EffectLook.LayeredGlass, levels, background, 1),
            SavedEffect.Of(identity with { Window = 0x5678 }, EffectLook.ContentDark, null, null, -1),
        ];
        EffectSession.Save(path, effects);

        SavedEffect[] read = EffectSession.TakeOut(path);
        Assert.Equal(2, read.Length);
        Assert.Equal(identity, read[0].Identity);
        Assert.Equal((EffectLook.LayeredGlass, levels, 1), (read[0].Look, read[0].Levels, read[0].Showing));
        Assert.Equal(background.Items.Select(item => (item.File, item.Volume)), read[0].Background!.Items.Select(item => (item.File, item.Volume)));
        Assert.Equal((EffectLook.ContentDark, (ContentLevels?)null, (BackgroundChoice?)null), (read[1].Look, read[1].Levels, read[1].Background));
        Assert.Empty(EffectSession.TakeOut(path));

        EffectSession.Save(path, effects);
        EffectSession.Save(path, []);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void A_damaged_file_brings_nothing_back_and_goes()
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory("winscreen-effects-").FullName, "effects-at-exit.json");
        File.WriteAllText(path, "{ not json");
        Assert.Empty(EffectSession.TakeOut(path));
    }

    [Fact]
    public void A_setup_can_keep_glass_and_says_so()
    {
        var setup = new ProgramSetup { Program = "notepad", Glass = true };
        Assert.True(setup.ChangesAnything);
        Assert.Contains(Localization.UiText.T("setups.glass"), setup.ToString());
        Assert.False(new ProgramSetup { Program = "notepad" }.ChangesAnything);
    }
}

// Commands for every window's effects, and effects brought back at the next start, in a running WinScreen.
[Trait("Category", "RealWindows")]
public sealed class EffectCommandTests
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

    private static AppSettings Quiet() => new() { Notifications = NotificationMode.Off, WelcomeShown = true, ShowToolbar = false };

    private static void Run(TrayApplication app, AppCommand command, nint window) =>
        typeof(TrayApplication).GetMethod("Run", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(app, [command, window]);

    [GraphicsCardFact]
    public void Effects_go_everywhere_at_once_and_backgrounds_pause_until_played_again()
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-effect-commands-").FullName;
        using var glass = new TargetProcess(new Rectangle(200, 200, 360, 260), "E8E8E8", "Effects everywhere glass");
        using var dark = new TargetProcess(new Rectangle(620, 200, 360, 260), "E8E8E8", "Effects everywhere dark");
        OnUiThread(pump =>
        {
            var windows = new WindowController([], new ChangeJournal(Path.Combine(folder, "journal.json")));
            using var app = new TrayApplication(windows, Quiet(), Path.Combine(folder, "settings.json"), startup: Setup.OwnStartup());
            var content = Field<ContentEffects>(app, "_content");
            var looks = Field<EffectLooks>(app, "_looks");
            Run(app, AppCommand.ToggleGlass, glass.Handle);
            Run(app, AppCommand.ToggleDark, dark.Handle);
            pump(500);
            Assert.NotEqual(EffectLook.None, looks.LookOf(glass.Handle));
            Assert.NotEqual(EffectLook.None, looks.LookOf(dark.Handle));

            Run(app, AppCommand.PauseBackgrounds, 0);
            Assert.True(content.Held);
            Run(app, AppCommand.PauseBackgrounds, 0);
            Assert.False(content.Held);

            Run(app, AppCommand.EffectsOffEverywhere, 0);
            pump(300);
            Assert.Equal(EffectLook.None, looks.LookOf(glass.Handle));
            Assert.Equal(EffectLook.None, looks.LookOf(dark.Handle));
            Assert.False(WindowInfo.IsConcealed(glass.Handle));
            Assert.False(WindowInfo.IsConcealed(dark.Handle));
        });
    }

    // Windows turning light takes Dark mode away, and turning dark again brings it back to the same windows.
    [GraphicsCardFact]
    public void Dark_mode_follows_Windows_turning_light_and_dark()
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-dark-follows-").FullName;
        using var target = new TargetProcess(new Rectangle(260, 220, 420, 300), "E8E8E8", "Dark follows Windows");
        OnUiThread(pump =>
        {
            var windows = new WindowController([], new ChangeJournal(Path.Combine(folder, "journal.json")));
            AppSettings settings = Quiet();
            settings.DarkFollowsWindows = true;
            using var app = new TrayApplication(windows, settings, Path.Combine(folder, "settings.json"), startup: Setup.OwnStartup());
            var looks = Field<EffectLooks>(app, "_looks");
            app.FollowWindowsDark(true);
            Run(app, AppCommand.ToggleDark, target.Handle);
            pump(300);
            Assert.NotEqual(EffectLook.None, looks.DarkLook(target.Handle));

            app.FollowWindowsDark(false);
            pump(300);
            Assert.Equal(EffectLook.None, looks.DarkLook(target.Handle));

            app.FollowWindowsDark(true);
            pump(300);
            Assert.NotEqual(EffectLook.None, looks.DarkLook(target.Handle));
            Run(app, AppCommand.EffectsOffEverywhere, 0);
            windows.RestoreAll();
        });
    }

    // An update restarts WinScreen: the window that had Glass with its own levels has them again, once.
    [GraphicsCardFact]
    public void Glass_comes_back_with_its_own_levels_after_WinScreen_starts_again()
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-effects-back-").FullName;
        using var target = new TargetProcess(new Rectangle(240, 220, 420, 300), "E8E8E8", "Effects brought back");
        var own = new ContentLevels(0.45f, 1, Shadow: 0);
        OnUiThread(pump =>
        {
            var windows = new WindowController([], new ChangeJournal(Path.Combine(folder, "journal.json")));
            using (var app = new TrayApplication(windows, Quiet(), Path.Combine(folder, "settings.json"), startup: Setup.OwnStartup()))
            {
                Run(app, AppCommand.ToggleGlass, target.Handle);
                Field<ContentEffects>(app, "_content").SetWindowLevels(target.Handle, own);
                pump(1700); // Past its own bring-back, or it leaves the last copy's file alone.
                MethodInfo takeAway = typeof(TrayApplication).GetMethod("TakeEverythingAwayForExit", BindingFlags.Instance | BindingFlags.NonPublic)!;
                Assert.True((bool)takeAway.Invoke(app, [])!);
                // A restart for a language takes everything away twice: the second time keeps what the first saved.
                Assert.True((bool)takeAway.Invoke(app, [])!);
                Assert.False(WindowInfo.IsConcealed(target.Handle));
            }
            string file = Path.Combine(folder, "effects-at-exit.json");
            SavedEffect saved = Assert.Single(System.Text.Json.JsonSerializer.Deserialize<SavedEffect[]>(File.ReadAllText(file))!);
            Assert.Equal(EffectLook.LayeredGlass, saved.Look);
            Assert.True(saved.Identity.Matches(), "The saved window no longer matches it.");

            var again = new WindowController([], new ChangeJournal(Path.Combine(folder, "journal.json")));
            using var second = new TrayApplication(again, Quiet(), Path.Combine(folder, "settings.json"), startup: Setup.OwnStartup());
            var content = Field<ContentEffects>(second, "_content");
            long until = Environment.TickCount64 + 5000;
            while (!content.Has(target.Handle, ContentLook.Glass) && Environment.TickCount64 < until) pump(50);
            if (!content.Has(target.Handle, ContentLook.Glass))
            {
                string tried;
                try { Field<EffectLooks>(second, "_looks").Set(target.Handle, EffectLook.LayeredGlass, true); tried = "turning it on by hand worked"; }
                catch (Exception failure) { tried = failure.GetType().Name + ": " + failure.Message; }
                Assert.Fail($"Glass didn't come back; file left: {File.Exists(file)}; {tried}");
            }
            Assert.Equal(own, content.LevelsOf(target.Handle));
            Assert.False(File.Exists(Path.Combine(folder, "effects-at-exit.json")));
            content.TurnAllOff();
            again.RestoreAll();
        });
    }
}
