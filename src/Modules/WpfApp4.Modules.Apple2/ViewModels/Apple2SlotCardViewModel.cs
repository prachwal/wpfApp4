using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfApp4.ViewModels;

public enum Apple2CardDetailsKind
{
    LanguageCard,
    ParallelPrinter,
    Silentype,
    SuperSerial,
    EightyColumn,
    MemoryExpansion,
    Clock,
    Z80SoftCard,
    Disk2,
    ProDosHardDisk,
    Saturn128k,
    GrapplerPlus,
    Mouse,
    Uthernet2,
    Mockingboard,
    Joyport,
}

public sealed record Apple2SlotCardOption(string? CardId, string DisplayName, bool IsEnabled = true);

public sealed record Apple2SlotCardPresentation(
    Apple2CardDetailsKind? DetailsKind,
    string CardTitle,
    string Summary,
    string RomStatus,
    string? RomPath,
    bool HasRom,
    ICommand? BrowseRomCommand = null,
    ICommand? ClearRomCommand = null,
    ICommand? BrowseSecondaryRomCommand = null);

public sealed partial class Apple2SlotCardViewModel : ObservableObject
{
    private readonly Func<IReadOnlyList<Apple2SlotCardOption>> _getAvailableCards;
    private readonly Func<string?> _getSelectedCardId;
    private readonly Action<string?> _setSelectedCardId;
    private readonly Func<Apple2SlotCardPresentation> _getPresentation;

    internal Apple2SlotCardViewModel(
        Apple2ViewModel host,
        int slot,
        Func<IReadOnlyList<Apple2SlotCardOption>> getAvailableCards,
        Func<string?> getSelectedCardId,
        Action<string?> setSelectedCardId,
        Func<Apple2SlotCardPresentation> getPresentation)
    {
        Host = host;
        Slot = slot;
        SlotLabel = $"S{slot}";
        _getAvailableCards = getAvailableCards;
        _getSelectedCardId = getSelectedCardId;
        _setSelectedCardId = setSelectedCardId;
        _getPresentation = getPresentation;
    }

    public Apple2ViewModel Host { get; }
    public int Slot { get; }
    public string SlotLabel { get; }

    public string ExpanderAutomationId => $"Apple2Slot_{Slot}_Expander";
    public string SelectorAutomationId => $"Apple2Slot_{Slot}_Selector";
    public string RomStatusAutomationId => $"Apple2Slot_{Slot}_RomStatus";
    public string BrowseRomAutomationId => $"Apple2Slot_{Slot}_BrowseRom";
    public string BrowseSecondaryRomAutomationId => $"Apple2Slot_{Slot}_BrowseSecondaryRom";
    public string ClearRomAutomationId => $"Apple2Slot_{Slot}_ClearRom";

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public IReadOnlyList<Apple2SlotCardOption> AvailableCards => _getAvailableCards();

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
    public Apple2CardDetailsKind? DetailsKind => _getPresentation().DetailsKind;
    public string Title => _getPresentation().CardTitle;
    public string Summary => _getPresentation().Summary;
    public string RomStatus => _getPresentation().RomStatus;
    public string? RomPath => _getPresentation().RomPath;
    public bool HasRomPath => !string.IsNullOrWhiteSpace(RomPath);
    public bool HasRom => _getPresentation().HasRom;
    public ICommand? BrowseRomCommand => _getPresentation().BrowseRomCommand;
    public ICommand? ClearRomCommand => _getPresentation().ClearRomCommand;
    public ICommand? BrowseSecondaryRomCommand => _getPresentation().BrowseSecondaryRomCommand;
    public bool HasRomSelector => BrowseRomCommand is not null;
    public bool HasSecondaryRomSelector => BrowseSecondaryRomCommand is not null;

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
