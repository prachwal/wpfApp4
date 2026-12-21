using Xunit;
using WpfApp4.Emu.Machines.Einstein;

namespace WpfApp4.Emu.Machines.Einstein.Tests;

public class MachineTests
{
    [Fact]
    public void ControlBreakKeepsControlPressedAfterBreakRelease()
    {
        EinsteinBus bus = new();
        Assert.True(bus.TypeText("{CTRL+BREAK}"));
        bus.Advance(EinsteinBus.CyclesPerFrame);
        Assert.Equal(0, bus.In(0x20) & 0x40);
        bus.Advance(2L * EinsteinBus.CyclesPerFrame);
        Assert.Equal(0, bus.In(0x20) & 0x40);
        bus.Advance(3L * EinsteinBus.CyclesPerFrame);
        Assert.NotEqual(0, bus.In(0x20) & 0x40);
    }

    [Fact]
    public void KeyboardInterruptSurvivesSnapshotAndClearsOnStatusRead()
    {
        EinsteinBus bus = new();
        byte vector = 0;
        bus.SetInterruptVector = value => vector = value;
        bus.Out(0x02, 7); bus.Out(0x03, 0x40);
        bus.Out(0x02, 14); bus.Out(0x03, 0xbf);
        bus.Out(0x20, 0);
        bus.SetKey("A", true);
        bus.Advance(EinsteinBus.CyclesPerFrame);
        Assert.Equal(0xf7, vector);
        var snapshot = bus.CaptureState();
        _ = bus.In(0x20);
        vector = 0;
        bus.RestoreState(snapshot);
        Assert.Equal(0xf7, vector);
        _ = bus.In(0x20);
        vector = 0;
        bus.Advance(EinsteinBus.CyclesPerFrame);
        Assert.Equal(0, vector);
    }

    [Fact]
    public void TypedTextPulsesKeyboardMatrixAndRejectsUnsupportedInput()
    {
        EinsteinBus bus = new();
        bus.Out(0x02, 7); bus.Out(0x03, 0x40);
        bus.Out(0x02, 14); bus.Out(0x03, 0xbf);
        bus.Out(0x02, 15);
        Assert.False(bus.TypeText("A\u0001"));
        bus.Advance(EinsteinBus.CyclesPerFrame);
        Assert.Equal(0xff, bus.In(0x02));
        Assert.True(bus.TypeText("A\r\nB"));
        bus.Advance(EinsteinBus.CyclesPerFrame);
        Assert.Equal(0xbf, bus.In(0x02));
        bus.Advance(2L * EinsteinBus.CyclesPerFrame);
        Assert.Equal(0xff, bus.In(0x02));
        bus.Advance(2L * EinsteinBus.CyclesPerFrame);
        bus.Out(0x02, 14); bus.Out(0x03, 0xfe); bus.Out(0x02, 15);
        Assert.Equal(0xdf, bus.In(0x02));
        bus.Advance(4L * EinsteinBus.CyclesPerFrame);
        bus.Out(0x02, 14); bus.Out(0x03, 0x7f); bus.Out(0x02, 15);
        Assert.Equal(0xfb, bus.In(0x02));
    }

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

    [Fact]
    public void SetKeyUpdatesAyPortBWhenColumnSelected()
    {
        var bus = new EinsteinBus();
        bus.SetKey("A", true); // MAME LINE6, bit 6

        // Enable AY Port A output and select LINE6.
        bus.Out(0x02, 0x07);
        bus.Out(0x03, 0x40);
        bus.Out(0x02, 0x0E);
        bus.Out(0x03, 0xBF);
        bus.Out(0x02, 0x0F);
        byte portB = bus.In(0x02);
        Assert.Equal(0xBF, portB);

        bus.SetKey("A", false);
        Assert.Equal(0xFF, bus.In(0x02));
    }
}
