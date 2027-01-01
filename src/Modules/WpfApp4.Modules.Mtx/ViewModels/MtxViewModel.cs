using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Modules.Mtx.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Mtx.ViewModels;

public sealed partial class MtxViewModel : ProfileConfiguredRasterMachineViewModel,
    IEmulatorJoystickController, IEmulatorCartridgeController, IEmulatorProfileSelector, IConsoleKeyHandler, IEmulatorPrinterController, IEmulatorMultiSerialHost, IEmulatorDiskDrives, IEmulatorDiskDriveConfiguration, IEmulatorTapeWriter, IEmulatorCopyExpansions, IEmulatorHardDiskController, IEmulatorPortsController
{
    private readonly MtxEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly ExpansionSet<MtxViewModel> _expansions;
    private IRelayCommand? _ejectCartridgeCommand;

    public MtxViewModel(
        MtxEmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, MtxModule.ModuleId, "Nav_Mtx", "8000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _localization = localization;
        if (gamepadInputService is not null)
        {
            _session.HostGamepadForPort = port => ReadGamepadPort(gamepadInputService, _settings.Current, port);
        }
        _expansions = new(this, MtxExpansions.All, localization, NotifyFdx);
        session.StateChanged += OnFdxStateChanged;
        SerialLink link = new(serialDevices ?? []);
        session.SerialSocket.Link = link;
        Serial = new SerialPortViewModel(link, localization, () => true);
        SerialLink linkB = new(serialDevices ?? []);
        session.SerialSocketB.Link = linkB;
        SerialB = new SerialPortViewModel(linkB, localization, () => true);
        SerialControllers = new Dictionary<string, IEmulatorSerialController>(StringComparer.OrdinalIgnoreCase)
        {
            ["a"] = Serial,
            ["b"] = SerialB
        };
        PrinterPanel = new PrinterPanelViewModel(this, localization,
            [.. PrinterProfiles.For(PrinterTransport.Centronics).Select(p => new PrinterPanelChoice(p.Id, p.Name))],
            SetPrinterPanel, "MtxPrinter", "Mtx", titleKey: "Emulator_PrinterCentronicsTitle");

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "Mtx-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public override PrinterPanelViewModel PrinterPanel { get; }
    public SerialPortViewModel Serial { get; }
    public SerialPortViewModel SerialB { get; }
    public IReadOnlyDictionary<string, IEmulatorSerialController> SerialControllers { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("serial", "Serial (RS-232)", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "Dual RS-232C Ports (Z80 DART)"),
        new("parallel", "Parallel (Centronics)", MachinePortKind.Parallel, MachinePortGroup.SerialParallel, "26-pin Centronics Printer"),
        new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "2400 baud Tape Interface"),
        new("joy1", "Joy 1", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Joystick Port 1", IsHotPlugSupported: true),
        new("joy2", "Joy 2", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Joystick Port 2", IsHotPlugSupported: true),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "Composite / RGB Video + SN76489 Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("expansion", "FDX / HDX Expansion", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "60-pin System Bus (FDX Floppy / HDX Hard Disk)")
    ];
    public PrinterStatus? PrinterStatus => _session.PrinterStatus;
    public byte[] RawPrintout() => _session.RawPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();
    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);
    public void ClearPrintout() => _session.ClearPrintout();
    private bool SetPrinterPanel(string? id) => _session.SetPrinter(id);
    protected override void OnMachineTick()
    {
        OnPropertyChanged(nameof(PrinterStatus));
        PrinterPanel.Refresh();
        NotifyPeripherals();
    }

    public override string StateFileExtension => ".m5state";
    public override string InputLabel => Loc.GetString("Mtx_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_DebugZ80");

    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("Mtx_NoCartridge");
    public string? MediaError => _session.LastError == MediaInUseException.MessageKey && _session.CartridgePath is { } path
        ? MediaInUseException.Describe(_session.LastError, path, _localization)
        : _session.LastError;
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];

    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port is not (1 or 2)) return false;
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
            Title = _localization.GetString("Mtx_CartridgeBrowseTitle"),
            Filter = _localization.GetString("Mtx_CartridgeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog))
        {
            _ = InsertCartridge(dialog.FileName);
        }
    }

    public IRelayCommand EjectCartridgeCommand => _ejectCartridgeCommand ??= new RelayCommand(() => _ = EjectCartridge());

    public bool HandleKeyDown(Key key, ModifierKeys modifiers) => PcKeyWpfMapper.ForwardKeyDown(_session, key, modifiers);

    public void HandleKeyUp(Key key) => PcKeyWpfMapper.ForwardKeyUp(_session, key);

    public void ReleaseKeys() => _session.ReleaseAllKeys();

    private void OnSettingsChanged(object? sender, UserSettings settings) => UpdateAudioSettings(settings);

    private void UpdateAudioSettings(UserSettings settings) =>
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    private static JoystickButtons ReadGamepadPort(IGamepadInputService gamepad, UserSettings settings, int port)
    {
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: 1, machineKey: MtxModule.ModuleId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: 1, machineKey: MtxModule.ModuleId);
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
        _session.StateChanged -= OnFdxStateChanged;
        PrinterPanel.Dispose();
        Serial.Dispose();
        _ = _session.StopWavRecording();
        _audioPlayer.Dispose();
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }
}
