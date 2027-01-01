using WpfApp4.Configuration;

namespace WpfApp4.Services;

[Flags]
public enum GamepadButtons : ushort
{
    None = 0,
    DPadUp = 0x0001,
    DPadDown = 0x0002,
    DPadLeft = 0x0004,
    DPadRight = 0x0008,
    Start = 0x0010,
    Back = 0x0020,
    LeftThumb = 0x0040,
    RightThumb = 0x0080,
    LeftShoulder = 0x0100,
    RightShoulder = 0x0200,
    A = 0x1000,
    B = 0x2000,
    X = 0x4000,
    Y = 0x8000
}

public enum EmulatorControlAction
{
    Up = 0,
    Down = 1,
    Left = 2,
    Right = 3,
    FireA = 4,
    JumpB = 5,
    ActionX = 6,
    ActionY = 7,
    ShoulderLeft = 8,
    ShoulderRight = 9,
    Start = 10,
    Select = 11
}

public readonly record struct GamepadState(
    bool IsConnected,
    int SlotIndex,
    GamepadButtons Buttons,
    double LeftTrigger,
    double RightTrigger,
    double LeftThumbX,
    double LeftThumbY,
    double RightThumbX,
    double RightThumbY);

public sealed record SourceControllerInfo(
    string Id,
    string ProfileId,
    int SlotIndex,
    string DisplayName,
    bool IsConnected);

public sealed record TargetControlDefinition(
    string ActionKey,
    string Label,
    string DefaultBinding,
    bool IsAnalogAxis = false);

public sealed record TargetDeviceProfile(
    string Id,
    string DisplayName,
    string Subtitle,
    IReadOnlyList<TargetControlDefinition> Controls);

public interface IGamepadInputService
{
    public const int MaxSlots = 4;

    GamepadState GetState(int slotIndex, double deadzone = 0.12);

    IReadOnlyList<int> GetConnectedSlots();

    bool SetVibration(int slotIndex, double leftMotor, double rightMotor);
}

public sealed record GamepadPortAssignment(
    int Port,
    int SlotIndex,
    string? TargetProfileId = null,
    string? ControllerProfileId = null,
    int? DeadzonePercent = null);

public static class GamepadBindingEvaluator
{
    public const string GlobalAssignmentKey = "*";

    private static readonly GamepadState DisconnectedState = new(false, -1, GamepadButtons.None, 0, 0, 0, 0, 0, 0);

    public static GamepadPortAssignment ResolveAssignment(UserSettings settings, int port, int fallbackPort, string? machineKey = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        GamepadPortAssignment? machineMatch = FindPortAssignment(settings.ControllerPortAssignments, machineKey, port);
        if (machineMatch is not null)
        {
            return machineMatch;
        }

        GamepadPortAssignment? globalMatch = FindPortAssignment(settings.ControllerPortAssignments, GlobalAssignmentKey, port);
        if (globalMatch is not null)
        {
            return globalMatch;
        }

        if (port == fallbackPort)
        {
            return new GamepadPortAssignment(port, settings.ControllerSlotIndex);
        }

        return new GamepadPortAssignment(port, -1);
    }

    public static int ResolveSlotForPort(UserSettings settings, int port, int fallbackPort, string? machineKey = null)
    {
        GamepadPortAssignment assignment = ResolveAssignment(settings, port, fallbackPort, machineKey);
        return ClampSlot(assignment.SlotIndex);
    }

    public static GamepadState GetStateForPort(
        IGamepadInputService? service,
        UserSettings settings,
        int port,
        int fallbackPort,
        string? machineKey = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (service is null)
        {
            return DisconnectedState;
        }

        GamepadPortAssignment assignment = ResolveAssignment(settings, port, fallbackPort, machineKey);
        int slot = ClampSlot(assignment.SlotIndex);
        if (slot < 0)
        {
            return DisconnectedState;
        }

        int deadzonePercent = assignment.DeadzonePercent ?? settings.ControllerDeadzonePercent;
        double deadzone = Math.Clamp(deadzonePercent, 0, 50) / 100.0;
        return service.GetState(slot, deadzone);
    }

