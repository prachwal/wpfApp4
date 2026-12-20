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

        // Page out ROM via out 0x24 (toggle)
        bus.Out(0x24, 0x00);
        Assert.False(bus.RomPagedIn);

        // Write to RAM at 0x0100 and read back
        bus.Write(0x0100, 0x55);
        Assert.Equal(0x55, bus.Read(0x0100));

        // Page ROM back in via out 0x24; write-through still updates RAM underneath
        bus.Out(0x24, 0x00);
        Assert.True(bus.RomPagedIn);
        bus.Write(0x0100, 0xAA);
        bus.Out(0x24, 0x00);
        Assert.Equal(0xAA, bus.Read(0x0100));
    }

    [Fact]
    public void DriveSelectBitmaskAndSideSelectMapToFdc()
    {
        var bus = new EinsteinBus();
        bus.Out(0x23, 0x01); // Drive 0, Side 0
        Assert.Equal(0, bus.Fdc.SelectedDrive);
        Assert.Equal(0, bus.Fdc.SelectedSide);
        Assert.True(bus.Fdc.MotorOn);

        bus.Out(0x23, 0x12); // Drive 1, Side 1
        Assert.Equal(1, bus.Fdc.SelectedDrive);
        Assert.Equal(1, bus.Fdc.SelectedSide);
        Assert.True(bus.Fdc.MotorOn);

        bus.Out(0x23, 0x00); // Deselect
        Assert.False(bus.Fdc.MotorOn);
    }
}
