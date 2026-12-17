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
}

public sealed partial class Apple2SlotCardViewModel : ObservableObject
{
    private readonly Func<bool> _getAttached;
    private readonly Action<bool>? _setAttached;
    private readonly Func<string> _getTitle;
    private readonly Func<string> _getSummary;
    private readonly Func<bool> _getAvailable;
    private readonly Func<string?> _getUnavailableReason;
    private readonly Func<string> _getRomStatus;
    private readonly Func<string?> _getRomPath;
    private readonly Func<bool> _getHasRom;

    internal Apple2SlotCardViewModel(
        Apple2ViewModel host,
        string cardId,
        int slot,
        Apple2CardDetailsKind detailsKind,
        Func<bool> getAttached,
        Action<bool>? setAttached,
        Func<string> getTitle,
        Func<string> getSummary,
        Func<bool> getAvailable,
        Func<string?> getUnavailableReason,
        Func<string> getRomStatus,
        Func<string?> getRomPath,
        Func<bool> getHasRom,
        ICommand? browseRomCommand = null,
        ICommand? clearRomCommand = null,
        ICommand? browseSecondaryRomCommand = null)
    {
        Host = host;
        CardId = cardId;
        Slot = slot;
        SlotLabel = $"S{slot}";
        DetailsKind = detailsKind;
        _getAttached = getAttached;
        _setAttached = setAttached;
        _getTitle = getTitle;
        _getSummary = getSummary;
        _getAvailable = getAvailable;
        _getUnavailableReason = getUnavailableReason;
        _getRomStatus = getRomStatus;
        _getRomPath = getRomPath;
        _getHasRom = getHasRom;
        BrowseRomCommand = browseRomCommand;
        ClearRomCommand = clearRomCommand;
        BrowseSecondaryRomCommand = browseSecondaryRomCommand;
        HasRomSelector = browseRomCommand is not null;
        HasSecondaryRomSelector = browseSecondaryRomCommand is not null;
        CanToggleAttached = setAttached is not null;
    }

    public Apple2ViewModel Host { get; }
    public string CardId { get; }
    public int Slot { get; }
    public string SlotLabel { get; }
    public Apple2CardDetailsKind DetailsKind { get; }
    public bool HasRomSelector { get; }
    public bool HasSecondaryRomSelector { get; }
    public bool CanToggleAttached { get; }
    public ICommand? BrowseRomCommand { get; }
    public ICommand? ClearRomCommand { get; }
    public ICommand? BrowseSecondaryRomCommand { get; }

    public string ExpanderAutomationId => $"Apple2Card_{CardId}_Expander";
    public string ToggleAutomationId => $"Apple2Card_{CardId}_Toggle";
    public string RomStatusAutomationId => $"Apple2Card_{CardId}_RomStatus";
    public string BrowseRomAutomationId => $"Apple2Card_{CardId}_BrowseRom";
    public string BrowseSecondaryRomAutomationId => $"Apple2Card_{CardId}_BrowseSecondaryRom";
    public string ClearRomAutomationId => $"Apple2Card_{CardId}_ClearRom";

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public bool IsAttached
    {
        get => _getAttached();
        set
        {
            if (_setAttached is null || _getAttached() == value) return;
            _setAttached(value);
            Refresh();
        }
    }

    public string Title => _getTitle();
    public string Summary => _getSummary();
    public bool IsAvailable => _getAvailable();
    public string? UnavailableReason => _getUnavailableReason();
    public bool HasUnavailableReason => !string.IsNullOrWhiteSpace(UnavailableReason);
    public string RomStatus => _getRomStatus();
    public string? RomPath => _getRomPath();
    public bool HasRomPath => !string.IsNullOrWhiteSpace(RomPath);
    public bool HasRom => _getHasRom();

    public void Refresh()
    {
        OnPropertyChanged(nameof(IsAttached));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(UnavailableReason));
        OnPropertyChanged(nameof(HasUnavailableReason));
        OnPropertyChanged(nameof(RomStatus));
        OnPropertyChanged(nameof(RomPath));
        OnPropertyChanged(nameof(HasRomPath));
        OnPropertyChanged(nameof(HasRom));
    }
}
