using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Devices.Pc.Tests;

public sealed class SoundBlaster16Tests
{
    private sealed class Dma : ISoundBlasterDma
    {
        public Queue<byte> Bytes { get; } = new();
        public Queue<ushort> Words { get; } = new();
        public bool ReadByte(out byte value, out bool terminalCount)
        {
            terminalCount = false;
            return Bytes.TryDequeue(out value);
        }
        public bool ReadWord(out ushort value, out bool terminalCount)
        {
            terminalCount = false;
            return Words.TryDequeue(out value);
        }
    }

    private static void Command(SoundBlaster sb, params byte[] bytes)
    {
        foreach (byte value in bytes)
        {
            sb.Out(0x22C, value);
            sb.Advance(1);
        }
    }

    [Fact]
    public void WordPlayback_UsesWordDmaAndSeparateInterruptAcknowledgement()
    {
        var dma = new Dma();
        dma.Words.Enqueue(0x8000);
        int interrupts = 0;
        var sb = new SoundBlaster(0x220, 44_100, dma, () => interrupts++, SoundBlasterModel.Sb16);
        Command(sb, 0x41, 0xAC, 0x44, 0xB0, 0x10, 0, 0);
        sb.Advance(4);
        Assert.Equal(1, interrupts);
        Assert.Equal(short.MinValue, sb.CaptureState().Hold);
        sb.Out(0x224, 0x82);
        Assert.Equal(0x22, sb.In(0x225));
        sb.In(0x22E);
        Assert.True(sb.IrqPending);
        sb.In(0x22F);
        Assert.False(sb.IrqPending);
    }

    [Theory]
    [InlineData(0x17, 4)]
    [InlineData(0x77, 3)]
    [InlineData(0x75, 2)]
    public void Adpcm_DrainsPackedSamplesBeforeInterruptAndRestoresMidByte(byte command, int samplesPerByte)
    {
        var dma = new Dma();
        dma.Bytes.Enqueue(128);
        dma.Bytes.Enqueue(0x55);
        int interrupts = 0;
        var sb = new SoundBlaster(0x220, 44_100, dma, () => interrupts++, SoundBlasterModel.Sb16);
        Command(sb, 0x41, 0xAC, 0x44, command, 1, 0);
        // The command helper advances one tick after the final byte, consuming the reference.
        sb.Advance(1);
        var state = sb.CaptureState();
        Assert.Equal(0, interrupts);
        sb.Advance(samplesPerByte);
        Assert.Equal(1, interrupts);
        sb.RestoreState(state);
        sb.Advance(samplesPerByte);
        Assert.Equal(2, interrupts);
    }

    [Fact]
    public void StereoPlayback_AveragesBothWordsInEachFrame()
    {
        var dma = new Dma();
        dma.Words.Enqueue(0x4000);
        dma.Words.Enqueue(0x2000);
        var sb = new SoundBlaster(0x220, 44_100, dma, () => { }, SoundBlasterModel.Sb16);
        Command(sb, 0x41, 0xAC, 0x44, 0xB0, 0x30, 1, 0);
        Assert.Equal(12_288, sb.CaptureState().PreviousValue);
        Assert.Empty(dma.Words);
    }

    [Fact]
    public void Sb2_StillReportsVersionTwoAndRejectsWordCommands()
    {
        var sb = new SoundBlaster(0x220, 44_100, new Dma(), () => { });
        Command(sb, 0xE1);
        Assert.Equal(2, sb.In(0x22A));
        Assert.Equal(1, sb.In(0x22A));
        Command(sb, 0xB0);
        Assert.False(sb.DmaActive);
    }
}
