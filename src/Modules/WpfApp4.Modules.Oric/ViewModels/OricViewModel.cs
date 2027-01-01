using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Oric.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Oric.ViewModels;

public sealed partial class OricViewModel : ProfileConfiguredRasterMachineViewModel,
    IEmulatorJoystickController, IEmulatorCartridgeController, IEmulatorProfileSelector, IConsoleKeyHandler, IEmulatorPrinterController,
    IEmulatorSerialHost, IEmulatorCopyExpansions, IEmulatorTapeWriter, IEmulatorDiskDrives, IEmulatorPortsController
{
    private readonly OricEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private string? _attemptedMediaPath;
    private IRelayCommand? _ejectCartridgeCommand;
    private readonly ExpansionSet<OricViewModel> _expansions;
    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("parallel", "Parallel (Printer)", MachinePortKind.Parallel, MachinePortGroup.SerialParallel, "20-pin IDC Centronics Printer"),
        new("serial", "Serial (ACIA)", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "6551 ACIA RS-232 Interface", IsAvailable: _session.SerialAttached),
        new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "7-pin DIN Tape Interface"),
        new("floppy", "Floppy (Microdisc)", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "Microdisc / Jasmin 3\" Floppy Interface"),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "5-pin DIN RGB / UHF RF + AY-3-8912 Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("expansion", "Expansion Bus", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "34-pin Rear Expansion Connector")
    ];
    public bool SerialAttached => _session.SerialAttached;
    public bool JasminAttached => _session.JasminAttached;
    public IReadOnlyList<EmulatorExpansion> Expansions => _expansions.Expansions;
    public IReadOnlyList<string> CopyExpansionIds => _expansions.CopyExpansionIds;
    public bool SetExpansionAttached(string id, bool attached) => _expansions.SetAttached(id, attached);
    public bool SetJasminAttached(bool attached)
    {
        bool result = _session.SetJasminAttached(attached);
        OnPropertyChanged(nameof(JasminAttached));
        NotifyMediaChanged();
        return result;
    }

    [RelayCommand]
    private void ToggleJasmin() => _ = SetExpansionAttached("jasmin", !JasminAttached);
    public bool SetSerialAttached(bool attached)
    {
        bool result = _session.SetSerialAttached(attached);
        OnPropertyChanged(nameof(SerialAttached));
        return result;
    }

    public OricViewModel(
        OricEmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, OricModule.ModuleId, "Nav_Oric", "BB80", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _localization = localization;
        if (gamepadInputService is not null)
        {
            _session.HostGamepadForPort = port => ReadGamepadPort(gamepadInputService, _settings.Current, port);
        }
        _expansions = new(this, OricExpansions.All, localization, () => OnPropertyChanged(nameof(Expansions)), () => _ = Reset());
        SerialLink link = new(serialDevices ?? []);
        session.SerialSocket.Link = link;
        Serial = new SerialPortViewModel(link, localization, () => SerialAttached);

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "Oric-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public override string StateFileExtension => ".oricstate";
    public PrinterStatus? PrinterStatus => _session.PrinterStatus;
    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);
    public void ClearPrintout() => _session.ClearPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();
    public byte[] RawPrintout() => _session.RawPrintout();
    public override string InputLabel => Loc.GetString("Oric_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug6502");

    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("Oric_NoCartridge");
    public bool IsDisk0Inserted => _session.DiskPath(0) is not null;
    public bool IsDisk1Inserted => _session.DiskPath(1) is not null;
    public bool IsDisk2Inserted => _session.DiskPath(2) is not null;
    public bool IsDisk3Inserted => _session.DiskPath(3) is not null;
    public string Disk0Name => _session.DiskPath(0) is { } path ? Path.GetFileName(path) : Loc.GetString("Oric_NoDisk");
    public string Disk1Name => _session.DiskPath(1) is { } path ? Path.GetFileName(path) : Loc.GetString("Oric_NoDisk");
    public string Disk2Name => _session.DiskPath(2) is { } path ? Path.GetFileName(path) : Loc.GetString("Oric_NoDisk");
    public string Disk3Name => _session.DiskPath(3) is { } path ? Path.GetFileName(path) : Loc.GetString("Oric_NoDisk");
    public bool IsTapeLoaded => _session.TapePath is not null;
    public string TapeName => _session.TapePath is { } path ? Path.GetFileName(path) : Loc.GetString("Oric_NoTape");
    public string? MediaError => _session.LastError == "Oric_JasminRomRequired" ? Loc.GetString("Oric_JasminRomRequired")
        : _session.LastError == MediaInUseException.MessageKey && (_attemptedMediaPath ?? _session.CartridgePath) is { } path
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
        _session.SetJoystick(port, buttons);
        return true;
    }

    public bool InsertCartridge(string filePath)
    {
        _attemptedMediaPath = filePath;
        bool result = _session.InsertCartridge(filePath);
        NotifyMediaChanged();
        return result;
    }

    public bool EjectCartridge()
    {
        _attemptedMediaPath = null;
        bool result = _session.EjectCartridge();
        NotifyMediaChanged();
        return result;
    }

    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        _attemptedMediaPath = filePath;
        bool result = _session.InsertDisk(filePath, driveIndex);
        NotifyMediaChanged();
        return result;
    }

    public override bool EjectDisk(int driveIndex = 0)
    {
        _attemptedMediaPath = null;
        bool result = _session.EjectDisk(driveIndex);
        NotifyMediaChanged();
        return result;
    }

    public override bool LoadTape(string filePath)
    {
        _attemptedMediaPath = filePath;
        bool result = _session.LoadTape(filePath);
        NotifyMediaChanged();
        return result;
    }

    public override bool TapeControl(string action) => _session.TapeControl(action);
    public bool SaveTape(string filePath) => _session.SaveTape(filePath);
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives => Enumerable.Range(0, JasminAttached ? 4 : 2)
        .Select(i => new EmulatorDiskDriveStatus(i, _session.DiskPath(i), _session.IsDiskWritable(i), false)).ToArray();
    public bool SaveDisk(int driveIndex = 0) => _session.IsDiskWritable(driveIndex);

    [RelayCommand]
    private void BrowseCartridge()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("Oric_CartridgeBrowseTitle"),
            Filter = _localization.GetString("Oric_CartridgeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog))
        {
            _ = InsertCartridge(dialog.FileName);
        }
    }

    public IRelayCommand EjectCartridgeCommand => _ejectCartridgeCommand ??= new RelayCommand(() => _ = EjectCartridge());

    [RelayCommand]
    private void InsertDisk0() => BrowseAndInsertDisk(0);

    [RelayCommand]
    private void EjectDisk0() => _ = EjectDisk(0);

    [RelayCommand]
    private void InsertDisk1() => BrowseAndInsertDisk(1);

    [RelayCommand]
    private void EjectDisk1() => _ = EjectDisk(1);

    [RelayCommand]
    private void InsertDisk2() => BrowseAndInsertDisk(2);

    [RelayCommand]
    private void EjectDisk2() => _ = EjectDisk(2);

    [RelayCommand]
    private void InsertDisk3() => BrowseAndInsertDisk(3);

    [RelayCommand]
    private void EjectDisk3() => _ = EjectDisk(3);

    [RelayCommand]
    private void BrowseTape()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("Oric_TapeBrowseTitle"),
            Filter = _localization.GetString("Oric_TapeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog))
        {
            _ = LoadTape(dialog.FileName);
        }
    }

    [RelayCommand]
    private void ControlTape(string action) => _ = TapeControl(action);

    private void BrowseAndInsertDisk(int driveIndex)
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.Format("Oric_DiskBrowseTitle", driveIndex),
            Filter = _localization.GetString("Oric_DiskFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog))
        {
            _ = InsertDisk(dialog.FileName, driveIndex);
        }
    }

    protected override void OnMachineTick()
    {
        Serial.Refresh();
        NotifyMediaChanged();
        OnPropertyChanged(nameof(SerialAttached));
        OnPropertyChanged(nameof(Expansions));
    }

    private void NotifyMediaChanged()
    {
        OnPropertyChanged(nameof(IsCartridgeInserted));
        OnPropertyChanged(nameof(CartridgeName));
        OnPropertyChanged(nameof(IsDisk0Inserted));
        OnPropertyChanged(nameof(Disk0Name));
        OnPropertyChanged(nameof(IsDisk1Inserted));
        OnPropertyChanged(nameof(Disk1Name));
        OnPropertyChanged(nameof(IsDisk2Inserted));
        OnPropertyChanged(nameof(Disk2Name));
        OnPropertyChanged(nameof(IsDisk3Inserted));
        OnPropertyChanged(nameof(Disk3Name));
        OnPropertyChanged(nameof(IsTapeLoaded));
        OnPropertyChanged(nameof(TapeName));
        OnPropertyChanged(nameof(MediaError));
    }

    public bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        _session.SetKey(key.ToString(), true);
        return true;
    }

    public void HandleKeyUp(Key key)
    {
        _session.SetKey(key.ToString(), false);
    }

    public void ReleaseKeys() { }

    private void OnSettingsChanged(object? sender, UserSettings settings) => UpdateAudioSettings(settings);

    private void UpdateAudioSettings(UserSettings settings) =>
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    private static JoystickButtons ReadGamepadPort(IGamepadInputService gamepad, UserSettings settings, int port)
    {
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: 1, machineKey: OricModule.ModuleId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: 1, machineKey: OricModule.ModuleId);
        if (!state.IsConnected)
        {
            return JoystickButtons.None;
        }

        IReadOnlyDictionary<string, string>? mappings = GamepadBindingEvaluator.ResolveMappings(
            settings, assignment, "joystick-1btn");

        JoystickButtons buttons = JoystickButtons.None;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Up", "DPadUp", state, threshold: 0.5) || state.LeftThumbY >= 0.5) buttons |= JoystickButtons.Up;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Down", "DPadDown", state, threshold: 0.5) || state.LeftThumbY <= -0.5) buttons |= JoystickButtons.Down;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Left", "DPadLeft", state, threshold: 0.5) || state.LeftThumbX <= -0.5) buttons |= JoystickButtons.Left;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Right", "DPadRight", state, threshold: 0.5) || state.LeftThumbX >= 0.5) buttons |= JoystickButtons.Right;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Fire", "A", state, threshold: 0.5)) buttons |= JoystickButtons.Fire;
        return buttons;
    }

    protected override void OnDisposing()
    {
        _session.HostGamepadForPort = null;
        Serial.Dispose();
        _ = _session.StopWavRecording();
        _audioPlayer.Dispose();
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }
}
