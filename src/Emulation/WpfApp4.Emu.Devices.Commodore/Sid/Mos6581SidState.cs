namespace WpfApp4.Emu.Devices.Sid;

public sealed record Mos6581SidState(
    int Version, SidModel Model, int SampleRate, double ClockHz,
    byte[] Registers, uint[] Phase, ushort[] Oscillator, uint[] Lfsr,
    bool[] PreviousNoiseClock, bool[] PreviousGate, byte[] Envelope, ushort[] EnvelopeCounter,
    byte[] ExponentialCounter, byte[] ExponentialPeriod, byte[] EnvelopeState,
    short[] Ring, int RingRead, int RingCount, byte PotInputX, byte PotInputY, byte PotX, byte PotY,
    int PotSampleCycles, float LowPass, float BandPass, double SampleAccumulator, short LastSample,
    bool OscillatorsStale)
{
    public const int CurrentVersion = 1;
}
