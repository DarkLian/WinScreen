using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

public sealed class TaskbarViewGeometryTests
{
    [Theory]
    [InlineData(400, 300, 200, 120, 160, 120)]
    [InlineData(300, 600, 200, 120, 60, 120)]
    [InlineData(10, 10, 200, 120, 120, 120)]
    [InlineData(0, 10, 200, 120, 200, 120)]
    public void A_preview_keeps_its_shape_inside_what_Windows_asked_for(int width, int height, int limitWidth, int limitHeight, int expectedWidth, int expectedHeight) =>
        Assert.Equal(new Size(expectedWidth, expectedHeight), PipGeometry.FitInside(new Size(width, height), new Size(limitWidth, limitHeight)));

    [Fact]
    public void Minimized_views_and_minimized_originals_stay_on_the_taskbar_unless_turned_off()
    {
        PipViewPreferences fresh = AppSettings.Parse("{}").PipViews;
        Assert.True(fresh.MinimizeToTaskbar && fresh.KeepMinimizedOriginalsOnTaskbar);
        // Settings saved with either off keep it off.
        PipViewPreferences saved = AppSettings.Parse("""{"PipViews":{"MinimizeToTaskbar":false,"KeepMinimizedOriginalsOnTaskbar":false}}""").PipViews;
        Assert.False(saved.MinimizeToTaskbar || saved.KeepMinimizedOriginalsOnTaskbar);
    }
}

[Trait("Category", "RealWindows")]
public sealed class TaskbarViewTests
{
    private const int WM_SYSCOMMAND = 0x0112, SC_RESTORE = 0xF120, Thumbnail = 0x0323, LivePreview = 0x0326, WM_CLOSE = 0x0010;

