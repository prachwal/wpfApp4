namespace WpfApp4.Emu.Machines.Plus4;

public sealed record Plus4BusState(int Version, int RamSize, byte[] Ram, Ted7360State Ted,
    byte PortDdr, byte PortLatch, byte Fd30, byte Ff08, int LowBank, int HighBank,
    bool HalfCycle, long FrameVersion)
{
    public const int CurrentVersion = 1;
}
