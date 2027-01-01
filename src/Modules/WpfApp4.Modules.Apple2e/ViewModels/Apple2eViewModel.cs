using System.Globalization;
using System.IO;
using Microsoft.Win32;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Modules.Apple2e;
using WpfApp4.Modules.Apple2e.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class Apple2eViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorCopyExpansions, IEmulatorJoystickController,
    IEmulatorFirmwareController, IEmulatorDiskFirmwareController, IEmulatorDiskDrives,
    IEmulatorPrinterController, IEmulatorPrinterNotifications, IPrinterExpansionHost, IEmulatorSerialHost,
    IEmulatorCardFirmwareController, IEmulatorHardDiskController, IEmulatorPortsController
{
    private readonly Apple2eEmulatorSession _session;
    private readonly ExpansionSet<Apple2eViewModel> _expansions;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly IGamepadInputService? _gamepad;
    private JoystickButtons _remoteJoystick;
    private JoystickButtons _remoteJoystick2;
    private string? _tapePath;
    private readonly string _copyKey;
    private readonly PrintoutPreviewViewModel _printout;

    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("game-io", "Game I/O", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 / 16-pin DIP Joystick & Paddle"),
        new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "2x 3.5mm IN/OUT Tape Interface"),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "RCA Composite Video + Built-in Speaker")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("disk2", "Disk II", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "5.25\" Disk II Drive Controller"),
        new("aux-slots", "Aux / Expansion Slots", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "60-pin Aux Slot (80-col/RAM) + 7x 50-pin Slots")
    ];
    internal static IReadOnlyList<PrinterPanelChoice> PrinterExpansionChoices => [new("fx80", "Epson FX-80")];
    public event EventHandler? PrinterChanged;

    public Apple2eViewModel(Apple2eEmulatorSession session, IUserSettingsService settings,
        ILocalizationService localization, IWindowFullscreenService? fullscreenService = null,
        IGamepadInputService? gamepad = null, MachineCopy? machineCopy = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null)
        : base(session, settings, localization, "apple2e", "Nav_Apple2e", "E000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _gamepad = gamepad;
        _copyKey = machineCopy is { Number: > 1 } copy ? $"apple2e-{copy.Number}" : "apple2e";
        MachineFirmwareSetting firmware = settings.Current.MachineFirmwares.GetValueOrDefault(_copyKey) ?? new();
        _ = session.ConfigureFirmware(firmware);
        _ = session.ConfigureDisk2Firmware(firmware.Disk2P5Path, firmware.Disk2P6Path);
        _ = session.ConfigureSuperSerialRom(TryLoadRom(firmware.SuperSerialRomPath, Apple2eFirmwareLoader.TryReadSuperSerialRom));
        _ = session.ConfigureSilentypeRom(TryLoadRom(firmware.SilentypeRomPath, Apple2eFirmwareLoader.TryReadSilentypeRom));
        _ = session.ConfigureParallelPrinterRom(TryLoadRom(firmware.ParallelPrinterRomPath, Apple2eFirmwareLoader.TryReadParallelPrinterRom));
        _ = session.ConfigureMemoryExpansionRom(TryLoadRom(firmware.MemoryExpansionRomPath, Apple2eFirmwareLoader.TryReadMemoryExpansionRom));
        _ = session.ConfigureClockRom(TryLoadRom(firmware.ClockRomPath, Apple2eFirmwareLoader.TryReadClockRom));
        _ = session.ConfigureGrapplerPlusRom(TryLoadRom(firmware.GrapplerPlusRomPath, Apple2eFirmwareLoader.TryReadGrapplerPlusRom));
        _ = session.ConfigureMouseRom(TryLoadRom(firmware.MouseRomPath, Apple2eFirmwareLoader.TryReadMouseRom));

        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localization, () => _session.HasSuperSerialCard);
        _audioPlayer = new WinMmPcmPlayer(session.ReadSamples, session.SampleRate, "Apple2e-Audio");
        _printout = new PrintoutPreviewViewModel(this, localization);
        SlotPrinterPanel = new PrinterPanelViewModel(this, localization, PrinterExpansionChoices,
            SetPrinterPanelSelection, "Apple2ePrinter", "Apple2e", titleKey: "Emulator_PrinterCentronicsTitle");
        _session.PrinterChanged += OnSessionPrinterChanged;
        settings.SettingsChanged += OnSettingsChanged;
        _audioPlayer.UpdateSettings(settings.Current.AudioDeviceId, settings.Current.AudioVolumePercent, settings.Current.AudioMuted);
        _expansions = new ExpansionSet<Apple2eViewModel>(this, Apple2eExpansions.All, localization,
            () => OnPropertyChanged(nameof(Expansions)), session.Reset);
        SlotCards = Enumerable.Range(1, 7).Select(CreateSlotCard).ToArray();
        RefreshTapeStatus();
    }

    private delegate bool RomTryReader(string path, out byte[] rom);
    private static byte[]? TryLoadRom(string? path, RomTryReader reader) =>
        path is { Length: > 0 } && reader(path, out byte[] rom) ? rom : null;

    public IReadOnlyList<Apple2eSlotCardViewModel> SlotCards { get; }
    internal Apple2eEmulatorSession Session => _session;
    protected override IMachineDebugSession? DebugSession => _session;
    public override string StateFileExtension => ".apple2estate";
    public override string InputLabel => Loc.GetString("Apple2e_InputLabel");
    public override PrintoutPreviewViewModel Printout => _printout;
    public override PrinterPanelViewModel? PrinterPanel => null;
    public PrinterPanelViewModel SlotPrinterPanel { get; }
    public PrinterStatus? PrinterStatus => _session.PrinterStatus;
    public byte[] RawPrintout() => _session.RenderPrintout().Count > 0 ? [] : [];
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
    public bool SetExpansionAttached(string id, bool attached)
    {
        bool changed = _expansions.SetAttached(id, attached);
        RefreshAllSlots();
        return changed;
    }

    public EmulatorFirmwareStatus FirmwareStatus => new(
        _session.MainRomDescription ?? Loc.GetString("Apple2e_FirmwareDefault"),
        _session.VideoRomDescription ?? Loc.GetString("Apple2e_VideoDefault"),
        new Dictionary<string, string?>(),
        _session.FirmwareError);

    public IReadOnlyList<EmulatorCardFirmwareStatus> CardFirmwareStatus => [];
    public Task<bool> SelectCardFirmwareAsync(string cardId, string? filePath) => Task.FromResult(false);

    public EmulatorDiskFirmwareStatus DiskFirmwareStatus => new(
        _session.Disk2FirmwareStatus.P5Name,
        _session.Disk2FirmwareStatus.P6Name,
        _session.Disk2FirmwareStatus.Error,
        _session.Disk2FirmwareStatus.Installed);

    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives =>
    [
        ToDriveStatus(_session.GetDiskStatus(0)),
        ToDriveStatus(_session.GetDiskStatus(1))
    ];
    private static EmulatorDiskDriveStatus ToDriveStatus(Apple2eDiskDriveStatus s) =>
        new(s.DriveIndex, s.Path, s.Writable, s.UnsavedChanges);
    public bool IsDrive1Inserted => DiskDrives[0].Path is not null;
    public bool IsDrive2Inserted => DiskDrives[1].Path is not null;
    public bool IsDrive1Unsaved => DiskDrives[0].UnsavedChanges;
    public bool IsDrive2Unsaved => DiskDrives[1].UnsavedChanges;
    public bool DiskDrivesEnabled => _session.HasDisk2Card;

    public string Drive1Label => FormatDriveLabel(0);
    public string Drive2Label => FormatDriveLabel(1);
    private string FormatDriveLabel(int index)
    {
        var s = _session.GetDiskStatus(index);
        string name = s.Path is { } p ? Path.GetFileName(p) : Loc.GetString("Apple2_NoDisk");
        return s.UnsavedChanges ? name + Loc.GetString("Apple2_Unsaved") : name;
    }

    public string? HardDiskError { get; private set; }
    public bool IsHardDiskCardInstalled => _session.HasProDosHardDiskCard;
    public bool HasHardDiskImage => _session.HardDiskPath is not null;
    public bool IsHardDiskUnsaved => _session.HardDiskUnsavedChanges;
    public string HardDiskLabel => _session.HardDiskPath is { } p ? Path.GetFileName(p) : Loc.GetString("Apple2_NoHardDisk");
    public EmulatorHardDisk? HardDisk => !_session.HasProDosHardDiskCard ? null
        : new EmulatorHardDisk(_session.HardDiskPath is { } p ? Path.GetFileName(p) : null,
            _session.HardDiskWritable, _session.HardDiskPath is not null, null);

    public bool IsNetworkConsentGranted
    {
        get => _session.IsNetworkConsentGranted;
        set { _session.IsNetworkConsentGranted = value; OnPropertyChanged(); }
    }

    public IReadOnlyList<int> JoystickPorts => _session.HasJoyportCard ? [1, 2] : [1];
    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        JoystickButtons buttons = (up ? JoystickButtons.Up : JoystickButtons.None)
            | (down ? JoystickButtons.Down : JoystickButtons.None)
            | (left ? JoystickButtons.Left : JoystickButtons.None)
            | (right ? JoystickButtons.Right : JoystickButtons.None)
            | (fire ? JoystickButtons.Fire : JoystickButtons.None);
        if (port == 2)
        {
            if (!_session.HasJoyportCard) return false;
            _remoteJoystick2 = buttons;
            return true;
        }

        if (port != 1) return false;
        _remoteJoystick = buttons;
        return true;
    }

    public bool SetPrinter(string? profileId) => _session.SetPrinter(profileId);
    bool IPrinterExpansionHost.SetPrinter(string profileId, bool attached) =>
        attached ? _session.SetPrinter(profileId) : PrinterStatus?.ProfileId != profileId || _session.SetPrinter(null);
    private bool SetPrinterPanelSelection(string? profileId) =>
        string.IsNullOrEmpty(profileId) ? _session.SetPrinter(null) : _session.SetPrinter(profileId);

    public bool InsertDisk(int driveIndex, string filePath, bool writable = true)
    {
        bool ok = _session.InsertDisk(driveIndex, filePath, writable);
        RefreshDiskProperties();
        return ok;
    }
    public override bool EjectDisk(int driveIndex = 0)
    {
        bool ok = _session.EjectDisk(driveIndex);
        RefreshDiskProperties();
        return ok;
    }
    public bool SaveDisk(int driveIndex = 0)
    {
        bool ok = _session.SaveDisk(driveIndex);
        RefreshDiskProperties();
        return ok;
    }

    public bool InsertHardDisk(string filePath, bool writable = true)
    {
        try
        {
            bool ok = _session.LoadHardDisk(filePath, writable);
            HardDiskError = null;
            NotifyHardDisk();
            return ok;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            HardDiskError = ex.Message;
            StatusMessage = ex.Message;
            return false;
        }
    }

    public bool EjectHardDisk()
    {
        bool ok = _session.EjectHardDisk();
        HardDiskError = null;
        NotifyHardDisk();
        return ok;
    }

    public Task<bool> UseDiagnosticFirmwareAsync() => Task.FromResult(false);
    public async Task<bool> SelectMainFirmwareAsync(string filePath) => await ApplyFirmwareUpdateAsync(f => f with { MainRomPath = filePath });
    public Task<bool> SelectFirmwarePageAsync(string pageId, string filePath) => Task.FromResult(false);
    public async Task<bool> SelectExtensionFirmwareAsync(string? filePath) => await ApplyFirmwareUpdateAsync(f => f with { ExtensionRomPath = filePath });
    public async Task<bool> SelectDisk2P5FirmwareAsync(string filePath) => await ApplyDisk2UpdateAsync(filePath, _session.Disk2P6Path);
    public async Task<bool> SelectDisk2P6FirmwareAsync(string filePath) => await ApplyDisk2UpdateAsync(_session.Disk2P5Path, filePath);
    public async Task<bool> ClearDisk2FirmwareAsync() => await ApplyDisk2UpdateAsync(null, null);

    private Task<bool> ApplyFirmwareUpdateAsync(Func<MachineFirmwareSetting, MachineFirmwareSetting> update)
    {
        MachineFirmwareSetting current = _settings.Current.MachineFirmwares.GetValueOrDefault(_copyKey) ?? new();
        MachineFirmwareSetting next = update(current);
        bool ok = _session.ConfigureFirmware(next);
        if (ok) SaveFirmwareSetting(next);
        OnPropertyChanged(nameof(FirmwareStatus));
        return Task.FromResult(ok);
    }

    private Task<bool> ApplyDisk2UpdateAsync(string? p5, string? p6)
    {
        MachineFirmwareSetting current = _settings.Current.MachineFirmwares.GetValueOrDefault(_copyKey) ?? new();
        MachineFirmwareSetting next = current with { Disk2P5Path = p5, Disk2P6Path = p6 };
        bool ok = _session.ConfigureDisk2Firmware(p5, p6);
        if (ok) SaveFirmwareSetting(next);
        OnPropertyChanged(nameof(DiskFirmwareStatus));
        RefreshAllSlots();
        return Task.FromResult(ok);
    }

    private void SaveFirmwareSetting(MachineFirmwareSetting next)
    {
        _ = _settings.UpdateAsync(current =>
        {
            var map = new Dictionary<string, MachineFirmwareSetting>(current.MachineFirmwares, StringComparer.OrdinalIgnoreCase)
            {
                [_copyKey] = next
            };
            return current with { MachineFirmwares = map };
        });
    }

    [RelayCommand]
    private async Task BrowseMainFirmwareAsync()
    {
        var dialog = new OpenFileDialog { Filter = "ROM (*.rom;*.bin)|*.rom;*.bin|All files (*.*)|*.*" };
        if (FileDialogs.Show(dialog)) _ = await SelectMainFirmwareAsync(dialog.FileName);
    }

    [RelayCommand]
    private async Task ClearMainFirmwareAsync() => _ = await ApplyFirmwareUpdateAsync(f => f with { MainRomPath = null });

    [RelayCommand]
    private async Task BrowseVideoFirmwareAsync()
    {
        var dialog = new OpenFileDialog { Filter = "ROM (*.rom;*.bin)|*.rom;*.bin|All files (*.*)|*.*" };
        if (FileDialogs.Show(dialog)) _ = await SelectExtensionFirmwareAsync(dialog.FileName);
    }

    [RelayCommand]
    private async Task ClearVideoFirmwareAsync() => _ = await SelectExtensionFirmwareAsync(null);

    [RelayCommand]
    private void InsertDrive1() => BrowseDisk("1");

    [RelayCommand]
    private void EjectDrive1() => _ = EjectDisk(0);

    [RelayCommand]
    private void SaveDrive1() => _ = SaveDisk(0);

    [RelayCommand]
    private void InsertDrive2() => BrowseDisk("2");

    [RelayCommand]
    private void EjectDrive2() => _ = EjectDisk(1);

    [RelayCommand]
    private void SaveDrive2() => _ = SaveDisk(1);

    private void BrowseDisk(string? driveParam)
    {
        int drive = driveParam == "2" ? 1 : 0;
        var dialog = new OpenFileDialog { Filter = "Apple II Disk (*.dsk;*.do;*.po)|*.dsk;*.do;*.po|All files (*.*)|*.*" };
        if (FileDialogs.Show(dialog)) _ = InsertDisk(drive, dialog.FileName);
    }

    [RelayCommand]
    private void BrowseHardDisk()
    {
        var dialog = new OpenFileDialog { Filter = "ProDOS Hard Disk (*.hdv;*.po)|*.hdv;*.po|All files (*.*)|*.*" };
        if (FileDialogs.Show(dialog)) _ = InsertHardDisk(dialog.FileName);
    }

    [RelayCommand]
    private void EjectHardDiskCommandHandler() => _ = EjectHardDisk();

    [RelayCommand]
    private void SaveHardDisk()
    {
        _ = _session.SaveHardDisk();
        NotifyHardDisk();
    }

    [RelayCommand]
    private void LoadTape()
    {
        var dialog = new OpenFileDialog { Filter = "Apple II Tape (*.wav)|*.wav|All files (*.*)|*.*" };
        if (FileDialogs.Show(dialog) && _session.LoadTape(dialog.FileName))
        {
            _tapePath = dialog.FileName;
            RefreshTapeStatus();
        }
    }

    [RelayCommand]
    private void Tape(string? action)
    {
        switch (action)
        {
            case "play": _session.PlayTape(); break;
            case "stop": _session.StopTape(); break;
            case "record": _session.RecordTape(); break;
            case "rewind": _session.RewindTape(); break;
            case "eject": _session.EjectTape(); _tapePath = null; break;
        }
        RefreshTapeStatus();
    }

    private void RefreshTapeStatus()
    {
        Apple2eTapeStatus s = _session.TapeStatus;
        HasTape = s.Path is not null;
        IsTapeMoving = s.Mode is WpfApp4.Emu.Devices.Cassette.CassetteMode.Playing or WpfApp4.Emu.Devices.Cassette.CassetteMode.Recording;
        TapeStatusText = s.Path is not null
            ? string.Format(CultureInfo.InvariantCulture, "{0} ({1:mm\\:ss}/{2:mm\\:ss})", s.Name, s.Position, s.Length)
            : Loc.GetString("Apple2_TapeEmpty");
    }

    protected override void OnMachineTick()
    {
        Serial.Refresh();
        RefreshTapeStatus();
        RefreshDiskProperties();
        NotifyHardDisk();
        RefreshAllSlots();
        OnPropertyChanged(nameof(Expansions));
        OnPropertyChanged(nameof(JoystickPorts));

        UserSettings settings = _settings.Current;
        ApplyPortInput(settings, port: 1, _remoteJoystick);

        if (_session.HasJoyportCard)
        {
            ApplyPortInput(settings, port: 2, _remoteJoystick2);
        }
    }

    private void ApplyPortInput(UserSettings settings, int port, JoystickButtons remote)
    {
        bool up = (remote & JoystickButtons.Up) != 0;
        bool down = (remote & JoystickButtons.Down) != 0;
        bool left = (remote & JoystickButtons.Left) != 0;
        bool right = (remote & JoystickButtons.Right) != 0;
        bool fire = (remote & JoystickButtons.Fire) != 0;
        byte x = left ? (byte)0 : right ? (byte)255 : (byte)128;
        byte y = up ? (byte)0 : down ? (byte)255 : (byte)128;

        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: 1, machineKey: "apple2e");
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            _gamepad, settings, port, fallbackPort: 1, machineKey: "apple2e");
        if (state.IsConnected)
        {
            IReadOnlyDictionary<string, string>? map = GamepadBindingEvaluator.ResolveMappings(settings, assignment, "paddle");
            string axisX = map is not null && map.TryGetValue("PaddleAxis", out string? ax) && !string.IsNullOrWhiteSpace(ax) ? ax : "LStickX";
            string axisY = map is not null && map.TryGetValue("PaddleAxisY", out string? ay) && !string.IsNullOrWhiteSpace(ay) ? ay : "LStickY";
            if (!left && !right) x = (byte)Math.Clamp((int)Math.Round((Math.Clamp(GamepadBindingEvaluator.ReadAxis(axisX, state), -1, 1) + 1) * 127.5), 0, 255);
            if (!up && !down) y = (byte)Math.Clamp((int)Math.Round((Math.Clamp(-GamepadBindingEvaluator.ReadAxis(axisY, state), -1, 1) + 1) * 127.5), 0, 255);
            fire |= GamepadBindingEvaluator.IsActionPressed(map, "Fire", "A", state, threshold: 0.5);
        }

        if (port == 1)
        {
            _session.SetPaddle(0, x);
            _session.SetPaddle(1, y);
            _session.SetGameButton(0, fire);
            _session.SetJoyportState(1, y < 64, y > 192, x < 64, x > 192, fire);
        }
        else if (state.IsConnected || remote != JoystickButtons.None)
        {
            _session.SetPaddle(2, x);
            _session.SetPaddle(3, y);
            _session.SetGameButton(1, fire);
            _session.SetJoyportState(2, y < 64, y > 192, x < 64, x > 192, fire);
        }
    }

    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused)
    {
        if (paused) _audioPlayer.Stop();
        else if (IsPoweredOn) _audioPlayer.Start();
    }
    private void OnSessionPrinterChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(PrinterStatus));
        PrinterChanged?.Invoke(this, EventArgs.Empty);
    }
    private void OnSettingsChanged(object? sender, UserSettings settings) =>
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    private Apple2eSlotCardViewModel CreateSlotCard(int slot) => new(
        this, slot,
        () => GetAvailableCardsForSlot(slot),
        () => _session.GetSlotCardId(slot),
        cardId => { _ = _session.AssignCardToSlot(slot, cardId); RefreshAllSlots(); OnPropertyChanged(nameof(Expansions)); },
        () => BuildSlotPresentation(slot));

    private List<Apple2eSlotCardOption> GetAvailableCardsForSlot(int slot)
    {
        var usedElsewhere = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int s = 1; s <= 7; s++)
        {
            if (s != slot && _session.GetSlotCardId(s) is { } id) usedElsewhere.Add(id);
        }

        List<Apple2eSlotCardOption> options = [new(null, Loc.GetString("Apple2_SlotEmptyOption"))];
        (string id, string label)[] allCards =
        [
            ("disk2", "Disk II 5.25\" Controller"),
            (Apple2eExpansions.ProDosHddId, "ProDOS Hard Disk"),
            (Apple2eExpansions.MockingboardId, "Mockingboard C Sound Card"),
            (Apple2eExpansions.JoyportId, "Sirius Joyport Dual Joystick"),
            (Apple2eExpansions.SuperSerialId, "Apple Super Serial Card"),
            (Apple2eExpansions.MemoryExpansionId, "Apple II Memory Expansion (1 MiB)"),
            (Apple2eExpansions.ClockId, "Thunderclock Plus RTC"),
            (Apple2eExpansions.Z80Id, "Microsoft Z-80 SoftCard"),
            (Apple2eExpansions.PrinterId, "Parallel Printer Card (FX-80)"),
            (Apple2eExpansions.GrapplerPlusId, "Orange Micro Grappler+"),
            (Apple2eExpansions.Uthernet2Id, "Uthernet II W5100 Ethernet"),
            (Apple2eExpansions.MouseId, "AppleMouse II"),
            (Apple2eExpansions.SilentypeId, "Apple Silentype"),
        ];

        foreach ((string id, string label) in allCards)
        {
            if (!usedElsewhere.Contains(id)) options.Add(new(id, label));
        }
        return options;
    }

    private Apple2eSlotCardPresentation BuildSlotPresentation(int slot)
    {
        string? cardId = _session.GetSlotCardId(slot);
        if (cardId is null)
            return new(null, Loc.GetString("Apple2_SlotEmptyOption"), Loc.GetString("Apple2_SlotEmptySummary"), string.Empty, null, false);

        return cardId switch
        {
            "disk2" => new(Apple2eCardDetailsKind.Disk2, "Disk II 5.25\"", $"{Drive1Label} / {Drive2Label}",
                $"P5: {_session.Disk2FirmwareStatus.P5Name ?? "None"} · P6: {_session.Disk2FirmwareStatus.P6Name ?? "None"}",
                null, true),
            Apple2eExpansions.ProDosHddId => new(Apple2eCardDetailsKind.ProDosHardDisk, "ProDOS Hard Disk", HardDiskLabel,
                "Built-in ProDOS block driver", _session.HardDiskPath, true),
            Apple2eExpansions.MockingboardId => new(Apple2eCardDetailsKind.Mockingboard, "Mockingboard C",
                "Dual 6522 VIA + Dual AY-3-8910 PSG", "No ROM required", null, false),
            Apple2eExpansions.JoyportId => new(Apple2eCardDetailsKind.Joyport, "Sirius Joyport",
                "Dual Atari/Apple Joystick", "No ROM required", null, false),
            Apple2eExpansions.SuperSerialId => new(Apple2eCardDetailsKind.SuperSerial, "Super Serial Card",
                "6551 ACIA RS-232", "341-0065 ROM", _session.SuperSerialRomPath, true),
            Apple2eExpansions.MemoryExpansionId => new(Apple2eCardDetailsKind.MemoryExpansion, "Memory Expansion 1 MiB",
                "Slinky 1 MiB RAM", "341-0344A ROM", _session.MemoryExpansionRomPath, true),
            Apple2eExpansions.ClockId => new(Apple2eCardDetailsKind.Clock, "Thunderclock Plus",
                "ProDOS Real-Time Clock", "TimeMaster ROM", _session.ClockRomPath, true),
            Apple2eExpansions.Z80Id => new(Apple2eCardDetailsKind.Z80SoftCard, "Z-80 SoftCard",
                "CP/M 2.2 Coprocessor", "No ROM required", null, false),
            Apple2eExpansions.PrinterId => new(Apple2eCardDetailsKind.ParallelPrinter, "Parallel Printer",
                "Centronics FX-80", "256 B PROM", _session.ParallelPrinterRomPath, true),
            Apple2eExpansions.GrapplerPlusId => new(Apple2eCardDetailsKind.GrapplerPlus, "Grappler+ Parallel",
                "Graphics Printer Interface", "Grappler+ ROM", _session.GrapplerPlusRomPath, true),
            Apple2eExpansions.Uthernet2Id => new(Apple2eCardDetailsKind.Uthernet2, "Uthernet II",
                IsNetworkConsentGranted ? "Network enabled" : "Network consent required", "W5100 Ethernet", null, false),
            Apple2eExpansions.MouseId => new(Apple2eCardDetailsKind.Mouse, "AppleMouse II",
                "Mouse Interface", "2 KiB Mouse ROM", _session.MouseRomPath, true),
            Apple2eExpansions.SilentypeId => new(Apple2eCardDetailsKind.Silentype, "Apple Silentype",
                "Thermal Printer Interface", "2 KiB Silentype ROM", _session.SilentypeRomPath, true),
            _ => new(null, cardId, string.Empty, string.Empty, null, false)
        };
    }

    private void RefreshAllSlots()
    {
        foreach (var slot in SlotCards) slot.Refresh();
        OnPropertyChanged(nameof(DiskDrivesEnabled));
        NotifyHardDisk();
    }

    private void RefreshDiskProperties()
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

    private void NotifyHardDisk()
    {
        OnPropertyChanged(nameof(IsHardDiskCardInstalled));
        OnPropertyChanged(nameof(HasHardDiskImage));
        OnPropertyChanged(nameof(IsHardDiskUnsaved));
        OnPropertyChanged(nameof(HardDiskLabel));
        OnPropertyChanged(nameof(HardDisk));
        OnPropertyChanged(nameof(HardDiskError));
    }

    protected override void OnDisposing()
    {
        _session.PrinterChanged -= OnSessionPrinterChanged;
        _settings.SettingsChanged -= OnSettingsChanged;
        _audioPlayer.Dispose();
        base.OnDisposing();
    }
}
