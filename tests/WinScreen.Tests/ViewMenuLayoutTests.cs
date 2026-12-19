using WinScreen.Localization;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

// 27 Nov: the view menu was regrouped; 9 Dec it got shorter, and later that day lost its headings. Watch only and
// Interactive (only for a view that can be used), a divider, the original window's items, then Capture, Freeze and
// Freeze a copy, then the Picture and Record & mask submenus with Size, Options and Presets, then Help, Minimize and
// Close. Try smooth capture again sits on top while it applies, and Move away from
// text and images is in Options.
[Trait("Category", "RealWindows")]
public sealed class ViewMenuLayoutTests
{
    private static void Pump(int milliseconds)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(10); }
    }

    // What shows, top to bottom: headings and items by text, dividers as "-", notes left out.
    private static string[] Shown(ContextMenuStrip menu) => [.. menu.Items.Cast<ToolStripItem>()
        .Where(item => item.Available && item is not NoteRow && item.Name != "inputStatus")
        .Select(item => item is ToolStripSeparator ? "-" : item.Text!)];

    private static string T(string key) => UiText.T(key);

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool BitBlt(nint into, int x, int y, int width, int height, nint from, int fromX, int fromY, int operation);

    // For checking by eye: the open menu as it is on screen, in light and in dark.
    internal static void Save(string name, params ToolStripDropDown[] open)
    {
        if (Environment.GetEnvironmentVariable("WINSCREEN_LAYOUT_EVIDENCE") is not { } folder) return;
        Rectangle area = open.Select(menu => menu.Bounds).Aggregate(Rectangle.Union);
        try
        {
            foreach (string theme in new[] { "light", "dark" })
            {
                MenuStyle.UseTheme(theme);
                foreach (ToolStripDropDown menu in open) menu.Invalidate(true);
                Pump(150);
                using var picture = new Bitmap(area.Width, area.Height);
                // CAPTUREBLT takes layered windows too, which a menu can be; CopyFromScreen refuses the flag.
                using (Graphics g = Graphics.FromImage(picture))
                {
                    nint screen = GetDC(0), into = g.GetHdc();
                    try { BitBlt(into, 0, 0, area.Width, area.Height, screen, area.Left, area.Top, 0x00CC0020 | 0x40000000); }
                    finally { g.ReleaseHdc(into); ReleaseDC(0, screen); }
                }
                Directory.CreateDirectory(folder);
                picture.Save(Path.Combine(folder, $"{name}-{theme}.png"));
            }
        }
        finally { MenuStyle.UseTheme("system"); }
    }

    private static void Show(PipWindow view) => view.ContextMenuStrip!.Show(new Point(view.Left + 20, view.Top + 20));

    // Shown only while they apply, so left out of what the tests compare.
    private static readonly string[] Sometimes = ["pip.backend.retry", "menu.original.mute", "menu.original.muteBrowser", "menu.original.awayHidden"];

    private static string[] Open(PipWindow view, string name)
    {
        ContextMenuStrip menu = view.ContextMenuStrip!;
        Show(view);
        Assert.True(Desktop.WaitFor(() => menu.Visible, 2000, Application.DoEvents));
        Pump(50);
        string[] shown = Shown(menu);
        // Try smooth capture again shows, at the top, exactly when it can be done.
        Assert.Equal(view.CanRetryCapture, shown.Contains(T("pip.backend.retry")));
        if (view.CanRetryCapture) Assert.Equal(T("pip.backend.retry"), shown.First(text => text != "-"));
        Save($"view-menu-{name}", menu);
        menu.Close();
        Pump(30);
        return [.. shown.Where(text => !Sometimes.Select(T).Contains(text))];
    }

    // 9 Dec 2026, owner: the one-click actions stay on the menu, the rest of the picture and recording go one level down.
    // 20 Dec 2026, owner: shorter; Freeze a copy went into Picture, Help into Options.
    private static readonly string[] Tail =
    [
        "-", "pip.picture.copy", "pip.freeze",
        "-", "menu.group.picture", "menu.group.recordAndCover", "pip.size", "menu.picture.options", "pip.presets",
        "-", "pip.minimize", "pip.close",
    ];

    private static readonly string[] Picture = ["pip.turn", "pip.look", "pip.alert", "pip.areas", "pip.zoom.reset", "pip.picture.freezeCopy"];

    private static readonly string[] RecordAndCover = ["pip.picture.copyText", "pip.picture.record", "pip.replay", "pip.picture.cover"];

    private static string Label(string key) => key switch
    {
        "-" => "-",
        // "Last {0}" names the length kept, 30 seconds unless Settings says otherwise.
        "pip.replay" => string.Format(T(key), TimeText.Of(30)),
        "menu.group.recordAndCover" => T(key).Replace("&", "&&"),
        _ => T(key),
    };

    private static ToolStripMenuItem Submenu(PipWindow view, string key) =>
        view.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == Label(key));

    // What a submenu offers as the menu opens, left to right as it would show.
    private static string[] InSubmenu(PipWindow view, string key)
    {
        ToolStripMenuItem submenu = Submenu(view, key);
        Show(view);
        submenu.ShowDropDown();
        Assert.True(Desktop.WaitFor(() => submenu.DropDown.Visible, 2000, Application.DoEvents));
        Pump(50);
        string[] shown = [.. submenu.DropDownItems.Cast<ToolStripItem>()
            .Where(item => item.Available && item is not NoteRow).Select(item => item is ToolStripSeparator ? "-" : item.Text!)];
        Save($"view-menu-{key}", view.ContextMenuStrip!, submenu.DropDown);
        view.ContextMenuStrip!.Close();
        Pump(30);
        return shown;
    }

    [Fact]
    public void A_window_view_shows_the_groups_in_order()
    {
        using var source = new TargetProcess(new Rectangle(160, 120, 600, 400));
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var view = new PipWindow(source.Handle, new WindowController([]));
            try
            {
                view.ShowOnTop();
                view.Location = new Point(900, 200);
                Pump(1000);

                view.SetInteractive(true);
                string[] interactive = Open(view, "interactive");
                string[] head = [.. new[] { "menu.view.watch", "menu.view.interactive", "-", "menu.original.goTo" }.Select(Label)];
                Assert.Equal(["-", .. head, .. Tail.Select(Label)], interactive);
                // Watch only and Interactive have pictures; what went into Options has none, as Options' own rows.
                ToolStripItem Item(string key) => MenuWalk.Item(view.ContextMenuStrip!, T(key));
                Assert.NotNull(Item("menu.view.watch").Image);
                Assert.NotNull(Item("menu.view.interactive").Image);
                foreach (string key in new[] { "menu.view.hover", "menu.view.middleScroll", "menu.original.keepHidden", "menu.help" })
                {
                    Assert.Null(Item(key).Image);
                    Assert.Equal(0, Item(key).Margin.Left);
                }
                // Dark has Dark mode's picture; Keep the last 30 seconds has a picture and no line of words under it.
                object Field(string name) => typeof(PipWindow).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(view)!;
                var look = (ToolStripMenuItem)Field("_lookItem");
                typeof(PipWindow).GetMethod("FillLook", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(view, null);
                ToolStripItem dark = look.DropDownItems.Cast<ToolStripItem>().Single(item => item.Text == T("pip.look.dark"));
                Assert.NotNull(dark.Image);
                typeof(PipWindow).GetMethod("RefreshReplayItems", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(view, null);
                Assert.NotNull(((ToolStripItem)Field("_keepReplayItem")).Image);
                Assert.False(((ToolStripItem)Field("_replayNote")).Available);
                Assert.Equal([.. Picture.Select(Label)], InSubmenu(view, "menu.group.picture"));
                Assert.Equal([.. RecordAndCover.Select(Label)], InSubmenu(view, "menu.group.recordAndCover"));
                Assert.DoesNotContain(T("pip.autoMove"), interactive);
                // Settings' Actions and shortcuts lists the view's commands in the menu's order.
                var keyed = (Dictionary<AppCommand, ToolStripMenuItem>)typeof(PipWindow)
                    .GetField("_keyed", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(view)!;
                IEnumerable<ToolStripItem> Walk(ToolStripItemCollection items) => items.Cast<ToolStripItem>()
                    .SelectMany(item => new[] { item }.Concat(item is ToolStripMenuItem parent ? Walk(parent.DropDownItems) : []));
                // Use it, then hide again has no row of its own: Go to it does it while the window is kept hidden.
                Assert.Equal(CommandCatalog.View.Where(command => command != AppCommand.ViewUseOriginal), Walk(view.ContextMenuStrip!.Items).OfType<ToolStripMenuItem>()
                    .Select(item => keyed.FirstOrDefault(pair => pair.Value == item)).Where(pair => pair.Value is not null).Select(pair => pair.Key));

                view.SetInteractive(false);
                string[] watching = Open(view, "watching");
                Assert.DoesNotContain(T("menu.view.hover"), watching);
                Assert.DoesNotContain(T("menu.view.middleScroll"), watching);

                // Keep hidden heads Options, then Move away from text and images, and Help is last; each stays there each
                // time Options opens. Watching, Enhanced hover and Middle-click scrolling aren't offered.
                ToolStripMenuItem options = view.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == T("menu.picture.options"));
                for (int visit = 0; visit < 2; visit++)
                {
                    Show(view);
                    options.ShowDropDown();
                    Assert.True(Desktop.WaitFor(() => options.DropDown.Visible, 2000, Application.DoEvents));
                    string[] rows = [.. options.DropDownItems.Cast<ToolStripItem>().Where(item => item.Available && item is not NoteRow)
                        .Select(item => item is ToolStripSeparator ? "-" : item.Text!)];
                    Assert.Equal([T("menu.original.keepHidden"), "-", T("pip.autoMove"), T("pip.lockPosition"), T("pip.keepAspectRatio"),
                        T("pip.titleBarAlways"), T("pip.clickThrough"), T("pip.hideFromSharing")], rows.Take(8));
                    Assert.Equal(["-", T("menu.help")], rows.TakeLast(2));
                    Assert.All(options.DropDownItems.Cast<ToolStripItem>(), item => Assert.False(item.IsDisposed));
                    if (visit == 0) Save("view-menu-options", view.ContextMenuStrip, options.DropDown);
                    view.ContextMenuStrip.Close();
                    Pump(30);
                }

                view.SetCovers([new Rectangle(10, 10, 50, 50)]);
                Assert.Equal([.. RecordAndCover.Select(Label), T("pip.picture.uncover")], InSubmenu(view, "menu.group.recordAndCover"));

                // Minimized, the view offers to try smooth capture again (Open checks it is at the top).
                view.SuspendView();
                Assert.True(view.CanRetryCapture);
                Open(view, "minimized");
            }
            finally { view.Close(); }
        });
    }

    [Fact]
    public void A_view_that_cant_be_used_starts_with_the_original_window()
    {
        using var source = new TargetProcess(new Rectangle(160, 120, 600, 400));
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var view = new PipWindow(source.Handle, new WindowController([]));
            try
            {
                view.ShowOnTop();
                view.Location = new Point(900, 200);
                Pump(1000);
                view.SetAreas([new Rectangle(10, 10, 80, 280), new Rectangle(210, 10, 80, 280)]); // Two parts side by side: watch only.
                Assert.False(view.CanInteract);
                string[] shown = Open(view, "not-usable");
                Assert.DoesNotContain(T("menu.view.watch"), shown);
                Assert.Equal(["-", T("menu.original.goTo")], shown.Take(2));
            }
            finally { view.Close(); }
        });
    }

    [Fact]
    public void A_display_view_has_no_original_group_and_can_save_its_source()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            UiText.Initialize("en");
            using var view = new PipWindow(new ScreenPipSource(Screen.PrimaryScreen!.DeviceName, new Rectangle(100, 100, 400, 300)), new WindowController([]));
            try
            {
                view.ShowOnTop();
                view.Location = new Point(900, 200);
                string[] shown = Open(view, "display");
                Assert.DoesNotContain(T("menu.original.keepHidden"), shown);
                Assert.DoesNotContain(T("menu.view.watch"), shown);
                // Nothing above the one-click actions, and only one divider before them.
                Assert.Equal([.. Tail.Select(Label)], shown);
                ToolStripMenuItem presets = view.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == T("pip.presets"));
                Show(view);
                presets.ShowDropDown();
                Assert.True(Desktop.WaitFor(() => presets.DropDown.Visible, 2000, Application.DoEvents));
                Assert.Contains(presets.DropDownItems.Cast<ToolStripItem>(), item => item.Text == T("pip.bookmarks.save"));
                view.ContextMenuStrip.Close();
            }
            finally { view.Close(); }
        });
    }
}
