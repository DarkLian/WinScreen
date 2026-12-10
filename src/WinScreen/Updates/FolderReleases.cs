using System.Net;
using System.Net.Http;
using System.Reflection;

namespace WinScreen.Updates;

// For update tests of local builds: WINSCREEN_UPDATE_FOLDER=<folder> answers the repository's release addresses from
// <folder>\v<version>\ (the newest is the latest release), and the feeds are checked with <folder>\update-public-key.pem
// in place of the built-in key. Everything else (feeds, signatures, packages) goes through the same checks.
internal sealed class FolderReleases(string folder, string repository) : HttpMessageHandler
{
    internal static string? Folder { get; } = Read();

    private static string? Read()
    {
        if (Environment.GetEnvironmentVariable("WINSCREEN_UPDATE_FOLDER") is not { Length: > 0 } folder) return null;
        string? type = typeof(FolderReleases).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(metadata => metadata.Key == "ReleaseType")?.Value;
        return type == "local" && Directory.Exists(folder) ? folder : null;
    }

    internal static string PublicKey(string folder) => File.ReadAllText(Path.Combine(folder, "update-public-key.pem"));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string path = request.RequestUri!.AbsolutePath, releases = $"/{repository}/releases/";
        if (path == releases + "latest" && Latest() is { } latest)
        {
            var moved = new HttpResponseMessage(HttpStatusCode.Redirect);
            moved.Headers.Location = new Uri($"https://github.com{releases}tag/{latest}");
            return Task.FromResult(moved);
        }
        if (path.StartsWith(releases + "tag/", StringComparison.Ordinal) && Directory.Exists(Path.Combine(folder, path[(releases.Length + 4)..])))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        if (path.StartsWith(releases + "download/", StringComparison.Ordinal) && path[(releases.Length + 9)..].Split('/') is [var tag, var name] &&
            !name.Contains("..") && File.Exists(Path.Combine(folder, tag, name)))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StreamContent(File.OpenRead(Path.Combine(folder, tag, name))) });
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private string? Latest() => Directory.EnumerateDirectories(folder, "v*").Select(Path.GetFileName)
        .Where(name => Version.TryParse(name![1..], out _)).MaxBy(name => Version.Parse(name![1..]));
}
