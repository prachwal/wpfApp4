using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfApp4.ViewModels;

public sealed partial class ControllerSlotOption : ObservableObject
{
    public ControllerSlotOption(int slotIndex, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);

        SlotIndex = slotIndex;
        Label = label;
    }

    public int SlotIndex { get; }

    [ObservableProperty]
    public partial string Label { get; set; }
}

public sealed partial class ControllerPortAssignmentRow : ObservableObject
{
    private readonly Action<ControllerPortAssignmentRow> _onChanged;

    internal ControllerPortAssignmentRow(
        int port,
        string portLabel,
        IReadOnlyList<ControllerSlotOption> availableSlots,
        Action<ControllerPortAssignmentRow> onChanged)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(portLabel);
        ArgumentNullException.ThrowIfNull(availableSlots);
        ArgumentNullException.ThrowIfNull(onChanged);

        Port = port;
        PortLabel = portLabel;
        AvailableSlots = availableSlots;
        _onChanged = onChanged;
    }

    public int Port { get; }

    [ObservableProperty]
    public partial string PortLabel { get; set; }

    public IReadOnlyList<ControllerSlotOption> AvailableSlots { get; }

    [ObservableProperty]
    public partial int SelectedSlotIndex { get; set; } = -1;

    partial void OnSelectedSlotIndexChanged(int value) => _onChanged(this);
}
