using WpfApp4.Emu.Devices.Network;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Hardware fidelity tests for XT/AT/386 jumpers (SB on XT, COM1–4, LPT1–2) and NE2000 on 286 AT boards.</summary>
public sealed class PcHardwareJumpersAnd286NetworkTests
{
    private static readonly MachineProfile XtProfile = new(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
    private static readonly MachineProfile AtProfile = new(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);
    private static readonly byte[] XtTestBios = new byte[0x2000];

    [Fact]
    public void XtSoundBlaster_JumpersChoosePortAndIrq()
    {
        var built = PcMachine.Create(XtProfile, bios: XtTestBios,
            hardware: PcHardware.Full with { SoundBlaster = true, SoundBlasterJumpers = new SoundBlasterConfig(0x240, 5, 3) });
        var bus = Assert.IsType<PcBus>(built.Machine.Bus);

        bus.Out(0x246, 1);
        bus.Out(0x246, 0);
        bus.Out(0x24C, 0xF2); // raise IRQ

        Assert.Equal(0xAA, bus.In(0x24A));
        Assert.NotEqual(0xAA, bus.In(0x22A));
        bus.Out(0x20, 0x0A); // OCW3: read IRR
        Assert.NotEqual(0, bus.In(0x20) & (1 << 5));
    }

    [Theory]
    [InlineData(0x2F8, 3)] // COM2
    [InlineData(0x3E8, 4)] // COM3
    [InlineData(0x2E8, 3)] // COM4
    public void XtSerial_JumpersChoosePortAndIrq(int basePort, int irq)
    {
        var built = PcMachine.Create(XtProfile, bios: XtTestBios,
            hardware: PcHardware.Full with { Com1 = true, Com1Jumpers = new PcPortConfig(basePort, irq) });
        var bus = Assert.IsType<PcBus>(built.Machine.Bus);

        // Scratch register at basePort + 7
        bus.Out((ushort)(basePort + 7), 0x5A);
        Assert.Equal(0x5A, bus.In((ushort)(basePort + 7)));
        Assert.Equal(0xFF, bus.In(0x3FF));

        // Enable OUT2 (MCR bit 3) + THRE interrupt (IER bit 1) to verify IRQ line
        bus.Out((ushort)(basePort + 4), 0x08);
        bus.Out((ushort)(basePort + 1), 0x02);
        bus.Out(0x20, 0x0A); // OCW3: read IRR
        Assert.NotEqual(0, bus.In(0x20) & (1 << irq));
    }

    [Theory]
    [InlineData(0x2F8, 3)] // COM2
    [InlineData(0x2E8, 3)] // COM4
    public void AtSerial_JumpersChoosePortAndIrq(int basePort, int irq)
    {
        var built = PcAtMachine.Create(AtProfile, bios: null,
            hardware: PcAtHardware.Default with
            {
                Com1 = true,
                Com1Jumpers = new PcPortConfig(basePort, irq),
                CmosDirectory = AtTestSupport.TempCmosDirectory(),
            });
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);

        bus.Out((ushort)(basePort + 7), 0xA5);
        Assert.Equal(0xA5, bus.In((ushort)(basePort + 7)));
        Assert.Equal(0xFF, bus.In(0x3FF));

        bus.Out((ushort)(basePort + 4), 0x08);
        bus.Out((ushort)(basePort + 1), 0x02);
        Assert.NotEqual(0, bus.InterruptController.Master.RequestRegister & (1 << irq));
    }

    [Fact]
    public void XtAndAtParallel_Lpt2Jumper_Decodes278hAndNot378h()
    {
        var xtBuilt = PcMachine.Create(XtProfile, bios: XtTestBios,
            hardware: PcHardware.Full with { Lpt1 = true, Covox = true, Lpt1Jumpers = new PcPortConfig(0x278, 5) });
        var xtBus = Assert.IsType<PcBus>(xtBuilt.Machine.Bus);
        xtBus.Out(0x278, 0x80);
        Assert.Equal(0x80, xtBus.In(0x278));
        Assert.Equal(0xFF, xtBus.In(0x378));

        var atBuilt = PcAtMachine.Create(AtProfile, bios: null,
            hardware: PcAtHardware.Default with
            {
                Lpt1 = true,
                Lpt1Jumpers = new PcPortConfig(0x278, 5),
                CmosDirectory = AtTestSupport.TempCmosDirectory(),
            });
        var atBus = Assert.IsType<AtBus>(atBuilt.Machine.Bus);
        atBus.Out(0x278, 0x42);
        Assert.Equal(0x42, atBus.In(0x278));
        Assert.Equal(0xFF, atBus.In(0x378));
    }

    [Fact]
    public void AtBus_WithNe2000_CreatesCardAtJumperedPortAndIrq()
    {
        var builtAt = PcAtMachine.Create(AtProfile, bios: null,
            hardware: PcAtHardware.Default with
            {
                Network = new Ne2000Config(0x320, 11),
                CmosDirectory = AtTestSupport.TempCmosDirectory(),
            });
        var atBus = Assert.IsType<AtBus>(builtAt.Machine.Bus);
        Assert.NotNull(atBus.Ne2000);
        Assert.Equal(0x320, atBus.Ne2000.BasePort);
        Assert.Equal(11, atBus.Ne2000.Irq);
    }
}
