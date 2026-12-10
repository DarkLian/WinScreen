using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using Windows.System;
using WinScreen.Link;

namespace WinScreen.SettingsApp;

// The info and update windows: a heading, what they show, and buttons along the bottom, in Settings' look.
public sealed partial class SmallWindow : Window
{
    private readonly SettingsSession _session;

    internal nint Handle { get; }

    internal FrameworkElement Over => Root;

    internal SmallWindow(SettingsSession session, string title, (int Width, int Height) size, (int Width, int Height) least, bool resizable,
        bool maximizable = true)
    {
        _session = session;
        InitializeComponent();
        Handle = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
        Title = title;
        TitleText.Text = title;
        string icon = Path.Combine(AppContext.BaseDirectory, "WinScreen.ico");
        AppWindow.SetIcon(icon);
        TitleIcon.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(icon));
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = resizable && maximizable;
            presenter.IsResizable = resizable;
            // In front of views and pinned windows, which are on top too.
            presenter.IsAlwaysOnTop = true;
        }
        Place(size, least);
        Look.Apply(this, Root, Backing, session.Draft.Current);
        Look.FollowTheme(this, Root);
        Root.ActualThemeChanged += (_, _) => Look.FollowTheme(this, Root);
        Root.KeyDown += (_, args) =>
        {
            if (args.Key != VirtualKey.Escape) return;
            args.Handled = true;
            Close();
        };
        session.Merged += Merged;
        session.Received += Received;
        Closed += (_, _) =>
        {
            session.Merged -= Merged;
            session.Received -= Received;
        };
    }

    // Centred on the display the mouse is on, at that display's scale.
    private void Place((int Width, int Height) size, (int Width, int Height) least)
    {
        DisplayArea area = DisplayArea.GetFromPoint(NativeMethods.CursorPosition(), DisplayAreaFallback.Primary);
        AppWindow.Move(new PointInt32(area.WorkArea.X + 8, area.WorkArea.Y + 8));
        double scale = NativeMethods.GetDpiForWindow(Handle) / 96.0;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(least.Width * scale);
            presenter.PreferredMinimumHeight = (int)(least.Height * scale);
        }
        int width = Math.Min((int)(size.Width * scale), area.WorkArea.Width), height = Math.Min((int)(size.Height * scale), area.WorkArea.Height);
        AppWindow.MoveAndResize(new RectInt32(area.WorkArea.X + (area.WorkArea.Width - width) / 2,
            area.WorkArea.Y + (area.WorkArea.Height - height) / 2, width, height));
    }

    internal void SetHeading(string? text)
    {
        Heading.Text = text ?? "";
        Heading.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void SetBody(UIElement body) => Body.Content = body;

    // Left of the buttons.
    internal void SetNote(string text) => Note.Text = text;

    internal Button AddButton(string text, bool accent = false)
    {
        var button = new Button { Content = text, MinWidth = 96 };
        if (accent) button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        Buttons.Children.Add(button);
        return button;
    }

    // A question needs room for WinUI's dialog: the window grows around it while it is open, then goes back.
    internal Action MakeRoom(int width, int height)
    {
        var was = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
        double scale = NativeMethods.GetDpiForWindow(Handle) / 96.0;
        int wide = Math.Max(was.Width, (int)(width * scale)), high = Math.Max(was.Height, (int)(height * scale));
        if (wide == was.Width && high == was.Height) return () => { };
        AppWindow.MoveAndResize(new RectInt32(was.X - (wide - was.Width) / 2, was.Y - (high - was.Height) / 2, wide, high));
        return () => AppWindow.MoveAndResize(was);
    }

    internal void BringForward()
    {
        Activate();
        NativeMethods.SetForegroundWindow(Handle);
    }

    internal void LookChanged() => Look.Apply(this, Root, Backing, _session.Draft.Current);

    private void Merged() => LookChanged();

    private void Received(SettingsMessage message) => Look.Theme(Root, _session.Draft.Current, message);
}
