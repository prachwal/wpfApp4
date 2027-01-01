using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.CoCo;
using WpfApp4.Modules.CoCo.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.CoCo;

public sealed partial class CoCoViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorJoystickController, IEmulatorCartridgeController, IConsoleKeyHandler, IEmulatorCopyExpansions, IEmulatorPrinterController, IEmulatorSerialHost, IEmulatorDiskDrives, IEmulatorTapeWriter, IEmulatorPortsController
{
    private readonly CoCoEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly ExpansionSet<CoCoViewModel> _cocoExpansions;
    private readonly ExpansionSet<CoCoViewModel> _dragonExpansions;
    private ExpansionSet<CoCoViewModel> ExpansionsForProfile => _session.SelectedProfileId == CoCoMachine.Dragon32Profile
        ? _dragonExpansions : _cocoExpansions;
    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("serial", "Serial (RS-232 / Bit-banger)", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "4-pin DIN Bit-banger / RS-232 Pak"),
        new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "5-pin DIN 1500 baud Tape"),
        new("joy1", "Joy 1", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "6-pin DIN Analog Joystick Right", IsHotPlugSupported: true),
        new("joy2", "Joy 2", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "6-pin DIN Analog Joystick Left", IsHotPlugSupported: true),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "RF TV / Composite Video & DAC Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("cartridge", "Cartridge Slot", MachinePortKind.Cartridge, MachinePortGroup.ExpansionStorage, "40-pin Program Pak / Disk Controller Slot")
    ];
    public bool SerialAvailable => _session.SerialAvailable;

    public CoCoViewModel(
        CoCoEmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IGamepadInputService? gamepadInputService = null,
        IWindowFullscreenService? fullscreenService = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null)
        : base(session, settings, localization, CoCoModule.ModuleId, "Nav_CoCo", "0400", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _localization = localization;
        SerialLink link = new(serialDevices ?? []);
        session.SerialSocket.Link = link;
        Serial = new SerialPortViewModel(link, localization, () => SerialAvailable);
        _cocoExpansions = new(this, [CoCoExpansions.All[0], CoCoExpansions.All[2]], localization, () => OnPropertyChanged(nameof(Expansions)), () => _ = Reset());
        _dragonExpansions = new(this, [CoCoExpansions.All[1], CoCoExpansions.All[3]], localization, () => OnPropertyChanged(nameof(Expansions)), () => _ = Reset());

        if (gamepadInputService is not null)
        {
            _session.HostGamepadForPort = port => ReadGamepadPort(gamepadInputService, _settings.Current, port);
        }

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "CoCo-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public override string StateFileExtension => ".cocostate";
    public override string InputLabel => Loc.GetString("CoCo_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug6809");
    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public PrinterStatus? PrinterStatus => _session.PrinterStatus;
    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);
    public void ClearPrintout() => _session.ClearPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();
    public byte[] RawPrintout() => _session.RawPrintout();
    public bool DiskControllerAttached => _session.DiskControllerAttached;
    public IReadOnlyList<EmulatorExpansion> Expansions => ExpansionsForProfile.Expansions;
    public IReadOnlyList<string> CopyExpansionIds => ExpansionsForProfile.CopyExpansionIds;
    public bool SetExpansionAttached(string id, bool attached) => ExpansionsForProfile.SetAttached(id, attached);
    public bool Rs232Attached => _session.Rs232Attached;
    public bool SetRs232Pak(bool attached) => _session.SetRs232Pak(attached);
    public bool MaplinAttached => _session.MaplinAttached;
    public bool SetMaplinSerial(bool attached)
    {
        bool result = _session.SetMaplinSerial(attached);
        OnPropertyChanged(nameof(SerialAvailable));
        return result;
    }
    public bool SetDiskController(bool attached)
    {
        bool result = _session.SetDiskController(attached);
        OnPropertyChanged(nameof(DiskControllerAttached));
        OnPropertyChanged(nameof(MediaError));
        NotifyDisksChanged();
        return result;
    }

    public bool IsDisk0Inserted => _session.DiskPath(0) is not null;
    public bool IsDisk1Inserted => _session.DiskPath(1) is not null;
    public string Disk0Name => _session.DiskPath(0) is { } path ? Path.GetFileName(path) : Loc.GetString("CoCo_NoDisk");
    public string Disk1Name => _session.DiskPath(1) is { } path ? Path.GetFileName(path) : Loc.GetString("CoCo_NoDisk");
    private void NotifyDisksChanged()
    {
        OnPropertyChanged(nameof(IsDisk0Inserted)); OnPropertyChanged(nameof(IsDisk1Inserted));
        OnPropertyChanged(nameof(Disk0Name)); OnPropertyChanged(nameof(Disk1Name));
    }
    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        bool result = _session.InsertDisk(filePath, driveIndex);
        NotifyDisksChanged(); OnPropertyChanged(nameof(MediaError));
        return result;
    }
    public override bool EjectDisk(int driveIndex = 0)
    {
        bool result = _session.EjectDisk(driveIndex);
        NotifyDisksChanged(); OnPropertyChanged(nameof(MediaError));
        return result;
    }

    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives => _session.DiskDrives;
    public bool SaveDisk(int driveIndex = 0)
    {
        bool result = _session.SaveDisk(driveIndex);
        NotifyDisksChanged(); OnPropertyChanged(nameof(MediaError));
        return result;
    }
    private void BrowseDisk(int drive)
    {
        OpenFileDialog dialog = new() { Title = Loc.GetString("CoCo_DiskBrowseTitle"), Filter = Loc.GetString("CoCo_DiskFilter"), CheckFileExists = true };
        if (FileDialogs.Show(dialog)) _ = InsertDisk(dialog.FileName, drive);
    }
    [RelayCommand] private void InsertDisk0() => BrowseDisk(0);
    [RelayCommand] private void InsertDisk1() => BrowseDisk(1);
    [RelayCommand] private void EjectDisk0() => _ = EjectDisk(0);
    [RelayCommand] private void EjectDisk1() => _ = EjectDisk(1);
    [RelayCommand] private void ToggleDiskController() => _ = SetExpansionAttached(
        _session.SelectedProfileId == CoCoMachine.Dragon32Profile ? CoCoExpansions.DragonDiskId : CoCoExpansions.CoCoDiskId,
        !DiskControllerAttached);
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("CoCo_NoCartridge");
    public bool IsTapeLoaded => _session.TapePath is not null;
    public string TapeName => _session.TapePath is { } path ? Path.GetFileName(path) : Loc.GetString("CoCo_NoTape");

    public override bool LoadTape(string filePath)
    {
        bool result = _session.LoadTape(filePath);
        NotifyTapeChanged();
        return result;
    }

    public override bool TapeControl(string action)
    {
        bool result = _session.TapeControl(action);
        NotifyTapeChanged();
        return result;
    }

    public bool SaveTape(string filePath) => _session.SaveTape(filePath);

    private void NotifyTapeChanged()
    {
        OnPropertyChanged(nameof(IsTapeLoaded));
        OnPropertyChanged(nameof(TapeName));
        OnPropertyChanged(nameof(MediaError));
    }

    [RelayCommand]
    private void BrowseTape()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("CoCo_TapeBrowseTitle"),
            Filter = _localization.GetString("CoCo_TapeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) _ = LoadTape(dialog.FileName);
    }

    [RelayCommand]
    private void ControlTape(string action) => _ = TapeControl(action);
    public string? MediaError => _session.LastError == "CoCo_Rs232RomRequired" ? Loc.GetString("CoCo_Rs232RomRequired")
        : _session.LastError == MediaInUseException.MessageKey && _session.CartridgePath is { } path
        ? MediaInUseException.Describe(_session.LastError, path, _localization)
        : _session.LastError;
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];
    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port is not (1 or 2))
        {
            return false;
        }

        JoystickButtons buttons = (up ? JoystickButtons.Up : 0)
            | (down ? JoystickButtons.Down : 0)
            | (left ? JoystickButtons.Left : 0)
            | (right ? JoystickButtons.Right : 0)
            | (fire ? JoystickButtons.Fire : 0);
        _session.SetRemoteButtons(port, buttons);
        return true;
    }

    public bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0)
        {
            return false;
        }
        return PcKeyWpfMapper.ForwardKeyDown(_session, key, modifiers);
    }

    public void HandleKeyUp(Key key)
    {
        PcKeyWpfMapper.ForwardKeyUp(_session, key);
    }

    public void ReleaseKeys()
    {
        _session.ReleaseAllKeys();
        _session.SetKeyboardButtons(1, JoystickButtons.None);
    }

    public bool InsertCartridge(string filePath)
    {
        bool result = _session.InsertCartridge(filePath);
        OnPropertyChanged(nameof(IsCartridgeInserted));
        OnPropertyChanged(nameof(CartridgeName));
        OnPropertyChanged(nameof(MediaError));
        return result;
    }

    public bool EjectCartridge()
    {
        bool result = _session.EjectCartridge();
        OnPropertyChanged(nameof(IsCartridgeInserted));
        OnPropertyChanged(nameof(CartridgeName));
        OnPropertyChanged(nameof(MediaError));
        return result;
    }

    [RelayCommand]
    private void BrowseCartridge()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("CoCo_CartridgeBrowseTitle"),
            Filter = _localization.GetString("CoCo_CartridgeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog))
        {
            _ = InsertCartridge(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectCartridgeCommand() => _ = EjectCartridge();

    private static JoystickButtons ReadGamepadPort(IGamepadInputService gamepad, UserSettings settings, int port)
    {
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: 1, machineKey: CoCoModule.ModuleId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: 1, machineKey: CoCoModule.ModuleId);
        if (!state.IsConnected)
        {
            return JoystickButtons.None;
        }

        IReadOnlyDictionary<string, string>? joyMap = GamepadBindingEvaluator.ResolveMappings(
            settings, assignment, "joystick-1btn");
        bool fire = GamepadBindingEvaluator.IsActionPressed(joyMap, "Fire", "A", state, threshold: 0.5)
            || (joyMap?.ContainsKey("Fire") != true && GamepadBindingEvaluator.IsPressed("B", state, threshold: 0.5));

        JoystickButtons buttons = JoystickButtons.None;
        if (GamepadBindingEvaluator.IsActionPressed(joyMap, "Up", "DPadUp", state, threshold: 0.5) || state.LeftThumbY >= 0.5) buttons |= JoystickButtons.Up;
        if (GamepadBindingEvaluator.IsActionPressed(joyMap, "Down", "DPadDown", state, threshold: 0.5) || state.LeftThumbY <= -0.5) buttons |= JoystickButtons.Down;
        if (GamepadBindingEvaluator.IsActionPressed(joyMap, "Left", "DPadLeft", state, threshold: 0.5) || state.LeftThumbX <= -0.5) buttons |= JoystickButtons.Left;
        if (GamepadBindingEvaluator.IsActionPressed(joyMap, "Right", "DPadRight", state, threshold: 0.5) || state.LeftThumbX >= 0.5) buttons |= JoystickButtons.Right;
        if (fire) buttons |= JoystickButtons.Fire;
        return buttons;
    }

    private void OnSettingsChanged(object? sender, UserSettings settings) => UpdateAudioSettings(settings);

    private void UpdateAudioSettings(UserSettings settings) =>
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    protected override void OnMachineTick()
    {
        Serial.Refresh();
        OnPropertyChanged(nameof(SerialAvailable));
        OnPropertyChanged(nameof(Expansions));
        OnPropertyChanged(nameof(CopyExpansionIds));
    }

    protected override void OnDisposing()
    {
        Serial.Dispose();
        _ = _session.StopWavRecording();
        _session.HostGamepad = null;
        _session.HostGamepadForPort = null;
        _audioPlayer.Dispose();
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }
}
