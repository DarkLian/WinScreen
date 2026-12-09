using System.Reflection;

namespace WinScreen.Updates;

internal static class AppInfo
{
    internal static string Version
    {
        get
        {
            string? version = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;
            return string.IsNullOrEmpty(version) ? "?" : version.Split('+')[0];
        }
    }
}
