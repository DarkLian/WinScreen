using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using WinScreen.Link;
using WinScreen.Settings;

namespace WinScreen.SettingsApp;

// Every window of the program looks as Settings says: its theme, and Windows 11's Mica behind it while transparency
// effects are on (WinScreen's and Windows'); otherwise the page colour (Backing).
internal static class Look
{
    internal static void Apply(Window window, FrameworkElement root, UIElement backing, AppSettings settings)
    {
        root.RequestedTheme = settings.Theme switch { "light" => ElementTheme.Light, "dark" => ElementTheme.Dark, _ => ElementTheme.Default };
        bool mica = settings.MenuTransparency && Environment.OSVersion.Version.Build >= 22000 && NativeMethods.TransparencyOn();
        if (mica && window.SystemBackdrop is not MicaBackdrop) window.SystemBackdrop = new MicaBackdrop();
        else if (!mica && window.SystemBackdrop is not null) window.SystemBackdrop = null;
        backing.Visibility = mica ? Visibility.Collapsed : Visibility.Visible;
    }

    // The caption buttons are Windows': told which theme, or they stay in Windows' own.
    internal static void FollowTheme(Window window, FrameworkElement root) =>
        window.AppWindow.TitleBar.PreferredTheme = root.ActualTheme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;

    // With Same as Windows, WinScreen says which (it follows Windows' app colours as its menus do).
    internal static void Theme(FrameworkElement root, AppSettings settings, SettingsMessage message)
    {
        if (message.Kind == SettingsKind.Theme && settings.Theme == "system")
            root.RequestedTheme = message.Text == "dark" ? ElementTheme.Dark : ElementTheme.Light;
    }
}
