using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Modules.Svi.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Svi.ViewModels;

public sealed partial class SviViewModel : ProfileConfiguredRasterMachineViewModel,
    IEmulatorJoystickController, IEmulatorCartridgeController, IEmulatorProfileSelector, IConsoleKeyHandler,
    IEmulatorCopyExpansions, IEmulatorPrinterController, IEmulatorMultiSerialHost, IEmulatorDiskDrives, IEmulatorTapeWriter, IEmulatorVideoConnection, IEmulatorPortsController
{
    public bool SaveTape(string filePath) => _session.SaveTape(filePath);
    private readonly SviEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private IRelayCommand? _ejectCartridgeCommand;

    public SviViewModel(
        SviEmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, SviModule.ModuleId, "Nav_Svi", "8000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _localization = localization;
        if (gamepadInputService is not null)
        {
            _session.HostGamepadForPort = port => ReadGamepadPort(gamepadInputService, _settings.Current, port);
        }
        VideoChoices = [new("vdp", localization.GetString("Svi_VdpOutput")), new("svi806", localization.GetString("Svi_80Output"))];
        _expansions = new(this, SviExpansions.All, localization, () => OnPropertyChanged(nameof(Expansions)), () => _ = Reset());
        SerialLink link = new(serialDevices ?? []);
        session.SerialSocket.Link = link;
        Serial = new SerialPortViewModel(link, localization, () => session.SerialCardAttached);
        SerialLink modemLink = new(serialDevices ?? []);
        session.ModemSocket.Link = modemLink;
        ModemSerial = new SerialPortViewModel(modemLink, localization, () => session.ModemAttached);
        SerialControllers = new Dictionary<string, IEmulatorSerialController>(StringComparer.OrdinalIgnoreCase)
        {
            ["sv-805"] = Serial,
            ["sv-701"] = ModemSerial
        };
        PrinterPanel = new PrinterPanelViewModel(this, localization,
            [.. PrinterProfiles.For(PrinterTransport.Centronics).Select(p => new PrinterPanelChoice(p.Id, p.Name))],
            session.SetPrinter, "SviPrinter", "Svi", titleKey: "Emulator_PrinterCentronicsTitle");

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "SVI-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public override string StateFileExtension => ".svistate";
    public override string InputLabel => Loc.GetString("Svi_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_DebugZ80");

    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("Svi_NoCartridge");
    public string? MediaError => _session.LastError == "Svi_80RomRequired" ? Loc.GetString("Svi_80RomRequired")
        : _session.LastError == MediaInUseException.MessageKey && _session.CartridgePath is { } path
        ? MediaInUseException.Describe(_session.LastError, path, _localization)
        : _session.LastError;
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("parallel", "Parallel (Centronics)", MachinePortKind.Parallel, MachinePortGroup.SerialParallel, "Centronics Printer Interface"),
        new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "7-pin DIN SVI-905 Cassette Interface"),
        new("joy1", "Joy 1", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Joystick Port 1", IsHotPlugSupported: true),
        new("joy2", "Joy 2", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Joystick Port 2", IsHotPlugSupported: true),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "Composite / RF Video + AY-3-8910 Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("cartridge-expansion", "Cartridge / Expansion", MachinePortKind.Cartridge, MachinePortGroup.ExpansionStorage, "Top Cartridge Slot + Super Expander Bus")
    ];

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
        _session.SetRemoteButtons(port, buttons);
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
            Title = _localization.GetString("Svi_CartridgeBrowseTitle"),
            Filter = _localization.GetString("Svi_CartridgeFilter"),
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
            settings, port, fallbackPort: 1, machineKey: SviModule.ModuleId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: 1, machineKey: SviModule.ModuleId);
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
        _ = _session.StopWavRecording();
        _audioPlayer.Dispose();
        Serial.Dispose();
        ModemSerial.Dispose();
        PrinterPanel.Dispose();
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }
}
