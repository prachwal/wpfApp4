using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Cpu.M68000.Tests;

public sealed class Cpu68000AluExtraTests
{
    [Fact]
    public void AddqLongToPostIncrementMemory_IncrementsAddressOnce()
    {
        var (cpu, bus) = CreateCpu(0x5298); // ADDQ.L #1,(A0)+
        cpu.SetRegister("A0", 0x400);
        bus.WriteLong(0x400, 0x12345678);

        cpu.Step();

        Assert.Equal(0x404L, cpu.GetRegister("A0"));
        Assert.Equal(0x12345679u, bus.ReadLong(0x400));
    }

    [Fact]
    public void AddaWord_SignExtendsSourceAndPreservesConditionCodes()
    {
        var (cpu, _) = CreateCpu(0xD0C0); // ADDA.W D0,A0
        cpu.SetRegister("D0", 0xFFFF);
        cpu.SetRegister("A0", 2);
        cpu.SetRegister("SR", 0x2715);

        cpu.Step();

        Assert.Equal(1L, cpu.GetRegister("A0"));
        Assert.Equal(0x2715L, cpu.GetRegister("SR"));
    }

    [Fact]
    public void AddxByte_UsesExtendAndStickyZero()
    {
        var (cpu, _) = CreateCpu(0xD300); // ADDX.B D0,D1
        cpu.SetRegister("D0", 0xFF);
        cpu.SetRegister("D1", 0x1200);
        cpu.SetRegister("CCR", 0x14); // X and Z

        cpu.Step();

        Assert.Equal(0x1200L, cpu.GetRegister("D1"));
        Assert.Equal(0x15L, cpu.GetRegister("CCR")); // X, Z, C
    }

    [Fact]
    public void MulsWord_UsesSignedOperandsAndVariableCycleCount()
    {
        var (cpu, _) = CreateCpu(0xC3C0); // MULS.W D0,D1
        cpu.SetRegister("D0", 0xFFFE);
        cpu.SetRegister("D1", 3);

        var result = cpu.Step();

        Assert.Equal(0xFFFF_FFFAu, (uint)cpu.GetRegister("D1"));
        Assert.Equal(40, result.Cycles);
    }

    [Fact]
    public void Abcd_RegisterForm_PreservesDocumentedBinaryOverflowResult()
    {
        var (cpu, _) = CreateCpu(0xC300); // ABCD D0,D1
        cpu.SetRegister("D0", 0xBE);
        cpu.SetRegister("D1", 0xCC);
        cpu.SetRegister("SR", 0x8307);

        cpu.Step();

        Assert.Equal(0xF0L, cpu.GetRegister("D1") & 0xFF);
        Assert.Equal(0x19L, cpu.GetRegister("CCR"));
    }

    private static (Cpu68000 Cpu, TestBus Bus) CreateCpu(params ushort[] opcodes)
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x1000);
        bus.WriteLong(4, 0x200);
        for (var i = 0; i < opcodes.Length; i++) bus.WriteWord((uint)(0x200 + i * 2), opcodes[i]);
        return (new Cpu68000(bus), bus);
    }

    private sealed class TestBus : IBus
    {
        private readonly byte[] _memory = new byte[1 << 20];
        public byte Read(uint address) => _memory[address];
        public void Write(uint address, byte value) => _memory[address] = value;
        public void WriteLong(int address, uint value)
        {
            _memory[address] = (byte)(value >> 24); _memory[address + 1] = (byte)(value >> 16);
            _memory[address + 2] = (byte)(value >> 8); _memory[address + 3] = (byte)value;
        }
        public void WriteWord(uint address, ushort value) { _memory[address] = (byte)(value >> 8); _memory[address + 1] = (byte)value; }
        public uint ReadLong(uint address) => (uint)(_memory[address] << 24 | _memory[address + 1] << 16 | _memory[address + 2] << 8 | _memory[address + 3]);
    }
}
