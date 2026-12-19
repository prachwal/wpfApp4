using Xunit;
using WpfApp4.Emu.Machines.Svi;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Svi.Tests;

public class SviMachineTests
{
    [Fact]
    public void CreateSvi328_AndRunFrame()
    {
        var machine = SviMachine.Create();
        Assert.NotNull(machine);
        machine.StepFrame();
        Assert.True(machine.FrameVersion > 0);
    }

    [Fact]
    public void TestIoPorts_AndCartridge()
    {
        var bus = new SviBus();
        bus.Out(0x81, 0x00); // VDP control
        bus.Out(0x88, 0x07); // PSG register select
        bus.Out(0x8C, 0x3F); // PSG data write
        
        byte ppi = bus.In(0x98);
        Assert.Equal(0xFF, ppi);

        byte[] cart = [0x3E, 0x42]; // LD A, $42
        bus.InsertCartridge(cart);
        Assert.Equal(0x3E, bus.Read(0x4000));
        Assert.Equal(0x42, bus.Read(0x4001));
    }

    [Fact]
    public void CaptureAndRestore_State()
    {
        var machine = SviMachine.Create();
        var snapshot = machine.Capture();
        Assert.NotNull(snapshot);
        machine.Restore(snapshot);
    }
}
