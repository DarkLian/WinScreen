using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinScreen.Glass;
using WinScreen.Localization;
using DrawingColor = System.Drawing.Color;

namespace WinScreen.SettingsApp;

// WinUI shows one ContentDialog at a time and throws on a second: a question from WinScreen can come while the person
// has one open, so each waits for the one before it.
internal static class Dialogs
{
    private static Task _last = Task.CompletedTask;

    internal static async Task<ContentDialogResult> Show(ContentDialog dialog, FrameworkElement over)
    {
        Task before = _last;
        var done = new TaskCompletionSource();
        _last = done.Task;
        try
        {
            await before;
            dialog.XamlRoot = over.XamlRoot;
            dialog.RequestedTheme = over.ActualTheme;
            dialog.Style ??= (Style)Application.Current.Resources["DefaultContentDialogStyle"];
            return await dialog.ShowAsync();
        }
        finally { done.SetResult(); }
    }

    // A window hidden with a dialog open: the dialog goes as Cancel.
    internal static void HideIn(XamlRoot? root)
    {
        if (root is null) return;
        foreach (Microsoft.UI.Xaml.Controls.Primitives.Popup popup in Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
            if (popup.Child is ContentDialog dialog) dialog.Hide();
    }

    // A link to a picture or video for Glass, or null. One that isn't a web link is said so and the dialog stays.
    internal static async Task<string?> Link(FrameworkElement over)
    {
        var box = new TextBox { Header = UiText.T("settings.backgrounds.link.label"), HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(box, UiText.T("settings.backgrounds.link.label"));
        var problem = new TextBlock { Style = Note("ProblemNote"), Visibility = Visibility.Collapsed };
        var dialog = new ContentDialog
        {
            Title = UiText.T("settings.backgrounds.link.title"),
            Content = new StackPanel
            {
                Spacing = 8,
                Children = { box, new TextBlock { Text = UiText.T("settings.backgrounds.link.help"), Style = Note("CardNote") }, problem },
            },
            PrimaryButtonText = Pages.PageParts.ButtonText(UiText.T("common.add")), CloseButtonText = UiText.T("common.cancel"), DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            string typed = box.Text.Trim();
            if (typed.Length == 0 || BackdropText.IsLinkText(typed)) return;
            args.Cancel = true;
            problem.Text = UiText.T("settings.backgrounds.link.invalid");
            problem.Visibility = Visibility.Visible;
            box.Focus(FocusState.Programmatic);
        };
        if (await Show(dialog, over) != ContentDialogResult.Primary) return null;
        string link = box.Text.Trim();
        return link.Length > 0 ? link : null;
    }

    // An app whose largest window Glass shows live, or null.
    internal static async Task<string?> Window(FrameworkElement over)
    {
        string[]? running = null;
        var box = new AutoSuggestBox
        {
            Header = UiText.T("settings.backgrounds.window.label"), PlaceholderText = UiText.T("programs.nameHint"), HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(box, UiText.T("settings.backgrounds.window.label"));
        box.TextChanged += (sender, args) => Pages.PageParts.Suggest(sender, args, ref running);
        box.SuggestionChosen += (sender, args) => sender.Text = args.SelectedItem as string ?? sender.Text;
        var dialog = new ContentDialog
        {
            Title = UiText.T("settings.backgrounds.window.title"),
            Content = new StackPanel
            {
                Spacing = 8,
                Children = { box, new TextBlock { Text = UiText.T("settings.backgrounds.window.help"), Style = Note("CardNote") } },
            },
            PrimaryButtonText = Pages.PageParts.ButtonText(UiText.T("common.add")), CloseButtonText = UiText.T("common.cancel"), DefaultButton = ContentDialogButton.Primary,
        };
        if (await Show(dialog, over) != ContentDialogResult.Primary) return null;
        string program = box.Text.Trim();
        return program.Length > 0 ? BackdropText.WindowText(program) : null;
    }

    // Done gives the colour shown; Cancel gives null.
    internal static async Task<DrawingColor?> PickColor(FrameworkElement over, DrawingColor start)
    {
        var picker = new ColorPicker
        {
            Color = global::Windows.UI.Color.FromArgb(255, start.R, start.G, start.B), IsAlphaEnabled = false,
            IsColorChannelTextInputVisible = false, IsHexInputVisible = true,
        };
        AutomationProperties.SetName(picker, UiText.T("settings.pin.colors.pick"));
        picker.Loaded += (_, _) => Pages.PageParts.WithoutToolTips(picker);
        var dialog = new ContentDialog
        {
            Title = UiText.T("settings.pin.colors.pick"), Content = picker,
            PrimaryButtonText = UiText.T("settings.pin.colors.done"), CloseButtonText = UiText.T("common.cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await Show(dialog, over) != ContentDialogResult.Primary) return null;
        global::Windows.UI.Color chosen = picker.Color;
        return DrawingColor.FromArgb(chosen.R, chosen.G, chosen.B);
    }

    private static Style Note(string name) => (Style)Application.Current.Resources[name];

    internal static async Task Tell(FrameworkElement over, string title, string text) =>
        await Show(new ContentDialog
        {
            Title = title, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = UiText.T("common.ok"), DefaultButton = ContentDialogButton.Close,
        }, over);

    // OK (or yes) and Cancel; true for OK.
    internal static async Task<bool> Ask(FrameworkElement over, string title, string question, string? yes = null) =>
        await Show(new ContentDialog
        {
            Title = title, Content = new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = yes ?? UiText.T("common.ok"), CloseButtonText = UiText.T("common.cancel"), DefaultButton = ContentDialogButton.Primary,
        }, over) == ContentDialogResult.Primary;
}
