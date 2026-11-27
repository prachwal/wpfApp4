using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;

namespace WpfApp4.Emu.Tests.Cpu.Mos6502;

public sealed class Cpu6502VariantTests
{
    [Theory]
    [InlineData(Cpu6502Variant.Nmos6502)]
    [InlineData(Cpu6502Variant.Cmos65C02)]
    public void ProgramCounter_ShouldWrap_WhenOpcodeFetchStartsAtFFFF(Cpu6502Variant variant)
    {
        var (cpu, _) = CreateCpu(variant, 0xFFFF, 0xEA);

        cpu.Step();

        cpu.ProgramCounter.Should().Be(0);
    }

    [Fact]
    public void Wai_ShouldResumeInstructionFetch_WhenMaskedIrqArrives()
    {
        var (cpu, _) = CreateCpu(Cpu6502Variant.Cmos65C02, 0x0200, 0xCB, 0xEA);
        cpu.Step().Cycles.Should().Be(3);
        cpu.ProgramCounter.Should().Be(0x0201);
        cpu.SetIrq(true);

        cpu.Step();

        cpu.ProgramCounter.Should().Be(0x0202);
    }

    [Fact]
    public void Bra_ShouldAlwaysBranch()
    {
        var (cpu, _) = CreateCpu(Cpu6502Variant.Cmos65C02, 0x0200, 0x80, 0x02);

        var result = cpu.Step();

        cpu.ProgramCounter.Should().Be(0x0204);
        result.Cycles.Should().Be(3);
    }

    [Fact]
    public void Stz_ShouldStoreZero()
    {
        var (cpu, bus) = CreateCpu(Cpu6502Variant.Cmos65C02, 0x0200, 0x9C, 0x00, 0x40);
        bus.Write(0x4000, 0xFF);

        cpu.Step();

        bus.Read(0x4000).Should().Be(0);
    }

    [Fact]
    public void Phx_Ply_ShouldRoundTrip()
    {
        var (cpu, _) = CreateCpu(Cpu6502Variant.Cmos65C02, 0x0200, 0xDA, 0x7A);
        cpu.SetRegister("X", 0xA5);

        cpu.Step().Cycles.Should().Be(3);
        cpu.Step().Cycles.Should().Be(4);

        cpu.GetRegister("Y").Should().Be(0xA5);
        (cpu.GetRegister("P") & 0x80).Should().Be(0x80);
    }

    [Fact]
    public void Trb_Tsb_ShouldSetZeroFromMask()
    {
        var (cpu, bus) = CreateCpu(Cpu6502Variant.Cmos65C02, 0x0200, 0x04, 0x40, 0x14, 0x40, 0x14, 0x40);
        cpu.SetRegister("A", 0x03);
        bus.Write(0x0040, 0x01);

        cpu.Step();
        bus.Read(0x0040).Should().Be(0x03);
        (cpu.GetRegister("P") & 0x02).Should().Be(0);

        cpu.SetRegister("A", 0x01);
        cpu.Step();
        bus.Read(0x0040).Should().Be(0x02);
        (cpu.GetRegister("P") & 0x02).Should().Be(0);

        cpu.SetRegister("A", 0x04);
        cpu.Step();
        bus.Read(0x0040).Should().Be(0x02);
        (cpu.GetRegister("P") & 0x02).Should().Be(0x02);
    }

    [Fact]
    public void IncA_ShouldIncrementAccumulator()
    {
        var (cpu, _) = CreateCpu(Cpu6502Variant.Cmos65C02, 0x0200, 0x1A);
        cpu.SetRegister("A", 0xFF);

        cpu.Step();

        cpu.GetRegister("A").Should().Be(0);
        (cpu.GetRegister("P") & 0x02).Should().Be(0x02);
    }

    [Fact]
    public void JmpIndirect_ShouldNotWrapPage_On65C02()
    {
        var (cpu, bus) = CreateCpu(Cpu6502Variant.Cmos65C02, 0x0400, 0x6C, 0xFF, 0x02);
        bus.Write(0x02FF, 0x34);
        bus.Write(0x0200, 0x12);
        bus.Write(0x0300, 0x56);

        cpu.Step();

        cpu.ProgramCounter.Should().Be(0x5634);
        cpu.TotalCycles.Should().Be(6);
    }

    [Fact]
    public void Adc_Decimal_ShouldSetZeroFromBcdResult_On65C02()
    {
        var (cpu, _) = CreateCpu(Cpu6502Variant.Cmos65C02, 0x0200, 0x69, 0x01);
        cpu.SetRegister("A", 0x99);
        cpu.SetRegister("P", 0x28);

        var result = cpu.Step();

        cpu.GetRegister("A").Should().Be(0);
        (cpu.GetRegister("P") & 0x02).Should().Be(0x02);
        result.Cycles.Should().Be(3);
    }

    [Fact]
    public void Brk_ShouldClearDecimalFlag_On65C02()
    {
        var (cpu, bus) = CreateCpu(Cpu6502Variant.Cmos65C02, 0x0200, 0x00, 0xEA);
        bus.Write(0xFFFE, 0x00);
        bus.Write(0xFFFF, 0x40);
        cpu.SetRegister("P", 0x28);

        cpu.Step();

        (cpu.GetRegister("P") & 0x08).Should().Be(0);
        (bus.Read(0x01FB) & 0x08).Should().Be(0x08);
    }

    [Theory]
    [InlineData(0x03, 1, 1)]
    [InlineData(0x02, 2, 2)]
    [InlineData(0x44, 2, 3)]
    [InlineData(0x54, 2, 4)]
    [InlineData(0x5C, 3, 8)]
    [InlineData(0xDC, 3, 4)]
    public void UndefinedOpcode_ShouldBeNop_On65C02(byte opcode, int length, int cycles)
    {
        var (cpu, _) = CreateCpu(Cpu6502Variant.Cmos65C02, 0x0200, opcode, 0x34, 0x12);

        var result = cpu.Step();

        cpu.ProgramCounter.Should().Be((uint)(0x0200 + length));
        result.Cycles.Should().Be(cycles);
    }

    [Fact]
    public void Ricoh2A03_ShouldIgnoreDecimalFlag()
    {
        var (cpu, _) = CreateCpu(Cpu6502Variant.Ricoh2A03, 0x0200, 0x69, 0x28);
        cpu.SetRegister("A", 0x19);
        cpu.SetRegister("P", 0x28);

        cpu.Step();

        cpu.GetRegister("A").Should().Be(0x41);
    }

    private static (Cpu6502 Cpu, TestBus Bus) CreateCpu(Cpu6502Variant variant, ushort pc, params byte[] code)
    {
        var bus = new TestBus();
        for (var index = 0; index < code.Length; index++)
            bus.Write((ushort)(pc + index), code[index]);
        bus.Write(0xFFFC, (byte)pc);
        bus.Write(0xFFFD, (byte)(pc >> 8));
        return (new Cpu6502(bus, variant), bus);
    }

    private sealed class TestBus : IBus
    {
        private readonly byte[] _memory = new byte[0x10000];
        public byte Read(uint address) => _memory[address & 0xFFFF];
        public void Write(uint address, byte value) => _memory[address & 0xFFFF] = value;
    }
}
