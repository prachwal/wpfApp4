using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class Cpu8086Tests
{
    [Fact]
    public void EscRegisterOperand_ShouldTakeTwoCycles()
    {
        var (cpu, _) = Create([0xD8, 0xC0]);

        cpu.Step();

        cpu.LastStepCycles.Should().Be(2);
    }

    [Theory]
    [InlineData(0x2000, 14)]
    [InlineData(0x2001, 18)]
    public void EscMemoryOperand_ShouldReadWordAndChargeEffectiveAddressAndAlignmentCycles(ushort address, int expectedCycles)
    {
        var (cpu, bus) = Create([0xD8, 0x06, (byte)address, (byte)(address >> 8)]);
        bus.Write(address, 0x34);
        bus.Write(unchecked((ushort)(address + 1)), 0x12);
        var reads = new List<uint>();
        bus.OnRead = reads.Add;

        cpu.Step();

        cpu.LastStepCycles.Should().Be(expectedCycles);
        reads.Should().Contain((uint)address);
        reads.Should().Contain((uint)unchecked((ushort)(address + 1)));
    }

    [Fact]
    public void Reset_ShouldStartAtFFFF0()
    {
        var (cpu, _) = Create([]);

        cpu.ProgramCounter.Should().Be(0xFFFF0);
        cpu.GetRegister("CS").Should().Be(0xFFFF);
    }

    [Fact]
    public void Setmo_ShouldSetByteOperandToMinusOneAndFlags()
    {
        var (cpu, _) = Create([0xD0, 0xF0]); // SETMO AL
        cpu.SetRegister("AL", 0x12);
        cpu.SetRegister("FLAGS", 0x0010); // Start with AF set; SETMO clears it on P80C86A-2.

        cpu.Step();

        cpu.GetRegister("AL").Should().Be(0xFF);
        var flags = cpu.GetRegister("flags");
        (flags & 0x0080).Should().Be(0x0080); // SF
        (flags & 0x0004).Should().Be(0x0004); // PF
        (flags & 0x0041).Should().Be(0); // ZF, CF
        (flags & 0x0010).Should().Be(0); // AF
        (flags & 0x0800).Should().Be(0); // OF
    }

    [Theory]
    [InlineData(new byte[] { 0xA4 }, 0, 18)] // MOVSB
    [InlineData(new byte[] { 0xF3, 0xA4 }, 1, 26)] // REP MOVSB, one element
    [InlineData(new byte[] { 0xF3, 0xA4 }, 3, 60)] // REP MOVSB, three elements
    [InlineData(new byte[] { 0xA6 }, 0, 22)] // CMPSB
    [InlineData(new byte[] { 0xF3, 0xA6 }, 1, 31)] // REPE CMPSB, one element
    [InlineData(new byte[] { 0xF3, 0xA6 }, 2, 53)] // REPE CMPSB, two elements
    [InlineData(new byte[] { 0xAA }, 0, 11)] // STOSB
    [InlineData(new byte[] { 0xF3, 0xAA }, 1, 19)] // REP STOSB, one element
    [InlineData(new byte[] { 0xAC }, 0, 12)] // LODSB
    [InlineData(new byte[] { 0xF3, 0xAC }, 1, 22)] // REP LODSB, one element
    public void StringInstructions_ShouldUseIntel8086CycleCounts(byte[] code, ushort cx, int expectedCycles)
    {
        var (cpu, bus) = Create(code);
        cpu.SetRegister("CX", cx);
        bus.Write(0x10000, 0x55);
        bus.Write(0x20000, 0x55);

        cpu.Step().Cycles.Should().Be(expectedCycles);
    }

    [Fact]
    public void CmpMemoryRegister_ShouldChargeNinePlusEffectiveAddressCycles()
    {
        var (cpu, bus) = Create([0x38, 0x07]); // CMP byte [BX],AL
        cpu.SetRegister("BX", 0);
        bus.Write(0, 0x10);

        cpu.Step().Cycles.Should().Be(14); // 9 + EA([BX]) = 9 + 5
    }

    [Fact]
    public void CmpImmediateMemory_ShouldChargeTenPlusEffectiveAddressCycles()
    {
        var (cpu, bus) = Create([0x80, 0x3F, 0x00]); // CMP byte [BX],0
        cpu.SetRegister("BX", 0);
        bus.Write(0, 0x10);

        cpu.Step().Cycles.Should().Be(15); // 10 + EA([BX]) = 10 + 5
    }

    [Theory]
    [InlineData(0xF6, 0xE1, 0x27)] // MUL byte
    [InlineData(0xF6, 0xE9, 0x2F)] // IMUL byte
    [InlineData(0xF6, 0xF1, 0x37)] // DIV byte
    [InlineData(0xF6, 0xF9, 0x3F)] // IDIV byte
    [InlineData(0xF7, 0xE3, 0x27)] // MUL word
    [InlineData(0xF7, 0xEB, 0x2F)] // IMUL word
    [InlineData(0xF7, 0xF3, 0x37)] // DIV word
    [InlineData(0xF7, 0xFB, 0x3F)] // IDIV word
    public void MultiplyAndDivide_ShouldChargeMemoryOperandPremium(byte opcode, byte registerModRm, byte memoryModRm)
    {
        var (registerCpu, _) = Create([opcode, registerModRm]);
        registerCpu.SetRegister("AX", 2);
        registerCpu.SetRegister("DX", 0);
        registerCpu.SetRegister("BX", 1);
        registerCpu.SetRegister("CL", 1);

        var (memoryCpu, memoryBus) = Create([opcode, memoryModRm]);
        memoryCpu.SetRegister("AX", 2);
        memoryCpu.SetRegister("DX", 0);
        memoryCpu.SetRegister("BX", 0x0100);
        memoryCpu.SetRegister("CL", 1);
        memoryBus.Write(0x0100, 1);
        memoryBus.Write(0x0101, 0);

        var registerCycles = registerCpu.Step().Cycles;
        var memoryCycles = memoryCpu.Step().Cycles;

        memoryCycles.Should().Be(registerCycles + 11); // +6 memory premium + 5 EA for [BX]
    }

    [Theory]
    [InlineData(0xE3, 0, false, 18)] // JCXZ taken
    [InlineData(0xE3, 1, false, 6)] // JCXZ not taken
    [InlineData(0xE2, 2, false, 17)] // LOOP taken
    [InlineData(0xE2, 1, false, 5)] // LOOP not taken
    [InlineData(0xE1, 2, true, 18)] // LOOPE taken
    [InlineData(0xE1, 2, false, 6)] // LOOPE not taken
    [InlineData(0xE0, 2, false, 19)] // LOOPNE taken
    [InlineData(0xE0, 2, true, 5)] // LOOPNE not taken
    public void LoopInstructions_ShouldUseIntel8086TakenAndNotTakenCounts(byte opcode, ushort cx, bool zf, int expectedCycles)
    {
        var (cpu, _) = Create([opcode, 0]);
        cpu.SetRegister("CX", cx);
        cpu.SetRegister("FLAGS", zf ? 0x0040 : 0);

        cpu.Step().Cycles.Should().Be(expectedCycles);
    }

    [Fact]
    public void Setmoc_ShouldLeaveOperandAndFlagsUnchangedWhenClIsZero()
    {
        var (cpu, _) = Create([0xD2, 0xF0]); // SETMOC AL,CL
        cpu.SetRegister("AL", 0x12);
        cpu.SetRegister("flags", 0x0CD5);
        var flagsBefore = cpu.GetRegister("flags");

        cpu.Step();

        cpu.GetRegister("AL").Should().Be(0x12);
        cpu.GetRegister("flags").Should().Be(flagsBefore);
    }

    [Fact]
    public void Setmoc_ShouldSetWordOperandToMinusOneWhenClIsNonzero()
    {
        var (cpu, _) = Create([0xD3, 0xF0]); // SETMOC AX,CX
        cpu.SetRegister("AX", 0x1234);
        cpu.SetRegister("CL", 2);
        cpu.SetRegister("FLAGS", 0x0010); // Start with AF set; SETMOC clears it on P80C86A-2.

        cpu.Step();

        cpu.GetRegister("AX").Should().Be(0xFFFF);
        (cpu.GetRegister("FLAGS") & 0x0010).Should().Be(0); // AF
    }

    [Theory]
    [InlineData(0x0002, 0x00)]
    [InlineData(0x0003, 0xFF)]
    public void Salc_ShouldSetAlFromCarryWithoutChangingFlags(ushort initialFlags, byte expectedAl)
    {
        var (cpu, _) = Create([0xD6]);
        cpu.SetRegister("AL", 0x55);
        cpu.SetRegister("FLAGS", initialFlags);
        var flagsBefore = cpu.GetRegister("FLAGS");

        cpu.Step();

        cpu.GetRegister("AL").Should().Be(expectedAl);
        cpu.GetRegister("FLAGS").Should().Be(flagsBefore);
    }

    [Fact]
    public void Opcode82_ShouldAliasOpcode80ForAluImmediate()
    {
        var (cpu, _) = Create([0x82, 0xC8, 0x01]); // undocumented alias: OR AL,1
        cpu.SetRegister("AL", 0x02);

        cpu.Step();

        cpu.GetRegister("AL").Should().Be(0x03);
    }

    [Fact]
    public void Group3Reg1_ShouldAliasTestWithoutChangingOperand()
    {
        var (cpu, _) = Create([0xF6, 0xC8, 0xF0]); // undocumented alias: TEST AL,0xF0
        cpu.SetRegister("AL", 0x0F);

        cpu.Step();

        cpu.GetRegister("AL").Should().Be(0x0F);
        (cpu.GetRegister("FLAGS") & 0x0040).Should().Be(0x0040); // ZF
        (cpu.GetRegister("FLAGS") & 0x0801).Should().Be(0); // OF, CF
    }

    [Fact]
    public void Jcc60_ShouldAliasJo()
    {
        var (cpu, _) = Create([0x60, 0x02]); // undocumented alias: JO +2
        cpu.SetRegister("FLAGS", 0x0802);

        cpu.Step();

        cpu.GetRegister("IP").Should().Be(4);
    }

    [Fact]
    public void Group5Reg7_ShouldAliasPushRm()
    {
        var (cpu, bus) = Create([0xFF, 0xF8]); // undocumented alias: PUSH AX
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        cpu.SetRegister("AX", 0x1234);

        cpu.Step();

        cpu.GetRegister("SP").Should().Be(0x00FE);
        bus.Read(0x00FE).Should().Be(0x34);
        bus.Read(0x00FF).Should().Be(0x12);
    }

    [Fact]
    public void RetC0_ShouldAliasRetWithImmediateStackAdjustment()
    {
        var (cpu, bus) = Create([0xC0, 0x02, 0x00]); // undocumented alias: RET 2
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        bus.Write(0x0100, 0x34);
        bus.Write(0x0101, 0x12);

        cpu.Step();

        cpu.GetRegister("IP").Should().Be(0x1234);
        cpu.GetRegister("SP").Should().Be(0x0104);
    }

    [Fact]
    public void RetfC8_ShouldAliasFarRetWithImmediateStackAdjustment()
    {
        var (cpu, bus) = Create([0xC8, 0x02, 0x00]); // undocumented alias: RETF 2
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        bus.Write(0x0100, 0x34);
        bus.Write(0x0101, 0x12);
        bus.Write(0x0102, 0x78);
        bus.Write(0x0103, 0x56);

        cpu.Step();

        cpu.GetRegister("IP").Should().Be(0x1234);
        cpu.GetRegister("CS").Should().Be(0x5678);
        cpu.GetRegister("SP").Should().Be(0x0106);
    }

    [Fact]
    public void ProgramCounter_ShouldUsePhysicalAddressForSegmentedCode()
    {
        var (cpu, _) = Create([]);
        cpu.SetRegister("CS", 0x1234);
        cpu.SetRegister("IP", 0x5678);

        cpu.ProgramCounter.Should().Be(0x179B8);
        cpu.GetRegister("PC").Should().Be(0x179B8);
    }

    [Fact]
    public void SetProgramCounter_ShouldSetCanonicalSegmentAndOffset()
    {
        var (cpu, _) = Create([]);

        cpu.SetRegister("PC", 0xABCDE);

        cpu.ProgramCounter.Should().Be(0xABCDE);
        cpu.GetRegister("CS").Should().Be(0xABCD);
        cpu.GetRegister("IP").Should().Be(0x000E);
    }

    [Fact]
    public void MovSegment_ShouldUpdateEffectiveAddress()
    {
        var (cpu, bus) = Create([0xB8, 0x00, 0x10, 0x8E, 0xD8, 0xA0, 0x34, 0x12]);
        bus.Write(0x11234, 0xA5);

        cpu.Step();
        cpu.Step();
        cpu.Step();

        cpu.GetRegister("DS").Should().Be(0x1000);
        cpu.GetRegister("AL").Should().Be(0xA5);
    }

    [Fact]
    public void Div8_ShouldRaiseInterrupt0_OnZeroDivisor()
    {
        var (cpu, bus) = Create([0xF6, 0xF3]);
        bus.Write(0, 0x00);
        bus.Write(1, 0x01);
        bus.Write(2, 0x00);
        bus.Write(3, 0x00);
        cpu.SetRegister("BX", 0);
        cpu.SetRegister("AX", 0x1234);

        cpu.Step();

        cpu.GetRegister("IP").Should().Be(0x0100);
        cpu.GetRegister("CS").Should().Be(0);
    }

    [Fact]
    public void Div8_ShouldRaiseInterrupt0_WhenQuotientExceedsByteRange()
    {
        var (cpu, bus) = Create([0xF6, 0xF3]); // DIV BL
        bus.Write(0, 0x00);
        bus.Write(1, 0x01);
        bus.Write(2, 0x00);
        bus.Write(3, 0x00);
        cpu.SetRegister("BX", 1);
        cpu.SetRegister("AX", 0x1234);

        cpu.Step();

        cpu.GetRegister("IP").Should().Be(0x0100);
        cpu.GetRegister("CS").Should().Be(0);
    }

    [Fact]
    public void Aam_ShouldRaiseDivideErrorAndPushAddressAfterImmediate_WhenBaseIsZero()
    {
        var (cpu, bus) = Create([0xD4, 0x00]);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        bus.Write(0x00, 0x00);
        bus.Write(0x01, 0x02);
        bus.Write(0x02, 0x00);
        bus.Write(0x03, 0x01);

        cpu.Step();

        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("CS").Should().Be(0x0100);
        bus.Read(0x00FA).Should().Be(0x02);
        bus.Read(0x00FB).Should().Be(0x00);
    }

    [Fact]
    public void Idiv16_ShouldRaiseInterrupt0_InsteadOfHostOverflow_ForMinIntDividedByNegativeOne()
    {
        var (cpu, bus) = Create([0xF7, 0xFB]); // IDIV BX
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        cpu.SetRegister("DX", 0x8000);
        cpu.SetRegister("AX", 0x0000);
        cpu.SetRegister("BX", 0xFFFF);
        bus.Write(0x00, 0x00);
        bus.Write(0x01, 0x02);
        bus.Write(0x02, 0x00);
        bus.Write(0x03, 0x01);

        cpu.Step();

        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("CS").Should().Be(0x0100);
    }

    [Fact]
    public void Into_ShouldUseFourCycles_WhenOverflowIsClear()
    {
        var (cpu, _) = Create([0xCE]);

        cpu.Step().Cycles.Should().Be(4);
        cpu.GetRegister("IP").Should().Be(1);
    }

    [Fact]
    public void Into_ShouldServiceVectorFourInFiftyThreeCycles_WhenOverflowIsSet()
    {
        var (cpu, bus) = Create([0xCE]);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        cpu.SetRegister("FLAGS", 0x0802);
        bus.Write(0x10, 0x00);
        bus.Write(0x11, 0x02);
        bus.Write(0x12, 0x00);
        bus.Write(0x13, 0x01);

        cpu.Step().Cycles.Should().Be(53);
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("CS").Should().Be(0x0100);
    }

    [Fact]
    public void RepMovsb_ShouldCopyCx()
    {
        var (cpu, bus) = Create([0xF3, 0xA4]);
        cpu.SetRegister("DS", 0x1000);
        cpu.SetRegister("ES", 0x2000);
        cpu.SetRegister("SI", 0x0010);
        cpu.SetRegister("DI", 0x0020);
        cpu.SetRegister("CX", 3);
        bus.Write(0x10010, 0x11);
        bus.Write(0x10011, 0x22);
        bus.Write(0x10012, 0x33);

        cpu.Step();

        bus.Read(0x20020).Should().Be(0x11);
        bus.Read(0x20021).Should().Be(0x22);
        bus.Read(0x20022).Should().Be(0x33);
        cpu.GetRegister("CX").Should().Be(0);
    }

    [Fact]
    public void RepMovsb_ShouldChargeSetupCycles_WhenCxIsZero()
    {
        var (cpu, bus) = Create([0xF3, 0xA4]);
        cpu.SetRegister("DS", 0x1000);
        cpu.SetRegister("ES", 0x2000);
        cpu.SetRegister("SI", 0x0010);
        cpu.SetRegister("DI", 0x0020);
        cpu.SetRegister("CX", 0);
        bus.Write(0x10010, 0x11);

        cpu.Step().Cycles.Should().Be(9);

        cpu.GetRegister("CX").Should().Be(0);
        cpu.GetRegister("SI").Should().Be(0x0010);
        cpu.GetRegister("DI").Should().Be(0x0020);
        bus.Read(0x20020).Should().Be(0);
    }

    [Fact]
    public void RepMovsb_ShouldAcceptInterruptBetweenElements_AndResumeAtLastPrefix()
    {
        var (cpu, bus) = Create([0xF3, 0xA4]);
        cpu.SetRegister("DS", 0x1000);
        cpu.SetRegister("ES", 0x2000);
        cpu.SetRegister("SI", 0x0010);
        cpu.SetRegister("DI", 0x0020);
        cpu.SetRegister("CX", 2);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        cpu.SetRegister("FLAGS", 0x0202);
        bus.Write(0x10010, 0xA5);
        bus.Write(0x10011, 0x5A);
        bus.Write(0x80, 0x00);
        bus.Write(0x81, 0x02);
        bus.Write(0x82, 0x00);
        bus.Write(0x83, 0x01);
        bus.Write(0x01200, 0xCF); // IRET at 0100:0200
        bus.OnRead = address =>
        {
            if (address == 0x10010)
            {
                bus.OnRead = null;
                cpu.RaiseInterrupt(0x20);
            }
        };

        cpu.Step();

        cpu.GetRegister("CX").Should().Be(1);
        cpu.GetRegister("SI").Should().Be(0x0011);
        cpu.GetRegister("DI").Should().Be(0x0021);
        cpu.GetRegister("IP").Should().Be(0);
        bus.Read(0x20020).Should().Be(0xA5);
        bus.Read(0x20021).Should().Be(0);

        cpu.Step();

        cpu.GetRegister("IP").Should().Be(0x0200);
        bus.Read(0x00FA).Should().Be(0x00);
        bus.Read(0x00FB).Should().Be(0x00);
        cpu.GetRegister("CX").Should().Be(1);

        cpu.Step();

        cpu.GetRegister("IP").Should().Be(0);
        cpu.GetRegister("CS").Should().Be(0xFFFF);
        cpu.GetRegister("SP").Should().Be(0x0100);

        cpu.Step();

        cpu.GetRegister("CX").Should().Be(0);
        cpu.GetRegister("SI").Should().Be(0x0012);
        cpu.GetRegister("DI").Should().Be(0x0022);
        bus.Read(0x20021).Should().Be(0x5A);
    }

    [Fact]
    public void RepMovsb_ShouldSingleStepBetweenElements_WhenTrapFlagIsSet()
    {
        var (cpu, bus) = Create([0xF3, 0xA4]);
        cpu.SetRegister("DS", 0x1000);
        cpu.SetRegister("ES", 0x2000);
        cpu.SetRegister("SI", 0x0010);
        cpu.SetRegister("DI", 0x0020);
        cpu.SetRegister("CX", 2);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        cpu.SetRegister("FLAGS", 0x0102); // TF
        bus.Write(0x10010, 0xA5);
        bus.Write(0x10011, 0x5A);
        bus.Write(0x04, 0x00);
        bus.Write(0x05, 0x02);
        bus.Write(0x06, 0x00);
        bus.Write(0x07, 0x01);
        bus.Write(0x01200, 0xCF); // IRET at 0100:0200

        cpu.Step();

        cpu.GetRegister("CX").Should().Be(1);
        cpu.GetRegister("IP").Should().Be(0);

        cpu.Step(); // type 1 trap
        cpu.GetRegister("IP").Should().Be(0x0200);
        bus.Read(0x00FA).Should().Be(0x00);
        bus.Read(0x00FB).Should().Be(0x00);

        cpu.Step(); // IRET
        cpu.GetRegister("IP").Should().Be(0);
        cpu.GetRegister("CS").Should().Be(0xFFFF);

        cpu.Step(); // final REP element
        cpu.GetRegister("CX").Should().Be(0);
        cpu.GetRegister("IP").Should().Be(2);
        bus.Read(0x20021).Should().Be(0x5A);
    }

    [Fact]
    public void MaskableInterrupt_ShouldPrecedePendingSingleStep_ButTrapBeforeHandlerInstruction()
    {
        var (cpu, bus) = Create([0x90]);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        cpu.SetRegister("FLAGS", 0x0302); // IF and TF
        bus.Write(0x04, 0x00);
        bus.Write(0x05, 0x02); // type 1 -> 0000:0200
        bus.Write(0x06, 0x00);
        bus.Write(0x07, 0x00);
        bus.Write(0x80, 0x00);
        bus.Write(0x81, 0x03); // IRQ vector 20h -> 0000:0300
        bus.Write(0x82, 0x00);
        bus.Write(0x83, 0x00);

        cpu.Step(); // NOP leaves the single-step trap pending.
        cpu.RaiseInterrupt(0x20);

        cpu.Step(); // INTR has priority over the pending single-step trap.
        cpu.GetRegister("IP").Should().Be(0x0300);
        cpu.Step(); // Single-step is recognized before the first INTR handler instruction.
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("SP").Should().Be(0x00F4);
        bus.Read(0x00F4).Should().Be(0x00); // return IP low byte for handler entry
        bus.Read(0x00F5).Should().Be(0x03);
    }

    [Fact]
    public void Popf_ShouldBeginSingleSteppingAfterFollowingInstruction_WhenItSetsTrapFlag()
    {
        var (cpu, bus) = Create([0x9D, 0x90, 0x90]); // POPF; NOP; NOP
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        bus.Write(0x0100, 0x02);
        bus.Write(0x0101, 0x01); // POPF restores TF
        bus.Write(0x04, 0x00);
        bus.Write(0x05, 0x02); // type 1 -> 0000:0200
        bus.Write(0x06, 0x00);
        bus.Write(0x07, 0x00);

        cpu.Step(); // POPF must not trap immediately.
        cpu.GetRegister("IP").Should().Be(1);
        cpu.Step(); // The instruction following POPF executes first.
        cpu.GetRegister("IP").Should().Be(2);
        cpu.Step(); // Then type 1 is serviced with the post-NOP return address.
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("SP").Should().Be(0x00FC);
        bus.Read(0x00FC).Should().Be(0x02);
    }

    [Fact]
    public void Iret_ShouldBeginSingleSteppingAfterFollowingInstruction_WhenItRestoresTrapFlag()
    {
        var (cpu, bus) = Create([0xCF]); // IRET
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        bus.Write(0x0100, 0x10); // return IP = 0010h
        bus.Write(0x0101, 0x00);
        bus.Write(0x0102, 0x00); // return CS = 0000h
        bus.Write(0x0103, 0x00);
        bus.Write(0x0104, 0x02); // restored FLAGS has fixed bit 1
        bus.Write(0x0105, 0x01); // and TF
        bus.Write(0x04, 0x00);
        bus.Write(0x05, 0x02); // type 1 -> 0000:0200
        bus.Write(0x06, 0x00);
        bus.Write(0x07, 0x00);
        bus.Write(0x00010, 0x90); // instruction after IRET

        cpu.Step(); // IRET restores TF but does not trap immediately.
        cpu.GetRegister("IP").Should().Be(0x0010);
        cpu.Step(); // First instruction at the restored address executes.
        cpu.GetRegister("IP").Should().Be(0x0011);
        cpu.Step();
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("SP").Should().Be(0x0100);
        bus.Read(0x0100).Should().Be(0x11);
    }

    [Fact]
    public void MovSs_ShouldDeferSingleStepTrapUntilAfterFollowingInstruction()
    {
        var (cpu, bus) = Create([0x8E, 0xD0, 0x90, 0x90]); // MOV SS,AX; NOP; NOP
        cpu.SetRegister("AX", 0);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        cpu.SetRegister("FLAGS", 0x0102); // TF
        bus.Write(0x04, 0x00);
        bus.Write(0x05, 0x02); // type 1 -> 0000:0200
        bus.Write(0x06, 0x00);
        bus.Write(0x07, 0x00);

        cpu.Step(); // MOV SS does not trigger type 1 immediately.
        cpu.GetRegister("IP").Should().Be(2);
        cpu.Step(); // Execute the instruction following MOV SS.
        cpu.GetRegister("IP").Should().Be(3);
        cpu.Step();
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("SP").Should().Be(0x00FA);
        bus.Read(0x00FA).Should().Be(0x03);
    }

    [Fact]
    public void PopSs_ShouldDeferSingleStepTrapUntilAfterFollowingInstruction()
    {
        var (cpu, bus) = Create([0x17, 0x90, 0x90]); // POP SS; NOP; NOP
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        cpu.SetRegister("FLAGS", 0x0102); // TF
        bus.Write(0x0100, 0x00);
        bus.Write(0x0101, 0x00);
        bus.Write(0x04, 0x00);
        bus.Write(0x05, 0x02); // type 1 -> 0000:0200
        bus.Write(0x06, 0x00);
        bus.Write(0x07, 0x00);

        cpu.Step(); // POP SS does not trigger type 1 immediately.
        cpu.GetRegister("IP").Should().Be(1);
        cpu.GetRegister("SP").Should().Be(0x0102);
        cpu.Step(); // Execute the instruction following POP SS.
        cpu.GetRegister("IP").Should().Be(2);
        cpu.Step();
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("SP").Should().Be(0x00FC);
        bus.Read(0x00FC).Should().Be(0x02);
    }

    [Fact]
    public void PrefixLockAndSegment_ShouldApplyToFollowingInstruction()
    {
        var (cpu, bus) = Create([0xF0, 0x26, 0xA0, 0x00, 0x01]);
        cpu.SetRegister("DS", 0x1000);
        cpu.SetRegister("ES", 0x2000);
        bus.Write(0x10000, 0x11);
        bus.Write(0x20100, 0x77);

        cpu.Step();

        cpu.GetRegister("AL").Should().Be(0x77);
        cpu.GetRegister("IP").Should().Be(5);
    }

    [Fact]
    public void Interrupt_ShouldPushFlagsCsIp()
    {
        var (cpu, bus) = Create([0xCD, 0x21]);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        cpu.SetRegister("FLAGS", 0x0202);
        bus.Write(0x84, 0x00);
        bus.Write(0x85, 0x02);
        bus.Write(0x86, 0x00);
        bus.Write(0x87, 0x01);

        cpu.Step();

        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("CS").Should().Be(0x0100);
        bus.Read(0x00FA).Should().Be(0x02);
        bus.Read(0x00FB).Should().Be(0x00);
        bus.Read(0x00FC).Should().Be(0xFF);
        bus.Read(0x00FD).Should().Be(0xFF);
        bus.Read(0x00FE).Should().Be(0x02);
        bus.Read(0x00FF).Should().Be(0xF2);
    }

    [Fact]
    public void InterruptService_ShouldConsumePositiveCycles()
    {
        var (cpu, bus) = Create([0x90]);
        cpu.SetRegister("FLAGS", 0x0202);
        bus.Write(0x20, 0x00);
        bus.Write(0x21, 0x02);
        cpu.RaiseInterrupt(8);

        var step = cpu.Step();

        step.Cycles.Should().BeGreaterThan(0);
        cpu.TotalCycles.Should().Be(step.Cycles);
        cpu.GetRegister("IP").Should().Be(0x0200);
    }

    [Theory]
    [InlineData(0x0100, 50)]
    [InlineData(0x0101, 62)]
    public void Nmi_ShouldChargeOddStackWordTransfers(int stackPointer, int expectedCycles)
    {
        var (cpu, bus) = Create([0x90]);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", stackPointer);
        bus.Write(0x08, 0x00);
        bus.Write(0x09, 0x02);
        bus.Write(0x0A, 0x00);
        bus.Write(0x0B, 0x01);
        cpu.RaiseNmi();

        var step = cpu.Step();

        step.Cycles.Should().Be(expectedCycles);
        cpu.TotalCycles.Should().Be(expectedCycles);
    }

    [Fact]
    public void Nmi_ShouldTakePriorityOverPendingMaskableInterrupt()
    {
        var (cpu, bus) = Create([0x90]);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x0100);
        cpu.SetRegister("FLAGS", 0x0202);
        bus.Write(0x08, 0x00);
        bus.Write(0x09, 0x02);
        bus.Write(0x0A, 0x00);
        bus.Write(0x0B, 0x01);
        bus.Write(0x80, 0x00);
        bus.Write(0x81, 0x03);
        bus.Write(0x82, 0x00);
        bus.Write(0x83, 0x02);
        bus.Write(0x01200, 0xCF); // IRET at 0100:0200
        cpu.RaiseInterrupt(0x20);
        cpu.RaiseNmi();

        cpu.Step();

        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("CS").Should().Be(0x0100);

        cpu.Step(); // IRET restores IF

        cpu.GetRegister("IP").Should().Be(0);
        cpu.GetRegister("CS").Should().Be(0xFFFF);

        cpu.Step();

        cpu.GetRegister("IP").Should().Be(0x0300);
        cpu.GetRegister("CS").Should().Be(0x0200);
    }

    [Fact]
    public void Sti_ShouldAllowOneFollowingInstructionBeforeMaskableInterrupt()
    {
        var (cpu, bus) = Create([0xFB, 0x90, 0x90]);
        bus.Write(0x80, 0x00);
        bus.Write(0x81, 0x02);
        bus.Write(0x82, 0x00);
        bus.Write(0x83, 0x01);
        cpu.RaiseInterrupt(0x20);

        cpu.Step().Cycles.Should().BeGreaterThan(0);
        cpu.GetRegister("IP").Should().Be(1);
        var restoredCpu = new Cpu8086(bus, new NullPortBus());
        restoredCpu.Restore(cpu.Capture());
        cpu = restoredCpu;
        cpu.Step().Cycles.Should().BeGreaterThan(0);
        cpu.GetRegister("IP").Should().Be(2);
        cpu.Step().Cycles.Should().BeGreaterThan(0);
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("CS").Should().Be(0x0100);
    }

    [Fact]
    public void CanAcceptMaskableInterrupt_ShouldRespectInterruptShadowAndPendingHigherPriorityEvents()
    {
        var (cpu, _) = Create([0xFB, 0x90]);
        cpu.SetRegister("FLAGS", 0x0202);

        cpu.CanAcceptMaskableInterrupt.Should().BeTrue();
        cpu.Step(); // STI arms the one-instruction shadow.
        cpu.CanAcceptMaskableInterrupt.Should().BeFalse();
        cpu.Step();
        cpu.CanAcceptMaskableInterrupt.Should().BeTrue();

        cpu.RaiseNmi();
        cpu.CanAcceptMaskableInterrupt.Should().BeFalse();
    }

    [Fact]
    public void MovSs_ShouldAllowOneFollowingInstructionBeforeMaskableInterrupt()
    {
        var (cpu, bus) = Create([0xB8, 0x00, 0x10, 0x8E, 0xD0, 0x90, 0x90]);
        cpu.SetRegister("FLAGS", 0x0202);
        bus.Write(0x80, 0x00);
        bus.Write(0x81, 0x02);
        bus.Write(0x82, 0x00);
        bus.Write(0x83, 0x01);

        cpu.Step(); // MOV AX,1000h
        cpu.Step(); // MOV SS,AX
        cpu.RaiseInterrupt(0x20);

        cpu.Step();
        cpu.GetRegister("IP").Should().Be(6);
        cpu.Step();
        cpu.GetRegister("IP").Should().Be(0x0200);
    }

    [Fact]
    public void PopSs_ShouldAllowOneFollowingInstructionBeforeMaskableInterrupt()
    {
        var (cpu, bus) = Create([0x17, 0x90, 0x90]);
        cpu.SetRegister("FLAGS", 0x0202);
        cpu.SetRegister("SP", 0x0100);
        bus.Write(0x0100, 0x00);
        bus.Write(0x0101, 0x10);
        bus.Write(0x80, 0x00);
        bus.Write(0x81, 0x02);
        bus.Write(0x82, 0x00);
        bus.Write(0x83, 0x01);

        cpu.Step(); // POP SS
        cpu.RaiseInterrupt(0x20);

        cpu.Step();
        cpu.GetRegister("IP").Should().Be(2);
        cpu.Step();
        cpu.GetRegister("IP").Should().Be(0x0200);
    }

    [Fact]
    public void Wraparound_ShouldMask20Bit()
    {
        var (cpu, bus) = Create([0xA0, 0x10, 0x00]);
        cpu.SetRegister("DS", 0xFFFF);
        bus.Write(0x00000, 0x5A);

        cpu.Step();

        cpu.GetRegister("AL").Should().Be(0x5A);
    }

    private static (Cpu8086 Cpu, TestBus Bus) Create(byte[] program)
    {
        var bus = new TestBus();
        var start = 0xFFFF0;
        for (var index = 0; index < program.Length; index++)
            bus.Write((uint)(start + index), program[index]);
        return (new Cpu8086(bus, new NullPortBus()), bus);
    }

    private sealed class TestBus : IBus
    {
        private readonly byte[] _memory = new byte[0x100000];
        public Action<uint>? OnRead { get; set; }
        public byte Read(uint address)
        {
            OnRead?.Invoke(address);
            return address < _memory.Length ? _memory[address] : (byte)0xFF;
        }
        public void Write(uint address, byte value)
        {
            if (address < _memory.Length) _memory[address] = value;
        }
    }

    private sealed class NullPortBus : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
