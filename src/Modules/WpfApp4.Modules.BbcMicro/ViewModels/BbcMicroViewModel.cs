using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Modules.BbcMicro.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.BbcMicro.ViewModels;

public sealed partial class BbcMicroViewModel : ProfileConfiguredRasterMachineViewModel,
    IEmulatorJoystickController, IEmulatorCartridgeController, IEmulatorProfileSelector, IConsoleKeyHandler, IEmulatorSerialHost, IEmulatorPrinterController, IEmulatorDiskDrives, IEmulatorTapeWriter, IEmulatorCopyExpansions, IEmulatorPortsController
{
    private readonly BbcMicroEmulatorSession _session;
    private readonly ExpansionSet<BbcMicroViewModel> _expansions;
    public bool JimAttached => _session.JimAttached;
    public bool EconetAttached => _session.EconetAttached;
    public IReadOnlyList<EmulatorExpansion> Expansions => _expansions.Expansions;
    public IReadOnlyList<string> CopyExpansionIds => _expansions.CopyExpansionIds;
    public bool SetExpansionAttached(string id, bool attached) => _expansions.SetAttached(id, attached);
    public bool SetJimAttached(bool attached)
    {
        bool result = _session.SetJimAttached(attached);
        OnPropertyChanged(nameof(JimAttached));
        return result;
    }
    public bool SetEconetAttached(bool attached)
    {
        bool result = _session.SetEconetAttached(attached);
        OnPropertyChanged(nameof(EconetAttached));
        return result;
    }
    [RelayCommand]
    private void ToggleJim() => _ = SetExpansionAttached("jim-ram", !JimAttached);
    [RelayCommand]
    private void ToggleEconet() => _ = SetExpansionAttached("econet", !EconetAttached);
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private string? _attemptedMediaPath;
    private IRelayCommand? _ejectCartridgeCommand;
    private readonly HashSet<Key> _pressedKeys = [];
    private volatile bool _keyboardActive;

    protected override bool RequiresRealtimeInput => _keyboardActive;

    public BbcMicroViewModel(
        BbcMicroEmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, BbcMicroModule.ModuleId, "Nav_BbcMicro", "8000", fullscreenService)
    {
        _session = session;
        _expansions = new(this, BbcMicroExpansions.All, localization, () => OnPropertyChanged(nameof(Expansions)));
        _settings = settings;
        _localization = localization;
        if (gamepadInputService is not null)
        {
            _session.HostGamepadForPort = port => ReadGamepadPort(gamepadInputService, _settings.Current, port);
        }
        SerialLink link = new(serialDevices ?? []);
        session.SerialSocket.Link = link;
        Serial = new SerialPortViewModel(link, localization, () => true);
        PrinterPanel = new PrinterPanelViewModel(this, localization,
            [.. PrinterProfiles.For(PrinterTransport.Centronics).Select(p => new PrinterPanelChoice(p.Id, p.Name))],
            session.SetPrinter, "BbcMicroPrinter", "BbcMicro", titleKey: "Emulator_PrinterCentronicsTitle");

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "BbcMicro-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public override string StateFileExtension => ".bbcstate";
    protected override string TapeRecordingExtension => ".uef";
    protected override string TapeRecordingFilter => Loc.GetString("BbcMicro_TapeFilter");
    public SerialPortViewModel Serial { get; }
    public override PrinterPanelViewModel PrinterPanel { get; }
    public PrinterStatus? PrinterStatus => _session.PrinterStatus;
    public byte[] RawPrintout() => _session.RawPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();
    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);
    public void ClearPrintout() => _session.ClearPrintout();
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("rs423", "RS-423 Serial", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "5-pin Domino DIN RS-423 (ACIA 6850)"),
        new("parallel", "Parallel (Printer)", MachinePortKind.Parallel, MachinePortGroup.SerialParallel, "26-pin IDC Centronics Printer"),
        new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "7-pin DIN 1200/300 baud Tape"),
        new("floppy", "Floppy", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "34-pin Shugart Floppy Disk Interface"),
        new("joy-analog", "Joy / Analog", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "15-pin D-sub Analog Input (4ch ADC + 2 Fire)", IsHotPlugSupported: true),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "6-pin DIN RGB / Composite / UHF + SN76489 Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("1mhz-bus", "1 MHz Bus", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "34-pin 1 MHz Bus / Tube / Econet")
    ];
    public bool IsTapeLoaded => _session.TapePath is not null;
    public string TapeName => _session.TapePath is { } path ? Path.GetFileName(path) : Loc.GetString("BbcMicro_NoTape");
    public override bool LoadTape(string filePath)
    {
        bool result = _session.LoadTape(filePath);
        NotifyMediaChanged();
        return result;
    }
    public override bool TapeControl(string action)
    {
        bool result = _session.TapeControl(action);
        NotifyMediaChanged();
        return result;
    }

    public bool SaveTape(string filePath) => _session.SaveTape(filePath);
    [RelayCommand]
    private void BrowseTape()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("BbcMicro_TapeBrowseTitle"),
            Filter = _localization.GetString("BbcMicro_TapeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) _ = LoadTape(dialog.FileName);
    }
    [RelayCommand]
    private void ControlTape(string action) => _ = TapeControl(action);
    public override string InputLabel => Loc.GetString("BbcMicro_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug6502");

    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("BbcMicro_NoCartridge");
    public bool IsDisk0Inserted => _session.DiskPath(0) is not null;
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives => [new(0, _session.DiskPath(0), _session.IsDiskWritable(0), false), new(1, _session.DiskPath(1), _session.IsDiskWritable(1), false)];
    public bool SaveDisk(int driveIndex = 0) => _session.IsDiskWritable(driveIndex);
    public bool IsDisk1Inserted => _session.DiskPath(1) is not null;
    public string Disk0Name => _session.DiskPath(0) is { } path ? Path.GetFileName(path) : Loc.GetString("BbcMicro_NoDisk");
    public string Disk1Name => _session.DiskPath(1) is { } path ? Path.GetFileName(path) : Loc.GetString("BbcMicro_NoDisk");
    public string? MediaError => _session.LastError == MediaInUseException.MessageKey && (_attemptedMediaPath ?? _session.CartridgePath) is { } path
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

    [RelayCommand]
    private void BrowseCartridge()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("BbcMicro_CartridgeBrowseTitle"),
            Filter = _localization.GetString("BbcMicro_CartridgeFilter"),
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

    private void BrowseAndInsertDisk(int driveIndex)
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.Format("BbcMicro_DiskBrowseTitle", driveIndex),
            Filter = _localization.GetString("BbcMicro_DiskFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog))
        {
            _ = InsertDisk(dialog.FileName, driveIndex);
        }
    }

    protected override void OnMachineTick() => NotifyMediaChanged();

    private void NotifyMediaChanged()
    {
        OnPropertyChanged(nameof(PrinterStatus));
        PrinterPanel.Refresh();
        OnPropertyChanged(nameof(IsTapeLoaded));
        OnPropertyChanged(nameof(TapeName));
        OnPropertyChanged(nameof(IsCartridgeInserted));
        OnPropertyChanged(nameof(CartridgeName));
        OnPropertyChanged(nameof(IsDisk0Inserted));
        OnPropertyChanged(nameof(Disk0Name));
        OnPropertyChanged(nameof(IsDisk1Inserted));
        OnPropertyChanged(nameof(Disk1Name));
        OnPropertyChanged(nameof(MediaError));
    }

    public bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        if (_pressedKeys.Add(key))
        {
            _keyboardActive = true;
            _session.SetKey(key.ToString(), true);
        }
        return true;
    }

    public void HandleKeyUp(Key key)
    {
        if (_pressedKeys.Remove(key))
        {
            _session.SetKey(key.ToString(), false);
            _keyboardActive = _pressedKeys.Count != 0;
        }
    }

    public void ReleaseKeys()
    {
        foreach (Key key in _pressedKeys)
        {
            _session.SetKey(key.ToString(), false);
        }
        _pressedKeys.Clear();
        _keyboardActive = false;
    }

    private void OnSettingsChanged(object? sender, UserSettings settings) => UpdateAudioSettings(settings);

    private void UpdateAudioSettings(UserSettings settings) =>
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    private static JoystickButtons ReadGamepadPort(IGamepadInputService gamepad, UserSettings settings, int port)
    {
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: 1, machineKey: BbcMicroModule.ModuleId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: 1, machineKey: BbcMicroModule.ModuleId);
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
        PrinterPanel.Dispose();
        _ = _session.StopWavRecording();
        _audioPlayer.Dispose();
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }
}
