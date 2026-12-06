using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;

namespace WpfApp4.Emu.Cpu.I80486.Tests;

public sealed class Cpu80486FpuAlignmentTests
{
    [Fact]
    public void Fldcw_ShouldAllowWordAlignedOperandNotAlignedToEightBytes()
    {
        var (cpu, _) = Create(offset: 0x202);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
    }

    [Fact]
    public void Fldcw_ShouldRaiseAcForOddWordOperand()
    {
        var (cpu, _) = Create(offset: 0x201);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(17);
    }

    [Theory]
    [InlineData(0xD9, 0x00, 0x204, false)] // FLD m32: 4-byte alignment
    [InlineData(0xD9, 0x00, 0x202, true)]
    [InlineData(0xDA, 0x00, 0x204, false)] // FILD m32: 4-byte alignment
    [InlineData(0xDA, 0x00, 0x202, true)]
    [InlineData(0xDD, 0x00, 0x208, false)] // FLD m64: 8-byte alignment
    [InlineData(0xDD, 0x00, 0x204, true)]
    [InlineData(0xDB, 0x28, 0x208, false)] // FLD m80: 8-byte alignment
    [InlineData(0xDB, 0x28, 0x204, true)]
    [InlineData(0xDF, 0x28, 0x208, false)] // FILD m64: 8-byte alignment
    [InlineData(0xDF, 0x28, 0x204, true)]
    public void FpuDataOperands_ShouldUseFormatSpecificAlignment(byte opcode, byte modRm, ushort offset, bool shouldFault)
    {
        var (cpu, _) = Create(opcode, modRm, offset);

        cpu.Step();

        if (shouldFault) cpu.LastFaultVector.Should().Be(17);
        else cpu.LastFaultVector.Should().BeNull();
    }

    [Theory]
    [InlineData(false, 0x202, false)] // FLDENV: 2-byte alignment in 16-bit operand size
    [InlineData(false, 0x201, true)]
    [InlineData(true, 0x204, false)] // FLDENV: 4-byte alignment in 32-bit operand size
    [InlineData(true, 0x202, true)]
    public void Fldenv_ShouldUseAlignmentForOperandSize(bool operandSize32, ushort offset, bool shouldFault)
    {
        var (cpu, _) = Create(0xD9, 0x20, offset, operandSize32);

        cpu.Step();

        if (shouldFault) cpu.LastFaultVector.Should().Be(17);
        else cpu.LastFaultVector.Should().BeNull();
    }

    private static (Cpu80386 Cpu, FlatBus Bus) Create(ushort offset) => Create(0xD9, 0x28, offset);

    private static (Cpu80386 Cpu, FlatBus Bus) Create(byte opcode, byte modRm, ushort offset, bool operandSize32 = false)
    {
        var bus = new FlatBus();
        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX);
        cpu.State.CR0 = 0x40001;
        cpu.State.RawEflags = 2 | 0x60000;
        cpu.State.CS = 0;
        cpu.State.DS = 0;
        cpu.State.CsCache = new(0, 0, 0xFFFFF, 0xFB, false, true, true);
        cpu.State.DsCache = new(0, 0, 0xFFFFF, 0xF3, true, true, true);
        cpu.State.EIP = 0x100;
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("SI", offset - 0x200);
        bus.Put(0x100, operandSize32 ? [0x66, opcode, modRm] : [opcode, modRm]);
        bus.Write(offset, 0x7F);
        bus.Write((uint)(offset + 1), 0x03);
        cpu.AttachCoprocessor(new Fpu80387(new Fpu8087State(), bus, (ICoprocessorHost)cpu));
        cpu.State.CR0 = 0x40001;
        return (cpu, bus);
    }

    private sealed class FlatBus : IBus
    {
        private readonly byte[] _memory = new byte[0x100000];
        public byte Read(uint address) => _memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => _memory[address & 0xFFFFF] = value;
        public void Put(uint address, byte[] bytes)
        {
            for (var index = 0; index < bytes.Length; index++) _memory[address + (uint)index] = bytes[index];
        }
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
