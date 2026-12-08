using WinScreen.Pip;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

// A view of a real window tells when that window's picture changes, and when it then keeps still; a covered part
// changing doesn't count.
[Trait("Category", "RealWindows")]
public sealed class ViewChangeAlertTests
{
    [WgcFact]
    public void A_view_tells_when_its_window_changes_and_when_it_then_keeps_still()
    {
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300), "1E64C8");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            void Pump(int milliseconds)
            {
                DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
                while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(10); }
            }
            using var view = new PipWindow(target.Handle, new WindowController([]));
            var said = new List<string>();
            view.ChangeSeen += said.Add;
            view.ShowOnTop();
            view.Location = new Point(900, 200);
            // Set to the compositor's picture: watching brings capture, as recording does.
            view.WatchForChange(new ChangeAlert(ChangeAlert.Kind.Changes));
            Assert.True(Desktop.WaitFor(() => view.BackendKind != PipBackendKind.DwmThumbnail, 15000, Application.DoEvents), view.DiagnosticSnapshot);
            Pump(1500);
            Assert.Empty(said);
            target.SetColors("C81E1E");
            Assert.True(Desktop.WaitFor(() => said.Count == 1, 5000, Application.DoEvents), view.DiagnosticSnapshot);
            Assert.Null(view.ChangeAlert);
            Assert.Contains("WinScreen test target", said[0]);

            view.WatchForChange(new ChangeAlert(ChangeAlert.Kind.StopsChanging, 1));
            Pump(800);
            target.SetColors("1EB446");
            Assert.True(Desktop.WaitFor(() => said.Count == 2, 6000, Application.DoEvents), view.DiagnosticSnapshot);
            Assert.Null(view.ChangeAlert);

            // All of the window covered: a change under the cover is never seen.
            view.SetCovers([new Rectangle(0, 0, 4000, 4000)]);
            Pump(500);
            view.WatchForChange(new ChangeAlert(ChangeAlert.Kind.Changes));
            Pump(1200);
            target.SetColors("C81E1E");
            Pump(2500);
            Assert.Equal(2, said.Count);
            view.WatchForChange(null);
        });
    }

    // The alert is about the window: zooming into the view or covering part of it changes the picture, but the window
    // didn't change, so nothing is said until it does.
    [WgcFact]
    public void Zooming_or_covering_the_view_is_not_a_change_of_its_window()
    {
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300), "1E64C8");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            void Pump(int milliseconds)
            {
                DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
                while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(10); }
            }
            using var view = new PipWindow(target.Handle, new WindowController([]));
            var said = new List<string>();
            view.ChangeSeen += said.Add;
            view.ShowOnTop();
            view.Location = new Point(900, 200);
            view.WatchForChange(new ChangeAlert(ChangeAlert.Kind.Changes));
            Assert.True(Desktop.WaitFor(() => view.BackendKind != PipBackendKind.DwmThumbnail, 15000, Application.DoEvents), view.DiagnosticSnapshot);
            Pump(1500);
            view.ZoomAt(new PointF(0.2f, 0.2f), 2);
            Pump(2000);
            view.SetCovers([new Rectangle(0, 0, 120, 4000)]);
            Pump(2000);
            Assert.Empty(said);
            target.SetColors("C81E1E");
            Assert.True(Desktop.WaitFor(() => said.Count == 1, 5000, Application.DoEvents), view.DiagnosticSnapshot);
            view.WatchForChange(null);
        });
    }
}
