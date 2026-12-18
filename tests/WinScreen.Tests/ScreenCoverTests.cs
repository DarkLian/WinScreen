using System.Diagnostics;
using WinScreen.Glass;
using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using Xunit;

namespace WinScreen.Tests;

// Cover part of the screen as Windows' own blur of what is under it (Windows 11 with Transparency effects on): text under
// it can't be read on the screen or in a capture of the display, as a call shares it; clicks reach the window under it;
// the blur follows that window; the cover's colour is drawn over it; and covers turn into pictures when Windows stops
// blurring. Where Windows doesn't blur here, the tests say so and return.
[Trait("Category", "RealWindows")]
public sealed class ScreenCoverTests
{
    private static readonly int[] Sizes = [14, 24, 48, 96];
    private static readonly Rectangle Spot = new(300, 220, 420, 300);
    private static readonly string Stripes = string.Join(",", Enumerable.Repeat("000000,FFFFFF", 10));

    private sealed class TextPage : Form
    {
        internal TextPage(Rectangle bounds)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.White;
            Bounds = bounds;
        }

        internal static int BandTop(int index) => Sizes.Take(index).Sum(size => size * 2 + 20);

        internal static int AllBands => BandTop(Sizes.Length);

        protected override void OnPaint(PaintEventArgs e)
        {
            for (int i = 0; i < Sizes.Length; i++)
            {
                using var font = new Font("Segoe UI", Sizes[i], GraphicsUnit.Pixel);
                TextRenderer.DrawText(e.Graphics, CoverBlurTests.Secret, font, new Point(40, BandTop(i) + Sizes[i] / 2), Color.Black);
            }
        }
    }

    private static void Pump(Func<bool> until, int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < milliseconds && !until())
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }

    private static Bitmap FromScreen(Rectangle area)
    {
        var picture = new Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using Graphics graphics = Graphics.FromImage(picture);
        graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
        return picture;
    }

    // As a call shares the screen: a capture of the whole display, cut to the area.
    private static Bitmap? Shared(Rectangle area)
    {
        Screen display = Screen.FromRectangle(area);
        var source = new ScreenPipSource(display.DeviceName, null);
        var captured = Task.Run(() => ViewPicture.CaptureOnce(source, source.SurfaceSize)).GetAwaiter().GetResult();
        if (captured is not { } frame) return null;
        using (frame.Picture)
            return frame.Picture.Clone(area with { X = area.X - display.Bounds.X, Y = area.Y - display.Bounds.Y }, frame.Picture.PixelFormat);
    }

    private static string? Read(Bitmap picture) => Task.Run(() => CoverBlurTests.Read(picture)).GetAwaiter().GetResult();

    private static bool Grey(Color color) => color.R is > 40 and < 235 && color.G is > 40 and < 235;

    private static bool Plain(Color color) => color.R is < 25 or > 230;

    private static Rectangle StripeAt(nint window, int x, int y)
    {
        Assert.True(User32.GetClientRect(window, out Rect client));
        var corner = new NativePoint();
        Assert.True(User32.ClientToScreen(window, ref corner));
        int width = (client.Right - client.Left) / 20;
        int stripe = Math.Clamp(x / width, 0, 19);
        return new Rectangle(corner.X + stripe * width + width / 2 - 1, corner.Y + y - 1, 3, 3);
    }

    [Fact]
    public void Text_under_a_screen_cover_Windows_blurs_cannot_be_read_on_screen_or_in_a_capture_of_the_display()
    {
        if (!Translucency.BlursBehind()) { Skipped.Because("Windows doesn't blur behind windows here."); return; }
        var page = new Rectangle(200, 150, 1300, TextPage.AllBands);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var text = new TextPage(page);
            text.Show();
            Desktop.GainForegroundRights();
            Desktop.Activate(text.Handle);
            Pump(() => false, 300);
            using (Bitmap plain = FromScreen(page))
            {
                string? read = Read(plain);
                if (read is null) { Skipped.Because("Windows has no text recognition here."); return; }
                Assert.Contains("4417", read.Replace(" ", ""));
            }
            using var screen = new ScreenCovers();
            screen.Add(page);
            Assert.Equal(1, screen.LiveCount);
            Pump(() => false, 500);
            using Bitmap seen = FromScreen(page);
            using Bitmap? shared = Shared(page);
            Assert.NotNull(shared);
            string folder = Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") ?? "";
            if (folder.Length > 0)
            {
                Directory.CreateDirectory(folder);
                shared!.Save(Path.Combine(folder, "screen-cover-windows-blur.png"));
            }
            for (int i = 0; i < Sizes.Length; i++)
            {
                var band = new Rectangle(0, TextPage.BandTop(i), page.Width, Sizes[i] * 2 + 20);
                foreach (Bitmap picture in new[] { seen, shared! })
                {
                    using Bitmap part = picture.Clone(band, picture.PixelFormat);
                    CoverBlurTests.AssertUnreadable(Read(part) ?? "");
                }
            }
            // Blurred, not painted over: the 96 px line still darkens the cover a little where it runs.
            Color under = Desktop.ColorOnScreen(new Rectangle(page.X + 60, page.Y + TextPage.BandTop(3) + 80, 300, 40));
            Color beside = Desktop.ColorOnScreen(new Rectangle(page.X + 1000, page.Y + TextPage.BandTop(3) + 80, 200, 40));
            Assert.True(beside.R - under.R > 8, $"{under} under the text, {beside} beside it");
            Assert.True(beside.R > 150, $"{beside}: the cover is dark over a white page");
        });
    }

    [Fact]
    public void A_screen_cover_Windows_blurs_lets_clicks_through_follows_the_window_and_takes_its_colour()
    {
        if (!Translucency.BlursBehind()) { Skipped.Because("Windows doesn't blur behind windows here."); return; }
        using var target = new TargetProcess(Spot, Stripes);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            target.RecordMessages();
            using var screen = new ScreenCovers();
            Rectangle middle = StripeAt(target.Handle, 210, 150);
            Color Middle() => Desktop.ColorOnScreen(middle);
            Assert.True(Plain(Middle()));
            // Windows makes a window always on top only for the program in front, as WinScreen is after the tray menu,
            // its shortcut or the cover editor: so is this one, through a small window of its own away from the target.
            using var own = new Form { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                Bounds = new Rectangle(Spot.Right + 40, Spot.Bottom + 40, 40, 40) };
            own.Show();
            Desktop.Activate(own.Handle);
            screen.Add(Rectangle.Inflate(Spot, -40, -40));
            Assert.Equal(1, screen.LiveCount);
            Pump(() => Grey(Middle()), 1000);
            Assert.True(Grey(Middle()), $"{Middle()} under the screen cover");

            var click = new Point(middle.X + 1, middle.Y + 1);
            Desktop.ClickOn(click, target.Handle);
            string? report = null;
            for (int i = 0; i < 30 && report?.StartsWith("click") != true; i++) report = target.NextReport(100);
            Assert.StartsWith("click", report ?? "");

            target.SetColors(string.Join(",", Enumerable.Repeat("E8453C", 20)));
            Pump(() => Middle() is { R: > 150 } red && red.R - red.G > 50, 1000);
            Assert.True(Middle() is { R: > 150 } now && now.R - now.G > 50, $"{Middle()}: the blur didn't follow the window turning red");
            target.SetColors(Stripes);
            Pump(() => Grey(Middle()) && Middle().R - Middle().G < 20, 1000);

            screen.CoverLook = CoverLook.Default with { Tint = Color.FromArgb(0, 0, 255), TintPercent = 100 };
            Pump(() => Middle() is { B: > 200, R: < 30 }, 1000);
            Assert.True(Middle() is { B: > 200, R: < 30 }, $"{Middle()} with a full blue tint");
            screen.CoverLook = CoverLook.Default with { Tint = Color.FromArgb(0, 0, 0), TintPercent = 60 };
            Pump(() => Middle().R is > 15 and < 80, 1000);
            Assert.True(Middle().R is > 15 and < 80, $"{Middle()} with 60% black");

            screen.RemoveAll();
            Pump(() => Plain(Middle()), 1000);
            Assert.True(Plain(Middle()), $"{Middle()} after the screen cover went");
        });
    }

    // Marked in the editor, which is over the whole display: once it closes, the cover shows the window under it as it is
    // now, here turned red while the editor was open, without waiting for the window to change again.
    [Fact]
    public void A_screen_cover_marked_in_the_editor_shows_the_window_as_it_is_when_the_editor_closes()
    {
        if (!Translucency.BlursBehind()) { Skipped.Because("Windows doesn't blur behind windows here."); return; }
        using var target = new TargetProcess(Spot, Stripes);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            using var screen = new ScreenCovers();
            Rectangle middle = StripeAt(target.Handle, 210, 150);
            Color Middle() => Desktop.ColorOnScreen(middle);
            Desktop.MoveMouse(new Point(Spot.Right + 60, Spot.Bottom + 60));
            screen.Edit();
            var editor = (WinScreen.Windows.KeptAreaOverlay?)typeof(ScreenCovers).GetField("_editing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(screen);
            Assert.NotNull(editor);
            Pump(() => false, 300);
            target.SetColors(string.Join(",", Enumerable.Repeat("E8453C", 20)));
            Pump(() => false, 300);
            Rectangle display = Screen.FromPoint(Cursor.Position).Bounds;
            Rectangle area = Rectangle.Inflate(Spot, -40, -40);
            editor!.Choose(area with { X = area.X - display.X, Y = area.Y - display.Y }, Point.Empty);
            typeof(WinScreen.Windows.KeptAreaOverlay).GetMethod("Finish", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(editor, [true]);
            Assert.Equal(1, screen.LiveCount);
            var watch = Stopwatch.StartNew();
            Pump(() => Middle() is { R: > 150 } red && red.R - red.G > 50, 1000);
            Color shown = Middle();
            Assert.True(shown.R > 150 && shown.R - shown.G > 50, $"{shown} {watch.ElapsedMilliseconds} ms after the editor closed: not the red window under the cover");
        });
    }

    // Transparency effects off, energy saver or high contrast: the covers become pictures of themselves, and Windows' blur
    // again once it blurs.
    [Fact]
    public void Screen_covers_become_pictures_when_Windows_stops_blurring_and_its_blur_again_after()
    {
        if (!Translucency.BlursBehind()) { Skipped.Because("Windows doesn't blur behind windows here."); return; }
        using var target = new TargetProcess(Spot, Stripes);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            bool blurs = true;
            using var screen = new ScreenCovers { WindowsBlurs = () => blurs };
            Rectangle middle = StripeAt(target.Handle, 210, 150);
            Color Middle() => Desktop.ColorOnScreen(middle);
            using var own = new Form { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                Bounds = new Rectangle(Spot.Right + 40, Spot.Bottom + 40, 40, 40) };
            own.Show();
            Desktop.Activate(own.Handle);
            screen.Add(Spot);
            Pump(() => Grey(Middle()), 1000);
            Assert.Equal(1, screen.LiveCount);

            blurs = false;
            Pump(() => screen.LiveCount == 0, 3000);
            Assert.Equal(0, screen.LiveCount);
            Assert.Equal(1, screen.Count);
            Pump(() => false, 200);
            Assert.True(Grey(Middle()), $"{Middle()} under the cover made a picture");
            target.SetColors(string.Join(",", Enumerable.Repeat("E8453C", 20)));
            Pump(() => false, 300);
            Assert.True(Grey(Middle()) && Middle().R - Middle().G < 20, $"{Middle()}: a picture cover showed the window turning red");

            blurs = true;
            Pump(() => screen.LiveCount == 1, 3000);
            Assert.Equal(1, screen.LiveCount);
            Pump(() => Middle() is { R: > 150 } red && red.R - red.G > 50, 1000);
            var seen = new List<string>();
            Desktop.EachProcessWindow(Environment.ProcessId, window =>
            {
                if (Desktop.IsWindowVisible(window))
                    seen.Add($"{window:X} {Windows.WindowInfo.Title(window)} {Desktop.BoundsOf(window)} ex {Desktop.ExStyle(window):X} above target {Desktop.IsAbove(window, target.Handle)}");
            });
            string after = "";
            Color shown = Middle();
            if (!(shown.R > 150 && shown.R - shown.G > 50))
            {
                Color first = Middle();
                target.SetColors(string.Join(",", Enumerable.Repeat("2050E0", 20)));
                Pump(() => false, 500);
                Color blue = Middle();
                target.SetColors(string.Join(",", Enumerable.Repeat("E8453C", 20)));
                Pump(() => false, 500);
                after = $" first {first}, then blue {blue}, then red {Middle()}; covers live {screen.LiveCount}";
            }
            Assert.True(shown.R > 150 && shown.R - shown.G > 50,
                $"{shown}: Windows' blur again didn't show the red window{after}; at the middle {Desktop.TopWindowAt(middle.Location):X}; target {Desktop.BoundsOf(target.Handle)}\n" + string.Join("\n", seen));
        });
    }
}
