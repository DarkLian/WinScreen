using System.Text.RegularExpressions;

namespace WinScreen.Tray;

// The last step of uninstalling: offers to delete the person's settings and logs. Whatever is unclear keeps them.
internal sealed partial class UninstallData(string folder)
{
    // Velopack ends the uninstall hook after 60 seconds, and the steps before this one may have taken many of them.
    private static readonly TimeSpan AnswerBy = TimeSpan.FromSeconds(50);
    private static readonly TimeSpan LongestAsk = TimeSpan.FromSeconds(30), ShortestAsk = TimeSpan.FromSeconds(8);

    internal required Func<TimeSpan> Elapsed { get; init; }

    internal required Func<bool> Quiet { get; init; }

    // The Microsoft Store's copy may be using the same settings.
    internal required Func<bool> StoreCopy { get; init; }

    internal required Func<TimeSpan, bool> Ask { get; init; }

    // Not while a window WinScreen changed still waits to be put back: the folder holds the record of it.
    internal bool Offer(bool allPutBack)
    {
        if (!allPutBack || !Directory.Exists(folder) || AdminOnlyFolder.IsLink(folder) || Quiet() || StoreCopy()) return false;
        TimeSpan time = TimeToAnswer(Elapsed());
        return time >= ShortestAsk && Ask(time) && Delete();
    }

    internal static TimeSpan TimeToAnswer(TimeSpan elapsed) =>
        AnswerBy - elapsed is var left && left < LongestAsk ? left : LongestAsk;

    private bool Delete()
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return true;
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                Diagnostics.Log.Swallowed(failure);
                if (!Directory.Exists(folder)) return true;
                Thread.Sleep(200);
            }
        }
        return false;
    }

    // Windows' list of apps starts the uninstaller without --silent; package managers start it with it.
    internal static bool AskedQuietly(string? uninstaller) =>
        uninstaller is null || !UpdateProgram().IsMatch(uninstaller) || SilentArgument().IsMatch(uninstaller);

    [GeneratedRegex(@"(^|\\)Update\.exe(""|\s|$)", RegexOptions.IgnoreCase)]
    private static partial Regex UpdateProgram();

    [GeneratedRegex(@"\s(--silent|-s)(\s|$)", RegexOptions.IgnoreCase)]
    private static partial Regex SilentArgument();
}
