using System.Windows;

namespace WpfApp4.Behaviors;

/// <summary>
/// Carries the DataContext into places that are not in the visual tree, such as DataGrid column headers. Declare it in
/// a resource dictionary with <c>Data="{Binding}"</c> and bind with <c>Source={StaticResource Proxy}</c>; the Freezable
/// inherits the DataContext of its resource owner, so bindings through <c>Data</c> keep following the view model.
/// </summary>
public sealed class BindingProxy : Freezable
{
    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(object), typeof(BindingProxy), new PropertyMetadata(null));

    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new BindingProxy();
}
