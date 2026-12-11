using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.I8080;

namespace WpfApp4.Emu.Cpu.I8085.Tests;

/// <summary>Sterowanie, I/O i przerwania nowego rdzenia; oczekiwane wartości jak w Cpu8080Tests.</summary>
public sealed class Intel8080ControlTests
{
    [Fact]
    public void ProgramCounter_ShouldWrap_WhenOpcodeFetchStartsAtFFFF()
    {
        var (cpu, bus, _) = Create([0x00]);
        bus.Memory[0xFFFF] = 0x00;
        cpu.SetRegister("PC", 0xFFFF);

        cpu.Step();

        Assert.Equal(0, cpu.GetRegister("PC"));
    }

    [Fact]
    public void CallRet_ShouldUseStack()
    {
        var (cpu, bus, _) = Create([0xCD, 0x05, 0x00, 0x00, 0x00, 0xC9]);
        cpu.SetRegister("SP", 0x200);

        Assert.Equal(17, cpu.Step().Cycles);
        Assert.Equal(5, cpu.GetRegister("PC"));
        Assert.Equal(0x1FE, cpu.GetRegister("SP"));
        Assert.Equal(0x03, bus.Memory[0x1FE]); Assert.Equal(0x00, bus.Memory[0x1FF]);

        Assert.Equal(10, cpu.Step().Cycles);
        Assert.Equal(3, cpu.GetRegister("PC"));
        Assert.Equal(0x200, cpu.GetRegister("SP"));
    }

    [Fact]
    public void Jmp_ShouldLoadProgramCounter()
    {
        var (cpu, _, _) = Create([0xC3, 0x34, 0x12]);
        Assert.Equal(10, cpu.Step().Cycles);
        Assert.Equal(0x1234, cpu.GetRegister("PC"));
    }

    [Fact]
    public void ConditionalJmpCallRet_ShouldFollowFlags()
    {
        // Warunki w kolejności kodowania: NZ Z NC C PO PE P M, czyli flagi Z Z C C P P S S; parzyste ujemne, nieparzyste dodatnie.
        byte[] masks = [0x40, 0x40, 0x01, 0x01, 0x04, 0x04, 0x80, 0x80];
        for (var condition = 0; condition < 8; condition++)
            foreach (var flagSet in new[] { false, true })
            {
                var taken = flagSet == (condition % 2 == 1);
                var flags = (byte)(flagSet ? masks[condition] | 0x02 : 0x02);

                var (jmp, _, _) = Create([(byte)(0xC2 | condition << 3), 0x00, 0x30]); jmp.SetRegister("F", flags);
                Assert.Equal(10, jmp.Step().Cycles);
                Assert.Equal(taken ? 0x3000 : 3, jmp.GetRegister("PC"));

                var (call, bus, _) = Create([(byte)(0xC4 | condition << 3), 0x00, 0x30]); call.SetRegister("F", flags); call.SetRegister("SP", 0x200);
                Assert.Equal(taken ? 17 : 11, call.Step().Cycles);
                Assert.Equal(taken ? 0x3000 : 3, call.GetRegister("PC"));
                Assert.Equal(taken ? 0x1FE : 0x200, call.GetRegister("SP"));
                if (taken) Assert.Equal(0x03, bus.Memory[0x1FE]);

                var (ret, rbus, _) = Create([(byte)(0xC0 | condition << 3)]); ret.SetRegister("F", flags); ret.SetRegister("SP", 0x200);
                rbus.Memory[0x200] = 0x34; rbus.Memory[0x201] = 0x12;
                Assert.Equal(taken ? 11 : 5, ret.Step().Cycles);
                Assert.Equal(taken ? 0x1234 : 1, ret.GetRegister("PC"));
                Assert.Equal(taken ? 0x202 : 0x200, ret.GetRegister("SP"));
            }
    }

    [Theory]
    [InlineData(0xC7, 0x00)] [InlineData(0xCF, 0x08)] [InlineData(0xD7, 0x10)] [InlineData(0xDF, 0x18)]
    [InlineData(0xE7, 0x20)] [InlineData(0xEF, 0x28)] [InlineData(0xF7, 0x30)] [InlineData(0xFF, 0x38)]
    public void Rst_ShouldPushReturnAddressAndJumpToVector(byte opcode, int vector)
    {
        var (cpu, bus, _) = Create([opcode]);
        cpu.SetRegister("SP", 0x200);

        Assert.Equal(11, cpu.Step().Cycles);

        Assert.Equal(vector, cpu.GetRegister("PC"));
        Assert.Equal(0x01, bus.Memory[0x1FE]); Assert.Equal(0x00, bus.Memory[0x1FF]);
    }

