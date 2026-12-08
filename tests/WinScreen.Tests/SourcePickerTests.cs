using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using Xunit;

namespace WinScreen.Tests;

/// <summary>What the parts of Choose what to show do, now that region and removal sit where they belong.</summary>
[Trait("Category", "RealWindows")]
public sealed class SourcePickerTests
{
    private static IEnumerable<Control> Descendants(Control root) => root.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Descendants(child)));

    private static void Pump() { for (int i = 0; i < 8; i++) { Application.DoEvents(); Thread.Sleep(20); } }

    private static Bitmap Shot(Form window)
    {
        var picture = new Bitmap(window.Width, window.Height);
        using Graphics g = Graphics.FromImage(picture);
        nint dc = g.GetHdc();
        try { Native.User32.PrintWindow(window.Handle, dc, 2 /* PW_RENDERFULLCONTENT */); }
        finally { g.ReleaseHdc(dc); }
        return picture;
    }

    /// <summary>Region is one of the kinds of thing to show: its main button drags out part of the chosen display.</summary>
    [Fact]
    public void Choosing_Region_makes_the_main_button_drag_out_part_of_the_display()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var picker = new PipSourcePicker(_ => true);
            string? wanted = null;
            picker.RegionWanted += device => wanted = device;
            picker.Show();
            Pump();
            ComboBox kind = Descendants(picker).OfType<ComboBox>().First(box => box.Items.Count == 4);
            kind.SelectedIndex = 2;
            Pump();
            ListBox list = Descendants(picker).OfType<PipSourceRows>().Single();
            if (list.SelectedIndex < 0) list.SelectedIndex = 0;
            Button main = (Button)picker.AcceptButton!;
            Assert.Equal(WinScreen.Localization.UiText.T("pip.sources.selectRegion"), main.Text);
            Assert.Contains(Descendants(picker).OfType<Button>(), button => button.Visible && button.Enabled &&
                button.Text == WinScreen.Localization.UiText.T("pip.sources.exactArea"));
            main.PerformClick();
            Pump();
            Assert.NotNull(wanted);
            Assert.True(picker.IsDisposed);
        });
    }

    /// <summary>
    /// 9 Dec 2026, owner: a thick dark sideways bar showed along the bottom of the list. The list never scrolls sideways
    /// or shows Windows' bar for it. The owner's list scrolled (9 windows), so enough windows of the test's own are open
    /// to make it scroll too.
    /// </summary>
    [Fact]
    public void The_list_never_shows_a_sideways_scroll_bar()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var extra = Enumerable.Range(1, 8).Select(i => new Form
            {
                Text = "Sideways bar check " + i, Size = new Size(300, 200),
                StartPosition = FormStartPosition.Manual, Location = new Point(-3000 + i * 10, 100),
            }).ToList();
            try
            {
                foreach (Form window in extra) window.Show();
                Pump();
                using var picker = new PipSourcePicker(_ => true);
                picker.Show();
                Pump();
                ListBox list = Descendants(picker).OfType<PipSourceRows>().Single();
                foreach (Size size in new[] { picker.Size, new Size(picker.Width + 200, picker.Height + 100), picker.MinimumSize, picker.Size })
                {
                    picker.Size = size;
                    Pump();
                    Assert.True(list.Items.Count * list.ItemHeight > list.Parent!.ClientSize.Height, $"The list doesn't scroll at {size}.");
                    Assert.True((Native.User32.GetWindowLongPtr(list.Handle, Native.User32.GWL_STYLE) & 0x00100000) == 0, $"A sideways bar shows at {size}.");
                    Assert.True(list.Width - list.Parent.ClientSize.Width <= SystemInformation.GetVerticalScrollBarWidthForDpi(list.DeviceDpi),
                        "More than Windows' own bar lies past the list's visible edge.");
                }
                MenuStayOpenTests.SaveShown(picker, "source-picker");
            }
            finally
            {
                foreach (Form window in extra) window.Dispose();
            }
        });
    }

    /// <summary>
    /// 9 Dec 2026, owner (Tray, New view): the chosen row showed a blue box cut off at the right edge. That was Windows'
    /// own selection, painted over the row once the window was in front and the list had the focus, which no earlier
    /// test reached. The owner asked for the list to match Settings, Effects, Apps: the same list, row height and fill,
    /// and the fill reaches as near the right edge as the left. Checked with the picker in front and the list focused.
    /// </summary>
    [Fact]
    public void The_list_matches_the_apps_list_under_Effects_with_the_window_in_front()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            int appsRow;
            using (var settings = new SettingsWindow(new AppSettings { Language = "en" }, new StartWithWindows(tasks: NoTasks.Instance), _ => []))
            {
                settings.Show();
                Pump();
                BackgroundList apps = Descendants(settings).OfType<BackgroundList>().First();
                Assert.IsType<InputFrame>(apps.Parent!.Parent);
                appsRow = apps.ItemHeight;
                settings.Close();
            }

            Desktop.GainForegroundRights();
            using var picker = new PipSourcePicker(_ => true);
            picker.Show();
            Pump();
            Desktop.Activate(picker.Handle);
            ComboBox kind = Descendants(picker).OfType<ComboBox>().First(box => box.Items.Count == 4);
            kind.SelectedIndex = 1;
            Pump();
            PipSourceRows list = Descendants(picker).OfType<PipSourceRows>().Single();
            Assert.IsAssignableFrom<ThemedList>(list);
            Assert.IsType<InputFrame>(list.Parent!.Parent);
            Assert.Equal(appsRow, list.ItemHeight);
            list.Focus();
            list.SelectedIndex = 0;
            Pump();
            Assert.True(list.Focused);
            Assert.Equal(picker.Handle, Native.User32.GetForegroundWindow());

            using Bitmap picture = Shot(picker);
            Control shown = list.Parent!;
            Point corner = shown.PointToScreen(Point.Empty);
            Rectangle row = list.GetItemRectangle(0);
            int x(int fromLeft) => corner.X - picker.Left + fromLeft;
            int y = corner.Y - picker.Top + row.Top + row.Height / 2;
            int Unit(int value) => SettingsStyle.Unit(list, value);
            int selected = SettingsStyle.RowSelectedOn(SettingsStyle.Card).ToArgb();
            Assert.Equal(selected, picture.GetPixel(x(Unit(8)), y).ToArgb());
            Assert.Equal(selected, picture.GetPixel(x(shown.ClientSize.Width / 2), y + Unit(20)).ToArgb());
            Assert.Equal(selected, picture.GetPixel(x(shown.ClientSize.Width - Unit(3)), y).ToArgb());
            Assert.Equal(SettingsStyle.Card.ToArgb(), picture.GetPixel(x(shown.ClientSize.Width - 1), y).ToArgb());
            picker.Close();
        });
    }

    /// <summary>
    /// 9 Dec 2026, owner: an app running as administrator couldn't be chosen in New view, Window, though WinScreen ran
    /// as administrator. Open stayed off because the ordinary copy may not mark that window; the helper opens its view.
    /// A window the helper will open is chosen without being marked here, and a window this copy opens still is.
    /// </summary>
    [Fact]
    public void A_window_the_helper_opens_can_be_chosen_without_being_marked_here()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            using var helped = new Form
            {
                Text = "Helper opens this " + Guid.NewGuid().ToString("N")[..6], Size = new Size(300, 200),
                StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 100),
            };
            helped.Show();
            Pump();
            long Mark() => (long)Native.User32.GetProp(helped.Handle, WinScreen.Windows.WindowIdentity.PropertyName);

            nint chosen = 0;
            bool matched = false;
            using (var picker = new PipSourcePicker(_ => true) { ThroughHelper = window => window == helped.Handle })
            {
                picker.WindowChosen += window => { chosen = window; matched = picker.ChosenWindowMatches; };
                picker.Show();
                Pump();
                ListBox list = Descendants(picker).OfType<PipSourceRows>().Single();
                list.SelectedIndex = Row(list, helped.Handle);
                Pump();
                Button open = (Button)picker.AcceptButton!;
                Assert.True(open.Enabled);
                Assert.Equal(0, Mark());
                open.PerformClick();
                Pump();
            }
            Assert.Equal(helped.Handle, chosen);
            Assert.True(matched);
            Assert.Equal(0, Mark());

            using (var picker = new PipSourcePicker(_ => true))
            {
                picker.Show();
                Pump();
                ListBox list = Descendants(picker).OfType<PipSourceRows>().Single();
                list.SelectedIndex = Row(list, helped.Handle);
                Pump();
                Assert.NotEqual(0, Mark());
                picker.Close();
            }
        });

        static int Row(ListBox list, nint window)
        {
            for (int index = 0; index < list.Items.Count; index++)
                if (list.Items[index] is PipSourceRow { Source: PipChoice choice } && choice.Window == window) return index;
            throw new InvalidOperationException("The test's window isn't listed.");
        }
    }

    /// <summary>A saved source is forgotten from its own row: Delete on the chosen one.</summary>
    [Fact]
    public void Delete_forgets_the_chosen_saved_source()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var saved = new List<PipSourceBookmark> { new() { Name = "Notes", Device = @"\\.\DISPLAY1" }, new() { Name = "Chat", Device = @"\\.\DISPLAY1" } };
            using var picker = new PipSourcePicker(_ => true) { Bookmarks = () => saved };
            picker.BookmarkRemoved += name => saved.RemoveAll(bookmark => bookmark.Name == name);
            picker.Show();
            Pump();
            Descendants(picker).OfType<ComboBox>().First(box => box.Items.Count == 4).SelectedIndex = 3;
            Pump();
            ListBox list = Descendants(picker).OfType<PipSourceRows>().Single();
            list.SelectedIndex = 1;
            list.Focus();
            Native.User32.SendMessage(list.Handle, 0x0100 /* WM_KEYDOWN */, (nint)Keys.Delete, 0);
            Pump();
            Assert.Equal(["Notes"], saved.Select(bookmark => bookmark.Name));
            Assert.Single(list.Items.Cast<object>());
            picker.Close();
        });
    }

    /// <summary>The ✕ on a saved source's row forgets it, as Delete does.</summary>
    [Fact]
    public void The_cross_on_a_saved_source_forgets_it()
    {
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var saved = new List<PipSourceBookmark> { new() { Name = "Notes", Device = @"\\.\DISPLAY1" }, new() { Name = "Chat", Device = @"\\.\DISPLAY1" } };
            using var picker = new PipSourcePicker(_ => true) { Bookmarks = () => saved };
            picker.BookmarkRemoved += name => saved.RemoveAll(bookmark => bookmark.Name == name);
            picker.Show();
            Pump();
            Descendants(picker).OfType<ComboBox>().First(box => box.Items.Count == 4).SelectedIndex = 3;
            Pump();
            PipSourceRows list = Descendants(picker).OfType<PipSourceRows>().Single();
            list.SelectedIndex = 0;
            Rectangle cross = list.RemoveSpot(0);
            Point middle = new(cross.Left + cross.Width / 2, cross.Top + cross.Height / 2);
            const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202;
            Native.User32.SendMessage(list.Handle, WM_LBUTTONDOWN, 1, middle.Y << 16 | middle.X);
            Native.User32.SendMessage(list.Handle, WM_LBUTTONUP, 0, middle.Y << 16 | middle.X);
            Pump();
            Assert.Equal(["Chat"], saved.Select(bookmark => bookmark.Name));
            picker.Close();
        });
    }
}
