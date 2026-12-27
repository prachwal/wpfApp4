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
        paula.WriteRegister(0x0A6, 100); paula.WriteRegister(0x0A8, 64); paula.SetControl(0x0201, 0);

        // Slot 1 (scanline 0, cycle 30): DmaReq1 -> DmaReq2, fetches word 0 and requests AUD0 IRQ; output is still silent.
        paula.Advance(AmigaProfile.CpuCyclesPerLine);
        Assert.Equal([7], interrupts);
        Assert.Equal(AmigaPaulaAudio.StateDmaReq2, paula.Capture().Channels[0].DmaState);
        Assert.Equal((short)0, paula.Capture().Channels[0].Sample);

        // Slot 2 (scanline 1, cycle 484): DmaReq2 -> PlayHigh, outputs high byte 0x7F (16256).
        paula.Advance(30); // cycle 484: enters PlayHigh
        short[] drain = new short[16];
        _ = paula.ReadStereoSamples(drain); // drain silent frames produced during startup delay
        paula.Advance(200); // produce frame(s) during PlayHigh (484 + 226 = 710)
        short[] output = new short[4];
        Assert.True(paula.ReadStereoSamples(output) >= 1);
        Assert.Equal(16256, output[0]);

        // After PlayHigh period (226 cycles from 484 -> 710): PlayLow outputs low byte 0x01 (128).
        paula.Advance(26 + 200); // 484 + 200 + 26 = 710 -> PlayLow, then +200 produces low byte frame(s)
        short[] low = new short[4];
        Assert.True(paula.ReadStereoSamples(low) >= 1);
        Assert.Equal(128, low[0]); // low byte of the first word, not the next word's high byte
        Assert.Equal([7], interrupts);

        // Complete word 0 (936), enter word 1, and service slot 3 (938): WordsLeft == 0 reloads buffer and raises 2nd IRQ.
        paula.Advance(200);
        Assert.Equal([7, 7], interrupts);
    }

    [Fact]
    public void CpuDatPlaysHighThenLowAndRaisesInterruptOnlyAtEnd()
    {
        List<int> interrupts = [];
        AmigaPaulaAudio paula = new(); paula.Attach(_ => 0, (bit, active) => { if (active) interrupts.Add(bit); });
        paula.WriteRegister(0x0A6, 100); paula.WriteRegister(0x0A8, 64); paula.WriteRegister(0x0AA, 0x7F01);
        Assert.Empty(interrupts);
        paula.Advance(200);
        short[] high = new short[2]; Assert.Equal(1, paula.ReadStereoSamples(high)); Assert.Equal(16256, high[0]);
        paula.Advance(226); Assert.Empty(interrupts); // low byte has just played
        short[] low = new short[2]; Assert.Equal(1, paula.ReadStereoSamples(low)); Assert.Equal(128, low[0]);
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
        Assert.Equal(0, output[0]); Assert.Equal(4064, output[1]);
    }

    [Fact]
    public void AdkconPeriodModulationDelaysDmaFetch()
    {
        byte[] ram = [0x7F, 0x01, 0x40, 0x02];
        AmigaPaulaAudio paula = new(); paula.Attach(address => ram[address], (_, _) => { });
        paula.WriteRegister(0x0AA, 0x0010); // channel 0 supplies +16 color clocks
        paula.WriteRegister(0x0B0, 0); paula.WriteRegister(0x0B2, 0); paula.WriteRegister(0x0B4, 2); paula.WriteRegister(0x0B6, 113); paula.WriteRegister(0x0B8, 64);
        paula.SetControl(0x0202, 0x0010); // DMAEN + AUD1, period modulation AUD0 -> AUD1
        paula.Advance(454 + 34); // 2 audio DMA slots for AUD1 ($11 = 34): enters PlayHigh on word 0 (NextWord = word 1)
        Assert.Equal(AmigaPaulaAudio.StatePlayHigh, paula.Capture().Channels[1].DmaState);

        paula.Advance(454); // base period would have completed both bytes (226 + 226 = 452); modulated (258 + 258 = 516) is still in PlayLow
        Assert.Equal(AmigaPaulaAudio.StatePlayLow, paula.Capture().Channels[1].DmaState);
        Assert.Equal((ushort)0x7F01, paula.Capture().Channels[1].Data);

        paula.Advance(62); // 454 + 62 = 516: now transitions to word 1 (0x4002)
        Assert.Equal((ushort)0x4002, paula.Capture().Channels[1].Data);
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
        Assert.Equal(16256, output[0]); Assert.Equal(8192, output[1]);
    }

    [Fact]
    public void FilterUsesPaulaLowPassRatherThanAudioRateBoxcar()
    {
        AmigaPaulaAudio paula = new();
        paula.SetFilterEnabled(true);
        paula.WriteRegister(0x0A8, 64); paula.WriteRegister(0x0AA, 0x7F00);
        paula.Advance(200);
        short[] output = new short[2]; Assert.Equal(1, paula.ReadStereoSamples(output));
        Assert.InRange(output[0], 5_000, 6_500); // alpha ~= .366, close to the HRM's ~3.2 kHz filter
    }

    [Fact]
    public void SnapshotPreservesPendingAudioAndDmaPosition()
    {
        byte[] ram = [0x20, 0, 0x30, 0];
        AmigaPaulaAudio paula = new(); paula.Attach(address => ram[address], (_, _) => { }); paula.SetFilterEnabled(true);
        paula.WriteRegister(0x0A4, 1); paula.WriteRegister(0x0A6, 1); paula.WriteRegister(0x0A8, 64); paula.SetControl(0x0201, 0); paula.Advance(200);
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

    [Fact]
    public void AdkconVolumeModulationAllowsVolume64()
    {
        AmigaPaulaAudio paula = new();
        paula.WriteRegister(0x0AA, 0x0040);
        paula.WriteRegister(0x0BA, 0x7F00);
        paula.SetControl(0, 0x0001); paula.Advance(200);
        short[] output = new short[2]; Assert.Equal(1, paula.ReadStereoSamples(output));
        Assert.Equal(16256, output[1]);
    }

    [Fact]
    public void AdkconCombinedModulationAlternatesVolumeAndPeriod()
    {
        byte[] ram0 = [0x00, 0x20, 0x00, 0x10]; // word 0 -> volume 32, word 1 -> period +16
        byte[] ram1 = [0x7F, 0x7F, 0x7F, 0x7F, 0x7F, 0x7F, 0x7F, 0x7F];
        AmigaPaulaAudio paula = new();
        paula.Attach(address => address < 0x10 ? ram0[address] : ram1[address - 0x10], (_, _) => { });
        paula.WriteRegister(0x0A0, 0); paula.WriteRegister(0x0A2, 0); paula.WriteRegister(0x0A4, 2); paula.WriteRegister(0x0A6, 113);
        paula.WriteRegister(0x0B0, 0); paula.WriteRegister(0x0B2, 0x10); paula.WriteRegister(0x0B4, 4); paula.WriteRegister(0x0B6, 113); paula.WriteRegister(0x0B8, 64);
        paula.SetControl(0x0203, 0x0011); // DMAEN + AUD0 + AUD1, both volume and period modulation AUD0 -> AUD1

        // Advance past the 2-slot DMA startup delay (AUD0 at 484, AUD1 at 488) plus one audio output frame (~161 cycles).
        paula.Advance(488);
        short[] drain = new short[16];
        _ = paula.ReadStereoSamples(drain);
        paula.Advance(200); // AUD0 word 0 sets volume = 32 while AUD1 plays word 0
        short[] output = new short[4];
        Assert.True(paula.ReadStereoSamples(output) >= 1);
        Assert.Equal(8128, output[1]); // (0x7F * 32 * 256 / 64) >> 1 = 8128
        Assert.Equal((uint)0x14, paula.Capture().Channels[1].CurrentAddress); // word 0 latched, word 1 prefetched

        // Complete word 0 (452 cycles from 488 = 940; we are at 688, so +252 cycles -> word 1 begins with +16 period = 516 cycles).
        paula.Advance(252);
        Assert.Equal(AmigaPaulaAudio.StatePlayHigh, paula.Capture().Channels[1].DmaState);
        paula.Advance(454); // unmodulated 452 would have finished word 1; modulated 516 is still in PlayLow
        Assert.Equal(AmigaPaulaAudio.StatePlayLow, paula.Capture().Channels[1].DmaState);
        paula.Advance(62); // 454 + 62 = 516 -> word 1 completes now and requests next word
        Assert.Equal(AmigaPaulaAudio.StatePlayHigh, paula.Capture().Channels[1].DmaState);
    }

    [Fact]
    public void CpuDatRepeatsWhileInterruptIsClearedAndStopsWhenLeftPending()
    {
        bool pending = false;
        int requests = 0;
        AmigaPaulaAudio paula = new();
        paula.Attach(_ => 0, (bit, active) => { if (bit == 7 && active) { requests++; pending = true; } }, bit => bit == 7 && pending);
        paula.WriteRegister(0x0A6, 113); paula.WriteRegister(0x0A8, 64); paula.WriteRegister(0x0AA, 0x7F00);
        paula.Advance(452);
        Assert.Equal(1, requests); // word 1 finished, interrupt was cleared before end -> wait, pending was false so it repeated!
        pending = false;
        paula.Advance(452);
        Assert.Equal(2, requests);
        // Leave pending = true through the end of the next word -> channel stops
        paula.Advance(452);
        Assert.Equal(2, requests);
        Assert.False(paula.Capture().Channels[0].CpuActive);
    }

    [Fact]
    public void DisablingChannelDmaClearsIdleSampleAndRestartsFromLocationOnReenable()
    {
        byte[] ram = [0x7F, 0x7F, 0x10, 0x10, 0x20, 0x20];
        AmigaPaulaAudio paula = new();
        paula.Attach(address => ram[address], (_, _) => { });
        paula.WriteRegister(0x0A0, 0); paula.WriteRegister(0x0A2, 0); paula.WriteRegister(0x0A4, 3);
        paula.WriteRegister(0x0A6, 113); paula.WriteRegister(0x0A8, 64);
        paula.SetControl(0x0201, 0);
        paula.Advance(300);

        // Disable AUD0 without calling Advance, then change Location to offset 4 and re-enable:
        // SetControl must clear DmaActive immediately so DMA restarts at offset 4.
        paula.SetControl(0x0200, 0);
        Assert.False(paula.Capture().Channels[0].DmaActive);
        Assert.Equal((short)0, paula.Capture().Channels[0].Sample);

        paula.WriteRegister(0x0A2, 4); paula.WriteRegister(0x0A4, 1);
        paula.SetControl(0x0201, 0);
        Assert.Equal((uint)4, paula.Capture().Channels[0].CurrentAddress);
        paula.Advance(AmigaProfile.CpuCyclesPerLine * 2);
        Assert.Equal((ushort)0x2020, paula.Capture().Channels[0].Data);
        Assert.Equal((short)0x20, paula.Capture().Channels[0].Sample);
    }

    [Fact]
    public void AnalogFilterSmoothsStaircaseStepEvenWhenLedFilterIsOff()
    {
        AmigaPaulaAudio paula = new();
        paula.SetAnalogFilterEnabled(true);
        paula.WriteRegister(0x0A8, 64); paula.WriteRegister(0x0AA, 0x7F00);
        paula.Advance(200);
        short[] output = new short[2];
        Assert.Equal(1, paula.ReadStereoSamples(output));
        // 16256 * 0.467 ~= 7591 on the first step, smoothing harsh staircase jumps while LED filter is off.
        Assert.InRange(output[0], 7_000, 8_200);
    }
}
