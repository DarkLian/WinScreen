using System.Diagnostics;
using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

[Trait("Category", "Interactive")]
public sealed class ExplorerInputTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private bool _requireStationary;

    [Fact]
    public void Explorer_tab_menus_remain_stationary_during_sustained_navigation()
    {
        _requireStationary = true;
        Double_clicking_a_folder_in_a_view_navigates_explorer();
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint x, uint y, uint data, nuint extra);

    private static string LastMenu = "";

    /// <summary>
    /// Closes the test's Explorer window with every tab in it. A close message only closes the tab in front, and the
    /// rest would stay open on the desktop.
    /// </summary>
    private static void CloseWindow(nint window)
    {
        if (Type.GetTypeFromProgID("Shell.Application") is { } type && Activator.CreateInstance(type) is { } shell)
        {
            try
            {
                foreach (dynamic tab in ((dynamic)shell).Windows())
                    if ((long)tab.HWND == window.ToInt64()) tab.Quit();
            }
            catch (System.Runtime.InteropServices.COMException) { }
            finally { System.Runtime.InteropServices.Marshal.ReleaseComObject(shell); }
        }
        if (User32.IsWindow(window)) User32.PostMessage(window, User32.WM_CLOSE, 0, 0);
    }

    /// <summary>A menu item in one of the window's open popup menus, with its place on the screen.</summary>
    private static BrowserAccessibility.Control? MenuItem(nint window, string name)
    {
        uint thread = User32.GetWindowThreadProcessId(window, out _);
        for (nint top = User32.GetWindow(User32.GetDesktopWindow(), 5); top != 0; top = User32.GetWindow(top, 2))
        {
            if (!User32.IsWindowVisible(top) || User32.GetWindowThreadProcessId(top, out _) != thread || top == window) continue;
            var controls = BrowserAccessibility.Read(top);
            if (controls.FirstOrDefault(c => c.Type == 50011 && c.Name == name && c.Bounds.Width > 0) is not { } found) continue;
            // Accessibility can report where the menu was laid out rather than where its window is now: take the
            // item's place within the menu, on the window's real position.
            // The window's own element follows the move; its content keeps the place it was laid out at.
            Rectangle real = Desktop.BoundsOf(top);
            var content = controls.Skip(1).Where(c => c.Bounds.Width > 0).ToList();
            Rectangle laidOut = new(content.Min(c => c.Bounds.Left), content.Min(c => c.Bounds.Top), 0, 0);
            LastMenu = $"window {real}, accessibility {laidOut}, item {found.Bounds}";
            return found with { Bounds = new Rectangle(found.Bounds.Left - laidOut.Left + real.Left, found.Bounds.Top - laidOut.Top + real.Top,
                found.Bounds.Width, found.Bounds.Height) };
        }
        return null;
    }

    /// <summary>
    /// File Explorer's New submenu, used through a view: it opens beside its parent menu, as on the original, not
    /// on top of it; it is what the pointer reaches where the two meet; and its Folder item makes a folder.
    /// </summary>
    [Fact]
    public void A_submenu_opens_beside_its_menu_and_takes_the_click_through_a_view()
    {
        string root = Directory.CreateTempSubdirectory("WinScreenExplorer-").FullName;
        File.WriteAllText(Path.Combine(root, "probe.txt"), "x");
        nint window = 0;
        try
        {
            window = TestExplorer.Open(root);
            if (window == 0) { Skipped.Because(TestExplorer.OpenedAsATab); return; }
            Thread.Sleep(800);
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                using var view = new PipWindow(window, new WindowController([]));
                view.ShowOnTop();
                view.Location = new Point(900, 220);
                view.SetInteractive(true);
                Exception? failure = null;
                Point home = Desktop.CursorPosition();
                var driver = new Thread(() =>
                {
                    try
                    {
                        Desktop.SlideMouse(new Point(view.Left + view.Width / 2, view.Top + view.Height / 2));
                        Assert.True(Desktop.WaitFor(() => view.LiveInteraction is not null));
                        Thread.Sleep(500);
                        // The empty part of the file list, low in the window.
                        Rectangle source = Desktop.BoundsOf(window);
                        var (area, shown) = view.LiveInteraction!.CurrentGeometry;
                        Point background = new(source.Left + source.Width * 6 / 10, source.Top + source.Height * 8 / 10);
                        Desktop.SlideMouse(new Point(area.Left + (int)Math.Round((background.X - source.Left - shown.Left) * (double)area.Width / shown.Width),
                            area.Top + (int)Math.Round((background.Y - source.Top - shown.Top) * (double)area.Height / shown.Height)));
                        Thread.Sleep(150);
                        mouse_event(8, 0, 0, 0, 0); Thread.Sleep(50); mouse_event(16, 0, 0, 0, 0);
                        BrowserAccessibility.Control? item = null;
                        Assert.True(Desktop.WaitFor(() => (item = MenuItem(window, "New")) is not null, 4000), "No menu with New. " + string.Join(",", view.PressOutcomes));
                        Thread.Sleep(400);
                        item = MenuItem(window, "New")!;
                        nint parent = Desktop.TopWindowAt(new Point(item.Bounds.Left + 10, item.Bounds.Top + item.Bounds.Height / 2));
                        Rectangle parentBounds = Desktop.BoundsOf(parent);
                        Assert.True(view.Bounds.IntersectsWith(parentBounds), $"The menu {parentBounds} isn't by the view {view.Bounds}.");
                        Desktop.SlideMouse(new Point(item.Bounds.Left + item.Bounds.Width / 2, item.Bounds.Top + item.Bounds.Height / 2));
                        BrowserAccessibility.Control? folder = null;
                        Assert.True(Desktop.WaitFor(() => (folder = MenuItem(window, "Folder")) is not null, 4000), "The New submenu did not open.");
                        Thread.Sleep(500);
                        folder = MenuItem(window, "Folder")!;
                        Point onFolder = new(folder.Bounds.Left + folder.Bounds.Width / 2, folder.Bounds.Top + folder.Bounds.Height / 2);
                        nint child = Desktop.TopWindowAt(onFolder);
                        Rectangle childBounds = Desktop.BoundsOf(child);
                        Assert.NotEqual(parent, child);
                        Assert.Equal(parentBounds, Desktop.BoundsOf(parent));
                        // Beside the parent, not on top of it. The newer menus' windows have about 16 pixels of invisible
                        // shadow on each side, so even the original's overlap by about 28; through a view the submenu can
                        // land up to about 30 further in, as the menu slides while it opens (20 Nov 2026). It used to
                        // land wholly on its parent.
                        Rectangle overlap = Rectangle.Intersect(parentBounds, childBounds);
                        Assert.True(overlap.Width <= 64 || overlap.Height <= 16,
                            $"The submenu {childBounds} covers its menu {parentBounds}.");
                        for (int i = 0; i < 20; i++)
                        {
                            Desktop.SlideMouse(onFolder + new Size(i % 5 * 4 - 8, i % 3 * 3 - 3));
                            Thread.Sleep(40);
                            Assert.Equal(child, Desktop.TopWindowAt(onFolder));
                            if (!overlap.IsEmpty)
                                Assert.Equal(child, Desktop.TopWindowAt(new Point(overlap.Left + overlap.Width / 2, overlap.Top + overlap.Height / 2)));
                            Assert.Equal(childBounds, Desktop.BoundsOf(child));
                        }
                        Desktop.SlideMouse(onFolder);
                        Thread.Sleep(150);
                        Desktop.MouseButton(true); Thread.Sleep(50); Desktop.MouseButton(false);
                        Assert.True(Desktop.WaitFor(() => Directory.GetDirectories(root).Length == 1, 4000), "Folder did not make a folder.");
                        Assert.Equal(PressOutcome.Popup, view.PressOutcomes.Last());
                        Thread.Sleep(300);
                        Desktop.Press(Keys.Escape); // Leaves the new folder's name as it is.
                        Thread.Sleep(300);
                    }
                    catch (Exception e) { failure = e; }
                    finally { Desktop.MouseButton(false); Desktop.MoveMouse(home); }
                });
                driver.Start();
                while (driver.IsAlive) { Application.DoEvents(); Thread.Sleep(5); }
                view.Close();
                if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
            });
        }
        finally
        {
            if (window != 0) CloseWindow(window);
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Double_clicking_a_folder_in_a_view_navigates_explorer()
    {
        string root = Directory.CreateTempSubdirectory("WinScreenExplorer-").FullName;
        string folder = "ClickProbe-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Path.Combine(root, folder));
        nint window = 0;
        PipInteraction.DiagnoseInput = true;
        try
        {
            window = TestExplorer.Open(root);
            if (window == 0) { Skipped.Because(TestExplorer.OpenedAsATab); return; }
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                using var view = new PipWindow(window, new WindowController([]));
                view.ShowOnTop();
                view.Location = new Point(900, 220);
                view.SetInteractive(true);
                if (Environment.GetEnvironmentVariable("WINSCREEN_TEST_ENHANCED_HOVER") == "1") view.SetEnhancedHover(true);
                Exception? failure = null;
                Point home = Desktop.CursorPosition();
                var driver = new Thread(() =>
                {
                    try
                    {
                        Desktop.SlideMouse(new Point(view.Left + view.Width / 2, view.Top + view.Height / 2));
                        Assert.True(Desktop.WaitFor(() => view.LiveInteraction is not null));
                        Thread.Sleep(500);
                        var item = Assert.Single(BrowserAccessibility.Read(window), c => c.Type == 50007 && c.Name == folder);
                        Rectangle source = Desktop.BoundsOf(window);
                        var (area, shown) = view.LiveInteraction!.CurrentGeometry;
                        Point pointer = new(area.Left + (int)Math.Round((item.Bounds.Left + item.Bounds.Width / 2 - source.Left - shown.Left) * (double)area.Width / shown.Width),
                            area.Top + (int)Math.Round((item.Bounds.Top + item.Bounds.Height / 2 - source.Top - shown.Top) * (double)area.Height / shown.Height));
                        Desktop.SlideMouse(pointer);
                        Thread.Sleep(100);
                        for (int i = 0; i < 2; i++)
                        {
                            Desktop.MouseButton(true);
                            Thread.Sleep(50);
                            Desktop.MouseButton(false);
                            Thread.Sleep(60);
                        }
                        Assert.True(Desktop.WaitFor(() => WindowInfo.Title(window).StartsWith(folder, StringComparison.Ordinal), 4000),
                            "Explorer did not navigate. " + string.Join("\n", view.LiveInteraction?.InputDiagnostics ?? []));
                        // The rest is Windows 11's Explorer: its command bar, tabs and address bar.
                        if (Environment.OSVersion.Version.Build < 22000) { Skipped.Because("The rest needs Windows 11's command bar, tabs and address bar."); return; }
                        void ClickControl(Func<BrowserAccessibility.Control, bool> match, double across = .5, bool right = false, bool last = false, bool first = false)
                        {
                            var control = last ? BrowserAccessibility.Read(window).Last(c => match(c)) : first ? BrowserAccessibility.Read(window).First(c => match(c)) : Assert.Single(BrowserAccessibility.Read(window), c => match(c));
                            Assert.True(control.Enabled, control.ToString());
                            source = Desktop.BoundsOf(window);
                            (area, shown) = view.LiveInteraction!.CurrentGeometry;
                            var point = new Point(area.Left + (int)Math.Round((control.Bounds.Left + control.Bounds.Width * across - source.Left - shown.Left) * (double)area.Width / shown.Width),
                                area.Top + (int)Math.Round((control.Bounds.Top + control.Bounds.Height / 2 - source.Top - shown.Top) * (double)area.Height / shown.Height));
                            Desktop.SlideMouse(point);
                            Thread.Sleep(100);
                            mouse_event(right ? 8u : 2u, 0, 0, 0, 0);
                            Thread.Sleep(50);
                            mouse_event(right ? 16u : 4u, 0, 0, 0, 0);
                        }
                        void Check(Func<bool> effect, string name) => Assert.True(Desktop.WaitFor(effect, 4000),
                            name + " failed. " + string.Join("\n", view.LiveInteraction?.InputDiagnostics ?? []));
                        ClickControl(c => c.Type == 50000 && c.Name == "Back");
                        Check(() => WindowInfo.Title(window).StartsWith(Path.GetFileName(root), StringComparison.Ordinal), "Back");
                        ClickControl(c => c.Type == 50000 && c.Name == "Forward");
                        Check(() => WindowInfo.Title(window).StartsWith(folder, StringComparison.Ordinal), "Forward");
                        ClickControl(c => c.Type == 50004 && c.Name.Contains("Search"));
                        Check(() => BrowserAccessibility.Read(window).Any(c => c.Type == 50004 && c.Name.Contains("Search") && c.Focused), "Search focus");
                        ClickControl(c => c.Type == 50004 && c.Name == "Address Bar", .95);
                        Check(() => BrowserAccessibility.Read(window).Any(c => c.Type == 50004 && !c.Name.Contains("Search") && c.Focused), "Address focus");
                        Desktop.Press(Keys.Escape);
                        ClickControl(c => c.Type == 50000 && c.Name == "Add New Tab");
                        Check(() => BrowserAccessibility.Read(window).Count(c => c.Type == 50019) == 2, "Add tab");
                        ClickControl(c => c.Type == 50019 && c.Name == folder);
                        Check(() => WindowInfo.Title(window).StartsWith(folder, StringComparison.Ordinal), "Select tab");
                        ClickControl(c => c.Type == 50000 && c.Name == "View");
                        Check(() => BrowserAccessibility.Read(window).Any(c => c.Name == "Extra large icons"), "View menu");
                        Desktop.Press(Keys.Escape);
                        Thread.Sleep(300);
                        // Every click above reported what really happened, once the control acted.
                        Check(() => view.PressOutcomes.Count(o => o == PressOutcome.Unconfirmed) == 0,
                            "Outcomes " + string.Join(",", view.PressOutcomes));

                        // A right-click on a tab opens its own menu, next to the pointer, and the menu takes a real click.
                        int tabs = BrowserAccessibility.Read(window).Count(c => c.Type == 50019);
                        ClickControl(c => c.Type == 50019 && c.Name == folder, right: true);
                        BrowserAccessibility.Control? duplicate = null;
                        Check(() => (duplicate = MenuItem(window, "Duplicate tab")) is not null, "Tab menu " + string.Join(",", view.PressOutcomes));
                        Check(() => view.PressOutcomes.Last() == PressOutcome.Delivered, "Right-click outcome " + string.Join(",", view.PressOutcomes));
                        // The menu opens by the hidden original; the view's popup handling brings it next to the pointer.
                        Point MenuItemAt() => (duplicate = MenuItem(window, "Duplicate tab")) is { } found
                            ? new(found.Bounds.Left + found.Bounds.Width / 2, found.Bounds.Top + found.Bounds.Height / 2) : default;
                        Point menuItem = default;
                        Assert.True(Desktop.WaitFor(() => view.Bounds.IntersectsWith(new Rectangle((menuItem = MenuItemAt()) - new Size(400, 400), new Size(800, 800))), 3000),
                            $"The menu isn't by the pointer: item {menuItem}, pointer {Desktop.CursorPosition()}, view {view.Bounds}; {LastMenu}");
                        // Real pointer navigation must not remap an already relocated popup on each sweep.
                        // Visit the whole menu, pause on each row, then activate a real item.
                        nint popup = 0;
                        Assert.True(Desktop.WaitFor(() =>
                        {
                            for (nint top = User32.GetWindow(User32.GetDesktopWindow(), 5); top != 0; top = User32.GetWindow(top, 2))
                                if (User32.IsWindowVisible(top) && WindowInfo.IsOwnedBy(top, window) &&
                                    BrowserAccessibility.Read(top).Any(c => c.Type == 50011 && c.Name == "Duplicate tab"))
                                { popup = top; return true; }
                            return false;
                        }, 3000));
                        Thread.Sleep(300);
                        Rectangle settled = Desktop.BoundsOf(popup);
                        var positions = new List<Rectangle>();
                        for (int round = 0; round < 2; round++)
                            for (int y = 16; y < settled.Height - 12; y += 24)
                            {
                                Desktop.SlideMouse(new Point(settled.Left + settled.Width / 2, settled.Top + y));
                                for (int pause = 0; pause < 8; pause++)
                                { Thread.Sleep(30); positions.Add(Desktop.BoundsOf(popup)); }
                            }
                        output.WriteLine($"Menu navigation: settled {settled}; observed {string.Join(", ", positions.Distinct())}; live={view.LiveInteraction is not null}");
                        // Keep the desired stationary-menu acceptance explicitly skipped until PIP-501 is resolved.
                        // The active flow still verifies real navigation and Duplicate tab, without claiming no flicker.
                        if (_requireStationary) Assert.True(positions.All(p => p == settled),
                            $"Tab menu moved during navigation: initial {settled}; observed {string.Join(", ", positions.Distinct())}; live={view.LiveInteraction is not null}; ended={view.LastVisitEnd}; {LastMenu}");
                        Assert.True(Desktop.WaitFor(() => MenuItemAt() is var candidate &&
                            view.Bounds.IntersectsWith(new Rectangle(candidate - new Size(400, 400), new Size(800, 800))), 2000));
                        menuItem = MenuItemAt();
                        Desktop.SlideMouse(menuItem);
                        Thread.Sleep(150);
                        Desktop.MouseButton(true); Thread.Sleep(50); Desktop.MouseButton(false);
                        Check(() => BrowserAccessibility.Read(window).Count(c => c.Type == 50019) == tabs + 1, "Duplicate tab");
                        Check(() => view.PressOutcomes.Last() == PressOutcome.Popup, "Menu click outcome " + string.Join(",", view.PressOutcomes));

                        // A double-click on a tab means something of its own, which automation can't do: the second
                        // press is reported as unsupported, and only the first click acts.
                        Desktop.SlideMouse(new Point(view.Left + view.Width / 2, view.Top + view.Height / 2));
                        Check(() => view.LiveInteraction is not null, "Visit after the menu");
                        Thread.Sleep(200);
                        ClickControl(c => c.Type == 50019 && c.Name == folder, last: true); // The folder's tab now has a duplicate.
                        mouse_event(2, 0, 0, 0, 0); Thread.Sleep(40); mouse_event(4, 0, 0, 0, 0);
                        Check(() => view.PressOutcomes.Last() == PressOutcome.Unsupported, "Double-click outcome " + string.Join(",", view.PressOutcomes));

                        // A click made just before the pointer leaves the view still happens: Back, in the tab with history.
                        ClickControl(c => c.Type == 50019 && c.Name == folder, first: true);
                        Thread.Sleep(300);
                        ClickControl(c => c.Type == 50000 && c.Name == "Back");
                        Desktop.SlideMouse(new Point(view.Left - 60, view.Top - 60));
                        Check(() => WindowInfo.Title(window).StartsWith(Path.GetFileName(root), StringComparison.Ordinal), "Back, then leaving at once");
                        Check(() => view.PressOutcomes.Last() == PressOutcome.Delivered, "Late outcome " + string.Join(",", view.PressOutcomes));
                    }
                    catch (Exception e) { failure = e; }
                    finally { Desktop.MouseButton(false); Desktop.MoveMouse(home); }
                });
                driver.Start();
                while (driver.IsAlive) { Application.DoEvents(); Thread.Sleep(5); }
                view.Close();
                if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
            });
        }
        finally
        {
            PipInteraction.DiagnoseInput = false;
            if (window != 0) CloseWindow(window);
            Directory.Delete(root, true);
        }
    }

    // ?? Used directly (roadmap P1-3, 14 Nov 2026) ?????????????????????????????????????

    /// <summary>The names of the items selected in the test's Explorer window, as Explorer itself reports them.</summary>
    internal static string[] Selected(nint window)
    {
        if (Type.GetTypeFromProgID("Shell.Application") is not { } type || Activator.CreateInstance(type) is not { } shell) return [];
        try
        {
            foreach (dynamic tab in ((dynamic)shell).Windows())
            {
                if ((long)tab.HWND != window.ToInt64()) continue;
                var names = new List<string>();
                foreach (dynamic item in tab.Document.SelectedItems()) names.Add((string)item.Name);
                return [.. names];
            }
        }
        catch (System.Runtime.InteropServices.COMException) { }
        catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        finally { System.Runtime.InteropServices.Marshal.ReleaseComObject(shell); }
        return [];
    }

    /// <summary>
    /// Opens a folder in Explorer, a view of it used directly, and runs the steps on
    /// another thread with a mapping from a point on the screen over the original to the view.
    /// </summary>
    private static void InView(string root, Action<nint, PipWindow, Func<Point, Point>> steps, WindowController? windows = null, bool maximized = false)
    {
        nint window = 0;
        try
        {
            window = TestExplorer.Open(root);
            if (window == 0) { Skipped.Because(TestExplorer.OpenedAsATab); return; }
            User32.ShowWindow(window, 9);
            // Maximized as the owner's, 800 by 420 when restored (picked up at that size, the list was laid out again).
            User32.SetWindowPos(window, 0, 100, 80, maximized ? 800 : 900, maximized ? 420 : 640, 0x14);
            if (maximized) User32.ShowWindow(window, 3);
            Thread.Sleep(1200);
            Assert.Equal(maximized, User32.IsZoomed(window));
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                using var view = new PipWindow(window, windows ?? new WindowController([]));
                view.ShowOnTop();
                view.Location = new Point(1050, 220);
                view.SetInteractive(true);
                Assert.True(view.CanInteract, "File Explorer isn't used directly.");
                Exception? failure = null;
                Point home = Desktop.CursorPosition();
                var driver = new Thread(() =>
                {
                    try
                    {
                        Desktop.SlideMouse(new Point(view.Left + view.Width / 2, view.Top + view.Height / 2));
                        Assert.True(Desktop.WaitFor(() => view.LiveInteraction is not null), "No visit.");
                        Thread.Sleep(500);
                        Point ToView(Point onScreen)
                        {
                            Rectangle source = Desktop.BoundsOf(window);
                            var (area, shown) = view.LiveInteraction!.CurrentGeometry;
                            return new(area.Left + (int)Math.Round((onScreen.X - source.Left - shown.Left) * (double)area.Width / shown.Width),
                                area.Top + (int)Math.Round((onScreen.Y - source.Top - shown.Top) * (double)area.Height / shown.Height));
                        }
                        steps(window, view, ToView);
                    }
                    catch (Exception e) { failure = e; }
                    finally { Desktop.MouseButton(false); Desktop.MoveMouse(home); }
                });
                driver.Start();
                while (driver.IsAlive) { Application.DoEvents(); Thread.Sleep(5); }
                view.Close();
                if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
            });
        }
        finally
        {
            PipInteraction.DiagnoseInput = false;
            if (window != 0) CloseWindow(window);
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    private static Point Middle(Rectangle bounds) => new(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);

    /// <summary>A file in the list by the name Explorer shows, which leaves out known extensions: the tests' files have none.</summary>
    private static BrowserAccessibility.Control Item(nint window, string name) =>
        Assert.Single(BrowserAccessibility.Read(window), c => c.Type == 50007 && c.Name == name && c.Bounds.Width > 0);

    /// <summary>
    /// The part of a row that shows. With a wide navigation pane (the owner's, 8 Dec) a narrow window's list scrolls
    /// sideways: the row's middle was past the window's edge and the drag started on the desktop.
    /// </summary>
    private static Rectangle Visible(nint window, Rectangle row)
    {
        Rectangle shown = Rectangle.Intersect(row, Desktop.BoundsOf(window));
        foreach (var list in BrowserAccessibility.Read(window).Where(c => c.Type == 50008 && c.Bounds.Contains(Middle(row) with { X = c.Bounds.Left + 1 })))
            shown = Rectangle.Intersect(shown, list.Bounds);
        return shown.Width > 0 ? shown : row;
    }

    /// <summary>
    /// Owner, 17 Nov (beta 9): minimizing a view used directly showed its hidden original instead and the view came
    /// back. After a click in it, by the view's own minimize button or its menu, it goes to the taskbar and the
    /// original stays hidden.
    /// </summary>
    [Theory]
    [InlineData("the view's button")]
    [InlineData("the view's menu")]
    public void Minimizing_a_view_used_directly_keeps_its_original_hidden(string button)
    {
        string root = Directory.CreateTempSubdirectory("WinScreenExplorer-").FullName;
        File.WriteAllText(Path.Combine(root, "a-file"), "x");
        var windows = new WindowController([]);
        InView(root, (window, view, toView) =>
        {
            Desktop.SlideMouse(toView(Middle(Item(window, "a-file").Bounds)));
            Thread.Sleep(150);
            Desktop.MouseButton(true); Thread.Sleep(50); Desktop.MouseButton(false);
            Thread.Sleep(600);
            Point target;
            Desktop.SlideMouse(new Point(view.Left + view.Width / 2, view.Top + 10));
            Assert.True(Desktop.WaitFor(() => (bool)view.Invoke(() => view.OwnedForms.OfType<PipTitleBar>().Any(b => b.Visible)), 3000),
                "No title bar.");
            if (button == "the view's button")
                target = (Point)view.Invoke(() => Middle(view.OwnedForms.OfType<PipTitleBar>().First().MinimizeBounds));
            else
            {
                Desktop.SlideMouse((Point)view.Invoke(() => Middle(view.OwnedForms.OfType<PipTitleBar>().First().TitleTextBounds)));
                Thread.Sleep(150);
                Desktop.MouseButton(true, right: true); Thread.Sleep(50); Desktop.MouseButton(false, right: true);
                Assert.True(Desktop.WaitFor(() => (bool)view.Invoke(() => view.ContextMenuStrip!.Visible), 3000), "No menu.");
                Thread.Sleep(300);
                target = (Point)view.Invoke(() =>
                {
                    ToolStripItem item = view.ContextMenuStrip!.Items.Cast<ToolStripItem>().First(i => i.Text == WinScreen.Localization.UiText.T("pip.minimize"));
                    return Middle(view.ContextMenuStrip.RectangleToScreen(item.Bounds));
                });
            }
            Desktop.SlideMouse(target);
            Thread.Sleep(200);
            Desktop.MouseButton(true); Thread.Sleep(50); Desktop.MouseButton(false);
            Thread.Sleep(1500);
            Assert.True((bool)view.Invoke(() => view.IsSuspended), $"The view isn't minimized (by {button}); last reveal {view.LastReveal}; " +
                $"hidden {windows.IsHidden(window)}, iconic {User32.IsIconic(window)}; presses {string.Join(",", view.PressOutcomes)}.");
            Assert.True(windows.IsHidden(window), $"The original was shown (by {button}).");
            Assert.NotEqual(window, User32.GetForegroundWindow());
        }, windows);
    }

    /// <summary>A click selects a file, F2 and typing rename it, through a view.</summary>
    [Fact]
    public void A_file_is_renamed_by_typing_through_a_view()
    {
        string root = Directory.CreateTempSubdirectory("WinScreenExplorer-").FullName;
        File.WriteAllText(Path.Combine(root, "rename-me"), "x");
        InView(root, (window, view, toView) =>
        {
            Desktop.SlideMouse(toView(Middle(Item(window, "rename-me").Bounds)));
            Thread.Sleep(150);
            Desktop.MouseButton(true); Thread.Sleep(50); Desktop.MouseButton(false);
            Assert.True(Desktop.WaitFor(() => Selected(window).SequenceEqual(["rename-me"]), 3000),
                "The click didn't select the file: " + string.Join(",", Selected(window)));
            Desktop.Press(Keys.F2);
            Thread.Sleep(400);
            foreach (Keys key in new[] { Keys.T, Keys.Y, Keys.P, Keys.E, Keys.D }) Desktop.Press(key);
            Desktop.Press(Keys.Enter);
            Assert.True(Desktop.WaitFor(() => File.Exists(Path.Combine(root, "typed")), 4000),
                "Typing didn't rename it: " + string.Join(",", Directory.GetFiles(root).Select(Path.GetFileName)));
            Assert.DoesNotContain(PressOutcome.Unconfirmed, view.PressOutcomes);
        });
    }

    /// <summary>
    /// A file dragged out of a view: Windows' drag and drop follows the real pointer and can't be passed on as
    /// messages, so the press waits, and once it moves past the drag distance the real window, nearly see-through,
    /// takes a press on the file under the pointer, and the drag is its own (owner, 17 Nov). Once Windows carries it the
    /// window goes back out of sight: shown at its own size around the hand, it covered where a quick hand let go, and
    /// a press could land beside the file (owner, 21 Nov). To another window, onto another view, which hands its own
    /// window over, and to the desktop. Both originals stay hidden after, and the view stays out of the way until the
    /// drag is let go.
    /// </summary>
    [Theory]
    [InlineData("to another window")]
    [InlineData("to another window, quickly")] // 200 ms from the press to letting go, without a pause.
    // The owner's: from a maximized original, which keeps its size (picked up smaller, it was laid out again and the
    // file was lost).
    [InlineData("to another window, from a maximized window")]
    [InlineData("to another window, quickly, from a maximized window")]
    // Below 25 other files: at the restored size that row was out of sight.
    [InlineData("to another window, from a maximized window, down a full folder")]
    [InlineData("to another window, quickly, from a maximized window, down a full folder")]
    [InlineData("to another view")]
    // To the desktop: runs where the desktop can be reached (the VM).
    [InlineData("to the desktop")]
    public void A_file_is_dragged_out_of_a_view(string how)
    {
        bool quickly = how.Contains(", quickly", StringComparison.Ordinal);
        bool maximized = how.Contains(", from a maximized window", StringComparison.Ordinal);
        bool full = how.EndsWith(", down a full folder", StringComparison.Ordinal);
        string where = how.Split(',')[0];
        // The desktop: the file lands where it is let go (it once landed offset by the original's parked place), and
        // no other icon is selected on the way (the owner saw a drag select icons there).
        nint desktopList = DesktopList();
        string onDesktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "drag-me");
        Point desktopSpot = Point.Empty;
        if (where == "to the desktop")
        {
            // Only in the test VM: on the owner's PC the spot can be an app's icon, which opens with the file.
            if (!DisplayScale.Allowed) { Skipped.Because("A drop on the desktop runs only in the test VM, with a desktop of its own."); return; }
            if (desktopList == 0 || File.Exists(onDesktop) || Directory.Exists(onDesktop)) { Skipped.Because("No desktop to drop on, or a drag-me there already."); return; }
            desktopSpot = OpenDesktopSpot();
            if (desktopSpot == Point.Empty) { Skipped.Because("Windows cover every part of the desktop."); return; }
        }
        string root = Directory.CreateTempSubdirectory("WinScreenExplorer-").FullName;
        string other = Directory.CreateTempSubdirectory("WinScreenTarget-").FullName;
        File.WriteAllText(Path.Combine(root, "drag-me"), "x");
        if (full)
            for (int filler = 0; filler < 25; filler++) File.WriteAllText(Path.Combine(root, $"a-filler-{filler:00}"), "x");
        nint target = 0;
        PipWindow? second = null;
        var shared = new WindowController([]);
        try
        {
            if (where is "to another window" or "to another view")
            {
                target = TestExplorer.Open(other);
                if (target == 0) { Skipped.Because(TestExplorer.OpenedAsATab); return; }
                User32.ShowWindow(target, 9);
                User32.SetWindowPos(target, 0, 60, 600, 800, 380, 0x14);
                Thread.Sleep(1000);
            }
            InView(root, (window, view, toView) =>
            {
                if (where == "to another view")
                    view.Invoke(() =>
                    {
                        second = new PipWindow(target, shared);
                        second.ShowOnTop();
                        second.Location = new Point(1050, 640);
                        second.HideOriginalByDefault();
                    });
                Thread.Sleep(800);
                Rectangle file = Item(window, "drag-me").Bounds;
                Point start = toView(Middle(file));
                Point end = where switch
                {
                    "to another window" => new Point(Desktop.BoundsOf(target).Left + Desktop.BoundsOf(target).Width * 7 / 10, Desktop.BoundsOf(target).Bottom - 80),
                    "to another view" => new Point(second!.Bounds.Left + second.Bounds.Width * 7 / 10, second.Bounds.Top + second.Bounds.Height * 6 / 10),
                    "to the desktop" => desktopSpot,
                    _ => throw new ArgumentException(where),
                };
                var log = new System.Text.StringBuilder($"start {start} end {end}; ");
                Desktop.SlideMouse(start);
                Thread.Sleep(250);
                Desktop.MouseButton(true);
                if (quickly)
                {
                    Thread.Sleep(60);
                    uint explorerThread = User32.GetWindowThreadProcessId(window, out _);
                    bool carried = false;
                    for (int step = 1; step <= 25; step++)
                    {
                        Desktop.SlideMouse(new Point(start.X + (end.X - start.X) * step / 25, start.Y + (end.Y - start.Y) * step / 25));
                        Thread.Sleep(8);
                        carried |= DragAndDrop.Running(explorerThread);
                    }
                    for (int wait = 0; wait < 8; wait++) { Thread.Sleep(50); carried |= DragAndDrop.Running(explorerThread); }
                    log.Append($"Windows carried it {carried}; ");
                    Desktop.MouseButton(false);
                    Thread.Sleep(2500);
                    string[] landed = Directory.GetFileSystemEntries(other).Select(Path.GetFileName).OfType<string>().ToArray();
                    log.Append($"picked {view.DragsPickedUp} ({view.LastPickup}) press {view.LastPickupPress}; arrived [{string.Join(",", landed)}]; aside {view.SteppedAside}; concealed {WindowInfo.IsConcealed(window)}");
                    output.WriteLine(log.ToString());
                    Assert.True(view.LastPickup == "on drag-me" && carried, "Not pressed on the file the view showed, or Windows didn't carry it: " + log);
                    Assert.True(landed.SequenceEqual(["drag-me"]), "The file didn't arrive: " + log);
                    Assert.True(!view.SteppedAside && view.KeepsUpdating && WindowInfo.IsConcealed(window), "The view or its original didn't go back: " + log);
                    return;
                }
                Thread.Sleep(150);
                Desktop.SlideMouse(new Point(start.X + 8, start.Y + 3)); // Past the drag distance: picked up.
                Assert.True(Desktop.WaitFor(() => view.DragsPickedUp == 1, 2000), "Not picked up.");
                // On a little, as a hand goes on: Explorer starts its drag (until then it answers nothing).
                Point onward = Desktop.CursorPosition();
                Desktop.SlideMouse(new Point(onward.X + 6, onward.Y + 4));
                Thread.Sleep(300);
                log.Append($"picked {view.DragsPickedUp} ({view.LastPickup}) press {view.LastPickupPress} (view {view.Bounds}) end {end}; ");
                // Pressed on the file the view showed, at the original's own size.
                Assert.Equal("on drag-me", view.LastPickup);
                // Never shown: no picture grows into its place, and with Windows carrying the drag it is out of sight.
                Assert.Equal(0, view.GrowsStarted);
                Assert.True(Desktop.WaitFor(() => !view.HandingOverDrop && WindowInfo.IsConcealed(window), 1000),
                    "The original stayed up while Windows carried the drag: " + log);
                Point from = Desktop.CursorPosition();
                for (int step = 1; step <= 30; step++)
                {
                    Desktop.SlideMouse(new Point(from.X + (end.X - from.X) * step / 30, from.Y + (end.Y - from.Y) * step / 30));
                    Thread.Sleep(40);
                    if (step % 10 == 0)
                        log.Append($"[{step}: under={WindowInfo.ClassName(Desktop.TopWindowAt(Desktop.CursorPosition()))} handing={view.HandingOverDrop} second={second?.HandingOverDrop}] ");
                }
                Thread.Sleep(500);
                int selectedOnDesktop = desktopList == 0 ? 0 : (int)User32.SendMessage(desktopList, 0x1032, 0, 0); // LVM_GETSELECTEDCOUNT
                // Out of the way until the drag is let go, even once the original has gone back (owner, 17 Nov).
                bool asideWhileHeld = view.SteppedAside;
                Desktop.MouseButton(false);
                Thread.Sleep(2500);
                log.Append($"aside while held {asideWhileHeld}, after {view.SteppedAside}; ");
                Assert.True(asideWhileHeld, "The view came back before the drag was let go: " + log);
                Assert.False(view.SteppedAside, "The view didn't come back after the drag: " + log);
                string[] arrived = where switch
                {
                    "to the desktop" => File.Exists(onDesktop) ? ["drag-me"] : [],
                    _ => Directory.GetFileSystemEntries(other).Select(Path.GetFileName).OfType<string>().ToArray(),
                };
                if (where == "to the desktop")
                {
                    log.Append($"selected on the desktop while dragging: {selectedOnDesktop}; ");
                    Assert.True(selectedOnDesktop == 0, "The drag selected icons on the desktop: " + log);
                    if (arrived.Length == 1)
                    {
                        Rectangle icon = BrowserAccessibility.Read(desktopList).FirstOrDefault(c => c.Type == 50007 && c.Name == "drag-me")?.Bounds ?? Rectangle.Empty;
                        log.Append($"icon at {icon}; ");
                        Assert.True(icon.Width > 0 && Math.Abs(Middle(icon).X - end.X) < 150 && Math.Abs(Middle(icon).Y - end.Y) < 150,
                            "The file landed away from where it was let go: " + log);
                    }
                }
                log.Append($"after: arrived [{string.Join(",", arrived)}]; source still has it {File.Exists(Path.Combine(root, "drag-me"))}; hidden={view.KeepsUpdating} concealed={WindowInfo.IsConcealed(window)} handing={view.HandingOverDrop}; fg={WindowInfo.ClassName(User32.GetForegroundWindow())}");
                output.WriteLine(log.ToString());
                Assert.True(view.DragsPickedUp == 1, "The drag wasn't handed over: " + log);
                Assert.True(arrived.SequenceEqual(["drag-me"]), "The file didn't arrive: " + log);
                Assert.True(view.KeepsUpdating && WindowInfo.IsConcealed(window), "The original didn't hide again: " + log);
                Assert.True(second?.KeepsUpdating != false, "The other view's original didn't hide again: " + log);
                Assert.True(second is null || second.GrowsStarted == (WindowsAnimations.On ? 1 : 0), "No picture grew into the other original's place: " + log);
                Assert.Equal(0, User32.FindWindow(null, "WinScreen.GrowingPicture")); // Gone once it has grown.
            }, shared, maximized);
        }
        finally
        {
            second?.Invoke(() => second.Close());
            if (target != 0) CloseWindow(target);
            try { Directory.Delete(other, true); } catch (IOException) { }
            if (where == "to the desktop" && File.Exists(onDesktop)) File.Delete(onDesktop); // The test's own file only.
        }
    }

    /// <summary>
    /// A file dragged from an ordinary Explorer window onto an Explorer view lands in the view's window, also while
    /// WinScreen runs as administrator, where the view only sees it from the pointer. A button merely held over the
    /// view (here a selection box started in the other window) doesn't bring the original up (owner, 17 Nov).
    /// </summary>
    [Theory]
    [InlineData("a file")]
    [InlineData("a held button")]
    [InlineData("a file from the desktop")]
    public void A_file_dragged_from_another_explorer_window_lands_in_an_explorer_view(string what)
    {
        // The desktop's own icons: only in the test VM, whose desktop is put back after every run (on the owner's PC a
        // file there would move their icons).
        bool fromDesktop = what == "a file from the desktop";
        string desktopFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "come-in");
        if (fromDesktop && (!DisplayScale.Allowed || DesktopList() == 0 || File.Exists(desktopFile)))
        { Skipped.Because("A drag from the desktop runs only in the test VM, with a desktop of its own."); return; }
        string root = Directory.CreateTempSubdirectory("WinScreenExplorer-").FullName;
        string other = Directory.CreateTempSubdirectory("WinScreenSource-").FullName;
        File.WriteAllText(fromDesktop ? desktopFile : Path.Combine(other, "come-in"), "x");
        nint source = fromDesktop ? DesktopList() : TestExplorer.Open(other);
        try
        {
            if (source == 0)
            {
                Skipped.Because(TestExplorer.OpenedAsATab);
                try { Directory.Delete(root, true); } catch (IOException) { }
                return;
            }
            if (fromDesktop)
            {
                // The icon appears a moment after the file does; it must be in sight to be dragged.
                Assert.True(Desktop.WaitFor(() => BrowserAccessibility.Read(source).Any(c => c.Type == 50007 && c.Name == "come-in" && c.Bounds.Width > 0), 5000), "No icon on the desktop.");
                Point icon = Middle(Item(source, "come-in").Bounds);
                if (User32.GetAncestor(Desktop.TopWindowAt(icon), User32.GA_ROOT) != User32.GetAncestor(source, User32.GA_ROOT))
                { Skipped.Because("A window covers the icon on the desktop."); return; }
            }
            else
            {
                User32.ShowWindow(source, 9);
                User32.SetWindowPos(source, 0, 60, 560, 800, 420, 0x14);
            }
            Thread.Sleep(1200);
            InView(root, (window, view, toView) =>
            {
                Rectangle sourceBounds = Desktop.BoundsOf(source);
                Rectangle item = Visible(source, Item(source, "come-in").Bounds);
                // Empty space below the file, in the other window: a press there starts a selection box.
                Point start = what != "a held button" ? Middle(item) : new Point(item.Left + 40, Math.Min(item.Bottom + 120, sourceBounds.Bottom - 40));
                bool everHanded = false, everDragged = false;
                Point end = new(view.Bounds.Left + view.Bounds.Width * 7 / 10, view.Bounds.Top + view.Bounds.Height * 7 / 10);
                var log = new System.Text.StringBuilder($"start {start} end {end}; ");
                Desktop.SlideMouse(start);
                Thread.Sleep(250);
                if (what != "a held button")
                {
                    // Explorer drags only a file that is already selected (owner, 8 Dec): click it first, then wait out
                    // the double-click time so the press that starts the drag doesn't open it.
                    Desktop.MouseButton(true);
                    Thread.Sleep(60);
                    Desktop.MouseButton(false);
                    Thread.Sleep((int)SystemInformation.DoubleClickTime + 300);
                }
                Desktop.MouseButton(true);
                Thread.Sleep(150);
                for (int step = 1; step <= 30; step++)
                {
                    Desktop.SlideMouse(new Point(start.X + (end.X - start.X) * step / 30, start.Y + (end.Y - start.Y) * step / 30));
                    Thread.Sleep(40);
                    everHanded |= view.HandingOverDrop;
                    if (fromDesktop && step % 5 == 0) everDragged |= DragThreads(source) != "none";
                    if (step % 10 == 0)
                        log.Append($"[{step}: under={WindowInfo.ClassName(Desktop.TopWindowAt(Desktop.CursorPosition()))} handing={view.HandingOverDrop} live={view.LiveInteraction is not null} original={Desktop.BoundsOf(window)} dnd={DragAndDrop.Running(User32.GetWindowThreadProcessId(source, out _))} dndAny={DragThreads(source)} fg={WindowInfo.ClassName(User32.GetForegroundWindow())}] ");
                }
                // The original comes up with the view's spot under the pointer, kept on the screen: on with the drag to its
                // file list, as a hand would (with a wide folder pane the spot can be over a folder).
                if (what == "a file")
                {
                    Assert.True(view.HandingOverDrop, "The original didn't come up for the drop: " + log);
                    nint list = ChildWindows.Of(window, 200).FirstOrDefault(c => WindowInfo.ClassName(c) == "SHELLDLL_DefView" && User32.IsWindowVisible(c));
                    Assert.True(list != 0, "No file list in the original.");
                    Rectangle files = Desktop.BoundsOf(list);
                    Point from = Desktop.CursorPosition(), into = new(files.Left + files.Width * 2 / 3, files.Top + files.Height * 2 / 3);
                    for (int step = 1; step <= 10; step++)
                    {
                        Desktop.SlideMouse(new Point(from.X + (into.X - from.X) * step / 10, from.Y + (into.Y - from.Y) * step / 10));
                        Thread.Sleep(30);
                    }
                    log.Append($"on to the file list {files} at {into}; ");
                }
                for (int wait = 0; wait < 10; wait++) { Desktop.NudgeMouse(wait % 2 == 0 ? 2 : -2, 0); Thread.Sleep(80); everHanded |= view.HandingOverDrop; }
                log.Append($"before release: handing={view.HandingOverDrop} under={WindowInfo.ClassName(Desktop.TopWindowAt(Desktop.CursorPosition()))} original={Desktop.BoundsOf(window)}; ");
                Desktop.MouseButton(false);
                Thread.Sleep(2500);
                log.Append($"after: arrived {File.Exists(Path.Combine(root, "come-in"))}; hidden={view.KeepsUpdating}");
                output.WriteLine(log.ToString());
                // In the test VM, Windows never starts a drag from a desktop icon for simulated input (18 Nov: no thread of
                // Explorer's ran drag and drop): then there is nothing to test here, and it says so.
                if (fromDesktop && !everDragged && !File.Exists(Path.Combine(root, "come-in")))
                { Skipped.Because("Windows didn't start a drag from the desktop icon for simulated input."); return; }
                if (what != "a held button") Assert.True(File.Exists(Path.Combine(root, "come-in")), log.ToString());
                else Assert.False(everHanded, "A held button brought the original up: " + log);
            });
        }
        finally
        {
            if (!fromDesktop) CloseWindow(source);
            try { Directory.Delete(other, true); } catch (IOException) { }
            if (fromDesktop) try { File.Delete(desktopFile); } catch (IOException) { }
        }
    }

    /// <summary>Which threads of a window's program Windows' drag and drop holds the mouse on now, for the log.</summary>
    private static string DragThreads(nint window)
    {
        User32.GetWindowThreadProcessId(window, out uint process);
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById((int)process);
            var running = p.Threads.Cast<System.Diagnostics.ProcessThread>().Where(t => DragAndDrop.Running((uint)t.Id)).Select(t => t.Id).ToList();
            return running.Count == 0 ? "none" : string.Join("+", running) + $" (window's {User32.GetWindowThreadProcessId(window, out _)})";
        }
        catch (ArgumentException) { return "gone"; }
    }

    /// <summary>The desktop's icon list, or zero.</summary>
    private static nint DesktopList()
    {
        foreach (string host in new[] { "Progman", "WorkerW" })
            for (nint top = User32.FindWindowEx(0, 0, host, null); top != 0; top = User32.FindWindowEx(0, top, host, null))
                if (User32.FindWindowEx(top, 0, "SHELLDLL_DefView", null) is var view and not 0 &&
                    User32.FindWindowEx(view, 0, "SysListView32", null) is var list and not 0) return list;
        return 0;
    }

    /// <summary>A point on the main screen, away from the views' corner, where the desktop itself is the top window.</summary>
    private static Point OpenDesktopSpot()
    {
        Rectangle area = Screen.PrimaryScreen!.WorkingArea;
        for (int y = area.Bottom - 120; y > area.Top + 120; y -= 60)
            for (int x = area.Left + 120; x < area.Right - 120; x += 60)
            {
                if (x > 1000 && y < 900) continue; // The views' corner.
                nint root = User32.GetAncestor(Desktop.TopWindowAt(new Point(x, y)), User32.GA_ROOT);
                if (WindowInfo.ClassName(root) is "Progman" or "WorkerW") return new Point(x, y);
            }
        return Point.Empty;
    }

    /// <summary>A drag over the empty part of the list selects the files it crosses, through a view.</summary>
    [Fact]
    public void A_drag_selects_files_through_a_view()
    {
        string root = Directory.CreateTempSubdirectory("WinScreenExplorer-").FullName;
        foreach (string name in new[] { "a-first", "b-second", "c-third" }) File.WriteAllText(Path.Combine(root, name), "x");
        InView(root, (window, view, toView) =>
        {
            Rectangle first = Item(window, "a-first").Bounds, third = Item(window, "c-third").Bounds;
            // From the empty space right of the list's rows, up and across the three of them.
            Rectangle list = Desktop.BoundsOf(window);
            Point start = new(Math.Min(list.Right - 40, third.Right + 120), third.Bottom + 30);
            Point end = new(first.Left + first.Width / 3, first.Top + first.Height / 2);
            Desktop.SlideMouse(toView(start));
            Thread.Sleep(150);
            Desktop.MouseButton(true);
            Thread.Sleep(100);
            for (int step = 1; step <= 12; step++)
            {
                Desktop.SlideMouse(toView(new Point(start.X + (end.X - start.X) * step / 12, start.Y + (end.Y - start.Y) * step / 12)));
                Thread.Sleep(40);
            }
            Thread.Sleep(150);
            Desktop.MouseButton(false);
            Assert.True(Desktop.WaitFor(() => Selected(window).Length == 3, 3000),
                "The drag selected: " + string.Join(",", Selected(window)));
        });
    }

    /// <summary>The wheel scrolls a long list, through a view.</summary>
    [Fact]
    public void The_wheel_scrolls_the_file_list_through_a_view()
    {
        string root = Directory.CreateTempSubdirectory("WinScreenExplorer-").FullName;
        for (int i = 0; i < 120; i++) File.WriteAllText(Path.Combine(root, $"file-{i:000}"), "x");
        InView(root, (window, view, toView) =>
        {
            PipInteraction.DiagnoseInput = true;
            Rectangle before = Item(window, "file-000").Bounds;
            Desktop.SlideMouse(toView(new Point(before.Left + before.Width / 2, before.Top + before.Height * 3)));
            Thread.Sleep(200);
            for (int i = 0; i < 4; i++) { mouse_event(0x800, 0, 0, unchecked((uint)-120), 0); Thread.Sleep(100); }
            Assert.True(Desktop.WaitFor(() => BrowserAccessibility.Read(window).FirstOrDefault(c => c.Type == 50007 && c.Name == "file-000") is not { } now ||
                    now.Bounds.Width == 0 || now.Bounds.Top < before.Top - 10, 3000),
                $"The list didn't scroll: first row was {before}, now {BrowserAccessibility.Read(window).FirstOrDefault(c => c.Type == 50007 && c.Name == "file-000")?.Bounds}; " +
                "outcomes " + string.Join(",", view.PressOutcomes) + Environment.NewLine +
                string.Join(Environment.NewLine, view.LiveInteraction?.InputDiagnostics ?? []));
            Assert.DoesNotContain(PressOutcome.Unconfirmed, view.PressOutcomes);
        });
    }
}