    private static void Pump(int milliseconds)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < end)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }

    private static PipWindow Open(nint source, bool taskbar = true)
    {
        var view = new PipWindow(source, new WindowController([]));
        view.ApplyViewPreferences(new PipViewPreferences { MinimizeToTaskbar = taskbar });
        view.ShowOnTop();
        Pump(150);
        return view;
    }

    [Fact]
    public void A_minimized_view_has_one_button_uses_no_backend_and_comes_back_in_place()
    {
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300));
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using PipWindow view = Open(target.Handle);
            view.Location = new Point(700, 200);
            Rectangle place = view.Bounds;
            nint focus = User32.GetForegroundWindow();
            view.SuspendView();
            Pump(200);
            PipTaskbarProxy proxy = view.TaskbarProxy!;
            nint button = proxy.Handle;
            Assert.True(User32.IsIconic(button));
            Assert.Equal(view.Text.Replace(Localization.UiText.T("pip.titlePrefix"), ""), proxy.Text);
            Assert.False(view.Visible);
            Assert.Equal(PipSessionState.Stopped, view.BackendState);
            Assert.Equal(focus, User32.GetForegroundWindow());

            // Windows refuses larger pictures until the taskbar has really asked for one, which takes a hover.
            User32.SendMessageTimeout(button, Thumbnail, 0, (32 << 16) | 32, 2, 1000, out _);
            Assert.True(proxy.LastPreviewResult == 0, $"Thumbnail: {proxy.LastPreviewResult:X}");
            User32.SendMessageTimeout(button, LivePreview, 0, 0, 2, 1000, out _);
            Assert.True(proxy.LastPreviewResult == 0, $"Live preview: {proxy.LastPreviewResult:X}");

            User32.SendMessageTimeout(button, WM_SYSCOMMAND, SC_RESTORE, 0, 2, 1000, out _);
            Pump(200);
            Assert.False(view.IsSuspended);
            Assert.True(view.Visible);
            Assert.Equal(place, view.Bounds);
            Assert.Null(view.TaskbarProxy);
            Assert.False(User32.IsWindow(button));
            view.Close();
        });
    }

    [Fact]
    public void A_view_hidden_from_sharing_previews_its_icon_not_what_is_behind_it()
    {
        // Reading the screen goes through a window kept out of capture, so the picture taken at minimize would have been
        // whatever was behind the view.
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300));
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using PipWindow view = Open(target.Handle);
            bool PreviewIsIcon()
            {
                view.SuspendView();
                Pump(200);
                PipTaskbarProxy proxy = view.TaskbarProxy!;
                User32.SendMessageTimeout(proxy.Handle, Thumbnail, 0, (32 << 16) | 32, 2, 1000, out _);
                Assert.True(proxy.LastPreviewResult == 0, $"Thumbnail: {proxy.LastPreviewResult:X}");
                bool icon = proxy.LastPreviewWasIcon;
                User32.SendMessageTimeout(proxy.Handle, WM_SYSCOMMAND, SC_RESTORE, 0, 2, 1000, out _);
                Pump(200);
                Assert.True(view.Visible);
                return icon;
            }
            Assert.False(PreviewIsIcon(), "A view in capture previews its own picture.");
            view.SetHiddenFromSharing(true);
            Assert.True(view.OutOfScreenCapture);
            Assert.True(PreviewIsIcon(), "A view out of capture must preview its icon.");
            view.Close();
        });
    }

    [Fact]
    public void Closing_the_button_closes_the_view_and_leaves_no_button_behind()
    {
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300));
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            PipWindow view = Open(target.Handle);
            view.SuspendView();
            nint button = view.TaskbarProxy!.Handle;
            User32.SendMessageTimeout(button, WM_CLOSE, 0, 0, 2, 1000, out _);
            Pump(200);
            Assert.True(view.IsDisposed);
            Assert.False(User32.IsWindow(button));
        });
    }

    [Fact]
    public void A_view_that_cant_close_from_its_button_keeps_the_button()
    {
        // A hung original can't be shown again, so the view refuses to close and stays minimized: before, the button went
        // all the same and the view was left with no way back.
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300));
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            var view = new PipWindow(target.Handle, windows);
            bool hung = false;
            try
            {
                view.ApplyViewPreferences(new PipViewPreferences { MinimizeToTaskbar = true });
                view.ShowOnTop();
                Pump(150);
                view.SetOriginalHidden(true);
                view.SuspendView();
                Pump(100);
                PipTaskbarProxy proxy = view.TaskbarProxy!;
                nint button = proxy.Handle;
                target.Hang();
                hung = true;
                User32.SendMessageTimeout(button, WM_CLOSE, 0, 0, 2, 5000, out _);
                Pump(200);
                Assert.False(view.IsDisposed, "The view should have refused to close while its original is hung.");
                Assert.True(User32.IsWindow(button), "The view is still there, so its button must stay.");
                Assert.Same(proxy, view.TaskbarProxy);

                target.Unhang();
                hung = false;
                User32.SendMessageTimeout(button, WM_CLOSE, 0, 0, 2, 5000, out _);
                Pump(200);
                Assert.True(view.IsDisposed);
                Assert.False(User32.IsWindow(button));
            }
            finally
            {
                if (hung) target.Unhang();
                if (!view.IsDisposed) view.Close();
                windows.RestoreAll();
            }
        });
    }

    [Fact]
    public void Windows_asking_before_a_sign_out_neither_closes_the_view_nor_is_refused_by_its_button()
    {
        // The question comes before every sign-out, which another app can still call off. The button used to close its
        // view on the question alone; and with a view that can't close, refusing would hold the sign-out up.
        const int WM_QUERYENDSESSION = 0x0011;
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300));
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using PipWindow view = Open(target.Handle);
            view.SuspendView();
            nint button = view.TaskbarProxy!.Handle;
            Assert.True(User32.SendMessageTimeout(button, WM_QUERYENDSESSION, 0, 0, 2, 5000, out nint answer) != 0);
            Pump(200);
            Assert.NotEqual((nint)0, answer);
            Assert.False(view.IsDisposed);
            Assert.True(User32.IsWindow(button));
            view.Close();
        });
    }

    [Fact]
    public void A_view_closed_by_its_owner_takes_its_button_with_it()
    {
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300));
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            PipWindow view = Open(target.Handle);
            view.SuspendView();
            nint button = view.TaskbarProxy!.Handle;
            view.Close();
            Pump(100);
            Assert.False(User32.IsWindow(button));
        });
    }

    [Fact]
    public void With_the_option_off_a_minimized_view_has_no_button()
    {
        using var target = new TargetProcess(new Rectangle(240, 160, 400, 300));
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using PipWindow view = Open(target.Handle, taskbar: false);
            view.SuspendView();
            Assert.Null(view.TaskbarProxy);
            view.Close();
        });
    }
}