    [Theory]
    [InlineData(0x00)] [InlineData(0x08)] [InlineData(0x10)] [InlineData(0x18)]
    [InlineData(0x20)] [InlineData(0x28)] [InlineData(0x30)] [InlineData(0x38)]
    public void NopAndUndocumentedAliases_ShouldOnlyAdvanceProgramCounter(byte opcode)
    {
        var (cpu, _, _) = Create([opcode]);
        cpu.SetRegister("A", 0x5A); cpu.SetRegister("F", 0xD7);

        Assert.Equal(4, cpu.Step().Cycles);

        Assert.Equal(1, cpu.GetRegister("PC"));
        Assert.Equal(0x5A, cpu.GetRegister("A")); Assert.Equal(0xD7, cpu.GetRegister("F"));
    }

    [Fact]
    public void Ei_ShouldDelayInterruptUntilFollowingInstruction()
    {
        var (cpu, _, _) = Create([0xFB, 0x00, 0x00]); cpu.SetRegister("SP", 0x200); cpu.RaiseInterrupt(0xCF);
        Assert.Equal(4, cpu.Step().Cycles); Assert.Equal(1, cpu.GetRegister("PC"));
        Assert.Equal(4, cpu.Step().Cycles); Assert.Equal(2, cpu.GetRegister("PC"));
        Assert.Equal(11, cpu.Step().Cycles); Assert.Equal(8, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Interrupt_ShouldBeIgnored_WhileDisabled()
    {
        var (cpu, _, _) = Create([0x00, 0x00]);
        cpu.RaiseInterrupt(0xCF);

        Assert.Equal(4, cpu.Step().Cycles);

        Assert.Equal(1, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Interrupt_ShouldDisableInterruptsUntilNextEi()
    {
        var (cpu, _, _) = Create([0xFB, 0x00, 0x00, 0x00]); cpu.SetRegister("SP", 0x200);
        cpu.Step(); cpu.Step();
        cpu.RaiseInterrupt(0xC7);
        Assert.Equal(11, cpu.Step().Cycles); // przerwanie wchodzi
        cpu.RaiseInterrupt(0xC7);
        Assert.Equal(4, cpu.Step().Cycles); // NOP spod 0x0000: kolejne przerwanie zablokowane
        Assert.Equal(1, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Di_ShouldDisableInterrupts()
    {
        var (cpu, _, _) = Create([0xFB, 0x00, 0xF3, 0x00]); cpu.SetRegister("SP", 0x200);
        cpu.Step(); cpu.Step();
        cpu.Step(); // DI
        cpu.RaiseInterrupt(0xCF);

        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(4, cpu.GetRegister("PC"));
    }

    [Fact]
    public void DiRightAfterEi_ShouldLeaveInterruptsEnabled_LikeCpu8080()
    {
        // Odstępstwo Cpu8080 od układu Intela: opóźnione EI wygrywa z DI w swoim opóźnieniu. Rdzeń odtwarza to bit w bit.
        var program = new byte[] { 0xFB, 0xF3, 0x00, 0x00 };
        var (cpu, _, _) = Create(program); cpu.SetRegister("SP", 0x200);
        var reference = new Cpu8080(new Ram(program), new RecordingPorts()); reference.SetRegister("SP", 0x200);
        for (var i = 0; i < 2; i++)
        {
            cpu.Step(); reference.Step();
        }

        cpu.RaiseInterrupt(0xCF); reference.RaiseInterrupt(0xCF);

        Assert.Equal(reference.Step().Cycles, cpu.Step().Cycles);
        Assert.Equal(reference.GetRegister("PC"), cpu.GetRegister("PC"));
        Assert.Equal(0x08, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Hlt_ShouldHaltUntilInterrupt()
    {
        var (cpu, _, _) = Create([0xFB, 0x76]); cpu.SetRegister("SP", 0x200); cpu.Step(); Assert.True(cpu.Step().Halted);
        cpu.RaiseInterrupt(0xC7); Assert.False(cpu.Halted); Assert.False(cpu.Step().Halted); Assert.Equal(0, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Halted_ShouldConsumeIdleCycles_SoMachineCanKeepRunning()
    {
        var (cpu, _, _) = Create([0x76]);
        Assert.Equal(7, cpu.Step().Cycles);
        Assert.True(cpu.Halted);

        var idle = cpu.Step();

        Assert.Equal(4, idle.Cycles);
        Assert.True(idle.Halted);
        Assert.Equal(1, cpu.GetRegister("PC"));
        Assert.Equal(11, cpu.TotalCycles);
    }

    [Fact]
    public void Halted_ShouldStayTrueInStepResult_WhileInterruptsAreDisabled_EvenWithIrqAsserted()
    {
        var (cpu, _, _) = Create([0x76]);
        cpu.Step();
        cpu.SetIrq(true);

        Assert.True(cpu.Halted); // przerwania wyłączone: IRQ nie budzi CPU
        Assert.True(cpu.Step().Halted);
    }

    [Fact]
    public void Interrupt_At_Hlt_Resumes_After_Halt()
    {
        var (cpu, bus, _) = Create([0xFB, 0x76, 0x00]); cpu.SetRegister("SP", 0x200);
        bus.Memory[0x38] = 0xC9; // RET
        cpu.Step(); cpu.Step(); cpu.Step(); // EI, HLT, jałowy cykl
        Assert.True(cpu.Halted);

        cpu.RaiseInterrupt(0xFF); // RST 7

        Assert.False(cpu.Halted);
        var service = cpu.Step();
        Assert.Equal(11, service.Cycles); Assert.False(service.Halted);
        Assert.Equal(0x38, cpu.GetRegister("PC"));
        Assert.Equal(0x02, bus.Memory[0x1FE]); Assert.Equal(0x00, bus.Memory[0x1FF]); // adres powrotu: za HLT

        cpu.Step(); // RET
        Assert.Equal(2, cpu.GetRegister("PC"));
        Assert.False(cpu.Halted);
        cpu.Step();
        Assert.Equal(3, cpu.GetRegister("PC"));
    }

    [Fact]
    public void InOut_ShouldUsePortBus()
    {
        var (cpu, _, ports) = Create([0xDB, 0x12, 0xD3, 0x34]); cpu.SetRegister("A", 0xA5);
        Assert.Equal(10, cpu.Step().Cycles); Assert.Equal(0x42, cpu.GetRegister("A"));
        Assert.Equal(10, cpu.Step().Cycles);
        Assert.Equal([(ushort)0x1212], ports.Reads); Assert.Equal([((ushort)0x3434, (byte)0x42)], ports.Writes);
    }

    [Theory]
    [InlineData(0xCB, 0x3000)] // JMP
    public void UndocumentedAlias_ShouldJump(byte opcode, int target)
    {
        var (cpu, _, _) = Create([opcode, 0x00, 0x30]);
        Assert.Equal(10, cpu.Step().Cycles);
        Assert.Equal(target, cpu.GetRegister("PC"));
    }

    [Theory]
    [InlineData(0xDD)]
    [InlineData(0xED)]
    [InlineData(0xFD)]
    public void UndocumentedCallAlias_ShouldPushReturnAddress(byte opcode)
    {
        var (cpu, bus, _) = Create([opcode, 0x00, 0x30]); cpu.SetRegister("SP", 0x200);
        Assert.Equal(17, cpu.Step().Cycles);
        Assert.Equal(0x3000, cpu.GetRegister("PC"));
        Assert.Equal(0x03, bus.Memory[0x1FE]); Assert.Equal(0x00, bus.Memory[0x1FF]);
    }

    [Fact]
    public void UndocumentedRetAlias_ShouldPopProgramCounter()
    {
        var (cpu, bus, _) = Create([0xD9]); cpu.SetRegister("SP", 0x200);
        bus.Memory[0x200] = 0x34; bus.Memory[0x201] = 0x12;
        Assert.Equal(10, cpu.Step().Cycles);
        Assert.Equal(0x1234, cpu.GetRegister("PC"));
    }

    [Fact]
    public void EveryOpcode_ShouldConsumeTableCycles_AndTakenConditionalCallRetAddSix()
    {
        for (var opcode = 0; opcode < 256; opcode++)
        {
            // Flagi wyzerowane: warunki NZ/NC/PO/P są prawdziwe, Z/C/PE/M fałszywe.
            var (cpu, bus, _) = Create([(byte)opcode, 0x00, 0x30]);
            cpu.SetRegister("SP", 0x200); cpu.SetRegister("F", 0);
            bus.Memory[0x200] = 0x00; bus.Memory[0x201] = 0x40;

            var cycles = cpu.Step().Cycles;

            var conditionTrue = opcode is 0xC4 or 0xD4 or 0xE4 or 0xF4 or 0xC0 or 0xD0 or 0xE0 or 0xF0;
            Assert.Equal(Cpu8080.BaseCycles((byte)opcode) + (conditionTrue ? 6 : 0), cycles);
        }
    }

    [Fact]
    public void Interrupt_ShouldTakeOperandsFromDataBus_NotFromMemoryAtPc()
    {
        // CALL 5000h wstrzyknięty z magistrali danych; pamięć pod PC zawiera inne bajty i PC się nie przesuwa.
        var (cpu, bus, _) = Create([0xFB, 0x00, 0x00]); cpu.SetRegister("SP", 0x200);
        bus.Memory[0x0002] = 0x11; bus.Memory[0x0003] = 0x22;
        cpu.Step(); cpu.Step();
        cpu.RaiseInterrupt(0xCD, 0x00, 0x50);

        var result = cpu.Step();

        Assert.Equal(17, result.Cycles);
        Assert.Equal(0x5000, cpu.GetRegister("PC"));
        Assert.Equal(0x02, bus.Memory[0x1FE]); Assert.Equal(0x00, bus.Memory[0x1FF]); // adres powrotu = PC sprzed przerwania
    }

    [Fact]
    public void RaiseInterrupt_ShouldRejectMoreThan255Operands_BecauseSnapshotKeepsLengthInOneByte()
    {
        var (cpu, _, _) = Create([]);

        Assert.Throws<ArgumentException>(() => cpu.RaiseInterrupt(0xCD, new byte[256]));
        Assert.False(cpu.IrqAsserted);

        cpu.RaiseInterrupt(0xCD, new byte[255]);
        Assert.True(cpu.IrqAsserted);
        var (restored, _, _) = Create([]);
        restored.Restore(cpu.Capture()); // 255 operandów przechodzi pełny obieg migawki
    }

    [Fact]
    public void Interrupt_ShouldReadMissingOperandBytesAsFF()
    {
        var (cpu, _, _) = Create([0xFB, 0x00, 0x00]); cpu.SetRegister("SP", 0x200);
        cpu.Step(); cpu.Step();
        cpu.RaiseInterrupt(0xC3, 0x34); // JMP z jednym bajtem; starszy bajt = pull-up

        cpu.Step();

        Assert.Equal(0xFF34, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Interrupt_ShouldReturnToNormalFetchFromMemory_AfterServicing()
    {
        var (cpu, bus, _) = Create([0xFB, 0x00, 0x00]); cpu.SetRegister("SP", 0x200);
        bus.Memory[0x5000] = 0x3E; bus.Memory[0x5001] = 0x77; // MVI A,77h
        cpu.Step(); cpu.Step();
        cpu.RaiseInterrupt(0xCD, 0x00, 0x50);
        cpu.Step();

        cpu.Step(); // operand MVI musi pochodzić z pamięci, nie z magistrali danych

        Assert.Equal(0x77, cpu.GetRegister("A"));
        Assert.Equal(0x5002, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Interrupt_ShouldSurviveSnapshotRoundTrip_WithOperands()
    {
        var (cpu, _, _) = Create([0xFB, 0x00, 0x00]); cpu.SetRegister("SP", 0x200);
        cpu.RaiseInterrupt(0xCD, 0x00, 0x50);
        var snapshot = cpu.Capture();
        var (restored, _, _) = Create([0xFB, 0x00, 0x00]); restored.SetRegister("SP", 0x200);

        restored.Restore(snapshot);
        restored.Step(); restored.Step();
        restored.Step();

        Assert.Equal(0x5000, restored.GetRegister("PC"));
    }

    [Fact]
    public void Snapshot_ShouldKeepDelayedEiAndHaltedState()
    {
        var (cpu, _, _) = Create([0xFB, 0x00, 0x00]); cpu.SetRegister("SP", 0x200);
        cpu.Step(); // EI w opóźnieniu
        cpu.RaiseInterrupt(0xCF);
        var snapshot = cpu.Capture();
        var (restored, _, _) = Create([0xFB, 0x00, 0x00]); restored.SetRegister("SP", 0x200);

        restored.Restore(snapshot);

        Assert.Equal(4, restored.Step().Cycles); // opóźnienie nadal obowiązuje: najpierw NOP
        Assert.Equal(11, restored.Step().Cycles); // potem wchodzi przerwanie
        Assert.Equal(0x08, restored.GetRegister("PC"));

        var (halted, _, _) = Create([0xFB, 0x76]); halted.Step(); halted.Step(); halted.SetIrq(true);
        var (other, _, _) = Create([]);
        other.Restore(halted.Capture());
        Assert.Equal(halted.Halted, other.Halted);
        Assert.False(other.Halted); // IRQ wystawiony i przerwania włączone
        Assert.True(other.Step().Cycles > 0);
    }

    [Fact]
    public void Restore_ShouldRejectTruncatedExtraState()
    {
        var (cpu, _, _) = Create([]);
        cpu.RaiseInterrupt(0xCD, 0x00, 0x50);
        var good = cpu.Capture();

        Assert.Throws<ArgumentException>(() => cpu.Restore(new CpuSnapshot(good.CpuName, good.FormatVersion, MutateExtra(good.State, extra => extra[..^1]))));
        Assert.Throws<ArgumentException>(() => cpu.Restore(new CpuSnapshot(good.CpuName, good.FormatVersion, MutateExtra(good.State, extra => extra[..10]))));
    }

    [Fact]
    public void RaiseNmi_ShouldBeIgnored_As8080HasNoNmi()
    {
        var (cpu, _, _) = Create([0xFB, 0x00, 0x00]); cpu.SetRegister("SP", 0x200);
        cpu.Step(); cpu.Step();

        cpu.RaiseNmi();

        Assert.Equal(4, cpu.Step().Cycles);
        Assert.False(cpu.NmiPending);
        Assert.Equal(3, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Reset_ShouldClearInterruptState()
    {
        var (cpu, _, _) = Create([0xFB, 0x00, 0x00]); cpu.SetRegister("SP", 0x200);
        cpu.Step(); cpu.Step();
        cpu.RaiseInterrupt(0xCD, 0x00, 0x50);

        cpu.Reset();

        Assert.False(cpu.IrqAsserted);
        Assert.Equal(4, cpu.Step().Cycles); // przerwania wyłączone po resecie
        Assert.Equal(1, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Step_ShouldNotAllocate_WithControlFlowAndInterrupts()
    {
        // Pętla: CALL/RET, skok warunkowy, IN/OUT, EI/DI oraz co jakiś czas przerwanie RST bez operandów.
        // 0000 EI; CALL 000C; IN 1; OUT 2; DI; JMP 0 | 000C JZ 0010; NOP; RNZ; RET
        byte[] program = [0xFB, 0xCD, 0x0C, 0x00, 0xDB, 0x01, 0xD3, 0x02, 0xF3, 0xC3, 0x00, 0x00, 0xCA, 0x10, 0x00, 0x00, 0xC0, 0xC9];
        var bus = new Ram(program);
        var cpu = new Intel8080Cpu(bus, new NullPorts());
        bus.Memory[0x38] = 0xC9; // RET z wektora RST 7
        cpu.SetRegister("SP", 0x8000);
        for (var i = 0; i < 100_000; i++)
        {
            if (i % 50 == 0) cpu.RaiseInterrupt(0xFF);
            cpu.Step();
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 200_000; i++)
        {
            if (i % 50 == 0) cpu.RaiseInterrupt(0xFF);
            cpu.Step();
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(cpu.TotalCycles > 0);
        Assert.Equal(0, allocated);
    }

    private static byte[] MutateExtra(byte[] state, Func<byte[], byte[]> change)
    {
        const int headerSize = 8 + 2 + 3 + 4;
        var extra = change(state[headerSize..]);
        var result = new byte[headerSize + extra.Length];
        state.AsSpan(0, headerSize).CopyTo(result);
        extra.CopyTo(result, headerSize);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(13), extra.Length);
        return result;
    }

    private static (Intel8080Cpu Cpu, Ram Bus, RecordingPorts Ports) Create(byte[] program)
    {
        var bus = new Ram(program);
        var ports = new RecordingPorts();
        return (new Intel8080Cpu(bus, ports), bus, ports);
    }

    private sealed class Ram : IBus
    {
        public Ram(byte[] program) => program.CopyTo(Memory, 0);

        public byte[] Memory { get; } = new byte[0x10000];

        public byte Read(uint address) => Memory[address & 0xFFFF];

        public void Write(uint address, byte value) => Memory[address & 0xFFFF] = value;
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;

        public void Out(ushort port, byte value)
        {
        }
    }

    private sealed class RecordingPorts : IPortBus
    {
        public List<ushort> Reads { get; } = [];

        public List<(ushort, byte)> Writes { get; } = [];

        public byte In(ushort port)
        {
            Reads.Add(port);
            return 0x42;
        }

        public void Out(ushort port, byte value) => Writes.Add((port, value));
    }
}
