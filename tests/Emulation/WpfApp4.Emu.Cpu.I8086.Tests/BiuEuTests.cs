using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class BiuEuTests
{
    private sealed class Ram : IBus, IPortBus
    {
        public readonly byte[] Memory = new byte[0x100000];
        public byte Read(uint address) => Memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => Memory[address & 0xFFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AddMemory_ShouldLeaveExecutionTimeBetweenReadAndWrite(bool is8088)
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0x00; // ADD [BX],AL
        ram.Memory[0x501] = 0x07;
        ram.Memory[0x502] = 0x90;
        ram.Memory[0x600] = 3;
        var cpu = new Cpu8086(ram, ram, is8088, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("BX", 0x600);
        cpu.SetRegister("AX", 2);
        cpu.Jump(0x500);
        cpu.Step();

        var trace = cpu.LastStepBusTrace;
        int read = Enumerable.Range(0, trace.Count).First(i => trace[i].Contains(":MEMR:T1:", StringComparison.Ordinal));
        int write = Enumerable.Range(0, trace.Count).First(i => trace[i].Contains(":MEMW:T1:", StringComparison.Ordinal));
        Assert.True(write - read >= 11, $"Read-to-write distance: {write - read}");
        Assert.Contains(":PASV:T3:00600:05", trace[^1], StringComparison.Ordinal);
        Assert.Equal(5, ram.Memory[0x600]);

        cpu.Step();
        Assert.Contains(":PASV:T4:00600:", cpu.LastStepBusTrace[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShiftLeft_MultipleSteps_ShouldSetOverflowFromLastShift(bool word)
    {
        var ram = new Ram();
        var cpu = new Cpu8086(ram, ram, is8088: true);
        cpu.SetRegister("FLAGS", 0x0800);
        if (word) Assert.Equal((ushort)0, cpu.ExecuteShift16(4, 0x8000, 2));
        else Assert.Equal((byte)0, cpu.ExecuteShift8(4, 0x80, 2));
        Assert.Equal(0, cpu.GetRegister("FLAGS") & 0x0800);
    }
}
