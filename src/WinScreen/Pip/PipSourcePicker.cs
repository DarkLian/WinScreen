using static WinScreen.Localization.UiText;
using WinScreen.Tray;
using WinScreen.Windows;
using WinScreen.Settings;

namespace WinScreen.Pip;

internal sealed class PipSourcePicker : Form
{
    private readonly ThemedCombo _kind = new() { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = Padding.Empty };
    private readonly Func<nint, bool> _allowed;
    private WindowIdentity? _confirmedWindow;
    private bool _confirmedThroughHelper;
    internal bool ChosenWindowMatches => _confirmedWindow is { } chosen && (_confirmedThroughHelper ? chosen.IsSameWindow() : chosen.Matches());
    // An administrator app's window, which this copy may not mark: the helper opens its view and marks it there.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<nint, bool>? ThroughHelper { get; init; }
    private bool Helped(PipChoice choice) => choice is { Window: not 0, Device: null } && ThroughHelper?.Invoke(choice.Window) == true;
    private readonly HintTextBox _search = new() { Hint = T("pip.sources.search") };
    private readonly PipSourceRows _list = new() { AccessibleName = T("pip.chooseSource") };

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<IReadOnlyList<PipSourceBookmark>>? Bookmarks { get; init; }
    private readonly PlainButton _open = new() { Text = T("common.open"), Primary = true, Enabled = false };
    private List<PipChoice> _windows;
    private List<PipChoice> _screens = PipSourceList.Screens();

