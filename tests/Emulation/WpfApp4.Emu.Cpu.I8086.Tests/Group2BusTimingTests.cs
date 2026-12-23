using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class Group2BusTimingTests
{
    [Fact]
    public void RotateWordByOne_FetchesCodeBetweenReadAndWrite()
    {
        // SingleStepTests 8086 MOO D1.0, ROL word [SS:BP+02F2h],1.
        var (cpu, bus) = Create(0, 0x28FF);
        cpu.SetRegister("SS", 0x336E);
        cpu.SetRegister("BP", 0x314C);
        byte[] code = [0xD1, 0x86, 0xF2, 0x02, 0x90, 0x90, 0x90, 0x90];
        code.CopyTo(bus.Memory, 0x28FF);
        cpu.LoadPrefetchQueue(code.AsSpan(0, 5));

        var step = cpu.Step();

        Assert.Equal(24, step.Cycles);
        Assert.Equal("CODE MEMR CODE MEMW", string.Join(' ', cpu.LastStepBusStarts.Select(s => s.Status)));
        Assert.Equal("2 11 15 21", string.Join(' ', cpu.LastStepBusStarts.Select(s => s.Cycle)));
    }

    [Fact]
    public void RotateWordByCl_LeavesBusAvailableDuringTheMicrocodeLoop()
    {
        // SingleStepTests 8086 MOO D3.0, ROL word [DS:69B0h],CL.
        var (cpu, bus) = Create(0x9286, 0x05BB);
        cpu.SetRegister("DS", 0x7D0F);
        cpu.SetRegister("CX", 0xE805);
        byte[] code = [0xD3, 0x06, 0xB0, 0x69, 0x90, 0x90, 0x90, 0x90];
        code.CopyTo(bus.Memory, 0x92E1B);
        bus.Memory[0x83AA0] = 0xA4;
        bus.Memory[0x83AA1] = 0x89;
        cpu.LoadPrefetchQueue(code.AsSpan(0, 5));

        var step = cpu.Step();

        Assert.Equal(46, step.Cycles);
        Assert.Equal("CODE MEMR CODE MEMW", string.Join(' ', cpu.LastStepBusStarts.Select(s => s.Status)));
        Assert.Equal("2 8 12 43", string.Join(' ', cpu.LastStepBusStarts.Select(s => s.Cycle)));
    }

    [Fact]
    public void PrefixedDirectRotateByCl_RequestsReadDuringEffectiveAddressFinish()
    {
        // SingleStepTests 8086 MOO D2.2, with a short queue after segment prefixes.
        var (cpu, bus) = Create(0xFDEE, 0x1CC1);
        cpu.SetRegister("CX", 0xE91D);
        cpu.SetRegister("FLAGS", 0xF047);
        byte[] code = [0x2E, 0x2E, 0x26, 0x2E, 0xD2, 0x16, 0x76, 0xF0,
            0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90];
        code.CopyTo(bus.Memory, 0xFFBA1);
        bus.Memory[0x0CF56] = 0x4C;
        cpu.LoadPrefetchQueue(code.AsSpan(0, 5));

        var step = cpu.Step();

        Assert.Equal(150, step.Cycles);
        Assert.Equal("CODE CODE CODE MEMR CODE MEMW", string.Join(' ', cpu.LastStepBusStarts.Select(s => s.Status)));
        Assert.Equal("2 6 10 16 20 147", string.Join(' ', cpu.LastStepBusStarts.Select(s => s.Cycle)));
    }

    private static (Cpu8086 Cpu, TestBus Bus) Create(ushort cs, ushort ip)
    {
        var bus = new TestBus();
        Array.Fill(bus.Memory, (byte)0x90);
        var cpu = new Cpu8086(bus, bus, is8088: false, exactTimingEnabled: true);
        cpu.SetRegister("CS", cs);
        cpu.SetRegister("IP", ip);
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
