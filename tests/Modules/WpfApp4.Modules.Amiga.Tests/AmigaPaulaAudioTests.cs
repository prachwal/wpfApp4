using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Modules.Amiga.Tests;

public sealed class AmigaPaulaAudioTests
{
    [Fact]
    public void PalCpuClockProducesOneSecondOfAudio()
    {
        AmigaPaulaAudio paula = new();
        paula.Advance(7_093_790);
        short[] output = new short[44_100 * 2];
        Assert.Equal(44_100, paula.ReadStereoSamples(output));
    }

    [Fact]
    public void DmaReadsBigEndianWordsAndRaisesBlockInterrupt()
    {
        byte[] ram = [0x7F, 0x01, 0x80, 0x02];
        List<int> interrupts = [];
        AmigaPaulaAudio paula = new();
        paula.Attach(address => ram[address], (bit, active) => { if (active) interrupts.Add(bit); });
        paula.WriteRegister(0x0A0, 0); paula.WriteRegister(0x0A2, 0); paula.WriteRegister(0x0A4, 2);
        paula.WriteRegister(0x0A6, 100); paula.WriteRegister(0x0A8, 64); paula.SetControl(0x0801, 0);
        paula.Advance(300);
        short[] output = new short[2];
        Assert.Equal(1, paula.ReadStereoSamples(output));
        Assert.Equal(32512, output[0]);
        Assert.Empty(interrupts);
        paula.Advance(200);
        short[] low = new short[2];
        Assert.Equal(1, paula.ReadStereoSamples(low));
        Assert.Equal(256, low[0]); // low byte of the first word, not the next word's high byte
        Assert.Empty(interrupts);
        paula.Advance(900);
        Assert.Contains(7, interrupts);
    }

    [Fact]
    public void CpuDatPlaysHighThenLowAndRaisesInterruptOnlyAtEnd()
    {
        List<int> interrupts = [];
        AmigaPaulaAudio paula = new(); paula.Attach(_ => 0, (bit, active) => { if (active) interrupts.Add(bit); });
        paula.WriteRegister(0x0A6, 100); paula.WriteRegister(0x0A8, 64); paula.WriteRegister(0x0AA, 0x7F01);
        Assert.Empty(interrupts);
        paula.Advance(200);
        short[] high = new short[2]; Assert.Equal(1, paula.ReadStereoSamples(high)); Assert.Equal(32512, high[0]);
        paula.Advance(226); Assert.Empty(interrupts); // low byte has just played
        short[] low = new short[2]; Assert.Equal(1, paula.ReadStereoSamples(low)); Assert.Equal(256, low[0]);
        paula.Advance(226); Assert.Equal([7], interrupts);
        paula.WriteRegister(0x0AA, 0x4000); paula.Advance(452); Assert.Equal([7, 7], interrupts);
    }

    [Fact]
    public void PeriodZeroAndTooSmallValuesFollowPaulaBoundaries()
    {
        AmigaPaulaAudio paula = new();
        paula.WriteRegister(0x0A6, 1); Assert.Equal((ushort)113, paula.Capture().Channels[0].Period);
        paula.WriteRegister(0x0A6, 0); Assert.Equal((ushort)0, paula.Capture().Channels[0].Period);
    }

    [Fact]
    public void AdkconVolumeModulationConsumesModulatorChannel()
    {
        AmigaPaulaAudio paula = new();
        paula.WriteRegister(0x0A8, 64); paula.WriteRegister(0x0AA, 0x1010);
        paula.WriteRegister(0x0B8, 64); paula.WriteRegister(0x0BA, 0x7F00);
        paula.SetControl(0, 1); paula.Advance(200);
        short[] output = new short[2]; Assert.Equal(1, paula.ReadStereoSamples(output));
        Assert.Equal(0, output[0]); Assert.Equal(8128, output[1]);
    }

    [Fact]
    public void AdkconPeriodModulationDelaysDmaFetch()
    {
        byte[] ram = [0x7F, 0x01];
        AmigaPaulaAudio paula = new(); paula.Attach(address => ram[address], (_, _) => { });
        paula.WriteRegister(0x0AA, 0x0010); // channel 0 supplies +16 color clocks
        paula.WriteRegister(0x0B0, 0); paula.WriteRegister(0x0B2, 0); paula.WriteRegister(0x0B4, 1); paula.WriteRegister(0x0B6, 113); paula.WriteRegister(0x0B8, 64);
        paula.SetControl(0x0802, 0x0010); // DMAEN + AUD1, period modulation AUD0 -> AUD1
        paula.Advance(450); // base period would have completed both bytes (226 + 226); modulation has not
        Assert.Equal((uint)0, paula.Capture().Channels[1].CurrentAddress);
    }

    [Fact]
    public void VolumeIsCappedAndChannelsAreMixedLeftAndRight()
    {
        AmigaPaulaAudio paula = new();
        paula.WriteRegister(0x0A8, 127); paula.WriteRegister(0x0AA, 0x7F00);
        paula.WriteRegister(0x0B8, 64); paula.WriteRegister(0x0BA, 0x4000);
        paula.Advance(200); // enough for at least one 44.1 kHz frame
        short[] output = new short[2];
        Assert.Equal(1, paula.ReadStereoSamples(output));
        Assert.Equal(32512, output[0]); Assert.Equal(16384, output[1]);
    }

    [Fact]
    public void FilterUsesPaulaLowPassRatherThanAudioRateBoxcar()
    {
        AmigaPaulaAudio paula = new();
        paula.SetFilterEnabled(true);
        paula.WriteRegister(0x0A8, 64); paula.WriteRegister(0x0AA, 0x7F00);
        paula.Advance(200);
        short[] output = new short[2]; Assert.Equal(1, paula.ReadStereoSamples(output));
        Assert.InRange(output[0], 10_000, 13_000); // alpha ~= .366, close to the HRM's ~3.2 kHz filter
    }

    [Fact]
    public void SnapshotPreservesPendingAudioAndDmaPosition()
    {
        byte[] ram = [0x20, 0, 0x30, 0];
        AmigaPaulaAudio paula = new(); paula.Attach(address => ram[address], (_, _) => { }); paula.SetFilterEnabled(true);
        paula.WriteRegister(0x0A4, 1); paula.WriteRegister(0x0A6, 1); paula.WriteRegister(0x0A8, 64); paula.SetControl(0x0801, 0); paula.Advance(200);
        AmigaPaulaSnapshot snapshot = paula.Capture();
        short[] before = new short[2]; Assert.Equal(1, paula.ReadStereoSamples(before));
        paula.Reset(); paula.Restore(snapshot);
        short[] after = new short[2]; Assert.Equal(1, paula.ReadStereoSamples(after)); Assert.Equal(before, after);
    }

    [Fact]
    public void InactiveChannelsProduceSilence()
    {
        AmigaPaulaAudio paula = new(); paula.Advance(200);
        short[] output = new short[2]; Assert.Equal(1, paula.ReadStereoSamples(output)); Assert.Equal([0, 0], output);
    }
}
