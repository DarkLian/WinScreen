using System.Diagnostics;
using WinScreen.Pip;
using WinScreen.Tests.Support;
using Xunit;

namespace WinScreen.Tests;

// 8 Dec 2026, owner: a view keeps its last 30 seconds in short parts, joined into one video when saved.
public sealed class VideoJoinTests(Xunit.Abstractions.ITestOutputHelper output)
{
    // Parts of the user's screen don't stay in the temporary folder: a dead WinScreen's at the next start, this one's at
    // its exit or sign-out (the reviewer, 8 Dec: they stayed after every exit).
    [Fact]
    public void Replay_folders_go_once_their_WinScreen_has_ended()
    {
        using var ended = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit") { CreateNoWindow = true, UseShellExecute = false })!;
        ended.WaitForExit();
        string dead = Path.Combine(Path.GetTempPath(), $"WinScreen replay {ended.Id} 1"),
            own = Path.Combine(Path.GetTempPath(), $"WinScreen replay {Environment.ProcessId} 1");
        try
        {
            foreach (string folder in new[] { dead, own })
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "000001.mp4"), "part");
            }
            PipWindow.ClearOldReplays();
            Assert.False(Directory.Exists(dead));
            Assert.True(Directory.Exists(own));
            PipWindow.ClearOldReplays(ownToo: true);
            Assert.False(Directory.Exists(own));
        }
        finally
        {
            foreach (string folder in new[] { dead, own })
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    // One second of one color from Windows' own encoder.
    private static async Task<RecordingResult> Part(string path, int rgb, int width = 320)
    {
        var recording = new ViewRecording(path, softwareOnly: true);
        Size size = recording.FrameSize(new Size(width, 240), 30);
        var frame = new byte[size.Width * size.Height * 4];
        for (int at = 0; at < frame.Length; at += 4)
        {
            frame[at] = (byte)rgb; frame[at + 1] = (byte)(rgb >> 8); frame[at + 2] = (byte)(rgb >> 16); frame[at + 3] = 255;
        }
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(1))
        {
            if (recording.Rent() is { } buffer) { frame.CopyTo(buffer, 0); recording.Deliver(buffer); }
            Thread.Sleep(20);
        }
        recording.Finish();
        return await recording.Completion.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task Parts_join_into_one_video_one_after_another_without_encoding_again()
    {
        if (!ViewRecording.Supported) { Skipped.Because("Windows' video encoder isn't on this PC (an N edition)."); return; }
        string folder = Directory.CreateTempSubdirectory("winscreen-join-").FullName;
        try
        {
            RecordingResult red = await Part(Path.Combine(folder, "1.mp4"), 0xC81E1E), blue = await Part(Path.Combine(folder, "2.mp4"), 0x1E1EC8);
            Assert.NotNull(red.File);
            Assert.NotNull(blue.File);
            string joined = Path.Combine(folder, "joined.mp4");
            VideoJoin.Join([red.File!, blue.File!], joined);
            using VideoFile video = VideoFile.Read(joined, index => index == 3 || index == red.Frames + 3);
            output.WriteLine($"{red.Frames} + {blue.Frames} frames, joined {video.Frames}, last at {video.Times[^1] / 1e7:0.00} s");
            Assert.Equal(red.Frames + blue.Frames, video.Frames);
            for (int i = 1; i < video.Times.Count; i++) Assert.True(video.Times[i] > video.Times[i - 1], $"Frame {i} isn't after the one before.");
            Assert.InRange(video.Times[^1] / 1e7, 1.7, 2.4);
            Color first = video.Kept[0].Picture.GetPixel(100, 100), second = video.Kept[1].Picture.GetPixel(100, 100);
            Assert.True(first.R > 150 && first.B < 90, first.ToString());
            Assert.True(second.B > 150 && second.R < 90, second.ToString());
        }
        finally { Directory.Delete(folder, true); }
    }

    // A crop, a turn or another display between parts changes the picture's shape: only the newest parts that match
    // are joined.
    [Fact]
    public async Task Only_the_newest_parts_of_one_shape_are_joined()
    {
        if (!ViewRecording.Supported) { Skipped.Because("Windows' video encoder isn't on this PC (an N edition)."); return; }
        string folder = Directory.CreateTempSubdirectory("winscreen-join-").FullName;
        try
        {
            RecordingResult wide = await Part(Path.Combine(folder, "1.mp4"), 0xC81E1E, 480),
                first = await Part(Path.Combine(folder, "2.mp4"), 0x1EC81E), second = await Part(Path.Combine(folder, "3.mp4"), 0x1E1EC8);
            string[] parts = [wide.File!, first.File!, second.File!];
            Assert.Equal([first.File!, second.File!], VideoJoin.Joinable(parts));
            Assert.Equal([second.File!], VideoJoin.Joinable([first.File!, wide.File!, second.File!]));
            Assert.Empty(VideoJoin.Joinable([]));
            string joined = Path.Combine(folder, "joined.mp4");
            VideoJoin.Join(VideoJoin.Joinable(parts), joined);
            using VideoFile video = VideoFile.Read(joined, index => index == 3);
            Assert.Equal(first.Frames + second.Frames, video.Frames);
            Assert.Equal(new Size(320, 240), video.Size);
            Color start = video.Kept[0].Picture.GetPixel(100, 100);
            Assert.True(start.G > 150 && start.R < 90, start.ToString());
        }
        finally { Directory.Delete(folder, true); }
    }
}
