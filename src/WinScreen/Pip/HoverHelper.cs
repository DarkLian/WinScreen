using System.Security.Cryptography;
using WinScreen.Native;

namespace WinScreen.Pip;

// The DLL Enhanced hover loads into other programs.
internal static class HoverHelper
{
    private const string FileName = "WinScreen.Hover.dll";

    private static readonly Lazy<string?> StoreCopy = new(CopyFromStorePackage);

    internal static string? Location => StorePackage.Installed ? StoreCopy.Value : Own;

    private static string Own => Path.Combine(AppContext.BaseDirectory, FileName);

    // Windows lets other programs read a Store package's files but not run them, so they load a copy outside it. The
    // copy is where the person's programs can change it: a WinScreen running as administrator never loads it.
    private static string? CopyFromStorePackage()
    {
        if (ProcessInfo.SelfElevated || !File.Exists(Own)) return null;
        try { return Place(Own, global::Windows.Storage.ApplicationData.Current.LocalFolder.Path); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidOperationException or
            System.Runtime.InteropServices.COMException)
        {
            Diagnostics.Log.Error("hover.copyFailed", failure);
            return null;
        }
    }

    // Named by its contents: a program may still hold the copy of the version before an update.
    internal static string Place(string source, string folder)
    {
        byte[] contents = File.ReadAllBytes(source);
        byte[] hash = SHA256.HashData(contents);
        string copy = Path.Combine(folder, $"WinScreen.Hover-{Convert.ToHexString(hash, 0, 4).ToLowerInvariant()}.dll");
        if (!File.Exists(copy) || !SHA256.HashData(File.ReadAllBytes(copy)).AsSpan().SequenceEqual(hash))
        {
            Directory.CreateDirectory(folder);
            string temporary = copy + ".new";
            File.WriteAllBytes(temporary, contents);
            File.Move(temporary, copy, overwrite: true);
        }
        foreach (string old in Directory.EnumerateFiles(folder, "WinScreen.Hover-*.dll"))
        {
            if (string.Equals(old, copy, StringComparison.OrdinalIgnoreCase)) continue;
            try { File.Delete(old); }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { Diagnostics.Log.Swallowed(failure); }
        }
        return copy;
    }
}
