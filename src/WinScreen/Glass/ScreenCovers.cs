using Microsoft.Win32;
using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Windows;
using static WinScreen.Localization.UiText;

namespace WinScreen.Glass;

// Covers on the screen itself, and the privacy screen over every display. Where Windows blurs behind windows, a cover is
// that blur of whatever is under it, as it changes; elsewhere, and for the privacy screen, a blur of the screen as it was
// when it was made. Reading the screen under itself, a cover would have to leave itself out of screen capture, and then
// screen sharing would show what it hides. They are ordinary windows, so sharing and recording show the blur.
internal sealed class ScreenCovers : IDisposable
{
    internal const int MostPerDisplay = 8;

    private readonly List<CoverWindow> _covers = [];
    private readonly List<PrivacyWindow> _privacy = [];
    private readonly System.Windows.Forms.Timer _check = new() { Interval = 2000 };
    private KeptAreaOverlay? _editing;

    public ScreenCovers()
    {
        SystemEvents.DisplaySettingsChanged += DisplaysChanged;
        SystemEvents.UserPreferenceChanged += PreferenceChanged;
        _check.Tick += (_, _) => FollowWindowsBlur();
    }

    // Whether Windows blurs behind windows now, so covers can be its blur; asked again every 2 s while there are covers.
    internal Func<bool> WindowsBlurs { get; init; } = Translucency.BlursBehind;

    public event Action<string>? Notice;

    // A window of WinScreen's own made here, for whatever must leave it alone (Dark mode's magnifier).
    public event Action<nint>? Created;

    public int Count => _covers.Count;

    internal int LiveCount => _covers.Count(cover => cover.Live);

    public bool PrivacyOn => _privacy.Count > 0;

    internal bool Editing => _editing is { IsDisposed: false };

    internal IEnumerable<Rectangle> Areas => _covers.Select(cover => cover.Bounds);

    internal IEnumerable<nint> Handles => _covers.Concat<Form>(_privacy).Where(form => form.IsHandleCreated).Select(form => form.Handle);

    // The display under the pointer: its covers can be added to, changed or taken away.
    public void Edit()
    {
        if (Editing) return;
        Screen screen = Screen.FromPoint(Cursor.Position);
        Rectangle display = screen.Bounds;
        Bitmap? snapshot = WindowsBlurs() ? null : Snapshot(display);
        List<CoverWindow> here = _covers.Where(cover => display.Contains(cover.Bounds)).ToList();
        var shown = here.ToDictionary(cover => cover.Bounds with { X = cover.Bounds.X - display.X, Y = cover.Bounds.Y - display.Y });
        var editor = new KeptAreaOverlay(display, shown.Keys, MostPerDisplay, T("pip.covers.title"), T("covers.screen.instructions"), Color.Black);
        _editing = editor;
        Created?.Invoke(editor.Handle);
        // The editor closes before it says what was marked, so the picture goes once it has (or once Esc closed it).
        bool done = false;
        editor.FormClosed += (_, _) =>
        {
            if (_editing == editor) _editing = null;
            if (!editor.Finishing) snapshot?.Dispose();
        };
        editor.Done += areas =>
        {
            if (done) return;
            done = true;
            using (snapshot) Apply(areas);
        };
        editor.ShowOnTop();

        void Apply(IReadOnlyList<Rectangle> areas)
        {
            float scale = Dpi.ScaleOf(MonitorOf(display)) / 100f;
            foreach ((Rectangle area, CoverWindow cover) in shown)
                if (!areas.Contains(area))
                {
                    _covers.Remove(cover);
                    cover.Dispose();
                }
            foreach (Rectangle area in areas.Where(area => !shown.ContainsKey(area)))
                Add(area with { X = area.X + display.X, Y = area.Y + display.Y }, snapshot?.Clone(area, System.Drawing.Imaging.PixelFormat.Format32bppRgb), scale);
            Diagnostics.Log.Event("covers.screen", ("count", _covers.Count));
        }
    }

    // A cover of this part of the screen, in screen pixels.
    internal void Add(Rectangle bounds) =>
        Add(bounds, WindowsBlurs() ? null : Snapshot(bounds), Dpi.ScaleOf(MonitorOf(bounds)) / 100f);

    // Without a picture, Windows' blur.
    private void Add(Rectangle bounds, Bitmap? picture, float scale)
    {
        var cover = new CoverWindow(bounds, picture, scale, CoverLook);
        cover.Show();
        _covers.Add(cover);
        Created?.Invoke(cover.Handle);
        _check.Enabled = true;
    }

    private void PreferenceChanged(object? sender, UserPreferenceChangedEventArgs e) => FollowWindowsBlur();

