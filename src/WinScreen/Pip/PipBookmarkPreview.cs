using WinScreen.Settings;
using static WinScreen.Localization.UiText;

namespace WinScreen.Pip;

internal sealed class PipBookmarkPreview : Form
{
    private readonly PipSourceBookmark _bookmark;
    private readonly Settings.ThemedCombo _display = new() { Dock = DockStyle.Top };
    private readonly PictureBox _picture = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
    private readonly Label _description = new() { AutoSize = true, Dock = DockStyle.Top, ForeColor = Settings.SettingsStyle.Secondary, Padding = new Padding(0, 6, 0, 6) };
    private BookmarkDisplay[] _displays = [];
    internal ResolvedBookmark? Selection { get; private set; }

    internal PipBookmarkPreview(PipSourceBookmark bookmark)
    {
        _bookmark = bookmark;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("pip.bookmarks.preview") + " - " + bookmark.Name;
        Size = new Size(680, 480);
        MinimumSize = new Size(360, 280);
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        ShowInTaskbar = false;
        Font = Settings.SettingsStyle.BodyFont;
        BackColor = Settings.SettingsStyle.Page;
        ForeColor = Settings.SettingsStyle.Text;
        Padding = new Padding(12);
        // Opened from the tray or Settings: on the display the pointer is on.
        Settings.ThemedDialog.CenterIn(this, Screen.FromPoint(Cursor.Position).WorkingArea);
        var open = new Settings.PlainButton { Text = T("common.open"), Primary = true, Margin = new Padding(8, 0, 0, 0) };
        var cancel = new Settings.PlainButton { Text = T("common.cancel"), DialogResult = DialogResult.Cancel, Margin = new Padding(8, 0, 0, 0) };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, 12, 0, 0), BackColor = Settings.SettingsStyle.Page };
        buttons.Controls.AddRange([cancel, open]);
        HandleCreated += (_, _) => Settings.ThemedDialog.ThemeCaption(Handle);
        Controls.AddRange([_picture, _description, _display, buttons]);
        AcceptButton = open;
        CancelButton = cancel;
        _display.AccessibleName = T("pip.sources.displays");
        _picture.AccessibleName = T("pip.bookmarks.resolvedRegion");
        _display.SelectedIndexChanged += (_, _) => UpdatePreview();
        Shown += (_, _) => RefreshDisplays();
        open.Click += (_, _) =>
        {
            if (Selection is not { } selected) return;
            Screen? current = Screen.AllScreens.FirstOrDefault(item => item.DeviceName == selected.Display.Device);
            if (current is null || current.Bounds != selected.Display.Bounds) { RefreshDisplays(); return; }
            DialogResult = DialogResult.OK;
            Close();
        };
    }

    private void RefreshDisplays()
    {
        _displays = Screen.AllScreens.Select(screen => new BookmarkDisplay(screen.DeviceName, screen.Bounds, screen.Primary)).ToArray();
        ResolvedBookmark? resolved = _bookmark.Resolve(_displays);
        _display.Items.Clear();
        _display.Items.AddRange(_displays.Select(display => (object)$"{display.Device} ({display.Bounds.Width}×{display.Bounds.Height})").ToArray());
        _display.SelectedIndex = resolved is null ? -1 : Array.FindIndex(_displays, display => display.Device == resolved.Display.Device);
    }

    private void UpdatePreview()
    {
        if (_display.SelectedIndex < 0) return;
        BookmarkDisplay display = _displays[_display.SelectedIndex];
        Selection = _bookmark.Resolve([display]);
        if (Selection is not { } selected) return;
        Rectangle region = selected.Region ?? new Rectangle(Point.Empty, display.Bounds.Size);
        _description.Text = T("pip.bookmarks.layoutNotice") + Environment.NewLine +
            $"{display.Device}: {region.X}, {region.Y} — {region.Width}×{region.Height} px";
        try
        {
            var image = new Bitmap(display.Bounds.Width, display.Bounds.Height);
            try
            {
                using Graphics graphics = Graphics.FromImage(image);
                graphics.CopyFromScreen(display.Bounds.Location, Point.Empty, display.Bounds.Size);
                using var pen = new Pen(Color.Red, Math.Max(3, image.Width / 300));
                graphics.DrawRectangle(pen, region.X, region.Y, Math.Max(1, region.Width - 1), Math.Max(1, region.Height - 1));
            }
            catch { image.Dispose(); throw; }
            Image? previous = _picture.Image;
            _picture.Image = image;
            previous?.Dispose();
        }
        catch (Exception failure) when (failure is System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException)
        { _description.Text += Environment.NewLine + failure.Message; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _picture.Image?.Dispose();
        base.Dispose(disposing);
    }
}
