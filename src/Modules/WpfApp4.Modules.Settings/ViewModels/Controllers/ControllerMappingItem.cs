using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfApp4.ViewModels.Controllers;

public sealed partial class ControllerMappingItem : ObservableObject
{
    public ControllerMappingItem(string actionKey, string actionLabel, string defaultBinding, bool isAnalogAxis = false)
    {
        ActionKey = actionKey;
        ActionLabel = actionLabel;
        DefaultBinding = defaultBinding;
        IsAnalogAxis = isAnalogAxis;
        BoundInput = defaultBinding;
    }

    public string ActionKey { get; }

    public string ActionLabel { get; }

    public string DefaultBinding { get; }

    public bool IsAnalogAxis { get; }

    [ObservableProperty]
    public partial string BoundInput { get; set; }

    [ObservableProperty]
    public partial bool IsCapturing { get; set; }

    [ObservableProperty]
    public partial bool IsActive { get; set; }
}
