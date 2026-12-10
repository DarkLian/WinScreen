using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinScreen.Link;
using WinScreen.Localization;

namespace WinScreen.SettingsApp;

// What a check the person asked for is doing, as WinScreen tells it, from the first look to Restart now (the old
// UpdateWindow). WinScreen does the checking and the restart.
internal sealed class UpdateWindow
{
    private readonly TextBlock _says = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed };
    private readonly Button _action;

    internal SmallWindow Window { get; }

    internal UpdateWindow(SettingsSession session)
    {
        Window = new SmallWindow(session, UiText.T("updates.title"), (480, 190), (420, 170), resizable: false);
        Window.SetHeading(null);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_bar, UiText.T("updates.title"));
        Window.SetBody(new StackPanel { Spacing = 12, Children = { _says, _bar } });
        _action = Window.AddButton(" ", accent: true);
        _action.Visibility = Visibility.Collapsed;
        _action.Click += (_, _) => session.Send(new SettingsMessage(SettingsKind.UpdateAction));
        Window.AddButton(UiText.T("common.close")).Click += (_, _) => Window.Close();
        Window.Closed += (_, _) => session.Send(new SettingsMessage(SettingsKind.UpdateClosed));
    }

    // percent: -1 while how far is unknown; null for no bar.
    internal void Say(string text, int? percent)
    {
        _says.Text = text;
        _bar.Visibility = percent is null ? Visibility.Collapsed : Visibility.Visible;
        _bar.IsIndeterminate = percent == -1;
        _bar.Value = Math.Clamp(percent ?? 0, 0, 100);
        _action.Visibility = Visibility.Collapsed;
    }

    internal void Offer(string text, string action)
    {
        Say(text, null);
        _action.Content = action;
        _action.Visibility = Visibility.Visible;
        _action.Focus(FocusState.Programmatic);
    }
}
