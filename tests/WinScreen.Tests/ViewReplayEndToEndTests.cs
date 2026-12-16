using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

// A view keeping its last seconds records itself in parts, lets the oldest go, and saves the newest joined into one
// video in the recordings folder; Record takes over meanwhile and the replay goes on after it.
[Trait("Category", "RealWindows")]
public sealed class ViewReplayEndToEndTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [WgcFact]
    public void A_view_saves_its_last_seconds_as_one_video()
    {
        if (!ViewRecording.Supported) { Skipped.Because("Windows' video encoder isn't on this PC (an N edition)."); return; }
        string folder = Directory.CreateTempSubdirectory("winscreen-replay-").FullName;
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300), "C81E1E");
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                void Pump(int milliseconds)
                {
                    DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
                    while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(10); }
                }
                using var view = new PipWindow(target.Handle, new WindowController([]))
                    { Pictures = new PictureShelf { RecordingFolder = () => folder, ReplaySeconds = () => 3 } };
                view.ShowOnTop();
                view.Location = new Point(900, 200);
                // Parts of a second and a half instead of ten.
                var turn = (System.Windows.Forms.Timer)typeof(PipWindow).GetField("_replayTurn",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(view)!;
                turn.Interval = 1500;
                view.SetReplay(true);
                Assert.True(view.KeepsReplay);
                Assert.True(Desktop.WaitFor(() => view.BackendKind != PipBackendKind.DwmThumbnail, 15000, Application.DoEvents), view.DiagnosticSnapshot);
                Pump(2500);
                target.SetColors("1E1EC8");
                Pump(2500);
                // Record takes the capture; the replay waits and then goes on.
                view.ToggleRecording();
                Assert.NotNull(view.ActiveRecording);
                Pump(1500);
                view.ToggleRecording();
                Pump(2000);
                // Three seconds asked for: the oldest parts went once the rest made three.
                Assert.InRange(view.ReplayKept, 1.5, 6);

                Task<string?> saving = view.SaveReplayAsync();
                Assert.True(Desktop.WaitFor(() => saving.IsCompleted, 20000, Application.DoEvents));
                string? saved = saving.Result;
                Assert.NotNull(saved);
                Assert.StartsWith(folder, saved);
                using (VideoFile video = VideoFile.Read(saved!, index => index == 2))
                {
                    double seconds = video.Times[^1] / 1e7;
                    output.WriteLine($"{video.Frames} frames, {seconds:0.00} s, {view.ReplayKept:0.0} s kept");
                    Assert.InRange(seconds, 2.5, 8);
                    for (int i = 1; i < video.Times.Count; i++) Assert.True(video.Times[i] > video.Times[i - 1], $"Frame {i} isn't after the one before.");
                }
                view.SetReplay(false);
                Assert.Equal(0, view.ReplayKept);
                view.Close();
                Pump(300);
            });
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    // PIP-546: the replay is a recording that never stops, cut into parts. Where one part ends and the next begins no
    // stretch of a moving window may go missing from the saved video.
    [WgcFact]
    public void A_moving_window_loses_no_frames_where_one_replay_part_ends_and_the_next_begins()
    {
        if (!ViewRecording.Supported) { Skipped.Because("Windows' video encoder isn't on this PC (an N edition)."); return; }
        string folder = Directory.CreateTempSubdirectory("winscreen-replay-").FullName;
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300), "C81E1E,1E64C8");
        target.Animate(30);
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                using var view = new PipWindow(target.Handle, new WindowController([]))
                    { Pictures = new PictureShelf { RecordingFolder = () => folder, ReplaySeconds = () => 10 } };
                view.ShowOnTop();
                view.Location = new Point(900, 200);
                ((System.Windows.Forms.Timer)typeof(PipWindow).GetField("_replayTurn", Private)!.GetValue(view)!).Interval = 1500;
                view.SetReplay(true);
                Assert.True(Desktop.WaitFor(() => view.BackendKind != PipBackendKind.DwmThumbnail, 15000, Application.DoEvents), view.DiagnosticSnapshot);
                PumpFor(6500); // Four part boundaries.
                Task<string?> saving = view.SaveReplayAsync();
                Assert.True(Desktop.WaitFor(() => saving.IsCompleted, 20000, Application.DoEvents));
                Assert.NotNull(saving.Result);
                using (VideoFile video = VideoFile.Read(saving.Result!, _ => false))
                {
                    long gap = 0;
                    for (int i = 1; i < video.Times.Count; i++) gap = Math.Max(gap, video.Times[i] - video.Times[i - 1]);
                    output.WriteLine($"{video.Frames} frames over {video.Times[^1] / 1e7:0.00} s, {view.ReplayKept:0.0} s kept; largest gap {gap / 1e4:0} ms");
                    Assert.True(video.Times[^1] / 1e7 > 4, $"Only {video.Times[^1] / 1e7:0.00} s were kept.");
                    Assert.True(gap < 250 * 10_000L, $"{gap / 1e4:0} ms of a window changing 30 times a second went missing.");
                }
                view.SetReplay(false);
                view.Close();
                PumpFor(300);
            });
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    // The first replay of a run starts while the hardware encoder check is still running (about half a second on an RX
    // 9060 XT). It used to stay on Windows' own encoder for as long as it ran, about 50 % of one core against 11 % for
    // every later replay; it moves to the hardware encoder as soon as the check passes.
    [WgcFact]
    public void A_replay_started_before_the_encoder_check_passes_moves_to_the_hardware_encoder()
    {
        if (!ViewRecording.Supported) { Skipped.Because("Windows' video encoder isn't on this PC (an N edition)."); return; }
        VideoFileWriter.CheckHardware();
        VideoFileWriter.HardwareCheck.Wait(TimeSpan.FromSeconds(8));
        bool realHardware = VideoFileWriter.HardwareProven;
        var checkField = typeof(VideoFileWriter).GetField("_hardwareCheck", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        object? realCheck = checkField.GetValue(null);
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        string folder = Directory.CreateTempSubdirectory("winscreen-replay-").FullName;
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300), "C81E1E,1E64C8");
        target.Animate(30);
        checkField.SetValue(null, pending.Task);
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                using var view = new PipWindow(target.Handle, new WindowController([]))
                    { Pictures = new PictureShelf { RecordingFolder = () => folder, ReplaySeconds = () => 30 } };
                view.ShowOnTop();
                view.Location = new Point(900, 200);
                var software = typeof(PipWindow).GetField("_replaySoftware", Private)!;
                var order = typeof(PipWindow).GetField("_replayOrder", Private)!;
                view.SetReplay(true);
                Assert.True(Desktop.WaitFor(() => view.BackendKind != PipBackendKind.DwmThumbnail, 15000, Application.DoEvents), view.DiagnosticSnapshot);
                Assert.True((bool)software.GetValue(view)!);
                PumpFor(1000);
                long before = (long)order.GetValue(view)!;
                pending.SetResult(true);
                // Long before the ten-second turn.
                Assert.True(Desktop.WaitFor(() => (long)order.GetValue(view)! > before, 2000, Application.DoEvents), "No new part started once the check passed.");
                Assert.False((bool)software.GetValue(view)!);
                var part = (ViewRecording)typeof(PipWindow).GetField("_replayPart", Private)!.GetValue(view)!;
                PumpFor(1500);
                view.SetReplay(false);
                Assert.True(Desktop.WaitFor(() => part.Completion.IsCompleted, 10000, Application.DoEvents));
                RecordingResult result = part.Completion.Result;
                output.WriteLine($"Part after the check: {result.Frames} frames, hardware {result.Hardware}; this PC's check passes: {realHardware}");
                Assert.Equal(0, result.Problem);
                if (realHardware) Assert.True(result.Hardware);
                view.Close();
                PumpFor(300);
            });
        }
        finally
        {
            checkField.SetValue(null, realCheck);
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    private static readonly System.Reflection.BindingFlags Private =
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;

    private static void PumpFor(int milliseconds)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(10); }
    }

    // Parts that can't be written (a full drive, a blocked file) wait for the next turn, and a few in a row turn the
    // replay off with a message instead of starting new parts as fast as they fail.
    [WgcFact]
    public void Parts_that_keep_failing_turn_the_replay_off_instead_of_restarting_at_once()
    {
        if (!ViewRecording.Supported) { Skipped.Because("Windows' video encoder isn't on this PC (an N edition)."); return; }
        string folder = Directory.CreateTempSubdirectory("winscreen-replay-").FullName;
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300), "C81E1E");
        target.Animate(30);
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                using var view = new PipWindow(target.Handle, new WindowController([]))
                    { Pictures = new PictureShelf { RecordingFolder = () => folder, ReplaySeconds = () => 3 } };
                var problems = new List<string>();
                view.Problem += problems.Add;
                view.ShowOnTop();
                view.Location = new Point(900, 200);
                ((System.Windows.Forms.Timer)typeof(PipWindow).GetField("_replayTurn", Private)!.GetValue(view)!).Interval = 1500;
                view.SetReplay(true);
                Assert.True(Desktop.WaitFor(() => view.BackendKind != PipBackendKind.DwmThumbnail, 15000, Application.DoEvents), view.DiagnosticSnapshot);
                var replayFolder = typeof(PipWindow).GetField("_replayFolder", Private)!;
                string own = (string)replayFolder.GetValue(view)!;
                replayFolder.SetValue(view, Path.Combine(Path.GetTempPath(), $"winscreen-missing-{Guid.NewGuid():N}", "parts"));
                Assert.True(Desktop.WaitFor(() => !view.KeepsReplay, 15000, Application.DoEvents), view.DiagnosticSnapshot);
                Assert.NotEmpty(problems);
                long parts = (long)typeof(PipWindow).GetField("_replayOrder", Private)!.GetValue(view)!;
                output.WriteLine($"{parts} parts started; {problems[0]}");
                Assert.InRange(parts, 1, 8);
                PumpFor(1000);
                Assert.Equal(parts, (long)typeof(PipWindow).GetField("_replayOrder", Private)!.GetValue(view)!);
                replayFolder.SetValue(view, own);
                view.Close();
                PumpFor(300);
            });
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    [WgcFact]
    public void A_replay_folder_that_cannot_be_made_leaves_the_replay_off_and_says_why()
    {
        if (!ViewRecording.Supported) { Skipped.Because("Windows' video encoder isn't on this PC (an N edition)."); return; }
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300), "C81E1E");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var view = new PipWindow(target.Handle, new WindowController([]));
            var problems = new List<string>();
            view.Problem += problems.Add;
            view.ShowOnTop();
            view.Location = new Point(900, 200);
            // A standard view uses Windows' thumbnail until the replay asks for capture.
            Assert.Null(view.RecordingRefusedBecause());
            // A file where the folder goes.
            string blocked = Path.Combine(Path.GetTempPath(), $"WinScreen replay {Environment.ProcessId} {view.Handle}");
            File.WriteAllBytes(blocked, []);
            try
            {
                view.SetReplay(true);
                Assert.False(view.KeepsReplay);
                Assert.Single(problems);
            }
            finally { File.Delete(blocked); }
            view.SetReplay(true);
            Assert.True(view.KeepsReplay);
            view.SetReplay(false);
            view.Close();
            PumpFor(300);
        });
    }

    // Exit and sign-out wait for a save still joining before the parts go, and the recordings folder only ever gets the
    // whole video.
    [WgcFact]
    public void Clearing_the_replays_at_exit_waits_for_a_save_and_leaves_one_whole_video()
    {
        if (!ViewRecording.Supported) { Skipped.Because("Windows' video encoder isn't on this PC (an N edition)."); return; }
        string folder = Directory.CreateTempSubdirectory("winscreen-replay-").FullName;
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300), "C81E1E");
        target.Animate(30);
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                using var view = new PipWindow(target.Handle, new WindowController([]))
                    { Pictures = new PictureShelf { RecordingFolder = () => folder, ReplaySeconds = () => 30 } };
                view.ShowOnTop();
                view.Location = new Point(900, 200);
                ((System.Windows.Forms.Timer)typeof(PipWindow).GetField("_replayTurn", Private)!.GetValue(view)!).Interval = 1500;
                view.SetReplay(true);
                Assert.True(Desktop.WaitFor(() => view.BackendKind != PipBackendKind.DwmThumbnail, 15000, Application.DoEvents), view.DiagnosticSnapshot);
                PumpFor(6000);
                Task<string?> saving = view.SaveReplayAsync();
                DateTime end = DateTime.UtcNow.AddSeconds(15);
                while (!saving.IsCompleted && PipWindow.JoinsInFlight == 0 && DateTime.UtcNow < end) Application.DoEvents();
                bool caught = PipWindow.JoinsInFlight > 0;
                PipWindow.ClearOldReplays(ownToo: true);
                if (caught) Assert.True(((Task)typeof(PipWindow).GetField("_replayJoin", Private)!.GetValue(view)!).IsCompleted);
                Assert.True(Desktop.WaitFor(() => saving.IsCompleted, 20000, Application.DoEvents));
                output.WriteLine($"Cleared while the save was joining: {caught}");
                string? saved = saving.Result;
                Assert.NotNull(saved);
                Assert.Equal(saved, Assert.Single(Directory.GetFiles(folder)));
                using (VideoFile video = VideoFile.Read(saved!, index => index == 2)) Assert.True(video.Frames > 0);
                view.SetReplay(false);
                view.Close();
                PumpFor(300);
            });
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }
}
