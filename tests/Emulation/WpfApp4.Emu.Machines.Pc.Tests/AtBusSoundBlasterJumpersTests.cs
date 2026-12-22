using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Sound Blaster jumpers on the AT bus (port, IRQ, DMA) reach the device: SB 2.0 manual, base 220h/240h, IRQ 2/3/5/7 (IRQ 2 = IRQ 9 on an AT).</summary>
public sealed class AtBusSoundBlasterJumpersTests
{
    private static readonly MachineProfile Profile = new(Pc386Machine.ProfileName, "80386", Pc386Machine.ClockHz, [], [], []);

    private static AtBus Bus(SoundBlasterConfig? jumpers) => Assert.IsType<AtBus>(Pc386Machine.Create(Profile, null,
        Pc386Hardware.Default with { SoundBlaster = true, SoundBlasterJumpers = jumpers, CmosDirectory = AtTestSupport.TempCmosDirectory() }).Machine.Bus);

    private static void DspIrqTest(AtBus bus, int basePort)
    {
        bus.Out((ushort)(basePort + 6), 1); bus.Out((ushort)(basePort + 6), 0); // DSP reset
        bus.Out((ushort)(basePort + 0xC), 0xF2); // "raise the IRQ" command
    }

    [Theory]
    [InlineData(0x220, 7, false, 0x80)] // default: IRQ 7 = master line 7
    [InlineData(0x240, 5, false, 0x20)]
    [InlineData(0x240, 3, false, 0x08)]
    [InlineData(0x220, 2, true, 0x02)]  // IRQ 2 jumper = IRQ 9 = slave line 1
    public void Jumpers_ChooseThePortAndTheIrqLine(int port, int irq, bool slave, int line)
    {
        var bus = Bus(new SoundBlasterConfig(port, irq, 1));

        DspIrqTest(bus, port);

        Assert.Equal(0xAA, bus.In((ushort)(port + 0xA)));
        var ring = slave ? bus.InterruptController.Slave : bus.InterruptController.Master;
        Assert.NotEqual(0, ring.RequestRegister & line);
    }

    [Fact]
    public void ThePortNotChosen_IsNotDecoded()
    {
        var bus = Bus(new SoundBlasterConfig(0x240, 5, 1));

        bus.Out(0x226, 1); bus.Out(0x226, 0);

        Assert.NotEqual(0xAA, bus.In(0x22A));
    }

    [Fact]
    public void WithoutJumpers_TheCardIsAt220hIrq7()
    {
        var bus = Bus(null);

        DspIrqTest(bus, 0x220);

        Assert.NotEqual(0, bus.InterruptController.Master.RequestRegister & 0x80);
    }

    [Theory]
    [InlineData(5, 0x20)]
    [InlineData(7, 0x80)]
    public void AutoInitDma_RaisesSelectedIrqAndRestoresTransfer(int irq, int line)
    {
        var config = new SoundBlasterConfig(0x220, irq, 1);
        var bus = Bus(config);
        for (uint i = 0; i < 4; i++) bus.Write(0x2000 + i, (byte)(0x40 + i * 32));
        bus.Out(0x0A, 0x05); bus.Out(0x0B, 0x59); bus.Out(0x0C, 0);
        bus.Out(0x02, 0); bus.Out(0x02, 0x20); bus.Out(0x83, 0);
        bus.Out(0x0C, 0); bus.Out(0x03, 3); bus.Out(0x03, 0); bus.Out(0x0A, 1);
        void Write(byte value) { bus.Out(0x22C, value); bus.Advance(500); }
        Write(0x40); Write(0x83); Write(0x48); Write(3); Write(0); Write(0x1C);
        var state = bus.CaptureState();
        var copy = Bus(config);
        copy.RestoreState(state);
        bus.Advance(20_000); copy.Advance(20_000);
        Assert.True(bus.SoundBlaster!.Blocks > 1);
        Assert.Equal(bus.SoundBlaster.Blocks, copy.SoundBlaster!.Blocks);
        Assert.NotEqual(0, bus.InterruptController.Master.RequestRegister & line);
        Assert.NotEqual(0, copy.InterruptController.Master.RequestRegister & line);
        Assert.True(copy.SoundBlaster.IrqPending);
        copy.In(0x22E);
        Assert.False(copy.SoundBlaster.IrqPending);
        bus.Out(0x22C, 0xDA); copy.Out(0x22C, 0xDA);
        bus.Advance(20_000); copy.Advance(20_000);
        Assert.False(bus.SoundBlaster.DmaActive);
        Assert.False(copy.SoundBlaster.DmaActive);
        Assert.Equal(bus.SoundBlaster.Blocks, copy.SoundBlaster.Blocks);
    }
}
