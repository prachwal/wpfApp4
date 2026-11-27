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
