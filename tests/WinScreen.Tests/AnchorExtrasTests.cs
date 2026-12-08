using System.Reflection;
using WinScreen.Anchors;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

/// <summary>How an Anchor's title is shortened: the icon already names the program.</summary>
public sealed class AnchorTitleTests
{
    [Theory]
    [InlineData("Inbox - Mail - Google Chrome", "chrome", "Google Chrome", "Inbox - Mail")]
    [InlineData("Pull requests - Microsoft​ Edge", "msedge", "Microsoft Edge", "Pull requests")]
    [InlineData("notes.txt - Notepad", "notepad", "Notepad", "notes.txt")]
    [InlineData("Report - Draft", "WINWORD", "Microsoft Word", "Report - Draft")]
    [InlineData("Discord", "Discord", "Discord", "Discord")]
    public void The_program_name_at_the_end_is_dropped(string title, string program, string description, string expected) =>
        Assert.Equal(expected, AnchorTitles.Short(title, program, description));

    [Fact]
    public void Previews_are_on_and_taskbar_buttons_stay_by_default()
    {
        var preferences = new AnchorPreferences().Validated();
        Assert.True(preferences.HoverPreview);
        Assert.False(preferences.OffTaskbar);
    }
}

[Trait("Category", "RealWindows")]
public sealed class AnchorExtrasTests
{
    private static AnchorButton[] Buttons(AnchorSet anchors) =>
        [.. ((Dictionary<nint, AnchorButton>)typeof(AnchorSet).GetField("_anchors",
            BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(anchors)!).Values];

    /// <summary>
    /// A window with an Anchor the person added leaves the taskbar, and its button comes back whenever the Anchor
    /// can't be seen or goes: hidden, removed, or the choice turned off.
    /// </summary>
    [Fact]
    public void The_taskbar_button_is_away_only_while_its_Anchor_shows()
    {
        using var target = new TargetProcess(new Rectangle(240, 200, 300, 200));
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var anchors = new AnchorSet();
            anchors.SetOffTaskbar = (window, off) => { if (off) windows.TakeOffTaskbar(window); else windows.PutBackOnTaskbar(window); };
            anchors.IsOffTaskbar = windows.IsOffTaskbar;
            try
            {
                anchors.Configure(new AnchorPreferences { OffTaskbar = true });
                anchors.Toggle(target.Handle);
                Assert.True(windows.IsOffTaskbar(target.Handle));
                anchors.Hidden = true;
                Assert.False(windows.IsOffTaskbar(target.Handle));
                anchors.Hidden = false;
                Assert.True(windows.IsOffTaskbar(target.Handle));
                anchors.Configure(new AnchorPreferences { OffTaskbar = false });
                Assert.False(windows.IsOffTaskbar(target.Handle));
                anchors.Configure(new AnchorPreferences { OffTaskbar = true });
                Assert.True(windows.IsOffTaskbar(target.Handle));
                anchors.Toggle(target.Handle);
                Assert.False(windows.IsOffTaskbar(target.Handle));
            }
            finally { windows.RestoreAll(); }
        });
    }

    // Glass and Dark leave the window at opacity 1 and draw it again on top: an Anchor brought back only windows that
    // weren't hidden at all, so on one with an effect it did nothing (the owner, 20 Nov 2026). A view's source stays hidden.
    [Fact]
    public void An_Anchor_brings_back_a_window_Glass_or_Dark_draws_and_leaves_a_views_source_hidden()
    {
        using var target = new TargetProcess(new Rectangle(240, 200, 300, 200));
        using var source = new TargetProcess(new Rectangle(600, 200, 300, 200));
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var anchors = new AnchorSet();
            object view = new();
            try
            {
                windows.ConcealSolid(target.Handle);
                Assert.True(WindowInfo.IsConcealed(target.Handle));
                Assert.False(WindowInfo.IsHiddenForView(target.Handle));
                anchors.Toggle(target.Handle);
                Native.User32.ShowWindow(target.Handle, Native.User32.SW_MINIMIZE);
                Assert.True(Desktop.WaitFor(() => Native.User32.IsIconic(target.Handle)));
                MethodInfo bringForward = typeof(AnchorButton).GetMethod("BringForward", BindingFlags.NonPublic | BindingFlags.Instance)!;
                bringForward.Invoke(Assert.Single(Buttons(anchors)), null);
                Assert.True(Desktop.WaitFor(() => !Native.User32.IsIconic(target.Handle)), "The Anchor left the window minimized.");

                windows.HideOwned(source.Handle, view);
                Assert.True(WindowInfo.IsHiddenForView(source.Handle));
            }
            finally { windows.RestoreAll(); }
        });
    }

    /// <summary>A button taken away for an Anchor is in the record a crash leaves, so the next start puts it back.</summary>
    [Fact]
    public void A_taskbar_button_taken_for_an_Anchor_comes_back_after_a_crash()
    {
        using var target = new TargetProcess(new Rectangle(240, 200, 300, 200));
        string path = Path.Combine(Path.GetTempPath(), $"winscreen-anchor-taskbar-{Guid.NewGuid():N}.json");
        try
        {
            new WindowController([], new ChangeJournal(path)).TakeOffTaskbar(target.Handle);
            Assert.Contains("\"TaskbarButtonRemoved\":true", File.ReadAllText(path).Replace(" ", ""));
            var next = new WindowController([], new ChangeJournal(path));
            next.RecoverFromJournal();
            Assert.False(next.IsOffTaskbar(target.Handle));
            Assert.False(File.Exists(path)); // Nothing is left to put back, so the record is gone.
        }
        finally { File.Delete(path); }
    }

    /// <summary>
    /// With No background an Anchor shows its icon alone: what is behind shows round it, yet the whole square still
    /// takes the pointer. It can change to a look with a background and back while it is on screen.
    /// </summary>
    [Fact]
    public void An_Anchor_with_no_background_shows_what_is_behind_and_still_takes_the_pointer()
    {
        using var target = new TargetProcess(new Rectangle(240, 200, 420, 320), "C81E1E", "Anchor backdrop");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var anchors = new AnchorSet();
            anchors.Configure(new AnchorPreferences { Style = AnchorLook.NoBackground, HoverPreview = false });
            anchors.Toggle(target.Handle);
            AnchorButton anchor = Assert.Single(Buttons(anchors));
            anchor.Location = new Point(300, 260);
            void Settle() { for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); } }
            Settle();
            Rectangle corner = new(anchor.Left + 1, anchor.Top + 1, 2, 2);
            Point inside = new(anchor.Left + 2, anchor.Top + 2);
            Color red = Color.FromArgb(0xC8, 0x1E, 0x1E);
            Assert.True(anchor.Plain);
            Assert.True(Desktop.IsNear(Desktop.ColorOnScreen(corner), red), $"Corner was {Desktop.ColorOnScreen(corner)}.");
            Assert.Equal(anchor.Handle, Desktop.TopWindowAt(inside));

            anchors.Configure(new AnchorPreferences { Style = AnchorLook.Dark, HoverPreview = false });
            Settle();
            Assert.False(anchor.Plain);
            Assert.True(Desktop.IsNear(Desktop.ColorOnScreen(corner), Color.FromArgb(32, 32, 32)), $"Corner was {Desktop.ColorOnScreen(corner)}.");

            anchors.Configure(new AnchorPreferences { Style = AnchorLook.NoBackground, HoverPreview = false });
            Settle();
            Assert.True(Desktop.IsNear(Desktop.ColorOnScreen(corner), red), $"Corner was {Desktop.ColorOnScreen(corner)} after changing back.");
            Assert.Equal(anchor.Handle, Desktop.TopWindowAt(inside));
        });
    }

    /// <summary>Two Anchors with the same icon each show their window's title; an Anchor alone shows its icon only.</summary>
    [Fact]
    public void Lookalike_Anchors_show_their_titles()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var first = new Form { Text = "Budget - Sheet", ShowInTaskbar = false };
            using var second = new Form { Text = "Holiday plan", ShowInTaskbar = false };
            first.Show();
            second.Show();
            using var anchors = new AnchorSet();
            anchors.Toggle(first.Handle);
            AnchorButton alone = Assert.Single(Buttons(anchors));
            Assert.Null(alone.Title);
            int square = alone.Width;

            anchors.Toggle(second.Handle);
            AnchorButton[] both = Buttons(anchors);
            Assert.Equal(["Budget - Sheet", "Holiday plan"], both.Select(button => button.Title).Order());
            Assert.All(both, button => Assert.True(button.Width > square * 2));
            Assert.All(both, button => Assert.Equal(square, button.Height));

            anchors.Toggle(second.Handle);
            Assert.Null(Assert.Single(Buttons(anchors)).Title);
            Assert.Equal(square, alone.Width);
        });
    }

    /// <summary>The window's live picture comes up beside its Anchor after a rest, and goes when the pointer leaves.</summary>
    [Fact]
    [Trait("Category", "Interactive")]
    public void Resting_on_an_Anchor_shows_its_window_beside_it()
    {
        using var target = new TargetProcess(new Rectangle(240, 200, 300, 200));
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var anchors = new AnchorSet();
            anchors.Toggle(target.Handle);
            AnchorButton anchor = Assert.Single(Buttons(anchors));
            Point before = Cursor.Position;
            try
            {
                Cursor.Position = anchor.PointToScreen(new Point(anchor.Width / 2, anchor.Height / 2));
                typeof(AnchorButton).GetMethod("OnMouseEnter", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(anchor, [EventArgs.Empty]);
                Assert.True(Desktop.WaitFor(() => anchor.Previewing, 3000, () => { Application.DoEvents(); Thread.Sleep(20); }));
                Form preview = Application.OpenForms.Cast<Form>().Single(form => form.GetType().Name == "PipHoverPreview");
                Assert.False(preview.Bounds.IntersectsWith(anchor.Bounds));
                Assert.False(preview.Bounds.Contains(Cursor.Position));

                Cursor.Position = new Point(anchor.Left - 200, anchor.Top);
                Assert.True(Desktop.WaitFor(() => !anchor.Previewing, 3000, () => { Application.DoEvents(); Thread.Sleep(20); }));
            }
            finally { Cursor.Position = before; }
        });
    }

    /// <summary>
    /// A minimized window has a preview too: Windows keeps its last picture for its thumbnail (the owner, 8 Dec 2026: the
    /// preview never came for a minimized window). Its window rectangle is then the small minimized one, so the picture is
    /// asked for at the size the thumbnail has.
    /// </summary>
    [Fact]
    [Trait("Category", "Interactive")]
    public void Resting_on_the_Anchor_of_a_minimized_window_shows_its_last_picture()
    {
        using var target = new TargetProcess(new Rectangle(240, 200, 300, 200), "C81E1E");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var anchors = new AnchorSet();
            anchors.Toggle(target.Handle);
            AnchorButton anchor = Assert.Single(Buttons(anchors));
            WinScreen.Native.User32.ShowWindow(target.Handle, 6); // SW_MINIMIZE
            Assert.True(Desktop.WaitFor(() => WinScreen.Native.User32.IsIconic(target.Handle), 3000, () => { Application.DoEvents(); Thread.Sleep(20); }));
            Point before = Cursor.Position;
            try
            {
                Cursor.Position = anchor.PointToScreen(new Point(anchor.Width / 2, anchor.Height / 2));
                typeof(AnchorButton).GetMethod("OnMouseEnter", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(anchor, [EventArgs.Empty]);
                Assert.True(Desktop.WaitFor(() => anchor.Previewing, 3000, () => { Application.DoEvents(); Thread.Sleep(20); }),
                    "No preview for the minimized window.");
                Form preview = Application.OpenForms.Cast<Form>().Single(form => form.GetType().Name == "PipHoverPreview");
                // In the window's own shape (300 x 200), not the minimized strip's.
                Assert.InRange(preview.Width / (double)preview.Height, 1.4, 1.6);
                Assert.True(Desktop.WaitFor(() => Desktop.IsNear(Desktop.ColorOnScreen(new Rectangle(
                    preview.Left + preview.Width / 2 - 10, preview.Top + preview.Height / 2 - 10, 20, 20)), Color.FromArgb(0xC8, 0x1E, 0x1E)),
                    2000, () => { Application.DoEvents(); Thread.Sleep(20); }), "The preview doesn't show the window's picture.");
            }
            finally { Cursor.Position = before; }
        });
    }
}
