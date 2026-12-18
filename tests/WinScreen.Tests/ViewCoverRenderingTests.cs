using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using Xunit;

namespace WinScreen.Tests;

// Covers are blurred into the captured frame itself, so the drawing, a copy and a frozen frame all have them, and
// taking one away brings the part back without waiting for the window to change.
[Trait("Category", "RealWindows")]
public sealed class ViewCoverRenderingTests
{
    private static readonly CoverLook Look = CoverLook.Default;

    [WgcFact]
    public void Covered_pixels_are_blurred_in_the_drawing_and_the_copy_and_come_back_when_uncovered()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var destination = new Form { ClientSize = new(140, 110), Location = new(900, 180),
                    StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None, TopMost = true, ShowInTaskbar = false };
                destination.Show();
                Application.DoEvents();
                using var renderer = new D3D11Renderer(destination.Handle, WinScreen.Native.User32.MonitorFromWindow(destination.Handle),
                    new(), new PipDiagnostics(), false);
                var cover = new Rectangle(20, 30, 17, 11);
                var crop = new Rectangle(0, 0, 120, 90);
                // Covers set before the first frame apply to it.
                Assert.False(renderer.SetCovers([cover], Look));
                PipTurnRenderingTests.Load(renderer, 120, 90);
                Check(PipTurnRenderingTests.Draw(renderer, destination, ViewTurn.Upright, crop, crop.Size), [cover]);
                using (Bitmap copy = ReadBack(renderer)) CheckCopy(copy, [cover]);

                // Taken away and changed with no new frame: the part as the frame had it comes back.
                var other = new Rectangle(70, 10, 9, 40);
                Assert.True(renderer.SetCovers([other], Look));
                Check(PipTurnRenderingTests.Draw(renderer, destination, ViewTurn.Upright, crop, crop.Size), [other]);
                // The same covers in a new look (Settings' Cover blur) are drawn again.
                Assert.False(renderer.SetCovers([other], Look));
                Assert.True(renderer.SetCovers([other], Look with { TintPercent = 50 }));
                Assert.False(renderer.SetCovers([other], Look with { TintPercent = 50 }));
                Assert.True(renderer.SetCovers([], Look));
                Check(PipTurnRenderingTests.Draw(renderer, destination, ViewTurn.Upright, crop, crop.Size), []);
                using (Bitmap copy = ReadBack(renderer)) CheckCopy(copy, []);

