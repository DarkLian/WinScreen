using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace WinScreen.SettingsApp;

// Set on every drop-down list by App.xaml's styles: its list opens inside the window. In a window of its own it came up
// at a fraction of a pixel (blurred words) and under a pointer it never set: a resize or busy arrow until the mouse moved.
public static partial class InWindow
{
    public static readonly DependencyProperty ListsProperty =
        DependencyProperty.RegisterAttached("Lists", typeof(bool), typeof(InWindow), new PropertyMetadata(false, ListsChanged));

    public static bool GetLists(DependencyObject element) => (bool)element.GetValue(ListsProperty);

    public static void SetLists(DependencyObject element, bool value) => element.SetValue(ListsProperty, value);

    private static void ListsChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not FrameworkElement control || args.NewValue is not true) return;
        control.Loaded += (_, _) => Keep(control);
        if (control.IsLoaded) Keep(control);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Popup, object> s_kept = new();

    // The popups are in the control's template, there once it is loaded.
    private static void Keep(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is Popup popup && s_kept.TryAdd(popup, true))
            {
                popup.ShouldConstrainToRootBounds = true;
                popup.Opened += (_, _) =>
                {
                    Unshadow(popup);
                    popup.DispatcherQueue.TryEnqueue(() => Unshadow(popup));
                };
            }
            Keep(child);
        }
    }

    // WinUI gives an open list a shadow (ThemeShadow on its border). Over Mica some drivers show it on screen as a light
    // frame around the list, though a capture of the screen has none.
    private static void Unshadow(Popup popup)
    {
        if (popup.Shadow is ThemeShadow) popup.Shadow = null;
        Unshadow(popup.Child, 0);
    }

    private static void Unshadow(DependencyObject? at, int depth)
    {
        if (at is null || depth > 3) return;
        if (at is UIElement { Shadow: ThemeShadow } shadowed) shadowed.Shadow = null;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(at); index++) Unshadow(VisualTreeHelper.GetChild(at, index), depth + 1);
    }
}
