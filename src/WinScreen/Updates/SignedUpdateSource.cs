using System.Net;
using System.Net.Http;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace WinScreen.Updates;

// Only a signed stable Windows feed and its packages from the built-in repository are accepted: full packages, and a
// delta from the release before. updates.<channel>.json lists both, with what the full package holds; releases.<channel>.json,
// for copies from before deltas, lists the full package only.
internal sealed class SignedUpdateSource(
    string repository,
    string publicKey,
    UpdateTransport transport,
    CancellationToken cancellation) : IUpdateSource
{
    private readonly string _repository = UpdateSecurity.ValidateRepository(repository);
    private readonly Dictionary<string, VelopackAsset> _verified = [];
    private IReadOnlyDictionary<string, string> _contents = new Dictionary<string, string>();
    private string? _releaseBase;

    public async Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel,
        Guid? stagingId = null, VelopackAsset? latestLocalRelease = null)
    {
        if (appId != "WinScreen" || channel != UpdateChannel.Current)
            throw new InvalidDataException("Unexpected update identity or channel.");
        Uri release;
        try
        {
            release = await transport.ResolveRelease(new Uri($"https://github.com/{_repository}/releases/latest"),
                cancellation);
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return new VelopackAssetFeed(); // Nothing has been published yet, which isn't a failure.
        }

        string prefix = $"/{_repository}/releases/tag/";
        if (release.Host != "github.com" || !release.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal) ||
            release.Query.Length != 0)
            throw new InvalidDataException("The latest release did not resolve to this repository's stable tag.");
        string tag = Uri.UnescapeDataString(release.AbsolutePath[prefix.Length..]);
        if (!System.Text.RegularExpressions.Regex.IsMatch(tag,
                @"\Av(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z"))
            throw new InvalidDataException("Only stable vMAJOR.MINOR.PATCH release tags are accepted.");
        string baseUrl = $"https://github.com/{_repository}/releases/download/{tag}/";
        string name = $"updates.{channel}.json";
        byte[] feedBytes;
        try
        {
            feedBytes = await transport.Read(new Uri(baseUrl + name), 1048576, cancellation);
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            name = $"releases.{channel}.json"; // A release from before deltas.
            feedBytes = await transport.Read(new Uri(baseUrl + name), 1048576, cancellation);
        }
        byte[] signature = await transport.Read(new Uri(baseUrl + name + ".sig"), 1024, cancellation);
        var feed = UpdateSecurity.VerifyFeed(feedBytes, signature, publicKey);
        var contents = UpdateSecurity.Contents(feedBytes);
        if (feed.Assets.Any(asset => asset.Version.ToString() != tag[1..]))
            throw new InvalidDataException("The signed feed does not match its release tag.");
        _releaseBase = baseUrl;
        _contents = contents;
        _verified.Clear();
        foreach (var asset in feed.Assets)
            _verified.Add(asset.FileName, asset);
        return feed;
    }

    // What a full package of the verified feed holds, to check one rebuilt from a delta.
    internal string? ContentsOf(VelopackAsset asset) => _contents.GetValueOrDefault(asset.FileName);

    public async Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile,
        Action<int> progress, CancellationToken cancelToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, cancelToken);
        if (!_verified.TryGetValue(releaseEntry.FileName, out var trusted) ||
            trusted.SHA256 != releaseEntry.SHA256 || trusted.Size != releaseEntry.Size ||
            trusted.Version != releaseEntry.Version)
            throw new InvalidDataException("The update was not in the verified feed.");
        UpdateSecurity.ValidateAsset(releaseEntry);
        var uri = new Uri((_releaseBase ?? throw new InvalidDataException("No verified release.")) +
                          releaseEntry.FileName);
        try
        {
            await using (var output = new FileStream(localFile, FileMode.Create, FileAccess.Write, FileShare.None))
                // 100 only once the package is checked too.
                await transport.Copy(uri, output, releaseEntry.Size, linked.Token, percent => progress(Math.Min(percent, 99)));
            await UpdateSecurity.VerifyPackage(localFile, releaseEntry, linked.Token);
            progress(100);
        }
        catch
        {
            // A file a virus scanner still holds stays behind, not in place of the failure that matters.
            try { File.Delete(localFile); }
            catch (Exception held) when (held is IOException or UnauthorizedAccessException) { Diagnostics.Log.Swallowed(held); }
            throw;
        }
    }
}
