namespace WpfApp4.Emu.Devices.Vic6560;

public sealed record Vic6560State(
    int Version, Vic6560Standard Standard, int SampleRate, byte[] Registers, double[] AudioPhases,
    short[] Ring, int RingRead, int RingCount, short LastSample, ushort NoiseLfsr,
    int RasterLine, long LineCycles, double SampleAccumulator, uint[] FrameBuffer, int FrameWidth, int FrameHeight,
    byte LightPenX, byte LightPenY, byte PaddleX, byte PaddleY)
{
    public const int CurrentVersion = 1;
}
