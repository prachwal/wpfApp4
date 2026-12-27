using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaPaulaAudioDmaTests
{
    [Fact]
    public void DmaStartupFollowsTwoSlotStateMachineAndAllowsLoopReloadAfterIrq()
    {
        // Buffer 0 (attack): 2 words at $0000 (0x7F01, 0x4080)
        // Buffer 1 (loop): 1 word at $0010 (0x20E0)
        byte[] ram = new byte[32];
        ram[0] = 0x7F; ram[1] = 0x01;
        ram[2] = 0x40; ram[3] = 0x80;
        ram[0x10] = 0x20; ram[0x11] = 0xE0;

        List<int> interrupts = [];
        AmigaPaulaAudio paula = new();
        paula.Attach(addr => ram[addr], (bit, active) => { if (active) interrupts.Add(bit); });

        paula.WriteRegister(0x0A0, 0);
        paula.WriteRegister(0x0A2, 0);
        paula.WriteRegister(0x0A4, 2);
        paula.WriteRegister(0x0A6, 150);
        paula.WriteRegister(0x0A8, 64);

        // Idle (000) -> DmaReq1 (001) on DMA enable
        paula.SetControl(0x0201, 0);
        AmigaPaulaChannelSnapshot ch = paula.Capture().Channels[0];
        Assert.Equal(AmigaPaulaAudio.StateDmaReq1, ch.DmaState);
        Assert.Equal((uint)0, ch.CurrentAddress);
        Assert.Equal(2, ch.WordsLeft);

        // 1st audio DMA slot (cycle 30 on line 0): DmaReq1 -> DmaReq2, fetches 1st word, raises AUD0 IRQ, no audio output yet
        paula.Advance(30);
        ch = paula.Capture().Channels[0];
        Assert.Equal(AmigaPaulaAudio.StateDmaReq2, ch.DmaState);
        Assert.Equal((ushort)0x7F01, ch.NextWord);
        Assert.True(ch.NextWordReady);
        Assert.Equal((short)0, ch.Sample);
        Assert.Equal([7], interrupts);

        // Replayer writes loop AUD0LC ($0010) and AUD0LEN (1) immediately after receiving AUD0 IRQ
        paula.WriteRegister(0x0A2, 0x0010);
        paula.WriteRegister(0x0A4, 1);

        // 2nd audio DMA slot (cycle 484 = +454): DmaReq2 -> PlayHigh, latches word 0 (0x7F01), prefetches word 1 (0x4080), outputs high byte 0x7F
        paula.Advance(AmigaProfile.CpuCyclesPerLine);
        ch = paula.Capture().Channels[0];
        Assert.Equal(AmigaPaulaAudio.StatePlayHigh, ch.DmaState);
        Assert.Equal((ushort)0x7F01, ch.Data);
        Assert.Equal((ushort)0x4080, ch.NextWord);
        Assert.Equal((short)0x7F, ch.Sample);
        Assert.Equal([7], interrupts);

        // PlayHigh (300 cycles) -> PlayLow (low byte 0x01)
        paula.Advance(300);
        ch = paula.Capture().Channels[0];
        Assert.Equal(AmigaPaulaAudio.StatePlayLow, ch.DmaState);
        Assert.Equal((short)0x01, ch.Sample);

        // PlayLow (300 cycles) -> PlayHigh word 1 (0x4080), then next DMA slot reloads loop ($0010) and raises 2nd IRQ
        paula.Advance(300);
        ch = paula.Capture().Channels[0];
        Assert.Equal(AmigaPaulaAudio.StatePlayHigh, ch.DmaState);
        Assert.Equal((ushort)0x4080, ch.Data);
        Assert.Equal((short)0x40, ch.Sample);

        paula.Advance(AmigaProfile.CpuCyclesPerLine);
        ch = paula.Capture().Channels[0];
        Assert.Equal([7, 7], interrupts);
        Assert.Equal((ushort)0x20E0, ch.NextWord);
    }

    [Fact]
    public void MidPlaybackPeriodWriteAppliesOnNextBytePeriodReload()
    {
        byte[] ram = [0x7F, 0x80, 0x40, 0xC0];
        AmigaPaulaAudio paula = new();
        paula.Attach(addr => ram[addr], (_, _) => { });

        paula.WriteRegister(0x0A2, 0);
        paula.WriteRegister(0x0A4, 2);
        paula.WriteRegister(0x0A6, 200); // 400 CPU cycles/byte
        paula.WriteRegister(0x0A8, 64);
        paula.SetControl(0x0201, 0);

        // Advance to PlayHigh at cycle 484
        paula.Advance(30 + AmigaProfile.CpuCyclesPerLine);
        Assert.Equal(AmigaPaulaAudio.StatePlayHigh, paula.Capture().Channels[0].DmaState);
        Assert.Equal((ushort)200, paula.Capture().Channels[0].ActivePeriod);

        // Advance 100 cycles into PlayHigh, then change AUD0PER to 120 (240 cycles/byte)
        paula.Advance(100);
        paula.WriteRegister(0x0A6, 120);

        // Remaining 299 cycles (total 399 < 400) must still be in PlayHigh with ActivePeriod == 200
        paula.Advance(299);
        Assert.Equal(AmigaPaulaAudio.StatePlayHigh, paula.Capture().Channels[0].DmaState);
        Assert.Equal((ushort)200, paula.Capture().Channels[0].ActivePeriod);

        // 1 more cycle finishes PlayHigh (400 cycles) -> PlayLow latches new ActivePeriod == 120 (240 cycles)
        paula.Advance(1);
        Assert.Equal(AmigaPaulaAudio.StatePlayLow, paula.Capture().Channels[0].DmaState);
        Assert.Equal((ushort)120, paula.Capture().Channels[0].ActivePeriod);
        Assert.Equal((short)-128, paula.Capture().Channels[0].Sample);

        // 240 cycles finishes PlayLow at the new period
        paula.Advance(240);
        Assert.Equal(AmigaPaulaAudio.StatePlayHigh, paula.Capture().Channels[0].DmaState);
        Assert.Equal((short)0x40, paula.Capture().Channels[0].Sample);
    }

    [Fact]
    public void SnapshotCaptureRestoreMidDmaStateMachineProducesIdenticalPcmOutput()
    {
        byte[] ram = [0x7F, 0xD0, 0x40, 0x90, 0x20, 0xE0, 0x10, 0xF0];
        AmigaPaulaAudio original = new();
        original.Attach(addr => ram[addr & 7], (_, _) => { });
        original.SetAnalogFilterEnabled(true);
        original.WriteRegister(0x0A2, 0);
        original.WriteRegister(0x0A4, 4);
        original.WriteRegister(0x0A6, 140);
        original.WriteRegister(0x0A8, 64);
        original.SetControl(0x0201, 0);

        // Advance into the middle of PlayHigh/PlayLow (past the 2 startup slots + partial byte)
        original.Advance(30 + AmigaProfile.CpuCyclesPerLine + 123);
        AmigaPaulaSnapshot snapshot = original.Capture();

        AmigaPaulaAudio restored = new();
        restored.Attach(addr => ram[addr & 7], (_, _) => { });
        restored.Restore(snapshot);

        // Drain any already queued frames from both so we compare newly synthesized audio
        short[] drainOrig = new short[128];
        short[] drainRest = new short[128];
        int nOrig = original.ReadStereoSamples(drainOrig);
        int nRest = restored.ReadStereoSamples(drainRest);
        Assert.Equal(nOrig, nRest);
        Assert.Equal(drainOrig.AsSpan(0, nOrig * 2).ToArray(), drainRest.AsSpan(0, nRest * 2).ToArray());

        // Advance 4000 CPU cycles in uneven steps and compare all output PCM frames
        original.Advance(137);
        original.Advance(1863);
        original.Advance(2000);
        restored.Advance(4000);

        short[] pcmOrig = new short[4096];
        short[] pcmRest = new short[4096];
        int countOrig = original.ReadStereoSamples(pcmOrig);
        int countRest = restored.ReadStereoSamples(pcmRest);
        Assert.True(countOrig > 0);
        Assert.Equal(countOrig, countRest);
        Assert.Equal(pcmOrig.AsSpan(0, countOrig * 2).ToArray(), pcmRest.AsSpan(0, countRest * 2).ToArray());
    }

    [Fact]
    public void AudDatWriteWhileDmaEnabledDoesNotKillDmaOrLeakCpuActive()
    {
        byte[] ram = [0x7F, 0x01, 0x40, 0x80];
        AmigaPaulaAudio paula = new();
        paula.Attach(addr => ram[addr & 3], (_, _) => { });
        paula.WriteRegister(0x0A0, 0);
        paula.WriteRegister(0x0A2, 0);
        paula.WriteRegister(0x0A4, 2);
        paula.WriteRegister(0x0A6, 150);
        paula.WriteRegister(0x0A8, 64);
        paula.SetControl(0x0201, 0);

        // Advance into PlayHigh.
        paula.Advance(30 + AmigaProfile.CpuCyclesPerLine);
        Assert.Equal(AmigaPaulaAudio.StatePlayHigh, paula.Capture().Channels[0].DmaState);

        // Writing AUD0DAT while DMA is enabled updates Data/modulation without disabling DMA or setting CpuActive.
        paula.WriteRegister(0x0AA, 0x1234);
        AmigaPaulaChannelSnapshot ch = paula.Capture().Channels[0];
        Assert.True(ch.DmaActive);
        Assert.False(ch.CpuActive);
        Assert.Equal(AmigaPaulaAudio.StatePlayHigh, ch.DmaState);
        Assert.Equal((ushort)0x1234, ch.Data);

        // Turning off DMA afterward leaves the channel completely idle.
        paula.SetControl(0x0200, 0);
        ch = paula.Capture().Channels[0];
        Assert.False(ch.DmaActive);
        Assert.False(ch.CpuActive);
        Assert.Equal(AmigaPaulaAudio.StateIdle, ch.DmaState);
        Assert.Equal((short)0, ch.Sample);
    }

    [Fact]
    public void FastPathAdvanceProducesBitIdenticalPcmToSingleCycleStepping()
    {
        byte[] ram = [0x7F, 0xD0, 0x40, 0x90, 0x20, 0xE0, 0x10, 0xF0];

        static AmigaPaulaAudio CreateConfigured(byte[] ram)
        {
            AmigaPaulaAudio paula = new();
            paula.Attach(addr => ram[addr & 7], (_, _) => { });
            paula.SetAnalogFilterEnabled(true);
            paula.WriteRegister(0x0A2, 0);
            paula.WriteRegister(0x0A4, 4);
            paula.WriteRegister(0x0A6, 160);
            paula.WriteRegister(0x0A8, 64);
            paula.WriteRegister(0x0B2, 2);
            paula.WriteRegister(0x0B4, 2);
            paula.WriteRegister(0x0B6, 210);
            paula.WriteRegister(0x0B8, 48);
            paula.SetControl(0x0203, 0);
            // Also drive channel 2 in CPU AUDxDAT mode.
            paula.WriteRegister(0x0C6, 180);
            paula.WriteRegister(0x0C8, 32);
            paula.WriteRegister(0x0CA, 0x55AA);
            return paula;
        }

        AmigaPaulaAudio singleCycle = CreateConfigured(ram);
        AmigaPaulaAudio fastPath = CreateConfigured(ram);

        const int totalCycles = 5000;
        for (int i = 0; i < totalCycles; i++)
            singleCycle.Advance(1);

        // Step with small instruction-sized chunks to exercise the _cyclesUntilNextEvent fast path repeatedly.
        int[] chunks = [4, 8, 12, 6, 10, 16, 4, 20];
        int elapsed = 0;
        int idx = 0;
        while (elapsed < totalCycles)
        {
            int step = Math.Min(chunks[idx++ % chunks.Length], totalCycles - elapsed);
            fastPath.Advance(step);
            elapsed += step;
        }

        short[] pcmSingle = new short[4096];
        short[] pcmFast = new short[4096];
        int nSingle = singleCycle.ReadStereoSamples(pcmSingle);
        int nFast = fastPath.ReadStereoSamples(pcmFast);
        Assert.True(nSingle > 0);
        Assert.Equal(nSingle, nFast);
        Assert.Equal(pcmSingle.AsSpan(0, nSingle * 2).ToArray(), pcmFast.AsSpan(0, nFast * 2).ToArray());
    }
}