    // Windows stopped blurring (Transparency effects, energy saver, high contrast) or started again: each cover changes
    // to the other kind in place, its picture taken of it as it is on screen. A new window in its place would leave
    // Windows' blur showing the old one until what is under it changes.
    private void FollowWindowsBlur()
    {
        if (_covers.Count == 0)
        {
            _check.Enabled = false;
            return;
        }
        bool live = WindowsBlurs();
        bool changed = false;
        foreach (CoverWindow cover in _covers.Where(cover => cover.Live != live))
        {
            changed = true;
            if (live) cover.UseWindowsBlur();
            else cover.UsePicture(Snapshot(cover.Bounds), Dpi.ScaleOf(MonitorOf(cover.Bounds)) / 100f);
        }
        if (changed) Diagnostics.Log.Event("covers.screen.windowsBlur", ("on", live), ("count", _covers.Count));
    }

    // How covers blur, as Settings sets it: each cover and privacy screen blurs its picture again.
    public CoverLook CoverLook
    {
        get;
        set
        {
            if (value == field) return;
            field = value;
            foreach (CoverWindow cover in _covers) cover.Blur(value);
            foreach (PrivacyWindow screen in _privacy) screen.Blur(value);
        }
    } = CoverLook.Default;

    public void RemoveAll()
    {
        _editing?.Close();
        foreach (CoverWindow cover in _covers) cover.Dispose();
        _covers.Clear();
        _check.Enabled = false;
    }

    public bool TogglePrivacy()
    {
        if (PrivacyOn) PrivacyOff();
        else PrivacyOnEveryDisplay();
        return PrivacyOn;
    }

    public void PrivacyOff()
    {
        PrivacyWindow[] screens = [.. _privacy];
        _privacy.Clear();
        foreach (PrivacyWindow screen in screens) screen.Dispose();
    }

    private void PrivacyOnEveryDisplay()
    {
        // Each display's picture is taken before any privacy window shows, so none blurs another.
        var made = Screen.AllScreens.Select(screen => (screen.Bounds, Picture: Snapshot(screen.Bounds))).ToList();
        foreach ((Rectangle bounds, Bitmap picture) in made)
        {
            var screen = new PrivacyWindow(bounds, picture, Dpi.ScaleOf(MonitorOf(bounds)) / 100f, CoverLook, PrivacyOff);
            // Closed some other way (Alt+F4): the whole privacy screen goes, as with Esc.
            screen.FormClosed += (_, _) => { if (_privacy.Remove(screen)) PrivacyOff(); };
            screen.Show();
            _privacy.Add(screen);
            Created?.Invoke(screen.Handle);
        }
        _privacy.LastOrDefault()?.Activate();
        Diagnostics.Log.Event("covers.privacy", ("displays", _privacy.Count));
    }


    private static nint MonitorOf(Rectangle display) =>
        User32.MonitorFromPoint(new NativePoint { X = display.X + display.Width / 2, Y = display.Y + display.Height / 2 }, 2);

    private static Bitmap Snapshot(Rectangle display)
    {
        // Without alpha: a copy of the screen leaves it 0, and the picture would draw as nothing.
        var picture = new Bitmap(display.Width, display.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using Graphics graphics = Graphics.FromImage(picture);
        // With the desktop composited, a plain copy of the screen has layered windows in it too.
        graphics.CopyFromScreen(display.Location, Point.Empty, display.Size, CopyPixelOperation.SourceCopy);
        return picture;
    }

    // A cover stays where it was put on the screen, so after the displays change it may no longer be over what it hid:
    // it goes, and says so. The privacy screen is made again for the displays there are now, before the old one goes.
    private void DisplaysChanged(object? sender, EventArgs e)
    {
        if (_covers.Count > 0)
        {
            RemoveAll();
            Notice?.Invoke(T("covers.screen.displaysChanged"));
        }
        if (!PrivacyOn) return;
        PrivacyWindow[] old = [.. _privacy];
        _privacy.Clear();
        PrivacyOnEveryDisplay();
        foreach (PrivacyWindow screen in old) screen.Dispose();
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= DisplaysChanged;
        SystemEvents.UserPreferenceChanged -= PreferenceChanged;
        RemoveAll();
        PrivacyOff();
        _check.Dispose();
    }

    // A picture of the screen and its blur. The picture is kept, in memory only, so the blur can be made again when its
    // look changes.
    private sealed class Blurred(Bitmap picture, float scale, CoverLook look) : IDisposable
    {
        internal Bitmap Shown { get; private set; } = Of(picture, scale, look);

        internal void Again(CoverLook look)
        {
            Bitmap old = Shown;
            Shown = Of(picture, scale, look);
            old.Dispose();
        }

        private static Bitmap Of(Bitmap picture, float scale, CoverLook look)
        {
            var blurred = (Bitmap)picture.Clone();
            CoverBlur.Blur(blurred, [new Rectangle(Point.Empty, picture.Size)], scale, look);
            return blurred;
        }

        public void Dispose()
        {
            Shown.Dispose();
            picture.Dispose();
        }
    }

    // Click-through and never active: the screen under it stays usable. Without a picture, Windows blurs what is under
    // it and the cover's colour is drawn over that.
    private sealed class CoverWindow : Form
    {
        private Blurred? _picture;
        private CoverLook _look;

        internal CoverWindow(Rectangle bounds, Bitmap? picture, float scale, CoverLook look)
        {
            _picture = picture is null ? null : new Blurred(picture, scale, look);
            _look = look;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            // Drawn straight to the window, so the colour's see-through level reaches Windows.
            DoubleBuffered = picture is not null;
            Text = T("pip.covers.title");
            Bounds = bounds;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= (int)(User32.WS_EX_TOOLWINDOW | User32.WS_EX_NOACTIVATE | User32.WS_EX_TRANSPARENT | User32.WS_EX_LAYERED);
                return parameters;
            }
        }

        internal bool Live => _picture is null;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            User32.SetLayeredWindowAttributes(Handle, 0, 255, User32.LWA_ALPHA);
            if (Live) Translucency.BlurBehind(Handle);
        }

