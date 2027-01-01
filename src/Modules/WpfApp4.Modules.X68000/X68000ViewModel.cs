using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.X68000;
using WpfApp4.Modules.X68000.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.X68000;

public sealed partial class X68000ViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorSerialHost, IEmulatorJoystickController, IEmulatorDiskDrives, IEmulatorPortsController
{
    private readonly X68000EmulatorSession _session;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("serial", "Serial (RS-232)", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "DB-25 RS-232C (Z8530 SCC)"),
        new("parallel", "Parallel (Centronics)", MachinePortKind.Parallel, MachinePortGroup.SerialParallel, "36-pin Centronics Printer"),
        new("joy1", "Joy 1", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 MSX-standard Joystick Port 1", IsHotPlugSupported: true),
        new("joy2", "Joy 2", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 MSX-standard Joystick Port 2", IsHotPlugSupported: true),
        new("sasi-scsi", "SASI / SCSI", MachinePortKind.HardDisk, MachinePortGroup.ExpansionStorage, "SASI / SCSI Hard Disk Port"),
        new("floppy", "Floppy", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "Dual 5.25\" / External Floppy"),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "DB-15 Analog RGB + YM2151 OPM / ADPCM Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("expansion", "Expansion Slots", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "2x X68000 I/O Expansion Slots")
    ];

    public X68000ViewModel(X68000EmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null, IWindowFullscreenService? fullscreenService = null,
        IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, "x68000", "Nav_X68000", "697284", fullscreenService)
    {
        _session = session; _settings = settings;
        _audioPlayer = new WinMmPcmPlayer(session.ReadStereoSamples, X68000Opm.SampleRate, "X68000-Audio", 2);
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
        if (gamepadInputService is not null)
            _session.HostGamepad = () => ReadGamepad(gamepadInputService, _settings.Current);
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localization, () => true);
    }
    public override string StateFileExtension => ".x68kstate";
    public override string InputLabel => Loc.GetString("X68000_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug68000");
    public string FirmwareStatus => Loc.GetString(_session.HasIplRom ? "X68000_IplReady" : _session.InvalidIplRom ? "X68000_IplInvalid" : "X68000_IplMissing");
    public string CharacterRomStatus => Loc.GetString(_session.HasCgRom ? "X68000_CgRomReady" : _session.InvalidCgRom ? "X68000_CgRomInvalid" : "X68000_CgRomMissing");
    public string IplRomName => _session.IplRomPath is { } path ? Path.GetFileName(path) : Loc.GetString("X68000_RomNoneSelected");
    public string CgRomName => _session.CgRomPath is { } path ? Path.GetFileName(path) : Loc.GetString("X68000_RomNoneSelected");
    [ObservableProperty]
    public partial string RomSelectionError { get; set; } = string.Empty;
    public IReadOnlyList<int> JoystickPorts => _session.JoystickPorts;
    public string? JoystickUnavailableReason => null;
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives => _session.DiskDrives;
    public string? MediaError => _session.LastMediaError;
    public override EmulatorRuntimeStatus GetStatus() => base.GetStatus() with { MountedDiskPath = _session.MountedDiskPath };
    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        bool result = _session.InsertDisk(filePath, driveIndex); NotifyMedia(); return result;
    }
    public override bool EjectDisk(int driveIndex = 0)
    {
        bool result = _session.EjectDisk(driveIndex); NotifyMedia(); return result;
    }
    public bool SaveDisk(int driveIndex = 0) => _session.SaveDisk(driveIndex);
    private void NotifyMedia() { OnPropertyChanged(nameof(DiskDrives)); OnPropertyChanged(nameof(MediaError)); }
    [RelayCommand]
    private void InsertDrive(int driveIndex)
    {
        OpenFileDialog dialog = new() { Title = Loc.GetString("X68000_DiskBrowseTitle"),
            Filter = Loc.GetString("X68000_DiskFilter"), CheckFileExists = true };
        if (FileDialogs.Show(dialog)) InsertDisk(dialog.FileName, driveIndex);
    }
    [RelayCommand]
    private void EjectDrive(int driveIndex) => EjectDisk(driveIndex);
    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);
    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire) =>
        _session.SetJoystick(port, up, down, left, right, fire);

    [RelayCommand]
    private void BrowseIplRom() => BrowseRom("X68000_IplBrowseTitle", "X68000_IplFilter", _session.SelectIplRom);

    [RelayCommand]
    private void BrowseCgRom() => BrowseRom("X68000_CgRomBrowseTitle", "X68000_CgRomFilter", _session.SelectCgRom);

    private void BrowseRom(string titleKey, string filterKey, Func<string, bool> selectRom)
    {
        OpenFileDialog dialog = new() { Title = Loc.GetString(titleKey), Filter = Loc.GetString(filterKey), CheckFileExists = true };
        if (!FileDialogs.Show(dialog)) return;
        if (!selectRom(dialog.FileName))
        {
            RomSelectionError = Loc.GetString("X68000_RomInvalid");
            return;
        }
        RomSelectionError = string.Empty;
        OnPropertyChanged(nameof(FirmwareStatus));
        OnPropertyChanged(nameof(CharacterRomStatus));
        OnPropertyChanged(nameof(IplRomName));
        OnPropertyChanged(nameof(CgRomName));
    }
    protected override bool CanStepFrame => _session.HasIplRom;
    protected override void OnDisposing()
    {
        _session.HostGamepad = null;
        Serial.Dispose();
        _audioPlayer.Dispose();
        _session.StopWavRecording();
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }

    private void OnSettingsChanged(object? sender, UserSettings settings) => UpdateAudioSettings(settings);
    private void UpdateAudioSettings(UserSettings settings) => _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    private static GamepadButtons ReadGamepad(IGamepadInputService gamepad, UserSettings settings)
    {
        double deadzone = Math.Clamp(settings.ControllerDeadzonePercent, 0, 50) / 100.0;
        GamepadState state = gamepad.GetState(settings.ControllerSlotIndex, deadzone);
        return MapGamepad(settings, state);
    }

    internal static GamepadButtons MapGamepad(UserSettings settings, GamepadState state)
    {
        if (!state.IsConnected) return GamepadButtons.None;
        IReadOnlyDictionary<string, string>? mappings = settings.ControllerTargetMappings.GetValueOrDefault("joystick-1btn");
        if (mappings is null && settings.ControllerTargetProfileId.Equals("joystick-1btn", StringComparison.OrdinalIgnoreCase))
            mappings = settings.ControllerMappings;

        GamepadButtons buttons = 0;
        if (IsMappedInputPressed(mappings, "Up", "DPadUp", state) || state.LeftThumbY >= 0.45) buttons |= GamepadButtons.DPadUp;
        if (IsMappedInputPressed(mappings, "Down", "DPadDown", state) || state.LeftThumbY <= -0.45) buttons |= GamepadButtons.DPadDown;
        if (IsMappedInputPressed(mappings, "Left", "DPadLeft", state) || state.LeftThumbX <= -0.45) buttons |= GamepadButtons.DPadLeft;
        if (IsMappedInputPressed(mappings, "Right", "DPadRight", state) || state.LeftThumbX >= 0.45) buttons |= GamepadButtons.DPadRight;
        if (IsMappedInputPressed(mappings, "Fire", "A", state)) buttons |= GamepadButtons.A;
        return buttons;
    }

    private static bool IsMappedInputPressed(IReadOnlyDictionary<string, string>? mappings, string action, string defaultBinding,
        GamepadState state)
    {
        string binding = mappings is not null && mappings.TryGetValue(action, out string? configured) && !string.IsNullOrWhiteSpace(configured)
            ? configured
            : defaultBinding;
        GamepadButtons buttons = state.Buttons;
        return binding switch
        {
            "A" => (buttons & GamepadButtons.A) != 0,
            "B" => (buttons & GamepadButtons.B) != 0,
            "X" => (buttons & GamepadButtons.X) != 0,
            "Y" => (buttons & GamepadButtons.Y) != 0,
            "LB" => (buttons & GamepadButtons.LeftShoulder) != 0,
            "RB" => (buttons & GamepadButtons.RightShoulder) != 0,
            "Start" => (buttons & GamepadButtons.Start) != 0,
            "Back" => (buttons & GamepadButtons.Back) != 0,
            "L3" => (buttons & GamepadButtons.LeftThumb) != 0,
            "R3" => (buttons & GamepadButtons.RightThumb) != 0,
            "DPadUp" => (buttons & GamepadButtons.DPadUp) != 0,
            "DPadDown" => (buttons & GamepadButtons.DPadDown) != 0,
            "DPadLeft" => (buttons & GamepadButtons.DPadLeft) != 0,
            "DPadRight" => (buttons & GamepadButtons.DPadRight) != 0,
            "LT" => state.LeftTrigger >= 0.5,
            "RT" => state.RightTrigger >= 0.5,
            "LStickUp" => state.LeftThumbY >= 0.5,
            "LStickDown" => state.LeftThumbY <= -0.5,
            "LStickLeft" => state.LeftThumbX <= -0.5,
            "LStickRight" => state.LeftThumbX >= 0.5,
            "RStickUp" => state.RightThumbY >= 0.5,
            "RStickDown" => state.RightThumbY <= -0.5,
            "RStickLeft" => state.RightThumbX <= -0.5,
            "RStickRight" => state.RightThumbX >= 0.5,
            _ => false
        };
    }
}
