using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace WinScreen.Tray;

// The sign-in task starts the administrator helper without asking, so what it starts must be out of reach of the
// person's own programs: they can change anything under %LOCALAPPDATA% and their own environment, and run the task.
// It starts WinScreen.Starter.exe (src/WinScreen.Starter: a clean environment) in a copy of the whole program folder
// (its DLLs load from there too) under Program Files, which only administrators can change. Only a copy that Windows
// elevated with the person's yes makes it, always from its own folder; after an update the copy is stale, and the next
// such yes makes a new one. Each copy's manifest names the program it was copied from and its version.
public sealed class ProtectedCopy(string root, bool secure = true)
{
    internal const string ManifestName = "winscreen-copy.json";
    internal const string StarterName = "WinScreen.Starter.exe";

    internal sealed record Manifest(string Version, string Source);

    internal static ProtectedCopy Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinScreen", "Administrator"));

    internal string Root { get; } = Path.GetFullPath(root).TrimEnd('\\');

    // Only for a program in a folder directly under the root: anywhere else a manifest proves nothing.
    internal Manifest? Read(string? program)
    {
        if (string.IsNullOrEmpty(program)) return null;
        try
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(program)) ?? "";
            if (!string.Equals(Path.GetDirectoryName(folder), Root, StringComparison.OrdinalIgnoreCase)) return null;
            return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(Path.Combine(folder, ManifestName))) is
                { Version.Length: > 0, Source.Length: > 0 } manifest ? manifest : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or
            ArgumentException or NotSupportedException)
        {
            Diagnostics.Log.Swallowed(failure);
            return null;
        }
    }

    // The program the person's own copy runs: the one a copy was made from, or this program itself.
    internal string OrdinaryProgram(string program) => Read(program)?.Source ?? program;

    // A copy whose program has since been updated or removed: it must not stand in for it.
    internal bool IsStale(string? program) =>
        Read(program) is { } manifest && VersionOf(manifest.Source) != manifest.Version;

    internal static string? VersionOf(string program)
    {
        try { return File.Exists(program) ? FileVersionInfo.GetVersionInfo(program).ProductVersion?.Split('+')[0] : null; }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Diagnostics.Log.Swallowed(failure);
            return null;
        }
    }

    // Two copies of one program: the same file, or this program and its protected copy, of the same version when the
    // other one is the copy (a stale one is never taken for the helper). anyVersion: only to close or wait for one.
    internal bool SameProgram(string? other, string own, string ownVersion, bool anyVersion = false)
    {
        if (string.IsNullOrEmpty(other)) return false;
        if (string.Equals(other, own, StringComparison.OrdinalIgnoreCase)) return true;
        if (Read(other) is { } theirs)
            return (anyVersion || theirs.Version == ownVersion) && string.Equals(theirs.Source, own, StringComparison.OrdinalIgnoreCase);
        return Read(own) is { } mine && string.Equals(mine.Source, other, StringComparison.OrdinalIgnoreCase);
    }

    // Elevated only: the program for the task to start. Running from the copy of this program and version, that copy.
    // Otherwise only the program that is running is ever copied (never a path handed over, never from a copy that
    // Windows started without asking): the copy of this version is made now if it isn't there whole.
    internal string Prepare(string program, string version, string running)
    {
        string source = Path.GetFullPath(program);
        if (Read(running) is { } mine)
        {
            if (mine.Version == version && string.Equals(mine.Source, source, StringComparison.OrdinalIgnoreCase)) return running;
            throw new IOException("A protected copy can't make another.");
        }
        if (!string.Equals(Path.GetFullPath(running), source, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Only the program that is running is copied.");
        string folder = Path.Combine(Root, FolderName(source, version));
        string copied = Path.Combine(folder, Path.GetFileName(source));
        PrepareRoot();
        if (Read(copied) is { } have && have.Version == version && string.Equals(have.Source, source, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(copied) && Locked(folder))
        {
            Tidy(folder);
            return copied;
        }
        // Made aside and moved in whole: the task never points at half a copy.
        string building = Path.Combine(Root, "." + Guid.NewGuid().ToString("N"));
        try
        {
            CopyFolder(Path.GetDirectoryName(source)!, building);
            File.WriteAllText(Path.Combine(building, ManifestName), JsonSerializer.Serialize(new Manifest(version, source)));
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            Directory.Move(building, folder);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            TryDelete(building);
            throw;
        }
        Tidy(folder);
        return copied;
    }

    // Turning it off: every copy goes but the one running (it goes the next time).
    internal void Remove(string running)
    {
        if (!Directory.Exists(Root) || IsLink(Root)) return;
        Tidy(Read(running) is null ? null : Path.GetDirectoryName(Path.GetFullPath(running)));
        if (!Directory.EnumerateFileSystemEntries(Root).Any())
        {
            TryDelete(Root);
            string? parent = Path.GetDirectoryName(Root);
            if (parent is not null && Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) TryDelete(parent);
        }
    }

    // A folder per version and source, so an installed and a portable copy of one version don't share one.
    internal static string FolderName(string source, string version)
    {
        string safe = new([.. version.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' ? c : '_')]);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(source.ToUpperInvariant()));
        return $"{safe}-{Convert.ToHexString(hash, 0, 4).ToLowerInvariant()}";
    }

    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);

    private void PrepareRoot()
    {
        if (!secure)
        {
            Directory.CreateDirectory(Root);
            return;
        }
        // The folder above must be an administrator's alone too, or the root could be swapped from under it.
        string parent = Path.GetDirectoryName(Root)!;
        if (Directory.Exists(parent) && (IsLink(parent) || !Locked(parent))) throw new IOException("The folder for the copy isn't protected.");
        if (Directory.Exists(Root) && (IsLink(Root) || !Locked(Root)))
        {
            if (IsLink(Root)) Directory.Delete(Root);
            else Directory.Delete(Root, recursive: true);
        }
        var rules = new DirectorySecurity();
        rules.SetOwner(Administrators);
        rules.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        rules.AddAccessRule(new FileSystemAccessRule(Administrators, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        rules.AddAccessRule(new FileSystemAccessRule(LocalSystem, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        rules.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));
        if (!Directory.Exists(Root)) rules.CreateDirectory(Root);
    }

    // Owned by administrators or the system, and nobody else may write, delete or change rights.
    private bool Locked(string folder)
    {
        if (!secure) return true;
        DirectorySecurity rules = new DirectoryInfo(folder).GetAccessControl();
        if (rules.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || (owner != Administrators && owner != LocalSystem &&
            owner.Value != "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464")) // TrustedInstaller
            return false;
        const FileSystemRights changing = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteExtendedAttributes |
            FileSystemRights.WriteAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles |
            FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
        foreach (FileSystemAccessRule rule in rules.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (rule.AccessControlType == AccessControlType.Allow && (rule.FileSystemRights & changing) != 0 &&
                rule.IdentityReference is SecurityIdentifier who && who != Administrators && who != LocalSystem &&
                who.Value != "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464" && who.Value != "S-1-3-0") // CREATOR OWNER
                return false;
        return true;
    }

    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private void Tidy(string? keep)
    {
        foreach (string other in Directory.EnumerateDirectories(Root))
            if (!string.Equals(other, keep, StringComparison.OrdinalIgnoreCase)) TryDelete(other);
    }

    // Links are refused: one inside the program's folder would bring files from anywhere into the copy.
    private static void CopyFolder(string from, string to)
    {
        if (IsLink(from)) throw new IOException("The program's folder holds a link.");
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from))
        {
            if (IsLink(file)) throw new IOException("The program's folder holds a link.");
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }
        foreach (string folder in Directory.EnumerateDirectories(from))
            CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
    }

    // A copy the helper runs from is in use: it stays whole until the next time (its program can't be deleted while it
    // runs, so that goes first; a half-deleted copy would lose its manifest). A link is removed, never what it points at.
    private static void TryDelete(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            if (IsLink(folder))
            {
                Directory.Delete(folder);
                return;
            }
            string program = Path.Combine(folder, "WinScreen.exe");
            if (File.Exists(program)) File.Delete(program);
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { Diagnostics.Log.Swallowed(failure); }
    }
}
