using System.Windows;

namespace WpfApp4.Behaviors;

public static class ResponsiveBehavior
{
    public static readonly DependencyProperty WideBreakpointProperty =
        DependencyProperty.RegisterAttached(
            "WideBreakpoint",
            typeof(double),
            typeof(ResponsiveBehavior),
            new PropertyMetadata(double.NaN, OnWideBreakpointChanged));

    public static readonly DependencyProperty IsWideProperty =
        DependencyProperty.RegisterAttached(
            "IsWide",
            typeof(bool),
            typeof(ResponsiveBehavior),
            new PropertyMetadata(false));

    public static double GetWideBreakpoint(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (double)obj.GetValue(WideBreakpointProperty);
    }

    public static void SetWideBreakpoint(DependencyObject obj, double value)
    {
        ArgumentNullException.ThrowIfNull(obj);
        obj.SetValue(WideBreakpointProperty, value);
    }

    public static bool GetIsWide(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (bool)obj.GetValue(IsWideProperty);
    }

    public static void SetIsWide(DependencyObject obj, bool value)
    {
        ArgumentNullException.ThrowIfNull(obj);
        obj.SetValue(IsWideProperty, value);
    }

    public static bool EvaluateIsWide(double actualWidth, double breakpoint)
    {
        if (double.IsNaN(actualWidth) || double.IsNaN(breakpoint) || actualWidth < 0)
        {
            return false;
        }

        return actualWidth >= breakpoint;
    }

    private static void OnWideBreakpointChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        element.Loaded -= OnElementLoaded;
        element.SizeChanged -= OnElementSizeChanged;

        if (e.NewValue is double breakpoint && !double.IsNaN(breakpoint))
        {
            element.Loaded += OnElementLoaded;
            element.SizeChanged += OnElementSizeChanged;

            if (element.IsLoaded)
            {
                UpdateIsWide(element);
            }
        }
        else
        {
            SetIsWide(element, false);
        }
    }

    private static void OnElementLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            UpdateIsWide(element);
        }
    }

    private static void OnElementSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            UpdateIsWide(element);
        }
    }

    private static void UpdateIsWide(FrameworkElement element)
    {
        bool isWide = EvaluateIsWide(element.ActualWidth, GetWideBreakpoint(element));
        if (GetIsWide(element) != isWide)
        {
            SetIsWide(element, isWide);
        }
    }
}
