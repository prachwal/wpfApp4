using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace WpfApp4.Views.Machines;

[ContentProperty(nameof(MachineSpecificContent))]
public partial class MachineConfigBaseView : UserControl
{
    public static readonly DependencyProperty MachineSpecificContentProperty = DependencyProperty.Register(
        nameof(MachineSpecificContent),
        typeof(object),
        typeof(MachineConfigBaseView),
        new PropertyMetadata(null));

    public MachineConfigBaseView()
    {
        InitializeComponent();
    }

    public object? MachineSpecificContent
    {
        get => GetValue(MachineSpecificContentProperty);
        set => SetValue(MachineSpecificContentProperty, value);
    }
}
