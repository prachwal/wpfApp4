using WpfApp4.Emu.Machines.SinclairQl;

namespace WpfApp4.Emu.Machines.SinclairQl.Tests;

public sealed class QlSoundTests
{
    [Fact]
    public void PitchFiftyProducesApproximately189Hz()
    {
        QlSound sound = new();
        sound.Start(50, 50, 0, 0, 0, 0, 0, 0);
        sound.Advance(SinclairQlProfile.CpuClockHz / 10);
        short[] samples = new short[sound.SampleRate / 10];
        int count = sound.ReadSamples(samples);

        int transitions = 0;
        for (int i = 1; i < count; i++)
            if ((samples[i - 1] < 0) != (samples[i] < 0)) transitions++;

        Assert.InRange(transitions / 2.0 * 10, 184, 194);
    }

    [Fact]
    public void DurationExpiresAndStopMakesFollowingSamplesSilent()
    {
        QlSound sound = new();
        sound.Start(50, 50, 0, 2, 0, 0, 0, 0);
        sound.Advance(2 * 540);
        Assert.False(sound.IsPlaying);

        short[] elapsed = new short[8];
        sound.ReadSamples(elapsed);
        Assert.Contains(elapsed, static sample => sample != 0);

        sound.Start(50, 50, 0, 0, 0, 0, 0, 0);
        sound.Stop();
        sound.Advance(2_000);
        short[] stopped = new short[16];
        sound.ReadSamples(stopped);
        Assert.All(stopped, static sample => Assert.Equal(0, sample));
    }

    [Fact]
    public void SnapshotRestoresSoundPhaseAndDuration()
    {
        QlSound sound = new();
        sound.Start(50, 50, 0, 100, 0, 0, 0, 0);
        sound.Advance(12_345);
        QlSoundSnapshot snapshot = sound.Capture();
        sound.Advance(4_000);
        short[] expected = new short[32];
        sound.ReadSamples(expected);

        sound.Restore(snapshot);
        Assert.Equal(snapshot.DurationCycles, sound.Capture().DurationCycles);
        sound.Advance(4_000);
        short[] actual = new short[32];
        sound.ReadSamples(actual);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void IpcSoundCommandsStartAndStopGeneratedAudio()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        WriteIpcBits(io, 10, 4);
        byte[] parameters = [50, 50, 0, 0, 0, 0, 0, 0];
        foreach (byte value in parameters) WriteIpcBits(io, value, 8);
        Assert.True(io.Ipc.BeepRequested);

        io.Advance(7_500);
        short[] output = new short[44];
        Assert.True(io.Sound.ReadSamples(output) > 0);
        Assert.Contains(output, static sample => sample != 0);

        WriteIpcBits(io, 11, 4);
        Assert.False(io.Ipc.BeepRequested);
    }

    private static void WriteIpcBits(Zx8302Peripheral io, int data, int length)
    {
        for (int bit = length - 1; bit >= 0; bit--)
            io.Write(0x03, (data & (1 << bit)) == 0 ? (byte)0x0C : (byte)0x0E);
    }
}
