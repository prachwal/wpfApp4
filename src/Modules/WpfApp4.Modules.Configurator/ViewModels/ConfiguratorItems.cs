using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfApp4.Modules.Configurator.ViewModels;

/// <summary>One choice of a combo box: the stored value and what the user reads.</summary>
public sealed record ConfigChoice(string Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A jumper of the selected card; picking an option edits the configuration through the page.</summary>
public sealed partial class ConfigJumperViewModel : ObservableObject
{
    private readonly Action<ConfigJumperViewModel> _changed;

    public ConfigJumperViewModel(string key, string label, IReadOnlyList<ConfigChoice> options, ConfigChoice? selected, Action<ConfigJumperViewModel> changed)
    {
        Key = key;
        Label = label;
        Options = options;
        _selected = selected;
        _changed = changed;
    }

    public string Key { get; }

    public string Label { get; }

    public IReadOnlyList<ConfigChoice> Options { get; }

    [ObservableProperty]
    private ConfigChoice? _selected;

    partial void OnSelectedChanged(ConfigChoice? value)
    {
        if (value is not null)
        {
            _changed(this);
        }
    }
}

/// <summary>A board parameter (cpu, bios ...); same behaviour as a jumper.</summary>
public sealed partial class ConfigParameterViewModel : ObservableObject
{
    private readonly Action<ConfigParameterViewModel> _changed;

    public ConfigParameterViewModel(string key, string label, IReadOnlyList<ConfigChoice> options, ConfigChoice? selected, Action<ConfigParameterViewModel> changed)
    {
        Key = key;
        Label = label;
        Options = options;
        _selected = selected;
        _changed = changed;
    }

    public string Key { get; }

    public string Label { get; }

    public IReadOnlyList<ConfigChoice> Options { get; }

    [ObservableProperty]
    private ConfigChoice? _selected;

    partial void OnSelectedChanged(ConfigChoice? value)
    {
        if (value is not null)
        {
            _changed(this);
        }
    }
}

/// <summary>A connector of the selected card with the devices it takes; the first choice (empty value) means "nothing connected".</summary>
public sealed partial class ConfigConnectorViewModel : ObservableObject
{
    private readonly Action<ConfigConnectorViewModel> _changed;

    public ConfigConnectorViewModel(string id, string label, IReadOnlyList<ConfigChoice> devices, ConfigChoice? selected, Action<ConfigConnectorViewModel> changed)
    {
        Id = id;
        Label = label;
        Devices = devices;
        _selected = selected;
        _changed = changed;
    }

    public string Id { get; }

    public string Label { get; }

    public IReadOnlyList<ConfigChoice> Devices { get; }

    [ObservableProperty]
    private ConfigChoice? _selected;

    partial void OnSelectedChanged(ConfigChoice? value)
    {
        if (value is not null)
        {
            _changed(this);
        }
    }
}

/// <summary>A slot of the board (or a part built into it) with the card in it.</summary>
public sealed partial class ConfigSlotRowViewModel : ObservableObject
{
    private readonly Action<ConfigSlotRowViewModel> _remove;

    public ConfigSlotRowViewModel(string? slotId, string slotText, string busText, string? cardId, string cardName, string description, string resourcesText,
        bool canRemove, IReadOnlyList<ConfigJumperViewModel> jumpers, IReadOnlyList<ConfigConnectorViewModel> connectors, Action<ConfigSlotRowViewModel> remove)
    {
        SlotId = slotId;
        SlotText = slotText;
        BusText = busText;
        CardId = cardId;
        CardName = cardName;
        Description = description;
        ResourcesText = resourcesText;
        CanRemove = canRemove;
        Jumpers = jumpers;
        Connectors = connectors;
        _remove = remove;
    }

    public string? SlotId { get; }

    public string SlotText { get; }

    public string BusText { get; }

    /// <summary>Null for an empty slot.</summary>
    public string? CardId { get; }

    public string CardName { get; }

    public string Description { get; }

    public string ResourcesText { get; }

    public bool IsEmpty => CardId is null;

    public bool CanRemove { get; }

    public IReadOnlyList<ConfigJumperViewModel> Jumpers { get; }

    public IReadOnlyList<ConfigConnectorViewModel> Connectors { get; }

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove() => _remove(this);
}

/// <summary>A card that can be put on the board; <see cref="AvailabilityText"/> says why it cannot be put there now (empty when it can).</summary>
public sealed record ConfigPaletteItem(string CardId, string Name, string Description, string Category, string AvailabilityText);

/// <summary>An issue of the validator in the user's language.</summary>
public sealed record ConfigIssueItem(bool IsError, string SeverityText, string Text, string? SlotId, string? ComponentId);

/// <summary>A preset or saved profile of the library.</summary>
public sealed record ConfigProfileItem(string Id, string Name, string BoardName, bool BuiltIn)
{
    public string Display => $"{Name} ({BoardName})";
}
