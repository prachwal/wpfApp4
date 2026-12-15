using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcSerialBusSaveStateTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RestoreState_ResumesBothPortsAndMouseOnSelectedPort(bool at, bool mouseOnCom2)
    {
        BuiltMachine Build(bool alternateIrq = false)
        {
            byte[] bios = new byte[0x10000];
            var irq = new PcPortConfig(PcBus.Com1BasePort, alternateIrq ? 5 : PcBus.Com1Irq);
            return at
                ? PcAtMachine.Create(new MachineProfile("pc5170-ega", "80286", PcAtMachine.ClockHz, [], [], []), bios,
                    new PcAtHardware(Com1: true, Com2: true, SerialMouse: true, SerialMouseOnCom2: mouseOnCom2, Com1Jumpers: irq))
                : PcMachine.Create(new MachineProfile("pc5150-cga", "8086", PcMachine.ClockHz, [], [], []), bios,
                    new PcHardware(Com1: true, Com2: true, SerialMouse: true, SerialMouseOnCom2: mouseOnCom2, Com1Jumpers: irq));
        }

        static (Uart8250, Uart8250, MicrosoftSerialMouse) Devices(BuiltMachine built) => built.Machine.Bus switch
        {
            AtBus bus => (bus.Com1!, bus.Com2!, bus.SerialMouse!),
            PcBus bus => (bus.Com1!, bus.Com2!, bus.SerialMouse!),
            _ => throw new InvalidOperationException(),
        };

        BuiltMachine original = Build();
        var (com1, com2, mouse) = Devices(original);
        Uart8250 mousePort = mouseOnCom2 ? com2 : com1;
        mousePort.Out(4, 3);
        mouse.Advance(100);
        mouse.Move(200, -3);
        mouse.SetButtons(true, false);
        (mouseOnCom2 ? com1 : com2).TrySendToComputer(0x55);
        (mouseOnCom2 ? com1 : com2).Advance(100);
        var saved = PcSaveState.Deserialize(PcSaveState.Capture("serial", 0, original).Serialize());
        BuiltMachine copy = Build();
        saved.RestoreTo(copy);
        var (copy1, copy2, copyMouse) = Devices(copy);
        Assert.Equal(mouse.CaptureState(), copyMouse.CaptureState());
        mouse.Advance(100_000); copyMouse.Advance(100_000);
        com1.Advance(100_000); copy1.Advance(100_000);
        com2.Advance(100_000); copy2.Advance(100_000);
        Assert.Equal(com1.In(PcBus.Com1BasePort + 5), copy1.In(PcBus.Com1BasePort + 5));
        Assert.Equal(com2.In(PcBus.Com2BasePort + 5), copy2.In(PcBus.Com2BasePort + 5));
        Assert.Throws<InvalidDataException>(() => saved.RestoreTo(Build(alternateIrq: true)));
    }
}
