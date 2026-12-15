using static WinScreen.Localization.UiText;
using WinScreen.Native;
using WinScreen.Settings;
using WinScreen.Windows;

namespace WinScreen.Anchors;

internal sealed class AnchorButton : Form
{
    private const int DragThreshold = 4;
    private const int SW_MINIMIZE = 6;

    private readonly nint _target;
    private readonly AnchorHost _host;
    private readonly WindowIdentity _identity;
    private readonly Icon? _icon;
    private Rectangle _iconBounds;
    private bool _marksView;
    private bool _excluded;
    private readonly ContextMenuStrip _menu = new();
    private readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 100 };
    private Pip.PipHoverPreview? _preview;
    private long _hoverSince;
    private int _size;
    private string? _title;
    private Point _pressedAt;
    private bool _pressed;
    private bool _dragged;

    // Made at its real size: one resized after it was placed would sit off its spot.
    public AnchorButton(nint target, int size, AnchorHost host)
    {
        _target = target;
        _host = host;
        _identity = WindowIdentity.Capture(target);
        (_icon, Program) = LoadIcon(target);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(32, 32, 32);
        _size = size;
        ClientSize = new Size(size, size);
        _iconBounds = IconBounds(size);
        AllowDrop = true;
        DoubleBuffered = true;
        Text = T("anchor.titlePrefix") + WindowInfo.Title(target);
        AccessibleDescription = T("anchor.controls");
        _menu.Items.Add(T("window.show"), null, (_, _) => BringForward());
        _menu.Items.Add(T("window.minimize"), null, (_, _) =>
        {
            if (_identity.Matches()) User32.ShowWindow(_target, SW_MINIMIZE);
            else Close();
        });
        _menu.Items.Add(T("anchor.closeWindow"), null, (_, _) => CloseTarget());
        // The other stand-ins for a window, a view and a tile, through the app's own commands.
        var standIns = new ToolStripSeparator();
        var view = new ToolStripMenuItem(CommandCatalog.Name(AppCommand.OpenPip), null, (_, _) => RunForTarget(AppCommand.OpenPip));
        var tile = new ToolStripMenuItem(CommandCatalog.Name(AppCommand.ToggleShrink), null, (_, _) => RunForTarget(AppCommand.ToggleShrink));
        _menu.Items.AddRange([standIns, view, tile]);
        _menu.Items.Add(new ToolStripSeparator());
        var keep = new ToolStripMenuItem(T("anchor.keep"), null, (_, _) => KeepRequested?.Invoke());
        _menu.Items.Add(keep);
        _menu.Items.Add(T("anchor.remove"), null, (_, _) => Close());
        Tray.MenuRenderer.Apply(_menu);
        ContextMenuStrip = _menu;
        _menu.Opening += (_, _) =>
        {
            DropPreview();
            bool runs = _host.Run is not null;
            standIns.Available = view.Available = tile.Available = runs;
            if (runs)
            {
                view.Checked = _host.IsOn?.Invoke(AppCommand.OpenPip, _target) == true;
                tile.Checked = _host.IsOn?.Invoke(AppCommand.ToggleShrink, _target) == true;
            }
            keep.Available = CanKeep?.Invoke() == true;
        };
        _previewTimer.Tick += (_, _) => FollowPreview();
    }

    public string? Program { get; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int PreviewDelay { get; set; }

    internal string? Title => _title;

    internal bool Previewing => _preview is not null;

    public nint Target => _target;

    public bool Placed { get; private set; }

    // The button's name (screen readers, the switcher) is the window's title as it is now, not as it was when made.
    private void FollowTitle()
    {
        if (!_identity.Matches()) return;
        string text = T("anchor.titlePrefix") + WindowInfo.Title(_target);
        if (Text != text) Text = text;
    }

    internal void Apply(int size, double opacity, AnchorLook look, bool marksView, bool excludeFromCapture, string? title = null)
    {
        bool plain = look == AnchorLook.NoBackground, light = look == AnchorLook.Light;
        if (plain != _plain) ChangeKind(plain);
        FollowTitle();
        int width = title is null ? size : size * 3;
        if (ClientSize.Width != width || ClientSize.Height != size || _size != size)
        {
            Rectangle area = Screen.FromRectangle(Bounds).WorkingArea;
            bool keepRight = Left + Width / 2 > area.Left + area.Width / 2;
            int right = Right;
            _size = size;
            ClientSize = new Size(width, size);
            if (keepRight) Left = right - Width;
            _iconBounds = IconBounds(size);
            Invalidate();
        }

        if (_title != title)
        {
            _title = title;
            Invalidate();
        }

        if (plain)
        {
            _plainOpacity = opacity;
        }
        else
        {
            if (Math.Abs(Opacity - opacity) > 0.001) Opacity = opacity;
            Color back = light ? Color.FromArgb(240, 240, 240) : Color.FromArgb(32, 32, 32);
            if (BackColor != back) BackColor = back;
        }
        if (_marksView != marksView)
        {
            _marksView = marksView;
            AccessibleDescription = T("anchor.controls") + (marksView ? " " + T("anchors.controls.view") : "");
            Invalidate();
        }

        // Windows 10 refuses it for good for No background: asked a few times, not on every restyle.
        if (IsHandleCreated && (_excluded != excludeFromCapture || _kindChanged || _excluded && !_outOfCapture && _captureAsks < 3))
        {
            _captureAsks = _excluded == excludeFromCapture && !_kindChanged ? _captureAsks + 1 : 0;
            _excluded = excludeFromCapture;
            _kindChanged = false;
            User32.SetWindowDisplayAffinity(Handle, excludeFromCapture ? User32.WDA_EXCLUDEFROMCAPTURE : User32.WDA_NONE);
            // Windows 10 refuses this for a window drawn as a whole picture (No background).
            _outOfCapture = User32.GetWindowDisplayAffinity(Handle, out uint affinity) && affinity == User32.WDA_EXCLUDEFROMCAPTURE;
        }
        if (plain) DrawPlain();
    }

    private static Rectangle IconBounds(int size)
    {
        int inset = Math.Max(2, size / 6);
        return new Rectangle(inset, inset, size - 2 * inset, size - 2 * inset);
    }

    // Both ways of drawing (painted, and No background's picture) share this.
    private RectangleF WordsIn(Size client)
    {
        int left = _size - _iconBounds.Left / 2;
        return new RectangleF(left, 2, client.Width - left - _iconBounds.Left, client.Height - 4);
    }

    private Point[] NotchIn(Size client, int edge)
    {
        int notch = Math.Max(6, _size / 4);
        int right = client.Width - edge, bottom = client.Height - edge;
        return [new(right, bottom - notch), new(right, bottom), new(right - notch, bottom)];
    }

    private bool _outOfCapture, _kindChanged;
    private int _captureAsks;

    internal bool OutOfCapture => _outOfCapture;

    private bool _plain;
    private double _plainOpacity = 1;
    private string _drawnPlain = "";

    internal bool Plain => _plain;

    // A window can't both paint itself and hand Windows a whole picture, so the layered style is taken off and put back
    // fresh on each change.
    private void ChangeKind(bool plain)
    {
        if (plain) Opacity = 1;
        _plain = plain;
        _drawnPlain = "";
        _kindChanged = true;
        if (!IsHandleCreated) return;
        long style = User32.GetWindowLongPtr(Handle, User32.GWL_EXSTYLE);
        User32.SetWindowLongPtr(Handle, User32.GWL_EXSTYLE, (nint)(style & ~User32.WS_EX_LAYERED));
        UpdateStyles();
        if (!plain) Invalidate();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams parameters = base.CreateParams;
            parameters.ExStyle |= (int)(User32.WS_EX_TOPMOST | User32.WS_EX_TOOLWINDOW);
            if (_plain) parameters.ExStyle |= (int)User32.WS_EX_LAYERED;
            return parameters;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _drawnPlain = "";
        if (_plain) DrawPlain();
    }

    // Fully see-through pixels don't take clicks, drags or dropped files, so everything but the icon is almost
    // see-through.
    private void DrawPlain()
    {
        if (!_plain || !IsHandleCreated || IsDisposed) return;
        Size size = ClientSize;
        string drawn = $"{size}|{_iconBounds}|{_title}|{_marksView}|{_plainOpacity:F3}";
        if (drawn == _drawnPlain || size.Width <= 0 || size.Height <= 0) return;
        using var picture = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(picture))
        {
            g.Clear(Color.FromArgb(1, 0, 0, 0));
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (Bitmap icon = (_icon ?? SystemIcons.Application).ToBitmap()) g.DrawImage(icon, _iconBounds);
            using var outline = new Pen(Color.FromArgb(200, 0, 0, 0), Math.Max(2f, _size / 16f)) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
            if (_title is not null)
            {
                RectangleF words = WordsIn(size);
                using var path = new System.Drawing.Drawing2D.GraphicsPath();
                using var format = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
                path.AddString(_title, Tray.MenuStyle.Font.FontFamily, (int)FontStyle.Regular, Math.Max(7f, _size / 4.4f), words, format);
                g.DrawPath(outline, path);
                g.FillPath(Brushes.White, path);
            }
            if (_marksView)
            {
                Point[] corner = NotchIn(size, 1);
                g.DrawPolygon(outline, corner);
                g.FillPolygon(Brushes.White, corner);
            }
        }
        if (LayeredPicture.Show(Handle, picture, (byte)Math.Round(Math.Clamp(_plainOpacity, 0, 1) * 255)))
            _drawnPlain = drawn;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        DrawPlain();
    }
    public bool TargetAlive => _identity.Matches();

    protected override bool ShowWithoutActivation => true;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_plain) return;
        e.Graphics.DrawIcon(_icon ?? SystemIcons.Application, _iconBounds);
        if (_title is not null)
        {
            Rectangle words = Rectangle.Truncate(WordsIn(ClientSize));
            using var font = new Font(Tray.MenuStyle.Font.FontFamily, Math.Max(7f, _size / 4.4f), GraphicsUnit.Pixel);
            TextRenderer.DrawText(e.Graphics, _title, font, words, BackColor.GetBrightness() > 0.5 ? Color.Black : Color.White,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
        if (_marksView)
        {
            using var brush = new SolidBrush(BackColor.GetBrightness() > 0.5 ? Color.Black : Color.White);
            e.Graphics.FillPolygon(brush, NotchIn(ClientSize, 0));
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        FollowTitle();
        _hoverSince = Environment.TickCount64;
        if (PreviewDelay > 0) _previewTimer.Start();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        DropPreview();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) DropPreview();
    }

    private void FollowPreview()
    {
        bool resting = !IsDisposed && Visible && ClientRectangle.Contains(PointToClient(Cursor.Position)) && !_pressed &&
                       !_menu.Visible && PreviewDelay > 0 && _identity.Matches() && !WindowInfo.IsConcealed(_target);
        if (!resting)
        {
            DropPreview();
            return;
        }
        if (_preview is not null || Environment.TickCount64 - _hoverSince < PreviewDelay) return;
        try
        {
            // Windows keeps a minimized window's last picture for its thumbnail, at the size it had (a maximized one's too);
            // its window rectangle is then only the small minimized one.
            bool minimized = User32.IsIconic(_target);
            Size whole = Size.Empty;
            if (!minimized)
            {
                if (!User32.GetWindowRect(_target, out Rect r) || r.Right <= r.Left || r.Bottom <= r.Top) return;
                whole = new Size(r.Right - r.Left, r.Bottom - r.Top);
            }
            _preview = new Pip.PipHoverPreview(this, _target);
            if (minimized) whole = _preview.SourceSize;
            if (whole.Width <= 0 || whole.Height <= 0)
            {
                DropPreview();
                return;
            }
            var source = new Rectangle(Point.Empty, whole);
            Rectangle area = Screen.FromRectangle(Bounds).WorkingArea;
            Size size = Pip.PipGeometry.FitLongSide(Dpi.Scale(360, DeviceDpi), source, area.Size);
            if (_excluded) User32.SetWindowDisplayAffinity(_preview.Handle, User32.WDA_EXCLUDEFROMCAPTURE);
            _preview.UpdatePreview(source, Pip.PipPreviewGeometry.Place(Bounds, size, area));
            TopLayer.Raise(_preview.Handle);
        }
        catch (WindowOperationException)
        {
            DropPreview();
        }
    }

    private void DropPreview()
    {
        _previewTimer.Stop();
        _preview?.Dispose();
        _preview = null;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        DropPreview();
        base.OnMouseDown(e);
        _pressed = true;
        _dragged = false;
        _pressedAt = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_pressed || e.Button != MouseButtons.Left)
            return;

        if (_dragged || Math.Abs(e.X - _pressedAt.X) >= DragThreshold || Math.Abs(e.Y - _pressedAt.Y) >= DragThreshold)
        {
            _dragged = true;
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            MoveTo(new Point(
                Math.Clamp(Left + e.X - _pressedAt.X, area.Left, Math.Max(area.Left, area.Right - Width)),
                Math.Clamp(Top + e.Y - _pressedAt.Y, area.Top, Math.Max(area.Top, area.Bottom - Height))));
        }
    }

    // Where the person put it: nothing moves it from there again.
    internal void MoveTo(Point at)
    {
        Placed = true;
        Location = at;
    }

    // Capture taken away mid-press (a dialog, Alt+Tab) brings no release: a later move with the button down elsewhere
    // would drag the anchor.
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) _pressed = false;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_pressed || _dragged)
        {
            _pressed = false;
            return;
        }

        _pressed = false;
        switch (e.Button)
        {
            case MouseButtons.Left:
                BringForward();
                break;
            case MouseButtons.Right:
                break;
            case MouseButtons.Middle:
                CloseTarget();
                break;
        }
    }

    private void CloseTarget()
    {
        // A close is only a request the app may cancel (unsaved work): never force it, and dismiss the Anchor on its
        // own.
        if (_identity.Matches())
            User32.PostMessage(_target, User32.WM_CLOSE, 0, 0);
        Close();
    }

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        if (!_identity.Matches()) Close();
        else (_host.ShowForDrop ?? _host.Show)(_target);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopFollowing();
            DropPreview();
            _previewTimer.Dispose();
            _icon?.Dispose();
            _menu.Dispose();
        }

        base.Dispose(disposing);
    }

    private void BringForward()
    {
        if (!_identity.Matches())
        {
            Close();
            return;
        }

        _host.Show(_target);
    }

    private void RunForTarget(AppCommand command)
    {
        if (_identity.Matches()) _host.Run?.Invoke(command, _target);
        else Close();
    }

    // An automatic Anchor can be kept: it then stays when its window comes into sight.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<bool>? CanKeep { get; set; }

    internal event Action? KeepRequested;

    private const uint LocationChange = 0x800B, OutOfContext = 0;
    private User32.WinEventProc? _moved;
    private nint _moveHook;

    internal event Action? TargetMoved;

    // Only while the Anchor sits beside its window: then each move of the window, as Windows reports it, moves it too.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool FollowsTarget
    {
        get => _moveHook != 0;
        set
        {
            if (value == FollowsTarget || IsDisposed) return;
            if (!value)
            {
                StopFollowing();
                return;
            }
            _moved ??= (_, _, window, item, child, _, _) =>
            {
                if (window == _target && item == 0 && child == 0 && !IsDisposed) TargetMoved?.Invoke();
            };
            // Process 0 would hook every program's windows.
            if (User32.GetWindowThreadProcessId(_target, out uint process) == 0 || process == 0) return;
            _moveHook = User32.SetWinEventHook(LocationChange, LocationChange, 0,
                System.Runtime.InteropServices.Marshal.GetFunctionPointerForDelegate(_moved), process, 0, OutOfContext);
        }
    }

    // On the thread that made it: UnhookWinEvent works only there.
    private void StopFollowing()
    {
        if (_moveHook == 0) return;
        User32.UnhookWinEvent(_moveHook);
        _moveHook = 0;
    }

    private static (Icon? Icon, string? Program) LoadIcon(nint target)
    {
        User32.GetWindowThreadProcessId(target, out uint processId);
        // Its module list (Process.MainModule) is closed to a copy without an administrator app's rights; its path isn't.
        string path = ProcessInfo.PathOf(processId);
        if (path.Length == 0) return (null, null);
        try
        {
            return (Icon.ExtractAssociatedIcon(path), path);
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException
                                      or System.ComponentModel.Win32Exception)
        {
            Diagnostics.Log.Swallowed(e);
            return (null, path);
        }
    }
}
