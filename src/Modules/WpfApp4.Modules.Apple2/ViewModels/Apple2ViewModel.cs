using System.Globalization;
using System.IO;
using Microsoft.Win32;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Modules.Apple2;
using WpfApp4.Modules.Apple2.Services;
using WpfApp4.Services;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.ViewModels;

public sealed partial class Apple2ViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorCopyExpansions, IEmulatorJoystickController,
    IEmulatorFirmwareController, IEmulatorDiskFirmwareController, IEmulatorDiskDrives,
    IEmulatorPrinterController, IEmulatorPrinterNotifications, IPrinterExpansionHost, IEmulatorSerialHost,
    IEmulatorCardFirmwareController, IEmulatorHardDiskController, IEmulatorPortsController
{
    private readonly Apple2EmulatorSession _session;
    private readonly ExpansionSet<Apple2ViewModel> _expansions;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly IGamepadInputService? _gamepad;
    private JoystickButtons _remoteJoystick;
    private string? _tapePath;
    private readonly string _copyKey;
    private readonly PrintoutPreviewViewModel _printout;
    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("game-io", "Game I/O", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "16-pin DIP / DE-9 Analog Paddle & Joystick"),
        new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "2x 3.5mm IN/OUT Tape Interface"),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "RCA Composite Video + Built-in Speaker")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("disk2", "Disk II", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "5.25\" Disk II Drive Controller"),
        new("slots", "Expansion Slots 1–7", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "7x 50-pin Apple II Peripheral Slots")
    ];

    internal static IReadOnlyList<PrinterPanelChoice> PrinterExpansionChoices =>
        [new("fx80", "Epson FX-80")];

    public event EventHandler? PrinterChanged;

    public Apple2ViewModel(Apple2EmulatorSession session, IUserSettingsService settings,
        ILocalizationService localization, IWindowFullscreenService? fullscreenService = null,
        IGamepadInputService? gamepad = null, MachineCopy? machineCopy = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null)
        : base(session, settings, localization, "apple2", "Nav_Apple2", "E000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _gamepad = gamepad;
        _copyKey = machineCopy is { Number: > 1 } copy ? $"apple2-{copy.Number}" : "apple2";
        MachineFirmwareSetting firmware = settings.Current.MachineFirmwares.GetValueOrDefault(_copyKey) ?? new();
        _ = session.ConfigureFirmware(firmware);
        (string? disk2P5, string? disk2P6) = ResolveDisk2Paths(firmware);
        _ = session.ConfigureDisk2Firmware(disk2P5, disk2P6);
        byte[]? serialRom = ResolveCardRomPath(firmware.SuperSerialRomPath, Apple2EmulatorSession.DefaultSuperSerialRomFileName) is { } path
            && Apple2FirmwareLoader.TryReadSuperSerialRom(path, out byte[] loadedRom) ? loadedRom : null;
        _ = session.ConfigureSuperSerialRom(serialRom);
        byte[]? silentypeRom = firmware.SilentypeRomPath is { Length: > 0 } silentypePath
            && Apple2FirmwareLoader.TryReadSilentypeRom(silentypePath, out byte[] loadedSilentypeRom) ? loadedSilentypeRom : null;
        _ = session.ConfigureSilentypeRom(silentypeRom);
        byte[]? parallelPrinterRom = ResolveCardRomPath(firmware.ParallelPrinterRomPath, Apple2EmulatorSession.DefaultParallelPrinterRomFileName) is { } parallelPath
            && Apple2FirmwareLoader.TryReadParallelPrinterRom(parallelPath, out byte[] loadedParallelRom) ? loadedParallelRom : null;
        _ = session.ConfigureParallelPrinterRom(parallelPrinterRom);
        byte[]? memoryExpansionRom = ResolveCardRomPath(firmware.MemoryExpansionRomPath, Apple2EmulatorSession.DefaultMemoryExpansionRomFileName) is { } memPath
            && Apple2FirmwareLoader.TryReadMemoryExpansionRom(memPath, out byte[] loadedMemRom) ? loadedMemRom : null;
        _ = session.ConfigureMemoryExpansionRom(memoryExpansionRom);
        byte[]? clockRom = ResolveCardRomPath(firmware.ClockRomPath, Apple2EmulatorSession.DefaultClockRomFileName) is { } clockPath
            && Apple2FirmwareLoader.TryReadClockRom(clockPath, out byte[] loadedClockRom) ? loadedClockRom : null;
        _ = session.ConfigureClockRom(clockRom);
        byte[]? eightyColRom = ResolveCardRomPath(firmware.EightyColumnRomPath, Apple2EmulatorSession.DefaultEightyColumnRomFileName) is { } eightyPath
            && Apple2FirmwareLoader.TryReadEightyColumnRom(eightyPath, out byte[] loadedEightyRom) ? loadedEightyRom : null;
        _ = session.ConfigureEightyColumnRom(eightyColRom);
        byte[]? grapplerRom = ResolveCardRomPath(firmware.GrapplerPlusRomPath, Apple2EmulatorSession.DefaultGrapplerPlusRomFileName) is { } grapplerPath
            && Apple2FirmwareLoader.TryReadGrapplerPlusRom(grapplerPath, out byte[] loadedGrapplerRom) ? loadedGrapplerRom : null;
        _ = session.ConfigureGrapplerPlusRom(grapplerRom);
        byte[]? mouseRom = firmware.MouseRomPath is { Length: > 0 } mousePath
            && Apple2FirmwareLoader.TryReadMouseRom(mousePath, out byte[] loadedMouseRom) ? loadedMouseRom : null;
        _ = session.ConfigureMouseRom(mouseRom);
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localization, () => _session.HasSuperSerialCard);
        _audioPlayer = new WinMmPcmPlayer(session.ReadSamples, session.SampleRate, "Apple2-Audio");
        _printout = new PrintoutPreviewViewModel(this, localization);
        SlotPrinterPanel = new PrinterPanelViewModel(this, localization, PrinterExpansionChoices,
            SetPrinterPanelSelection, "Apple2Printer", "Apple2", titleKey: "Emulator_PrinterCentronicsTitle");
        _session.PrinterChanged += OnSessionPrinterChanged;
        settings.SettingsChanged += OnSettingsChanged;
        _audioPlayer.UpdateSettings(settings.Current.AudioDeviceId, settings.Current.AudioVolumePercent, settings.Current.AudioMuted);
        _expansions = new ExpansionSet<Apple2ViewModel>(this, Apple2Expansions.All, localization,
            () => OnPropertyChanged(nameof(Expansions)), session.Reset);
        SlotCards = BuildSlotCards();
    }

    public IReadOnlyList<Apple2SlotCardViewModel> SlotCards { get; }

    internal Apple2EmulatorSession Session => _session;
    protected override IMachineDebugSession? DebugSession => _session;
    public override string StateFileExtension => ".apple2state";
    public override string InputLabel => Loc.GetString("Apple2_InputLabel");
    public override PrintoutPreviewViewModel Printout => _printout;
    public override PrinterPanelViewModel? PrinterPanel => null;
    public PrinterPanelViewModel SlotPrinterPanel { get; }
    public PrinterStatus? PrinterStatus => _session.PrinterStatus;
    public byte[] RawPrintout() => _session.RawPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();
    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);
    public void ClearPrintout() => _session.ClearPrintout();

    [ObservableProperty]
    public partial string TapeStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasTape { get; set; }

    [ObservableProperty]
    public partial bool IsTapeMoving { get; set; }
    public IReadOnlyList<EmulatorExpansion> Expansions => _expansions.Expansions;
    public IReadOnlyList<string> CopyExpansionIds => _expansions.CopyExpansionIds;
    public IReadOnlyList<EmulatorCardFirmwareStatus> CardFirmwareStatus
    {
        get
        {
            MachineFirmwareSetting firmware = FirmwareSetting;
            string? serialPath = ResolveCardRomPath(firmware.SuperSerialRomPath, Apple2EmulatorSession.DefaultSuperSerialRomFileName);
            string? silentypePath = firmware.SilentypeRomPath is { Length: > 0 } sp ? sp : null;
            string? parallelPath = ResolveCardRomPath(firmware.ParallelPrinterRomPath, Apple2EmulatorSession.DefaultParallelPrinterRomFileName);
            string? memPath = ResolveCardRomPath(firmware.MemoryExpansionRomPath, Apple2EmulatorSession.DefaultMemoryExpansionRomFileName);
            string? clockPath = ResolveCardRomPath(firmware.ClockRomPath, Apple2EmulatorSession.DefaultClockRomFileName);
            string? eightyPath = ResolveCardRomPath(firmware.EightyColumnRomPath, Apple2EmulatorSession.DefaultEightyColumnRomFileName);
            string? grapplerPath = ResolveCardRomPath(firmware.GrapplerPlusRomPath, Apple2EmulatorSession.DefaultGrapplerPlusRomFileName);
            string? mousePath = firmware.MouseRomPath is { Length: > 0 } mp ? mp : null;
            return
            [
                DescribeCardFirmware("super-serial", Loc.GetString("Apple2_SuperSerialCardName"), Apple2SuperSerialCard.Slot,
                    serialPath, Apple2SuperSerialCard.RomLength,
                    serialPath is not null && Apple2FirmwareLoader.TryReadSuperSerialRom(serialPath, out _)),
                DescribeCardFirmware("silentype", Loc.GetString("Apple2_SilentypeCardName"), Apple2SilentypeCard.Slot,
                    silentypePath, Apple2SilentypeCard.RomLength,
                    silentypePath is not null && Apple2FirmwareLoader.TryReadSilentypeRom(silentypePath, out _)),
                DescribeCardFirmware("parallel-printer", Loc.GetString("Apple2_ParallelPrinterCardName"), 1,
                    parallelPath, Apple2ParallelPrinterCard.RomLength,
                    parallelPath is not null && Apple2FirmwareLoader.TryReadParallelPrinterRom(parallelPath, out _)),
                DescribeCardFirmware("memory-slinky", Loc.GetString("Apple2_MemoryExpansionCardName"), Apple2MemoryExpansionCard.Slot,
                    memPath, Apple2MemoryExpansionCard.RomLength,
                    memPath is not null && Apple2FirmwareLoader.TryReadMemoryExpansionRom(memPath, out _)),
                DescribeCardFirmware("thunderclock", Loc.GetString("Apple2_ClockCardName"), Apple2ClockCard.Slot,
                    clockPath, Apple2ClockCard.RomLength,
                    clockPath is not null && Apple2FirmwareLoader.TryReadClockRom(clockPath, out _)),
                DescribeCardFirmware("eighty-column", Loc.GetString("Apple2_EightyColumnCardName"), Apple2EightyColumnCard.Slot,
                    eightyPath, Apple2EightyColumnCard.RomLength,
                    eightyPath is not null && Apple2FirmwareLoader.TryReadEightyColumnRom(eightyPath, out _)),
                DescribeCardFirmware("grappler-plus", Loc.GetString("Apple2_GrapplerPlusCardName"), Apple2GrapplerPlusCard.Slot,
                    grapplerPath, Apple2GrapplerPlusCard.RomLength4K,
                    grapplerPath is not null && Apple2FirmwareLoader.TryReadGrapplerPlusRom(grapplerPath, out _)),
                DescribeCardFirmware("mouse", Loc.GetString("Apple2_MouseCardName"), Apple2MouseCard.Slot,
                    mousePath, Apple2MouseCard.RomLength,
                    mousePath is not null && Apple2FirmwareLoader.TryReadMouseRom(mousePath, out _)),
            ];
        }
    }
    public EmulatorFirmwareStatus FirmwareStatus
    {
        get
        {
            EmulatorFirmwareStatus status = _session.FirmwareStatus;
            string main = status.MainFirmware switch
            {
                "Diagnostic firmware" => Loc.GetString("Apple2_FirmwareDiagnosticActive"),
                "Diagnostic firmware fallback" => Loc.GetString("Apple2_FirmwareDiagnosticFallback"),
                "Local ROM" => Loc.GetString("Apple2_FirmwareLocalDefault"),
                "Imported pages E000–F800" => Loc.GetString("Apple2_FirmwarePagesActive"),
                _ => status.MainFirmware
            };
            string extension = status.ExtensionFirmware == "Disabled"
                ? Loc.GetString("Apple2_FirmwareAidDisabled")
                : status.ExtensionFirmware;
            string? error = status.Error switch
            {
                "The selected main ROM is missing or is not 8 KiB." => Loc.GetString("Apple2_FirmwareMainSizeError"),
                "The selected Programmer's Aid ROM is missing or is not 2 KiB." => Loc.GetString("Apple2_FirmwareAidSizeError"),
                { } message when message.StartsWith("ROM page ", StringComparison.Ordinal) => Loc.GetString("Apple2_FirmwarePageSizeError"),
                _ => status.Error
            };
            return status with { MainFirmware = main, ExtensionFirmware = extension, Error = error };
        }
    }
    public EmulatorDiskFirmwareStatus DiskFirmwareStatus => new(_session.Disk2FirmwareStatus.P5Name,
        _session.Disk2FirmwareStatus.P6Name, _session.Disk2FirmwareStatus.Error, _session.Disk2FirmwareStatus.Installed);
    public Apple2Disk2FirmwareStatus Disk2FirmwareStatus => _session.Disk2FirmwareStatus;
    public string Disk2StatusText
    {
        get
        {
            Apple2Disk2FirmwareStatus status = Disk2FirmwareStatus;
            if (status.Error is not null)
            {
                return status.Error switch
                {
                    "Both Disk II PROM files are required." => Loc.GetString("Apple2_Disk2PromPairRequired"),
                    "The selected files are not recognized 256-byte Disk II PROMs." => Loc.GetString("Apple2_Disk2PromSizeError"),
                    "The selected files are not a matching 13-sector or 16-sector Disk II P5/P6 PROM pair." => Loc.GetString("Apple2_Disk2PromPairError"),
                    _ => status.Error
                };
            }
            return status.Installed
                ? Loc.Format("Apple2_Disk2FirmwareActive", status.P5Name ?? string.Empty, status.P6Name ?? string.Empty)
                : Loc.GetString("Apple2_Disk2FirmwareDisabled");
        }
    }
    public bool HasLanguageCard
    {
        get => _session.HasLanguageCard;
        set
        {
            if (SetExpansionAttached(Apple2Expansions.LanguageCardId, value)) OnPropertyChanged();
        }
    }

    public bool SetExpansionAttached(string id, bool attached)
    {
        bool changed = _expansions.SetAttached(id, attached);
        if (changed) OnPropertyChanged(nameof(HasLanguageCard));
        if (changed) NotifyPrinterProperties();
        if (changed) Serial.Refresh();
        OnMachineTick();
        return changed;
    }

    bool IPrinterExpansionHost.SetPrinter(string profileId, bool attached) => attached
        ? _session.SetPrinter(profileId)
        : PrinterStatus?.ProfileId != profileId || _session.SetPrinter(null);

    private bool SetPrinterPanelSelection(string? profileId)
    {
        bool success = string.IsNullOrEmpty(profileId)
            ? PrinterStatus is null || _session.SetPrinter(null)
            : _session.SetPrinter(profileId);
        NotifyPrinterProperties();
        return success;
    }

    private void NotifyPrinterProperties()
    {
        OnPropertyChanged(nameof(PrinterStatus));
        OnPropertyChanged(nameof(Expansions));
        SlotPrinterPanel.Refresh();
        RefreshSlotCards();
    }

    private void OnSessionPrinterChanged(object? sender, EventArgs e)
    {
        PrinterChanged?.Invoke(this, EventArgs.Empty);
        DispatchUi(NotifyPrinterProperties);
    }

    public async Task<bool> SelectSuperSerialFirmwareAsync(string? filePath)
    {
        byte[]? rom = null;
        if (filePath is not null)
        {
            if (!Apple2FirmwareLoader.TryReadSuperSerialRom(filePath, out byte[] loadedRom)) return false;
            rom = loadedRom;
        }
        if (!_session.ConfigureSuperSerialRom(rom)) return false;
        MachineFirmwareSetting next = FirmwareSetting with { SuperSerialRomPath = filePath ?? string.Empty };
        await _settings.UpdateAsync(current =>
        {
            Dictionary<string, MachineFirmwareSetting> firmwares = new(current.MachineFirmwares, StringComparer.OrdinalIgnoreCase)
            {
                [_copyKey] = next
            };
            return current with { MachineFirmwares = firmwares };
        }).ConfigureAwait(true);
        StatusMessage = filePath is null ? Loc.GetString("Apple2_SuperSerialRomDisabled") : Loc.GetString("Apple2_SuperSerialRomLoaded");
        OnPropertyChanged(nameof(CardFirmwareStatus));
        OnMachineTick();
        return true;
    }

    [RelayCommand]
    private async Task BrowseSuperSerialFirmwareAsync()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_RomFilter") };
        if (FileDialogs.Show(dialog)) _ = await SelectSuperSerialFirmwareAsync(dialog.FileName);
    }

    [RelayCommand]
    private async Task ClearSuperSerialFirmwareAsync() => _ = await SelectSuperSerialFirmwareAsync(null);

    public async Task<bool> SelectSilentypeFirmwareAsync(string? filePath)
    {
        byte[]? rom = null;
        if (filePath is not null)
        {
            if (!Apple2FirmwareLoader.TryReadSilentypeRom(filePath, out byte[] loadedRom)) return false;
            rom = loadedRom;
        }
        if (!_session.ConfigureSilentypeRom(rom)) return false;
        MachineFirmwareSetting next = FirmwareSetting with { SilentypeRomPath = filePath ?? string.Empty };
        await _settings.UpdateAsync(current =>
        {
            Dictionary<string, MachineFirmwareSetting> firmwares = new(current.MachineFirmwares, StringComparer.OrdinalIgnoreCase)
            {
                [_copyKey] = next
            };
            return current with { MachineFirmwares = firmwares };
        }).ConfigureAwait(true);
        StatusMessage = filePath is null ? Loc.GetString("Apple2_SilentypeRomDisabled") : Loc.GetString("Apple2_SilentypeRomLoaded");
        OnPropertyChanged(nameof(Expansions));
        OnPropertyChanged(nameof(CardFirmwareStatus));
        OnMachineTick();
        return true;
    }

    [RelayCommand]
    private async Task BrowseSilentypeFirmwareAsync()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_RomFilter") };
        if (FileDialogs.Show(dialog)) _ = await SelectSilentypeFirmwareAsync(dialog.FileName);
    }

    [RelayCommand]
    private async Task ClearSilentypeFirmwareAsync() => _ = await SelectSilentypeFirmwareAsync(null);

    public async Task<bool> SelectParallelPrinterFirmwareAsync(string? filePath)
    {
        byte[]? rom = null;
        if (filePath is not null)
        {
            if (!Apple2FirmwareLoader.TryReadParallelPrinterRom(filePath, out byte[] loadedRom)) return false;
            rom = loadedRom;
        }
        if (!_session.ConfigureParallelPrinterRom(rom)) return false;
        MachineFirmwareSetting next = FirmwareSetting with { ParallelPrinterRomPath = filePath ?? string.Empty };
        await _settings.UpdateAsync(current =>
        {
            Dictionary<string, MachineFirmwareSetting> firmwares = new(current.MachineFirmwares, StringComparer.OrdinalIgnoreCase)
            {
                [_copyKey] = next
            };
            return current with { MachineFirmwares = firmwares };
        }).ConfigureAwait(true);
        StatusMessage = filePath is null ? Loc.GetString("Apple2_ParallelPrinterRomDisabled") : Loc.GetString("Apple2_ParallelPrinterRomLoaded");
        OnPropertyChanged(nameof(CardFirmwareStatus));
        OnMachineTick();
        return true;
    }

    [RelayCommand]
    private async Task BrowseParallelPrinterFirmwareAsync()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_RomFilter") };
        if (FileDialogs.Show(dialog)) _ = await SelectParallelPrinterFirmwareAsync(dialog.FileName);
    }

    [RelayCommand]
    private async Task ClearParallelPrinterFirmwareAsync() => _ = await SelectParallelPrinterFirmwareAsync(null);

    public async Task<bool> SelectMemoryExpansionFirmwareAsync(string? filePath)
    {
        byte[]? rom = null;
        if (filePath is not null)
        {
            if (!Apple2FirmwareLoader.TryReadMemoryExpansionRom(filePath, out byte[] loadedRom)) return false;
            rom = loadedRom;
        }
        if (!_session.ConfigureMemoryExpansionRom(rom)) return false;
        MachineFirmwareSetting next = FirmwareSetting with { MemoryExpansionRomPath = filePath ?? string.Empty };
        await _settings.UpdateAsync(current =>
        {
            Dictionary<string, MachineFirmwareSetting> firmwares = new(current.MachineFirmwares, StringComparer.OrdinalIgnoreCase)
            {
                [_copyKey] = next
            };
            return current with { MachineFirmwares = firmwares };
        }).ConfigureAwait(true);
        StatusMessage = filePath is null ? Loc.GetString("Apple2_MemoryExpansionRomDisabled") : Loc.GetString("Apple2_MemoryExpansionRomLoaded");
        OnPropertyChanged(nameof(CardFirmwareStatus));
        OnMachineTick();
        return true;
    }

    [RelayCommand]
    private async Task BrowseMemoryExpansionFirmwareAsync()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_RomFilter") };
        if (FileDialogs.Show(dialog)) _ = await SelectMemoryExpansionFirmwareAsync(dialog.FileName);
    }

    [RelayCommand]
    private async Task ClearMemoryExpansionFirmwareAsync() => _ = await SelectMemoryExpansionFirmwareAsync(null);

    public async Task<bool> SelectClockFirmwareAsync(string? filePath)
    {
        byte[]? rom = null;
        if (filePath is not null)
        {
            if (!Apple2FirmwareLoader.TryReadClockRom(filePath, out byte[] loadedRom)) return false;
            rom = loadedRom;
        }
        if (!_session.ConfigureClockRom(rom)) return false;
        MachineFirmwareSetting next = FirmwareSetting with { ClockRomPath = filePath ?? string.Empty };
        await _settings.UpdateAsync(current =>
        {
            Dictionary<string, MachineFirmwareSetting> firmwares = new(current.MachineFirmwares, StringComparer.OrdinalIgnoreCase)
            {
                [_copyKey] = next
            };
            return current with { MachineFirmwares = firmwares };
        }).ConfigureAwait(true);
        StatusMessage = filePath is null ? Loc.GetString("Apple2_ClockRomDisabled") : Loc.GetString("Apple2_ClockRomLoaded");
        OnPropertyChanged(nameof(CardFirmwareStatus));
        OnMachineTick();
        return true;
    }

    [RelayCommand]
    private async Task BrowseClockFirmwareAsync()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_RomFilter") };
        if (FileDialogs.Show(dialog)) _ = await SelectClockFirmwareAsync(dialog.FileName);
    }

    [RelayCommand]
    private async Task ClearClockFirmwareAsync() => _ = await SelectClockFirmwareAsync(null);

    public async Task<bool> SelectEightyColumnFirmwareAsync(string? filePath)
    {
        byte[]? rom = null;
        if (filePath is not null)
        {
            if (!Apple2FirmwareLoader.TryReadEightyColumnRom(filePath, out byte[] loadedRom)) return false;
            rom = loadedRom;
        }
        if (!_session.ConfigureEightyColumnRom(rom)) return false;
        MachineFirmwareSetting next = FirmwareSetting with { EightyColumnRomPath = filePath ?? string.Empty };
        await _settings.UpdateAsync(current =>
        {
            Dictionary<string, MachineFirmwareSetting> firmwares = new(current.MachineFirmwares, StringComparer.OrdinalIgnoreCase)
            {
                [_copyKey] = next
            };
            return current with { MachineFirmwares = firmwares };
        }).ConfigureAwait(true);
        StatusMessage = filePath is null ? Loc.GetString("Apple2_EightyColumnRomDisabled") : Loc.GetString("Apple2_EightyColumnRomLoaded");
        OnPropertyChanged(nameof(CardFirmwareStatus));
        OnMachineTick();
        return true;
    }

    [RelayCommand]
    private async Task BrowseEightyColumnFirmwareAsync()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_RomFilter") };
        if (FileDialogs.Show(dialog)) _ = await SelectEightyColumnFirmwareAsync(dialog.FileName);
    }

    [RelayCommand]
    private async Task ClearEightyColumnFirmwareAsync() => _ = await SelectEightyColumnFirmwareAsync(null);

    public string? HardDiskError { get; private set; }
    public bool IsHardDiskCardInstalled => _session.HasProDosHardDiskCard;
    public bool HasHardDiskImage => _session.HardDiskPath is not null;
    public bool IsHardDiskUnsaved => _session.HardDiskUnsaved;
    public string HardDiskLabel
    {
        get
        {
            string name = _session.HardDiskPath is { } path ? Path.GetFileName(path) : Loc.GetString("Apple2_NoHardDisk");
            if (_session.HardDiskUnsaved) name += Loc.GetString("Apple2_Unsaved");
            return name;
        }
    }

    public EmulatorHardDisk? HardDisk => !_session.HasProDosHardDiskCard
        ? null
        : new EmulatorHardDisk(
            _session.HardDiskPath is { } p ? Path.GetFileName(p) : null,
            _session.HardDiskWritable,
            _session.HardDiskPath is not null,
            Loc.GetString("Apple2_ProDosHddCardName"));

    public bool InsertHardDisk(string filePath, bool writable = true)
    {
        try
        {
            _session.InsertHardDisk(filePath, writable);
            HardDiskError = null;
            OnMachineTick();
            return true;
        }
        catch (MediaInUseException)
        {
            HardDiskError = Loc.Format("Media_ErrorInUse", Path.GetFileName(filePath));
            StatusMessage = HardDiskError;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            HardDiskError = ex.Message;
            StatusMessage = ex.Message;
            return false;
        }
    }

    public bool EjectHardDisk()
    {
        try
        {
            bool ejected = _session.EjectHardDisk();
            HardDiskError = null;
            OnMachineTick();
            return ejected;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            HardDiskError = ex.Message;
            StatusMessage = ex.Message;
            return false;
        }
    }

    [RelayCommand]
    private void EjectHardDiskImage() => _ = EjectHardDisk();

    [RelayCommand]
    private void BrowseHardDisk()
    {
        OpenFileDialog dialog = new()
        {
            Title = Loc.GetString("Apple2_ProDosHddTitle"),
            Filter = Loc.GetString("Apple2_ProDosHddFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) _ = InsertHardDisk(dialog.FileName);
    }

    [RelayCommand]
    private void SaveHardDisk()
    {
        _ = _session.SaveHardDisk();
        OnMachineTick();
    }

    public Task<bool> SelectCardFirmwareAsync(string cardId, string? filePath) => cardId.ToLowerInvariant() switch
    {
        "super-serial" => SelectSuperSerialFirmwareAsync(filePath),
        "silentype" => SelectSilentypeFirmwareAsync(filePath),
        "parallel-printer" => SelectParallelPrinterFirmwareAsync(filePath),
        "memory-slinky" => SelectMemoryExpansionFirmwareAsync(filePath),
        "thunderclock" => SelectClockFirmwareAsync(filePath),
        "eighty-column" => SelectEightyColumnFirmwareAsync(filePath),
        "grappler-plus" => SelectGrapplerPlusFirmwareAsync(filePath),
        "mouse" => SelectMouseFirmwareAsync(filePath),
        _ => Task.FromResult(false),
    };

    public bool IsNetworkConsentGranted
    {
        get => _session.IsNetworkConsentGranted;
        set
        {
            if (_session.IsNetworkConsentGranted == value) return;
            _session.IsNetworkConsentGranted = value;
            OnPropertyChanged();
        }
    }

    private Task<UserSettings> SaveCardFirmwareSettingAsync(Func<MachineFirmwareSetting, MachineFirmwareSetting> update)
    {
        MachineFirmwareSetting next = update(FirmwareSetting);
        return _settings.UpdateAsync(current =>
        {
            Dictionary<string, MachineFirmwareSetting> firmwares = new(current.MachineFirmwares, StringComparer.OrdinalIgnoreCase)
            {
                [_copyKey] = next
            };
            return current with { MachineFirmwares = firmwares };
        });
    }

    public async Task<bool> SelectGrapplerPlusFirmwareAsync(string? filePath)
    {
        byte[]? rom = null;
        if (!string.IsNullOrWhiteSpace(filePath) && !Apple2FirmwareLoader.TryReadGrapplerPlusRom(filePath, out rom))
        {
            OnPropertyChanged(nameof(CardFirmwareStatus));
            return false;
        }
        bool configured = _session.ConfigureGrapplerPlusRom(rom);
        if (!configured) return false;
        await SaveCardFirmwareSettingAsync(current => current with { GrapplerPlusRomPath = string.IsNullOrWhiteSpace(filePath) ? string.Empty : filePath });
        OnPropertyChanged(nameof(CardFirmwareStatus));
        RefreshSlotCards();
        return true;
    }

    [RelayCommand]
    private async Task BrowseGrapplerPlusFirmwareAsync()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_RomFilter") };
        if (FileDialogs.Show(dialog)) _ = await SelectGrapplerPlusFirmwareAsync(dialog.FileName);
    }

    [RelayCommand]
    private async Task ClearGrapplerPlusFirmwareAsync() => _ = await SelectGrapplerPlusFirmwareAsync(null);

    public async Task<bool> SelectMouseFirmwareAsync(string? filePath)
    {
        byte[]? rom = null;
        if (!string.IsNullOrWhiteSpace(filePath) && !Apple2FirmwareLoader.TryReadMouseRom(filePath, out rom))
        {
            OnPropertyChanged(nameof(CardFirmwareStatus));
            return false;
        }
        bool configured = _session.ConfigureMouseRom(rom);
        if (!configured) return false;
        await SaveCardFirmwareSettingAsync(current => current with { MouseRomPath = string.IsNullOrWhiteSpace(filePath) ? string.Empty : filePath });
        OnPropertyChanged(nameof(CardFirmwareStatus));
        RefreshSlotCards();
        return true;
    }

    [RelayCommand]
    private async Task BrowseMouseFirmwareAsync()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_RomFilter") };
        if (FileDialogs.Show(dialog)) _ = await SelectMouseFirmwareAsync(dialog.FileName);
    }

    [RelayCommand]
    private async Task ClearMouseFirmwareAsync() => _ = await SelectMouseFirmwareAsync(null);

    private EmulatorCardFirmwareStatus DescribeCardFirmware(string cardId, string name, int slot, string? path,
        int requiredBytes, bool loaded) => new(cardId, name, slot, path, requiredBytes, loaded,
            loaded ? Loc.GetString("Apple2_CardFirmwareLoaded")
                : path is null ? Loc.GetString("Apple2_CardFirmwareNotSelected") : Loc.GetString("Apple2_CardFirmwareInvalid"));

    public override EmulatorRuntimeStatus GetStatus()
    {
        Apple2TapeStatus tape = _session.ReadTapeStatus();
        return base.GetStatus() with
        {
            MountedDiskPath = _session.ActiveDiskPath,
            MountedTapePath = tape.Path,
            TapeState = tape.Name is null ? null : DescribeTape(tape),
        };
    }

    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        try
        {
            _session.InsertDisk(filePath, driveIndex);
            StatusMessage = Loc.Format("Apple2_DiskInserted", driveIndex + 1, Path.GetFileName(filePath));
            OnMachineTick();
            return true;
        }
        catch (MediaInUseException)
        {
            StatusMessage = Loc.Format("Media_ErrorInUse", Path.GetFileName(filePath));
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            StatusMessage = ex.Message;
            return false;
        }
    }

    public override bool EjectDisk(int driveIndex = 0)
    {
        try
        {
            bool ejected = _session.EjectDisk(driveIndex);
            OnMachineTick();
            return ejected;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException or InvalidOperationException)
        {
            StatusMessage = ex.Message;
            return false;
        }
    }

    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives => _session.DiskDrives
        .Select(drive => new EmulatorDiskDriveStatus(drive.DriveIndex, drive.Path, drive.Writable, drive.UnsavedChanges)).ToArray();
    public bool IsDrive1Inserted => DiskDrives[0].Path is not null;
    public bool IsDrive2Inserted => DiskDrives[1].Path is not null;
    public bool IsDrive1Unsaved => DiskDrives[0].UnsavedChanges;
    public bool IsDrive2Unsaved => DiskDrives[1].UnsavedChanges;
    public string Drive1Label => DiskDriveLabel(0);
    public string Drive2Label => DiskDriveLabel(1);
    public bool DiskDrivesEnabled => Disk2FirmwareStatus.Installed;

    public bool SaveDisk(int driveIndex = 0)
    {
        try
        {
            bool saved = _session.SaveDisk(driveIndex);
            OnMachineTick();
            return saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException or InvalidOperationException)
        {
            StatusMessage = ex.Message;
            return false;
        }
    }

    [RelayCommand] private void InsertDrive1() => BrowseDisk(0);
    [RelayCommand] private void InsertDrive2() => BrowseDisk(1);
    [RelayCommand] private void EjectDrive1() => EjectDisk(0);
    [RelayCommand] private void EjectDrive2() => EjectDisk(1);
    [RelayCommand] private void SaveDrive1() => SaveDisk(0);
    [RelayCommand] private void SaveDrive2() => SaveDisk(1);

    private void BrowseDisk(int driveIndex)
    {
        OpenFileDialog dialog = new()
        {
            Title = Loc.Format("Apple2_DiskBrowseTitle", driveIndex + 1),
            Filter = Loc.GetString("Apple2_DiskFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) InsertDisk(dialog.FileName, driveIndex);
    }

    private string DiskDriveLabel(int driveIndex)
    {
        EmulatorDiskDriveStatus drive = DiskDrives[driveIndex];
        string name = drive.Path is { } path ? Path.GetFileName(path) : Loc.GetString("Apple2_NoDisk");
        if (drive.UnsavedChanges) name += Loc.GetString("Apple2_Unsaved");
        return Loc.Format("Apple2_DriveLabel", driveIndex + 1, name);
    }

    private void NotifyDisks()
    {
        OnPropertyChanged(nameof(DiskDrives));
        OnPropertyChanged(nameof(IsDrive1Inserted));
        OnPropertyChanged(nameof(IsDrive2Inserted));
        OnPropertyChanged(nameof(IsDrive1Unsaved));
        OnPropertyChanged(nameof(IsDrive2Unsaved));
        OnPropertyChanged(nameof(Drive1Label));
        OnPropertyChanged(nameof(Drive2Label));
        OnPropertyChanged(nameof(DiskDrivesEnabled));
    }

    public override bool LoadTape(string filePath)
    {
        try
        {
            _session.InsertTape(filePath);
            _tapePath = filePath;
            StatusMessage = Loc.Format("Apple2_TapeInsertedFormat", Path.GetFileName(filePath));
            OnMachineTick();
            return true;
        }
        catch (MediaInUseException)
        {
            StatusMessage = Loc.Format("Media_ErrorInUse", Path.GetFileName(filePath));
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ReportFileError(filePath);
            return false;
        }
    }

    private bool CreateTape(string filePath)
    {
        try
        {
            _session.InsertTape(filePath, writable: true);
            _tapePath = filePath;
            StatusMessage = Loc.Format("Apple2_TapeInsertedFormat", Path.GetFileName(filePath));
            OnMachineTick();
            return true;
        }
        catch (MediaInUseException)
        {
            StatusMessage = Loc.Format("Media_ErrorInUse", Path.GetFileName(filePath));
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ReportFileError(filePath);
            return false;
        }
    }

    public override bool TapeControl(string action)
    {
        try
        {
            bool success = _session.ControlTape(action);
            if (success && string.Equals(action, "eject", StringComparison.OrdinalIgnoreCase)) _tapePath = null;
            OnMachineTick();
            return success;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ReportFileError(_tapePath ?? string.Empty);
            return false;
        }
    }

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port == 1)
        {
            _remoteJoystick = (up ? JoystickButtons.Up : JoystickButtons.None)
                | (down ? JoystickButtons.Down : JoystickButtons.None)
                | (left ? JoystickButtons.Left : JoystickButtons.None)
                | (right ? JoystickButtons.Right : JoystickButtons.None)
                | (fire ? JoystickButtons.Fire : JoystickButtons.None);
            _session.SetJoyportState(1, up, down, left, right, fire);
            OnMachineTick();
            return true;
        }

        if (port == 2 && _session.HasJoyportCard)
        {
            _session.SetJoyportState(2, up, down, left, right, fire);
            _session.SetPaddle(2, left ? (byte)0 : right ? (byte)255 : (byte)128);
            _session.SetPaddle(3, up ? (byte)0 : down ? (byte)255 : (byte)128);
            _session.SetGameButton(1, fire);
            OnMachineTick();
            return true;
        }

        return false;
    }

    public IReadOnlyList<int> JoystickPorts => _session.HasJoyportCard ? [1, 2] : [1];

    public async Task<bool> UseDiagnosticFirmwareAsync()
    {
        MachineFirmwareSetting next = FirmwareSetting with { MainRomPath = null, Page0Path = null, Page1Path = null,
            Page2Path = null, Page3Path = null, UseDiagnosticFirmware = true };
        return await ApplyFirmwareAsync(next).ConfigureAwait(true);
    }

    public async Task<bool> SelectMainFirmwareAsync(string filePath)
    {
        if (!Apple2FirmwareLoader.TryReadMainRom(filePath, out _)) return false;
        MachineFirmwareSetting next = FirmwareSetting with { MainRomPath = filePath, Page0Path = null, Page1Path = null,
            Page2Path = null, Page3Path = null, UseDiagnosticFirmware = false };
        return await ApplyFirmwareAsync(next).ConfigureAwait(true);
    }

    public async Task<bool> SelectFirmwarePageAsync(string pageId, string filePath)
    {
        if (!Apple2FirmwareLoader.TryReadPage(filePath, out _)) return false;
        MachineFirmwareSetting current = FirmwareSetting with { UseDiagnosticFirmware = false };
        MachineFirmwareSetting next = pageId.ToUpperInvariant() switch
        {
            "E000" => current with { Page0Path = filePath },
            "E800" => current with { Page1Path = filePath },
            "F000" => current with { Page2Path = filePath },
            "F800" => current with { Page3Path = filePath },
            _ => current
        };
        if (next == current) return false;
        if (next.Page0Path is not null && next.Page1Path is not null && next.Page2Path is not null && next.Page3Path is not null)
            next = next with { MainRomPath = null };
        return await ApplyFirmwareAsync(next).ConfigureAwait(true);
    }

    public async Task<bool> SelectExtensionFirmwareAsync(string? filePath)
    {
        if (filePath is not null && !Apple2FirmwareLoader.TryReadExtensionRom(filePath, out _)) return false;
        return await ApplyFirmwareAsync(FirmwareSetting with { ExtensionRomPath = filePath }).ConfigureAwait(true);
    }

    public async Task<bool> SelectDisk2P5FirmwareAsync(string filePath) =>
        await ApplyDisk2FirmwareAsync(FirmwareSetting with { Disk2P5Path = filePath }).ConfigureAwait(true);

    public async Task<bool> SelectDisk2P6FirmwareAsync(string filePath) =>
        await ApplyDisk2FirmwareAsync(FirmwareSetting with { Disk2P6Path = filePath }).ConfigureAwait(true);

    public async Task<bool> ClearDisk2FirmwareAsync() =>
        await ApplyDisk2FirmwareAsync(FirmwareSetting with { Disk2P5Path = string.Empty, Disk2P6Path = string.Empty }).ConfigureAwait(true);

    private static string? ResolveCardRomPath(string? configuredPath, string defaultFileName)
    {
        if (configuredPath is not null) return configuredPath.Length == 0 ? null : configuredPath;
        string candidate = Path.Combine(AppContext.BaseDirectory, "roms", Apple2EmulatorSession.RomFolder, defaultFileName);
        return File.Exists(candidate) ? candidate : null;
    }

    private static (string? P5, string? P6) ResolveDisk2Paths(MachineFirmwareSetting firmware)
    {
        if (firmware.Disk2P5Path is not null || firmware.Disk2P6Path is not null)
        {
            string? p5 = string.IsNullOrEmpty(firmware.Disk2P5Path) ? null : firmware.Disk2P5Path;
            string? p6 = string.IsNullOrEmpty(firmware.Disk2P6Path) ? null : firmware.Disk2P6Path;
            return (p5, p6);
        }
        string defaultP5 = Path.Combine(AppContext.BaseDirectory, "roms", Apple2EmulatorSession.RomFolder, Apple2EmulatorSession.DefaultDisk2P5RomFileName);
        string defaultP6 = Path.Combine(AppContext.BaseDirectory, "roms", Apple2EmulatorSession.RomFolder, Apple2EmulatorSession.DefaultDisk2P6RomFileName);
        return File.Exists(defaultP5) && File.Exists(defaultP6) ? (defaultP5, defaultP6) : (null, null);
    }

    private MachineFirmwareSetting FirmwareSetting => _settings.Current.MachineFirmwares.GetValueOrDefault(_copyKey) ?? new();

    private async Task<bool> ApplyFirmwareAsync(MachineFirmwareSetting setting)
    {
        if (!_session.ConfigureFirmware(setting)) return false;
        await _settings.UpdateAsync(current =>
        {
            Dictionary<string, MachineFirmwareSetting> firmwares = new(current.MachineFirmwares, StringComparer.OrdinalIgnoreCase)
            {
                [_copyKey] = setting
            };
            return current with { MachineFirmwares = firmwares };
        }).ConfigureAwait(true);
        OnPropertyChanged(nameof(FirmwareStatus));
        StatusMessage = FirmwareStatus.Error ?? FirmwareStatus.MainFirmware;
        OnMachineTick();
        return true;
    }

    private async Task<bool> ApplyDisk2FirmwareAsync(MachineFirmwareSetting setting)
    {
        bool valid = _session.ConfigureDisk2Firmware(setting.Disk2P5Path, setting.Disk2P6Path);
        await _settings.UpdateAsync(current =>
        {
            Dictionary<string, MachineFirmwareSetting> firmwares = new(current.MachineFirmwares, StringComparer.OrdinalIgnoreCase)
            {
                [_copyKey] = setting
            };
            return current with { MachineFirmwares = firmwares };
        }).ConfigureAwait(true);
        OnPropertyChanged(nameof(Disk2FirmwareStatus));
        OnPropertyChanged(nameof(Disk2StatusText));
        StatusMessage = Disk2StatusText;
        OnMachineTick();
        return valid;
    }

    [RelayCommand]
    private async Task BrowseMainFirmwareAsync()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_RomFilter") };
        if (FileDialogs.Show(dialog)) _ = await SelectMainFirmwareAsync(dialog.FileName);
    }

    [RelayCommand]
    private async Task BrowseExtensionFirmwareAsync()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_RomFilter") };
        if (FileDialogs.Show(dialog)) _ = await SelectExtensionFirmwareAsync(dialog.FileName);
    }

    [RelayCommand]
    private async Task BrowseFirmwarePageAsync(string pageId)
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_RomFilter") };
        if (FileDialogs.Show(dialog)) _ = await SelectFirmwarePageAsync(pageId, dialog.FileName);
    }

    [RelayCommand]
    private async Task BrowseDisk2P5FirmwareAsync()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_Disk2PromFilter") };
        if (FileDialogs.Show(dialog)) _ = await SelectDisk2P5FirmwareAsync(dialog.FileName);
    }

    [RelayCommand]
    private async Task BrowseDisk2P6FirmwareAsync()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_Disk2PromFilter") };
        if (FileDialogs.Show(dialog)) _ = await SelectDisk2P6FirmwareAsync(dialog.FileName);
    }

    [RelayCommand]
    private async Task UseDiagnosticFirmware()
    {
        _ = await UseDiagnosticFirmwareAsync();
    }

    [RelayCommand]
    private async Task ClearExtensionFirmware()
    {
        _ = await SelectExtensionFirmwareAsync(null);
    }

    [RelayCommand]
    private async Task ClearDisk2Firmware()
    {
        _ = await ClearDisk2FirmwareAsync();
    }

    protected override void OnMachineTick()
    {
        Serial?.Refresh();
        NotifyDisks();
        NotifyHardDisk();
        RefreshSlotCards();
        Apple2TapeStatus tape = _session.ReadTapeStatus();
        HasTape = tape.Name is not null;
        IsTapeMoving = tape.Mode is WpfApp4.Emu.Devices.Cassette.CassetteMode.Playing
            or WpfApp4.Emu.Devices.Cassette.CassetteMode.Rewinding
            or WpfApp4.Emu.Devices.Cassette.CassetteMode.Recording;
        TapeStatusText = tape.Name is null ? Loc.GetString("Apple2_NoTape") : DescribeTape(tape);

        UserSettings settings = _settings.Current;
        GamepadState state = _gamepad?.GetState(settings.ControllerSlotIndex,
            Math.Clamp(settings.ControllerDeadzonePercent, 0, 50) / 100.0) ?? default;
        if (state.IsConnected)
        {
            Dictionary<string, string>? map = settings.ControllerTargetMappings.GetValueOrDefault("paddle");
            int x = ToPaddle(ReadAxis(map?.GetValueOrDefault("PaddleAxis") ?? "LStickX", state));
            int y = ToPaddle(-ReadAxis(map?.GetValueOrDefault("PaddleAxisY") ?? "LStickY", state));
            if (Has(_remoteJoystick, JoystickButtons.Left)) x = 0;
            else if (Has(_remoteJoystick, JoystickButtons.Right)) x = 255;
            if (Has(_remoteJoystick, JoystickButtons.Up)) y = 0;
            else if (Has(_remoteJoystick, JoystickButtons.Down)) y = 255;
            if (IsPressed(map?.GetValueOrDefault("PaddleLeft") ?? "LT", state)) x = Math.Max(0, x - 16);
            if (IsPressed(map?.GetValueOrDefault("PaddleRight") ?? "RT", state)) x = Math.Min(255, x + 16);
            bool firePressed = IsPressed(map?.GetValueOrDefault("Fire") ?? "A", state) || Has(_remoteJoystick, JoystickButtons.Fire);
            _session.SetPaddle(0, (byte)x);
            _session.SetPaddle(1, (byte)y);
            _session.SetGameButton(0, firePressed);
            _session.SetJoyportState(1, y < 64, y > 192, x < 64, x > 192, firePressed);
        }
        else
        {
            bool up = Has(_remoteJoystick, JoystickButtons.Up);
            bool down = Has(_remoteJoystick, JoystickButtons.Down);
            bool left = Has(_remoteJoystick, JoystickButtons.Left);
            bool right = Has(_remoteJoystick, JoystickButtons.Right);
            bool fire = Has(_remoteJoystick, JoystickButtons.Fire);
            _session.SetPaddle(0, left ? (byte)0 : right ? (byte)255 : (byte)128);
            _session.SetPaddle(1, up ? (byte)0 : down ? (byte)255 : (byte)128);
            _session.SetGameButton(0, fire);
            _session.SetJoyportState(1, up, down, left, right, fire);
        }

        if (_session.HasJoyportCard)
        {
            GamepadState state2 = _gamepad?.GetState((settings.ControllerSlotIndex + 1) & 3,
                Math.Clamp(settings.ControllerDeadzonePercent, 0, 50) / 100.0) ?? default;
            if (state2.IsConnected)
            {
                Dictionary<string, string>? map2 = settings.ControllerTargetMappings.GetValueOrDefault("paddle");
                int x2 = ToPaddle(ReadAxis(map2?.GetValueOrDefault("PaddleAxis") ?? "LStickX", state2));
                int y2 = ToPaddle(-ReadAxis(map2?.GetValueOrDefault("PaddleAxisY") ?? "LStickY", state2));
                bool fire2 = IsPressed(map2?.GetValueOrDefault("Fire") ?? "A", state2);
                _session.SetPaddle(2, (byte)x2);
                _session.SetPaddle(3, (byte)y2);
                _session.SetGameButton(1, fire2);
                _session.SetJoyportState(2, y2 < 64, y2 > 192, x2 < 64, x2 > 192, fire2);
            }
        }
    }

    private static byte ToPaddle(double value) => (byte)Math.Clamp((int)Math.Round((Math.Clamp(value, -1, 1) + 1) * 127.5), 0, 255);
    private static double ReadAxis(string axis, GamepadState state) => axis switch
    {
        "LStickY" => state.LeftThumbY, "RStickX" => state.RightThumbX, "RStickY" => state.RightThumbY,
        _ => state.LeftThumbX
    };
    private static bool IsPressed(string binding, GamepadState state) => binding switch
    {
        "A" => (state.Buttons & GamepadButtons.A) != 0,
        "B" => (state.Buttons & GamepadButtons.B) != 0,
        "X" => (state.Buttons & GamepadButtons.X) != 0,
        "Y" => (state.Buttons & GamepadButtons.Y) != 0,
        "LB" => (state.Buttons & GamepadButtons.LeftShoulder) != 0,
        "RB" => (state.Buttons & GamepadButtons.RightShoulder) != 0,
        "LT" => state.LeftTrigger >= 0.5,
        "RT" => state.RightTrigger >= 0.5,
        "Start" => (state.Buttons & GamepadButtons.Start) != 0,
        "Back" => (state.Buttons & GamepadButtons.Back) != 0,
        "L3" => (state.Buttons & GamepadButtons.LeftThumb) != 0,
        "R3" => (state.Buttons & GamepadButtons.RightThumb) != 0,
        "DPadUp" => (state.Buttons & GamepadButtons.DPadUp) != 0,
        "DPadDown" => (state.Buttons & GamepadButtons.DPadDown) != 0,
        "DPadLeft" => (state.Buttons & GamepadButtons.DPadLeft) != 0,
        "DPadRight" => (state.Buttons & GamepadButtons.DPadRight) != 0,
        _ => (state.Buttons & GamepadButtons.A) != 0
    };

    private static bool Has(JoystickButtons state, JoystickButtons button) => (state & button) != 0;

    [RelayCommand]
    private void InsertTape()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_TapeFilter") };
        if (FileDialogs.Show(dialog)) _ = LoadTape(dialog.FileName);
    }

    [RelayCommand]
    private void NewTape()
    {
        SaveFileDialog dialog = new()
        {
            Filter = Loc.GetString("Apple2_TapeSaveFilter"),
            DefaultExt = ".wav",
            AddExtension = true,
        };
        if (FileDialogs.Show(dialog)) _ = CreateTape(dialog.FileName);
    }

    [RelayCommand]
    private void Tape(string action) => _ = TapeControl(action);

    private static string DescribeTape(Apple2TapeStatus tape) => string.Create(CultureInfo.InvariantCulture,
        $"{tape.Name} • {tape.Mode} • {tape.Position:mm\\:ss} / {tape.Length:mm\\:ss} • {(tape.Writable ? "RW" : "RO")}");

    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused)
    {
        _audioPlayer.SetPaused(paused);
        if (paused) _session.ResetAudioEpoch();
    }
    private void OnSettingsChanged(object? sender, UserSettings current) =>
        _audioPlayer.UpdateSettings(current.AudioDeviceId, current.AudioVolumePercent, current.AudioMuted);

    protected override void OnDisposing()
    {
        _session.PrinterChanged -= OnSessionPrinterChanged;
        SlotPrinterPanel.Dispose();
        Serial.Dispose();
        _settings.SettingsChanged -= OnSettingsChanged;
        _audioPlayer.Dispose();
        base.OnDisposing();
    }

    public bool SetSlotCard(int slot, string? cardId)
    {
        if (!_session.SetSlotCard(slot, cardId))
        {
            RefreshSlotCards();
            return false;
        }
        NotifyAllCardProperties();
        RefreshSlotCards();
        OnMachineTick();
        return true;
    }

    public IReadOnlyList<Apple2SlotCardOption> GetAvailableCardsForSlot(int slot)
    {
        string? currentId = _session.GetSlotCardId(slot);
        HashSet<string> usedElsewhere = new(StringComparer.OrdinalIgnoreCase);
        for (int s = 0; s < Apple2ExpansionBus.SlotCount; s++)
        {
            if (s != slot && _session.GetSlotCardId(s) is { } otherId)
                _ = usedElsewhere.Add(otherId);
        }

        List<Apple2SlotCardOption> options =
        [
            new(null, Loc.GetString("Apple2_SlotEmptyOption"), true)
        ];

        foreach (string cardId in Apple2EmulatorSession.GetCompatibleCardIds(slot))
        {
            if (usedElsewhere.Contains(cardId) && !string.Equals(cardId, currentId, StringComparison.OrdinalIgnoreCase))
                continue;
            bool enabled = cardId switch
            {
                Apple2Expansions.SilentypeId => _session.SilentypeUnavailableReasonKey is null || string.Equals(currentId, cardId, StringComparison.OrdinalIgnoreCase),
                "disk2" => _session.Disk2FirmwareStatus.Installed || string.Equals(currentId, cardId, StringComparison.OrdinalIgnoreCase),
                _ => true,
            };
            options.Add(new Apple2SlotCardOption(cardId, GetCardDisplayName(cardId), enabled));
        }

        return options;
    }

    private Apple2SlotCardPresentation GetSlotPresentation(int slot)
    {
        string? cardId = _session.GetSlotCardId(slot);
        if (cardId is null)
        {
            return new Apple2SlotCardPresentation(
                null,
                string.Format(System.Globalization.CultureInfo.CurrentCulture, Loc.GetString("Apple2_SlotTitleFormat"), slot, Loc.GetString("Apple2_SlotEmptyOption")),
                Loc.GetString("Apple2_SlotEmptySummary"),
                string.Empty,
                null,
                false);
        }

        string cardName = GetCardDisplayName(cardId);
        string title = string.Format(System.Globalization.CultureInfo.CurrentCulture, Loc.GetString("Apple2_SlotTitleFormat"), slot, cardName);
        return cardId.ToLowerInvariant() switch
        {
            Apple2Expansions.LanguageCardId => new(Apple2CardDetailsKind.LanguageCard, title, Loc.GetString("Apple2_CardAttached"), string.Empty, null, false),
            Apple2Expansions.Saturn128kId => new(Apple2CardDetailsKind.Saturn128k, title, Loc.GetString("Apple2_CardAttached"), string.Empty, null, false),
            Apple2Expansions.PrinterId => DescribeSlotWithFirmware(Apple2CardDetailsKind.ParallelPrinter, title, CardFirmwareStatus[2], BrowseParallelPrinterFirmwareCommand, ClearParallelPrinterFirmwareCommand),
            Apple2Expansions.GrapplerPlusId => DescribeSlotWithFirmware(Apple2CardDetailsKind.GrapplerPlus, title, CardFirmwareStatus[6], BrowseGrapplerPlusFirmwareCommand, ClearGrapplerPlusFirmwareCommand),
            Apple2Expansions.SilentypeId => DescribeSlotWithFirmware(Apple2CardDetailsKind.Silentype, title, CardFirmwareStatus[1], BrowseSilentypeFirmwareCommand, ClearSilentypeFirmwareCommand),
            Apple2Expansions.SuperSerialId => DescribeSlotWithFirmware(Apple2CardDetailsKind.SuperSerial, title, CardFirmwareStatus[0], BrowseSuperSerialFirmwareCommand, ClearSuperSerialFirmwareCommand),
            Apple2Expansions.MouseId => DescribeSlotWithFirmware(Apple2CardDetailsKind.Mouse, title, CardFirmwareStatus[7], BrowseMouseFirmwareCommand, ClearMouseFirmwareCommand),
            Apple2Expansions.EightyColumnId => DescribeSlotWithFirmware(Apple2CardDetailsKind.EightyColumn, title, CardFirmwareStatus[5], BrowseEightyColumnFirmwareCommand, ClearEightyColumnFirmwareCommand),
            Apple2Expansions.Uthernet2Id => new(Apple2CardDetailsKind.Uthernet2, title, Loc.GetString("Apple2_CardAttached"), string.Empty, null, false),
            Apple2Expansions.MemoryExpansionId => DescribeSlotWithFirmware(Apple2CardDetailsKind.MemoryExpansion, title, CardFirmwareStatus[3], BrowseMemoryExpansionFirmwareCommand, ClearMemoryExpansionFirmwareCommand),
            Apple2Expansions.MockingboardId => new(Apple2CardDetailsKind.Mockingboard, title, Loc.GetString("Apple2_CardAttached"), string.Empty, null, false),
            Apple2Expansions.JoyportId => new(Apple2CardDetailsKind.Joyport, title, Loc.GetString("Apple2_CardAttached"), string.Empty, null, false),
            Apple2Expansions.ClockId => DescribeSlotWithFirmware(Apple2CardDetailsKind.Clock, title, CardFirmwareStatus[4], BrowseClockFirmwareCommand, ClearClockFirmwareCommand),
            Apple2Expansions.Z80Id => new(Apple2CardDetailsKind.Z80SoftCard, title, Loc.GetString("Apple2_CardAttached"), string.Empty, null, false),
            "disk2" => new(Apple2CardDetailsKind.Disk2, title, Disk2StatusText, Disk2StatusText, null, DiskDrivesEnabled, BrowseDisk2P5FirmwareCommand, ClearDisk2FirmwareCommand, BrowseDisk2P6FirmwareCommand),
            Apple2Expansions.ProDosHddId => new(Apple2CardDetailsKind.ProDosHardDisk, title, HardDiskLabel, string.Empty, null, false),
            _ => new(null, title, Loc.GetString("Apple2_CardAttached"), string.Empty, null, false),
        };
    }

    private Apple2SlotCardPresentation DescribeSlotWithFirmware(
        Apple2CardDetailsKind kind,
        string title,
        EmulatorCardFirmwareStatus firmware,
        System.Windows.Input.ICommand browse,
        System.Windows.Input.ICommand clear) =>
        new(kind, title, BuildCardSummary(true, firmware), firmware.Status, firmware.FilePath, firmware.Loaded, browse, clear);

    private string GetCardDisplayName(string cardId) => cardId.ToLowerInvariant() switch
    {
        Apple2Expansions.LanguageCardId => Loc.GetString("Apple2_LanguageCard"),
        Apple2Expansions.Saturn128kId => Loc.GetString("Apple2_Saturn128kCardName"),
        Apple2Expansions.PrinterId => Loc.GetString("Apple2_ParallelPrinterCardName"),
        Apple2Expansions.GrapplerPlusId => Loc.GetString("Apple2_GrapplerPlusCardName"),
        Apple2Expansions.SilentypeId => Loc.GetString("Apple2_SilentypeCardName"),
        Apple2Expansions.SuperSerialId => Loc.GetString("Apple2_SuperSerialCardName"),
        Apple2Expansions.MouseId => Loc.GetString("Apple2_MouseCardName"),
        Apple2Expansions.EightyColumnId => Loc.GetString("Apple2_EightyColumnCardName"),
        Apple2Expansions.Uthernet2Id => Loc.GetString("Apple2_Uthernet2CardName"),
        Apple2Expansions.MemoryExpansionId => Loc.GetString("Apple2_MemoryExpansionCardName"),
        Apple2Expansions.MockingboardId => Loc.GetString("Apple2_MockingboardCardName"),
        Apple2Expansions.JoyportId => Loc.GetString("Apple2_JoyportCardName"),
        Apple2Expansions.ClockId => Loc.GetString("Apple2_ClockCardName"),
        Apple2Expansions.Z80Id => Loc.GetString("Apple2_Z80CardName"),
        "disk2" => Loc.GetString("Apple2_Disk2CardName"),
        Apple2Expansions.ProDosHddId => Loc.GetString("Apple2_ProDosHddCardName"),
        _ => cardId,
    };

    private void NotifyAllCardProperties()
    {
        OnPropertyChanged(nameof(HasLanguageCard));
        OnPropertyChanged(nameof(DiskDrivesEnabled));
        OnPropertyChanged(nameof(Disk2StatusText));
        NotifyHardDisk();
        OnPropertyChanged(nameof(CardFirmwareStatus));
        OnPropertyChanged(nameof(PrinterStatus));
    }

    private IReadOnlyList<Apple2SlotCardViewModel> BuildSlotCards() =>
    [
        .. Enumerable.Range(0, Apple2ExpansionBus.SlotCount).Select(slot => new Apple2SlotCardViewModel(
            this,
            slot,
            () => GetAvailableCardsForSlot(slot),
            () => _session.GetSlotCardId(slot),
            cardId => _ = SetSlotCard(slot, cardId),
            () => GetSlotPresentation(slot)))
    ];

    private void NotifyHardDisk()
    {
        OnPropertyChanged(nameof(IsHardDiskCardInstalled));
        OnPropertyChanged(nameof(HasHardDiskImage));
        OnPropertyChanged(nameof(IsHardDiskUnsaved));
        OnPropertyChanged(nameof(HardDiskLabel));
        OnPropertyChanged(nameof(HardDisk));
    }

    private string BuildCardSummary(bool attached, EmulatorCardFirmwareStatus firmware)
    {
        string state = attached ? Loc.GetString("Apple2_CardAttached") : Loc.GetString("Apple2_CardDetached");
        return $"{state} • {firmware.Status}";
    }

    private void RefreshSlotCards()
    {
        if (SlotCards is null) return;
        foreach (Apple2SlotCardViewModel card in SlotCards) card.Refresh();
    }
}
