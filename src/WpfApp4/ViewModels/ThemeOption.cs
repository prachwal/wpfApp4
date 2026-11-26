using CommunityToolkit.Mvvm.ComponentModel;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class ThemeOption : ObservableObject
{
    public ThemeOption(AppTheme value, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);

        Value = value;
        Label = label;
    }

    public AppTheme Value { get; }

    [ObservableProperty]
    public partial string Label { get; set; }
}
