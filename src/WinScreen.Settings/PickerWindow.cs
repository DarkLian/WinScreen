using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using Windows.System;
using WinScreen.Link;
using WinScreen.Localization;

namespace WinScreen.SettingsApp;

// "Choose what to show" (the old PipSourcePicker): WinScreen lists the windows, displays and saved sources, checks the
// choice, and opens the view; the picker closes once WinScreen says it went ahead.
internal sealed class PickerWindow
{
    private const int WindowKind = 0, DisplayKind = 1, RegionKind = 2, SavedKind = 3;

    private readonly SettingsSession _session;
    private readonly ComboBox _kind = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _search = new() { PlaceholderText = UiText.T("pip.sources.search") };
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Single };
    private readonly Button _open, _preview, _exact;
    private readonly Dictionary<int, ImageSource> _icons = [];
    private readonly Dictionary<int, (Image Picture, FontIcon Glyph)> _shown = [];
    private PickerContent _content;

    internal SmallWindow Window { get; }

    internal PickerWindow(SettingsSession session, PickerContent content)
    {
        _session = session;
        _content = content;
        // Chosen for a background: windows only, and the choice adds rather than opens.
        _windowsOnly = content.Title is not null;
        _openText = _windowsOnly ? Pages.PageParts.ButtonText(UiText.T("common.add")) : UiText.T("common.open");
        Window = new SmallWindow(session, content.Title ?? UiText.T("pip.chooseSource"), (480, 460), (380, 320), resizable: true, maximizable: false);
        Window.SetHeading(null);

        foreach (string kind in new[] { UiText.T("pip.sources.window"), UiText.T("pip.sources.displays"), UiText.T("pip.sources.region"), UiText.T("pip.bookmarks.title") })
            _kind.Items.Add(kind);
        _kind.SelectedIndex = WindowKind;
        if (_windowsOnly) _kind.Visibility = Visibility.Collapsed;
        AutomationProperties.SetName(_kind, UiText.T("pip.sources.kind"));
        _kind.SelectionChanged += (_, _) => { ShowActions(); Fill(); };

        AutomationProperties.SetName(_search, UiText.T("pip.sources.search"));
        _search.TextChanged += (_, _) => Fill();
        _search.KeyDown += (_, args) =>
        {
            if (args.Key == VirtualKey.Down && _list.Items.Count > 0)
            {
                args.Handled = true;
                _list.SelectedIndex = 0;
                (_list.ContainerFromIndex(0) as ListViewItem)?.Focus(FocusState.Keyboard);
            }
            else if (args.Key == VirtualKey.Enter && _list.SelectedIndex >= 0)
            {
                args.Handled = true;
                Choose();
            }
        };
        var refresh = new Button { Content = new FontIcon { Glyph = "", FontSize = 16 }, VerticalAlignment = VerticalAlignment.Stretch };
        AutomationProperties.SetName(refresh, UiText.T("pip.sources.refresh"));
        refresh.Click += (_, _) => Refresh();
        var searchRow = new Grid { ColumnSpacing = 8 };
        searchRow.ColumnDefinitions.Add(new ColumnDefinition());
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchRow.Children.Add(_search);
        Grid.SetColumn(refresh, 1);
        searchRow.Children.Add(refresh);

        AutomationProperties.SetName(_list, UiText.T("pip.chooseSource"));
        _list.SelectionChanged += (_, _) => Selected();
        _list.DoubleTapped += (_, _) => { if (_list.SelectedIndex >= 0) Choose(); };
        _list.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == VirtualKey.Enter)
            {
                args.Handled = true;
                if (_list.SelectedIndex < 0 && _list.Items.Count > 0) _list.SelectedIndex = 0;
                Choose();
            }
            else if (args.Key == VirtualKey.Delete && _kind.SelectedIndex == SavedKind && SelectedRow is { } saved)
            {
                args.Handled = true;
                Forget(saved.Row);
            }
        };
        var listCard = new Border { Style = (Style)Application.Current.Resources["PlainCard"], Padding = new Thickness(4), Child = _list };

        var body = new Grid { RowSpacing = 8 };
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition());
        body.Children.Add(_kind);
        Grid.SetRow(searchRow, 1);
        body.Children.Add(searchRow);
        Grid.SetRow(listCard, 2);
        body.Children.Add(listCard);
        Window.SetBody(body);

        // Left to right: Exact area or Preview, Cancel, Open.
        _exact = Window.AddButton(UiText.T("pip.sources.exactArea"));
        _exact.Click += (_, _) => _ = ExactArea();
        _preview = Window.AddButton(UiText.T("pip.sources.preview"));
        _preview.Click += (_, _) => Preview();
        Window.AddButton(UiText.T("common.cancel")).Click += (_, _) => Window.Close();
        _open = Window.AddButton(_openText, accent: true);
        _open.Click += (_, _) => Choose();

        Window.Over.KeyDown += (_, args) =>
        {
            if (args.Key != VirtualKey.F5) return;
            args.Handled = true;
            Refresh();
        };
        Window.Over.Loaded += (_, _) =>
        {
            _search.Focus(FocusState.Programmatic);
            Diagnostics.Log.Event("picker.shown", ("rows", All(_content).Count()));
        };
        Window.Closed += (_, _) => session.Send(new SettingsMessage(SettingsKind.PickerClosed));
        ShowActions();
        Fill();
    }

    private readonly bool _windowsOnly;
    private readonly string _openText;

    private bool ChoosingRegion => _kind.SelectedIndex == RegionKind;

    private PickerRow? SelectedRow => (_list.SelectedItem as ListViewItem)?.Tag as PickerRow;

    private void ShowActions()
    {
        _open.Content = ChoosingRegion ? UiText.T("pip.sources.selectRegion") : _openText;
        _exact.Visibility = ChoosingRegion ? Visibility.Visible : Visibility.Collapsed;
        _preview.Visibility = ChoosingRegion ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Selected()
    {
        _open.IsEnabled = _preview.IsEnabled = SelectedRow is not null;
        _exact.IsEnabled = SelectedRow is not null && ChoosingRegion;
    }

    // A fresh list from WinScreen; problem: why the last choice couldn't go ahead. The row chosen stays chosen.
    internal async void Sources(PickerContent content, string? problem)
    {
        PickerRow? was = SelectedRow;
        var icons = new Dictionary<int, ImageSource>();
        foreach (PickerRow row in All(content))
            if (All(_content).FirstOrDefault(old => Same(old, row)) is { } old && _icons.TryGetValue(old.Row, out ImageSource? icon))
                icons[row.Row] = icon;
        _icons.Clear();
        foreach ((int row, ImageSource icon) in icons) _icons[row] = icon;
        _content = content;
        Fill();
        if (was is not null)
            foreach (ListViewItem item in _list.Items.Cast<ListViewItem>())
                if (item.Tag is PickerRow row && Same(row, was)) _list.SelectedItem = item;
        if (problem is not null) await Dialogs.Tell(Window.Over, UiText.T("pip.chooseSource"), problem);
    }

    // The window to preview is minimized: Restore restores it and shows the preview.
    internal async void Minimized(int row, string said)
    {
        if (!await Dialogs.Ask(Window.Over, UiText.T("pip.chooseSource"), said, UiText.T("common.restore"))) return;
        Hand();
        _session.Send(new SettingsMessage(SettingsKind.PickerPreview, Number: row, Flag: true));
    }

    private static IEnumerable<PickerRow> All(PickerContent content) => [.. content.Windows, .. content.Displays, .. content.Saved];

    private static bool Same(PickerRow one, PickerRow other) => one.Name == other.Name && one.Detail == other.Detail;

    internal async void Icons(IReadOnlyList<PickerIcon> icons)
    {
        foreach (PickerIcon icon in icons)
        {
            try
            {
                var picture = new BitmapImage();
                using var stream = new InMemoryRandomAccessStream();
                await stream.WriteAsync(Convert.FromBase64String(icon.Png).AsBuffer());
                stream.Seek(0);
                await picture.SetSourceAsync(stream);
                _icons[icon.Row] = picture;
                if (_shown.TryGetValue(icon.Row, out var shown)) Show(shown, picture);
            }
            catch (Exception failure) when (failure is FormatException or System.Runtime.InteropServices.COMException)
            {
                Diagnostics.Log.Swallowed(failure);
            }
        }
    }

    private static void Show((Image Picture, FontIcon Glyph) shown, ImageSource picture)
    {
        shown.Picture.Source = picture;
        shown.Glyph.Visibility = Visibility.Collapsed;
    }

    private void Fill()
    {
        string search = _search.Text;
        IEnumerable<PickerRow> rows = _kind.SelectedIndex switch
        {
            WindowKind => _content.Windows.Where(row => Matches(row, search)),
            SavedKind => _content.Saved.Where(row => row.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)),
            _ => _content.Displays.Where(row => Matches(row, search)),
        };
        _list.Items.Clear();
        _shown.Clear();
        foreach (PickerRow row in rows) _list.Items.Add(Item(row));
        int count = _list.Items.Count;
        if (count == 1 && _kind.SelectedIndex is DisplayKind or RegionKind) _list.SelectedIndex = 0;
        Selected();
        Window.SetNote(_kind.SelectedIndex switch
        {
            WindowKind => count == 1 ? UiText.T("pip.sources.count.oneWindow") : string.Format(UiText.T("pip.sources.count.windows"), count),
            SavedKind => count == 1 ? UiText.T("pip.sources.count.oneSaved") : string.Format(UiText.T("pip.sources.count.saved"), count),
            _ => count == 1 ? UiText.T("pip.sources.count.oneDisplay") : string.Format(UiText.T("pip.sources.count.displays"), count),
        });
    }

    // Every word, in the title or the app (the old PipSourceList.Matches).
    private static bool Matches(PickerRow row, string search) =>
        string.IsNullOrWhiteSpace(search) ||
        search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).All(word =>
            row.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase) || row.Detail.Contains(word, StringComparison.CurrentCultureIgnoreCase));

    private ListViewItem Item(PickerRow row)
    {
        bool saved = _kind.SelectedIndex == SavedKind;
        string glyph = saved ? "" : _kind.SelectedIndex == WindowKind ? "" : "";
        var symbol = new FontIcon { Glyph = glyph, FontSize = 20 };
        var picture = new Image { Width = 24, Height = 24 };
        var icon = new Grid { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center, Children = { symbol, picture } };
        _shown[row.Row] = (picture, symbol);
        if (_icons.TryGetValue(row.Row, out ImageSource? known)) Show((picture, symbol), known);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = row.Name, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap });
        words.Children.Add(new TextBlock
        {
            Text = row.Detail, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap,
            Style = (Style)Application.Current.Resources["PageNote"],
        });
        var line = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 8, 0, 8) };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.Children.Add(icon);
        Grid.SetColumn(words, 1);
        line.Children.Add(words);
        if (saved)
        {
            var remove = new Button
            {
                Content = new FontIcon { Glyph = "", FontSize = 12 }, Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                Padding = new Thickness(8), VerticalAlignment = VerticalAlignment.Center, IsTabStop = false,
            };
            AutomationProperties.SetName(remove, Pages.PageParts.ButtonText(UiText.T("common.remove")));
            remove.Click += (_, _) => Forget(row.Row);
            Grid.SetColumn(remove, 2);
            line.Children.Add(remove);
        }
        var item = new ListViewItem { Content = line, Tag = row, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(item, row.Name + ", " + row.Detail);
        return item;
    }

    internal void Refresh() => _session.Send(new SettingsMessage(SettingsKind.PickerRefresh));

    // What WinScreen opens next has to be able to come in front of this window.
    private void Hand() => NativeMethods.AllowSetForegroundWindow(App.Options.Parent);

    private void Choose()
    {
        if (SelectedRow is not { } row) return;
        Diagnostics.Log.Event("picker.choose", ("kind", _kind.SelectedIndex));
        Hand();
        _session.Send(new SettingsMessage(SettingsKind.PickerChoose,
            Json: System.Text.Json.JsonSerializer.Serialize(new PickerChoice(row.Row, ChoosingRegion ? PickerHow.Region : PickerHow.Open))));
    }

    private void Preview()
    {
        if (SelectedRow is not { } row) return;
        Hand();
        _session.Send(new SettingsMessage(SettingsKind.PickerPreview, Number: row.Row));
    }

    private void Forget(int row) => _session.Send(new SettingsMessage(SettingsKind.PickerForget, Number: row));

    private async Task ExactArea()
    {
        if (SelectedRow is not { } row || !ChoosingRegion) return;
        NumberBox Number(string name, int value, int lowest)
        {
            var box = new NumberBox
            {
                Header = name, Value = value, Minimum = lowest, Maximum = 32767, SmallChange = 1, LargeChange = 10,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            AutomationProperties.SetName(box, name);
            return box;
        }
        NumberBox left = Number(UiText.T("placement.field.left"), 0, -32768), top = Number(UiText.T("placement.field.top"), 0, -32768),
            width = Number(UiText.T("placement.field.width"), row.Width, 1), height = Number(UiText.T("placement.field.height"), row.Height, 1);
        var fields = new Grid { ColumnSpacing = 12, RowSpacing = 12, MinWidth = 280 };
        fields.ColumnDefinitions.Add(new ColumnDefinition());
        fields.ColumnDefinitions.Add(new ColumnDefinition());
        fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach ((NumberBox box, int column, int line) in new[] { (left, 0, 0), (top, 1, 0), (width, 0, 1), (height, 1, 1) })
        {
            Grid.SetColumn(box, column);
            Grid.SetRow(box, line);
            fields.Children.Add(box);
        }
        var dialog = new ContentDialog
        {
            Title = UiText.T("pip.sources.regionBounds"), Content = fields,
            PrimaryButtonText = UiText.T("common.apply"), CloseButtonText = UiText.T("common.cancel"), DefaultButton = ContentDialogButton.Primary,
        };
        if (await Dialogs.Show(dialog, Window.Over) != ContentDialogResult.Primary) return;
        static int Whole(double value) => double.IsNaN(value) ? 0 : (int)Math.Round(value);
        Hand();
        _session.Send(new SettingsMessage(SettingsKind.PickerChoose, Json: System.Text.Json.JsonSerializer.Serialize(
            new PickerChoice(row.Row, PickerHow.Area, [Whole(left.Value), Whole(top.Value), Whole(width.Value), Whole(height.Value)]))));
    }

    internal void BringForward() => Window.BringForward();
}
