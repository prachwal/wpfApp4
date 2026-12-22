using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Devices.Pc.Tests;

public sealed class SoundBlaster2Tests
{
    private sealed class Dma : ISoundBlasterDma
    {
        public int Reads { get; private set; }
        public bool ReadByte(out byte value, out bool terminalCount)
        {
            value = (byte)(128 + (Reads++ & 63));
            terminalCount = false;
            return true;
        }
    }

    private static void Command(SoundBlaster sb, params byte[] bytes)
    {
        foreach (byte value in bytes)
        {
            sb.Out(0x22C, value);
            sb.Advance(10);
        }
    }

    [Fact]
    public void Reset_StopsTransferAndClearsResponsesWhileAsserted()
    {
        var sb = new SoundBlaster(0x220, 1_000_000, new Dma(), () => { });
        Command(sb, 0x48, 1, 0, 0x1C, 0xE1);
        Assert.True(sb.DmaActive);
        Assert.Equal(0x80, sb.In(0x22E));

        sb.Out(0x226, 1);
        Assert.False(sb.DmaActive);
        Assert.Equal(0, sb.In(0x22E));
        Assert.Equal(0x80, sb.In(0x22C) & 0x80);
        var heldReset = sb.CaptureState();
        sb.Out(0x22C, 0xE1);
        sb.Out(0x226, 1);
        sb.Out(0x226, 0);
        Assert.Equal(0xAA, sb.In(0x22A));
        Assert.Equal(0xFF, sb.In(0x22A));
        Assert.Equal(32768, sb.CaptureState().AutoBlockLength);
        sb.RestoreState(heldReset);
        sb.Out(0x226, 0);
        Assert.Equal(0xAA, sb.In(0x22A));
    }

    [Fact]
    public void AutoInit_ExitFinishesCurrentBlockAndRestoresMidBlock()
    {
        var dma = new Dma();
        int interrupts = 0;
        var sb = new SoundBlaster(0x220, 1_000_000, dma, () => interrupts++);
        Command(sb, 0xE1);
        Assert.Equal(2, sb.In(0x22A));
        Assert.Equal(1, sb.In(0x22A));
        Command(sb, 0x40, 0x83, 0x48, 2, 0, 0xD1, 0x1C);
        Assert.Equal(8000, sb.Rate);
        sb.Advance(400);
        Assert.Equal(1, sb.Blocks);
        Assert.Equal(1, interrupts);
        Assert.Equal(0, sb.In(0x22E));
        Assert.False(sb.IrqPending);
        var state = sb.CaptureState();
        // Resampling can advance the next output position past the last DSP sample.
        Assert.InRange(state.OutputPosition, state.DspIndex, state.DspIndex + 1.0);
        Assert.Throws<InvalidDataException>(() => sb.RestoreState(state with { OutputPosition = state.DspIndex + 2.0 }));
        Command(sb, 0xDA);
        sb.Advance(500);
        Assert.False(sb.DmaActive);
        Assert.Equal(2, sb.Blocks);
        Assert.Equal(2, interrupts);
        sb.RestoreState(state);
        Assert.True(sb.DmaActive);
        Command(sb, 0xDA);
        sb.Advance(500);
        Assert.False(sb.DmaActive);
        Assert.Equal(2, sb.Blocks);
        Assert.Equal(3, interrupts);
    }

    [Fact]
    public void SpeakerOff_MutesOutputWithoutStoppingDmaOrInterrupts()
    {
        var dma = new Dma();
        int interrupts = 0;
        var sb = new SoundBlaster(0x220, 1_000_000, dma, () => interrupts++);
        Command(sb, 0x40, 0x83, 0x48, 2, 0, 0xD1, 0xD3, 0xD8);
        Assert.Equal(0, sb.In(0x22A));
        Command(sb, 0x1C);
        sb.Advance(400);
        Assert.True(sb.DmaActive);
        Assert.True(sb.CaptureState().OutputMuted);
        Assert.True(dma.Reads >= 3);
        Assert.Equal(1, interrupts);
        Command(sb, 0xD1, 0xD8);
        Assert.Equal(0xFF, sb.In(0x22A));
        Assert.False(sb.CaptureState().OutputMuted);
    }
}
