using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.System;
using WinScreen.Localization;
using WinScreen.Settings;

namespace WinScreen.SettingsApp.Pages;

// App names with a box to add one, as the old window's ProgramList: Add or Enter adds the name typed (without ".exe"),
// Remove or Delete takes the chosen one away. Adding chooses nothing: there is nothing to do with a new name yet.
public sealed partial class ProgramList : StackPanel
{
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 240 };
    private readonly TextBlock _empty = new() { Style = (Style)Application.Current.Resources["CardNote"] };
    private readonly AutoSuggestBox _box = new() { MinWidth = 120, PlaceholderText = UiText.T("programs.nameHint") };
    private readonly Button _add = new() { IsEnabled = false, Content = PageParts.ButtonText(UiText.T("common.add")) };
    private readonly Button _remove = new() { IsEnabled = false, Content = PageParts.ButtonText(UiText.T("common.remove")) };
    private string[] _shown = [];
    private Func<IReadOnlyList<string>> _read = () => [];
    private Action<List<string>> _write = _ => { };
    private string[]? _running;

    public ProgramList()
    {
        Spacing = 8;
        Children.Add(_list);
        Children.Add(_empty);
        var adding = new Grid { ColumnSpacing = 8 };
        adding.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 300 });
        adding.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        adding.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        adding.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_add, 1);
        Grid.SetColumn(_remove, 2);
        adding.Children.Add(_box);
        adding.Children.Add(_add);
        adding.Children.Add(_remove);
        Children.Add(adding);

        _box.TextChanged += (sender, args) =>
        {
            _add.IsEnabled = sender.Text.Trim().Length > 0;
            PageParts.Suggest(sender, args, ref _running);
        };
        _box.QuerySubmitted += (sender, args) => Add(args.ChosenSuggestion as string ?? sender.Text);
        _add.Click += (_, _) => Add(_box.Text);
        _remove.Click += (_, _) => Remove(fromList: false);
        _list.SelectionChanged += (_, _) => _remove.IsEnabled = _list.SelectedIndex >= 0;
        _list.KeyDown += (_, args) =>
        {
            if (args.Key != VirtualKey.Delete || _list.SelectedIndex < 0) return;
            args.Handled = true;
            Remove(fromList: true);
        };
    }

    // name: what the list is, for screen readers and its buttons; empty: what an empty list says.
    internal void Bind(string name, string empty, Func<IReadOnlyList<string>> read, Action<List<string>> write)
    {
        (_read, _write) = (read, write);
        _empty.Text = empty;
        AutomationProperties.SetName(_list, name);
        AutomationProperties.SetName(_box, name + ": " + UiText.T("programs.nameHint"));
        AutomationProperties.SetName(_add, name + ": " + PageParts.ButtonText(UiText.T("common.add")));
        AutomationProperties.SetName(_remove, name + ": " + PageParts.ButtonText(UiText.T("common.remove")));
        Show();
    }

    internal FrameworkElement Box => _box;

    internal void Show()
    {
        string[] names = [.. _read()];
        if (!_shown.SequenceEqual(names))
        {
            _shown = names;
            _list.Items.Clear();
            foreach (string name in names) _list.Items.Add(Item(name));
        }
        _list.Visibility = names.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _empty.Visibility = names.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        _remove.IsEnabled = _list.SelectedIndex >= 0;
    }

    // Each app with its icon, as the old list showed it.
    internal static ListViewItem Item(string name, string? text = null, object? tag = null)
    {
        var line = new Grid { ColumnSpacing = 10 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AppIcons.Size) });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.Children.Add(AppIcons.For(name));
        var words = new TextBlock { Text = text ?? name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(words, 1);
        line.Children.Add(words);
        var item = new ListViewItem { Content = line, Tag = tag ?? name, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(item, text ?? name);
        return item;
    }

    private void Add(string typed)
    {
        string name = BackgroundPreferences.ProgramKey(typed);
        PageParts.Emptied(_box);
        if (name.Length == 0) return;
        List<string> names = [.. _read()];
        if (!names.Contains(name, StringComparer.OrdinalIgnoreCase)) _write([.. names, name]);
        Show();
    }

    // The next name is chosen in its place. Delete leaves the keyboard on it, Remove on itself: taking the chosen item
    // away turns Remove off for a moment, which sends the keyboard on. Only the one item goes: items made anew can't
    // take the keyboard until they are laid out. With none left the keyboard goes to the name box.
    private void Remove(bool fromList)
    {
        int at = _list.SelectedIndex;
        if (at < 0) return;
        bool hadKeyboard = _remove.FocusState != FocusState.Unfocused;
        List<string> names = [.. _read()];
        if (at >= names.Count || at >= _list.Items.Count) return;
        names.RemoveAt(at);
        _list.Items.RemoveAt(at);
        _shown = [.. _shown.Where((_, index) => index != at)];
        _write(names);
        Show();
        if (names.Count > 0) _list.SelectedIndex = Math.Min(at, names.Count - 1);
        if (fromList && _list.SelectedItem is ListViewItem next) next.Focus(FocusState.Keyboard);
        else if (hadKeyboard && _remove.IsEnabled) _remove.Focus(FocusState.Keyboard);
        else if ((fromList || hadKeyboard) && !_remove.IsEnabled) _box.Focus(FocusState.Programmatic);
    }
}