        // Drawn black first, then blurred: never a frame of the picture over Windows' blur, which shows as white.
        internal void UseWindowsBlur()
        {
            Blurred? old = _picture;
            _picture = null;
            DoubleBuffered = false;
            Refresh();
            Translucency.BlurBehind(Handle);
            old?.Dispose();
        }

        // Black until the picture is drawn: Windows no longer blurs, so the see-through colour would show black anyway.
        internal void UsePicture(Bitmap picture, float scale)
        {
            Translucency.NoBlur(Handle);
            _picture = new Blurred(picture, scale, _look);
            DoubleBuffered = true;
            Refresh();
        }

        internal void Blur(CoverLook look)
        {
            _look = look;
            _picture?.Again(look);
            Invalidate();
        }

        // The window was put where its picture came from; a scale change may resize it, the picture stays at its pixels.
        protected override void OnPaint(PaintEventArgs e)
        {
            if (_picture is not null) e.Graphics.DrawImageUnscaled(_picture.Shown, 0, 0);
        }

        // Over Windows' blur, never quite solid: Windows shows a solid colour there as see-through, or as white.
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Live) e.Graphics.Clear(_look.TintAmount > 0 ? Color.FromArgb((int)MathF.Round(_look.TintAmount * 254), _look.Tint) : Color.Transparent);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _picture?.Dispose();
            base.Dispose(disposing);
        }
    }

    // Takes the keyboard, so nothing typed goes to the hidden windows; Esc or the shortcut takes it away.
    private sealed class PrivacyWindow : Form
    {
        private readonly Blurred _picture;
        private readonly Action _off;

        internal PrivacyWindow(Rectangle bounds, Bitmap picture, float scale, CoverLook look, Action off)
        {
            _picture = new Blurred(picture, scale, look);
            _off = off;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = true;
            Text = T("covers.privacy");
            Bounds = bounds;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= (int)User32.WS_EX_TOOLWINDOW;
                return parameters;
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode != Keys.Escape) return;
            e.Handled = true;
            BeginInvoke(_off);
        }

        internal void Blur(CoverLook look)
        {
            _picture.Again(look);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.DrawImageUnscaled(_picture.Shown, 0, 0);
            string hint = T("covers.privacy.hint");
            using var font = new Font(SystemFonts.MessageBoxFont?.FontFamily ?? FontFamily.GenericSansSerif, 14f * DeviceDpi / 96f, GraphicsUnit.Pixel);
            Size size = TextRenderer.MeasureText(e.Graphics, hint, font);
            var place = new Rectangle((ClientSize.Width - size.Width) / 2, ClientSize.Height - size.Height - Dpi.Scale(48, DeviceDpi), size.Width, size.Height);
            using var back = new SolidBrush(Color.FromArgb(150, 0, 0, 0));
            e.Graphics.FillRectangle(back, Rectangle.Inflate(place, Dpi.Scale(12, DeviceDpi), Dpi.Scale(6, DeviceDpi)));
            TextRenderer.DrawText(e.Graphics, hint, font, place, Color.White, TextFormatFlags.NoPrefix);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _picture.Dispose();
            base.Dispose(disposing);
        }
    }
}
