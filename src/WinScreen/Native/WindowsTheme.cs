using Microsoft.Win32;

namespace WinScreen.Native;

internal static class WindowsTheme
{
    // Windows' own choice for apps (Settings > Personalization > Colors), whatever WinScreen's theme is.
    internal static bool AppsDark
    {
        get
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                Diagnostics.Log.Swallowed(e);
                return false;
            }
        }
    }
}
