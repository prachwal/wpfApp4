using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.ColecoVision.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.ColecoVision;

public sealed partial class ColecoVisionViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorJoystickController, IEmulatorCartridgeController, IConsoleKeyHandler, IEmulatorPortsController
{
    private readonly HashSet<Key> _heldKeys = [];
    private readonly ColecoVisionEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;

    public ColecoVisionViewModel(
        ColecoVisionEmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IGamepadInputService? gamepadInputService = null,
        IWindowFullscreenService? fullscreenService = null)
        : base(session, settings, localization, ColecoVisionModule.ModuleId, "Nav_ColecoVision", "8000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _localization = localization;

        if (gamepadInputService is not null)
        {
            _session.HostGamepadForPort = port => ReadGamepadPort(gamepadInputService, _settings.Current, port);
        }

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "ColecoVision-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public override string StateFileExtension => ".cvstate";
    public override string InputLabel => Loc.GetString("ColecoVision_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_DebugZ80");
    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("ColecoVision_NoCartridge");
    public string? MediaError => _session.LastError == MediaInUseException.MessageKey && _session.CartridgePath is { } path
        ? MediaInUseException.Describe(_session.LastError, path, _localization)
        : _session.LastError;
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("joy1", "Controller 1", MachinePortKind.Keypad, MachinePortGroup.GameControllers, "DE-9 Controller + Keypad Port 1", IsHotPlugSupported: true),
        new("joy2", "Controller 2", MachinePortKind.Keypad, MachinePortGroup.GameControllers, "DE-9 Controller + Keypad Port 2", IsHotPlugSupported: true),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "RF / Composite Video & Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("cartridge", "Cartridge Slot", MachinePortKind.Cartridge, MachinePortGroup.ExpansionStorage, "30-pin ColecoVision Cartridge Slot"),
        new("expansion", "Expansion Module Slot", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "Front 60-pin Expansion Module Interface")
    ];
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

        if (KeyToButton(key) is null && KeyToKeypadDigit(key) is null && key is not (Key.X or Key.K))
        {
            return false;
        }

        _ = _heldKeys.Add(key);
        RefreshInputs();
        return true;
    }

    public void HandleKeyUp(Key key)
    {
        if (_heldKeys.Remove(key))
        {
            RefreshInputs();
        }
    }

    public void ReleaseKeys()
    {
        if (_heldKeys.Count == 0)
        {
            return;
        }

        _heldKeys.Clear();
        _session.SetKeyboardButtons(1, JoystickButtons.None);
        _session.SetKeypadDigit(1, null);
        _session.SetFire2(1, false);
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
            Title = _localization.GetString("ColecoVision_CartridgeBrowseTitle"),
            Filter = _localization.GetString("ColecoVision_CartridgeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog))
        {
            _ = InsertCartridge(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectCartridgeCommand() => _ = EjectCartridge();

    private void RefreshInputs()
    {
        JoystickButtons buttons = JoystickButtons.None;
        char? digit = null;
        bool fire2 = false;

        foreach (Key key in _heldKeys)
        {
            if (KeyToButton(key) is { } button)
            {
                buttons |= button;
            }

            if (KeyToKeypadDigit(key) is { } mappedDigit)
            {
                digit = mappedDigit;
            }

            if (key is Key.X or Key.K)
            {
                fire2 = true;
            }
        }

        _session.SetKeyboardButtons(1, buttons);
        _session.SetKeypadDigit(1, digit);
        _session.SetFire2(1, fire2);
    }

    private static JoystickButtons ReadGamepadPort(IGamepadInputService gamepad, UserSettings settings, int port)
    {
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: 1, machineKey: ColecoVisionModule.ModuleId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: 1, machineKey: ColecoVisionModule.ModuleId);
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

    private static JoystickButtons? KeyToButton(Key key) => key switch
    {
        Key.Up or Key.W => JoystickButtons.Up,
        Key.Down or Key.S => JoystickButtons.Down,
        Key.Left or Key.A => JoystickButtons.Left,
        Key.Right or Key.D => JoystickButtons.Right,
        Key.Space or Key.Z or Key.J => JoystickButtons.Fire,
        _ => null
    };

    private static char? KeyToKeypadDigit(Key key) => key switch
    {
        Key.D0 or Key.NumPad0 => '0',
        Key.D1 or Key.NumPad1 => '1',
        Key.D2 or Key.NumPad2 => '2',
        Key.D3 or Key.NumPad3 => '3',
        Key.D4 or Key.NumPad4 => '4',
        Key.D5 or Key.NumPad5 => '5',
        Key.D6 or Key.NumPad6 => '6',
        Key.D7 or Key.NumPad7 => '7',
        Key.D8 or Key.NumPad8 => '8',
        Key.D9 or Key.NumPad9 => '9',
        Key.Multiply => '*',
        _ => null
    };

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
