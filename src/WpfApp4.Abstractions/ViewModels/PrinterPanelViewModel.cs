using System.Globalization;
using System.Threading;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed record PrinterPanelChoice(string Id, string Name)
{
    public override string ToString() => $"{Name} ({Id})";
}

/// <summary>Shared printer selection, status, save, and new-sheet controls for machine views.</summary>
public sealed partial class PrinterPanelViewModel : ObservableObject, IDisposable
{
    private readonly IEmulatorPrinterController _source;
    private readonly ILocalizationService _localization;
    private readonly Func<string?, bool>? _selectPrinter;
    private readonly IReadOnlyList<PrinterPanelChoice> _printerChoices;
    private readonly string _fileNamePrefix;
    private readonly string _titleKey;
    private string _selectedPrinterId;
    private int _refreshQueued;

    public PrinterPanelViewModel(
        IEmulatorPrinterController source,
        ILocalizationService localization,
        IReadOnlyList<PrinterPanelChoice> printerChoices,
        Func<string?, bool>? selectPrinter,
        string automationIdPrefix,
        string fileNamePrefix,
        bool showSelector = true,
        string titleKey = "Emulator_PrinterTitle")
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(printerChoices);
        _source = source;
        _localization = localization;
        _selectPrinter = selectPrinter;
        _printerChoices = printerChoices;
        _fileNamePrefix = fileNamePrefix;
        _titleKey = titleKey;
        ShowSelector = showSelector;
        ComboBoxAutomationId = $"{automationIdPrefix}ComboBox";
        StatusAutomationId = $"{automationIdPrefix}StatusText";
        SaveButtonAutomationId = $"{automationIdPrefix}SaveButton";
        ClearButtonAutomationId = $"{automationIdPrefix}ClearButton";
        _selectedPrinterId = source.PrinterStatus?.ProfileId ?? string.Empty;
        localization.LanguageChanged += OnLanguageChanged;
        if (source is IEmulatorPrinterNotifications notifications)
        {
            notifications.PrinterChanged += OnPrinterChanged;
            _notifications = notifications;
        }
        Refresh();
    }

    private IEmulatorPrinterNotifications? _notifications;

    public ILocalizationService Loc => _localization;

    public bool ShowSelector { get; }

    public bool IsAvailable => PrinterStatus is not null;

    public bool IsCardVisible => IsAvailable || (ShowSelector && _printerChoices.Count > 0);

    public IReadOnlyList<PrinterPanelChoice> PrinterChoices => ShowSelector
        ? [new(string.Empty, _localization.GetString("Emulator_PrinterNone")), .. _printerChoices]
        : _printerChoices;

    public string ComboBoxAutomationId { get; }

    public string StatusAutomationId { get; }

    public string SaveButtonAutomationId { get; }

    public string ClearButtonAutomationId { get; }

    public string PrinterId
    {
        get => _selectedPrinterId;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_selectedPrinterId == value || _selectPrinter is null) return;
            if (!_selectPrinter(value))
            {
                Refresh();
                return;
            }
            _selectedPrinterId = value;
            OnPropertyChanged();
            Refresh();
        }
    }

    public PrinterStatus? PrinterStatus => _source.PrinterStatus;

    public string PrinterName => PrinterStatus?.Name ?? string.Empty;

    public string TitleText => _localization.GetString(_titleKey);

    public string PrinterStatusText
    {
        get
        {
            if (PrinterStatus is not { } status) return string.Empty;
            string text = status.DeviceNumber is { } device
                ? _localization.Format("Emulator_PrinterStatus", device, status.BytesReceived)
                : _localization.Format("Emulator_PrinterStatusGeneric", status.BytesReceived, UnitName(status.CountUnit));
            return text + (status.Overflowed ? _localization.GetString("Emulator_PrinterOverflow") : string.Empty);
        }
    }

    public bool CanSavePrintout => PrinterStatus is { BytesReceived: > 0 };

    public string StatusMessage { get; private set; } = string.Empty;

    [RelayCommand(CanExecute = nameof(CanSavePrintout))]
    private void SavePrintoutAs()
    {
        if (!CanSavePrintout)
        {
            StatusMessage = _localization.GetString("Emulator_PrinterNothing");
            OnPropertyChanged(nameof(StatusMessage));
            return;
        }

        SaveFileDialog dialog = new()
        {
            Title = _localization.GetString("Emulator_PrinterSaveTitle"),
            Filter = "PNG Image (*.png)|*.png",
            DefaultExt = ".png",
            FileName = string.Create(CultureInfo.InvariantCulture, $"{_fileNamePrefix}-printout-{DateTime.Now:yyyyMMdd-HHmmss}.png")
        };

        if (FileDialogs.Show(dialog))
        {
            StatusMessage = _localization.Format("Emulator_PrinterSavedFormat", _source.SavePrintout(dialog.FileName).Count);
            OnPropertyChanged(nameof(StatusMessage));
        }
    }

    [RelayCommand]
    private void NewSheet()
    {
        _source.ClearPrintout();
        Refresh();
    }

    public void Refresh()
    {
        string selectedId = _source.PrinterStatus?.ProfileId ?? string.Empty;
        if (_selectedPrinterId != selectedId)
        {
            _selectedPrinterId = selectedId;
            OnPropertyChanged(nameof(PrinterId));
        }
        OnPropertyChanged(nameof(PrinterStatus));
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(IsCardVisible));
        OnPropertyChanged(nameof(PrinterName));
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(PrinterStatusText));
        OnPropertyChanged(nameof(CanSavePrintout));
        SavePrintoutAsCommand.NotifyCanExecuteChanged();
    }

    public void Dispose()
    {
        _localization.LanguageChanged -= OnLanguageChanged;
        if (_notifications is not null) _notifications.PrinterChanged -= OnPrinterChanged;
    }

    private string UnitName(string unit) => _localization.GetString(unit == "dots" ? "Emulator_PrinterUnitDots" : "Emulator_PrinterUnitBytes");

    private void OnPrinterChanged(object? sender, EventArgs e)
    {
        if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            if (Interlocked.Exchange(ref _refreshQueued, 1) == 0)
            {
                _ = dispatcher.BeginInvoke(() =>
                {
                    Interlocked.Exchange(ref _refreshQueued, 0);
                    Refresh();
                });
            }
            return;
        }
        Refresh();
    }

    private void OnLanguageChanged(object? sender, CultureInfo e)
    {
        OnPropertyChanged(nameof(PrinterChoices));
        OnPropertyChanged(nameof(TitleText));
        Refresh();
    }
}
