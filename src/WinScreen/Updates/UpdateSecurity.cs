using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Velopack;

namespace WinScreen.Updates;

internal enum PackageMatch { None, Published, SameFiles }

internal static partial class UpdateSecurity
{
    internal const long MaxPackageSize = 512L * 1024 * 1024;

    [GeneratedRegex(@"^[A-Za-z0-9_-]+/[A-Za-z0-9_.-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex RepositoryPattern();

    internal static string ValidateRepository(string repository)
    {
        if (!RepositoryPattern().IsMatch(repository) || repository.Split('/').Any(part => part is "." or ".."))
            throw new InvalidDataException("Invalid update repository.");
        return repository;
    }

    internal static VelopackAssetFeed VerifyFeed(byte[] data, byte[] signature, string publicKey)
    {
        if (data.Length is 0 or > 1048576 || signature.Length is 0 or > 1024)
            throw new InvalidDataException("Invalid update feed size.");
        using var rsa = RSA.Create();
        rsa.ImportFromPem(publicKey);
        if (rsa.KeySize < 3072 || !rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new CryptographicException("Update feed signature verification failed.");
        var feed = VelopackAssetFeed.FromJson(new UTF8Encoding(false, true).GetString(data));
        foreach (var asset in feed.Assets)
            ValidateAsset(asset);
        return feed;
    }

    // A full package, or a delta from the release before (named and typed as one).
    internal static void ValidateAsset(VelopackAsset asset)
    {
        string kind = asset.Type switch { VelopackAssetType.Full => "full", VelopackAssetType.Delta => "delta", _ => "" };
        if (asset.PackageId != "WinScreen" || kind.Length == 0 ||
            asset.Version is null || asset.Version.IsPrerelease || asset.Size <= 0 || asset.Size > MaxPackageSize ||
            !Regex.IsMatch(asset.SHA256 ?? "", "\\A[0-9a-fA-F]{64}\\z") ||
            !Regex.IsMatch(asset.FileName ?? "", $@"\AWinScreen-[0-9A-Za-z.+_-]+-{kind}\.nupkg\z"))
            throw new InvalidDataException("Invalid update package metadata.");
    }

    // What is installed is always a full package.
    internal static void ValidateFull(VelopackAsset asset)
    {
        ValidateAsset(asset);
        if (asset.Type != VelopackAssetType.Full)
            throw new InvalidDataException("Only a full package is installed.");
    }

    // The signed feed's "Contents": the file name of each full package and the digest of what it holds.
    internal static IReadOnlyDictionary<string, string> Contents(byte[] verifiedFeed)
    {
        var contents = new Dictionary<string, string>(StringComparer.Ordinal);
        using var document = JsonDocument.Parse(verifiedFeed);
        if (!document.RootElement.TryGetProperty("Contents", out JsonElement listed))
            return contents;
        foreach (JsonProperty package in listed.EnumerateObject())
        {
            if (!Regex.IsMatch(package.Name, @"\AWinScreen-[0-9A-Za-z.+_-]+-full\.nupkg\z") ||
                package.Value.GetString() is not { } digest || !Regex.IsMatch(digest, "\\A[0-9a-fA-F]{64}\\z"))
                throw new InvalidDataException("Invalid update package contents.");
            contents[package.Name] = digest;
        }
        return contents;
    }

    // The full package as published, or one rebuilt from a delta that holds the same files (contents: the feed's digest).
    internal static async Task<PackageMatch> Check(string path, VelopackAsset asset, string? contents, CancellationToken cancellation)
    {
        ValidateFull(asset);
        try
        {
            await VerifyPackage(path, asset, cancellation);
            return PackageMatch.Published;
        }
        catch (Exception mismatch) when (mismatch is InvalidDataException or CryptographicException)
        {
            if (contents is null) return PackageMatch.None;
        }
        string digest;
        try { digest = await Task.Run(() => PackageContents.Digest(path), cancellation); }
        catch (InvalidDataException) { return PackageMatch.None; } // Not a readable package.
        return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(digest), Convert.FromHexString(contents))
            ? PackageMatch.SameFiles
            : PackageMatch.None;
    }

    internal static async Task VerifyPackage(string path, VelopackAsset asset, CancellationToken cancellation)
    {
        ValidateAsset(asset);
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length != asset.Size)
            throw new InvalidDataException("Update package size mismatch.");
        byte[] digest = await SHA256.HashDataAsync(file, cancellation);
        if (!CryptographicOperations.FixedTimeEquals(digest, Convert.FromHexString(asset.SHA256)))
            throw new CryptographicException("Update package hash mismatch.");
    }
}
