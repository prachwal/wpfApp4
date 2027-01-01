using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels.Emulator;

public enum C64ControlPortMode
{
    Joystick = 0,
    Paddle = 1
}

/// <summary>
/// MVVM ViewModel for the mapped physical controller panel (Joystick Port 1/2 &amp; Paddle)
/// synced with the user's Settings (source controller slot, deadzone, and per-target mappings).
/// </summary>
public sealed partial class EmulatorControllerViewModel : ObservableObject
{
    private readonly C64EmulatorSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly IGamepadInputService? _gamepadInputService;

    public EmulatorControllerViewModel(
        C64EmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IGamepadInputService? gamepadInputService = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(localizationService);

        _session = session;
        _userSettingsService = userSettingsService;
        Loc = localizationService;
        _gamepadInputService = gamepadInputService;

        AvailablePorts = [2, 1];
        AvailableModes = [C64ControlPortMode.Joystick, C64ControlPortMode.Paddle];
        SelectedPort = 2;
        SelectedMode = C64ControlPortMode.Joystick;
        PaddlePosition = 128;

        RefreshFromSettings();
    }

    public ILocalizationService Loc { get; }

    public IReadOnlyList<int> AvailablePorts { get; }

    public IReadOnlyList<C64ControlPortMode> AvailableModes { get; }

    [ObservableProperty]
    public partial int SelectedPort { get; set; }

    [ObservableProperty]
    public partial C64ControlPortMode SelectedMode { get; set; }

    [ObservableProperty]
    public partial bool IsPaddleMode { get; set; }

    [ObservableProperty]
    public partial bool IsGamepadConnected { get; set; }

    [ObservableProperty]
    public partial string SourceSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool UpActive { get; set; }

    [ObservableProperty]
    public partial bool DownActive { get; set; }

    [ObservableProperty]
    public partial bool LeftActive { get; set; }

    [ObservableProperty]
    public partial bool RightActive { get; set; }

    [ObservableProperty]
    public partial bool FireActive { get; set; }

    [ObservableProperty]
    public partial int PaddlePosition { get; set; }

    partial void OnSelectedPortChanged(int value) => RefreshFromSettings();

    partial void OnSelectedModeChanged(C64ControlPortMode value)
    {
        IsPaddleMode = value == C64ControlPortMode.Paddle;
        if (!IsPaddleMode)
        {
            _session.SetPaddle(SelectedPort, PaddleState.Disconnected);
        }
    }

    partial void OnPaddlePositionChanged(int value)
    {
        if (IsPaddleMode)
        {
            byte pos = (byte)Math.Clamp(value, 0, 255);
            _session.SetPaddle(SelectedPort, new PaddleState(pos, 0xFF, FireActive));
        }
    }

