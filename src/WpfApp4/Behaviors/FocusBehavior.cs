using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WpfApp4.Behaviors;

public static class FocusBehavior
{
    public static readonly DependencyProperty FocusOnVisibleProperty =
        DependencyProperty.RegisterAttached(
            "FocusOnVisible",
            typeof(bool),
            typeof(FocusBehavior),
            new PropertyMetadata(false, OnFocusOnVisibleChanged));

    public static bool GetFocusOnVisible(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (bool)obj.GetValue(FocusOnVisibleProperty);
    }

    public static void SetFocusOnVisible(DependencyObject obj, bool value)
    {
        ArgumentNullException.ThrowIfNull(obj);
        obj.SetValue(FocusOnVisibleProperty, value);
    }

    private static void OnFocusOnVisibleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
        {
            return;
        }

        element.IsVisibleChanged -= OnElementIsVisibleChanged;

        if ((bool)e.NewValue)
        {
            element.IsVisibleChanged += OnElementIsVisibleChanged;

            if (element.IsVisible)
            {
                ScheduleFocus(element);
            }
        }
    }

    private static void OnElementIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is UIElement element && e.NewValue is true && GetFocusOnVisible(element))
        {
            ScheduleFocus(element);
        }
    }

    private static void ScheduleFocus(UIElement element)
    {
        element.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!element.IsVisible || !GetFocusOnVisible(element))
            {
                return;
            }

            IInputElement target = ResolveFocusTarget(element);
            if (target is UIElement targetElement && targetElement.Focusable)
            {
                targetElement.Focus();
            }

            Keyboard.Focus(target);
        });
    }

    private static IInputElement ResolveFocusTarget(UIElement element)
    {
        if (element is TextBox)
        {
            return element;
        }

        return FindDescendant<TextBox>(element) ?? element;
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        int childCount = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < childCount; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            T? nested = FindDescendant<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }
}
