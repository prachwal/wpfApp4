using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>An entry of a panel list. Its name follows the language; the entry itself stays, so the selection in the combo box survives.</summary>
public sealed partial class SerialChoice(string id, string nameKey, string name) : ObservableObject
{
    public string Id { get; } = id;

    /// <summary>Resource key of the name, looked up again on a language change.</summary>
    public string NameKey { get; } = nameKey;

    [ObservableProperty]
    public partial string Name { get; set; } = name;

    // WpfUiAutomationBridge names items by ToString, and select_item matches the id in brackets.
    public override string ToString() => $"{Name} ({Id})";
}

/// <summary>
/// The serial port panel every machine with RS-232 shows: which device is plugged into the cable, what the computer has
/// sent, and a line to type back when the device is a terminal.
/// </summary>
public sealed partial class SerialPortViewModel : ObservableObject, IEmulatorSerialController, IDisposable
{
    /// <summary>How much of the transcript the panel shows; the whole of it stays readable through the contract.</summary>
    public const int MaxShownOutput = 8 * 1024;

    // Laying the text out again on every 16 ms tick would stall the screen while data is streaming.
    private static readonly TimeSpan OutputInterval = TimeSpan.FromMilliseconds(200);

    private readonly TimeProvider _clock;
    private long _shownAt;
    private readonly SerialLink _link;
    private readonly ILocalizationService _localization;
    private readonly Func<bool> _isAvailable;
    private long _shownVersion = -1;
    private SerialLineSettings? _shownSettings;
    private bool _shownFlow;
    private readonly ISerialInterfaceSelector? _interfaces;
    private readonly IReadOnlyDictionary<string, string>? _interfaceNameKeys;
    private string? _shownInterface;
    private SerialLineSnapshot? _shownLines;
    private (long Framing, long Parity, string Culture) _shownErrors = (-1, -1, string.Empty);
    private bool _shownConsent;

    private ISerialNetworkConsent? AttachedNetworkConsent =>
        _link.AttachedPeripheral<ISerialNetworkConsent>() is { CanCallNetwork: true } network ? network : null;

