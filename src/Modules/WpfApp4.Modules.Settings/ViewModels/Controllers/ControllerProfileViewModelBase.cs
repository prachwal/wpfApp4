using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Services;

namespace WpfApp4.ViewModels.Controllers;

/// <summary>
/// Base MVVM ViewModel for a physical controller profile with live full-function tester
/// (buttons, D-Pad, analog triggers, dual sticks, rumble) and dynamic target-device remapping.
/// </summary>
public abstract partial class ControllerProfileViewModelBase : ObservableObject
{
    private const double StickCanvasCenter = 26.0;
    private const double StickCanvasRadius = 22.0;

    private readonly IGamepadInputService _gamepadService;
    private ControllerMappingItem? _capturingItem;

    protected ControllerProfileViewModelBase(
        ILocalizationService localizationService,
        IGamepadInputService gamepadService)
    {
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(gamepadService);

        Loc = localizationService;
        _gamepadService = gamepadService;

        LeftStickDotX = StickCanvasCenter;
        LeftStickDotY = StickCanvasCenter;
        RightStickDotX = StickCanvasCenter;
        RightStickDotY = StickCanvasCenter;

        LoadTargetProfile(TargetDeviceProfileCatalog.FindOrDefault(TargetDeviceProfileCatalog.DefaultTargetId), saved: null);
    }

    public ILocalizationService Loc { get; }

    public abstract string ProfileId { get; }

    public abstract string DisplayName { get; }

    public abstract string Subtitle { get; }

    public ObservableCollection<ControllerMappingItem> Mappings { get; } = [];

    public int ActiveSlotIndex { get; set; }

    public string ActiveTargetProfileId { get; private set; } = TargetDeviceProfileCatalog.DefaultTargetId;

    [ObservableProperty]
    public partial string TargetDeviceTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TargetDeviceSubtitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsConnected { get; set; }

    [ObservableProperty]
    public partial string ConnectionStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsAPressed { get; set; }

    [ObservableProperty]
    public partial bool IsBPressed { get; set; }

    [ObservableProperty]
    public partial bool IsXPressed { get; set; }

    [ObservableProperty]
    public partial bool IsYPressed { get; set; }

    [ObservableProperty]
    public partial bool IsLbPressed { get; set; }

    [ObservableProperty]
    public partial bool IsRbPressed { get; set; }

    [ObservableProperty]
    public partial bool IsBackPressed { get; set; }

    [ObservableProperty]
    public partial bool IsStartPressed { get; set; }

    [ObservableProperty]
    public partial bool IsLeftStickPressed { get; set; }

    [ObservableProperty]
    public partial bool IsRightStickPressed { get; set; }

    [ObservableProperty]
    public partial bool IsDPadUp { get; set; }

    [ObservableProperty]
    public partial bool IsDPadDown { get; set; }

    [ObservableProperty]
    public partial bool IsDPadLeft { get; set; }

    [ObservableProperty]
    public partial bool IsDPadRight { get; set; }

    [ObservableProperty]
    public partial double LeftTriggerPercent { get; set; }

    [ObservableProperty]
    public partial double RightTriggerPercent { get; set; }

    [ObservableProperty]
    public partial double LeftStickDotX { get; set; }

    [ObservableProperty]
    public partial double LeftStickDotY { get; set; }

    [ObservableProperty]
    public partial double RightStickDotX { get; set; }

    [ObservableProperty]
    public partial double RightStickDotY { get; set; }

    [ObservableProperty]
    public partial string LeftStickText { get; set; } = "0.00, 0.00";

    [ObservableProperty]
    public partial string RightStickText { get; set; } = "0.00, 0.00";

    [ObservableProperty]
    public partial string LastInputText { get; set; } = "—";

    [ObservableProperty]
    public partial bool IsRumbling { get; set; }

    public event EventHandler? MappingsChanged;

    public void LoadTargetProfile(TargetDeviceProfile targetProfile, IReadOnlyDictionary<string, string>? saved)
    {
        ArgumentNullException.ThrowIfNull(targetProfile);

        if (_capturingItem is not null)
        {
            _capturingItem.IsCapturing = false;
            _capturingItem = null;
        }

        ActiveTargetProfileId = targetProfile.Id;
        TargetDeviceTitle = targetProfile.DisplayName;
        TargetDeviceSubtitle = targetProfile.Subtitle;

        Mappings.Clear();
        foreach (TargetControlDefinition control in targetProfile.Controls)
        {
            string defaultBinding = ResolveDefaultBinding(control);
            ControllerMappingItem item = new(control.ActionKey, control.Label, defaultBinding, control.IsAnalogAxis);
            if (saved is not null && saved.TryGetValue(control.ActionKey, out string? bound) && !string.IsNullOrWhiteSpace(bound))
            {
                item.BoundInput = bound;
            }

            Mappings.Add(item);
        }
    }

