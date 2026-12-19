using FluentAssertions;
using Xunit;

namespace WpfApp4.Emu.Machines.Atom.Tests;

public class AtomMachineTests
{
    [Fact]
    public void CreateAndReset_WorksCorrectly()
    {
        var machine = AtomMachine.Create();
        machine.Should().NotBeNull();
        machine.Name.Should().Be("Acorn Atom");

        machine.Reset();
        machine.Machine.TotalCpuCycles.Should().Be(0);
    }

    [Fact]
    public void BusMemoryReadWrite_WorksCorrectly()
    {
        var bus = new AtomBus();
        bus.Poke(0x0100, 0x42);
        bus.Peek(0x0100).Should().Be(0x42);
    }
}
