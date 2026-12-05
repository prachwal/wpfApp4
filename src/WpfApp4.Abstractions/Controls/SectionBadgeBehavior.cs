using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WpfApp4.Controls;

/// <summary>
/// Attached properties for displaying a compact status badge (and optional severity brush)
/// inside an <see cref="Expander"/> header.
/// </summary>
public static class SectionBadgeBehavior
{
    public static readonly DependencyProperty BadgeProperty = DependencyProperty.RegisterAttached(
        "Badge",
        typeof(string),
        typeof(SectionBadgeBehavior),
        new PropertyMetadata(null));

    public static readonly DependencyProperty BadgeBrushProperty = DependencyProperty.RegisterAttached(
        "BadgeBrush",
        typeof(Brush),
        typeof(SectionBadgeBehavior),
        new PropertyMetadata(null));

    [AttachedPropertyBrowsableForType(typeof(Expander))]
    public static string? GetBadge(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (string?)element.GetValue(BadgeProperty);
    }

    public static void SetBadge(DependencyObject element, string? value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(BadgeProperty, value);
    }

    [AttachedPropertyBrowsableForType(typeof(Expander))]
    public static Brush? GetBadgeBrush(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (Brush?)element.GetValue(BadgeBrushProperty);
    }

    public static void SetBadgeBrush(DependencyObject element, Brush? value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(BadgeBrushProperty, value);
    }
}
