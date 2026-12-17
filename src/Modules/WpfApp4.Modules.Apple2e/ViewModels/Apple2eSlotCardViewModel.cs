using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfApp4.ViewModels;

public enum Apple2eCardDetailsKind
{
    ParallelPrinter,
    Silentype,
    SuperSerial,
    MemoryExpansion,
    Clock,
    Z80SoftCard,
    Disk2,
    ProDosHardDisk,
    GrapplerPlus,
    Mouse,
    Uthernet2,
    Mockingboard,
    Joyport,
}

public sealed record Apple2eSlotCardOption(string? CardId, string DisplayName, bool IsEnabled = true);

public sealed record Apple2eSlotCardPresentation(
    Apple2eCardDetailsKind? DetailsKind,
    string CardTitle,
    string Summary,
    string RomStatus,
    string? RomPath,
    bool HasRom,
    ICommand? BrowseRomCommand = null,
    ICommand? ClearRomCommand = null,
    ICommand? BrowseSecondaryRomCommand = null);

public sealed partial class Apple2eSlotCardViewModel : ObservableObject
{
    private readonly Func<IReadOnlyList<Apple2eSlotCardOption>> _getAvailableCards;
    private readonly Func<string?> _getSelectedCardId;
    private readonly Action<string?> _setSelectedCardId;
    private readonly Func<Apple2eSlotCardPresentation> _getPresentation;

    internal Apple2eSlotCardViewModel(
        Apple2eViewModel host,
        int slot,
        Func<IReadOnlyList<Apple2eSlotCardOption>> getAvailableCards,
        Func<string?> getSelectedCardId,
        Action<string?> setSelectedCardId,
        Func<Apple2eSlotCardPresentation> getPresentation)
    {
        Host = host;
        Slot = slot;
        SlotLabel = $"S{slot}";
        _getAvailableCards = getAvailableCards;
        _getSelectedCardId = getSelectedCardId;
        _setSelectedCardId = setSelectedCardId;
        _getPresentation = getPresentation;
    }

    public Apple2eViewModel Host { get; }
    public int Slot { get; }
    public string SlotLabel { get; }

    public string ExpanderAutomationId => $"Apple2eSlot_{Slot}_Expander";
    public string SelectorAutomationId => $"Apple2eSlot_{Slot}_Selector";
    public string RomStatusAutomationId => $"Apple2eSlot_{Slot}_RomStatus";
    public string BrowseRomAutomationId => $"Apple2eSlot_{Slot}_BrowseRom";
    public string BrowseSecondaryRomAutomationId => $"Apple2eSlot_{Slot}_BrowseSecondaryRom";
    public string ClearRomAutomationId => $"Apple2eSlot_{Slot}_ClearRom";

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public IReadOnlyList<Apple2eSlotCardOption> AvailableCards => _getAvailableCards();

    public string? SelectedCardId
    {
        get => _getSelectedCardId();
        set
        {
            if (string.Equals(_getSelectedCardId(), value, StringComparison.OrdinalIgnoreCase)) return;
            _setSelectedCardId(value);
        }
    }

    public bool HasCard => SelectedCardId is not null;
    public bool IsEmpty => SelectedCardId is null;
    public Apple2eCardDetailsKind? DetailsKind => _getPresentation().DetailsKind;
    public string Title => _getPresentation().CardTitle;
    public string Summary => _getPresentation().Summary;
    public string RomStatus => _getPresentation().RomStatus;
    public string? RomPath => _getPresentation().RomPath;
    public bool HasRomPath => !string.IsNullOrWhiteSpace(RomPath);
    public bool HasRom => _getPresentation().HasRom;
    public ICommand? BrowseRomCommand => _getPresentation().BrowseRomCommand;
    public ICommand? ClearRomCommand => _getPresentation().ClearRomCommand;
    public ICommand? BrowseSecondaryRomCommand => _getPresentation().BrowseSecondaryRomCommand;
    public bool HasRomSelector => HasCard && BrowseRomCommand is not null;
    public bool HasSecondaryRomSelector => HasRomSelector && BrowseSecondaryRomCommand is not null;

    public void Refresh()
    {
        OnPropertyChanged(nameof(AvailableCards));
        OnPropertyChanged(nameof(SelectedCardId));
        OnPropertyChanged(nameof(HasCard));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(DetailsKind));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(RomStatus));
        OnPropertyChanged(nameof(RomPath));
        OnPropertyChanged(nameof(HasRomPath));
        OnPropertyChanged(nameof(HasRom));
        OnPropertyChanged(nameof(BrowseRomCommand));
        OnPropertyChanged(nameof(ClearRomCommand));
        OnPropertyChanged(nameof(BrowseSecondaryRomCommand));
        OnPropertyChanged(nameof(HasRomSelector));
        OnPropertyChanged(nameof(HasSecondaryRomSelector));
    }
}
