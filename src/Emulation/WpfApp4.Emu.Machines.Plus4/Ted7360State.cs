namespace WpfApp4.Emu.Machines.Plus4;

public sealed record Ted7360State(
    int Version, bool Pal, int SampleRate, byte[] Registers, uint[] Canvas,
    int Line, int LineCycle, long Frames, ushort T1, ushort T1Latch, ushort T2, ushort T3,
    bool T1Run, bool T2Run, bool T3Run, byte Status, bool RomSelected,
    short[] AudioQueue, double SampleAccumulator, double Phase1, double Phase2,
    byte Lfsr, bool NoiseBit, short LastSample)
{
    public const int CurrentVersion = 1;
}
