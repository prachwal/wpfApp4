using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.CoCo;
using WpfApp4.Modules.CoCo.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.CoCo;

public sealed partial class CoCoViewModel : RasterMachineViewModel, IEmulatorJoystickController, IEmulatorCartridgeController, IConsoleKeyHandler
{
    private readonly HashSet<Key> _heldKeys = [];
    private readonly CoCoEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;

    public CoCoViewModel(
        CoCoEmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IGamepadInputService? gamepadInputService = null,
        IWindowFullscreenService? fullscreenService = null)
        : base(session, settings, localization, CoCoModule.ModuleId, "Nav_CoCo", "0400", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _localization = localization;

        if (gamepadInputService is not null)
        {
            _session.HostGamepad = () => ReadGamepad(gamepadInputService, _settings.Current);
        }

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "CoCo-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public override string StateFileExtension => ".cocostate";
    public override string InputLabel => Loc.GetString("CoCo_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug6809");
    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("CoCo_NoCartridge");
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

        if (MapKey(key) is not { } cocoKey)
        {
            return false;
        }

        _ = _heldKeys.Add(key);
        _session.SetKey(cocoKey, true);
        if ((modifiers & ModifierKeys.Shift) != 0)
        {
            _session.SetKey(CoCoKey.Shift, true);
        }

        return true;
    }

    public void HandleKeyUp(Key key)
    {
        if (_heldKeys.Remove(key) && MapKey(key) is { } cocoKey)
        {
            _session.SetKey(cocoKey, false);
        }
    }

    public void ReleaseKeys()
    {
        if (_heldKeys.Count == 0)
        {
            return;
        }

        _heldKeys.Clear();
        _session.ClearKeys();
        _session.SetKeyboardButtons(1, JoystickButtons.None);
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
            Title = _localization.GetString("CoCo_CartridgeBrowseTitle"),
            Filter = _localization.GetString("CoCo_CartridgeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog))
        {
            _ = InsertCartridge(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectCartridgeCommand() => _ = EjectCartridge();

    private static JoystickButtons ReadGamepad(IGamepadInputService gamepad, UserSettings settings)
    {
        double deadzone = Math.Clamp(settings.ControllerDeadzonePercent, 0, 50) / 100.0;
        GamepadState state = gamepad.GetState(settings.ControllerSlotIndex, deadzone);
        if (!state.IsConnected)
        {
            return JoystickButtons.None;
        }

        JoystickButtons buttons = JoystickButtons.None;
        if ((state.Buttons & GamepadButtons.DPadUp) != 0 || state.LeftThumbY >= 0.5) buttons |= JoystickButtons.Up;
        if ((state.Buttons & GamepadButtons.DPadDown) != 0 || state.LeftThumbY <= -0.5) buttons |= JoystickButtons.Down;
        if ((state.Buttons & GamepadButtons.DPadLeft) != 0 || state.LeftThumbX <= -0.5) buttons |= JoystickButtons.Left;
        if ((state.Buttons & GamepadButtons.DPadRight) != 0 || state.LeftThumbX >= 0.5) buttons |= JoystickButtons.Right;
        if ((state.Buttons & (GamepadButtons.A | GamepadButtons.B)) != 0) buttons |= JoystickButtons.Fire;
        return buttons;
    }

    private static CoCoKey? MapKey(Key key) => key switch
    {
        >= Key.A and <= Key.Z => CoCoKey.A + (key - Key.A),
        >= Key.D0 and <= Key.D9 => CoCoKey.D0 + (key - Key.D0),
        Key.Enter => CoCoKey.Enter,
        Key.Space => CoCoKey.Space,
        Key.Back => CoCoKey.Left,
        Key.Up => CoCoKey.Up,
        Key.Down => CoCoKey.Down,
        Key.Left => CoCoKey.Left,
        Key.Right => CoCoKey.Right,
        Key.Escape => CoCoKey.Break,
        Key.Home => CoCoKey.Clear,
        Key.LeftShift or Key.RightShift => CoCoKey.Shift,
        Key.OemMinus => CoCoKey.Minus,
        Key.OemPeriod => CoCoKey.Period,
        Key.OemComma => CoCoKey.Comma,
        Key.OemQuestion => CoCoKey.Slash,
        Key.Oem1 => CoCoKey.Semicolon,
        _ => null
    };

    private void OnSettingsChanged(object? sender, UserSettings settings) => UpdateAudioSettings(settings);

    private void UpdateAudioSettings(UserSettings settings) =>
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    protected override void OnDisposing()
    {
        _ = _session.StopWavRecording();
        _session.HostGamepad = null;
        _audioPlayer.Dispose();
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }
}
