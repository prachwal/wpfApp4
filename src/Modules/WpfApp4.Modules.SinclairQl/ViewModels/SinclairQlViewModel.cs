using Microsoft.Win32;
using System.ComponentModel;
using System.Windows.Input;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Behaviors;
using WpfApp4.Modules.SinclairQl.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.SinclairQl;

public sealed partial class SinclairQlViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorMicrodriveController, IEmulatorJoystickController, IEmulatorSerialHost, IConsoleKeyHandler, IEmulatorPortsController
{
    private readonly SinclairQlEmulatorSession _session;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly HashSet<Key> _pressedHostKeys = [];
    private readonly Dictionary<Key, ModifierKeys> _syntheticModifiers = [];
    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("ser1", "SER1", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "6-pin BT631W RS-232C Serial Port 1"),
        new("ser2", "SER2", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "6-pin BT631W RS-232C Serial Port 2"),
        new("microdrive", "Microdrive", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "Dual Built-in ZX Microdrive + Expansion"),
        new("joy1", "Joy 1", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "6-pin BT631W CTL1 Joystick Port", IsHotPlugSupported: true),
        new("joy2", "Joy 2", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "6-pin BT631W CTL2 Joystick Port", IsHotPlugSupported: true),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "8-pin DIN RGB / UHF RF + Internal Speaker")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("expansion", "ROM / Expansion Slot", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "64-pin Eurocard Expansion + Rear ROM Cartridge")
    ];

    public SinclairQlViewModel(SinclairQlEmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null, IWindowFullscreenService? fullscreenService = null,
        IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, "sinclairql", "Nav_SinclairQl", "000000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        if (gamepadInputService is not null)
        {
            _session.HostGamepadForPort = port => ReadGamepadPort(gamepadInputService, _settings.Current, port);
        }
        PropertyChanged += OnViewModelPropertyChanged;
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localization, () => true);
        _audioPlayer = new WinMmPcmPlayer(session.ReadStereoSamples, session.SampleRate, "Sinclair-QL-Audio", 2);
        settings.SettingsChanged += (_, current) => _audioPlayer.UpdateSettings(current.AudioDeviceId, current.AudioVolumePercent, current.AudioMuted);
        _audioPlayer.UpdateSettings(settings.Current.AudioDeviceId, settings.Current.AudioVolumePercent, settings.Current.AudioMuted);
    }
    public override string StateFileExtension => ".qlstate";
    public override string InputLabel => Loc.GetString("SinclairQl_InputLabel");
    public string FirmwareStatus => _session.HasRom ? Loc.GetString("SinclairQl_RomReady") : Loc.GetString("SinclairQl_RomMissing");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug68000");
    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    private static JoystickButtons ReadGamepadPort(IGamepadInputService gamepad, UserSettings settings, int port)
    {
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: 1, machineKey: SinclairQlModule.ModuleId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: 1, machineKey: SinclairQlModule.ModuleId);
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
        PropertyChanged -= OnViewModelPropertyChanged;
        base.OnDisposing();
        _audioPlayer.Dispose();
        Serial.Dispose();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SelectedProfileId)) OnPropertyChanged(nameof(FirmwareStatus));
    }

    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];
    public string? JoystickUnavailableReason => null;

    public bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        if (!QlKeyboardMap.TryMap(key, out _)) return false;
        if (_pressedHostKeys.Add(key))
        {
            // MCP chord injection sends one key event with an explicit modifier mask.
            if (InputModifiers.Override.HasValue && modifiers != ModifierKeys.None)
                _syntheticModifiers[key] = modifiers;
            UpdateHostMatrix();
        }
        return true;
    }

    public void HandleKeyUp(Key key)
    {
        if (!_pressedHostKeys.Remove(key)) return;
        _syntheticModifiers.Remove(key);
        UpdateHostMatrix();
    }

    public void ReleaseKeys()
    {
        if (_pressedHostKeys.Count == 0) return;
        _pressedHostKeys.Clear();
        _syntheticModifiers.Clear();
        UpdateHostMatrix();
    }

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire) =>
        _session.SetJoystick(port, up, down, left, right, fire);

    private void UpdateHostMatrix()
    {
        Span<byte> rows = stackalloc byte[8];
        rows.Clear();
        foreach (Key key in _pressedHostKeys)
            if (QlKeyboardMap.TryMap(key, out QlKeyPosition position)) rows[position.Row] |= position.Bit;
        foreach (ModifierKeys modifiers in _syntheticModifiers.Values)
        {
            if ((modifiers & ModifierKeys.Shift) != 0) rows[7] |= 0x01;
            if ((modifiers & ModifierKeys.Control) != 0) rows[7] |= 0x02;
            if ((modifiers & ModifierKeys.Alt) != 0) rows[7] |= 0x04;
        }
        _session.SetHostMatrixRows(rows);
    }
    public IReadOnlyList<EmulatorMicrodrive> Microdrives => _session.Microdrives;
    public string? MicrodriveError => _session.MicrodriveError == MediaInUseException.MessageKey && _session.LastMediaErrorPath is { } path
        ? MediaInUseException.Describe(_session.MicrodriveError, path, Loc)
        : _session.MicrodriveError;

    public bool InsertMicrodriveCartridge(int index, string filePath) => _session.InsertMicrodriveCartridge(index, filePath);
    public bool EjectMicrodriveCartridge(int index) => _session.EjectMicrodriveCartridge(index);
    public bool CreateMicrodriveCartridge(int index, string filePath) => _session.CreateMicrodriveCartridge(index, filePath);
    public bool SaveMicrodriveCartridge(int index) => _session.SaveMicrodriveCartridge(index);
    public bool SetMicrodriveWriteProtection(int index, bool writeProtected) => _session.SetMicrodriveWriteProtection(index, writeProtected);

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial int SelectedDrive { get; set; }

    public IReadOnlyList<string> DriveOptions { get; } = ["mdv1_", "mdv2_"];

    public string SelectedDriveCaption => SelectedDrive >= 0 && SelectedDrive < DriveOptions.Count ? DriveOptions[SelectedDrive] : "mdv1_";

    public bool HasSelectedMicrodrive => SelectedDrive >= 0 && SelectedDrive < Microdrives.Count && Microdrives[SelectedDrive].CartridgeName is not null;

    public string SelectedDriveText => SelectedDrive >= 0 && SelectedDrive < Microdrives.Count && Microdrives[SelectedDrive].CartridgeName is { } name
        ? name
        : Loc.GetString("Emulator_NoCartridge");

    partial void OnSelectedDriveChanged(int value) => RefreshMicrodriveProperties();

    private void RefreshMicrodriveProperties()
    {
        OnPropertyChanged(nameof(SelectedDriveCaption));
        OnPropertyChanged(nameof(HasSelectedMicrodrive));
        OnPropertyChanged(nameof(SelectedDriveText));
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void InsertCartridge()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("SinclairQl_MicrodriveFilter") };
        if (FileDialogs.Show(dialog) && _session.InsertMicrodriveCartridge(SelectedDrive, dialog.FileName))
        {
            StatusMessage = Loc.Format("SinclairQl_MicrodriveInserted", dialog.FileName);
            RefreshMicrodriveProperties();
        }
        else if (!string.IsNullOrEmpty(MicrodriveError)) StatusMessage = MicrodriveError;
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void EjectCartridge()
    {
        if (_session.EjectMicrodriveCartridge(SelectedDrive)) RefreshMicrodriveProperties();
        else if (!string.IsNullOrEmpty(MicrodriveError)) StatusMessage = MicrodriveError;
    }
}
