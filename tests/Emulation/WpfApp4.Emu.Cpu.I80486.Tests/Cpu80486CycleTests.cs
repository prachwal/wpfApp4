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

    [Fact]
    public void IntAndSegmentLoad_ShouldUseIntel486Timings()
    {
        // Real-mode INT 0x21: 30 clocks on 486DX vs 37 clocks on 386DX.
        var (cpu486, bus486) = Create([0xCD, 0x21]);
        cpu486.SetRegister("SP", 0x1000);
        bus486.Put(0x21 * 4, [0x00, 0x02, 0x00, 0x00]); // IVT[0x21] = 0000:0200
        cpu486.Step();
        cpu486.TotalCycles.Should().Be(30);

        var bus386 = new FlatBus();
        var cpu386 = new Cpu80386(bus386, new NullPorts(), Cpu80386Model.I80386DX);
        cpu386.SetRegister("CS", 0);
        cpu386.SetRegister("EIP", 0x100);
        cpu386.SetRegister("SP", 0x1000);
        bus386.Put(0x100, [0xCD, 0x21]);
        bus386.Put(0x21 * 4, [0x00, 0x02, 0x00, 0x00]);
        cpu386.Step();
        cpu386.TotalCycles.Should().Be(37);

        // Real-mode MOV DS, AX: 3 clocks on 486DX.
        var (cpuMov, _) = Create([0x8E, 0xD8]);
        cpuMov.Step();
        cpuMov.TotalCycles.Should().Be(3);
    }

    [Theory]
    [InlineData(true, true, 6L)]
    [InlineData(true, false, 6L)]
    [InlineData(false, true, 7L)]
    [InlineData(false, false, 10L)]
    public void Cmpxchg_ShouldUseIntel486Timing(bool register, bool equal, long cycles)
    {
        ReadOnlySpan<int> widths = [8, 16, 32];
        foreach (int width in widths)
        {
            byte modrm = register ? (byte)0xCB : (byte)0x0F;
            byte[] program = width switch
            {
                8 => [0x0F, 0xB0, modrm],
                16 => [0x0F, 0xB1, modrm],
                _ => [0x66, 0x0F, 0xB1, modrm]
            };
            var (cpu, bus) = Create(program);
            cpu.SetRegister("EAX", equal ? 7u : 6u);
            cpu.SetRegister("EBX", register ? 7u : 0x200u);
            cpu.SetRegister("ECX", 9);
            bus.Write(0x200, 7);
            cpu.Step();
            cpu.TotalCycles.Should().Be(cycles);
        }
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
