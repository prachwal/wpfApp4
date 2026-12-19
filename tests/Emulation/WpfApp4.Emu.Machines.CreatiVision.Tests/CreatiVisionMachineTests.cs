using Xunit;
using WpfApp4.Emu.Machines.CreatiVision;

namespace WpfApp4.Emu.Machines.CreatiVision.Tests;

public sealed class MachineTests
{
    [Fact]
    public void MachineInitializesAndRuns()
    {
        var machine = CreatiVisionMachine.Create();
        Assert.NotNull(machine);
        Assert.NotNull(machine.Bus);
        Assert.NotNull(machine.Cpu);

        machine.StepFrame();
        Assert.True(machine.Machine.TotalCpuCycles > 0);
    }

    [Fact]
    public void BusMemoryMapAndCartridge()
    {
        CreatiVisionBus bus = new();
        bus.Write(0x0000, 0x55);
        Assert.Equal(0x55, bus.Read(0x0000));

        byte[] rom = [0x12, 0x34, 0x56, 0x78];
        bus.InsertCartridge(rom);
        Assert.Equal(0x12, bus.Read(0x4000));
        Assert.Equal(0x34, bus.Read(0x4001));
    }
}
