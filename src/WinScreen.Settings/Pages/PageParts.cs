using System.Diagnostics;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace WinScreen.SettingsApp.Pages;

internal static class PageParts
{
    // A switch or list in a card is named after the card, so a screen reader says what it changes, not only "On".
    internal static void NameCardControls(UIElement? root)
    {
        if (root is Panel panel)
            foreach (UIElement child in panel.Children) NameCardControls(child);
        if (root is not SettingsCard { Header: string header } card) return;
        Control? control = card.IsClickEnabled ? card : card.Content switch { Level level => level.Slider, Control other => other, _ => null };
        if (control is null) return;
        if (string.IsNullOrEmpty(AutomationProperties.GetName(control))) AutomationProperties.SetName(control, header.TrimEnd(':', '：'));
        if (card.Description is string description && string.IsNullOrEmpty(AutomationProperties.GetHelpText(control)))
            AutomationProperties.SetHelpText(control, description);
    }

    // The programs with a window now, to suggest as a name is typed.
    internal static string[] RunningPrograms()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Process process in Process.GetProcesses())
            using (process)
            {
                try
                {
                    if (process.MainWindowHandle != 0 && process.Id != Environment.ProcessId) names.Add(process.ProcessName);
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { continue; } // Ended meanwhile.
            }
        return [.. names];
    }

    // As the name box is typed in: the running programs whose names hold what was typed.
    internal static void Suggest(AutoSuggestBox box, AutoSuggestBoxTextChangedEventArgs args, ref string[]? running)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        string text = box.Text.Trim();
        if (text.Length > 0) running ??= RunningPrograms();
        box.ItemTemplate ??= (DataTemplate)Application.Current.Resources["AppSuggestion"];
        box.ItemsSource = text.Length == 0 ? null : running!.Where(name => name.Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    // Once a name is added. Text set from code isn't typing, so Suggest leaves the list as it was, and it stayed open
    // over the page.
    internal static void Emptied(AutoSuggestBox box)
    {
        box.Text = "";
        box.ItemsSource = null;
        box.IsSuggestionListOpen = false;
    }

    // Hover text is left out of WinScreen: a control that brings its own (the colour picker's colour names) has it
    // unseen. Taken away, the picker's own code fails on it.
    internal static void WithoutToolTips(DependencyObject root)
    {
        if (ToolTipService.GetToolTip(root) is ToolTip tip)
        {
            tip.Opacity = 0;
            tip.IsHitTestVisible = false;
        }
        for (int i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            WithoutToolTips(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i));
    }

    // A button's text from the old window's catalog, without its access key's mark.
    internal static string ButtonText(string text) => text.Replace("&", "");
}
