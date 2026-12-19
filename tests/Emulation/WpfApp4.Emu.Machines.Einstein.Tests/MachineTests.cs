using Xunit;
using WpfApp4.Emu.Machines.Einstein;

namespace WpfApp4.Emu.Machines.Einstein.Tests;

public class MachineTests
{
    [Fact]
    public void CreateAndResetEinsteinMachine()
    {
        var machine = EinsteinMachine.Create();
        Assert.NotNull(machine);
        Assert.NotNull(machine.Bus);
        Assert.NotNull(machine.Cpu);

        machine.Reset();
        machine.StepFrame();
        Assert.True(machine.Bus.RomPagedIn);
    }

    [Fact]
    public void TestRomRamPaging()
    {
        var bus = new EinsteinBus();
        Assert.True(bus.RomPagedIn);

        // Page out ROM via out 0x20, 1
        bus.Out(0x20, 0x01);
        Assert.False(bus.RomPagedIn);

        // Write to RAM at 0x0100
        bus.Write(0x0100, 0x55);
        Assert.Equal(0x55, bus.Read(0x0100));
    }
}
