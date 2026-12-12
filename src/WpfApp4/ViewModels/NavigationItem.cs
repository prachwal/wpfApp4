using CommunityToolkit.Mvvm.ComponentModel;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class NavigationItem : ObservableObject
{
    public NavigationItem(string labelKey, string label, string glyph, Type viewModelType, string? moduleId = null)
    {
        ModuleId = moduleId;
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

    /// <summary>Picks the machine badge shown instead of <see cref="Glyph"/>.</summary>
    public string? ModuleId { get; }

    /// <summary>The machine's badge visual, or null for font-icon pages.</summary>
    public object? Badge { get; init; }

    /// <summary>The start page machine this entry opens; null for other pages.</summary>
    public MachineInstance? Machine { get; init; }

    [ObservableProperty]
    public partial string Label { get; set; }
}