    public PipSourcePicker(Func<nint, bool> allowed)
    {
        SuspendLayout();
        FocusVisuals.Watch();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("pip.chooseSource");
        Icon = TrayApplication.LoadIcon();
        ClientSize = new Size(480, 460);
        MinimumSize = new Size(380, 320);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        TopMost = true;
        KeyPreview = true;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = SettingsStyle.BodyFont;
        BackColor = SettingsStyle.Page;
        ForeColor = SettingsStyle.Text;
        Padding = new Padding(14, 12, 14, 12);
        _allowed = allowed;
        _windows = PipSourceList.Windows(allowed);
        _kind.Items.AddRange([T("pip.sources.window"), T("pip.sources.displays"), T("pip.sources.region"), T("pip.bookmarks.title")]);
        _kind.AccessibleName = T("pip.sources.kind");
        _kind.SelectedIndex = 0;
        _kind.SelectedIndexChanged += (_, _) => { ShowActions(); Fill(); };

        _list.SelectedIndexChanged += (_, _) =>
        {
            _open.Enabled = Selected is not null || SelectedBookmark is not null;
            _exact.Enabled = Selected?.Device is not null;
            if (Selected is not { Window: not 0 } choice) return;
            try
            {
                if (choice.Identity?.IsSameWindow() != true || !_allowed(choice.Window)) { _open.Enabled = false; return; }
                if (Helped(choice)) return;
                ((PipSourceRow)_list.SelectedItem!).Source = choice with { Identity = WindowIdentity.Capture(choice.Window) };
            }
            catch (WindowOperationException) { _open.Enabled = false; }
        };
        _list.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && ListRows.HotRow(_list, e.Location) >= 0) Choose();
        };
        _list.MouseClick += (_, e) =>
        {
            int index = ListRows.HotRow(_list, e.Location);
            if (index >= 0 && _list.Items[index] is PipSourceRow { Source: PipSourceBookmark bookmark } && _list.RemoveSpot(index).Contains(e.Location))
                Forget(bookmark);
        };
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Delete || SelectedBookmark is not { } bookmark) return;
            e.Handled = true;
            Forget(bookmark);
        };
        _search.AccessibleName = T("pip.sources.search");
        _search.TextChanged += (_, _) => Fill();
        _search.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Down || _list.Items.Count == 0) return;
            e.Handled = true;
            _list.Focus();
            _list.SelectedIndex = 0;
        };

        var refresh = new PlainButton { Glyph = MenuParts.Sync, AccessibleName = T("pip.sources.refresh"), Margin = new Padding(8, 0, 0, 0) };
        refresh.Click += (_, _) => RefreshSources();
        _tips.SetToolTip(refresh, T("pip.sources.refresh"));
        _preview.Click += (_, _) => Preview();
        _exact.Click += (_, _) => ChooseExactArea();
        _open.Click += (_, _) => Choose();
        var cancel = new PlainButton { Text = T("common.cancel") };
        cancel.Click += (_, _) => Close();
        AcceptButton = _open;
        CancelButton = cancel;

        var actions = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Anchor = AnchorStyles.Right, Margin = Padding.Empty, BackColor = SettingsStyle.Page,
        };
        foreach (Button button in new Button[] { _open, cancel, _preview, _exact })
        {
            button.Margin = new Padding(8, 0, 0, 0);
            actions.Controls.Add(button);
        }
        // Laid out from the right; the keyboard still goes through them left to right.
        (_exact.TabIndex, _preview.TabIndex, cancel.TabIndex, _open.TabIndex) = (0, 1, 2, 3);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 12, 0, 0), BackColor = SettingsStyle.Page };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _count.Anchor = AnchorStyles.Left;
        footer.Controls.Add(_count, 0, 0);
        footer.Controls.Add(actions, 1, 0);

        var searchRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 8, 0, 8), BackColor = SettingsStyle.Page };
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        searchRow.Controls.Add(new InputFrame(_search) { Glyph = MenuParts.Search, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = Padding.Empty }, 0, 0);
        searchRow.Controls.Add(refresh, 1, 0);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = SettingsStyle.Page };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(_kind, 0, 0);
        layout.Controls.Add(searchRow, 0, 1);
        layout.Controls.Add(new InputFrame(_list, InputFrame.Look.List) { Dock = DockStyle.Fill, Margin = Padding.Empty }, 0, 2);
        layout.Controls.Add(footer, 0, 3);
        Controls.Add(layout);
        ShowActions();
        Fill();
        Shown += (_, _) => _search.Focus();
        ResumeLayout(true);
    }

    private readonly PlainButton _preview = new() { Text = T("pip.sources.preview") };
    private readonly PlainButton _exact = new() { Text = T("pip.sources.exactArea"), Enabled = false };
    private readonly SoftLabel _count = new() { AutoSize = true, ForeColor = SettingsStyle.Secondary, Margin = Padding.Empty };
    private readonly ToolTip _tips = new();

    private bool ChoosingRegion => _kind.SelectedIndex == 2;

    private void ShowActions()
    {
        _open.Text = ChoosingRegion ? T("pip.sources.selectRegion") : T("common.open");
        _exact.Visible = ChoosingRegion;
        _preview.Visible = !ChoosingRegion;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        static int ColorRef(Color color) => color.R | color.G << 8 | color.B << 16;
        int dark = MenuStyle.Dark ? 1 : 0, caption = ColorRef(SettingsStyle.Page), text = ColorRef(SettingsStyle.Text);
        Native.Dwmapi.DwmSetWindowAttribute(Handle, Native.Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, in dark, sizeof(int));
        // Windows 11 only; Windows 10 refuses these and keeps its own caption colour.
        Native.Dwmapi.DwmSetWindowAttribute(Handle, Native.Dwmapi.DWMWA_CAPTION_COLOR, in caption, sizeof(int));
        Native.Dwmapi.DwmSetWindowAttribute(Handle, Native.Dwmapi.DWMWA_TEXT_COLOR, in text, sizeof(int));
    }

    private void Forget(PipSourceBookmark bookmark)
    {
        BookmarkRemoved?.Invoke(bookmark.Name);
        Fill();
    }

    public event Action<nint>? WindowChosen;
    public event Action<string>? ScreenChosen;
    public event Action<string, Rectangle>? RegionChosen;
    public event Action<PipSourceBookmark>? BookmarkChosen;
    public event Action<PipSourceBookmark>? BookmarkPreviewRequested;
    public event Action<string>? BookmarkRemoved;

    public event Action<string>? RegionWanted;

    private PipChoice? Selected => (_list.SelectedItem as PipSourceRow)?.Source as PipChoice;
    private PipSourceBookmark? SelectedBookmark => (_list.SelectedItem as PipSourceRow)?.Source as PipSourceBookmark;

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            Close();
        }
        else if (e.KeyCode == Keys.F5)
        {
            e.SuppressKeyPress = true;
            RefreshSources();
        }
        else if (e.KeyCode == Keys.Enter && _list.ContainsFocus)
        {
            e.SuppressKeyPress = true;
            if (_list.SelectedIndex < 0 && _list.Items.Count > 0)
                _list.SelectedIndex = 0;
            Choose();
        }
    }

    // Before closing, while WinScreen still has the focus Windows wants to see.
    internal void AskForRegion()
    {
        RegionWanted?.Invoke(Selected?.Device ?? Screen.FromPoint(Cursor.Position).DeviceName);
        Close();
    }

    private void Fill()
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        IEnumerable<PipChoice> choices = _kind.SelectedIndex == 0 ? _windows : _kind.SelectedIndex == 3 ? [] : _screens;
        foreach (PipChoice choice in choices.Where(choice => PipSourceList.Matches(choice, _search.Text)))
            _list.Items.Add(new PipSourceRow(choice));
        if (_kind.SelectedIndex == 3)
            foreach (PipSourceBookmark bookmark in (Bookmarks?.Invoke() ?? []).Where(bookmark =>
                bookmark.Name.Contains(_search.Text, StringComparison.CurrentCultureIgnoreCase)))
                _list.Items.Add(new PipSourceRow(bookmark));
        _list.EndUpdate();
        _open.Enabled = _exact.Enabled = false;
        int count = _list.Items.Count;
        if (count == 1 && _kind.SelectedIndex is 1 or 2) _list.SelectedIndex = 0;
        _count.Text = _kind.SelectedIndex switch
        {
            0 => count == 1 ? T("pip.sources.count.oneWindow") : string.Format(T("pip.sources.count.windows"), count),
            3 => count == 1 ? T("pip.sources.count.oneSaved") : string.Format(T("pip.sources.count.saved"), count),
            _ => count == 1 ? T("pip.sources.count.oneDisplay") : string.Format(T("pip.sources.count.displays"), count),
        };
    }

    internal void RefreshSources()
    {
        PipChoice? selected = Selected;
        _windows = PipSourceList.Windows(_allowed);
        _screens = PipSourceList.Screens();
        Fill();
        for (int index = 0; index < _list.Items.Count; index++)
            if (_list.Items[index] is PipSourceRow { Source: PipChoice choice } && choice.Window == selected?.Window && choice.Device == selected?.Device)
                _list.SelectedIndex = index;
    }

    private bool Validate(PipChoice choice)
    {
        bool valid = choice.Device is { } device
            ? new ScreenPipSource(device, null).IsAvailable
            : (Helped(choice) ? choice.Identity?.IsSameWindow() == true : choice.Identity?.Matches() == true) && _allowed(choice.Window);
        if (valid) return true;
        Settings.ThemedMessage.Show(this, T("errors.window.targetUnavailable"), Text);
        RefreshSources();
        return false;
    }

    private void Preview()
    {
        if (SelectedBookmark is { } bookmark) { BookmarkPreviewRequested?.Invoke(bookmark); return; }
        if (Selected is not { } choice || !Validate(choice)) return;
        try
        {
            using var preview = new Form { Text = T("pip.sources.preview") + " - " + choice.Title,
                Size = new Size(640, 420), StartPosition = FormStartPosition.CenterParent, TopMost = true };
            if (choice.Device is { } device)
            {
                var source = new ScreenPipSource(device, null);
                source.Require();
                Rectangle bounds = source.Screen.Bounds;
                using var picture = new Bitmap(bounds.Width, bounds.Height);
                using (Graphics graphics = Graphics.FromImage(picture))
                    graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
                preview.Controls.Add(new PictureBox { Dock = DockStyle.Fill, Image = picture, SizeMode = PictureBoxSizeMode.Zoom });
                preview.ShowDialog(this);
            }
            else
            {
                if (Native.User32.IsIconic(choice.Window))
                {
                    Settings.ThemedMessage.Show(this, T("pip.sources.previewMinimized"), Text);
                    return;
                }
                if (!Helped(choice)) WindowIdentity.Capture(choice.Window).Require();
                else if (choice.Identity?.IsSameWindow() != true) throw new WindowOperationException(T("errors.identity.windowGone"));
                using var thumbnail = DwmThumbnail.TryCreate(preview.Handle, choice.Window);
                if (thumbnail is null) return;
                void Update() => thumbnail.Show(preview.ClientRectangle, WindowInfo.VisiblePart(choice.Window, thumbnail.SourceSize));
                preview.Resize += (_, _) =>
                {
                    // Minimized, the preview has no area to show anything in.
                    if (preview.WindowState == FormWindowState.Minimized || preview.ClientSize.IsEmpty) return;
                    try { Update(); }
                    catch (WindowOperationException gone) { Diagnostics.Log.Swallowed(gone); }
                };
                Update();
                preview.ShowDialog(this);
            }
        }
        catch (Exception failure) when (failure is WindowOperationException or System.ComponentModel.Win32Exception or
            System.Runtime.InteropServices.ExternalException)
        {
            Settings.ThemedMessage.Show(this, failure.Message, Text);
        }
    }

    private void Choose()
    {
        if (SelectedBookmark is { } bookmark)
        {
            Close();
            BookmarkChosen?.Invoke(bookmark);
            return;
        }
        if (Selected is not { } choice || !Validate(choice)) return;
        if (choice.Device is { } device)
        {
            if (ChoosingRegion) { AskForRegion(); return; }
            Close();
            ScreenChosen?.Invoke(device);
        }
        else
        {
            _confirmedWindow = choice.Identity;
            _confirmedThroughHelper = Helped(choice);
            Close();
            WindowChosen?.Invoke(choice.Window);
        }
    }

    private void ChooseExactArea()
    {
        if (Selected is not { Device: { } device } choice || !Validate(choice)) return;
        var source = new ScreenPipSource(device, null);
        Rectangle display = source.Screen.Bounds;
        using var dialog = new PlacementDialog(T("pip.sources.regionBounds"), new Rectangle(Point.Empty, display.Size));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (!Validate(choice) || source.Screen.Bounds != display) { RefreshSources(); return; }
        Rectangle region = Rectangle.Intersect(dialog.Frame, new Rectangle(Point.Empty, display.Size));
        if (region.Width <= 0 || region.Height <= 0) return;
        Close();
        RegionChosen?.Invoke(device, region);
    }
}
