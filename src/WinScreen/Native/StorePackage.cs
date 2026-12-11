using System.Runtime.InteropServices;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Storage;

namespace WinScreen.Native;

// WinScreen from the Microsoft Store: it runs from an MSIX package, which Windows installs, updates and removes.
internal static unsafe partial class StorePackage
{
    private const uint NotAfterCrash = 1, NotAfterHang = 2, NotAfterReboot = 8;

    internal const string RestartedArgument = "--restarted";

    [LibraryImport("kernel32.dll")]
    private static partial int GetCurrentPackageFullName(ref uint length, char* name);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int RegisterApplicationRestart(string arguments, uint flags);

    private const int NoPackage = 15700;

    internal static bool Installed { get; } = Packaged() && HoldsPackage(AppContext.BaseDirectory);

    // A program started by a packaged app can carry that app's package: it is WinScreen's own only where WinScreen's
    // folder is a package's.
    internal static bool HoldsPackage(string folder) => File.Exists(Path.Combine(folder, "AppxManifest.xml"));

    // Whether the person has the Store's copy too; also when Windows can't say.
    internal static bool InstalledBeside()
    {
        try
        {
            return new global::Windows.Management.Deployment.PackageManager().FindPackagesForUser("")
                .Any(package => package.Id.Name.Contains("WinScreen", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            Diagnostics.Log.Swallowed(failure);
            return true;
        }
    }

    private static bool Packaged()
    {
        uint length = 0;
        return GetCurrentPackageFullName(ref length, null) != NoPackage;
    }

    private static readonly Lazy<ActivationKind?> How = new(() =>
    {
        if (!Installed) return null;
        try { return AppInstance.GetActivatedEventArgs()?.Kind; }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            Diagnostics.Log.Swallowed(failure);
            return null;
        }
    });

    internal static ActivationKind? Activation => How.Value;

    // A file in the person's data folder as other programs find it: what is new there, Windows keeps in the package's own.
    internal static string OutsidePath(string path)
    {
        string data = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) + '\\';
        if (!Installed || !path.StartsWith(data, StringComparison.OrdinalIgnoreCase)) return path;
        string kept = Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "Roaming", path[data.Length..]);
        return File.Exists(kept) ? kept : path;
    }

    // The Store closes WinScreen to update it, and Windows starts it again only when asked to.
    internal static void StartAgainAfterUpdate()
    {
        int result = RegisterApplicationRestart(RestartedArgument, NotAfterCrash | NotAfterHang | NotAfterReboot);
        if (result != 0) Diagnostics.Log.Event("store.restartRefused", ("code", result));
    }
}
