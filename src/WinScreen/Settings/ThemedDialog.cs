using static WinScreen.Localization.UiText;

namespace WinScreen.Settings;

internal class ThemedDialog : Form
{
    private TableLayoutPanel _table = NewTable();
    private readonly FlowLayoutPanel _columns = new() { AutoSize = true, WrapContents = false, Margin = Padding.Empty, BackColor = SettingsStyle.Page };
    private readonly FlowLayoutPanel _body = new() { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill,
        BackColor = SettingsStyle.Page };
    private readonly FlowLayoutPanel _buttons = new() { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
        Dock = DockStyle.Bottom, Padding = new Padding(0, 14, 0, 0), BackColor = SettingsStyle.Page };

    protected ThemedDialog(string title)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        FocusVisuals.Watch();
        Text = title;
        Icon = Tray.TrayApplication.LoadIcon();
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true; // In front of views and pinned windows, which are on top too.
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = SettingsStyle.BodyFont;
        BackColor = SettingsStyle.Page;
        ForeColor = SettingsStyle.Text;
        Padding = new Padding(20, 16, 20, 16);
        _columns.Controls.Add(_table);
        _body.Controls.Add(_columns);
        _body.Controls.Add(_buttons);
        Controls.Add(_body);
        ResumeLayout(false);
    }

    private static TableLayoutPanel NewTable() =>
        new() { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = SettingsStyle.Page };

    // What is added after goes in a column of its own, to the right.
    protected void Column()
    {
        _table = NewTable();
        _table.Margin = new Padding(32, 3, 3, 3);
        _columns.Controls.Add(_table);
    }

    protected void Heading(string text) =>
        Whole(new SoftLabel { Text = text, AutoSize = true, UseMnemonic = false, Font = SettingsStyle.HeadingFont });

    // Under every column.
    protected void Below(string text)
    {
        _body.Controls.Add(new SoftLabel { Text = text, AutoSize = true, UseMnemonic = false, ForeColor = SettingsStyle.Secondary,
            Margin = new Padding(3, 8, 3, 0), MaximumSize = new Size(760, 0) });
        _body.Controls.SetChildIndex(_buttons, _body.Controls.Count - 1);
    }

    // Left of the buttons, in all the room they leave under the columns, which it never makes wider. After the buttons:
    // they are laid out from the right.
    protected void BesideButtons(string text)
    {
        var note = new SoftLabel { Text = text, AutoSize = true, UseMnemonic = false, ForeColor = SettingsStyle.Secondary,
            Anchor = AnchorStyles.Left, Margin = new Padding(3, 0, 24, 0), MaximumSize = new Size(100, 0) };
        _buttons.Controls.Add(note);
        _buttons.Layout += (_, _) =>
        {
            int room = _columns.Width + _columns.Margin.Horizontal - _buttons.Padding.Horizontal - note.Margin.Horizontal -
                       _buttons.Controls.Cast<Control>().Where(part => part != note).Sum(part => part.Width + part.Margin.Horizontal);
            var size = new Size(Math.Max(100, room), 0);
            if (note.MaximumSize != size) (note.MinimumSize, note.MaximumSize) = (size, size);
        };
    }

    protected void Row(string label, Control control)
    {
        _table.Controls.Add(new SoftLabel { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, UseMnemonic = false,
            Margin = new Padding(0, 6, 16, 6) });
        _table.Controls.Add(Framed(control));
    }

    protected void Whole(Control control)
    {
        control.Margin = new Padding(0, 6, 0, 6);
        Control added = Framed(control);
        _table.Controls.Add(added);
        _table.SetColumnSpan(added, 2);
    }

    protected void Note(string text) =>
        Whole(new SoftLabel { Text = text, AutoSize = true, UseMnemonic = false, ForeColor = SettingsStyle.Secondary, MaximumSize = new Size(560, 0) });

    private static Control Framed(Control control) => control switch
    {
        TextBox or NumericUpDown => new InputFrame(control) { Margin = new Padding(0, 4, 0, 4) },
        CheckBox box => Themed(box),
        _ => control,
    };

    private static CheckBox Themed(CheckBox box)
    {
        box.ForeColor = SettingsStyle.Text;
        box.BackColor = SettingsStyle.Page;
        return box;
    }

    protected PlainButton Buttons(string accept, string? cancel = null)
    {
        var ok = new PlainButton { Text = accept, Primary = true, DialogResult = DialogResult.OK, Margin = new Padding(8, 0, 0, 0) };
        AcceptButton = ok;
        if (cancel is not null)
        {
            var no = new PlainButton { Text = cancel, DialogResult = DialogResult.Cancel, Margin = new Padding(8, 0, 0, 0) };
            CancelButton = no;
            _buttons.Controls.Add(no);
        }
        else CancelButton = ok;
        _buttons.Controls.Add(ok);
        return ok;
    }

    // For a window left open beside the work, where a button does something rather than answer.
    protected PlainButton AddAction(string text, bool primary, Action run)
    {
        var button = new PlainButton { Text = text, Primary = primary, Margin = new Padding(8, 0, 0, 0) };
        button.Click += (_, _) => run();
        _buttons.Controls.Add(button);
        return button;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemeCaption(Handle);
    }

    // The title bar in the page's colours, for WinScreen's other windows too.
    internal static void ThemeCaption(nint window)
    {
        static int ColorRef(Color color) => color.R | color.G << 8 | color.B << 16;
        int dark = Tray.MenuStyle.Dark ? 1 : 0, caption = ColorRef(SettingsStyle.Page), text = ColorRef(SettingsStyle.Text);
        Native.Dwmapi.DwmSetWindowAttribute(window, Native.Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, in dark, sizeof(int));
        Native.Dwmapi.DwmSetWindowAttribute(window, Native.Dwmapi.DWMWA_CAPTION_COLOR, in caption, sizeof(int));
        Native.Dwmapi.DwmSetWindowAttribute(window, Native.Dwmapi.DWMWA_TEXT_COLOR, in text, sizeof(int));
    }

    // In the middle of a display's working area, kept inside it.
    internal static void CenterIn(Form form, Rectangle area) =>
        form.Location = new Point(area.Left + Math.Max(0, (area.Width - form.Width) / 2), area.Top + Math.Max(0, (area.Height - form.Height) / 2));
}

internal sealed class ThemedMessage : ThemedDialog
{
    private ThemedMessage(string title, string text, bool okCancel) : base(title)
    {
        Whole(new SoftLabel { Text = text, AutoSize = true, UseMnemonic = false, MaximumSize = new Size(520, 0) });
        ActiveControl = Buttons(T("common.ok"), okCancel ? T("common.cancel") : null); // Enter does what the highlight shows.
    }

    // Shown alone, it can come up without the keys: a closing menu gives them back to the app it took them from.
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
    }

    internal static DialogResult Show(IWin32Window? owner, string text, string title, bool okCancel = false)
    {
        using var message = new ThemedMessage(title, text, okCancel);
        DialogResult result = owner is null ? message.ShowDialog() : message.ShowDialog(owner);
        return result == DialogResult.OK ? DialogResult.OK : DialogResult.Cancel;
    }
}
