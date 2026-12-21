using WpfApp4.Emu.Machines.CreatiVision;
using Xunit;

namespace WpfApp4.Emu.Machines.CreatiVision.Tests;

public sealed class CreatiVisionTapeAudioTests
{
    private static byte[] Wave(bool stereo)
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        int channels = stereo ? 2 : 1;
        writer.Write("RIFF"u8); writer.Write(36 + 1000 * channels * 2);
        writer.Write("WAVEfmt "u8); writer.Write(16); writer.Write((short)1);
        writer.Write((short)channels); writer.Write(44100); writer.Write(44100 * channels * 2);
        writer.Write((short)(channels * 2)); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(1000 * channels * 2);
        for (int i = 0; i < 1000; i++)
        {
            writer.Write((short)-12000);
            if (stereo) writer.Write((short)12000);
        }
        return stream.ToArray();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RightChannelIsAudioAndLeftRemainsData(bool stereo)
    {
        CreatiVisionTape tape = new(Wave(stereo)) { Playing = true };
        Assert.Equal(0, tape.Input);
        tape.Advance(1000);
        Span<short> samples = stackalloc short[8];
        int count = tape.ReadAudio(samples, motorOn: true);
        if (stereo)
        {
            Assert.True(count > 0);
            Assert.Equal(12000, samples[0]);
        }
        else Assert.Equal(0, count);
        var state = tape.Capture();
        CreatiVisionTape restored = CreatiVisionTape.Restore(state);
        Assert.Equal(tape.Input, restored.Input);
        restored.Advance(1000);
        Assert.Equal(stereo, restored.ReadAudio(samples, motorOn: true) > 0);
        Assert.Equal(0, restored.ReadAudio(samples, motorOn: false));
    }

    [Fact]
    public void StopDiscardsQueuedAudioAndResumeKeepsPosition()
    {
        CreatiVisionTape tape = new(Wave(stereo: true)) { Playing = true };
        tape.Advance(1000);
        long position = tape.Capture().Position;
        tape.Playing = false;
        Span<short> samples = stackalloc short[8];
        Assert.Equal(0, tape.ReadAudio(samples, motorOn: true));
        tape.Playing = true;
        Assert.Equal(position, tape.Capture().Position);
        tape.Advance(1000);
        Assert.True(tape.ReadAudio(samples, motorOn: true) > 0);
    }

    [Fact]
    public void BusMixesStereoAudioOnlyWhileMotorRuns()
    {
        CreatiVisionBus stereo = new() { Tape = new CreatiVisionTape(Wave(stereo: true)) { Playing = true } };
        CreatiVisionBus mono = new() { Tape = new CreatiVisionTape(Wave(stereo: false)) { Playing = true } };
        foreach (CreatiVisionBus bus in new[] { stereo, mono })
        {
            bus.Write(0x1000, 0x40);
            bus.Write(0x1001, 0x04);
            bus.Write(0x1000, 0x00);
            bus.Advance(10000);
        }
        short[] stereoSamples = new short[512], monoSamples = new short[512];
        int count = stereo.ReadSamples(stereoSamples);
        Assert.True(count > 0);
        Assert.Equal(count, mono.ReadSamples(monoSamples));
        Assert.NotEqual(stereoSamples[..count], monoSamples[..count]);
        long position = stereo.Tape!.Capture().Position;
        stereo.Write(0x1000, 0x40);
        stereo.Advance(10000);
        Assert.Equal(position, stereo.Tape.Capture().Position);
        mono.Write(0x1000, 0x40);
        mono.Advance(10000);
        count = stereo.ReadSamples(stereoSamples);
        Assert.Equal(count, mono.ReadSamples(monoSamples));
        Assert.Equal(stereoSamples[..count], monoSamples[..count]);
    }
}
