using Vortice.Direct3D;
using Vortice.Direct3D11;
using WinScreen.Glass;
using WinScreen.Tests.Support;
using Xunit;
using static Vortice.Direct3D11.D3D11;

namespace WinScreen.Tests;

/// <summary>
/// Windows' player refuses a whole video when it has no decoder for its sound, as for MP3 sound inside an MP4
/// (MF_E_TOPO_CODEC_NOT_FOUND): the owner's wallpaper2.mp4 never showed behind Glass (8 Dec 2026). Its picture now
/// plays without the sound, read frame by frame on the graphics card. The fixture is a one-second 96 x 64 blue video
/// with an MP3 tone, made with ffmpeg (libx264, libmp3lame).
/// </summary>
public sealed class VideoBackdropTests
{
    [GraphicsCardFact]
    public void A_video_whose_sound_windows_cant_play_still_shows_its_picture()
    {
        string file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "video", "mp3-sound.mp4");
        Assert.True(File.Exists(file), file);
        D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport,
            [FeatureLevel.Level_11_0], out ID3D11Device? device, out _, out ID3D11DeviceContext? context).CheckError();
        try
        {
            using var video = new VideoBackdrop(file);
            bool shown = false;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!shown && clock.ElapsedMilliseconds < 5000)
            {
                shown = video.Update(device!, context!);
                Assert.False(video.Failed, "The video was given up.");
                Thread.Sleep(10);
            }
            Assert.True(shown, "No frame came in 5 s.");
            Assert.Equal(new Size(96, 64), video.Size);

            // It goes on: a later frame comes, and round again after its one second.
            int frames = 1;
            clock.Restart();
            while (clock.ElapsedMilliseconds < 2500)
            {
                if (video.Update(device!, context!)) frames++;
                Thread.Sleep(10);
            }
            Assert.False(video.Failed);
            Assert.False(video.Ended);
            Assert.InRange(frames, 15, 40); // 10 frames a second for 2.5 s, looping.
        }
        finally
        {
            context!.Dispose();
            device!.Dispose();
        }
    }
}
