using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace WinScreen.Updates;

// A package rebuilt from a delta has the published package's files but not its bytes (another order, other compression),
// so it is checked by what it holds: each file's name and SHA-256, in name order.
internal static class PackageContents
{
    internal static string Digest(Stream package)
    {
        using var zip = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/') && entry.Length == 0) continue;
            using Stream content = entry.Open();
            if (!files.TryAdd(entry.FullName, SHA256.HashData(content)))
                throw new InvalidDataException("A package names a file twice.");
        }
        using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach ((string name, byte[] hash) in files)
        {
            all.AppendData(Encoding.UTF8.GetBytes(name));
            all.AppendData([0]);
            all.AppendData(hash);
        }
        return Convert.ToHexString(all.GetHashAndReset());
    }

    internal static string Digest(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Digest(file);
    }
}
