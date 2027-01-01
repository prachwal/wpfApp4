using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Devices.GameBoy;
using WpfApp4.Modules.GameBoy.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.GameBoy;

public sealed partial class GameBoyViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorJoystickController, IEmulatorCartridgeController, IConsoleKeyHandler, IEmulatorPortsController
{
    private readonly HashSet<Key> _heldKeys = [];
    private readonly GameBoyEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;

    public GameBoyViewModel(GameBoyEmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, GameBoyModule.ModuleId, "Nav_GameBoy", "0100")
    {
        _session = session;
        _settings = settings;
        _localization = localization;
        if (gamepadInputService is not null)
        {
            _session.HostGamepad = () => ReadGamepad(gamepadInputService, _settings.Current);
        }

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, 44_100, "GameBoy-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public override string StateFileExtension => ".gbstate";
    public override string InputLabel => Loc.GetString("GameBoy_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_DebugZ80");
    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("GameBoy_NoCartridge");
    public string? MediaError => _session.LastError == MediaInUseException.MessageKey && _session.CartridgePath is { } path
        ? MediaInUseException.Describe(_session.LastError, path, _localization) : _session.LastError;
    public IReadOnlyList<int> JoystickPorts { get; } = [1];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("link-cable", "Link Cable", MachinePortKind.LinkCable, MachinePortGroup.GameControllers, "EXT Serial Game Link Port", IsHotPlugSupported: true),
        new("audio", "Headphone Audio", MachinePortKind.Audio, MachinePortGroup.CoreAv, "3.5mm Stereo Jack + Internal Speaker", IsHotPlugSupported: true),
        new("lcd", "Built-in LCD", MachinePortKind.Video, MachinePortGroup.CoreAv, "160x144 Dot-Matrix LCD")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("cartridge", "Cartridge Slot", MachinePortKind.Cartridge, MachinePortGroup.ExpansionStorage, "32-pin Game Boy Game Pak Slot")
    ];
    protected override IWavRecordingSession? WavSession => _session;
    protected override bool CanStepFrame => _session.IsCartridgeInserted;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port != 1) return false;
        var buttons = (up ? GameBoyButtons.Up : 0) | (down ? GameBoyButtons.Down : 0)
            | (left ? GameBoyButtons.Left : 0) | (right ? GameBoyButtons.Right : 0) | (fire ? GameBoyButtons.A : 0);
        _session.SetRemoteButtons(buttons);
        return true;
    }

    public bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0) return false;
        if (KeyToButton(key) is null) return false;
        _heldKeys.Add(key);
        RefreshButtons();
        return true;
    }

    public void HandleKeyUp(Key key)
    {
        if (_heldKeys.Remove(key)) RefreshButtons();
    }

    public void ReleaseKeys()
    {
        if (_heldKeys.Count == 0) return;
        _heldKeys.Clear();
        _session.SetKeyboardButtons(GameBoyButtons.None);
    }

    private void RefreshButtons()
    {
        var buttons = GameBoyButtons.None;
        foreach (var key in _heldKeys)
            if (KeyToButton(key) is { } button) buttons |= button;
        _session.SetKeyboardButtons(buttons);
    }

    internal static GameBoyButtons MapGamepad(UserSettings settings, GamepadState state)
    {
        IReadOnlyDictionary<string, string>? mappings = GamepadBindingEvaluator.ResolveMappings(
            settings, new GamepadPortAssignment(1, settings.ControllerSlotIndex), "nes");
        return MapGamepad(mappings, state);
    }

    private static GameBoyButtons ReadGamepad(IGamepadInputService gamepad, UserSettings settings)
    {
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port: 1, fallbackPort: 1, machineKey: GameBoyModule.ModuleId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port: 1, fallbackPort: 1, machineKey: GameBoyModule.ModuleId);
        IReadOnlyDictionary<string, string>? mappings = GamepadBindingEvaluator.ResolveMappings(settings, assignment, "nes");
        return MapGamepad(mappings, state);
    }

    private static GameBoyButtons MapGamepad(IReadOnlyDictionary<string, string>? mappings, GamepadState state)
    {
        if (!state.IsConnected) return GameBoyButtons.None;

        GameBoyButtons buttons = GameBoyButtons.None;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "A", "A", state, threshold: 0.5)) buttons |= GameBoyButtons.A;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "B", "B", state, threshold: 0.5)) buttons |= GameBoyButtons.B;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Select", "Back", state, threshold: 0.5)) buttons |= GameBoyButtons.Select;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Start", "Start", state, threshold: 0.5)) buttons |= GameBoyButtons.Start;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Up", "DPadUp", state, threshold: 0.5)) buttons |= GameBoyButtons.Up;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Down", "DPadDown", state, threshold: 0.5)) buttons |= GameBoyButtons.Down;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Left", "DPadLeft", state, threshold: 0.5)) buttons |= GameBoyButtons.Left;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Right", "DPadRight", state, threshold: 0.5)) buttons |= GameBoyButtons.Right;
        return buttons;
    }

    private static GameBoyButtons? KeyToButton(Key key) => key switch
    {
        Key.Up or Key.W => GameBoyButtons.Up,
        Key.Down or Key.S => GameBoyButtons.Down,
        Key.Left or Key.A => GameBoyButtons.Left,
        Key.Right or Key.D => GameBoyButtons.Right,
        Key.Z or Key.J => GameBoyButtons.A,
        Key.X or Key.K => GameBoyButtons.B,
        Key.Enter => GameBoyButtons.Start,
        Key.RightShift or Key.LeftShift => GameBoyButtons.Select,
        _ => null
    };

    public bool InsertCartridge(string filePath)
    {
        var result = _session.InsertCartridge(filePath);
        OnPropertyChanged(nameof(IsCartridgeInserted)); OnPropertyChanged(nameof(CartridgeName)); OnPropertyChanged(nameof(MediaError));
        return result;
    }

    public bool EjectCartridge()
    {
        var result = _session.EjectCartridge();
        OnPropertyChanged(nameof(IsCartridgeInserted)); OnPropertyChanged(nameof(CartridgeName)); OnPropertyChanged(nameof(MediaError));
        return result;
    }

    [RelayCommand]
    private void BrowseCartridge()
    {
        var dialog = new OpenFileDialog
        {
            Title = _localization.GetString("GameBoy_CartridgeBrowseTitle"),
            Filter = _localization.GetString("GameBoy_CartridgeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) InsertCartridge(dialog.FileName);
    }

    [RelayCommand]
    private void EjectCartridgeCommand() => EjectCartridge();

    private void OnSettingsChanged(object? sender, UserSettings settings) => UpdateAudioSettings(settings);
    private void UpdateAudioSettings(UserSettings settings) => _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    protected override void OnDisposing()
    {
        _ = _session.StopWavRecording();
        _session.HostGamepad = null;
        _audioPlayer.Dispose();
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }
}
