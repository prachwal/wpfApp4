using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Both outcomes of each conditional branch and long skip.</summary>
public sealed class BranchConditionCoverageTests
{
    [Theory]
    [InlineData(0x31, true)]
    [InlineData(0x32, true)]
    [InlineData(0x33, true)]
    [InlineData(0x34, true)]
    [InlineData(0x35, true)]
    [InlineData(0x36, true)]
    [InlineData(0x37, true)]
    [InlineData(0x39, false)]
    [InlineData(0x3A, false)]
    [InlineData(0x3B, false)]
    [InlineData(0x3C, false)]
    [InlineData(0x3D, false)]
    [InlineData(0x3E, false)]
    [InlineData(0x3F, false)]
    public void Short_branches_take_and_fall_through(byte opcode, bool positive)
    {
        foreach (var condition in new[] { false, true })
        {
            var (cpu, _) = Create(opcode, condition);
            Assert.Equal(MachineCycle.S0, cpu.Step().Cycle);
            Assert.Equal(MachineCycle.S1, cpu.Step().Cycle);
            var taken = condition == positive;
            Assert.Equal(taken ? (ushort)0x025A : (ushort)0x0202, cpu.State.Registers[1]);
        }
    }

    [Theory]
    [InlineData(0xC1, true)]
    [InlineData(0xC2, true)]
    [InlineData(0xC3, true)]
    [InlineData(0xC9, false)]
    [InlineData(0xCA, false)]
    [InlineData(0xCB, false)]
    public void Long_branches_take_and_fall_through(byte opcode, bool positive)
    {
        foreach (var condition in new[] { false, true })
        {
            var (cpu, _) = Create(opcode, condition);
            cpu.Step();
            cpu.Step();
            cpu.Step();
            var taken = condition == positive;
            Assert.Equal(taken ? (ushort)0x5AA5 : (ushort)0x0203, cpu.State.Registers[1]);
        }
    }

    [Theory]
    [InlineData(0xC5, false)]
    [InlineData(0xC6, false)]
    [InlineData(0xC7, false)]
    [InlineData(0xCC, true)]
    [InlineData(0xCD, true)]
    [InlineData(0xCE, true)]
    [InlineData(0xCF, true)]
    public void Long_skips_take_and_fall_through(byte opcode, bool positive)
    {
        foreach (var condition in new[] { false, true })
        {
            var (cpu, _) = Create(opcode, condition);
            cpu.Step();
            cpu.Step();
            cpu.Step();
            var taken = condition == positive;
            Assert.Equal(taken ? (ushort)0x0203 : (ushort)0x0201, cpu.State.Registers[1]);
        }
    }

    private static (Cpu Cpu, LinePins Pins) Create(byte opcode, bool condition)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, opcode);
        memory.Write(0x0201, 0x5A);
        memory.Write(0x0202, 0xA5);
        var pins = new LinePins { Ef1 = !condition, Ef2 = !condition, Ef3 = !condition, Ef4 = !condition };
        var cpu = new Cpu(memory, pins: pins);
        cpu.Step();
        cpu.State.P = 1;
        cpu.State.Registers[1] = 0x0200;
        cpu.State.D = condition ? (byte)1 : (byte)0;
        cpu.State.DF = !condition;
        cpu.State.Q = !condition;
        cpu.State.IE = !condition;
        switch (opcode)
        {
            case 0x31 or 0x39 or 0xC1 or 0xC5 or 0xC9 or 0xCD:
                cpu.State.Q = condition;
                break;
            case 0x32 or 0x3A or 0xC2 or 0xC6 or 0xCA or 0xCE:
                cpu.State.D = condition ? (byte)0 : (byte)1;
                break;
            case 0x33 or 0x3B or 0xC3 or 0xC7 or 0xCB or 0xCF:
                cpu.State.DF = condition;
                break;
            case 0x34 or 0x3C:
                pins.Ef1 = condition;
                break;
            case 0x35 or 0x3D:
                pins.Ef2 = condition;
                break;
            case 0x36 or 0x3E:
                pins.Ef3 = condition;
                break;
            case 0x37 or 0x3F:
                pins.Ef4 = condition;
                break;
            case 0xCC:
                cpu.State.IE = condition;
                break;
        }

        return (cpu, pins);
    }
}
