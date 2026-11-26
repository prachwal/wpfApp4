using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfApp4.ViewModels;

public sealed partial class NavigationItem : ObservableObject
{
    public NavigationItem(string labelKey, string label, string glyph, Type viewModelType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(labelKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentException.ThrowIfNullOrWhiteSpace(glyph);
        ArgumentNullException.ThrowIfNull(viewModelType);

        LabelKey = labelKey;
        Label = label;
        Glyph = glyph;
        ViewModelType = viewModelType;
    }

    public string LabelKey { get; }

    public string Glyph { get; }

    public Type ViewModelType { get; }

    [ObservableProperty]
    public partial string Label { get; set; }
}
