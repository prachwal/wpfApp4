namespace WpfApp4.Emu.Devices.Via6522;

public sealed record Via6522State(
    int Version, byte Orb, byte Ora, byte Ddrb, byte Ddra, byte Sr, byte Acr, byte Pcr, byte Ifr, byte Ier,
    ushort T1Latch, ushort T2Latch, ushort T1Counter, ushort T2Counter, long T1Remaining, long T2Remaining,
    long Ca2PulseCycles, long Cb2PulseCycles, int ShiftCount, bool ShiftActive,
    bool T1Running, bool T2Running, bool T1Pb7, bool T1InterruptArmed, bool T2InterruptArmed,
    byte LatchedPortA, byte LatchedPortB, bool Ca1, bool Ca2, bool Cb1, bool Cb2, bool Cb1Output,
    byte PortAInput, byte PortBInput)
{
    public const int CurrentVersion = 1;
}
