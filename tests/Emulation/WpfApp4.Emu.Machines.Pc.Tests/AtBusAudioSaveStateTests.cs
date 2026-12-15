namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class AtBusAudioSaveStateTests
{
    private static AtBus Build(bool sb = false, SoundBlasterConfig? config = null) =>
        new(profile: "pc5170-ega", bios: PcAtMachine.CreateTestBios(), adLib: !sb,
            soundBlaster: sb, soundBlasterJumpers: config);

    [Fact]
    public void AdLibRestoresTimerAndSynthPhase()
    {
        var bus = Build();
        void WriteRegister(byte register, byte value)
        {
            bus.Out(0x388, register);
            bus.Out(0x389, value);
        }
        WriteRegister(0x01, 0x20);
        WriteRegister(0x20, 0x01); WriteRegister(0x23, 0x01);
        WriteRegister(0x60, 0xF0); WriteRegister(0x63, 0xF0);
        WriteRegister(0xA0, 0x98); WriteRegister(0xB0, 0x31);
        WriteRegister(0x02, 0xFF); WriteRegister(0x04, 0x01);
        bus.Advance(10_000);
        var state = bus.CaptureState();
        Assert.NotNull(state.AdLib);
        Assert.Null(state.SoundBlaster);
        var copy = Build();
        copy.RestoreState(state);
        bus.RestoreState(state);
        Assert.Equal(bus.In(0x388), copy.In(0x388));
        bus.Advance(20_000); copy.Advance(20_000);
        short[] originalSamples = new short[256];
        short[] restoredSamples = new short[256];
        bus.ReadSamples(originalSamples); copy.ReadSamples(restoredSamples);
        Assert.Equal(originalSamples, restoredSamples);
    }

    [Fact]
    public void SoundBlasterRestoresActiveDmaAndIrq()
    {
        var bus = Build(sb: true);
        for (int i = 0; i < 4; i++) bus.Write((uint)(0x2000 + i), (byte)(0x40 + i * 32));
        bus.Out(0x0A, 0x05); bus.Out(0x0B, 0x49); bus.Out(0x0C, 0);
        bus.Out(0x02, 0); bus.Out(0x02, 0x20); bus.Out(0x83, 0);
        bus.Out(0x0C, 0); bus.Out(0x03, 3); bus.Out(0x03, 0); bus.Out(0x0A, 1);
        void DspWrite(byte value) { bus.Out(0x22C, value); bus.Advance(500); }
        DspWrite(0x14); DspWrite(3); DspWrite(0);
        Assert.True(bus.SoundBlaster!.DmaActive);
        var state = bus.CaptureState();
        Assert.Null(state.AdLib);
        Assert.NotNull(state.SoundBlaster);
        var copy = Build(sb: true);
        copy.RestoreState(state);
        bus.RestoreState(state);
        bus.Advance(20_000); copy.Advance(20_000);
        Assert.False(copy.SoundBlaster!.DmaActive);
        Assert.True(copy.SoundBlaster.IrqPending);
        Assert.Equal(bus.SoundBlaster.Blocks, copy.SoundBlaster.Blocks);
        Assert.Equal(bus.CaptureState().Dma.Pages, copy.CaptureState().Dma.Pages);
        Assert.Equal(bus.InterruptController.CaptureState().Master.Request, copy.InterruptController.CaptureState().Master.Request);

        var different = Build(sb: true, config: new SoundBlasterConfig(0x240, 5, 3));
        different.Write(0x500, 0xA5);
        Assert.Throws<InvalidDataException>(() => different.RestoreState(state));
        Assert.Equal(0xA5, different.Read(0x500));
        var bad = state with { SoundBlaster = state.SoundBlaster! with { ClockHz = 1 } };
        copy.Write(0x500, 0x5A);
        Assert.Throws<InvalidDataException>(() => copy.RestoreState(bad));
        Assert.Equal(0x5A, copy.Read(0x500));
    }

    [Fact]
    public void SoundBlasterRestoresPendingInputDuringAdcRecording()
    {
        var bus = Build(sb: true);
        bus.Out(0x0A, 0x05); bus.Out(0x0B, 0x45); bus.Out(0x0C, 0);
        bus.Out(0x02, 0); bus.Out(0x02, 0x20); bus.Out(0x83, 0);
        bus.Out(0x0C, 0); bus.Out(0x03, 3); bus.Out(0x03, 0); bus.Out(0x0A, 1);
        void DspWrite(byte value) { bus.Out(0x22C, value); bus.Advance(500); }
        DspWrite(0x40); DspWrite(0xEA);
        DspWrite(0x24); DspWrite(3); bus.Out(0x22C, 0);
        bus.SoundBlaster!.WriteInputSamples([16_384, -16_384, 32_512, -32_768]);
        var saved = bus.CaptureState();
        Assert.True(saved.SoundBlaster!.DmaRecording);
        Assert.Equal(4, saved.SoundBlaster.InputPcm!.Length);
        var copy = Build(sb: true);
        copy.RestoreState(saved);
        bus.Advance(5_000); copy.Advance(5_000);
        for (uint address = 0x2000; address < 0x2004; address++)
            Assert.Equal(bus.Read(address), copy.Read(address));
        Assert.Equal(0xC0, copy.Read(0x2000));
        Assert.Equal(0x40, copy.Read(0x2001));
        Assert.Equal(0xFF, copy.Read(0x2002));
        Assert.Equal(0x00, copy.Read(0x2003));
        Assert.True(copy.SoundBlaster!.IrqPending);
    }
}
