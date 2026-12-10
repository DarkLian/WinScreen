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

    // The popups are in the control's template, there once it is loaded.
    private static void Keep(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is Popup popup) popup.ShouldConstrainToRootBounds = true;
            Keep(child);
        }
    }
}
