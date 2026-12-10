using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json.Nodes;

if (args.Length == 2 && args[0] == "init")
{
    string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinScreenSigning");
    var owner = WindowsIdentity.GetCurrent().User!;
    var directorySecurity = new DirectorySecurity();
    directorySecurity.SetAccessRuleProtection(true, false);
    directorySecurity.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl,
        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
    var folder = new DirectoryInfo(directory);
    folder.Create(directorySecurity);
    folder.SetAccessControl(directorySecurity);
    string privatePath = Path.Combine(directory, "update-private-key.pem");
    if (File.Exists(privatePath) || File.Exists(args[1]))
        throw new IOException("Signing keys already exist. Do not replace a published trust key.");
    using var rsa = RSA.Create(3072);
    var fileSecurity = new FileSecurity();
    fileSecurity.SetAccessRuleProtection(true, false);
    fileSecurity.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl, AccessControlType.Allow));
    using (var file = new FileInfo(privatePath).Create(FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.None, fileSecurity))
    using (var writer = new StreamWriter(file))
        writer.Write(rsa.ExportPkcs8PrivateKeyPem());
    File.WriteAllText(args[1], rsa.ExportSubjectPublicKeyInfoPem());
    Console.WriteLine($"Public key written to {args[1]}. Private key is protected by your Windows user ACL at {privatePath}.");
}
else if (args.Length == 3 && args[0] == "sign")
{
    // CI supplies a repository secret. Local builds read the ACL-protected private file instead.
    string privateKey = Environment.GetEnvironmentVariable("WINSCREEN_UPDATE_SIGNING_KEY")
        ?? File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinScreenSigning", "update-private-key.pem"));
    using var rsa = RSA.Create();
    rsa.ImportFromPem(privateKey);
    using var expected = RSA.Create();
    expected.ImportFromPem(File.ReadAllText(args[2]));
    if (rsa.KeySize < 3072 || !rsa.ExportSubjectPublicKeyInfo().SequenceEqual(expected.ExportSubjectPublicKeyInfo()))
        throw new CryptographicException("Signing key does not match the embedded public key.");
    byte[] data = File.ReadAllBytes(args[1]);
    byte[] signature = rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
    File.WriteAllBytes(args[1] + ".sig", signature);
    Console.WriteLine("Update feed signed.");
}
else if (args.Length == 3 && args[0] == "feeds")
{
    // After vpk pack, with the release before's full package beside this one for the delta: that package goes (it is
    // published already); releases.win.json keeps this full package only, for copies that refuse a feed with a delta;
    // updates.win.json lists this version's packages and what its full package holds.
    string folder = args[1], version = args[2], channel = "win";
    string full = $"WinScreen-{version}-full.nupkg";
    if (!File.Exists(Path.Combine(folder, full)))
        throw new FileNotFoundException($"No {full} in {folder}.");
    foreach (string package in Directory.EnumerateFiles(folder, "*.nupkg"))
        if (Path.GetFileName(package) is var name && name != full && name != $"WinScreen-{version}-delta.nupkg")
        {
            File.Delete(package);
            Console.WriteLine($"Removed {name}.");
        }
    string feedPath = Path.Combine(folder, $"releases.{channel}.json");
    var feed = JsonNode.Parse(File.ReadAllText(feedPath))!.AsObject();
    JsonNode[] mine = [.. feed["Assets"]!.AsArray().Where(asset => (string?)asset!["Version"] == version).Select(asset => asset!.DeepClone())];
    var updates = new JsonObject
    {
        ["Assets"] = new JsonArray([.. mine]),
        ["Contents"] = new JsonObject { [full] = WinScreen.Updates.PackageContents.Digest(Path.Combine(folder, full)) },
    };
    feed["Assets"] = new JsonArray([.. mine.Where(asset => (string?)asset["Type"] == "Full").Select(asset => asset.DeepClone())]);
    File.WriteAllText(feedPath, feed.ToJsonString());
    File.WriteAllText(Path.Combine(folder, $"updates.{channel}.json"), updates.ToJsonString());
    string releases = Path.Combine(folder, "RELEASES");
    if (File.Exists(releases))
        File.WriteAllLines(releases, File.ReadAllLines(releases).Where(line => line.Contains(" " + full + " ", StringComparison.Ordinal)));
    Console.WriteLine($"Feeds written: {mine.Length} package(s) of {version}{(mine.Any(asset => (string?)asset["Type"] == "Delta") ? ", a delta among them" : "")}.");
}
else
    throw new ArgumentException("Usage: init <public-key.pem> | sign <feed.json> <public-key.pem> | feeds <folder> <version>");
