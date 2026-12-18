using FluentAssertions;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Runtime.Debugging;

namespace WpfApp4.Emu.Tests.Cpu.Mos6502;

public sealed class CycleSteppedTests
{
    private static readonly byte[] OfficialOpcodes = """
        00 01 05 06 08 09 0A 0D 0E
        10 11 15 16 18 19 1D 1E
        20 21 24 25 26 28 29 2A 2C 2D 2E
        30 31 35 36 38 39 3D 3E
        40 41 45 46 48 49 4A 4C 4D 4E
        50 51 55 56 58 59 5D 5E
        60 61 65 66 68 69 6A 6C 6D 6E
        70 71 75 76 78 79 7D 7E
        81 84 85 86 88 8A 8C 8D 8E
        90 91 94 95 96 98 99 9A 9D
        A0 A1 A2 A4 A5 A6 A8 A9 AA AC AD AE
        B0 B1 B4 B5 B6 B8 B9 BA BC BD BE
        C0 C1 C4 C5 C6 C8 C9 CA CC CD CE
        D0 D1 D5 D6 D8 D9 DD DE
        E0 E1 E4 E5 E6 E8 E9 EA EC ED EE
        F0 F1 F5 F6 F8 F9 FD FE
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        .Select(value => Convert.ToByte(value, 16)).ToArray();

    [Fact]
    public void Tick_ShouldWrapProgramCounter_WhenOpcodeFetchStartsAtFFFF()
    {
        var bus = CreateBus(0xEA);
        bus.Poke(0xFFFF, 0xEA);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("PC", 0xFFFF);

        cpu.Tick();

        cpu.ProgramCounter.Should().Be(0);
    }

    [Theory]
    [InlineData(0x02)]
    [InlineData(0x12)]
    [InlineData(0x22)]
    [InlineData(0x32)]
    [InlineData(0x42)]
    [InlineData(0x52)]
    [InlineData(0x62)]
    [InlineData(0x72)]
    [InlineData(0x92)]
    [InlineData(0xB2)]
    [InlineData(0xD2)]
    [InlineData(0xF2)]
    public void Kil_ShouldIgnoreInterruptsUntilReset(byte opcode)
    {
        var bus = CreateBus(opcode);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("PC", 0x0200);
        bus.ClearAccesses();

        for (var cycle = 0; cycle < 20 && !cpu.Halted; cycle++)
            cpu.Tick();

        cpu.Halted.Should().BeTrue();
        var jammedPc = cpu.ProgramCounter;
        bus.ClearAccesses();
        cpu.SetIrq(true);
        cpu.RaiseNmi();

        for (var cycle = 0; cycle < 3; cycle++)
            cpu.Tick();

        cpu.Halted.Should().BeTrue();
        cpu.ProgramCounter.Should().Be(jammedPc);
        bus.Accesses.Should().OnlyContain(access => access.Address == jammedPc && !access.IsWrite);

        bus.Poke(0xFFFC, 0x00);
        bus.Poke(0xFFFD, 0x03);
        bus.Poke(0x0300, 0xEA);
        cpu.Reset();

        cpu.Halted.Should().BeFalse();
        cpu.ProgramCounter.Should().Be(0x0300);
        bus.ClearAccesses();
        cpu.Tick().Address.Should().Be(0x0300);
    }

    [Fact]
    public void Tick_ShouldPerformDummyRead_OnIndexedPageCross()
    {
        var bus = new RecordingBus();
        bus.Poke(0xFFFC, 0x00);
        bus.Poke(0xFFFD, 0x02);
        bus.Poke(0x0200, 0xBD); // LDA $20FF,X
        bus.Poke(0x0201, 0xFF);
        bus.Poke(0x0202, 0x20);
        bus.Poke(0x2000, 0x55);
        bus.Poke(0x2100, 0xA5);
        var cpu = new Cpu6502(bus);
        bus.ClearAccesses();
        cpu.SetRegister("X", 1);

        var cycles = Enumerable.Range(0, 5).Select(_ => cpu.Tick()).ToArray();

        cycles.Should().Equal(
            new BusCycle(0x0200, 0xBD, false),
            new BusCycle(0x0201, 0xFF, false),
            new BusCycle(0x0202, 0x20, false),
            new BusCycle(0x2000, 0x55, false),
            new BusCycle(0x2100, 0xA5, false));
        cpu.GetRegister("A").Should().Be(0xA5);
        cpu.InstructionBoundary.Should().BeTrue();
    }

    [Fact]
    public void AbsoluteXRead_ShouldUseWrongPageDummyAddressForEveryCrossingLowByte()
    {
        for (var low = 0; low <= byte.MaxValue; low++)
        {
            var bus = new RecordingBus();
            bus.Poke(0xFFFC, 0x00);
            bus.Poke(0xFFFD, 0x02);
            bus.Poke(0x0200, 0xBD); // LDA $20LL,X
            bus.Poke(0x0201, (byte)low);
            bus.Poke(0x0202, 0x20);
            bus.Poke(0x2000, 0x55);
            bus.Poke(0x2100, 0xA5);
            var cpu = new Cpu6502(bus);
            bus.ClearAccesses();
            cpu.SetRegister("X", low == 0 ? (byte)0 : (byte)(0x100 - low));

            var cycleCount = low == 0 ? 4 : 5;
            var cycles = Enumerable.Range(0, cycleCount).Select(_ => cpu.Tick()).ToArray();
            var expectedValue = low == 0 ? (byte)0x55 : (byte)0xA5;
            var expectedCycles = new List<BusCycle>
            {
                new(0x0200, 0xBD, false),
                new(0x0201, (byte)low, false),
                new(0x0202, 0x20, false)
            };
            if (low != 0) expectedCycles.Add(new BusCycle(0x2000, 0x55, false));
            expectedCycles.Add(new BusCycle(low == 0 ? (ushort)0x2000 : (ushort)0x2100, expectedValue, false));

            cycles.Should().Equal(expectedCycles);
            cpu.GetRegister("A").Should().Be(expectedValue, $"base low byte ${low:X2}");
            cpu.InstructionBoundary.Should().BeTrue();
        }
    }

    [Fact]
    public void AbsoluteYRead_ShouldUseWrongPageDummyAddressForEveryCrossingLowByte()
    {
        for (var low = 0; low <= byte.MaxValue; low++)
        {
            var bus = new RecordingBus();
            bus.Poke(0xFFFC, 0x00);
            bus.Poke(0xFFFD, 0x02);
            bus.Poke(0x0200, 0xB9); // LDA $20LL,Y
            bus.Poke(0x0201, (byte)low);
            bus.Poke(0x0202, 0x20);
            bus.Poke(0x2000, 0x55);
            bus.Poke(0x2100, 0xA5);
            var cpu = new Cpu6502(bus);
            bus.ClearAccesses();
            cpu.SetRegister("Y", low == 0 ? (byte)0 : (byte)(0x100 - low));

            var cycleCount = low == 0 ? 4 : 5;
            var cycles = Enumerable.Range(0, cycleCount).Select(_ => cpu.Tick()).ToArray();
            var expectedValue = low == 0 ? (byte)0x55 : (byte)0xA5;
            var expectedCycles = new List<BusCycle>
            {
                new(0x0200, 0xB9, false),
                new(0x0201, (byte)low, false),
                new(0x0202, 0x20, false)
            };
            if (low != 0) expectedCycles.Add(new BusCycle(0x2000, 0x55, false));
            expectedCycles.Add(new BusCycle(low == 0 ? (ushort)0x2000 : (ushort)0x2100, expectedValue, false));

            cycles.Should().Equal(expectedCycles);
            cpu.GetRegister("A").Should().Be(expectedValue, $"base low byte ${low:X2}");
            cpu.InstructionBoundary.Should().BeTrue();
        }
    }

    [Fact]
    public void IndirectYRead_ShouldUseWrongPageDummyAddressForEveryCrossingLowByte()
    {
        for (var low = 0; low <= byte.MaxValue; low++)
        {
            var bus = new RecordingBus();
            bus.Poke(0xFFFC, 0x00);
            bus.Poke(0xFFFD, 0x02);
            bus.Poke(0x0200, 0xB1); // LDA ($10),Y
            bus.Poke(0x0201, 0x10);
            bus.Poke(0x0010, (byte)low);
            bus.Poke(0x0011, 0x20);
            bus.Poke(0x2000, 0x55);
            bus.Poke(0x2100, 0xA5);
            var cpu = new Cpu6502(bus);
            bus.ClearAccesses();
            cpu.SetRegister("Y", low == 0 ? (byte)0 : (byte)(0x100 - low));

            var cycleCount = low == 0 ? 5 : 6;
            var cycles = Enumerable.Range(0, cycleCount).Select(_ => cpu.Tick()).ToArray();
            var expectedValue = low == 0 ? (byte)0x55 : (byte)0xA5;
            var expectedCycles = new List<BusCycle>
            {
                new(0x0200, 0xB1, false),
                new(0x0201, 0x10, false),
                new(0x0010, (byte)low, false),
                new(0x0011, 0x20, false)
            };
            if (low != 0) expectedCycles.Add(new BusCycle(0x2000, 0x55, false));
            expectedCycles.Add(new BusCycle(low == 0 ? (ushort)0x2000 : (ushort)0x2100, expectedValue, false));

            cycles.Should().Equal(expectedCycles);
            cpu.GetRegister("A").Should().Be(expectedValue, $"base low byte ${low:X2}");
            cpu.InstructionBoundary.Should().BeTrue();
        }
    }

    [Fact]
    public void AbsoluteXStore_ShouldDummyReadWrongPageBeforeWritingForEveryCrossingLowByte()
    {
        for (var low = 0; low <= byte.MaxValue; low++)
        {
            var bus = new RecordingBus();
            bus.Poke(0xFFFC, 0x00);
            bus.Poke(0xFFFD, 0x02);
            bus.Poke(0x0200, 0x9D); // STA $20LL,X
            bus.Poke(0x0201, (byte)low);
            bus.Poke(0x0202, 0x20);
            bus.Poke(0x2000, 0x55);
            var cpu = new Cpu6502(bus);
            bus.ClearAccesses();
            cpu.SetRegister("X", low == 0 ? (byte)0 : (byte)(0x100 - low));
            cpu.SetRegister("A", 0xA5);

            var cycles = Enumerable.Range(0, 5).Select(_ => cpu.Tick()).ToArray();
            var targetAddress = low == 0 ? (ushort)0x2000 : (ushort)0x2100;

            cycles.Should().Equal(
                new BusCycle(0x0200, 0x9D, false),
                new BusCycle(0x0201, (byte)low, false),
                new BusCycle(0x0202, 0x20, false),
                new BusCycle(0x2000, 0x55, false),
                new BusCycle(targetAddress, 0xA5, true));
            bus.Read(targetAddress).Should().Be(0xA5, $"base low byte ${low:X2}");
            cpu.InstructionBoundary.Should().BeTrue();
        }
    }

    [Fact]
    public void IndirectYStore_ShouldDummyReadWrongPageBeforeWritingForEveryCrossingLowByte()
    {
        for (var low = 0; low <= byte.MaxValue; low++)
        {
            var bus = new RecordingBus();
            bus.Poke(0xFFFC, 0x00);
            bus.Poke(0xFFFD, 0x02);
            bus.Poke(0x0200, 0x91); // STA ($10),Y
            bus.Poke(0x0201, 0x10);
            bus.Poke(0x0010, (byte)low);
            bus.Poke(0x0011, 0x20);
            bus.Poke(0x2000, 0x55);
            var cpu = new Cpu6502(bus);
            bus.ClearAccesses();
            cpu.SetRegister("Y", low == 0 ? (byte)0 : (byte)(0x100 - low));
            cpu.SetRegister("A", 0xA5);

            var cycles = Enumerable.Range(0, 6).Select(_ => cpu.Tick()).ToArray();
            var targetAddress = low == 0 ? (ushort)0x2000 : (ushort)0x2100;

            cycles.Should().Equal(
                new BusCycle(0x0200, 0x91, false),
                new BusCycle(0x0201, 0x10, false),
                new BusCycle(0x0010, (byte)low, false),
                new BusCycle(0x0011, 0x20, false),
                new BusCycle(0x2000, 0x55, false),
                new BusCycle(targetAddress, 0xA5, true));
            bus.Read(targetAddress).Should().Be(0xA5, $"base low byte ${low:X2}");
            cpu.InstructionBoundary.Should().BeTrue();
        }
    }

    [Fact]
    public void NmiOnFourthBrkEntryCycle_ShouldStillHijackVectorAndKeepBrkStatusOnStack()
    {
        var bus = CreateBus(0x00);
        bus.Poke(0xFFFA, 0x34);
        bus.Poke(0xFFFB, 0x12);
        bus.Poke(0xFFFE, 0x78);
        bus.Poke(0xFFFF, 0x56);
        var cpu = new Cpu6502(bus);
        bus.ClearAccesses();

        var entryCycles = Enumerable.Range(0, 3).Select(_ => cpu.Tick()).ToArray();
        cpu.RaiseNmi();
        var vectorCycles = Enumerable.Range(0, 4).Select(_ => cpu.Tick()).ToArray().TakeLast(2).ToArray();

        entryCycles.Select(cycle => cycle.Address).Should().Equal(0x0200, 0x0201, 0x01FD);
        vectorCycles.Select(cycle => cycle.Address).Should().Equal(0xFFFA, 0xFFFB);
        cpu.ProgramCounter.Should().Be(0x1234);
        (bus.Peek(0x01FB) & 0x30).Should().Be(0x30);
    }

    [Fact]
    public void NmiOnFourthIrqEntryCycle_ShouldStillHijackVectorAndKeepInterruptStatusOnStack()
    {
        var bus = CreateBus(0xEA);
        bus.Poke(0xFFFA, 0x34);
        bus.Poke(0xFFFB, 0x12);
        bus.Poke(0xFFFE, 0x78);
        bus.Poke(0xFFFF, 0x56);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x20);
        cpu.SetIrq(true);
        bus.ClearAccesses();

        var entryCycles = Enumerable.Range(0, 3).Select(_ => cpu.Tick()).ToArray();
        cpu.RaiseNmi();
        var vectorCycles = Enumerable.Range(0, 4).Select(_ => cpu.Tick()).ToArray().TakeLast(2).ToArray();

        entryCycles.Select(cycle => cycle.Address).Should().Equal(0x0200, 0x0200, 0x01FD);
        vectorCycles.Select(cycle => cycle.Address).Should().Equal(0xFFFA, 0xFFFB);
        cpu.ProgramCounter.Should().Be(0x1234);
        (bus.Peek(0x01FB) & 0x30).Should().Be(0x20);
    }

    [Fact]
    public void NmiAlreadyPendingWhenIrqIsServiced_ShouldSelectNmiVector()
    {
        var bus = CreateBus(0xEA);
        bus.Poke(0xFFFA, 0x34);
        bus.Poke(0xFFFB, 0x12);
        bus.Poke(0xFFFE, 0x78);
        bus.Poke(0xFFFF, 0x56);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x20);
        cpu.SetIrq(true);
        cpu.RaiseNmi();
        bus.ClearAccesses();

        var cycles = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        cycles.Select(cycle => cycle.Address).Should().Equal(
            0x0200, 0x0200, 0x01FD, 0x01FC, 0x01FB, 0xFFFA, 0xFFFB);
        cpu.ProgramCounter.Should().Be(0x1234);
        (bus.Peek(0x01FB) & 0x30).Should().Be(0x20);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void IrqAssertedDuringBrk_ShouldRunAfterBrkHandlerReturns(int elapsedBrkCycles)
    {
        var bus = CreateBus(0x00);
        bus.Poke(0xFFFE, 0x00);
        bus.Poke(0xFFFF, 0x56);
        bus.Poke(0x5600, 0x40); // RTI
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x20);

        var brkCycles = Enumerable.Range(0, elapsedBrkCycles).Select(_ => cpu.Tick()).ToList();
        cpu.SetIrq(true);
        brkCycles.AddRange(Enumerable.Range(0, 7 - elapsedBrkCycles).Select(_ => cpu.Tick()));

        brkCycles.Select(cycle => cycle.Address).Should().Equal(
            0x0200, 0x0201, 0x01FD, 0x01FC, 0x01FB, 0xFFFE, 0xFFFF);
        cpu.ProgramCounter.Should().Be(0x5600);
        (bus.Peek(0x01FB) & 0x30).Should().Be(0x30, "the overlapping IRQ must not replace the BRK status frame");

        _ = Enumerable.Range(0, 6).Select(_ => cpu.Tick()).ToArray();
        cpu.ProgramCounter.Should().Be(0x0202);
        var irqCycles = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        irqCycles.Select(cycle => cycle.Address).Should().Equal(
            0x0202, 0x0202, 0x01FD, 0x01FC, 0x01FB, 0xFFFE, 0xFFFF);
        cpu.ProgramCounter.Should().Be(0x5600);
        (bus.Peek(0x01FB) & 0x30).Should().Be(0x20, "the later IRQ must push B clear");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void NmiDuringEarlyIrqEntry_ShouldHijackVector(int elapsedEntryCycles)
    {
        var bus = CreateBus(0xEA);
        bus.Poke(0xFFFA, 0x34);
        bus.Poke(0xFFFB, 0x12);
        bus.Poke(0xFFFE, 0x78);
        bus.Poke(0xFFFF, 0x56);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x20);
        cpu.SetIrq(true);

        _ = Enumerable.Range(0, elapsedEntryCycles).Select(_ => cpu.Tick()).ToArray();
        cpu.RaiseNmi();
        var remainingCycles = Enumerable.Range(0, 7 - elapsedEntryCycles).Select(_ => cpu.Tick()).ToArray();

        remainingCycles.TakeLast(2).Select(cycle => cycle.Address).Should().Equal(0xFFFA, 0xFFFB);
        cpu.ProgramCounter.Should().Be(0x1234);
        (bus.Peek(0x01FB) & 0x30).Should().Be(0x20);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void NmiDuringEarlyBrkEntry_ShouldHijackVectorAndKeepBrkStatus(int elapsedEntryCycles)
    {
        var bus = CreateBus(0x00);
        bus.Poke(0xFFFA, 0x34);
        bus.Poke(0xFFFB, 0x12);
        bus.Poke(0xFFFE, 0x78);
        bus.Poke(0xFFFF, 0x56);
        var cpu = new Cpu6502(bus);

        _ = Enumerable.Range(0, elapsedEntryCycles).Select(_ => cpu.Tick()).ToArray();
        cpu.RaiseNmi();
        var remainingCycles = Enumerable.Range(0, 7 - elapsedEntryCycles).Select(_ => cpu.Tick()).ToArray();

        remainingCycles.TakeLast(2).Select(cycle => cycle.Address).Should().Equal(0xFFFA, 0xFFFB);
        cpu.ProgramCounter.Should().Be(0x1234);
        (bus.Peek(0x01FB) & 0x30).Should().Be(0x30);
    }

    [Fact]
    public void NmiOnFifthIrqEntryCycle_ShouldMissTheVectorAndFollowTheFirstHandlerInstruction()
    {
        var bus = CreateBus(0xEA);
        bus.Poke(0xFFFA, 0x34);
        bus.Poke(0xFFFB, 0x12);
        bus.Poke(0xFFFE, 0x78);
        bus.Poke(0xFFFF, 0x56);
        bus.Poke(0x5678, 0xEA); // The IRQ handler starts with a NOP; unset memory reads as BRK.
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x20);
        cpu.SetIrq(true);
        bus.ClearAccesses();

        _ = Enumerable.Range(0, 4).Select(_ => cpu.Tick()).ToArray();
        cpu.RaiseNmi();
        var finalEntryCycles = Enumerable.Range(0, 3).Select(_ => cpu.Tick()).ToArray();

        finalEntryCycles.Select(cycle => cycle.Address).Should().Equal(0x01FB, 0xFFFE, 0xFFFF);
        cpu.ProgramCounter.Should().Be(0x5678);

        // The edge is held, not lost: it is served once the first handler instruction (a NOP) has run
        // (Lorenz nmi, BRK with the NMI one cycle after the vector is chosen, recorded on a real C64).
        _ = Enumerable.Range(0, 2 + 7).Select(_ => cpu.Tick()).ToArray();
        cpu.ProgramCounter.Should().Be(0x1234);
        bus.Peek(0x01F9).Should().Be(0x79, "the return address is the instruction after the handler's NOP");
    }

    [Fact]
    public void NmiOnFifthBrkEntryCycle_ShouldMissTheVector()
    {
        var bus = CreateBus(0x00);
        bus.Poke(0xFFFA, 0x34);
        bus.Poke(0xFFFB, 0x12);
        bus.Poke(0xFFFE, 0x78);
        bus.Poke(0xFFFF, 0x56);
        var cpu = new Cpu6502(bus);
        bus.ClearAccesses();

        _ = Enumerable.Range(0, 4).Select(_ => cpu.Tick()).ToArray();
        cpu.RaiseNmi();
        var finalEntryCycles = Enumerable.Range(0, 3).Select(_ => cpu.Tick()).ToArray();

        finalEntryCycles.Select(cycle => cycle.Address).Should().Equal(0x01FB, 0xFFFE, 0xFFFF);
        cpu.ProgramCounter.Should().Be(0x5678);
        (bus.Peek(0x01FB) & 0x30).Should().Be(0x30);
    }

    [Fact]
    public void NmiAfterIrqVectorLow_ShouldWaitUntilFirstHandlerInstructionCompletes()
    {
        var bus = CreateBus(0xEA);
        bus.Poke(0xFFFA, 0x34);
        bus.Poke(0xFFFB, 0x12);
        bus.Poke(0xFFFE, 0x00);
        bus.Poke(0xFFFF, 0x56);
        bus.Poke(0x5600, 0xA9); // LDA #$42
        bus.Poke(0x5601, 0x42);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x20);
        cpu.SetIrq(true);

        _ = Enumerable.Range(0, 6).Select(_ => cpu.Tick()).ToArray();
        cpu.RaiseNmi();
        _ = cpu.Tick(); // Pobierz high byte wektora IRQ.
        cpu.Restore(cpu.Capture());
        var firstHandlerOpcode = cpu.Tick();
        var firstHandlerOperand = cpu.Tick();

        firstHandlerOpcode.Address.Should().Be(0x5600);
        firstHandlerOperand.Address.Should().Be(0x5601);
        cpu.GetRegister("A").Should().Be(0x42);
        cpu.ProgramCounter.Should().Be(0x5602);
        cpu.Tick().Address.Should().Be(0x5602);
        _ = Enumerable.Range(0, 6).Select(_ => cpu.Tick()).ToArray();
        cpu.ProgramCounter.Should().Be(0x1234);
    }

    [Fact]
    public void NmiAfterBrkVectorLow_ShouldWaitUntilFirstHandlerInstructionCompletes()
    {
        var bus = CreateBus(0x00);
        bus.Poke(0xFFFA, 0x34);
        bus.Poke(0xFFFB, 0x12);
        bus.Poke(0xFFFE, 0x00);
        bus.Poke(0xFFFF, 0x56);
        bus.Poke(0x5600, 0xA9); // LDA #$42
        bus.Poke(0x5601, 0x42);
        var cpu = new Cpu6502(bus);

        _ = Enumerable.Range(0, 6).Select(_ => cpu.Tick()).ToArray();
        cpu.RaiseNmi();
        var brkVectorHigh = cpu.Tick();
        var firstHandlerInstruction = new[] { cpu.Tick(), cpu.Tick() };
        var nmiEntry = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        brkVectorHigh.Address.Should().Be(0xFFFF);
        firstHandlerInstruction.Select(cycle => cycle.Address).Should().Equal(0x5600, 0x5601);
        cpu.GetRegister("A").Should().Be(0x42);
        nmiEntry.TakeLast(2).Select(cycle => cycle.Address).Should().Equal(0xFFFA, 0xFFFB);
        cpu.ProgramCounter.Should().Be(0x1234);
        (bus.Peek(0x01FB) & 0x30).Should().Be(0x30);
    }

    [Fact]
    public void NmiRaisedAfterBrkEntry_ShouldWaitUntilFirstHandlerInstructionCompletes()
    {
        var bus = CreateBus(0x00);
        bus.Poke(0xFFFA, 0x34);
        bus.Poke(0xFFFB, 0x12);
        bus.Poke(0xFFFE, 0x00);
        bus.Poke(0xFFFF, 0x56);
        bus.Poke(0x5600, 0xA9); // LDA #$42
        bus.Poke(0x5601, 0x42);
        var cpu = new Cpu6502(bus);

        _ = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();
        cpu.ProgramCounter.Should().Be(0x5600);
        cpu.RaiseNmi();
        var firstHandlerInstruction = new[] { cpu.Tick(), cpu.Tick() };
        var nmiEntry = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        firstHandlerInstruction.Select(cycle => cycle.Address).Should().Equal(0x5600, 0x5601);
        cpu.GetRegister("A").Should().Be(0x42);
        nmiEntry.Select(cycle => cycle.Address).Should().Equal(
            0x5602, 0x5602, 0x01FA, 0x01F9, 0x01F8, 0xFFFA, 0xFFFB);
        cpu.ProgramCounter.Should().Be(0x1234);
        (bus.Peek(0x01FB) & 0x30).Should().Be(0x30);
        (bus.Peek(0x01F8) & 0x30).Should().Be(0x20);
    }

    [Fact]
    public void NmiRaisedAfterIrqEntry_ShouldWaitUntilFirstHandlerInstructionCompletes()
    {
        var bus = CreateBus(0xEA);
        bus.Poke(0xFFFA, 0x34);
        bus.Poke(0xFFFB, 0x12);
        bus.Poke(0xFFFE, 0x00);
        bus.Poke(0xFFFF, 0x56);
        bus.Poke(0x5600, 0xEA);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x20);
        cpu.SetIrq(true);

        _ = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();
        cpu.ProgramCounter.Should().Be(0x5600);
        cpu.RaiseNmi();
        var firstHandlerInstruction = new[] { cpu.Tick(), cpu.Tick() };
        var nmiStart = cpu.Tick();
        var nmiEntry = new[] { nmiStart }.Concat(Enumerable.Range(0, 6).Select(_ => cpu.Tick())).ToArray();

        firstHandlerInstruction.Select(cycle => cycle.Address).Should().Equal(0x5600, 0x5601);
        nmiEntry.Select(cycle => cycle.Address).Should().Equal(
            0x5601, 0x5601, 0x01FA, 0x01F9, 0x01F8, 0xFFFA, 0xFFFB);
        cpu.ProgramCounter.Should().Be(0x1234);
    }

    [Fact]
    public void PendingNmiAfterIrq_ShouldHijackFirstHandlerBrk()
    {
        var bus = CreateBus(0xEA);
        bus.Poke(0xFFFA, 0x34);
        bus.Poke(0xFFFB, 0x12);
        bus.Poke(0xFFFE, 0x00);
        bus.Poke(0xFFFF, 0x56);
        bus.Poke(0x5600, 0x00);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x20);
        cpu.SetIrq(true);

        _ = Enumerable.Range(0, 6).Select(_ => cpu.Tick()).ToArray();
        cpu.RaiseNmi();
        _ = cpu.Tick();
        cpu.ProgramCounter.Should().Be(0x5600);
        var brkEntry = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        brkEntry.Select(cycle => cycle.Address).Should().Equal(
            0x5600, 0x5601, 0x01FA, 0x01F9, 0x01F8, 0xFFFA, 0xFFFB);
        cpu.ProgramCounter.Should().Be(0x1234);
        (bus.Peek(0x01F8) & 0x30).Should().Be(0x30);
    }

    [Fact]
    public void NmiRequestedTwiceBeforeService_ShouldRunHandlerOnce()
    {
        var bus = CreateBus(0xEA);
        bus.Poke(0xFFFA, 0x34);
        bus.Poke(0xFFFB, 0x12);
        bus.Poke(0x1234, 0xEA);
        var cpu = new Cpu6502(bus);
        cpu.RaiseNmi();
        cpu.RaiseNmi();

        _ = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();
        cpu.ProgramCounter.Should().Be(0x1234);
        _ = Enumerable.Range(0, 2).Select(_ => cpu.Tick()).ToArray();
        var nextHandlerOpcode = cpu.Tick();

        nextHandlerOpcode.Address.Should().Be(0x1235);
        cpu.ProgramCounter.Should().Be(0x1236);
    }

    [Fact]
    public void NmiRaisedDuringNmiEntry_ShouldWaitUntilFirstHandlerInstructionCompletes()
    {
        var bus = CreateBus(0xEA);
        bus.Poke(0xFFFA, 0x34);
        bus.Poke(0xFFFB, 0x12);
        bus.Poke(0x1234, 0xEA);
        var cpu = new Cpu6502(bus);
        cpu.RaiseNmi();

        _ = cpu.Tick();
        _ = cpu.Tick();
        cpu.RaiseNmi();
        _ = Enumerable.Range(0, 5).Select(_ => cpu.Tick()).ToArray();
        cpu.ProgramCounter.Should().Be(0x1234);
        _ = Enumerable.Range(0, 2).Select(_ => cpu.Tick()).ToArray();
        var repeatedNmi = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        repeatedNmi.Select(cycle => cycle.Address).Should().Equal(
            0x1235, 0x1235, 0x01FA, 0x01F9, 0x01F8, 0xFFFA, 0xFFFB);
        cpu.ProgramCounter.Should().Be(0x1234);
    }

    [Fact]
    public void PendingIrqAfterCli_ShouldWaitUntilFollowingInstructionCompletes()
    {
        var bus = CreateBus(0x58, 0xEA, 0xEA);
        bus.Poke(0xFFFE, 0x34);
        bus.Poke(0xFFFF, 0x12);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x24);
        cpu.SetIrq(true);
        bus.ClearAccesses();

        var firstFourCycles = Enumerable.Range(0, 4).Select(_ => cpu.Tick()).ToArray();
        cpu.ProgramCounter.Should().Be(0x0202);
        var irqEntry = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        firstFourCycles.Should().NotContain(cycle => cycle.Address == 0xFFFE);
        irqEntry.Select(cycle => cycle.Address).Should().Equal(
            0x0202, 0x0202, 0x01FD, 0x01FC, 0x01FB, 0xFFFE, 0xFFFF);
        cpu.ProgramCounter.Should().Be(0x1234);
    }

    [Fact]
    public void IrqRevokedWhileMasked_ShouldNotBeServicedAfterCli()
    {
        var bus = CreateBus(0x58, 0xEA, 0xEA);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x24);
        cpu.SetIrq(true);

        _ = cpu.Tick();
        _ = cpu.Tick();
        cpu.SetIrq(false);
        var followingInstruction = new[] { cpu.Tick(), cpu.Tick() };

        followingInstruction.Select(cycle => cycle.Address).Should().Equal(0x0201, 0x0202);
        cpu.ProgramCounter.Should().Be(0x0202);
    }

    [Fact]
    public void CliSei_WithPendingIrq_ShouldEnterIrqAndPushInterruptMaskSet()
    {
        var bus = CreateBus(0x58, 0x78, 0xEA);
        bus.Poke(0xFFFE, 0x34);
        bus.Poke(0xFFFF, 0x12);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x24);

        _ = cpu.Tick();
        cpu.SetIrq(true);
        _ = cpu.Tick();
        _ = cpu.Tick();
        _ = cpu.Tick();
        cpu.Restore(cpu.Capture());
        var irqEntry = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        irqEntry.Select(cycle => cycle.Address).Should().Equal(
            0x0202, 0x0202, 0x01FD, 0x01FC, 0x01FB, 0xFFFE, 0xFFFF);
        (bus.Peek(0x01FB) & 0x04).Should().Be(0x04);
        cpu.ProgramCounter.Should().Be(0x1234);
    }

    [Fact]
    public void PlpSettingInterruptMask_WithPendingIrq_ShouldEnterIrqImmediately()
    {
        var bus = CreateBus(0x28, 0xEA);
        bus.Poke(0x01FE, 0x24);
        bus.Poke(0xFFFE, 0x34);
        bus.Poke(0xFFFF, 0x12);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x20);

        _ = cpu.Tick();
        cpu.SetIrq(true);
        _ = cpu.Tick();
        _ = cpu.Tick();
        _ = cpu.Tick();
        var irqEntry = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        irqEntry.Select(cycle => cycle.Address).Should().Equal(
            0x0201, 0x0201, 0x01FE, 0x01FD, 0x01FC, 0xFFFE, 0xFFFF);
        (bus.Peek(0x01FC) & 0x04).Should().Be(0x04);
        cpu.ProgramCounter.Should().Be(0x1234);
    }

    [Fact]
    public void CliPlpSettingInterruptMask_WithPendingIrq_ShouldEnterIrqAndPushMaskSet()
    {
        var bus = CreateBus(0x58, 0x28, 0xEA);
        bus.Poke(0x01FE, 0x24);
        bus.Poke(0xFFFE, 0x34);
        bus.Poke(0xFFFF, 0x12);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x24);
        cpu.SetIrq(true);

        _ = Enumerable.Range(0, 2).Select(_ => cpu.Tick()).ToArray();
        _ = Enumerable.Range(0, 4).Select(_ => cpu.Tick()).ToArray();
        var irqEntry = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        irqEntry.Select(cycle => cycle.Address).Should().Equal(
            0x0202, 0x0202, 0x01FE, 0x01FD, 0x01FC, 0xFFFE, 0xFFFF);
        (bus.Peek(0x01FC) & 0x04).Should().Be(0x04);
        cpu.ProgramCounter.Should().Be(0x1234);
    }

    [Fact]
    public void PlpClearingInterruptMask_WithPendingIrq_ShouldWaitUntilFollowingInstructionCompletes()
    {
        var bus = CreateBus(0x28, 0xEA, 0xEA);
        bus.Poke(0x01FE, 0x20);
        bus.Poke(0xFFFE, 0x34);
        bus.Poke(0xFFFF, 0x12);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x24);
        cpu.SetIrq(true);

        var plpCycles = Enumerable.Range(0, 4).Select(_ => cpu.Tick()).ToArray();
        var nopCycles = Enumerable.Range(0, 2).Select(_ => cpu.Tick()).ToArray();
        var irqEntry = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        plpCycles.Select(cycle => cycle.Address).Should().Equal(0x0200, 0x0201, 0x01FD, 0x01FE);
        nopCycles.Select(cycle => cycle.Address).Should().Equal(0x0201, 0x0202);
        irqEntry.Select(cycle => cycle.Address).Should().Equal(
            0x0202, 0x0202, 0x01FE, 0x01FD, 0x01FC, 0xFFFE, 0xFFFF);
        (bus.Peek(0x01FC) & 0x04).Should().Be(0x00);
        cpu.ProgramCounter.Should().Be(0x1234);
    }

    [Fact]
    public void RtiClearingInterruptMask_WithPendingIrq_ShouldEnterIrqImmediately()
    {
        var bus = CreateBus(0x40);
        bus.Poke(0x01FE, 0x20);
        bus.Poke(0x01FF, 0x00);
        bus.Poke(0x0100, 0x03);
        bus.Poke(0xFFFE, 0x34);
        bus.Poke(0xFFFF, 0x12);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x24);
        cpu.SetIrq(true);

        _ = Enumerable.Range(0, 6).Select(_ => cpu.Tick()).ToArray();
        var irqEntry = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        irqEntry.Select(cycle => cycle.Address).Should().Equal(
            0x0300, 0x0300, 0x0100, 0x01FF, 0x01FE, 0xFFFE, 0xFFFF);
        (bus.Peek(0x01FE) & 0x04).Should().Be(0x00);
        cpu.ProgramCounter.Should().Be(0x1234);
    }

    [Fact]
    public void CliRtiRestoringInterruptMask_WithPendingIrq_ShouldNotServiceIrq()
    {
        var bus = CreateBus(0x58, 0x40, 0xEA);
        bus.Poke(0x01FE, 0x24);
        bus.Poke(0x01FF, 0x02);
        bus.Poke(0x0100, 0x02);
        bus.Poke(0xFFFE, 0x34);
        bus.Poke(0xFFFF, 0x12);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x24);
        cpu.SetIrq(true);

        _ = Enumerable.Range(0, 2).Select(_ => cpu.Tick()).ToArray();
        _ = Enumerable.Range(0, 6).Select(_ => cpu.Tick()).ToArray();
        cpu.ProgramCounter.Should().Be(0x0202);
        cpu.GetRegister("P").Should().Be(0x24);
        var nextOpcode = cpu.Tick();

        nextOpcode.Address.Should().Be(0x0202);
        cpu.ProgramCounter.Should().Be(0x0203);
    }

    [Fact]
    public void IrqHeldThroughHandler_ShouldBeServicedAgainAfterRti()
    {
        var bus = CreateBus(0xEA);
        bus.Poke(0x1234, 0x40);
        bus.Poke(0xFFFE, 0x34);
        bus.Poke(0xFFFF, 0x12);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x20);
        cpu.SetIrq(true);

        _ = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();
        cpu.ProgramCounter.Should().Be(0x1234);
        _ = Enumerable.Range(0, 6).Select(_ => cpu.Tick()).ToArray();
        cpu.ProgramCounter.Should().Be(0x0200);
        cpu.GetRegister("P").Should().Be(0x20);
        var repeatedIrq = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        repeatedIrq.Select(cycle => cycle.Address).Should().Equal(
            0x0200, 0x0200, 0x01FD, 0x01FC, 0x01FB, 0xFFFE, 0xFFFF);
        cpu.ProgramCounter.Should().Be(0x1234);
    }

    [Fact]
    public void IrqAssertedDuringTakenBranch_ShouldWaitUntilFollowingInstructionCompletes()
    {
        var bus = CreateBus(0xD0, 0x00, 0xA9, 0x42, 0xEA);
        bus.Poke(0xFFFE, 0x34);
        bus.Poke(0xFFFF, 0x12);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x20);

        var branchOpcode = cpu.Tick();
        var branchOffset = cpu.Tick();
        cpu.SetIrq(true);
        var branchTaken = cpu.Tick();
        var nextOpcode = cpu.Tick();
        var nextOperand = cpu.Tick();
        var irqEntry = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        new[] { branchOpcode.Address, branchOffset.Address, branchTaken.Address, nextOpcode.Address, nextOperand.Address }
            .Should().Equal(0x0200, 0x0201, 0x0202, 0x0202, 0x0203);
        irqEntry.Select(cycle => cycle.Address).Should().Contain(0xFFFE);
        cpu.ProgramCounter.Should().Be(0x1234);
        cpu.GetRegister("A").Should().Be(0x42);
    }

    [Fact]
    public void IrqAssertedDuringPageCrossingBranch_ShouldNotBeDelayed()
    {
        var bus = CreateBus(0xEA);
        bus.Poke(0x02FD, 0xD0);
        bus.Poke(0x02FE, 0x01);
        bus.Poke(0xFFFE, 0x34);
        bus.Poke(0xFFFF, 0x12);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("PC", 0x02FD);
        cpu.SetRegister("P", 0x20);

        _ = cpu.Tick();
        _ = cpu.Tick();
        cpu.SetIrq(true);
        var branchCycles = Enumerable.Range(0, 2).Select(_ => cpu.Tick()).ToArray();
        var irqStart = cpu.Tick();

        branchCycles.Select(cycle => cycle.Address).Should().Equal(0x02FF, 0x0200);
        irqStart.Address.Should().Be(0x0300);
        var irqEntry = Enumerable.Range(0, 6).Select(_ => cpu.Tick()).ToArray();
        irqEntry.Select(cycle => cycle.Address).Should().Contain(0xFFFE);
        cpu.ProgramCounter.Should().Be(0x1234);
    }

    [Fact]
    public void Tick_ShouldReadWrongPageAddressOnBackwardBranchPageCross()
    {
        var bus = CreateBus(0xEA);
        bus.Poke(0x0300, 0xD0); // BNE $02FE
        bus.Poke(0x0301, 0xFC);
        bus.Poke(0x0302, 0xEA);
        bus.Poke(0x03FE, 0xEA);
        bus.Poke(0x02FE, 0xEA);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("PC", 0x0300);
        cpu.SetRegister("P", 0x20);
        bus.ClearAccesses();

        var branchCycles = Enumerable.Range(0, 4).Select(_ => cpu.Tick()).ToArray();

        branchCycles.Should().Equal(
            new BusCycle(0x0300, 0xD0, false),
            new BusCycle(0x0301, 0xFC, false),
            new BusCycle(0x0302, 0xEA, false),
            new BusCycle(0x03FE, 0xEA, false));
        cpu.ProgramCounter.Should().Be(0x02FE);
        cpu.Tick().Should().Be(new BusCycle(0x02FE, 0xEA, false));
    }

    [Fact]
    public void Tick_ShouldDummyReadSequentialAddressOnTakenBranchWithoutPageCross()
    {
        var bus = CreateBus(0xD0, 0x02);
        bus.Poke(0x0202, 0xEA);
        bus.Poke(0x0204, 0xEA);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x20);
        bus.ClearAccesses();

        var branchCycles = Enumerable.Range(0, 3).Select(_ => cpu.Tick()).ToArray();

        branchCycles.Should().Equal(
            new BusCycle(0x0200, 0xD0, false),
            new BusCycle(0x0201, 0x02, false),
            new BusCycle(0x0202, 0xEA, false));
        cpu.ProgramCounter.Should().Be(0x0204);
        cpu.Tick().Should().Be(new BusCycle(0x0204, 0xEA, false));
    }

    [Fact]
    public void Tick_ShouldSkipDummyReadWhenBranchIsNotTaken()
    {
        var bus = CreateBus(0xD0, 0x02);
        bus.Poke(0x0202, 0xEA);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("P", 0x22);
        bus.ClearAccesses();

        var branchCycles = Enumerable.Range(0, 2).Select(_ => cpu.Tick()).ToArray();

        branchCycles.Should().Equal(
            new BusCycle(0x0200, 0xD0, false),
            new BusCycle(0x0201, 0x02, false));
        cpu.ProgramCounter.Should().Be(0x0202);
        cpu.Tick().Should().Be(new BusCycle(0x0202, 0xEA, false));
    }

    [Theory]
    [InlineData(0x10, 0x8110, 0x8100, 3)]
    [InlineData(0xC0, 0x80C0, 0x81C0, 4)]
    public void BranchPageCross_ShouldCompareTargetWithPcAfterOffset(byte offset, ushort target, ushort wrongPageAddress, int cycleCount)
    {
        var bus = CreateBus(0xEA);
        bus.Poke(0x80FE, 0xD0);
        bus.Poke(0x80FF, offset);
        bus.Poke(0x8100, 0xEA);
        bus.Poke(wrongPageAddress, 0xEA);
        bus.Poke(target, 0xEA);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("PC", 0x80FE);
        cpu.SetRegister("P", 0x20);
        bus.ClearAccesses();

        var branchCycles = Enumerable.Range(0, cycleCount).Select(_ => cpu.Tick()).ToArray();
        var expectedAddresses = cycleCount == 3
            ? new uint[] { 0x80FE, 0x80FF, 0x8100 }
            : [0x80FE, 0x80FF, 0x8100, wrongPageAddress];

        branchCycles.Select(cycle => cycle.Address).Should().Equal(expectedAddresses);
        cpu.ProgramCounter.Should().Be(target);
        cpu.Tick().Address.Should().Be(target);
    }

    [Fact]
    public void Tick_ShouldPerformRmwDoubleWrite_ForInc()
    {
        var bus = CreateBus(0xE6, 0x10);
        bus.Poke(0x0010, 0x7F);
        var cpu = new Cpu6502(bus);
        bus.ClearAccesses();

        var cycles = Enumerable.Range(0, 5).Select(_ => cpu.Tick()).ToArray();

        cycles.Should().Equal(
            new BusCycle(0x0200, 0xE6, false),
            new BusCycle(0x0201, 0x10, false),
            new BusCycle(0x0010, 0x7F, false),
            new BusCycle(0x0010, 0x7F, true),
            new BusCycle(0x0010, 0x80, true));
        cpu.InstructionBoundary.Should().BeTrue();
    }

    [Theory]
    [InlineData(0x07, 0x20, 0x20, 0x81, 0x02, 0x22, 0x21)] // SLO = ASL + ORA
    [InlineData(0x27, 0xF3, 0x21, 0x80, 0x01, 0x01, 0x21)] // RLA = ROL + AND
    [InlineData(0x47, 0x03, 0x20, 0x03, 0x01, 0x02, 0x21)] // SRE = LSR + EOR
    [InlineData(0x67, 0x00, 0x20, 0x03, 0x01, 0x02, 0x20)] // RRA = ROR + ADC
    [InlineData(0xC7, 0x00, 0x20, 0x01, 0x00, 0x00, 0x23)] // DCP = DEC + CMP
    [InlineData(0xE7, 0x02, 0x21, 0xFF, 0x00, 0x02, 0x21)] // ISB = INC + SBC
    public void UnofficialRmw_ShouldReadThenWriteOldAndModifiedValue(
        byte opcode, byte accumulator, byte status, byte initialValue,
        byte expectedModifiedValue, byte expectedAccumulator, byte expectedStatus)
    {
        var bus = CreateBus(opcode, 0x10);
        bus.Poke(0x0010, initialValue);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("PC", 0x0200);
        cpu.SetRegister("A", accumulator);
        cpu.SetRegister("P", status);
        bus.ClearAccesses();

        var cycles = Enumerable.Range(0, 5).Select(_ => cpu.Tick()).ToArray();

        cycles.Should().Equal(
            new BusCycle(0x0200, opcode, false),
            new BusCycle(0x0201, 0x10, false),
            new BusCycle(0x0010, initialValue, false),
            new BusCycle(0x0010, initialValue, true),
            new BusCycle(0x0010, expectedModifiedValue, true));
        bus.Peek(0x0010).Should().Be(expectedModifiedValue);
        cpu.GetRegister("A").Should().Be(expectedAccumulator);
        cpu.GetRegister("P").Should().Be(expectedStatus);
        cpu.InstructionBoundary.Should().BeTrue();
    }

    [Theory]
    [InlineData(0x20FF, 1, 0x2000, 0x2100, 0x55)]
    [InlineData(0x2000, 1, 0x2001, 0x2001, 0x7F)]
    public void Tick_ShouldPerformIndexedRmwDummyReadAndDoubleWrite_ForInc(ushort operand, byte index, ushort dummyAddress, ushort effectiveAddress, byte dummyValue)
    {
        var bus = CreateBus(0xFE, (byte)operand, (byte)(operand >> 8));
        bus.Poke(dummyAddress, 0x55);
        bus.Poke(effectiveAddress, 0x7F);
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("X", index);
        bus.ClearAccesses();

        var cycles = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

        cycles.Should().Equal(
            new BusCycle(0x0200, 0xFE, false),
            new BusCycle(0x0201, (byte)operand, false),
            new BusCycle(0x0202, 0x20, false),
            new BusCycle(dummyAddress, dummyValue, false),
            new BusCycle(effectiveAddress, 0x7F, false),
            new BusCycle(effectiveAddress, 0x7F, true),
            new BusCycle(effectiveAddress, 0x80, true));
        cpu.InstructionBoundary.Should().BeTrue();
    }

    [Fact]
    public void Tick_ShouldPerformIndexedRmwDummyReadAndDoubleWrite_ForIncAtEveryCrossingLowByte()
    {
        for (var index = 1; index <= byte.MaxValue; index++)
        {
            var effectiveLow = index - 1;
            var dummyAddress = (ushort)(0x2000 | effectiveLow);
            var effectiveAddress = (ushort)(0x2100 | effectiveLow);
            var bus = CreateBus(0xFE, 0xFF, 0x20);
            bus.Poke(dummyAddress, 0x55);
            bus.Poke(effectiveAddress, 0x7F);
            var cpu = new Cpu6502(bus);
            cpu.SetRegister("X", (byte)index);
            bus.ClearAccesses();

            var cycles = Enumerable.Range(0, 7).Select(_ => cpu.Tick()).ToArray();

            cycles.Should().Equal(
                new BusCycle(0x0200, 0xFE, false),
                new BusCycle(0x0201, 0xFF, false),
                new BusCycle(0x0202, 0x20, false),
                new BusCycle(dummyAddress, 0x55, false),
                new BusCycle(effectiveAddress, 0x7F, false),
                new BusCycle(effectiveAddress, 0x7F, true),
                new BusCycle(effectiveAddress, 0x80, true));
            cpu.InstructionBoundary.Should().BeTrue();
        }
    }

    [Fact]
    public void Step_ShouldEqualTickLoop_ForEveryOfficialOpcode()
    {
        OfficialOpcodes.Should().HaveCount(151);
        foreach (var opcode in OfficialOpcodes)
        {
            var stepBus = CreateBus(opcode, 0x12, 0x34);
            var stepObserver = new AccessObserver();
            var stepCpu = new Cpu6502(new WatchBus(stepBus, stepObserver));
            Prepare(stepCpu, stepBus, stepObserver);
            var result = stepCpu.Step();
            var stepTrace = stepObserver.Accesses.ToArray();

            var tickBus = CreateBus(opcode, 0x12, 0x34);
            var tickObserver = new AccessObserver();
            var tickCpu = new Cpu6502(new WatchBus(tickBus, tickObserver));
            Prepare(tickCpu, tickBus, tickObserver);
            var tickTrace = new List<BusCycle>();
            var guard = 0;
            do
            {
                tickTrace.Add(tickCpu.Tick());
                guard++;
            }
            while (!tickCpu.InstructionBoundary && !tickCpu.Halted && guard < 16);

            tickCpu.InstructionBoundary.Should().BeTrue($"opcode ${opcode:X2}");
            tickTrace.Should().Equal(stepTrace, $"opcode ${opcode:X2}");
            tickObserver.Accesses.Should().Equal(tickTrace, $"opcode ${opcode:X2}");
            result.Cycles.Should().Be(tickTrace.Count, $"opcode ${opcode:X2}");
            foreach (var register in new[] { "A", "X", "Y", "SP", "PC", "P" })
                tickCpu.GetRegister(register).Should().Be(stepCpu.GetRegister(register), $"opcode ${opcode:X2}, {register}");
        }
    }

    [Fact]
    public void Rdy_ImmediateOperandDoesNotRepeatPreviousDeviceRead()
    {
        var bus = CreateBus(0xAD, 0x0D, 0xDC, 0x29, 0x08);
        bus.Poke(0xDC0D, 0x09);
        var cpu = new Cpu6502(bus);
        cpu.Step();
        cpu.Tick(); // AND opcode
        cpu.Rdy = false;
        cpu.Tick().Should().Be(new BusCycle(0x0204, 0x08, false));
        cpu.Rdy = true;
        cpu.Tick();
        cpu.GetRegister("A").Should().Be(0x08);
    }

    [Fact]
    public void Rdy_ShouldStallReadsButNotWrites()
    {
        var readBus = CreateBus(0xA9, 0x42);
        var readCpu = new Cpu6502(readBus) { Rdy = false };
        readBus.ClearAccesses();

        var stalled = readCpu.Tick();

        stalled.Should().Be(new BusCycle(0x0200, 0xA9, false));
        readCpu.ProgramCounter.Should().Be(0x0200);
        readCpu.Rdy = true;
        readCpu.Tick(); // opcode fetch
        readCpu.Tick(); // operand read
        readCpu.GetRegister("A").Should().Be(0x42);

        var writeBus = CreateBus(0x8D, 0x10, 0x00);
        var writeCpu = new Cpu6502(writeBus);
        writeCpu.SetRegister("A", 0xA5);
        writeCpu.Tick();
        writeCpu.Tick();
        writeCpu.Tick();
        writeCpu.Rdy = false;

        var write = writeCpu.Tick();

        write.Should().Be(new BusCycle(0x0010, 0xA5, true));
        writeBus.Peek(0x0010).Should().Be(0xA5);
        writeCpu.InstructionBoundary.Should().BeTrue();
    }

    [Fact]
    public void Rdy_ShouldHoldEveryIndexedRmwReadAndContinueBothWrites()
    {
        var referenceCycles = new[]
        {
            new BusCycle(0x0200, 0xFE, false),
            new BusCycle(0x0201, 0xFF, false),
            new BusCycle(0x0202, 0x20, false),
            new BusCycle(0x2000, 0x55, false),
            new BusCycle(0x2100, 0x7F, false),
            new BusCycle(0x2100, 0x7F, true),
            new BusCycle(0x2100, 0x80, true)
        };

        for (var heldCycle = 0; heldCycle < referenceCycles.Length; heldCycle++)
        {
            var bus = CreateBus(0xFE, 0xFF, 0x20);
            bus.Poke(0x2000, 0x55);
            bus.Poke(0x2100, 0x7F);
            var cpu = new Cpu6502(bus);
            cpu.SetRegister("X", 1);
            bus.ClearAccesses();
            var observedCycles = new List<BusCycle>();

            for (var cycle = 0; cycle < referenceCycles.Length; cycle++)
            {
                if (cycle == heldCycle)
                {
                    cpu.Rdy = false;
                    var repeatCount = referenceCycles[cycle].IsWrite ? 1 : 3;
                    for (var repeat = 0; repeat < repeatCount; repeat++)
                        observedCycles.Add(cpu.Tick());
                    cpu.Rdy = true;
                    if (!referenceCycles[cycle].IsWrite)
                        observedCycles.Add(cpu.Tick());
                }
                else
                {
                    observedCycles.Add(cpu.Tick());
                }
            }

            var expectedCycles = referenceCycles.Take(heldCycle + 1)
                .Concat(Enumerable.Repeat(referenceCycles[heldCycle], referenceCycles[heldCycle].IsWrite ? 0 : 3))
                .Concat(referenceCycles.Skip(heldCycle + 1));
            observedCycles.Should().Equal(expectedCycles);
            bus.Accesses.Should().Equal(expectedCycles);
            bus.Peek(0x2100).Should().Be(0x80);
            cpu.InstructionBoundary.Should().BeTrue();
        }
    }

    [Fact]
    public void CaptureRestore_ShouldResumeMidInstruction()
    {
        var firstBus = CreateBus(0xBD, 0xFF, 0x20);
        firstBus.Poke(0x2000, 0x55);
        firstBus.Poke(0x2100, 0xA5);
        var firstCpu = new Cpu6502(firstBus);
        firstCpu.SetRegister("X", 1);
        firstCpu.Tick();
        firstCpu.Tick();
        var snapshot = firstCpu.Capture();
        var firstRemainder = new List<BusCycle>();
        while (!firstCpu.InstructionBoundary)
            firstRemainder.Add(firstCpu.Tick());

        var secondBus = CreateBus(0xBD, 0xFF, 0x20);
        secondBus.Poke(0x2000, 0x55);
        secondBus.Poke(0x2100, 0xA5);
        var secondCpu = new Cpu6502(secondBus);
        secondCpu.Restore(snapshot);
        var secondRemainder = new List<BusCycle>();
        while (!secondCpu.InstructionBoundary)
            secondRemainder.Add(secondCpu.Tick());

        secondRemainder.Should().Equal(firstRemainder);
        secondCpu.GetRegister("A").Should().Be(firstCpu.GetRegister("A"));
        secondCpu.ProgramCounter.Should().Be(firstCpu.ProgramCounter);
        secondCpu.TotalCycles.Should().Be(firstCpu.TotalCycles);
    }

    private static RecordingBus CreateBus(params byte[] code)
    {
        var bus = new RecordingBus();
        bus.Poke(0xFFFC, 0x00);
        bus.Poke(0xFFFD, 0x02);
        for (var i = 0; i < code.Length; i++)
            bus.Poke((ushort)(0x0200 + i), code[i]);
        bus.Poke(0x0034, 0x00);
        bus.Poke(0x0035, 0x00);
        bus.Poke(0x0012, 0x00);
        bus.Poke(0x0013, 0x00);
        return bus;
    }

    private static void Prepare(Cpu6502 cpu, RecordingBus bus, AccessObserver observer)
    {
        cpu.SetRegister("PC", 0x0200);
        cpu.SetRegister("SP", 0xFD);
        cpu.SetRegister("A", 0x42);
        cpu.SetRegister("X", 1);
        cpu.SetRegister("Y", 1);
        cpu.SetRegister("P", 0x20);
        bus.ClearAccesses();
        observer.Accesses.Clear();
    }

    private sealed class RecordingBus : IBus
    {
        private readonly byte[] _memory = new byte[0x10000];
        public List<BusCycle> Accesses { get; } = [];

        public byte Read(uint address)
        {
            var value = _memory[address & 0xFFFF];
            Accesses.Add(new BusCycle(address & 0xFFFF, value, false));
            return value;
        }

        public void Write(uint address, byte value)
        {
            _memory[address & 0xFFFF] = value;
            Accesses.Add(new BusCycle(address & 0xFFFF, value, true));
        }

        public void Poke(ushort address, byte value) => _memory[address] = value;
        public byte Peek(ushort address) => _memory[address];
        public void ClearAccesses() => Accesses.Clear();
    }

    private sealed class AccessObserver : IMachineObserver
    {
        public List<BusCycle> Accesses { get; } = [];

        public void OnBusAccess(uint address, byte value, bool isWrite) =>
            Accesses.Add(new BusCycle(address, value, isWrite));
    }
}
