using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Msx;
using WpfApp4.Modules.Msx.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>
/// MVVM ViewModel for the mapped physical controller panel (MSX Joystick Port 1 / Port 2)
/// synced with the user's Settings (source controller slot, deadzone, and per-target mappings).
/// </summary>
public sealed partial class MsxControllerViewModel : ObservableObject
{
    private readonly MsxEmulatorSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly IGamepadInputService? _gamepadInputService;

    public MsxControllerViewModel(
        MsxEmulatorSession session,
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

        AvailablePorts = [1, 2];
        SelectedPort = 1;

        RefreshFromSettings();
    }

    public ILocalizationService Loc { get; }

    public IReadOnlyList<int> AvailablePorts { get; }

    [ObservableProperty]
    public partial int SelectedPort { get; set; }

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

    partial void OnSelectedPortChanged(int oldValue, int newValue)
    {
        if (oldValue is 1 or 2 && oldValue != newValue
            && GamepadBindingEvaluator.ResolveSlotForPort(_userSettingsService.Current, oldValue, fallbackPort: newValue, machineKey: MsxModule.ModuleId) < 0)
        {
            _session.SetJoystick(oldValue, _remoteJoystick.GetValueOrDefault(oldValue));
        }

        RefreshFromSettings();
    }

    public void RefreshFromSettings()
    {
        UserSettings s = _userSettingsService.Current;
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            s, SelectedPort, fallbackPort: SelectedPort, machineKey: MsxModule.ModuleId);
        int slot = GamepadBindingEvaluator.ResolveSlotForPort(
            s, SelectedPort, fallbackPort: SelectedPort, machineKey: MsxModule.ModuleId);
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
                settings, port, fallbackPort: SelectedPort, machineKey: MsxModule.ModuleId);
            GamepadState state = GamepadBindingEvaluator.GetStateForPort(
                _gamepadInputService, settings, port, fallbackPort: SelectedPort, machineKey: MsxModule.ModuleId);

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
