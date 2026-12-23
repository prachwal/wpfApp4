using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class AdjustTimingTests
{
    [Fact]
    public void Lahf_UsesTwoClocksOnThe8086WithPrefetchedOpcode()
    {
        var (cpu, bus) = Create(0x9F);
        cpu.SetRegister("FLAGS", 0x00D5);
        cpu.LoadPrefetchQueue(bus.Memory.AsSpan(0x500, 5));

        var step = cpu.Step();

        Assert.Equal(2, step.Cycles);
        Assert.Equal(0xD7, cpu.GetRegister("AH"));
        Assert.DoesNotContain(cpu.LastStepBusStarts, s => s.Status == "CODE");
    }

    [Fact]
    public void Lahf_UsesCurrentTimingModeAfterToggle()
    {
        var (cpu, bus) = Create(0x9F, exact: false);
        cpu.ExactTimingEnabled = true;
        cpu.LoadPrefetchQueue(bus.Memory.AsSpan(0x500, 5));
        Assert.Equal(2, cpu.Step().Cycles);

        cpu.ExactTimingEnabled = false;
        cpu.SetRegister("IP", 0x500);
        Assert.Equal(4, cpu.Step().Cycles);
    }

    [Theory]
    [InlineData(0x37, 0x000A, 0, 8)]
    [InlineData(0x37, 0x0001, 0, 9)]
    [InlineData(0x3F, 0x0001, 0x10, 8)]
    [InlineData(0x3F, 0x0001, 0, 9)]
    public void AsciiAdjust_UsesTheMicrocodeBranchTime(int opcode, int ax, int flags, int cycles)
    {
        var (cpu, bus) = Create((byte)opcode);
        cpu.SetRegister("AX", ax);
        cpu.SetRegister("FLAGS", flags);
        cpu.LoadPrefetchQueue(bus.Memory.AsSpan(0x500, 5));

        Assert.Equal(cycles, cpu.Step().Cycles);
    }

    private static (Cpu8086 Cpu, TestBus Bus) Create(byte opcode, bool exact = true)
    {
        var bus = new TestBus();
        Array.Fill(bus.Memory, (byte)0x90);
        bus.Memory[0x500] = opcode;
        var cpu = new Cpu8086(bus, bus, is8088: false, exactTimingEnabled: exact);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("IP", 0x500);
        return (cpu, bus);
    }

    private sealed class TestBus : IBus, IPortBus
    {
        public byte[] Memory { get; } = new byte[0x100000];
        public byte Read(uint address) => Memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => Memory[address & 0xFFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
