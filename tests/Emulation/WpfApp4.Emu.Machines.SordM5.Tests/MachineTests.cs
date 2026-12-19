using Xunit;
using WpfApp4.Emu.Machines.SordM5;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class MachineTests
{
    [Fact]
    public void MachineInitializesAndRuns()
    {
        var machine = SordM5Machine.Create();
        Assert.NotNull(machine);
        Assert.NotNull(machine.Bus);
        Assert.NotNull(machine.Cpu);

        machine.StepFrame();
        Assert.True(machine.Machine.TotalCpuCycles > 0);
    }

    [Fact]
    public void BusMemoryMapAndCartridge()
    {
        SordM5Bus bus = new();
        bus.Write(0x7000, 0x55);
        Assert.Equal(0x55, bus.Read(0x7000));

        byte[] rom = [0x12, 0x34, 0x56, 0x78];
        bus.InsertCartridge(rom);
        Assert.Equal(0x12, bus.Read(0x2000));
        Assert.Equal(0x34, bus.Read(0x2001));
    }
}
