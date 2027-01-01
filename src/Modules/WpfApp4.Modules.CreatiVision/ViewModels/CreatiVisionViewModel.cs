using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.CreatiVision.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.CreatiVision.ViewModels;

public sealed partial class CreatiVisionViewModel : ProfileConfiguredRasterMachineViewModel,
    IEmulatorJoystickController, IEmulatorCartridgeController, IConsoleKeyHandler, IEmulatorTapeWriter,
    IEmulatorCopyExpansions, IEmulatorUserPortController, IEmulatorPortsController
{
    public bool SaveTape(string filePath) => _session.SaveTape(filePath);
    private readonly CreatiVisionEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private IRelayCommand? _ejectCartridgeCommand;

    public CreatiVisionViewModel(
        CreatiVisionEmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null,
        IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, CreatiVisionModule.ModuleId, "Nav_CreatiVision", "8000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _localization = localization;
        if (gamepadInputService is not null)
        {
            _session.HostGamepadForPort = port => ReadGamepadPort(gamepadInputService, _settings.Current, port);
        }
        _expansions = new(this, CreatiVisionExpansions.All, localization, () => OnPropertyChanged(nameof(Expansions)));

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "CreatiVision-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public override string StateFileExtension => ".cvstate";
    public override string InputLabel => Loc.GetString("CreatiVision_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug6502");

    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("CreatiVision_NoCartridge");
    public string? MediaError => _session.LastError == MediaInUseException.MessageKey && _session.CartridgePath is { } path
        ? MediaInUseException.Describe(_session.LastError, path, _localization)
        : _session.LastError;
    public bool IsTapeLoaded => _session.TapePath is not null;
    public string TapeName => _session.TapePath is { } path ? Path.GetFileName(path) : Loc.GetString("CreatiVision_NoTape");
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("joy1", "Controller Left", MachinePortKind.Keypad, MachinePortGroup.GameControllers, "Left Controller / Keyboard Half", IsHotPlugSupported: true),
        new("joy2", "Controller Right", MachinePortKind.Keypad, MachinePortGroup.GameControllers, "Right Controller / Keyboard Half", IsHotPlugSupported: true),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "RF / Composite Video & Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("cartridge", "Cartridge Slot", MachinePortKind.Cartridge, MachinePortGroup.ExpansionStorage, "CreatiVision Cartridge Slot")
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

    public override EmulatorRuntimeStatus GetStatus() => base.GetStatus() with { TapeState = _session.TapeState };

    public override bool LoadTape(string filePath)
    {
        bool loaded = _session.LoadTape(filePath);
        NotifyTapeChanged();
        return loaded;
    }

    public override bool TapeControl(string action)
    {
        bool changed = _session.TapeControl(action);
        NotifyTapeChanged();
        return changed;
    }

    protected override void RestoreQuickState(object state)
    {
        base.RestoreQuickState(state);
        NotifyTapeChanged();
    }

    protected override void RestoreStateBytes(string filePath, byte[] data)
    {
        base.RestoreStateBytes(filePath, data);
        NotifyTapeChanged();
    }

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
            Title = Loc.GetString("CreatiVision_TapeBrowseTitle"),
            Filter = Loc.GetString("Zx_WavFileFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog))
        {
            _ = LoadTape(dialog.FileName);
        }
    }

    [RelayCommand]
    private void ControlTape(string action) => _ = TapeControl(action);

    [RelayCommand]
    private void BrowseCartridge()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("CreatiVision_CartridgeBrowseTitle"),
            Filter = _localization.GetString("CreatiVision_CartridgeFilter"),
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
            settings, port, fallbackPort: 1, machineKey: CreatiVisionModule.ModuleId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: 1, machineKey: CreatiVisionModule.ModuleId);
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
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }
}
