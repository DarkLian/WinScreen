using System.Numerics;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using Xunit;

namespace WinScreen.Tests;

// The view draws its look after scaling, as ViewLook.Apply says, on both the compute and the raster path: each pixel
// drawn with a look is the plain drawing's pixel with the look applied. The drawing keeps full precision and the check
// starts from 8-bit pixels, so it allows what half a level either way becomes (a lot, near black, for brightness).
[Trait("Category", "RealWindows")]
public sealed class PipLookRenderingTests
{
    [WgcTheory]
    [InlineData(true, 257, 193, 109, 79)]
    [InlineData(false, 257, 193, 109, 79)]
    [InlineData(true, 113, 83, 113, 83)]
    [InlineData(false, 61, 47, 150, 113)]
    public void A_view_draws_its_look_over_the_plain_picture(bool compute, int width, int height, int targetWidth, int targetHeight)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                int side = Math.Max(targetWidth, targetHeight) + 4;
                using var destination = new Form { ClientSize = new(side, side), Location = new(900, 180),
                    StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None, TopMost = true, ShowInTaskbar = false };
                destination.Show();
                Application.DoEvents();
                using var renderer = new D3D11Renderer(destination.Handle, WinScreen.Native.User32.MonitorFromWindow(destination.Handle),
                    new(), new PipDiagnostics(), false, compute) { ViewScaling = PipScaling.Auto };
                PipTurnRenderingTests.Load(renderer, width + 12, height + 10);
                var crop = new Rectangle(5, 3, width, height);
                var size = new Size(targetWidth, targetHeight);
                int[,] plain = PipTurnRenderingTests.Draw(renderer, destination, ViewTurn.Upright, crop, size);
                foreach (ViewLook look in new[] { new ViewLook(Dark: true), new ViewLook(Brightness: 60), new ViewLook(Contrast: -40), new ViewLook(-35, 45, true) })
                {
                    renderer.Look = look;
                    int[,] looked = PipTurnRenderingTests.Draw(renderer, destination, ViewTurn.Upright, crop, size);
                    int wrong = 0;
                    string first = "";
                    for (int y = 2; y < targetHeight + 2; y++)
                        for (int x = 2; x < targetWidth + 2; x++)
                        {
                            int p = plain[y, x], q = looked[y, x];
                            var shown = new Vector3(p >> 16 & 255, p >> 8 & 255, p & 255);
                            // At 1:1 Dark reads the five pixels across, as on the window; scaled, the pixel alone.
                            Vector3 across = shown;
                            if (targetWidth == width && targetHeight == height)
                            {
                                across = Vector3.Zero;
                                for (int k = -2; k <= 2; k++)
                                {
                                    int n = plain[y, Math.Clamp(x + k, 2, targetWidth + 1)];
                                    across += new Vector3(n >> 16 & 255, n >> 8 & 255, n & 255);
                                }
                                across /= 5;
                            }
                            Vector3 low = look.Apply((shown - new Vector3(0.5f)) / 255f, across / 255f) * 255f,
                                high = look.Apply((shown + new Vector3(0.5f)) / 255f, across / 255f) * 255f;
                            Vector3 expected = look.Apply(shown / 255f, across / 255f) * 255f;
                            bool Near(int actual, float a, float b) => actual >= Math.Min(a, b) - 3 && actual <= Math.Max(a, b) + 3;
                            if (Near(q >> 16 & 255, low.X, high.X) && Near(q >> 8 & 255, low.Y, high.Y) && Near(q & 255, low.Z, high.Z)) continue;
                            if (wrong++ == 0) first = $"({x},{y}) {q:X6}, expected {expected} from {p:X6}";
                        }
                    Assert.True(wrong == 0, $"{look}, compute {compute}: {wrong} pixels differ; first {first}");
                }
                destination.Close();
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }
}
