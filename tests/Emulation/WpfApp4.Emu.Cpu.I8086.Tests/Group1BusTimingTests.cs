using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class Group1BusTimingTests
{
    [Fact]
    public void AddWordMemoryImmediate_PrefetchPrecedesWriteback()
    {
        // SingleStepTests 8086 MOO 81.0, ADD [DS:BX+DI-499Bh],FFFFh.
        var (cpu, bus) = Create(0xCF01, 0x1AD3, 0x2756);
        cpu.SetRegister("BX", 0xF995);
        cpu.SetRegister("DI", 0x8EB0);
        byte[] code = [0x81, 0x81, 0x65, 0xB6, 0xFF, 0xFF, 0x90, 0x90, 0x90, 0x90, 0x90];
        code.CopyTo(bus.Memory, 0xD0AE3);
        bus.Memory[0x2B40A] = 0xF7;
        bus.Memory[0x2B40B] = 0xFF;
        cpu.LoadPrefetchQueue(code.AsSpan(0, 5));

        var step = cpu.Step();

        Assert.Equal(29, step.Cycles);
        var starts = cpu.LastStepBusStarts.ToArray();
        Assert.Equal("CODE CODE MEMR CODE MEMW", string.Join(' ', starts.Select(s => s.Status)));
        Assert.Equal("2 10 14 22 26", string.Join(' ', starts.Select(s => s.Cycle)));
        Assert.Equal(0xF6, bus.Memory[0x2B40A]);
        Assert.Equal(0xFF, bus.Memory[0x2B40B]);
    }

    [Fact]
    public void CompareWordMemoryImmediate_DoesNotRequestWriteback()
    {
        // SingleStepTests 8086 MOO 81.7, CMP [DS:BX+44h],0002h.
        var (cpu, bus) = Create(0xFAD5, 0x07F0, 0x00C5);
        cpu.SetRegister("BX", 0x28BA);
        byte[] code = [0x81, 0x7F, 0x44, 0x02, 0x00, 0x90, 0x90, 0x90];
        code.CopyTo(bus.Memory, 0xFB540);
        bus.Memory[0x354E] = 0xF3;
        bus.Memory[0x354F] = 0x26;
        cpu.LoadPrefetchQueue(code.AsSpan(0, 6));

        var step = cpu.Step();

        Assert.Equal(20, step.Cycles);
        var starts = cpu.LastStepBusStarts.ToArray();
        Assert.Equal("CODE MEMR CODE", string.Join(' ', starts.Select(s => s.Status)));
        Assert.Equal("3 11 19", string.Join(' ', starts.Select(s => s.Cycle)));
        Assert.Equal(0xF3, bus.Memory[0x354E]);
        Assert.Equal(0x26, bus.Memory[0x354F]);
    }

    private static (Cpu8086 Cpu, TestBus Bus) Create(ushort cs, ushort ip, ushort ds)
    {
        var bus = new TestBus();
        Array.Fill(bus.Memory, (byte)0x90);
        var cpu = new Cpu8086(bus, bus, is8088: false, exactTimingEnabled: true);
        cpu.SetRegister("CS", cs);
        cpu.SetRegister("IP", ip);
        cpu.SetRegister("DS", ds);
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