                // Covered from the first frame on; a new frame is covered as it arrives.
                renderer.SetCovers([cover, other], Look);
                PipTurnRenderingTests.Load(renderer, 120, 90);
                Check(PipTurnRenderingTests.Draw(renderer, destination, ViewTurn.Upright, crop, crop.Size), [cover, other]);
                // Turned, the blur is turned with the picture.
                var turn = new ViewTurn(1, false);
                int[,] turned = PipTurnRenderingTests.Draw(renderer, destination, turn, crop, crop.Size);
                Point inside = turn.ToView(new Point(cover.X + 3, cover.Y + 3), crop.Size);
                Assert.NotEqual(PipTurnRenderingTests.Pattern(cover.X + 3, cover.Y + 3) & 0xFFFFFF, turned[inside.Y + 2, inside.X + 2]);
                destination.Close();
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());

        // Outside the covers the frame as it came; inside, hardly a pixel keeps its own colour, and none is black.
        static void Check(int[,] drawn, Rectangle[] covers) =>
            CheckPixels(120, 90, 1, (x, y) => drawn[y + 2, x + 2], covers);

        static void CheckCopy(Bitmap copy, Rectangle[] covers)
        {
            Assert.Equal(new Size(120, 90), copy.Size);
            CheckPixels(120, 90, 1, (x, y) => copy.GetPixel(x, y).ToArgb() & 0xFFFFFF, covers);
        }

        static void CheckPixels(int width, int height, int step, Func<int, int, int> at, Rectangle[] covers)
        {
            int covered = 0, kept = 0;
            for (int y = 0; y < height; y += step)
                for (int x = 0; x < width; x += step)
                {
                    int source = PipTurnRenderingTests.Pattern(x, y) & 0xFFFFFF, shown = at(x, y);
                    if (!covers.Any(cover => cover.Contains(x, y)))
                    {
                        Assert.True(source == shown, $"({x},{y}) shows {shown:X6}, expected {source:X6}");
                        continue;
                    }
                    covered++;
                    if (shown == source) kept++;
                    Assert.True(shown != 0, $"({x},{y}) is black under a cover");
                }
            if (covered > 0) Assert.True(kept * 4 < covered, $"{kept} of {covered} covered pixels kept their colour");
        }

        static Bitmap ReadBack(D3D11Renderer renderer)
        {
            renderer.BeginReadBack();
            renderer.EndWork();
            for (int i = 0; i < 200; i++)
            {
                if (renderer.TryReadBack() is { } copy) return copy;
                Thread.Sleep(5);
            }
            throw new TimeoutException("The copy never arrived.");
        }
    }

    // The graphics card's blur, as views and windows draw it, leaves text of any size unreadable.
    [WgcTheory]
    [InlineData(14)]
    [InlineData(24)]
    [InlineData(48)]
    [InlineData(96)]
    public void Text_under_a_view_cover_cannot_be_read(int size)
    {
        Bitmap? copy = null, plain = null;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                plain = CoverBlurTests.Text(size);
                Bitmap text = plain;
                using var destination = new Form { ClientSize = new(140, 110), Location = new(900, 180),
                    StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None, TopMost = true, ShowInTaskbar = false };
                destination.Show();
                Application.DoEvents();
                using var renderer = new D3D11Renderer(destination.Handle, WinScreen.Native.User32.MonitorFromWindow(destination.Handle),
                    new(), new PipDiagnostics(), false);
                renderer.SetCovers([new Rectangle(Point.Empty, text.Size)], Look);
                PipTurnRenderingTests.Load(renderer, text.Width, text.Height, (x, y) => text.GetPixel(x, y).ToArgb());
                renderer.BeginReadBack();
                renderer.EndWork();
                for (int i = 0; i < 200 && copy is null; i++)
                {
                    copy = renderer.TryReadBack();
                    if (copy is null) Thread.Sleep(5);
                }
                destination.Close();
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
        using (plain)
        using (copy)
        {
            Assert.NotNull(copy);
            string? read = CoverBlurTests.Read(plain!).GetAwaiter().GetResult();
            if (read is null) { Skipped.Because("Windows has no text recognition here."); return; }
            Assert.Contains("4417", read.Replace(" ", ""));
            CoverBlurTests.AssertUnreadable(CoverBlurTests.Read(copy!).GetAwaiter().GetResult() ?? "");
        }
    }

    [WgcFact]
    public void A_copy_asked_for_as_the_frame_changes_size_arrives_at_the_new_size()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var destination = new Form { ClientSize = new(140, 110), Location = new(900, 180),
                    StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None, TopMost = true, ShowInTaskbar = false };
                destination.Show();
                Application.DoEvents();
                using var renderer = new D3D11Renderer(destination.Handle, WinScreen.Native.User32.MonitorFromWindow(destination.Handle),
                    new(), new PipDiagnostics(), false);
                PipTurnRenderingTests.Load(renderer, 120, 90);
                renderer.BeginReadBack();
                renderer.EndWork();
                PipTurnRenderingTests.Load(renderer, 100, 80);
                renderer.EndWork();
                Bitmap? copy = null;
                for (int i = 0; i < 200 && copy is null; i++)
                {
                    copy = renderer.TryReadBack();
                    if (copy is null) Thread.Sleep(5);
                }
                Assert.NotNull(copy);
                using (copy)
                {
                    Assert.Equal(new Size(100, 80), copy.Size);
                    for (int y = 0; y < 80; y += 7)
                        for (int x = 0; x < 100; x += 7)
                            Assert.Equal(PipTurnRenderingTests.Pattern(x, y) & 0xFFFFFF, copy.GetPixel(x, y).ToArgb() & 0xFFFFFF);
                }
                destination.Close();
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }
}