    public static double ReadAxis(string binding, GamepadState state)
    {
        if (!state.IsConnected || string.IsNullOrWhiteSpace(binding))
        {
            return 0.0;
        }

        return binding switch
        {
            "LStickX" => state.LeftThumbX,
            "LStickY" => state.LeftThumbY,
            "RStickX" => state.RightThumbX,
            "RStickY" => state.RightThumbY,
            "LT" => state.LeftTrigger,
            "RT" => state.RightTrigger,
            _ => 0.0
        };
    }

    public static bool IsPressed(string binding, GamepadState state, double threshold = 0.45)
    {
        if (!state.IsConnected || string.IsNullOrWhiteSpace(binding))
        {
            return false;
        }

        GamepadButtons buttons = state.Buttons;
        return binding switch
        {
            "A" => (buttons & GamepadButtons.A) != 0,
            "B" => (buttons & GamepadButtons.B) != 0,
            "X" => (buttons & GamepadButtons.X) != 0,
            "Y" => (buttons & GamepadButtons.Y) != 0,
            "LB" => (buttons & GamepadButtons.LeftShoulder) != 0,
            "RB" => (buttons & GamepadButtons.RightShoulder) != 0,
            "Start" => (buttons & GamepadButtons.Start) != 0,
            "Back" => (buttons & GamepadButtons.Back) != 0,
            "L3" => (buttons & GamepadButtons.LeftThumb) != 0,
            "R3" => (buttons & GamepadButtons.RightThumb) != 0,
            "DPadUp" => (buttons & GamepadButtons.DPadUp) != 0,
            "DPadDown" => (buttons & GamepadButtons.DPadDown) != 0,
            "DPadLeft" => (buttons & GamepadButtons.DPadLeft) != 0,
            "DPadRight" => (buttons & GamepadButtons.DPadRight) != 0,
            "LT" => state.LeftTrigger >= threshold,
            "RT" => state.RightTrigger >= threshold,
            "LStickUp" => state.LeftThumbY >= threshold,
            "LStickDown" => state.LeftThumbY <= -threshold,
            "LStickLeft" => state.LeftThumbX <= -threshold,
            "LStickRight" => state.LeftThumbX >= threshold,
            "RStickUp" => state.RightThumbY >= threshold,
            "RStickDown" => state.RightThumbY <= -threshold,
            "RStickLeft" => state.RightThumbX <= -threshold,
            "RStickRight" => state.RightThumbX >= threshold,
            _ => false
        };
    }

    public static bool IsActionPressed(
        IReadOnlyDictionary<string, string>? mappings,
        string action,
        string defaultBinding,
        GamepadState state,
        double threshold = 0.45)
    {
        string binding = mappings is not null
            && !string.IsNullOrWhiteSpace(action)
            && mappings.TryGetValue(action, out string? configured)
            && !string.IsNullOrWhiteSpace(configured)
                ? configured
                : defaultBinding;

        return IsPressed(binding, state, threshold);
    }

    public static IReadOnlyDictionary<string, string>? ResolveMappings(
        UserSettings settings,
        GamepadPortAssignment assignment,
        string defaultTargetProfileId)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(assignment);

        string targetProfileId = !string.IsNullOrWhiteSpace(assignment.TargetProfileId)
            ? assignment.TargetProfileId
            : defaultTargetProfileId;

        if (string.IsNullOrWhiteSpace(targetProfileId))
        {
            return null;
        }

        if (settings.ControllerTargetMappings is not null
            && settings.ControllerTargetMappings.TryGetValue(targetProfileId, out Dictionary<string, string>? targetMappings))
        {
            return targetMappings;
        }

        if (string.Equals(settings.ControllerTargetProfileId, targetProfileId, StringComparison.OrdinalIgnoreCase))
        {
            return settings.ControllerMappings;
        }

        return null;
    }

    private static int ClampSlot(int slotIndex) =>
        slotIndex < 0 ? -1 : Math.Clamp(slotIndex, 0, IGamepadInputService.MaxSlots - 1);

    private static GamepadPortAssignment? FindPortAssignment(
        Dictionary<string, List<GamepadPortAssignment>>? assignments,
        string? key,
        int port)
    {
        if (assignments is null
            || string.IsNullOrWhiteSpace(key)
            || !assignments.TryGetValue(key, out List<GamepadPortAssignment>? entries)
            || entries is null)
        {
            return null;
        }

        foreach (GamepadPortAssignment entry in entries)
        {
            if (entry is not null && entry.Port == port)
            {
                return entry;
            }
        }

        return null;
    }
}
