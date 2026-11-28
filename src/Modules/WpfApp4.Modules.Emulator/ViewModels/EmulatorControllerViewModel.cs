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
        string profileLabel = string.Equals(s.ControllerProfileId, "generic", StringComparison.OrdinalIgnoreCase)
            ? "Generic Gamepad"
            : "Xbox Controller";
        SourceSummary = string.Create(CultureInfo.InvariantCulture, $"{profileLabel} • Slot {s.ControllerSlotIndex + 1} • DZ {s.ControllerDeadzonePercent}%");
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

        double deadzone = Math.Clamp(settings.ControllerDeadzonePercent, 0, 50) / 100.0;
        GamepadState state = _gamepadInputService.GetState(settings.ControllerSlotIndex, deadzone);
        IsGamepadConnected = state.IsConnected;

        if (!state.IsConnected)
        {
            UpActive = DownActive = LeftActive = RightActive = FireActive = false;
            _session.SetJoystick(SelectedPort, _remoteJoystick.GetValueOrDefault(SelectedPort));
            return;
        }

        if (SelectedMode == C64ControlPortMode.Paddle)
        {
            Dictionary<string, string>? paddleMap = settings.ControllerTargetMappings.GetValueOrDefault("paddle");
            string axisBinding = paddleMap?.GetValueOrDefault("PaddleAxis") ?? "LStickX";
            string fireBinding = paddleMap?.GetValueOrDefault("Fire") ?? "A";

            double axis = ReadAxis(axisBinding, state);
            int mappedPos = (int)Math.Round((axis + 1.0) * 127.5);
            PaddlePosition = Math.Clamp(mappedPos, 0, 255);
            FireActive = IsInputPressed(fireBinding, state);
            UpActive = DownActive = LeftActive = RightActive = false;

            _session.SetPaddle(SelectedPort, new PaddleState((byte)PaddlePosition, 0xFF, FireActive));
            _session.SetJoystick(SelectedPort, (FireActive ? JoystickButtons.Fire : JoystickButtons.None) | _remoteJoystick.GetValueOrDefault(SelectedPort));
            return;
        }

        Dictionary<string, string>? joyMap = settings.ControllerTargetMappings.GetValueOrDefault("joystick-1btn");
        bool up = IsInputPressed(joyMap?.GetValueOrDefault("Up") ?? "DPadUp", state) || state.LeftThumbY >= 0.45;
        bool down = IsInputPressed(joyMap?.GetValueOrDefault("Down") ?? "DPadDown", state) || state.LeftThumbY <= -0.45;
        bool left = IsInputPressed(joyMap?.GetValueOrDefault("Left") ?? "DPadLeft", state) || state.LeftThumbX <= -0.45;
        bool right = IsInputPressed(joyMap?.GetValueOrDefault("Right") ?? "DPadRight", state) || state.LeftThumbX >= 0.45;
        bool fire = IsInputPressed(joyMap?.GetValueOrDefault("Fire") ?? "A", state);

        UpActive = up;
        DownActive = down;
        LeftActive = left;
        RightActive = right;
        FireActive = fire;

        JoystickButtons buttons = JoystickButtons.None;
        if (up) buttons |= JoystickButtons.Up;
        if (down) buttons |= JoystickButtons.Down;
        if (left) buttons |= JoystickButtons.Left;
        if (right) buttons |= JoystickButtons.Right;
        if (fire) buttons |= JoystickButtons.Fire;

        _session.SetJoystick(SelectedPort, buttons | _remoteJoystick.GetValueOrDefault(SelectedPort));
    }

    private static double ReadAxis(string binding, GamepadState state) => binding switch
    {
        "LStickX" => state.LeftThumbX,
        "LStickY" => state.LeftThumbY,
        "RStickX" => state.RightThumbX,
        "RStickY" => state.RightThumbY,
        _ => state.LeftThumbX
    };

    private static bool IsInputPressed(string binding, GamepadState state)
    {
        GamepadButtons b = state.Buttons;
        return binding switch
        {
            "A" => (b & GamepadButtons.A) != 0,
            "B" => (b & GamepadButtons.B) != 0,
            "X" => (b & GamepadButtons.X) != 0,
            "Y" => (b & GamepadButtons.Y) != 0,
            "LB" => (b & GamepadButtons.LeftShoulder) != 0,
            "RB" => (b & GamepadButtons.RightShoulder) != 0,
            "Start" => (b & GamepadButtons.Start) != 0,
            "Back" => (b & GamepadButtons.Back) != 0,
            "L3" => (b & GamepadButtons.LeftThumb) != 0,
            "R3" => (b & GamepadButtons.RightThumb) != 0,
            "DPadUp" => (b & GamepadButtons.DPadUp) != 0,
            "DPadDown" => (b & GamepadButtons.DPadDown) != 0,
            "DPadLeft" => (b & GamepadButtons.DPadLeft) != 0,
            "DPadRight" => (b & GamepadButtons.DPadRight) != 0,
            "LT" => state.LeftTrigger >= 0.5,
            "RT" => state.RightTrigger >= 0.5,
            "LStickUp" => state.LeftThumbY >= 0.5,
            "LStickDown" => state.LeftThumbY <= -0.5,
            "LStickLeft" => state.LeftThumbX <= -0.5,
            "LStickRight" => state.LeftThumbX >= 0.5,
            _ => false
        };
    }
}
