using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using WinScreen.Localization;

namespace WinScreen.SettingsApp;

// --no-settings: started for an info or update window, which WinScreen sends once linked.
internal sealed record Options(string? Link, uint Parent, string? DataFolder, int Page, bool Quiet, bool Settings = true)
{
    internal static Options Parse(string[] args)
    {
        string? link = null, data = null;
        uint parent = 0;
        int page = 0;
        bool quiet = false, settings = true;
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : "";
            switch (args[i])
            {
                case "--link": link = Next(); break;
                case "--parent": parent = uint.TryParse(Next(), out uint process) ? process : 0; break;
                case "--data-folder": data = Next(); break;
                case "--page": page = int.TryParse(Next(), out int number) ? number : 0; break;
                case "--quiet": quiet = true; break;
                case "--no-settings": settings = false; break;
            }
        }
        return new(link, parent, data, page, quiet, settings);
    }
}

public partial class App : Application
{
    internal static Options Options { get; private set; } = new(null, 0, null, 0, false);

    internal static SettingsSession Session { get; private set; } = null!;

    internal static ProgramWindows? Windows { get; private set; }

    internal static SettingsWindow? Window => Windows?.Settings;

    // WinScreen starts it; started any other way there is nothing to show.
    [STAThread]
    private static int Main(string[] args)
    {
        Options = Options.Parse(args);
        if (Options.DataFolder is { Length: > 0 } folder) Diagnostics.Log.Start(folder, "settings", Diagnostics.DiagnosticLog.SettingsFileName);
        if (Options.Link is null || Options.Parent == 0)
        {
            Diagnostics.Log.Event("settings.notFromWinScreen");
            return 2;
        }
        if (SettingsSession.Connect(Options.Link, Options.Parent) is not { } session)
        {
            Diagnostics.Log.Flush(TimeSpan.FromSeconds(1));
            return 3;
        }
        Session = session;
        Diagnostics.Log.Event("settings.linked");
        UiText.Initialize(session.Draft.Current.Language);
        WatchParent(Options.Parent);
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Start(callback =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
        Diagnostics.Log.Flush(TimeSpan.FromSeconds(1));
        return 0;
    }

    // WinScreen gone (ended, crashed, or killed by an update) takes its Settings with it: nothing would save its changes.
    private static void WatchParent(uint parent)
    {
        try
        {
            Process process = Process.GetProcessById((int)parent);
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => Environment.Exit(0);
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Diagnostics.Log.Swallowed(failure);
            Environment.Exit(0);
        }
    }

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => Diagnostics.Log.Error("settings.unhandled", e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Diagnostics.Log.Event("settings.launched");
        DispatcherQueue ui = DispatcherQueue.GetForCurrentThread();
        Windows = new ProgramWindows(Session, ui);
        if (Options.Settings) Windows.OpenSettings(Options.Page, Options.Quiet);
        // After every handler is in place: what came before the windows is handed over now.
        Session.Attach(ui);
    }
}
