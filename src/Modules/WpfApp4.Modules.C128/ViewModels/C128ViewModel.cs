using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.C128;
using WpfApp4.Modules.C128.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.C128.ViewModels;

public sealed partial class C128ViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorVideoConnection, IEmulatorJoystickController,
    IEmulatorOnScreenKeyboard, IEmulatorCartridgeController, IEmulatorPortsController,
    IEmulatorDiskDrives, IEmulatorPrinterController, IEmulatorPrinterNotifications, IPrinterExpansionHost, IEmulatorSerialHost
{
    private readonly C128EmulatorSession _session;
    private readonly WinMmPcmPlayer _audio;
    private readonly IUserSettingsService _settings;
    private CultureInfo? _lastDriveCulture;

    public C128ViewModel(C128EmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null, IGamepadInputService? gamepad = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null, IPrintoutFullScreenService? printoutFullScreenService = null)
        : base(session, settings, localization, C128Module.ModuleId, "Nav_C128", "0000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _audio = new(session.ReadAudioSamples, C128EmulatorSession.AudioSampleRate, "C128-Audio");
        ApplyAudioSettings(settings.Current);
        settings.SettingsChanged += OnSettingsChanged;
        VideoChoices = [new("40-column", localization.GetString("C128_Video40")), new("80-column", localization.GetString("C128_Video80"))];
        if (gamepad is not null) session.HostJoystickForPort = port => ReadGamepadPort(gamepad, port);

        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localization, () => true);

        Printout = new PrintoutPreviewViewModel(this, localization, printoutFullScreenService);
        PrinterPanel = new PrinterPanelViewModel(this, localization,
            [.. PrinterProfiles.For(PrinterTransport.Iec).Select(p => new PrinterPanelChoice(p.Id, p.Name))],
            SetPrinterPanelSelection, "C128Printer", C128Module.ModuleId, titleKey: "Emulator_PrinterTitle");
        _session.PrinterChanged += OnSessionPrinterChanged;

        _driveTypeChoices = BuildDriveTypeChoices(localization);
        _lastDriveCulture = localization.CurrentCulture;
        Drives = [.. Enumerable.Range(0, 4).Select(i => new C128DriveSlotViewModel(this, i))];
        Refresh();
    }

    public override string StateFileExtension => ".c128state";
    public override string InputLabel => Loc.GetString("C128_Input");
    protected override bool CanStepFrame => _session.HasValidRoms;
    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audio.Start();
    protected override void StopAudio() => _audio.Stop();
    protected override void SetAudioPaused(bool paused) => _audio.SetPaused(paused);
    protected override void OnDisposing()
    {
        _session.HostJoystickForPort = null;
        _session.PrinterChanged -= OnSessionPrinterChanged;
        PrinterPanel.Dispose();
        Serial.Dispose();
        _settings.SettingsChanged -= OnSettingsChanged;
        _audio.Dispose();
        base.OnDisposing();
    }

    private void OnSettingsChanged(object? sender, UserSettings settings) => ApplyAudioSettings(settings);

    private void ApplyAudioSettings(UserSettings settings) => _audio.UpdateSettings(settings.AudioDeviceId,
        settings.AudioVolumePercent, settings.AudioMuted, settings.AudioOutputChannelMode,
        settings.AudioOutputSampleRate, settings.AudioOutputBufferMs);
    protected override string DescribeUnavailableProfile(string profileId) => Loc.GetString("C128_RomMissing");
    public string RomStatus => Loc.GetString(_session.HasValidRoms ? "C128_RomReady" : "C128_RomMissing");
    public IReadOnlyList<string> VideoConnectionOptions { get; } = ["40-column", "80-column"];
    public sealed record VideoChoice(string Id, string Label);
    public sealed record C128DriveTypeChoice(C128DriveType Type, string Label);

    private IReadOnlyList<C128DriveTypeChoice> _driveTypeChoices;
    internal IReadOnlyList<C128DriveTypeChoice> DriveTypeChoices => _driveTypeChoices;
    public IReadOnlyList<C128DriveSlotViewModel> Drives { get; }
    [ObservableProperty]
    public partial string? DriveError { get; set; }

    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;
    public override PrintoutPreviewViewModel Printout { get; }
    public override PrinterPanelViewModel PrinterPanel { get; }
    public PrinterStatus? PrinterStatus => _session.PrinterStatus;
    public event EventHandler? PrinterChanged;

    public bool SetPrinter(string profileId, bool attached)
    {
        if (string.IsNullOrEmpty(profileId) || PrinterProfiles.Find(profileId) is not { } profile) return false;
        bool ok = attached
            ? _session.SetPrinter(profile.Id)
            : _session.PrinterStatus?.ProfileId != profile.Id || _session.SetPrinter(null);
        PrinterPanel.Refresh();
        return ok;
    }

    private bool SetPrinterPanelSelection(string? profileId)
    {
        bool ok = string.IsNullOrEmpty(profileId) ? _session.SetPrinter(null) : SetPrinter(profileId, true);
        PrinterPanel.Refresh();
        return ok;
    }

    private void OnSessionPrinterChanged(object? sender, EventArgs e)
    {
        PrinterChanged?.Invoke(this, EventArgs.Empty);
        PrinterPanel.Refresh();
    }

    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();
    public byte[] RawPrintout() => _session.RawPrintout();
    public void ClearPrintout()
    {
        _session.ClearPrintout();
        PrinterPanel.Refresh();
    }

    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives =>
    [
        .. Enumerable.Range(0, 4).Select(i => new EmulatorDiskDriveStatus(i, _session.GetDrivePath(i), _session.IsDriveWritable(i), false))
    ];

    public bool SaveDisk(int driveIndex = 0) => driveIndex is >= 0 and < 4 && _session.IsDriveWritable(driveIndex);

    public IReadOnlyList<VideoChoice> VideoChoices { get; }
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("iec", "IEC Serial (Fast/Burst)", MachinePortKind.Iec, MachinePortGroup.CommodoreBus, "6-pin DIN (1541 / 1571 Fast/Burst IEC / IEC Printer)"),
        new("user-port", "User Port", MachinePortKind.UserPort, MachinePortGroup.SerialParallel, "24-pin edge (RS-232 / parallel)"),
        new("joy1", "Joy 1", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Control Port 1", IsHotPlugSupported: true),
        new("joy2", "Joy 2", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Control Port 2", IsHotPlugSupported: true),
        new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.CommodoreBus, "6-pin edge (1530 Datasette)"),
        new("rgbi-80", "RGBI 80-col", MachinePortKind.Video, MachinePortGroup.CoreAv, "DE-9 RGBI (VDC 80-column)"),
        new("composite-audio", "Composite / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "8-pin DIN (VIC-IIe 40-col Composite / Audio) + RF")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("cartridge-reu", "Cartridge / REU Slot", MachinePortKind.Cartridge, MachinePortGroup.CommodoreBus, "44-pin Expansion Port (Cartridge / REU)")
    ];
    public IReadOnlyList<string> OnScreenKeyIds { get; } = [.. Enum.GetNames<C128ExtendedKey>(), "CapsLock"];
    [ObservableProperty]
    public partial bool IsOnScreenKeyboardVisible { get; set; } = true;

    public bool PressOnScreenKey(string keyId) => _session.PressExtendedKey(keyId);

    [RelayCommand]
    private void PressExtendedKey(string keyId) => _ = PressOnScreenKey(keyId);

    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    [ObservableProperty]
    public partial string CartridgeName { get; set; } = string.Empty;
    [ObservableProperty]
    public partial bool HasTape { get; set; }
    [ObservableProperty]
    public partial string TapeName { get; set; } = string.Empty;

    public bool InsertCartridge(string filePath) { bool ok = _session.InsertCartridge(filePath); Refresh(); return ok; }
    public bool EjectCartridge() { bool ok = _session.EjectCartridge(); Refresh(); return ok; }
    public override bool LoadTape(string filePath) { bool ok = _session.LoadTape(filePath); Refresh(); return ok; }
    public override bool TapeControl(string action) { bool ok = _session.TapeControl(action); Refresh(); return ok; }

    [RelayCommand]
    private void BrowseCartridge()
    {
        OpenFileDialog dialog = new() { Title = Loc.GetString("Emulator_CartridgeBrowseTitle"), Filter = Loc.GetString("C128_CartridgeFilter") };
        if (FileDialogs.Show(dialog)) _ = InsertCartridge(dialog.FileName);
    }

    [RelayCommand]
    private void EjectMountedCartridge() => _ = EjectCartridge();

    [RelayCommand]
    private void BrowseTape()
    {
        OpenFileDialog dialog = new() { Title = Loc.GetString("Cbm_InsertTapeButton"), Filter = Loc.GetString("Cbm_TapeFilter") };
        if (FileDialogs.Show(dialog)) _ = LoadTape(dialog.FileName);
    }

    [RelayCommand]
    private void NewTape()
    {
        SaveFileDialog dialog = new() { Title = Loc.GetString("Cbm_NewTapeButton"), Filter = Loc.GetString("C128_TapeSaveFilter"), DefaultExt = ".tap", OverwritePrompt = false };
        if (FileDialogs.Show(dialog)) { _ = _session.CreateTape(dialog.FileName); Refresh(); }
    }

    [RelayCommand]
    private void ControlTape(string action) => _ = TapeControl(action);

    [RelayCommand]
    private void EjectTape() => _ = TapeControl("eject");
    public int GamepadPort
    {
        get => _session.HostJoystickPort;
        set
        {
            if (value is not (1 or 2)) return;
            _session.HostJoystickPort = value;
            OnPropertyChanged();
        }
    }

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire) =>
        _session.SetJoystick(port, ToButtons(up, down, left, right, fire));

    private static JoystickButtons ToButtons(bool up, bool down, bool left, bool right, bool fire) =>
        (up ? JoystickButtons.Up : 0) | (down ? JoystickButtons.Down : 0) | (left ? JoystickButtons.Left : 0)
        | (right ? JoystickButtons.Right : 0) | (fire ? JoystickButtons.Fire : 0);

    private JoystickButtons ReadGamepadPort(IGamepadInputService gamepad, int port)
    {
        UserSettings settings = _settings.Current;
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: _session.HostJoystickPort, machineKey: C128Module.ModuleId);
        GamepadState pad = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: _session.HostJoystickPort, machineKey: C128Module.ModuleId);
        if (!pad.IsConnected) return JoystickButtons.None;

        IReadOnlyDictionary<string, string>? joyMap = GamepadBindingEvaluator.ResolveMappings(
            settings, assignment, "joystick-1btn");
        return ToButtons(
            GamepadBindingEvaluator.IsActionPressed(joyMap, "Up", "DPadUp", pad) || pad.LeftThumbY > 0.5,
            GamepadBindingEvaluator.IsActionPressed(joyMap, "Down", "DPadDown", pad) || pad.LeftThumbY < -0.5,
            GamepadBindingEvaluator.IsActionPressed(joyMap, "Left", "DPadLeft", pad) || pad.LeftThumbX < -0.5,
            GamepadBindingEvaluator.IsActionPressed(joyMap, "Right", "DPadRight", pad) || pad.LeftThumbX > 0.5,
            GamepadBindingEvaluator.IsActionPressed(joyMap, "Fire", "A", pad));
    }
    public string VideoConnection => _session.Display80 ? VideoConnectionOptions[1] : VideoConnectionOptions[0];

    public string SelectedVideoConnection
    {
        get => VideoConnection;
        set => _ = SetVideoConnection(value);
    }

    public bool SetVideoConnection(string value)
    {
        int index = VideoConnectionOptions.ToList().FindIndex(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        _session.SetDisplay80(index == 1);
        OnPropertyChanged(nameof(SelectedVideoConnection));
        OnPropertyChanged(nameof(VideoConnection));
        InvalidateFrame();
        Present();
        return true;
    }

    [ObservableProperty]
    public partial bool HasDisk { get; set; }

    [ObservableProperty]
    public partial string DiskName { get; set; } = string.Empty;

    private string? _cpuName;

    protected override void OnMachineTick() => Refresh();

    private void Refresh()
    {
        if (!Equals(_lastDriveCulture, Loc.CurrentCulture))
        {
            _driveTypeChoices = BuildDriveTypeChoices(Loc);
            _lastDriveCulture = Loc.CurrentCulture;
        }
        var media = _session.MediaInUse;
        var disk = media.FirstOrDefault(item => item.Slot == "disk8");
        var tape = media.FirstOrDefault(item => item.Slot == "tape");
        var cart = media.FirstOrDefault(item => item.Slot == "cartridge");
        HasDisk = disk.Path is not null;
        DiskName = disk.Path is { } diskPath ? Path.GetFileName(diskPath) : Loc.GetString("C128_NoDisk");
        HasTape = tape.Path is not null;
        TapeName = tape.Path is { } tapePath ? Path.GetFileName(tapePath) : Loc.GetString("Cbm_NoTape");
        CartridgeName = cart.Path is null ? Loc.GetString("Emulator_NoCartridge") : Path.GetFileName(cart.Path);
        if (_cartridgeInserted != IsCartridgeInserted) { _cartridgeInserted = IsCartridgeInserted; OnPropertyChanged(nameof(IsCartridgeInserted)); }
        string cpu = _session.CpuArchitecture;
        if (_cpuName != cpu)
        {
            _cpuName = cpu;
            OnPropertyChanged(nameof(CpuArchitecture));
        }
        for (int i = 0; i < Drives.Count; i++) Drives[i].Refresh();
        DriveError = _session.LastError;
        OnPropertyChanged(nameof(RomStatus));
        OnPropertyChanged(nameof(SelectedVideoConnection));
    }

    private bool _cartridgeInserted;

    public bool SetDriveType(int slotIndex, C128DriveType type)
    {
        bool ok = _session.SetDriveType(slotIndex, type);
        Refresh();
        return ok;
    }

    internal void BrowseDiskForSlot(int slotIndex)
    {
        OpenFileDialog dialog = new()
        {
            Title = Loc.GetString("C128_Insert"),
            Filter = Loc.GetString("C128_DiskFilter"),
            InitialDirectory = SampleDirectoryLocator.Resolve("c64") ?? string.Empty
        };
        if (FileDialogs.Show(dialog)) _ = InsertDisk(dialog.FileName, slotIndex);
    }

    [RelayCommand]
    private void BrowseDisk() => BrowseDiskForSlot(0);

    [RelayCommand]
    private void EjectMountedDisk() => _ = EjectDisk();

    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        bool ok = driveIndex is >= 0 and < 4 && _session.InsertDisk(filePath, driveIndex);
        Refresh();
        return ok;
    }

    public override bool EjectDisk(int driveIndex = 0)
    {
        bool ok = driveIndex is >= 0 and < 4 && _session.EjectDisk(driveIndex);
        Refresh();
        return ok;
    }

    private static IReadOnlyList<C128DriveTypeChoice> BuildDriveTypeChoices(ILocalizationService loc) =>
    [
        new(C128DriveType.None, loc.GetString("C128_DriveTypeNone")),
        new(C128DriveType.Hle1541, loc.GetString("C128_DriveTypeHle1541")),
        new(C128DriveType.Physical1571, loc.GetString("C128_DriveTypePhysical1571")),
        new(C128DriveType.Physical1541, loc.GetString("C128_DriveTypePhysical1541"))
    ];

    public sealed partial class C128DriveSlotViewModel : ObservableObject
    {
        private readonly C128ViewModel _owner;

        internal C128DriveSlotViewModel(C128ViewModel owner, int slotIndex)
        {
            _owner = owner;
            SlotIndex = slotIndex;
        }

        public int SlotIndex { get; }
        public int DeviceNumber => 8 + SlotIndex;
        public string DeviceLabel => _owner.Loc.Format("C128_DriveDeviceLabel", DeviceNumber);
        public IReadOnlyList<C128DriveTypeChoice> AvailableDriveTypes => _owner.DriveTypeChoices;

        public C128DriveType SelectedDriveType
        {
            get => _owner._session.GetDriveType(SlotIndex);
            set
            {
                if (value == _owner._session.GetDriveType(SlotIndex)) return;
                _ = _owner.SetDriveType(SlotIndex, value);
                OnPropertyChanged();
            }
        }

        public bool CanInsert => SelectedDriveType != C128DriveType.None;
        public bool HasDisk => _owner._session.GetDrivePath(SlotIndex) is not null;
        public string DiskName => SelectedDriveType == C128DriveType.None
            ? _owner.Loc.GetString("C128_DriveDisabled")
            : _owner._session.GetDrivePath(SlotIndex) is { } path
                ? Path.GetFileName(path)
                : _owner.Loc.GetString("C128_NoDisk");

        [RelayCommand(CanExecute = nameof(CanInsert))]
        private void Insert() => _owner.BrowseDiskForSlot(SlotIndex);

        [RelayCommand]
        private void Eject() => _ = _owner.EjectDisk(SlotIndex);

        internal void Refresh()
        {
            OnPropertyChanged(nameof(DeviceLabel));
            OnPropertyChanged(nameof(AvailableDriveTypes));
            OnPropertyChanged(nameof(SelectedDriveType));
            OnPropertyChanged(nameof(CanInsert));
            OnPropertyChanged(nameof(HasDisk));
            OnPropertyChanged(nameof(DiskName));
            InsertCommand.NotifyCanExecuteChanged();
        }
    }
}
