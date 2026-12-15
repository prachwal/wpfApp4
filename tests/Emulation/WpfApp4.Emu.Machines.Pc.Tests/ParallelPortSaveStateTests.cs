using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class ParallelPortSaveStateTests
{
    [Fact]
    public void AtRestoresLatchesAndRejectsDifferentPortOrIrqBeforeRamChanges()
    {
        static AtBus Build(int port = 0x278, int irq = 5) =>
            new(profile: "pc5170-ega", bios: PcAtMachine.CreateTestBios(), lpt1: true,
                lpt1Jumpers: new PcPortConfig(port, irq));
        var bus = Build();
        bus.Out(0x278, 0xA5);
        bus.Out(0x27A, 0x11);
        var saved = bus.CaptureState();
        var copy = Build();
        copy.RestoreState(saved);
        Assert.Equal(0xA5, copy.In(0x278));
        Assert.Equal(0xF1, copy.In(0x27A));
        copy.Out(0x27A, 0x10);
        Assert.Equal(0x20, copy.CaptureState().Pic.Master.Request & 0x20);

        foreach (var other in new[] { Build(port: 0x378), Build(irq: 7) })
        {
            other.Write(0x500, 0x5A);
            Assert.Throws<InvalidDataException>(() => other.RestoreState(saved));
            Assert.Equal(0x5A, other.Read(0x500));
        }
    }

    [Fact]
    public void XtRestoresRawLptAndRejectsDifferentIrq()
    {
        var profile = new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
        var bios = new byte[0x2000];
        var hardware = new PcHardware(Lpt1: true, Lpt1Jumpers: new PcPortConfig(0x278, 5));
        var original = PcMachine.Create(profile, bios, hardware);
        var bus = (PcBus)original.Machine.Bus;
        bus.Out(0x278, 0xA5);
        var saved = PcSaveState.Capture(PcMachine.ProfileName, 0, original);
        var copy = PcMachine.Create(profile, bios, hardware);
        PcSaveState.Deserialize(saved.Serialize()).RestoreTo(copy);
        Assert.Equal(0xA5, ((PcBus)copy.Machine.Bus).In(0x278));
        var wrong = PcMachine.Create(profile, bios, hardware with { Lpt1Jumpers = new PcPortConfig(0x278, 7) });
        Assert.Throws<InvalidDataException>(() => saved.RestoreTo(wrong));
    }
}
