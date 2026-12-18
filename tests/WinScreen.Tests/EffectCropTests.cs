using WinScreen.Glass;
using WinScreen.Native;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

// Crop and Roll up on a window Dark, Glass or a cover draws. An orange window sits behind, and shows wherever the window
// was cut away: the effect keeps to the part kept, and judges the page from that part alone (what was cut away captures
// black, which took the page vote and left Dark doing nothing).
[Trait("Category", "RealWindows")]
public sealed class EffectCropTests
{
    private static readonly Rectangle Spot = new(300, 220, 420, 300);
    private static readonly Color Orange = Color.FromArgb(0xC8, 0x64, 0x32);
    private static readonly string Stripes = string.Join(",", Enumerable.Repeat("000000,FFFFFF", 10));
    private static readonly Color Page = Color.FromArgb(0xE8, 0xE8, 0xE8);

    private static bool Pump(Func<bool> until, int milliseconds = 3000)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < end && !until())
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
        return until();
    }

    private static bool Grey(Color color) => color.R is > 40 and < 215 && color.G is > 40 and < 215 && Math.Abs(color.R - color.B) < 30;

    private static void TurnOn(string effect, nint window, ContentEffects effects, WindowCovers covers)
    {
        if (effect == "cover") covers.TurnOn(window);
        else Assert.True(effects.Toggle(window, effect == "dark" ? ContentLook.Dark : ContentLook.Glass));
    }

    // What the effect makes of the part kept: Dark a dark page, Glass a see-through one, a cover a blur of the stripes.
    private static bool Drawn(string effect, Color color) => effect switch
    {
        "dark" => color.R < 90 && color.G < 90 && color.B < 90,
        "glass" => !Desktop.IsNear(color, Page, 40),
        _ => Grey(color),
    };

    [GraphicsCardTheory]
    [InlineData("dark", false)]
    [InlineData("dark", true)]
    [InlineData("glass", false)]
    [InlineData("glass", true)]
    [InlineData("cover", false)]
    [InlineData("cover", true)]
    public void A_cropped_window_under_an_effect_shows_only_its_part_and_all_of_itself_once_uncropped(string effect, bool effectFirst)
    {
        using var behind = new TargetProcess(Rectangle.Inflate(Spot, 80, 80), "C86432");
        using var target = new TargetProcess(Spot, effect == "cover" ? Stripes : "E8E8E8");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            using var covers = new WindowCovers(effects);
            try
            {
                Rectangle whole = Desktop.BoundsOf(target.Handle);
                var part = new Rectangle(20, 20, 200, 150);
                var inside = new Rectangle(whole.Left + 120, whole.Top + 95, 3, 3);
                var right = new Rectangle(whole.Left + 330, whole.Top + 95, 3, 3);
                var below = new Rectangle(whole.Left + 120, whole.Top + 250, 3, 3);
                int black = 0;
                bool Outside() => Desktop.IsNear(Desktop.ColorOnScreen(right), Orange) && Desktop.IsNear(Desktop.ColorOnScreen(below), Orange);
                bool Watch() { if (Desktop.ColorOnScreen(right).R < 60) black++; return false; }

                if (effectFirst)
                {
                    TurnOn(effect, target.Handle, effects, covers);
                    Assert.True(Pump(() => Drawn(effect, Desktop.ColorOnScreen(inside))), $"{Desktop.ColorOnScreen(inside)} before the crop");
                    windows.Crop(target.Handle, part);
                    // As after the crop picker: the UI thread is still busy when the next frame comes.
                    for (long until = Environment.TickCount64 + 300; Environment.TickCount64 < until;)
                        if (Desktop.ColorOnScreen(right) is var c && Math.Max(c.R, Math.Max(c.G, c.B)) < 10) black++;
                }
                else
                {
                    windows.Crop(target.Handle, part);
                    Assert.True(Pump(Outside), "The crop didn't show.");
                    TurnOn(effect, target.Handle, effects, covers);
                    Pump(Watch, 1200);
                }
                Assert.True(Pump(Outside), $"Outside the part: {Desktop.ColorOnScreen(right)} and {Desktop.ColorOnScreen(below)} rather than the window behind");
                Assert.True(Pump(() => Drawn(effect, Desktop.ColorOnScreen(inside))), $"{Desktop.ColorOnScreen(inside)} inside the part with {effect}");
                Assert.True(black == 0, $"The cut-away part showed black {black} times as {effect} came on");

                windows.RemoveCrop(target.Handle);
                Assert.True(Pump(() => Drawn(effect, Desktop.ColorOnScreen(right)) && Drawn(effect, Desktop.ColorOnScreen(below))),
                    $"{Desktop.ColorOnScreen(right)} and {Desktop.ColorOnScreen(below)} once uncropped");
            }
            finally
            {
                covers.TurnAllOff();
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // Restore window with both on: the effect goes, then the crop, and the whole window is back as it was.
    [GraphicsCardFact]
    public void A_cropped_window_under_Dark_is_put_back_whole()
    {
        using var behind = new TargetProcess(Rectangle.Inflate(Spot, 80, 80), "C86432");
        using var target = new TargetProcess(Spot, "E8E8E8");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            try
            {
                Assert.True(effects.Toggle(target.Handle, ContentLook.Dark));
                windows.Crop(target.Handle, new Rectangle(20, 20, 200, 150));
                Rectangle whole = Desktop.BoundsOf(target.Handle);
                var right = new Rectangle(whole.Left + 330, whole.Top + 95, 3, 3);
                Assert.True(Pump(() => Desktop.IsNear(Desktop.ColorOnScreen(right), Orange)), $"{Desktop.ColorOnScreen(right)} outside the part");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
            Assert.Null(WindowInfo.ShapeOf(target.Handle));
            Assert.Equal((byte)255, Desktop.Alpha(target.Handle) ?? 255);
            Rectangle back = Desktop.BoundsOf(target.Handle);
            var corner = new Rectangle(back.Left + 330, back.Top + 95, 3, 3);
            Assert.True(Pump(() => Desktop.IsNear(Desktop.ColorOnScreen(corner), Page, 12)), $"{Desktop.ColorOnScreen(corner)} once put back");
        });
    }

    // A window with a frame: the crop is measured from the window's rectangle, and the effect from its visible frame,
    // which leaves out the invisible borders, or the screen's edge when maximized.
    [GraphicsCardTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_framed_window_under_Dark_keeps_to_the_part_cropped(bool maximized)
    {
        Rectangle screen = Screen.PrimaryScreen!.WorkingArea;
        using var behind = new TargetProcess(maximized ? screen : Rectangle.Inflate(Spot, 80, 80), "C86432");
        nint plain = behind.CreatePlainWindow(Spot, framed: true);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            User32.ShowWindow(plain, maximized ? User32.SW_MAXIMIZE : User32.SW_RESTORE);
            if (!maximized)
                User32.SetWindowPos(plain, 0, Spot.X, Spot.Y, Spot.Width, Spot.Height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
            Desktop.Activate(plain);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            try
            {
                Assert.True(effects.Toggle(plain, ContentLook.Dark));
                var corner = new NativePoint();
                Assert.True(User32.ClientToScreen(plain, ref corner));
                Rectangle whole = Desktop.BoundsOf(plain);
                var inside = new Rectangle(corner.X + 120, corner.Y + 95, 3, 3);
                var title = new Rectangle(corner.X + 150, corner.Y - 12, 3, 3);
                var right = new Rectangle(corner.X + 330, corner.Y + 95, 3, 3);
                bool Dark(Rectangle at) => Desktop.ColorOnScreen(at) is var c && c.R < 90 && c.G < 90 && c.B < 90;
                Assert.True(Pump(() => Dark(inside)), $"{Desktop.ColorOnScreen(inside)} before the crop");

                windows.Crop(plain, new Rectangle(corner.X - whole.Left + 20, corner.Y - whole.Top + 20, 200, 150));
                Assert.True(Pump(() => Desktop.IsNear(Desktop.ColorOnScreen(title), Orange) && Desktop.IsNear(Desktop.ColorOnScreen(right), Orange)),
                    $"Outside the part: title bar {Desktop.ColorOnScreen(title)}, right {Desktop.ColorOnScreen(right)}");
                Assert.True(Dark(inside), $"{Desktop.ColorOnScreen(inside)} inside the part");
                // The part's edges: just inside is the page, just outside the window behind.
                var edge = new Rectangle(corner.X + 20 + 200 + 4, corner.Y + 95, 2, 2);
                var edgeIn = new Rectangle(corner.X + 20 + 200 - 6, corner.Y + 95, 2, 2);
                Assert.True(Desktop.IsNear(Desktop.ColorOnScreen(edge), Orange), $"{Desktop.ColorOnScreen(edge)} just outside the part");
                Assert.True(Dark(edgeIn), $"{Desktop.ColorOnScreen(edgeIn)} just inside the part");

                windows.RemoveCrop(plain);
                Assert.True(Pump(() => Dark(right)), $"{Desktop.ColorOnScreen(right)} once uncropped");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
                User32.ShowWindow(plain, User32.SW_RESTORE);
            }
        });
    }

    [GraphicsCardFact]
    public void A_window_under_Dark_rolls_up_and_down()
    {
        using var behind = new TargetProcess(Rectangle.Inflate(Spot, 80, 80), "C86432");
        nint plain = behind.CreatePlainWindow(Spot, framed: true);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            User32.ShowWindow(plain, User32.SW_RESTORE);
            User32.SetWindowPos(plain, 0, Spot.X, Spot.Y, Spot.Width, Spot.Height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
            Desktop.Activate(plain);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            try
            {
                Assert.True(effects.Toggle(plain, ContentLook.Dark));
                var corner = new NativePoint();
                Assert.True(User32.ClientToScreen(plain, ref corner));
                var page = new Rectangle(corner.X + 150, corner.Y + 150, 3, 3);
                bool Dark() => Desktop.ColorOnScreen(page) is var c && c.R < 90 && c.G < 90 && c.B < 90;
                Assert.True(Pump(Dark), $"{Desktop.ColorOnScreen(page)} before rolling up");

                Assert.True(windows.ToggleRollUp(plain));
                Assert.True(Pump(() => Desktop.IsNear(Desktop.ColorOnScreen(page), Orange)), $"{Desktop.ColorOnScreen(page)} under the rolled-up title bar");
                Assert.True(effects.Has(plain, ContentLook.Dark));

                Assert.False(windows.ToggleRollUp(plain));
                Assert.True(Pump(Dark), $"{Desktop.ColorOnScreen(page)} once rolled down");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }
}
