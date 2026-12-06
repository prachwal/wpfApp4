using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80486.Tests;

public sealed class Cpu80486CycleTests
{
    [Theory]
    [InlineData(Cpu80386Model.I80386DX, 3L)]
    [InlineData(Cpu80386Model.I80486DX, 1L)]
    public void Nop_ShouldUseSelectedModelBaseTiming(Cpu80386Model model, long expectedCycles)
    {
        var bus = new FlatBus();
        var cpu = new Cpu80386(bus, new NullPorts(), model);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x100);
        bus.Write(0x100, 0x90);

        cpu.Step();

        cpu.TotalCycles.Should().Be(expectedCycles);
    }

    [Fact]
    public void Xadd_ShouldUseRegisterAndMemoryTiming()
    {
        var (cpu, bus) = Create([0x66, 0x0F, 0xC1, 0xC1]);
        cpu.Step();
        cpu.TotalCycles.Should().Be(3);

        (cpu, bus) = Create([0xF0, 0x66, 0x0F, 0xC1, 0x08]);
        cpu.SetRegister("BX", 0x200);
        bus.Write(0x200, 1);
        cpu.Step();
        cpu.TotalCycles.Should().Be(4);
    }

    private static (Cpu80386 Cpu, FlatBus Bus) Create(byte[] program)
    {
        var bus = new FlatBus();
        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x100);
        bus.Put(0x100, program);
        return (cpu, bus);
    }

    private sealed class FlatBus : IBus
    {
        private readonly byte[] _memory = new byte[0x100000];
        public byte Read(uint address) => _memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => _memory[address & 0xFFFFF] = value;
        public void Put(uint address, byte[] bytes) { for (var index = 0; index < bytes.Length; index++) _memory[address + (uint)index] = bytes[index]; }
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
