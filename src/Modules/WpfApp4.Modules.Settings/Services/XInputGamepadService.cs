using System.Runtime.InteropServices;
using WpfApp4.Services;

namespace WpfApp4.Modules.Settings.Services;

/// <summary>
/// Native Windows XInput gamepad polling and vibration service (supports Xbox 360 / One / Series X|S
/// and XInput-compatible controllers across slots 0..3 with zero NuGet dependencies).
/// </summary>
public sealed class XInputGamepadService : IGamepadInputService
{
    private const uint ErrorSuccess = 0;

    public GamepadState GetState(int slotIndex, double deadzone = 0.12)
    {
        if (slotIndex is < 0 or >= IGamepadInputService.MaxSlots)
        {
            return new GamepadState(false, slotIndex, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        }

        try
        {
            uint result = NativeMethods.XInputGetState((uint)slotIndex, out NativeMethods.XInputState raw);
            if (result != ErrorSuccess)
            {
                return new GamepadState(false, slotIndex, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
            }

            double dz = Math.Clamp(deadzone, 0.0, 0.5);
            return new GamepadState(
                IsConnected: true,
                SlotIndex: slotIndex,
                Buttons: (GamepadButtons)raw.Gamepad.Buttons,
                LeftTrigger: raw.Gamepad.LeftTrigger / 255.0,
                RightTrigger: raw.Gamepad.RightTrigger / 255.0,
                LeftThumbX: NormalizeAxis(raw.Gamepad.ThumbLX, dz),
                LeftThumbY: NormalizeAxis(raw.Gamepad.ThumbLY, dz),
                RightThumbX: NormalizeAxis(raw.Gamepad.ThumbRX, dz),
                RightThumbY: NormalizeAxis(raw.Gamepad.ThumbRY, dz));
        }
        catch (DllNotFoundException)
        {
            return new GamepadState(false, slotIndex, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        }
    }

    public IReadOnlyList<int> GetConnectedSlots()
    {
        List<int> connected = [];
        for (int i = 0; i < IGamepadInputService.MaxSlots; i++)
        {
            if (GetState(i).IsConnected)
            {
                connected.Add(i);
            }
        }

        return connected;
    }

    public bool SetVibration(int slotIndex, double leftMotor, double rightMotor)
    {
        if (slotIndex is < 0 or >= IGamepadInputService.MaxSlots)
        {
            return false;
        }

        try
        {
            NativeMethods.XInputVibration vib = new()
            {
                LeftMotorSpeed = (ushort)(Math.Clamp(leftMotor, 0.0, 1.0) * ushort.MaxValue),
                RightMotorSpeed = (ushort)(Math.Clamp(rightMotor, 0.0, 1.0) * ushort.MaxValue)
            };

            return NativeMethods.XInputSetState((uint)slotIndex, ref vib) == ErrorSuccess;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }

    internal static double NormalizeAxis(short rawValue, double deadzone)
    {
        double normalized = rawValue >= 0
            ? rawValue / 32767.0
            : rawValue / 32768.0;

        double abs = Math.Abs(normalized);
        if (abs <= deadzone)
        {
            return 0.0;
        }

        double scaled = (abs - deadzone) / (1.0 - deadzone);
        return Math.Clamp(Math.Sign(normalized) * scaled, -1.0, 1.0);
    }

    private static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct XInputGamepad
        {
            public ushort Buttons;
            public byte LeftTrigger;
            public byte RightTrigger;
            public short ThumbLX;
            public short ThumbLY;
            public short ThumbRX;
            public short ThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct XInputState
        {
            public uint PacketNumber;
            public XInputGamepad Gamepad;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct XInputVibration
        {
            public ushort LeftMotorSpeed;
            public ushort RightMotorSpeed;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint XInputGetState(uint dwUserIndex, out XInputState pState);

        [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint XInputSetState(uint dwUserIndex, ref XInputVibration pVibration);
    }
}
