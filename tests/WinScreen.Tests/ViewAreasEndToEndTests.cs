using WinScreen.Pip;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

// A view of two parts of a real window shows them side by side, and its copies do; it is watch-only and upright
// while it has them, and a new crop brings it back to one part.
[Trait("Category", "RealWindows")]
public sealed class ViewAreasEndToEndTests
{
    [WgcFact]
    public void A_view_of_two_parts_shows_them_side_by_side_and_its_copies_do()
    {
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300), "C81E1E,1EB446,1E64C8,DCDCDC");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var red = Color.FromArgb(0xC8, 0x1E, 0x1E);
            var blue = Color.FromArgb(0x1E, 0x64, 0xC8);
            using var view = new PipWindow(target.Handle, new WindowController([])) { AllowInteractive = true };
            view.ShowOnTop();
            view.Location = new Point(900, 160);
            Application.DoEvents();
            // The first stripe and the third, each 80 wide.
            view.SetAreas([new Rectangle(10, 10, 80, 280), new Rectangle(210, 10, 80, 280)]);
            Assert.True(view.HasAreas);
            Assert.False(view.CanInteract);
            Assert.True(Desktop.WaitFor(() => view.BackendKind != PipBackendKind.DwmThumbnail, 15000, Application.DoEvents), view.DiagnosticSnapshot);
            Assert.InRange(view.Width / (double)view.Height, 0.5, 0.7);
            Rectangle Spot(double across) => new((int)(view.Left + view.Width * across) - 3, view.Top + view.Height / 2 - 3, 6, 6);
            Assert.True(Desktop.WaitFor(() => Desktop.IsNear(Desktop.ColorOnScreen(Spot(0.25)), red) &&
                Desktop.IsNear(Desktop.ColorOnScreen(Spot(0.75)), blue), 4000, Application.DoEvents),
                $"{Desktop.ColorOnScreen(Spot(0.25))} {Desktop.ColorOnScreen(Spot(0.75))} {view.DiagnosticSnapshot}");

            Task<Bitmap?> taking = view.TakePictureAsync();
            Assert.True(Desktop.WaitFor(() => taking.IsCompleted, 5000, Application.DoEvents));
            using (Bitmap picture = taking.Result!)
            {
                Assert.Equal(new Size(80 + ViewAreas.Gap + 80, 280), picture.Size);
                Assert.True(Desktop.IsNear(picture.GetPixel(40, 140), red));
                Assert.True(Desktop.IsNear(picture.GetPixel(80 + ViewAreas.Gap + 40, 140), blue));
            }

            view.SetTurn(ViewTurn.Upright.RotatedRight);
            Application.DoEvents();
            Assert.True(view.Turn.IsUpright);
            Assert.Equal(2, view.CurrentPreset("two").Areas is { } kept ? kept.Count + 1 : 1);

            view.SetCrop(new Rectangle(210, 10, 80, 280));
            Assert.False(view.HasAreas);
            Assert.True(view.CanInteract);
            Assert.True(Desktop.WaitFor(() => Desktop.IsNear(Desktop.ColorOnScreen(Spot(0.25)), blue), 4000, Application.DoEvents));
            Assert.Equal(ViewTurn.Upright.RotatedRight, view.RequestedTurn);
        });
    }
}
