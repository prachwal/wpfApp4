using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Modules.Nes.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Nes;

public sealed partial class NesViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorCartridgeController,
    IEmulatorJoystickController, IEmulatorNesController, IConsoleKeyHandler, IEmulatorPortsController
{
    private readonly NesEmulatorSession _session;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly HashSet<Key> _heldKeys = [];

    public NesViewModel(NesEmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, NesModule.ModuleId, "Nav_Nes", "8000")
    {
        _session = session;
        _settings = settings;
        if (gamepadInputService is not null)
        {
            _session.HostGamepadForPort = port => ReadGamepadPort(gamepadInputService, _settings.Current, port);
        }

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "NES-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public override string StateFileExtension => ".nesstate";
    public override string InputLabel => Loc.GetString("Nes_InputLabel");
    public override bool ShowCommandInput => false;
    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("Nes_NoCartridge");
    public string? MediaError => _session.LastError;
    public string? BatteryNotice => _session.BatteryConflictPath is { } path ? Loc.Format("Nes_BatteryConflict", path) : null;
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("joy1", "Controller 1", MachinePortKind.Gamepad, MachinePortGroup.GameControllers, "7-pin NES Controller Port 1", IsHotPlugSupported: true),
        new("joy2", "Controller 2", MachinePortKind.Gamepad, MachinePortGroup.GameControllers, "7-pin NES Controller Port 2", IsHotPlugSupported: true),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "RCA Composite Video + Mono Audio + RF")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("cartridge", "Cartridge Slot", MachinePortKind.Cartridge, MachinePortGroup.ExpansionStorage, "72-pin NES Game Pak Slot"),
        new("expansion", "Expansion Port", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "48-pin Bottom Expansion Connector")
    ];
    protected override IWavRecordingSession? WavSession => _session;
    protected override bool CanStepFrame => _session.IsCartridgeInserted;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    public override bool PowerOff()
    {
        bool result = base.PowerOff();
        _ = _session.FlushBattery();
        RefreshCartridgePanel();
        return result;
    }

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire) => _session.SetRemoteButtons(port,
        (up ? NesButton.Up : 0) | (down ? NesButton.Down : 0) | (left ? NesButton.Left : 0)
        | (right ? NesButton.Right : 0) | (fire ? NesButton.A : 0));

    public bool SetButtons(int port, IReadOnlyList<string> buttons) => _session.SetButtons(port, buttons);

    public EmulatorNesPpuState ReadPpuState() => _session.ReadPpuState();

    public byte[] CapturePpuPalette() => _session.CapturePpuPalette();

    public byte[] CapturePpuOam() => _session.CapturePpuOam();

    public byte[] CapturePpuNametables() => _session.CapturePpuNametables();

    public byte[] CapturePpuPatterns() => _session.CapturePpuPatterns();

    public bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0 || KeyToButton(key) == 0)
        {
            return false;
        }

        if (_heldKeys.Add(key))
        {
            RefreshButtons();
        }

        return true;
    }

    public void HandleKeyUp(Key key)
    {
        if (_heldKeys.Remove(key))
        {
            RefreshButtons();
        }
    }

    public void ReleaseKeys()
    {
        if (_heldKeys.Count != 0)
        {
            _heldKeys.Clear();
            _session.SetKeyboardButtons(0);
        }
    }

    private void RefreshButtons()
    {
        NesButton buttons = 0;
        foreach (var key in _heldKeys)
        {
            buttons |= KeyToButton(key);
        }

        _session.SetKeyboardButtons(buttons);
    }

    private static NesButton KeyToButton(Key key) => key switch
    {
        Key.Up => NesButton.Up,
        Key.Down => NesButton.Down,
        Key.Left => NesButton.Left,
        Key.Right => NesButton.Right,
        Key.Z => NesButton.A,
        Key.X => NesButton.B,
        Key.Enter => NesButton.Start,
        Key.LeftShift or Key.RightShift => NesButton.Select,
        _ => 0
    };

    private static NesButton ReadGamepadPort(IGamepadInputService gamepad, UserSettings settings, int port)
    {
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: 1, machineKey: NesModule.ModuleId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: 1, machineKey: NesModule.ModuleId);
        IReadOnlyDictionary<string, string>? mappings = GamepadBindingEvaluator.ResolveMappings(settings, assignment, "nes");
        return MapGamepad(mappings, state);
    }

    internal static NesButton MapGamepad(UserSettings settings, GamepadState state)
    {
        IReadOnlyDictionary<string, string>? mappings = GamepadBindingEvaluator.ResolveMappings(
            settings, new GamepadPortAssignment(1, settings.ControllerSlotIndex), "nes");
        return MapGamepad(mappings, state);
    }

    private static NesButton MapGamepad(IReadOnlyDictionary<string, string>? mappings, GamepadState state)
    {
        if (!state.IsConnected)
        {
            return NesButton.None;
        }

        NesButton buttons = NesButton.None;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "A", "A", state, threshold: 0.5)) buttons |= NesButton.A;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "B", "B", state, threshold: 0.5)) buttons |= NesButton.B;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Select", "Back", state, threshold: 0.5)) buttons |= NesButton.Select;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Start", "Start", state, threshold: 0.5)) buttons |= NesButton.Start;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Up", "DPadUp", state, threshold: 0.5)) buttons |= NesButton.Up;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Down", "DPadDown", state, threshold: 0.5)) buttons |= NesButton.Down;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Left", "DPadLeft", state, threshold: 0.5)) buttons |= NesButton.Left;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Right", "DPadRight", state, threshold: 0.5)) buttons |= NesButton.Right;
        return buttons;
    }

    public bool InsertCartridge(string filePath)
    {
        bool result = _session.InsertCartridge(filePath);
        if (result)
        {
            AfterMachineReplaced();
        }
        else
        {
            RefreshCartridgePanel();
        }

        return result;
    }

    public bool EjectCartridge()
    {
        bool result = _session.EjectCartridge();
        if (result)
        {
            AfterMachineReplaced();
        }
        else
        {
            RefreshCartridgePanel();
        }

        return result;
    }

    [RelayCommand]
    private void BrowseCartridge()
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.GetString("Nes_CartridgeBrowseTitle"),
            Filter = Loc.GetString("Nes_CartridgeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog))
        {
            _ = InsertCartridge(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectSelectedCartridge() => _ = EjectCartridge();

    protected override bool TryReportStateFailure(StateOperation operation, Exception exception, string filePath)
    {
        if ((operation is StateOperation.QuickLoad or StateOperation.LoadFile) && exception is InvalidDataException)
        {
            StatusMessage = Loc.GetString("Nes_InvalidState");
            return true;
        }

        return base.TryReportStateFailure(operation, exception, filePath);
    }

    protected override void OnMachineTick() => RefreshCartridgePanel();

    private void RefreshCartridgePanel()
    {
        OnPropertyChanged(nameof(IsCartridgeInserted));
        OnPropertyChanged(nameof(CartridgeName));
        OnPropertyChanged(nameof(MediaError));
        OnPropertyChanged(nameof(BatteryNotice));
    }

    private void OnSettingsChanged(object? sender, UserSettings settings) => UpdateAudioSettings(settings);

    private void UpdateAudioSettings(UserSettings settings) =>
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    protected override void OnDisposing()
    {
        _ = _session.StopWavRecording();
        _session.HostGamepad = null;
        _session.HostGamepadForPort = null;
        _audioPlayer.Dispose();
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }
}
