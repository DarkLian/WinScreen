using Vortice.Direct3D;
using Vortice.Direct3D11;
using WinScreen.Glass;
using WinScreen.Tests.Support;
using Xunit;
using static Vortice.Direct3D11.D3D11;

namespace WinScreen.Tests;

/// <summary>
/// Windows' player refuses a whole video when it has no decoder for one of its streams: the owner's wallpaper1.mp4 and
/// wallpaper2.mp4 (MP3 sound inside an MP4, made by another tool) failed with MF_E_TOPO_CODEC_NOT_FOUND and never
/// showed behind Glass (8 Dec 2026). VideoBackdrop then plays the picture alone with SilentVideo. MP3-in-MP4 files made
/// with ffmpeg play in Windows' player, so no made-up file reaches the fallback: these tests drive SilentVideo itself on
/// the fixture, a one-second 96 x 64 blue video at 10 frames a second with an MP3 tone (ffmpeg, libx264, libmp3lame).
/// The fallback on the owner's own file was checked with a probe on the Windows 11 host.
/// </summary>
public sealed class VideoBackdropTests
{
    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "Fixtures", "video", "blue-tone.mp4");

    private static void WithDevice(Action<ID3D11Device> run)
    {
        Assert.True(File.Exists(Fixture), Fixture);
        D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport,
            [FeatureLevel.Level_11_0], out ID3D11Device? device, out _, out ID3D11DeviceContext? context).CheckError();
        try { run(device!); }
        finally
        {
            context!.Dispose();
            device!.Dispose();
        }
    }

    private static int FramesFor(SilentVideo video, int milliseconds)
    {
        int frames = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < milliseconds)
        {
            if (video.Next() is var (_, _, owner)) { owner.Dispose(); frames++; }
            Thread.Sleep(10);
        }
        return frames;
    }

    [GraphicsCardFact]
    public void The_picture_alone_plays_round_and_round_and_holds_while_paused() => WithDevice(device =>
    {
        using var video = new SilentVideo(Fixture, device, speed: 100, once: false);
        Assert.Equal(new Size(96, 64), video.FrameSize);
        int frames = FramesFor(video, 2500);
        Assert.InRange(frames, 15, 40); // 10 frames a second for 2.5 s, starting over after each second.
        Assert.False(video.Ended);

        video.Pause(true);
        FramesFor(video, 300); // A frame already due may still come.
        Assert.Equal(0, FramesFor(video, 600));
        video.Pause(false);
        Assert.True(FramesFor(video, 600) > 0);
    });

    [GraphicsCardFact]
    public void Played_once_it_ends_and_at_twice_the_speed_it_ends_sooner() => WithDevice(device =>
    {
        using var video = new SilentVideo(Fixture, device, speed: 200, once: true);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!video.Ended && clock.ElapsedMilliseconds < 3000)
        {
            if (video.Next() is var (_, _, owner)) owner.Dispose();
            Thread.Sleep(10);
        }
        Assert.True(video.Ended, "A one-second video played once at 200% didn't end in 3 s.");
        Assert.InRange(clock.ElapsedMilliseconds, 300, 1500);
    });

    [GraphicsCardFact]
    public void A_video_shows_behind_glass_one_way_or_the_other() => WithDevice(device =>
    {
        using ID3D11DeviceContext context = device.ImmediateContext;
        using var video = new VideoBackdrop(Fixture);
        bool shown = false;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!shown && clock.ElapsedMilliseconds < 5000)
        {
            shown = video.Update(device, context);
            Assert.False(video.Failed, "The video was given up.");
            Thread.Sleep(10);
        }
        Assert.True(shown, "No frame came in 5 s.");
        Assert.Equal(new Size(96, 64), video.Size);
    });
}
