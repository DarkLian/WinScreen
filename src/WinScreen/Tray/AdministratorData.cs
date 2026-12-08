using System.Security.Principal;

namespace WinScreen.Tray;

// The administrator helper's own files (log, journals, temporary files): in a folder only administrators can change,
// one per person, which the person may read (Save diagnostics packs the helper's log). In the person's own data folder
// their programs could swap a file for a link, and the helper would delete or overwrite whatever it points at with
// administrator rights. Under Program Files, where the person can't make folders (ProgramData lets them). A copy given
// a data folder (tests) keeps it.
internal static class AdministratorData
{
    internal static string Root =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinScreen", "Data");

    internal static string FolderFor(SecurityIdentifier person) => Path.Combine(Root, person.Value);

    // Where the helper's files are, as the person's own copy sees it.
    internal static string Folder(string dataFolder) =>
        Environment.GetEnvironmentVariable(AppRoles.DataFolderVariable) is not null || WindowsIdentity.GetCurrent().User is not { } person
            ? dataFolder : FolderFor(person);

    // Elevated only: made or checked, with its temporary folder, and the folder returned.
    internal static string Prepare(string dataFolder)
    {
        if (Environment.GetEnvironmentVariable(AppRoles.DataFolderVariable) is not null) return dataFolder;
        SecurityIdentifier person = WindowsIdentity.GetCurrent().User ?? throw new IOException("No user to make the folder for.");
        string winScreen = Path.GetDirectoryName(Root)!;
        if (Directory.Exists(winScreen) && (AdminOnlyFolder.IsLink(winScreen) || !AdminOnlyFolder.Locked(winScreen)))
            throw new IOException("A folder WinScreen needs isn't protected.");
        Directory.CreateDirectory(winScreen); // Program Files' own rights: administrators change it.
        AdminOnlyFolder.Make(Root, AdminOnlyFolder.Users);
        string folder = FolderFor(person);
        AdminOnlyFolder.Make(folder, person);
        Directory.CreateDirectory(Path.Combine(folder, "Temp"));
        return folder;
    }
}
