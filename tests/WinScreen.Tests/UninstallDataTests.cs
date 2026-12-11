using WinScreen.Native;
using WinScreen.Settings;
using WinScreen.Tray;
using Xunit;

namespace WinScreen.Tests;

/// <summary>Uninstalling offers to delete what WinScreen saved (owner, 11 Dec 2026); anything unclear keeps it.</summary>
public sealed class UninstallDataTests : IDisposable
{
    private readonly string _work = Directory.CreateTempSubdirectory("winscreen-uninstall-").FullName;
    private readonly string _folder;
    private bool _quiet, _store, _answer = true;
    private TimeSpan _elapsed = TimeSpan.FromSeconds(2);
    private readonly List<TimeSpan> _asked = [];

    public UninstallDataTests()
    {
        _folder = Path.Combine(_work, "WinScreen");
        Directory.CreateDirectory(Path.Combine(_folder, "diagnostics"));
        File.WriteAllText(Path.Combine(_folder, "settings.json"), "{}");
        File.WriteAllText(Path.Combine(_folder, "diagnostics", "WinScreen-diagnostics.zip"), "");
    }

    public void Dispose() => Directory.Delete(_work, recursive: true);

    private UninstallData Data(string? folder = null) => new(folder ?? _folder)
    {
        Elapsed = () => _elapsed,
        Quiet = () => _quiet,
        StoreCopy = () => _store,
        Ask = time =>
        {
            _asked.Add(time);
            return _answer;
        },
    };

    [Fact]
    public void Saying_yes_deletes_the_folder_and_nothing_beside_it()
    {
        string beside = Path.Combine(_work, "other.txt");
        File.WriteAllText(beside, "");
        Assert.True(Data().Offer(allPutBack: true));
        Assert.False(Directory.Exists(_folder));
        Assert.True(File.Exists(beside));
    }

    [Fact]
    public void Saying_no_keeps_everything()
    {
        _answer = false;
        Assert.False(Data().Offer(allPutBack: true));
        Assert.Single(_asked);
        Assert.True(File.Exists(Path.Combine(_folder, "settings.json")));
    }

    [Theory]
    [InlineData(true, false, true, 2)] // A silent uninstall.
    [InlineData(false, true, true, 2)] // The Store's copy may be using the same settings.
    [InlineData(false, false, false, 2)] // A window still waits to be put back, and its record is in the folder.
    [InlineData(false, false, true, 45)] // Too little of the uninstaller's time is left to answer in.
    public void It_does_not_ask_and_keeps_everything(bool quiet, bool store, bool allPutBack, int elapsed)
    {
        (_quiet, _store, _elapsed) = (quiet, store, TimeSpan.FromSeconds(elapsed));
        Assert.False(Data().Offer(allPutBack));
        Assert.Empty(_asked);
        Assert.True(File.Exists(Path.Combine(_folder, "settings.json")));
    }

    [Fact]
    public void With_nothing_saved_it_does_not_ask()
    {
        Assert.False(Data(Path.Combine(_work, "none")).Offer(allPutBack: true));
        Assert.Empty(_asked);
    }

    /// <summary>Deleting leaves the uninstaller's 60 seconds before they end, whatever ran before it.</summary>
    [Theory]
    [InlineData(0, 30)]
    [InlineData(20, 30)]
    [InlineData(38, 12)]
    [InlineData(70, -20)]
    public void The_question_ends_well_before_the_uninstaller_stops_waiting(int elapsed, int time) =>
        Assert.Equal(TimeSpan.FromSeconds(time), UninstallData.TimeToAnswer(TimeSpan.FromSeconds(elapsed)));

    [Theory]
    [InlineData(@"""C:\Users\A\AppData\Local\WinScreen\Update.exe"" --uninstall", false)]
    [InlineData(@"C:\WinScreen\Update.exe --uninstall", false)]
    [InlineData(@"""C:\Users\A\AppData\Local\WinScreen\Update.exe"" --uninstall --silent", true)]
    [InlineData(@"""C:\Users\A\AppData\Local\WinScreen\Update.exe"" -s uninstall", true)]
    [InlineData(@"""C:\Windows\System32\cmd.exe""", true)] // Not started by the uninstaller.
    [InlineData(null, true)]
    public void Only_an_uninstall_a_person_started_asks(string? uninstaller, bool quiet) =>
        Assert.Equal(quiet, UninstallData.AskedQuietly(uninstaller));

    [Fact]
    public void It_reads_the_command_line_of_the_program_that_started_this_one()
    {
        Assert.NotEqual(0u, ParentProcess.Id);
        Assert.Contains(Path.GetFileName(Environment.ProcessPath!), ParentProcess.CommandLineOf((uint)Environment.ProcessId), StringComparison.OrdinalIgnoreCase);
        Assert.Null(ParentProcess.CommandLineOf(0));
    }

    /// <summary>Only Delete deletes.</summary>
    [Fact]
    public void Enter_and_Esc_keep_everything()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var question = new UninstallQuestion(TimeSpan.FromSeconds(30));
            Assert.Same(question.AcceptButton, question.CancelButton);
            Assert.NotEqual(DialogResult.Yes, question.AcceptButton!.DialogResult);
            Assert.Same(question.AcceptButton, question.ActiveControl);
        });
    }

    [Fact]
    [Trait("Category", "RealWindows")]
    public void Left_alone_it_closes_itself_and_keeps_everything()
    {
        bool deleted = true;
        WindowMenuBuilderTests.OnUiThread(() => deleted = UninstallQuestion.Delete(TimeSpan.FromSeconds(1)));
        Assert.False(deleted);
    }
}
