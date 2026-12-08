using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace WinScreen.Tray;

// The sign-in task starts the administrator helper without asking, so the program it starts must be out of reach of
// the person's own programs, which can change anything under %LOCALAPPDATA%. It starts a copy of the whole program
// folder (its DLLs load from there too) under Program Files, which only administrators can change. Only an elevated
// copy makes it, always from its own folder; after an update it is stale, and a helper started with the person's yes
// makes the new one. Each copy's manifest names the program it was copied from and its version.
public sealed class ProtectedCopy(string root, bool secure = true)
{
    internal const string ManifestName = "winscreen-copy.json";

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

    // A copy whose program has been updated since: it must not stand in for the new version.
    internal bool IsStale(string? program) =>
        Read(program) is { } manifest && VersionOf(manifest.Source) is { } now && now != manifest.Version;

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
    // other one is the copy (a stale one is never taken for the helper).
    internal bool SameProgram(string? other, string own, string ownVersion)
    {
        if (string.IsNullOrEmpty(other)) return false;
        if (string.Equals(other, own, StringComparison.OrdinalIgnoreCase)) return true;
        if (Read(other) is { } theirs) return theirs.Version == ownVersion && string.Equals(theirs.Source, own, StringComparison.OrdinalIgnoreCase);
        return Read(own) is { } mine && string.Equals(mine.Source, other, StringComparison.OrdinalIgnoreCase);
    }

    // Elevated only: the program for the task to start. Run from a copy already, it is this program; otherwise the
    // copy of this version made from this program, made now if it isn't there. Copies of other versions go when unused.
    internal string Prepare(string program, string version)
    {
        if (Read(program) is not null) return program;
        string source = Path.GetFullPath(program);
        string folder = Path.Combine(Root, FolderName(source, version));
        string copied = Path.Combine(folder, Path.GetFileName(source));
        PrepareRoot();
        if (Read(copied) is { } have && have.Version == version && string.Equals(have.Source, source, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(copied))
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
        catch
        {
            TryDelete(building);
            throw;
        }
        Tidy(folder);
        return copied;
    }

    // Turning it off: every copy that isn't running goes.
    internal void Remove()
    {
        if (!Directory.Exists(Root)) return;
        Tidy(keep: null);
        if (!Directory.EnumerateFileSystemEntries(Root).Any()) TryDelete(Root);
    }

    // A folder per version and source, so an installed and a portable copy of one version don't share one.
    internal static string FolderName(string source, string version)
    {
        string safe = new([.. version.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' ? c : '_')]);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(source.ToUpperInvariant()));
        return $"{safe}-{Convert.ToHexString(hash, 0, 4).ToLowerInvariant()}";
    }

    private void PrepareRoot()
    {
        if (!secure)
        {
            Directory.CreateDirectory(Root);
            return;
        }
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        // Something already there that an administrator doesn't own isn't ours to trust.
        if (Directory.Exists(Root) && new DirectoryInfo(Root).GetAccessControl().GetOwner(typeof(SecurityIdentifier)) is var owner &&
            owner != administrators && owner != system)
            Directory.Delete(Root, recursive: true);
        var rules = new DirectorySecurity();
        rules.SetOwner(administrators);
        rules.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        rules.AddAccessRule(new FileSystemAccessRule(administrators, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        rules.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        rules.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));
        if (!Directory.Exists(Root)) rules.CreateDirectory(Root);
        else new DirectoryInfo(Root).SetAccessControl(rules);
    }

    private void Tidy(string? keep)
    {
        foreach (string other in Directory.EnumerateDirectories(Root))
            if (!string.Equals(other, keep, StringComparison.OrdinalIgnoreCase)) TryDelete(other);
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (string folder in Directory.EnumerateDirectories(from))
            CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
    }

    // A copy the helper runs from is in use: it stays until the next time.
    private static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { Diagnostics.Log.Swallowed(failure); }
    }
}
