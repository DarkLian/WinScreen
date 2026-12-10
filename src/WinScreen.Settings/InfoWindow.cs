using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinScreen.Link;
using WinScreen.Localization;
using WinScreen.SettingsApp.Pages;

namespace WinScreen.SettingsApp;

// Facts WinScreen sends (window information, What's new, a view's diagnostics), as the old InfoWindow: text that can
// be selected, scrolling only when it is long, and WinScreen's buttons beside Close. Nothing waits for it to close.
internal sealed class InfoWindow
{
    internal SmallWindow Window { get; }

    internal InfoWindow(SettingsSession session, int id, InfoContent content)
    {
        Window = new SmallWindow(session, content.Title, (680, 440), (420, 280), resizable: true);
        Window.SetHeading(content.Title);
        var text = new TextBlock
        {
            Text = content.Text.Replace("\r\n", "\n"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
        };
        var scroll = new ScrollViewer
        {
            Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(14, 12, 14, 12), IsTabStop = true,
        };
        Window.SetBody(new Border { Style = (Style)Application.Current.Resources["PlainCard"], Padding = new Thickness(0), Child = scroll });
        // Right to left from Close, as the old window: the first of WinScreen's buttons is next to it.
        for (int i = content.Buttons.Length - 1; i >= 0; i--)
        {
            int index = i;
            Button button = Window.AddButton(PageParts.ButtonText(content.Buttons[i]));
            button.IsEnabled = i < content.Enabled.Length && content.Enabled[i];
            button.Click += (_, _) => session.Send(new SettingsMessage(SettingsKind.InfoButton, Number: index, Id: id));
        }
        Button close = Window.AddButton(UiText.T("common.close"), accent: true);
        close.Click += (_, _) => Window.Close();
        Window.Over.Loaded += (_, _) => close.Focus(FocusState.Programmatic);
        Window.Closed += (_, _) => session.Send(new SettingsMessage(SettingsKind.InfoClosed, Id: id));
    }
}
