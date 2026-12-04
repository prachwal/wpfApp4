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
}
