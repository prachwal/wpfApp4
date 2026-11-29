using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfApp4.Behaviors;

/// <summary>
/// After the user picks an item from the open list of a ComboBox, moves keyboard focus to the element with the given
/// AutomationId (the emulator screen), so the function keys reach the machine rather than the closed list. A selection
/// made while the list is closed, for example by the view model, leaves the focus where it is.
/// </summary>
public static class ReturnFocusBehavior
{
    public static readonly DependencyProperty TargetAutomationIdProperty = DependencyProperty.RegisterAttached(
        "TargetAutomationId", typeof(string), typeof(ReturnFocusBehavior), new PropertyMetadata(null, OnTargetAutomationIdChanged));

    public static string? GetTargetAutomationId(DependencyObject element) => (string?)element.GetValue(TargetAutomationIdProperty);

    public static void SetTargetAutomationId(DependencyObject element, string? value) => element.SetValue(TargetAutomationIdProperty, value);

    private static void OnTargetAutomationIdChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ComboBox box)
        {
            return;
        }

        box.SelectionChanged -= OnSelectionChanged;
        if (e.NewValue is string)
        {
            box.SelectionChanged += OnSelectionChanged;
        }
    }

    private static void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ComboBox box = (ComboBox)sender;
        if (!box.IsDropDownOpen || GetTargetAutomationId(box) is not { } id)
        {
            return;
        }

        DependencyObject root = box;
        while (VisualTreeHelper.GetParent(root) is { } parent)
        {
            root = parent;
        }

        if (FindByAutomationId(root, id) is { Focusable: true, IsEnabled: true } target)
        {
            target.Focus();
            _ = Keyboard.Focus(target);
        }
    }

    private static UIElement? FindByAutomationId(DependencyObject root, string id)
    {
        if (root is UIElement element && AutomationProperties.GetAutomationId(element) == id)
        {
            return element;
        }

        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindByAutomationId(VisualTreeHelper.GetChild(root, i), id) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
