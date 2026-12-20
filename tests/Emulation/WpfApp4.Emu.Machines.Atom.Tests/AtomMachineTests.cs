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
        AtomMachine.Name.Should().Be("Acorn Atom");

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

    [Fact]
    public void SetKeyTypesIntoAtomBasicWithRom()
    {
        string basicPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "roms", "atom", "basic.rom"));
        if (!File.Exists(basicPath))
        {
            return;
        }

        var machine = AtomMachine.Create(basicRom: File.ReadAllBytes(basicPath));
        for (int i = 0; i < 60; i++) machine.StepFrame();

        foreach (var k in new[] { "P", "R", "I", "N", "T", "SPACE", "D1", "D2" })
        {
            machine.SetKey(k, true);
            for (int i = 0; i < 4; i++) machine.StepFrame();
            machine.SetKey(k, false);
            for (int i = 0; i < 4; i++) machine.StepFrame();
        }

        var sb = new System.Text.StringBuilder();
        for (ushort a = 0x8000; a < 0x8080; a++)
        {
            byte v = (byte)(machine.Bus.Peek(a) & 0x3F);
            sb.Append(v is >= 1 and <= 26 ? (char)('A' + v - 1) : v is >= 0x20 and <= 0x3F ? (char)v : '.');
        }
        sb.ToString().Should().Contain("PRINT 12");
    }

    [Fact]
    public void SetKeyBackspaceDeletesLastCharacterWithRom()
    {
        string basicPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "roms", "atom", "basic.rom"));
        if (!File.Exists(basicPath))
        {
            return;
        }

        var machine = AtomMachine.Create(basicRom: File.ReadAllBytes(basicPath));
        for (int i = 0; i < 60; i++) machine.StepFrame();

        foreach (var k in new[] { "A", "B", "BACK" })
        {
            machine.SetKey(k, true);
            for (int i = 0; i < 4; i++) machine.StepFrame();
            machine.SetKey(k, false);
            for (int i = 0; i < 4; i++) machine.StepFrame();
        }

        var line1 = new string(Enumerable.Range(0x8040, 8).Select(a =>
        {
            byte v = (byte)(machine.Bus.Peek((ushort)a) & 0x3F);
            return v is >= 1 and <= 26 ? (char)('A' + v - 1) : v is >= 0x20 and <= 0x3F ? (char)v : '.';
        }).ToArray());
        line1.Should().StartWith(">A ");
    }
}
