using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class Group5BusTimingTests
{
    [Theory]
    [InlineData(0x06, 18)] // INC word [0800h]
    [InlineData(0x0E, 18)] // DEC word [0800h]
    [InlineData(0x36, 19)] // PUSH word [0800h]
    [InlineData(0x3E, 19)] // PUSH alias
    public void DirectMemoryOperand_OverlapsCodeFetchBeforeWrite(byte modrm, int writeT1)
    {
        // 8086 MOO: FF /0, /1, /6 and /7, aligned direct operand.
        var (cpu, bus) = Create([0xFF, modrm, 0x00, 0x08, 0x90, 0x90, 0x90]);
        cpu.SetRegister("SP", 0x1000);
        cpu.Step();

        var starts = cpu.LastStepBusStarts.ToArray();
        Assert.Equal("CODE MEMR CODE MEMW", string.Join(' ', starts.Select(s => s.Status)));
        Assert.Equal($"3 8 12 {writeT1}", string.Join(' ', starts.Select(s => s.Cycle)));
    }

    [Fact]
    public void IndirectMemoryJump_SuspendsSequentialFetchBeforeTargetFetch()
    {
        // SingleStepTests 8086 MOO FF /4, JMP word [BX+DI].
        var (cpu, bus) = Create([0xFF, 0x21, 0x90, 0x90, 0x90, 0x90, 0x90]);
        cpu.SetRegister("BX", 0x800);
        cpu.SetRegister("DI", 0);
        bus.Memory[0x800] = 0x00;
        bus.Memory[0x801] = 0x06;
        cpu.Step();

        var starts = cpu.LastStepBusStarts.ToArray();
        Assert.Equal("CODE MEMR CODE CODE", string.Join(' ', starts.Select(s => s.Status)));
        Assert.Equal("3 10 19 23", string.Join(' ', starts.Select(s => s.Cycle)));
        Assert.Equal(0x600u, starts[2].Address);
    }

    private static (Cpu8086 Cpu, TestBus Bus) Create(byte[] code)
    {
        var bus = new TestBus();
        Array.Fill(bus.Memory, (byte)0x90);
        code.CopyTo(bus.Memory, 0x500);
        var cpu = new Cpu8086(bus, bus, is8088: false, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("SS", 0);
        cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(code.AsSpan(0, 5));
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
