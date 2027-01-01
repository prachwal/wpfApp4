using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.ZxSpectrum.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>
/// MVVM ViewModel for the Kempston Joystick (Port 1) mapped to the user's configured
/// physical gamepad controller slot, deadzone, and target button bindings.
/// </summary>
public sealed partial class ZxControllerViewModel : ObservableObject
{
    private static readonly IReadOnlyList<int> SinglePort = [1];
    private static readonly IReadOnlyList<int> TimexPorts = [1, 2];

    private readonly ZxSpectrumEmulatorSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly IGamepadInputService? _gamepadInputService;

    public ZxControllerViewModel(
        ZxSpectrumEmulatorSession session,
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

        SelectedPort = 1;

        RefreshFromSettings();
    }

    public ILocalizationService Loc { get; }

    public IReadOnlyList<int> AvailablePorts => _session.SelectedModel.HasTimexJoysticks ? TimexPorts : SinglePort;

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

    partial void OnSelectedPortChanged(int value) => RefreshFromSettings();

    public void RefreshFromSettings()
    {
        IReadOnlyList<int> ports = AvailablePorts;
        if (!ports.Contains(SelectedPort))
        {
            SelectedPort = 1;
        }

        OnPropertyChanged(nameof(AvailablePorts));

        UserSettings s = _userSettingsService.Current;
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            s, SelectedPort, fallbackPort: 1, machineKey: "zxspectrum");
        int slot = GamepadBindingEvaluator.ResolveSlotForPort(
            s, SelectedPort, fallbackPort: 1, machineKey: "zxspectrum");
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
                settings, port, fallbackPort: 1, machineKey: "zxspectrum");
            GamepadState state = GamepadBindingEvaluator.GetStateForPort(
                _gamepadInputService, settings, port, fallbackPort: 1, machineKey: "zxspectrum");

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
