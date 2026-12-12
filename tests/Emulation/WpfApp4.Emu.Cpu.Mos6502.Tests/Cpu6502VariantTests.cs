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

    [Fact]
    public void Ricoh2A03_Reset_Takes_Three_Off_The_Stack_Pointer_And_Power_Up_Starts_At_FD()
    {
        // The reset sequence runs the three stack cycles of an interrupt entry as reads, so SP drops by 3 (nesdev "CPU power up state").
        var (cpu, _) = CreateCpu(Cpu6502Variant.Ricoh2A03, 0x0200, 0xEA);
        cpu.GetRegister("SP").Should().Be(0xFD);

        cpu.SetRegister("SP", 0x80);
        cpu.Reset();
        cpu.GetRegister("SP").Should().Be(0x7D);

        cpu.SetRegister("SP", 0x01);
        cpu.Reset();
        cpu.GetRegister("SP").Should().Be(0xFE);
    }

    [Fact]
    public void Ricoh2A03_Button_Reset_Keeps_A_X_Y_And_Flags_And_Sets_Interrupt_Disable()
    {
        // nesdev "CPU power up state": a reset leaves A, X, Y and the flags as they were and only sets I (cpu_reset/registers.nes).
        var (cpu, _) = CreateCpu(Cpu6502Variant.Ricoh2A03, 0x0200, 0xEA);
        cpu.SetRegister("A", 0x12);
        cpu.SetRegister("X", 0x34);
        cpu.SetRegister("Y", 0x56);
        cpu.SetRegister("P", 0xC1); // N V C, I clear

        cpu.Reset();

        cpu.GetRegister("A").Should().Be(0x12);
        cpu.GetRegister("X").Should().Be(0x34);
        cpu.GetRegister("Y").Should().Be(0x56);
        cpu.GetRegister("P").Should().Be(0xC1 | 0x04 | 0x20);
    }

    [Fact]
    public void Ricoh2A03_Power_Up_Starts_With_Cleared_Registers()
    {
        var (cpu, _) = CreateCpu(Cpu6502Variant.Ricoh2A03, 0x0200, 0xEA);

        cpu.GetRegister("A").Should().Be(0);
        cpu.GetRegister("X").Should().Be(0);
        cpu.GetRegister("Y").Should().Be(0);
        cpu.GetRegister("P").Should().Be(0x24);
    }

    [Theory]
    [InlineData(Cpu6502Variant.Nmos6502)]
    [InlineData(Cpu6502Variant.Cmos65C02)]
    public void Other_Variants_Reset_Still_Clears_A_X_Y(Cpu6502Variant variant)
    {
        var (cpu, _) = CreateCpu(variant, 0x0200, 0xEA);
        cpu.SetRegister("A", 0x12);
        cpu.SetRegister("X", 0x34);
        cpu.SetRegister("Y", 0x56);

        cpu.Reset();

        cpu.GetRegister("A").Should().Be(0);
        cpu.GetRegister("X").Should().Be(0);
        cpu.GetRegister("Y").Should().Be(0);
    }

    [Theory]
    [InlineData(Cpu6502Variant.Nmos6502)]
    [InlineData(Cpu6502Variant.Cmos65C02)]
    public void Other_Variants_Reset_Still_Sets_The_Stack_Pointer_To_FD(Cpu6502Variant variant)
    {
        var (cpu, _) = CreateCpu(variant, 0x0200, 0xEA);

        cpu.SetRegister("SP", 0x80);
        cpu.Reset();

        cpu.GetRegister("SP").Should().Be(0xFD);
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
