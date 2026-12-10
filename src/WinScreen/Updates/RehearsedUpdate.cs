using System.Reflection;

namespace WinScreen.Updates;

// For UI tests of a local build: WINSCREEN_REHEARSE_UPDATE=<version> makes that version look downloaded and ready, with
// no network. Restart now then exits as for an update, and nothing is installed.
internal sealed class RehearsedUpdate(string version) : IUpdateSession
{
    internal static string? Version { get; } = Read();

    private static string? Read()
    {
        if (Environment.GetEnvironmentVariable("WINSCREEN_REHEARSE_UPDATE") is not { Length: > 0 } version) return null;
        string? type = typeof(RehearsedUpdate).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(metadata => metadata.Key == "ReleaseType")?.Value;
        return type == "local" ? version : null;
    }

    public Task<string?> NewerVersion(CancellationToken cancellation) => Task.FromResult<string?>(version);

    public Task<bool> Download(CancellationToken cancellation, Action<UpdateProgress>? progress = null)
    {
        progress?.Invoke(new UpdateProgress(UpdateStage.Downloading, version, 100));
        return Task.FromResult(true);
    }

    public Task ApplyOnExit(CancellationToken cancellation, bool restart) => Task.CompletedTask;

    public void Dispose() { }
}