    protected virtual string ResolveDefaultBinding(TargetControlDefinition control) => control.DefaultBinding;

    public void UpdateFromState(GamepadState state)
    {
        ActiveSlotIndex = state.SlotIndex;
        IsConnected = state.IsConnected;
        ConnectionStatusText = state.IsConnected
            ? Loc.Format("Settings_ControllerConnectedFormat", state.SlotIndex + 1)
            : Loc.Format("Settings_ControllerDisconnectedFormat", state.SlotIndex + 1);

        GamepadButtons b = state.Buttons;
        IsAPressed = (b & GamepadButtons.A) != 0;
        IsBPressed = (b & GamepadButtons.B) != 0;
        IsXPressed = (b & GamepadButtons.X) != 0;
        IsYPressed = (b & GamepadButtons.Y) != 0;
        IsLbPressed = (b & GamepadButtons.LeftShoulder) != 0;
        IsRbPressed = (b & GamepadButtons.RightShoulder) != 0;
        IsBackPressed = (b & GamepadButtons.Back) != 0;
        IsStartPressed = (b & GamepadButtons.Start) != 0;
        IsLeftStickPressed = (b & GamepadButtons.LeftThumb) != 0;
        IsRightStickPressed = (b & GamepadButtons.RightThumb) != 0;

        IsDPadUp = (b & GamepadButtons.DPadUp) != 0;
        IsDPadDown = (b & GamepadButtons.DPadDown) != 0;
        IsDPadLeft = (b & GamepadButtons.DPadLeft) != 0;
        IsDPadRight = (b & GamepadButtons.DPadRight) != 0;

        LeftTriggerPercent = Math.Round(state.LeftTrigger * 100.0, 1);
        RightTriggerPercent = Math.Round(state.RightTrigger * 100.0, 1);

        LeftStickDotX = StickCanvasCenter + state.LeftThumbX * StickCanvasRadius;
        LeftStickDotY = StickCanvasCenter - state.LeftThumbY * StickCanvasRadius;
        RightStickDotX = StickCanvasCenter + state.RightThumbX * StickCanvasRadius;
        RightStickDotY = StickCanvasCenter - state.RightThumbY * StickCanvasRadius;

        LeftStickText = string.Create(CultureInfo.InvariantCulture, $"{state.LeftThumbX:F2}, {state.LeftThumbY:F2}");
        RightStickText = string.Create(CultureInfo.InvariantCulture, $"{state.RightThumbX:F2}, {state.RightThumbY:F2}");

        bool preferAnalogAxis = _capturingItem?.IsAnalogAxis == true;
        string? detectedInput = DetectPrimaryActiveInput(state, preferAnalogAxis);
        if (detectedInput is not null)
        {
            LastInputText = detectedInput;

            if (_capturingItem is { } capturing)
            {
                capturing.BoundInput = detectedInput;
                capturing.IsCapturing = false;
                _capturingItem = null;
                MappingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        foreach (ControllerMappingItem item in Mappings)
        {
            item.IsActive = IsBindingActive(item.BoundInput, state);
        }
    }

    public void ApplySavedMappings(IReadOnlyDictionary<string, string>? saved)
    {
        if (saved is null || saved.Count == 0)
        {
            foreach (ControllerMappingItem item in Mappings)
            {
                item.BoundInput = item.DefaultBinding;
            }

            return;
        }

        foreach (ControllerMappingItem item in Mappings)
        {
            item.BoundInput = saved.TryGetValue(item.ActionKey, out string? bound) && !string.IsNullOrWhiteSpace(bound)
                ? bound
                : item.DefaultBinding;
        }
    }

    public Dictionary<string, string> ExportMappings()
    {
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        foreach (ControllerMappingItem item in Mappings)
        {
            result[item.ActionKey] = item.BoundInput;
        }

        return result;
    }

    [RelayCommand]
    private void BeginCapture(ControllerMappingItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (_capturingItem is not null && !ReferenceEquals(_capturingItem, item))
        {
            _capturingItem.IsCapturing = false;
        }

        bool nextState = !item.IsCapturing;
        item.IsCapturing = nextState;
        _capturingItem = nextState ? item : null;
    }

    [RelayCommand]
    private void ResetMappings()
    {
        if (_capturingItem is not null)
        {
            _capturingItem.IsCapturing = false;
            _capturingItem = null;
        }

        foreach (ControllerMappingItem item in Mappings)
        {
            item.BoundInput = item.DefaultBinding;
        }

        MappingsChanged?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task TestRumbleAsync(CancellationToken cancellationToken)
    {
        if (IsRumbling)
        {
            return;
        }

        IsRumbling = true;
        try
        {
            _gamepadService.SetVibration(ActiveSlotIndex, leftMotor: 0.65, rightMotor: 0.45);
            await Task.Delay(320, cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _gamepadService.SetVibration(ActiveSlotIndex, leftMotor: 0.0, rightMotor: 0.0);
            IsRumbling = false;
        }
    }

    internal static string? DetectPrimaryActiveInput(GamepadState state, bool preferAnalogAxis = false)
    {
        if (!state.IsConnected)
        {
            return null;
        }

        if (preferAnalogAxis)
        {
            if (Math.Abs(state.LeftThumbX) >= 0.5) return "LStickX";
            if (Math.Abs(state.LeftThumbY) >= 0.5) return "LStickY";
            if (Math.Abs(state.RightThumbX) >= 0.5) return "RStickX";
            if (Math.Abs(state.RightThumbY) >= 0.5) return "RStickY";
        }

        GamepadButtons b = state.Buttons;
        if ((b & GamepadButtons.A) != 0) return "A";
        if ((b & GamepadButtons.B) != 0) return "B";
        if ((b & GamepadButtons.X) != 0) return "X";
        if ((b & GamepadButtons.Y) != 0) return "Y";
        if ((b & GamepadButtons.LeftShoulder) != 0) return "LB";
        if ((b & GamepadButtons.RightShoulder) != 0) return "RB";
        if ((b & GamepadButtons.Start) != 0) return "Start";
        if ((b & GamepadButtons.Back) != 0) return "Back";
        if ((b & GamepadButtons.LeftThumb) != 0) return "L3";
        if ((b & GamepadButtons.RightThumb) != 0) return "R3";
        if ((b & GamepadButtons.DPadUp) != 0) return "DPadUp";
        if ((b & GamepadButtons.DPadDown) != 0) return "DPadDown";
        if ((b & GamepadButtons.DPadLeft) != 0) return "DPadLeft";
        if ((b & GamepadButtons.DPadRight) != 0) return "DPadRight";
        if (state.LeftTrigger >= 0.5) return "LT";
        if (state.RightTrigger >= 0.5) return "RT";
        if (state.LeftThumbY >= 0.65) return "LStickUp";
        if (state.LeftThumbY <= -0.65) return "LStickDown";
        if (state.LeftThumbX <= -0.65) return "LStickLeft";
        if (state.LeftThumbX >= 0.65) return "LStickRight";
        if (state.RightThumbY >= 0.65) return "RStickUp";
        if (state.RightThumbY <= -0.65) return "RStickDown";
        if (state.RightThumbX <= -0.65) return "RStickLeft";
        if (state.RightThumbX >= 0.65) return "RStickRight";
        return null;
    }

    internal static bool IsBindingActive(string binding, GamepadState state)
    {
        if (!state.IsConnected || string.IsNullOrWhiteSpace(binding))
        {
            return false;
        }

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
            "LStickX" => Math.Abs(state.LeftThumbX) >= 0.15,
            "LStickY" => Math.Abs(state.LeftThumbY) >= 0.15,
            "RStickX" => Math.Abs(state.RightThumbX) >= 0.15,
            "RStickY" => Math.Abs(state.RightThumbY) >= 0.15,
            "LStickUp" => state.LeftThumbY >= 0.5,
            "LStickDown" => state.LeftThumbY <= -0.5,
            "LStickLeft" => state.LeftThumbX <= -0.5,
            "LStickRight" => state.LeftThumbX >= 0.5,
            "RStickUp" => state.RightThumbY >= 0.5,
            "RStickDown" => state.RightThumbY <= -0.5,
            "RStickLeft" => state.RightThumbX <= -0.5,
            "RStickRight" => state.RightThumbX >= 0.5,
            _ => false
        };
    }
}
