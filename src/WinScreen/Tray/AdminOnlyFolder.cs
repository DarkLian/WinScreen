using System.Security.AccessControl;
using System.Security.Principal;

namespace WinScreen.Tray;

// Folders an elevated copy writes in: owned by administrators, changed by administrators and the system alone, so the
// person's own programs can neither change what is in them nor point them elsewhere with links.
internal static class AdminOnlyFolder
{
    internal static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    internal static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    internal static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);
    private const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
    private const string CreatorOwner = "S-1-3-0";

    internal static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    // Owned by administrators, the system or Windows' installer, and nobody else may write, delete or change rights.
    internal static bool Locked(string folder)
    {
        DirectorySecurity rules = new DirectoryInfo(folder).GetAccessControl();
        if (rules.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || !Trusted(owner)) return false;
        const FileSystemRights changing = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteExtendedAttributes |
            FileSystemRights.WriteAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles |
            FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
        const int genericWriteOrAll = 0x40000000 | 0x10000000;
        foreach (FileSystemAccessRule rule in rules.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (rule.AccessControlType == AccessControlType.Allow &&
                ((rule.FileSystemRights & changing) != 0 || ((int)rule.FileSystemRights & genericWriteOrAll) != 0) &&
                rule.IdentityReference is SecurityIdentifier who && !Trusted(who) && who.Value != CreatorOwner)
                return false;
        return true;
    }

    private static bool Trusted(SecurityIdentifier who) => who == Administrators || who == LocalSystem || who.Value == TrustedInstaller;

    // Makes the folder, or keeps it if it is locked already. Only under a folder the person can't make folders in
    // (Program Files): one there that is a link or isn't locked is refused, never deleted, since deleting what someone
    // else could have made in a place they can reach is itself a way in. Checked again once made. readers may read and
    // run what is in it.
    internal static void Make(string folder, params SecurityIdentifier[] readers)
    {
        if (Directory.Exists(folder) || File.Exists(folder))
        {
            if (Directory.Exists(folder) && !IsLink(folder) && Locked(folder)) return;
            throw new IOException("A folder WinScreen needs isn't protected.");
        }
        var rules = new DirectorySecurity();
        rules.SetOwner(Administrators);
        rules.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        rules.AddAccessRule(new FileSystemAccessRule(Administrators, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        rules.AddAccessRule(new FileSystemAccessRule(LocalSystem, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        foreach (SecurityIdentifier reader in readers)
            rules.AddAccessRule(new FileSystemAccessRule(reader, FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));
        rules.CreateDirectory(folder);
        if (IsLink(folder) || !Locked(folder)) throw new IOException("A folder WinScreen needs isn't protected.");
    }
}