    /// <param name="interfaceSelector">The machine's choice of serial interface; null when it has none.</param>
    /// <param name="interfaceNameKeys">Resource key of each interface id's name.</param>
    public SerialPortViewModel(
        SerialLink link,
        ILocalizationService localization,
        Func<bool> isAvailable,
        TimeProvider? clock = null,
        ISerialInterfaceSelector? interfaceSelector = null,
        IReadOnlyDictionary<string, string>? interfaceNameKeys = null)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(isAvailable);
        _link = link;
        _localization = localization;
        _isAvailable = isAvailable;
        _clock = clock ?? TimeProvider.System;
        _interfaces = interfaceSelector;
        _interfaceNameKeys = interfaceNameKeys;
        Devices = BuildDevices();
        SerialInterfaces = BuildInterfaces();
        localization.LanguageChanged += OnLanguageChanged;
        Update(now: true);
    }

    public ILocalizationService Loc => _localization;

    /// <summary>False while the current model has no serial port; the panel is hidden then.</summary>
    public bool IsSerialAvailable => _isAvailable();

    /// <summary>The first entry, with an empty id, leaves the port unplugged.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SerialChoice> Devices { get; set; }

    /// <summary>The serial interfaces the machine offers; empty when it has no choice.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SerialChoice> SerialInterfaces { get; set; }

    /// <summary>True when the machine offers a choice of serial interface; the panel shows the choice only then.</summary>
    public bool HasSerialInterfaces => SerialInterfaces.Count > 0;

    [ObservableProperty]
    public partial string OutputText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string InputText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanType { get; set; }

    [ObservableProperty]
    public partial string LinesText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ErrorsText { get; set; } = string.Empty;

    /// <summary>True while a device is plugged in and the machine's port last served the cable with bytes only; false before any frame.</summary>
    [ObservableProperty]
    public partial bool ShowsLegacyNote { get; set; }

    /// <summary>True while the plugged device keeps its bytes in host files; the panel then shows the file rows.</summary>
    [ObservableProperty]
    public partial bool ShowsFileDevice { get; set; }

    [ObservableProperty]
    public partial string FileOutputText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FileInputText { get; set; } = string.Empty;

    /// <summary>Why the last file choice was refused; empty otherwise.</summary>
    [ObservableProperty]
    public partial string FileNoticeText { get; set; } = string.Empty;

    /// <summary>True while the plugged device may call the network; the panel then shows its switch.</summary>
    [ObservableProperty]
    public partial bool ShowsNetworkConsent { get; set; }

    /// <summary>Why the modem did not dial; empty otherwise.</summary>
    [ObservableProperty]
    public partial string NetworkNoticeText { get; set; } = string.Empty;

    /// <summary>The panel's switch. Off until the user turns it on here; nothing else can set it.</summary>
    public bool NetworkConsentAllowed
    {
        get => AttachedNetworkConsent?.NetworkConsent ?? false;
        set
        {
            if (AttachedNetworkConsent is { } network)
            {
                network.SetNetworkConsent(value);
            }

            Update(now: true);
        }
    }

    public IReadOnlyList<int> BaudRates { get; } = SerialLineOptions.BaudRates;

    public IReadOnlyList<string> Formats { get; } = SerialLineOptions.Formats;

    public SerialConfiguration Configuration => new(_link.Settings.Baud, _link.Settings.Format, _link.RtsCtsFlow);

    // The getters read the link, so a change made over MCP shows in the panel on the next refresh.
    public int SelectedBaud
    {
        get => _link.Settings.Baud;
        set => ApplyLine(value, SelectedFormat, UseRtsCts);
    }

    public string SelectedFormat
    {
        get => _link.Settings.Format;
        set => ApplyLine(SelectedBaud, value, UseRtsCts);
    }

    public bool UseRtsCts
    {
        get => _link.RtsCtsFlow;
        set => ApplyLine(SelectedBaud, SelectedFormat, value);
    }

    public long FramingErrors => _link.FramingErrors;

    public long ParityErrors => _link.ParityErrors;

    public bool UsesLineSettings => _link.UsesLineSettings;

    // Read-only for MCP: the setter lives on the panel's switch only.
    bool? IEmulatorSerialController.NetworkConsent => AttachedNetworkConsent?.NetworkConsent;

    public SerialLineSnapshot SerialLines => _link.Lines;

    public string SelectedDeviceId
    {
        get => _link.AttachedId ?? string.Empty;
        set
        {
            // A combo box reports null while its list is being replaced.
            if (value is not null && value != SelectedDeviceId)
            {
                _ = AttachSerialDevice(value);
                OnPropertyChanged(nameof(SelectedDeviceId)); // also after a refusal: the combo box then shows the real value
            }
        }
    }

    IReadOnlyList<SerialDeviceOption> IEmulatorSerialController.SerialDevices =>
        [.. Devices.Where(device => device.Id.Length > 0).Select(device => new SerialDeviceOption(device.Id, device.Name))];

    IReadOnlyList<SerialDeviceOption> IEmulatorSerialController.SerialInterfaces =>
        [.. SerialInterfaces.Select(choice => new SerialDeviceOption(choice.Id, choice.Name))];

    /// <summary>The interface in use; null when the machine has no choice.</summary>
    public string? SerialInterface => _interfaces?.CurrentInterfaceId;

    // The combo box value. Set after every change, so a refused choice shows the interface still in use.
    public string SelectedSerialInterfaceId
    {
        get => SerialInterface ?? string.Empty;
        set
        {
            if (!string.IsNullOrEmpty(value) && value != SerialInterface)
            {
                _ = SelectSerialInterface(value);
            }

            OnPropertyChanged(nameof(SelectedSerialInterfaceId));
        }
    }

    /// <summary>Switches the machine's serial interface, which rebuilds the machine. False for an unknown id or without a choice.</summary>
    public bool SelectSerialInterface(string id)
    {
        bool changed = _interfaces is not null && IsSerialAvailable && _interfaces.SelectInterface(id);
        OnPropertyChanged(nameof(SerialInterface));
        OnPropertyChanged(nameof(SelectedSerialInterfaceId));
        Update(now: true);
        return changed;
    }

    public string? AttachedSerialDevice => _link.AttachedId;

    public string SerialStatus => _link.Status;

    public bool AttachSerialDevice(string? id)
    {
        if (!IsSerialAvailable || !_link.Attach(id))
        {
            return false;
        }

        OnPropertyChanged(nameof(SelectedDeviceId));
        Update(now: true);
        return true;
    }

    /// <summary>Sets the format of the computer's serial chip as the far end sees it. False for values the cable cannot carry.</summary>
    public bool ConfigureSerial(int baud, string format, bool rtsCts)
    {
        if (!IsSerialAvailable || !SerialLineSettings.TryParse(baud, format, out var settings))
        {
            return false;
        }

        _link.Configure(settings, rtsCts);
        return true;
    }

    private void ApplyLine(int baud, string format, bool rtsCts)
    {
        if (!ConfigureSerial(baud, format, rtsCts))
        {
            // Push the values still in use back to the combo boxes.
            OnPropertyChanged(nameof(SelectedBaud));
            OnPropertyChanged(nameof(SelectedFormat));
            OnPropertyChanged(nameof(UseRtsCts));
        }

        Update(now: true);
    }

    public bool SendSerial(string text) => IsSerialAvailable && !string.IsNullOrEmpty(text) && _link.Send(text);

    public string ReadSerialOutput() => _link.ReadTranscript();

    public void ClearSerialOutput()
    {
        _link.ClearTranscript();
        Update(now: true);
    }

    /// <summary>Call from the screen's refresh tick; cheap when nothing changed.</summary>
    public void Refresh() => Update(now: false);

    private void Update(bool now)
    {
        OnPropertyChanged(nameof(IsSerialAvailable));
        StatusText = _link.Status;
        CanType = _link.AcceptsText;

        // Ticks come every 16 ms: the strings are laid out again only when their values, or the language, change.
        SerialLineSnapshot lines = _link.Lines;
        if (lines != _shownLines)
        {
            _shownLines = lines;
            LinesText = FormatLines(lines);
        }

        var errors = (_link.FramingErrors, _link.ParityErrors, _localization.CurrentCulture.Name);
        if (errors != _shownErrors)
        {
            _shownErrors = errors;
            ErrorsText = _localization.Format("Serial_Errors", errors.FramingErrors, errors.ParityErrors);
        }

        ShowsLegacyNote = _link.AttachedId is not null && _link.Route == SerialRoute.Bytes;
        UpdateFileDevice();
        UpdateNetworkConsent();

        // The interface combo box follows the machine, which a cartridge insert can change without a call here.
        if (SerialInterface != _shownInterface)
        {
            _shownInterface = SerialInterface;
            OnPropertyChanged(nameof(SerialInterface));
            OnPropertyChanged(nameof(SelectedSerialInterfaceId));
        }

        // The combo boxes follow the link, which an MCP call may have changed.
        var settings = _link.Settings;
        var flow = _link.RtsCtsFlow;
        if (settings != _shownSettings || flow != _shownFlow)
        {
            _shownSettings = settings;
            _shownFlow = flow;
            OnPropertyChanged(nameof(Configuration));
            OnPropertyChanged(nameof(SelectedBaud));
            OnPropertyChanged(nameof(SelectedFormat));
            OnPropertyChanged(nameof(UseRtsCts));
        }

        if (_link.Version != _shownVersion && (now || _clock.GetElapsedTime(_shownAt) >= OutputInterval))
        {
            _shownVersion = _link.Version;
            _shownAt = _clock.GetTimestamp();
            var transcript = _link.ReadTranscript();
            OutputText = transcript.Length > MaxShownOutput ? transcript[^MaxShownOutput..] : transcript;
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

    [RelayCommand]
    private void ChooseOutputFile()
    {
        if (_link.AttachedPeripheral<ISerialFileDevice>() is not { } file)
        {
            return;
        }

        // Append never truncates, so the overwrite prompt is off: a chosen file keeps its bytes and gets new ones at its end.
        SaveFileDialog dialog = new()
        {
            Title = _localization.GetString("Serial_File_OutputDialogTitle"),
            Filter = "All files (*.*)|*.*",
            OverwritePrompt = false,
        };
        if (FileDialogs.Show(dialog))
        {
            FileNoticeText = RefusalOrEmpty(file.SetOutputPath(dialog.FileName), dialog.FileName);
        }
    }

    [RelayCommand]
    private void StopOutputFile()
    {
        _ = _link.AttachedPeripheral<ISerialFileDevice>()?.SetOutputPath(null);
        FileNoticeText = string.Empty;
    }

    [RelayCommand]
    private void ChooseInputFile()
    {
        if (_link.AttachedPeripheral<ISerialFileDevice>() is not { } file)
        {
            return;
        }

        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("Serial_File_InputDialogTitle"),
            Filter = "All files (*.*)|*.*",
            CheckFileExists = true,
        };
        if (FileDialogs.Show(dialog))
        {
            FileNoticeText = RefusalOrEmpty(file.SetInputPath(dialog.FileName), dialog.FileName);
        }
    }

    [RelayCommand]
    private void StopInputFile()
    {
        _ = _link.AttachedPeripheral<ISerialFileDevice>()?.SetInputPath(null);
        FileNoticeText = string.Empty;
    }

    private void UpdateFileDevice()
    {
        var file = _link.AttachedPeripheral<ISerialFileDevice>();
        ShowsFileDevice = file is not null;
        if (file is null)
        {
            return;
        }

        FileOutputText = file.OutputPath is { } output ? Path.GetFileName(output) : _localization.GetString("Serial_File_None");
        FileInputText = file.InputPath is { } input ? Path.GetFileName(input) : _localization.GetString("Serial_File_None");
    }

    private void UpdateNetworkConsent()
    {
        var network = AttachedNetworkConsent;
        ShowsNetworkConsent = network is not null;
        NetworkNoticeText = network is { DialRefused: true } ? _localization.GetString("Serial_Net_ConsentRequired") : string.Empty;
        bool consent = network?.NetworkConsent ?? false;
        if (consent != _shownConsent)
        {
            _shownConsent = consent;
            OnPropertyChanged(nameof(NetworkConsentAllowed));
        }
    }

    private string RefusalOrEmpty(bool accepted, string path) =>
        accepted ? string.Empty : _localization.Format("Serial_File_Refused", Path.GetFileName(path));

    // Fixed abbreviations, so they are not translated; ● is asserted and ○ is not.
    private static string FormatLines(SerialLineSnapshot lines) =>
        $"DTR{Dot(lines.Dtr)} RTS{Dot(lines.Rts)} CTS{Dot(lines.Cts)} DSR{Dot(lines.Dsr)} DCD{Dot(lines.Dcd)} RI{Dot(lines.Ri)}";

    private static string Dot(bool asserted) => asserted ? "●" : "○";

    private IReadOnlyList<SerialChoice> BuildDevices() =>
    [
        new(string.Empty, "Serial_None", _localization.GetString("Serial_None")),
        .. _link.Factories.Select(factory => new SerialChoice(factory.Id, factory.NameKey, _localization.GetString(factory.NameKey))),
    ];

    private IReadOnlyList<SerialChoice> BuildInterfaces()
    {
        if (_interfaces is null)
        {
            return [];
        }

        return [.. _interfaces.InterfaceIds.Select(id =>
        {
            string nameKey = _interfaceNameKeys?.GetValueOrDefault(id) ?? id;
            return new SerialChoice(id, nameKey, _localization.GetString(nameKey));
        })];
    }

    // The items stay the same objects: WPF drops the selection when a list is replaced, so only the names change.
    private void OnLanguageChanged(object? sender, System.Globalization.CultureInfo culture)
    {
        foreach (SerialChoice choice in Devices.Concat(SerialInterfaces))
        {
            choice.Name = _localization.GetString(choice.NameKey);
        }

        OnPropertyChanged(nameof(SelectedDeviceId));
        OnPropertyChanged(nameof(Loc));
    }
}
