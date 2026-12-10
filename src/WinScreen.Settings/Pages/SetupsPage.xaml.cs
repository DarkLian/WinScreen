using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.System;
using WinScreen.Localization;
using WinScreen.Settings;

namespace WinScreen.SettingsApp.Pages;

// The setups saved from windows' menus. Remove or Delete takes the chosen one away and chooses the next; Change opens
// its details.
public sealed partial class SetupsPage : UserControl, ISettingsPage
{
    private readonly SettingsSession _session;

    internal SetupsPage(SettingsSession session)
    {
        _session = session;
        InitializeComponent();
        string title = UiText.T("settings.savedSetups");
        AutomationProperties.SetName(List, title);
        ChangeButton.Content = PageParts.ButtonText(UiText.T("common.change"));
        RemoveButton.Content = PageParts.ButtonText(UiText.T("common.remove"));
        AutomationProperties.SetName(ChangeButton, title + ": " + PageParts.ButtonText(UiText.T("common.change")));
        AutomationProperties.SetName(RemoveButton, title + ": " + PageParts.ButtonText(UiText.T("common.remove")));
        Load();

        List.SelectionChanged += (_, _) => RemoveButton.IsEnabled = ChangeButton.IsEnabled = List.SelectedIndex >= 0;
        RemoveButton.Click += (_, _) => Remove();
        ChangeButton.Click += async (_, _) => await ChangeChosen();
        List.KeyDown += (_, args) =>
        {
            if (args.Key != VirtualKey.Delete || List.SelectedIndex < 0) return;
            args.Handled = true;
            Remove();
        };
    }

    // A row is a whole rule, as written: two rules for one app can read the same.
    private sealed class Row(string written, string text, string program)
    {
        internal string Written { get; } = written;

        internal string Program { get; } = program;

        public override string ToString() => text;
    }

    private Row[] _rows = [];

    private Row? Chosen => (List.SelectedItem as ListViewItem)?.Tag as Row;

    public IEnumerable<(string Text, FrameworkElement Target)> Searchable => [(UiText.T("settings.savedSetups"), List)];

    public void Load()
    {
        Row[] shown = [.. _session.Draft.Current.SavedSetups.Select(setup => new Row(JsonSerializer.Serialize(setup), setup.ToString(), setup.Program))];
        int at = List.SelectedIndex;
        if (!_rows.Select(row => row.Written).SequenceEqual(shown.Select(row => row.Written)))
        {
            _rows = shown;
            List.Items.Clear();
            foreach (Row row in shown) List.Items.Add(ProgramList.Item(row.Program, row.ToString(), row));
            if (at >= 0 && shown.Length > 0) List.SelectedIndex = Math.Min(at, shown.Length - 1);
        }
        List.Visibility = shown.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = shown.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        RemoveButton.IsEnabled = ChangeButton.IsEnabled = List.SelectedIndex >= 0;
    }

    // Kept in the same place in the list. A setup WinScreen changed while the dialog was open isn't found again by what
    // it said, and is left alone.
    private async Task ChangeChosen()
    {
        if (Chosen is not { } chosen || JsonSerializer.Deserialize<ProgramSetup>(chosen.Written) is not { } copy) return;
        if (await RuleDialog.Change(this, _session, copy) is not { } changed) return;
        int index = _session.Draft.Current.SavedSetups.FindIndex(setup => JsonSerializer.Serialize(setup) == chosen.Written);
        if (index < 0) return;
        _session.Change(settings => settings.SavedSetups[index] = changed, this);
        Load();
        List.SelectedIndex = index;
    }

    private void Remove()
    {
        int at = List.SelectedIndex;
        if (Chosen is not { } chosen) return;
        bool hadKeyboard = RemoveButton.FocusState != FocusState.Unfocused;
        _session.Change(settings =>
        {
            int index = settings.SavedSetups.FindIndex(setup => JsonSerializer.Serialize(setup) == chosen.Written);
            if (index >= 0) settings.SavedSetups.RemoveAt(index);
        }, this);
        Load();
        int left = _session.Draft.Current.SavedSetups.Count;
        if (left > 0) List.SelectedIndex = Math.Min(at, left - 1);
        if (left > 0 && (hadKeyboard || List.FocusState != FocusState.Unfocused)) List.Focus(FocusState.Programmatic);
    }
}
