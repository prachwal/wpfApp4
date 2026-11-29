using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>
/// The serial port panel every machine with RS-232 shows: which device is plugged into the cable, what the computer has
/// sent, and a line to type back when the device is a terminal.
/// </summary>
public sealed partial class SerialPortViewModel : ObservableObject, IEmulatorSerialController, IDisposable
{
    private readonly SerialLink _link;
    private readonly ILocalizationService _localization;
    private readonly Func<bool> _isAvailable;
    private long _shownVersion = -1;

    public SerialPortViewModel(SerialLink link, ILocalizationService localization, Func<bool> isAvailable)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(isAvailable);
        _link = link;
        _localization = localization;
        _isAvailable = isAvailable;
        Devices = BuildDevices();
        localization.LanguageChanged += OnLanguageChanged;
        Refresh();
    }

    public ILocalizationService Loc => _localization;

    /// <summary>False while the current model has no serial port; the panel is hidden then.</summary>
    public bool IsSerialAvailable => _isAvailable();

    /// <summary>The first entry, with an empty id, leaves the port unplugged.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SerialDeviceOption> Devices { get; set; }

    [ObservableProperty]
    public partial string OutputText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string InputText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanType { get; set; }

    public string SelectedDeviceId
    {
        get => _link.AttachedId ?? string.Empty;
        set
        {
            // A combo box reports null while its list is being replaced.
            if (value is not null && value != SelectedDeviceId)
            {
                _ = AttachSerialDevice(value);
            }
        }
    }

    IReadOnlyList<SerialDeviceOption> IEmulatorSerialController.SerialDevices => [.. Devices.Where(device => device.Id.Length > 0)];

    public string? AttachedSerialDevice => _link.AttachedId;

    public string SerialStatus => _link.Status;

    public bool AttachSerialDevice(string? id)
    {
        if (!IsSerialAvailable || !_link.Attach(id))
        {
            return false;
        }

        OnPropertyChanged(nameof(SelectedDeviceId));
        Refresh();
        return true;
    }

    public bool SendSerial(string text) => IsSerialAvailable && !string.IsNullOrEmpty(text) && _link.Send(text);

    public string ReadSerialOutput() => _link.ReadTranscript();

    public void ClearSerialOutput()
    {
        _link.ClearTranscript();
        Refresh();
    }

    /// <summary>Call from the screen's refresh tick; cheap when nothing changed.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(IsSerialAvailable));
        StatusText = _link.Status;
        CanType = _link.AcceptsText;
        if (_link.Version != _shownVersion)
        {
            _shownVersion = _link.Version;
            OutputText = _link.ReadTranscript();
        }
    }

    public void Dispose()
    {
        _localization.LanguageChanged -= OnLanguageChanged;
        _link.Dispose();
    }

    [RelayCommand]
    private void SendLine()
    {
        // Enter on a terminal sends CR.
        if (_link.Send(InputText + "\r"))
        {
            InputText = string.Empty;
        }
    }

    [RelayCommand]
    private void Clear() => ClearSerialOutput();

    private IReadOnlyList<SerialDeviceOption> BuildDevices() =>
    [
        new(string.Empty, _localization.GetString("Serial_None")),
        .. _link.Factories.Select(factory => new SerialDeviceOption(factory.Id, _localization.GetString(factory.NameKey))),
    ];

    private void OnLanguageChanged(object? sender, System.Globalization.CultureInfo culture)
    {
        Devices = BuildDevices();
        OnPropertyChanged(nameof(SelectedDeviceId));
        OnPropertyChanged(nameof(Loc));
    }
}
