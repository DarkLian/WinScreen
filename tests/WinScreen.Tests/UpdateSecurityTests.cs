using System.Net;
using System.Security.Cryptography;
using System.Text;
using Velopack;
using Velopack.Locators;
using WinScreen.Updates;
using Xunit;

namespace WinScreen.Tests;

public sealed class UpdateSecurityTests
{
    private static VelopackAsset Asset(byte[] bytes) => new()
    {
        PackageId = "WinScreen", Version = SemanticVersion.Parse("0.4.2"), Type = VelopackAssetType.Full,
        FileName = "WinScreen-0.4.2-full.nupkg", Size = bytes.Length,
        SHA256 = Convert.ToHexString(SHA256.HashData(bytes)),
    };

    private static byte[] Feed(VelopackAsset asset) => Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(
        new
        {
            Assets = new[]
            {
                new
                {
                    asset.PackageId, Version = asset.Version.ToString(), Type = asset.Type.ToString(), asset.FileName,
                    asset.Size, asset.SHA256
                }
            },
        }));

    [Fact]
    public void Authentic_feed_passes_but_tampering_wrong_key_and_missing_signatures_fail()
    {
        using var key = RSA.Create(3072);
        using var impostor = RSA.Create(3072);
        byte[] feed = Feed(Asset([1, 2, 3]));
        byte[] signature = key.SignData(feed, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        string publicKey = key.ExportSubjectPublicKeyInfoPem();
        Assert.Single(UpdateSecurity.VerifyFeed(feed, signature, publicKey).Assets);
        Assert.Throws<CryptographicException>(() =>
            UpdateSecurity.VerifyFeed(feed, signature, impostor.ExportSubjectPublicKeyInfoPem()));
        signature[0] ^= 1;
        Assert.Throws<CryptographicException>(() => UpdateSecurity.VerifyFeed(feed, signature, publicKey));
        Assert.Throws<InvalidDataException>(() => UpdateSecurity.VerifyFeed(feed, [], publicKey));
        signature = key.SignData(feed, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        feed[^2] ^= 1;
        Assert.Throws<CryptographicException>(() => UpdateSecurity.VerifyFeed(feed, signature, publicKey));
    }

    [Theory]
    [InlineData("../evil.nupkg")]
    [InlineData("C:\\evil.nupkg")]
    [InlineData("https://evil.example/payload")]
    [InlineData("WinScreen-..\\payload-full.nupkg")]
    [InlineData("WinScreen-0.4.2-full.nupkg?token=foo")]
    public void Feed_cannot_inject_paths_or_urls(string filename)
    {
        var asset = Asset([1]);
        asset.FileName = filename;
        Assert.Throws<InvalidDataException>(() => UpdateSecurity.ValidateAsset(asset));
    }

    [Fact]
    public void Wrong_identity_prereleases_deltas_weak_hashes_and_oversized_packages_fail()
    {
        var asset = Asset([1]);
        asset.PackageId = "AnotherApp";
        Assert.Throws<InvalidDataException>(() => UpdateSecurity.ValidateAsset(asset));
        asset = Asset([1]);
        asset.Version = SemanticVersion.Parse("0.4.2-beta");
        Assert.Throws<InvalidDataException>(() => UpdateSecurity.ValidateAsset(asset));
        asset = Asset([1]);
        asset.Type = VelopackAssetType.Delta; // Named as a full package.
        Assert.Throws<InvalidDataException>(() => UpdateSecurity.ValidateAsset(asset));
        asset.FileName = "WinScreen-0.4.2-delta.nupkg";
        UpdateSecurity.ValidateAsset(asset);
        Assert.Throws<InvalidDataException>(() => UpdateSecurity.ValidateFull(asset)); // Never installed as it is.
        asset = Asset([1]);
        asset.FileName = "WinScreen-0.4.2-delta.nupkg"; // A full package named as a delta.
        Assert.Throws<InvalidDataException>(() => UpdateSecurity.ValidateAsset(asset));
        asset = Asset([1]);
        asset.SHA256 = "";
        Assert.Throws<InvalidDataException>(() => UpdateSecurity.ValidateAsset(asset));
        asset = Asset([1]);
        asset.Size = UpdateSecurity.MaxPackageSize + 1;
        Assert.Throws<InvalidDataException>(() => UpdateSecurity.ValidateAsset(asset));
    }

    [Fact]
    public async Task Modified_and_truncated_cached_packages_cannot_be_applied()
    {
        string path = Path.GetTempFileName();
        try
        {
            byte[] bytes = [1, 2, 3];
            var asset = Asset(bytes);
            await File.WriteAllBytesAsync(path, bytes);
            await UpdateSecurity.VerifyPackage(path, asset, CancellationToken.None);
            await File.WriteAllBytesAsync(path, [3, 2, 1]);
            await Assert.ThrowsAsync<CryptographicException>(() =>
                UpdateSecurity.VerifyPackage(path, asset, CancellationToken.None));
            await File.WriteAllBytesAsync(path, [1]);
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                UpdateSecurity.VerifyPackage(path, asset, CancellationToken.None));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] Package(params (string Name, string Text)[] files)
    {
        using var buffer = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(buffer, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            foreach ((string name, string text) in files)
            {
                using var entry = zip.CreateEntry(name, name.EndsWith(".dll") ? System.IO.Compression.CompressionLevel.NoCompression
                    : System.IO.Compression.CompressionLevel.Optimal).Open();
                entry.Write(Encoding.UTF8.GetBytes(text));
            }
        return buffer.ToArray();
    }

    // Velopack rebuilds a package from a delta with the same files in another order and compression: not the published
    // bytes, so it is checked by what it holds, with the digest the signed feed gives.
    [Fact]
    public async Task A_package_rebuilt_from_a_delta_passes_by_its_files_and_one_with_any_other_file_does_not()
    {
        byte[] published = Package(("WinScreen.nuspec", "n"), ("lib/app/WinScreen.dll", "new"), ("lib/app/a.txt", "a"));
        byte[] rebuilt = Package(("lib/app/a.txt", "a"), ("lib/app/WinScreen.dll", "new"), ("WinScreen.nuspec", "n"));
        byte[] stale = Package(("lib/app/a.txt", "a"), ("lib/app/WinScreen.dll", "old"), ("WinScreen.nuspec", "n"));
        byte[] extra = Package(("lib/app/a.txt", "a"), ("lib/app/WinScreen.dll", "new"), ("WinScreen.nuspec", "n"), ("lib/app/b.txt", ""));
        Assert.NotEqual(published, rebuilt);
        string contents = PackageContents.Digest(new MemoryStream(published));
        Assert.Equal(contents, PackageContents.Digest(new MemoryStream(rebuilt)));
        var asset = Asset(published);
        string path = Path.GetTempFileName();
        try
        {
            async Task<PackageMatch> Check(byte[] bytes, string? digest)
            {
                await File.WriteAllBytesAsync(path, bytes);
                return await UpdateSecurity.Check(path, asset, digest, CancellationToken.None);
            }
            Assert.Equal(PackageMatch.Published, await Check(published, contents));
            Assert.Equal(PackageMatch.Published, await Check(published, null));
            Assert.Equal(PackageMatch.SameFiles, await Check(rebuilt, contents));
            Assert.Equal(PackageMatch.None, await Check(rebuilt, null)); // A feed from before deltas says nothing of contents.
            Assert.Equal(PackageMatch.None, await Check(stale, contents)); // A delta applied over another release.
            Assert.Equal(PackageMatch.None, await Check(extra, contents));
            Assert.Equal(PackageMatch.None, await Check([1, 2, 3], contents)); // Not a package at all.
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Copies from before deltas read releases.win.json and refuse a feed with a delta in it, so the delta and the
    // contents are in updates.win.json; a release without it is read the old way.
    [Fact]
    public async Task The_feed_with_deltas_is_read_first_and_a_release_without_one_is_read_the_old_way()
    {
        using var key = RSA.Create(3072);
        var full = Asset([1, 2, 3]);
        var delta = Asset([4]);
        delta.Type = VelopackAssetType.Delta;
        delta.FileName = "WinScreen-0.4.2-delta.nupkg";
        string contents = new('a', 64);
        string Json(VelopackAsset asset) => System.Text.Json.JsonSerializer.Serialize(new
        {
            asset.PackageId, Version = asset.Version.ToString(), Type = asset.Type.ToString(), asset.FileName, asset.Size, asset.SHA256,
        });
        byte[] updates = Encoding.UTF8.GetBytes($$$"""{"Assets":[{{{Json(full)}}},{{{Json(delta)}}}],"Contents":{"{{{full.FileName}}}":"{{{contents}}}"}}""");
        byte[] releases = Feed(full);
        bool withDeltas = true;
        var requested = new List<string>();
        var handler = new Handler(request =>
        {
            string path = request.RequestUri!.AbsolutePath;
            requested.Add(path);
            if (path.EndsWith("/latest"))
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                redirect.Headers.Location = new Uri("https://github.com/owner/repo/releases/tag/v0.4.2");
                return redirect;
            }
            byte[]? body = path.EndsWith("/updates.win.json") ? (withDeltas ? updates : null)
                : path.EndsWith("/updates.win.json.sig") ? key.SignData(updates, HashAlgorithmName.SHA256, RSASignaturePadding.Pss)
                : path.EndsWith("/releases.win.json") ? releases
                : path.EndsWith("/releases.win.json.sig") ? key.SignData(releases, HashAlgorithmName.SHA256, RSASignaturePadding.Pss)
                : path.EndsWith("-delta.nupkg") ? [4]
                : path.Contains("/releases/tag/") ? [] : null;
            return body is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        });
        using var transport = new UpdateTransport("owner/repo", handler);
        var source = new SignedUpdateSource("owner/repo", key.ExportSubjectPublicKeyInfoPem(), transport, CancellationToken.None);

        // The released channel, whatever this machine is: on ARM64 Current is "win-arm64", which nothing here serves.
        var feed = await source.GetReleaseFeed(null!, "WinScreen", UpdateChannel.For(System.Runtime.InteropServices.Architecture.X64));
        Assert.Equal([VelopackAssetType.Full, VelopackAssetType.Delta], feed.Assets.Select(asset => asset.Type));
        Assert.Equal(contents, source.ContentsOf(feed.Assets[0]));
        string path = Path.GetTempFileName();
        try
        {
            await source.DownloadReleaseEntry(null!, feed.Assets[1], path, _ => { }, CancellationToken.None);
            Assert.Equal([4], await File.ReadAllBytesAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
        Assert.DoesNotContain(requested, path => path.EndsWith("/releases.win.json"));

        withDeltas = false;
        feed = await source.GetReleaseFeed(null!, "WinScreen", UpdateChannel.For(System.Runtime.InteropServices.Architecture.X64));
        Assert.Equal(VelopackAssetType.Full, Assert.Single(feed.Assets).Type);
        Assert.Null(source.ContentsOf(feed.Assets[0]));
        Assert.Contains(requested, path => path.EndsWith("/releases.win.json.sig"));
    }

    [Theory]
    [InlineData("WinScreen-0.4.2-delta.nupkg", "aa")]
    [InlineData("../WinScreen-0.4.2-full.nupkg", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Contents_name_only_full_packages_with_a_whole_digest(string name, string digest) =>
        Assert.Throws<InvalidDataException>(() => UpdateSecurity.Contents(Encoding.UTF8.GetBytes($$$"""{"Assets":[],"Contents":{"{{{name}}}":"{{{digest}}}"}}""")));

    [Theory]
    [InlineData("http://github.com/owner/repo/releases/latest/download/feed", false)]
    [InlineData("https://github.com.evil.example/owner/repo/releases/feed", false)]
    [InlineData("https://github.com/attacker/repo/releases/feed", false)]
    [InlineData("https://github.com/owner/repo/releases/feed", true)]
    [InlineData("https://release-assets.githubusercontent.com/file?signature=x", true)]
    [InlineData("https://github.com:444/owner/repo/releases/feed", false)]
    [InlineData("https://user@github.com/owner/repo/releases/feed", false)]
    [InlineData("file:///C:/payload", false)]
    public void Transport_restricts_hosts_scheme_port_and_credentials(string url, bool expected)
    {
        using var transport = new UpdateTransport("owner/repo");
        Assert.Equal(expected, transport.IsAllowed(new Uri(url)));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        internal int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(respond(request));
        }
    }

    private sealed class UnknownLengthStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }

    [Fact]
    public async Task Redirect_to_untrusted_host_is_never_requested()
    {
        var handler = new Handler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Redirect);
            response.Headers.Location = new Uri("https://attacker.example/payload");
            return response;
        });
        using var transport = new UpdateTransport("owner/repo", handler);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            transport.Read(new Uri("https://github.com/owner/repo/releases/feed"), 100, CancellationToken.None));
        Assert.Equal(1, handler.Requests);
    }

    [Fact]
    public async Task Download_limits_apply_even_without_content_length()
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new UnknownLengthStream(new byte[101])),
        });
        using var transport = new UpdateTransport("owner/repo", handler);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            transport.Read(new Uri("https://github.com/owner/repo/releases/feed"), 100, CancellationToken.None));
    }

    // The update window's bar moved only once the whole package was in.
    [Fact]
    public async Task A_download_reports_its_progress_as_it_arrives()
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new UnknownLengthStream(new byte[200_000])),
        });
        using var transport = new UpdateTransport("owner/repo", handler);
        using var output = new MemoryStream();
        var seen = new List<int>();
        await transport.Copy(new Uri("https://github.com/owner/repo/releases/download/v1/a.nupkg"), output, 200_000,
            CancellationToken.None, seen.Add);
        Assert.Equal(200_000, output.Length);
        Assert.True(seen.Count >= 2, string.Join(",", seen));
        Assert.Equal(seen.OrderBy(percent => percent).Distinct(), seen);
        Assert.Equal(100, seen[^1]);
    }

    [Fact]
    public async Task A_repository_with_no_releases_yet_means_no_update_rather_than_a_failure()
    {
        using var key = RSA.Create(3072);
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var transport = new UpdateTransport("owner/repo", handler);
        var source = new SignedUpdateSource("owner/repo", key.ExportSubjectPublicKeyInfoPem(), transport,
            CancellationToken.None);
        Assert.Empty((await source.GetReleaseFeed(null!, "WinScreen", UpdateChannel.Current)).Assets);
    }

    [Fact]
    public async Task Signed_source_downloads_only_verified_packages_and_deletes_corrupt_downloads()
    {
        using var key = RSA.Create(3072);
        byte[] package = [1, 2, 3];
        var asset = Asset(package);
        byte[] feed = Feed(asset);
        byte[] signature = key.SignData(feed, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        bool corrupt = false;
        var requested = new List<string>();
        var handler = new Handler(request =>
        {
            requested.Add(request.RequestUri!.AbsolutePath);
            if (request.RequestUri.AbsolutePath.EndsWith("/latest"))
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                redirect.Headers.Location = new Uri("https://github.com/owner/repo/releases/tag/v0.4.2");
                return redirect;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(request.RequestUri.AbsolutePath.EndsWith(".sig") ? signature :
                    request.RequestUri.AbsolutePath.EndsWith(".json") ? feed :
                    corrupt ? [3, 2, 1] : package),
            };
        });
        using var transport = new UpdateTransport("owner/repo", handler);
        var source = new SignedUpdateSource("owner/repo", key.ExportSubjectPublicKeyInfoPem(), transport,
            CancellationToken.None);
        await Assert.ThrowsAsync<InvalidDataException>(() => source.GetReleaseFeed(null!, "WrongApp", UpdateChannel.Current));
        await Assert.ThrowsAsync<InvalidDataException>(() => source.GetReleaseFeed(null!, "WinScreen", "beta"));
        string path = Path.GetTempFileName();
        try
        {
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                source.DownloadReleaseEntry(null!, asset, path, _ => { }, CancellationToken.None));
            var verified = await source.GetReleaseFeed(null!, "WinScreen", UpdateChannel.Current);
            Assert.Contains($"/owner/repo/releases/download/v0.4.2/updates.{UpdateChannel.Current}.json", requested);
            Assert.Contains($"/owner/repo/releases/download/v0.4.2/updates.{UpdateChannel.Current}.json.sig", requested);
            Assert.DoesNotContain($"/owner/repo/releases/download/v0.4.2/releases.{UpdateChannel.Current}.json", requested);
            Assert.DoesNotContain(requested, path => path.Contains("latest/download"));
            asset = Assert.Single(verified.Assets);
            await source.DownloadReleaseEntry(null!, asset, path, _ => { }, CancellationToken.None);
            Assert.Equal(package, await File.ReadAllBytesAsync(path));
            corrupt = true;
            await Assert.ThrowsAsync<CryptographicException>(() =>
                source.DownloadReleaseEntry(null!, asset, path, _ => { }, CancellationToken.None));
            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("0.4.0", false)]
    [InlineData("0.4.1", false)]
    [InlineData("0.4.2", true)]
    public async Task Velopack_selects_only_newer_signed_versions(string version, bool available)
    {
        using var key = RSA.Create(3072);
        var asset = Asset([1]);
        asset.Version = SemanticVersion.Parse(version);
        byte[] feed = Feed(asset);
        byte[] signature = key.SignData(feed, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        var handler = new Handler(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/latest"))
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                redirect.Headers.Location = new Uri("https://github.com/owner/repo/releases/tag/v" + version);
                return redirect;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent(request.RequestUri.AbsolutePath.EndsWith(".sig") ? signature : feed) };
        });
        using var transport = new UpdateTransport("owner/repo", handler);
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            var locator = new TestVelopackLocator("WinScreen", "0.4.1", directory);
            var manager = new UpdateManager(
                new SignedUpdateSource("owner/repo", key.ExportSubjectPublicKeyInfoPem(), transport,
                    CancellationToken.None),
                new UpdateOptions { AllowVersionDowngrade = false, ExplicitChannel = UpdateChannel.Current }, locator);
            Assert.Equal(available, await manager.CheckForUpdatesAsync() is not null);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static SignedUpdateSource SourceOffering(RSA key, string tag, VelopackAsset asset, bool signed = true)
    {
        byte[] feed = Feed(asset);
        byte[] signature = signed ? key.SignData(feed, HashAlgorithmName.SHA256, RSASignaturePadding.Pss) : new byte[384];
        var handler = new Handler(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/latest"))
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                redirect.Headers.Location = new Uri($"https://github.com/owner/repo/releases/tag/{tag}");
                return redirect;
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(request.RequestUri.AbsolutePath.EndsWith(".sig") ? signature : feed),
            };
        });
        return new SignedUpdateSource("owner/repo", key.ExportSubjectPublicKeyInfoPem(), new UpdateTransport("owner/repo", handler),
            CancellationToken.None);
    }

    [Theory]
    [InlineData("0.4.1", "0.4.2")]
    [InlineData("0.4.2-beta", "0.4.2")]
    [InlineData("0.4.2", null)]
    [InlineData("0.5.0", null)]
    [InlineData("1.1.0-beta.11-local", null)]
    public async Task Telling_reads_the_signed_feed_and_names_only_a_newer_version(string current, string? expected)
    {
        using var key = RSA.Create(3072);
        Assert.Equal(expected, await UpdateNews.NewerVersion(SourceOffering(key, "v0.4.2", Asset([1, 2, 3])), current));
    }

    [Fact]
    public async Task Telling_trusts_nothing_the_signature_doesnt_cover()
    {
        using var key = RSA.Create(3072);
        await Assert.ThrowsAsync<CryptographicException>(() =>
            UpdateNews.NewerVersion(SourceOffering(key, "v0.4.2", Asset([1, 2, 3]), signed: false), "0.4.1"));
        // A prerelease tag isn't followed, as for an update.
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            UpdateNews.NewerVersion(SourceOffering(key, "v0.4.2-beta", Asset([1, 2, 3])), "0.4.1"));
    }

    [Fact]
    public void The_release_page_is_made_from_the_repository_and_a_stable_version_only()
    {
        Assert.Equal("https://github.com/owner/repo/releases/tag/v1.2.3", UpdateNews.ReleasePage("owner/repo", "1.2.3").AbsoluteUri);
        Assert.Throws<InvalidDataException>(() => UpdateNews.ReleasePage("owner/repo", "1.2.3-beta"));
        Assert.Throws<InvalidDataException>(() => UpdateNews.ReleasePage("owner/repo", "1.2.3/../../evil"));
        Assert.Throws<InvalidDataException>(() => UpdateNews.ReleasePage("owner/../x", "1.2.3"));
    }
}