    public void RefreshFromSettings()
    {
        UserSettings s = _userSettingsService.Current;
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            s, SelectedPort, fallbackPort: SelectedPort, machineKey: "c64");
        int slot = GamepadBindingEvaluator.ResolveSlotForPort(
            s, SelectedPort, fallbackPort: SelectedPort, machineKey: "c64");
        string profileId = assignment.ControllerProfileId ?? s.ControllerProfileId;
        string profileLabel = string.Equals(profileId, "generic", StringComparison.OrdinalIgnoreCase)
            ? "Generic Gamepad"
            : "Xbox Controller";
        int deadzone = Math.Clamp(assignment.DeadzonePercent ?? s.ControllerDeadzonePercent, 0, 50);
        SourceSummary = slot < 0
            ? $"{profileLabel} • Unassigned"
            : string.Create(CultureInfo.InvariantCulture, $"{profileLabel} • Slot {slot + 1} • DZ {deadzone}%");
    }

    private readonly Dictionary<int, JoystickButtons> _remoteJoystick = [];

    /// <summary>Holds a remotely set (MCP) joystick state; gamepad input is added on top of it.</summary>
    public void SetRemoteJoystick(int port, JoystickButtons buttons)
    {
        _remoteJoystick[port] = buttons;
        _session.SetJoystick(port, buttons);
    }

    public void PollAndApply()
    {
        UserSettings settings = _userSettingsService.Current;
        RefreshFromSettings();

        if (_gamepadInputService is null)
        {
            IsGamepadConnected = false;
            return;
        }

        foreach (int port in AvailablePorts)
        {
            bool isSelected = port == SelectedPort;
            GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
                settings, port, fallbackPort: SelectedPort, machineKey: "c64");
            GamepadState state = GamepadBindingEvaluator.GetStateForPort(
                _gamepadInputService, settings, port, fallbackPort: SelectedPort, machineKey: "c64");

            if (!state.IsConnected)
            {
                if (isSelected)
                {
                    IsGamepadConnected = false;
                    UpActive = DownActive = LeftActive = RightActive = FireActive = false;
                }

                _session.SetJoystick(port, _remoteJoystick.GetValueOrDefault(port));
                continue;
            }

            bool usePaddle = (isSelected && SelectedMode == C64ControlPortMode.Paddle)
                || string.Equals(assignment.TargetProfileId, "paddle", StringComparison.OrdinalIgnoreCase);

            if (usePaddle)
            {
                IReadOnlyDictionary<string, string>? paddleMap = GamepadBindingEvaluator.ResolveMappings(settings, assignment, "paddle");
                string axisBinding = paddleMap?.GetValueOrDefault("PaddleAxis") ?? "LStickX";
                string fireBinding = paddleMap?.GetValueOrDefault("Fire") ?? "A";

                double axis = GamepadBindingEvaluator.ReadAxis(axisBinding, state);
                byte mappedPos = (byte)Math.Clamp((int)Math.Round((axis + 1.0) * 127.5), 0, 255);
                bool firePressed = GamepadBindingEvaluator.IsPressed(fireBinding, state);

                if (isSelected)
                {
                    IsGamepadConnected = true;
                    PaddlePosition = mappedPos;
                    FireActive = firePressed;
                    UpActive = DownActive = LeftActive = RightActive = false;
                }

                _session.SetPaddle(port, new PaddleState(mappedPos, 0xFF, firePressed));
                _session.SetJoystick(port, (firePressed ? JoystickButtons.Fire : JoystickButtons.None) | _remoteJoystick.GetValueOrDefault(port));
                continue;
            }

            IReadOnlyDictionary<string, string>? joyMap = GamepadBindingEvaluator.ResolveMappings(settings, assignment, "joystick-1btn");
            bool up = GamepadBindingEvaluator.IsActionPressed(joyMap, "Up", "DPadUp", state) || state.LeftThumbY >= 0.45;
            bool down = GamepadBindingEvaluator.IsActionPressed(joyMap, "Down", "DPadDown", state) || state.LeftThumbY <= -0.45;
            bool left = GamepadBindingEvaluator.IsActionPressed(joyMap, "Left", "DPadLeft", state) || state.LeftThumbX <= -0.45;
            bool right = GamepadBindingEvaluator.IsActionPressed(joyMap, "Right", "DPadRight", state) || state.LeftThumbX >= 0.45;
            bool fire = GamepadBindingEvaluator.IsActionPressed(joyMap, "Fire", "A", state);

            if (isSelected)
            {
                IsGamepadConnected = true;
                UpActive = up;
                DownActive = down;
                LeftActive = left;
                RightActive = right;
                FireActive = fire;
            }

            JoystickButtons buttons = JoystickButtons.None;
            if (up) buttons |= JoystickButtons.Up;
            if (down) buttons |= JoystickButtons.Down;
            if (left) buttons |= JoystickButtons.Left;
            if (right) buttons |= JoystickButtons.Right;
            if (fire) buttons |= JoystickButtons.Fire;

            _session.SetJoystick(port, buttons | _remoteJoystick.GetValueOrDefault(port));
        }
    }
}
