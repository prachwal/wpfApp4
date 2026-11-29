using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Devices.Vic6560;

namespace WpfApp4.Emu.Machines.Vic20;

public sealed record Vic20BusState(int Version, int RamSize, byte[] Ram, byte[] ColorRam, bool[] RamPages,
    Via6522State Via1, Via6522State Via2, Vic6560State Vic, int Joystick, int Paddle, bool LightPenButton,
    long FrameVersion)
{
    public const int CurrentVersion = 1;
}
