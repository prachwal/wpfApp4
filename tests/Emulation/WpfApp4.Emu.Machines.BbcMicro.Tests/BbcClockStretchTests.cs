using WpfApp4.Emu.Machines.BbcMicro;
using Xunit;

namespace WpfApp4.Emu.Machines.BbcMicro.Tests;

public sealed class BbcClockStretchTests
{
    [Theory]
    [InlineData(0xfc00, 6, 5)]
    [InlineData(0xfd00, 6, 5)]
    [InlineData(0xfe00, 6, 5)]
    [InlineData(0xfe08, 6, 5)]
    [InlineData(0xfe40, 6, 5)]
    [InlineData(0xfe60, 6, 5)]
    [InlineData(0xfec0, 6, 5)]
    [InlineData(0xfe20, 4, 4)]
    [InlineData(0xfe30, 4, 4)]
    [InlineData(0xfe80, 4, 4)]
    [InlineData(0xfee0, 4, 4)]
    [InlineData(0x0300, 4, 4)]
    public void AbsoluteReadStretchesOnlySlowDevices(int address, int even, int odd)
    {
        Assert.Equal(even, RunInstruction(address, 0, 0xad));
        Assert.Equal(odd, RunInstruction(address, 1, 0xad));
    }

    [Fact]
    public void WritesAndReadModifyWriteAlsoStretch()
    {
        Assert.Equal(6, RunInstruction(0xfe40, 0, 0x8d));
        Assert.Equal(5, RunInstruction(0xfe40, 1, 0x8d));
        Assert.Equal(10, RunInstruction(0xfe40, 0, 0x0e));
    }

    private static long RunInstruction(int address, int phase, byte opcode)
    {
        var machine = BbcMicroMachine.Create();
        machine.Bus.Write((ushort)0x0200, opcode);
        machine.Bus.Write((ushort)0x0201, (byte)address);
        machine.Bus.Write((ushort)0x0202, (byte)(address >> 8));
        machine.Cpu.SetRegister("PC", 0x0200);
        machine.Bus.Advance(phase);
        return machine.Machine.Run(1, CancellationToken.None).CyclesExecuted;
    }
}
