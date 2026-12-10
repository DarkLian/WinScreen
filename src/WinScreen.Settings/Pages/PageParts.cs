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
        if (root is not SettingsCard { Header: string header, Content: Control control } card) return;
        if (string.IsNullOrEmpty(AutomationProperties.GetName(control))) AutomationProperties.SetName(control, header.TrimEnd(':', '：'));
        if (card.Description is string description && string.IsNullOrEmpty(AutomationProperties.GetHelpText(control)))
            AutomationProperties.SetHelpText(control, description);
    }
}
