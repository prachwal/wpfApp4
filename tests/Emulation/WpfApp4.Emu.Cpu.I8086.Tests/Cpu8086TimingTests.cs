using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

/// <summary>Taktowanie pojedynczych instrukcji względem tabel z dokumentacji Intela (8086 User's Manual, tabela „Instruction Set Reference Data”).</summary>
public sealed class Cpu8086TimingTests
{
    private sealed class Ram : IBus, IPortBus
    {
        public readonly byte[] Memory = new byte[0x100000];
        public byte Read(uint address) => Memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => Memory[address & 0xFFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    private const string Stack = "B8 00 00 8E D0 BC 00 10"; // mov ax,0; mov ss,ax; mov sp,1000h (3 instructions)

    private static byte[] Bytes(string hex) => hex.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(h => Convert.ToByte(h, 16)).ToArray();

    /// <summary>Wykonuje <paramref name="setup"/> (niemierzone), potem mierzy jedną następną instrukcję.</summary>
    private static int Measure(string setup, int setupInstructions, string measured, bool is8088 = false)
    {
        var ram = new Ram();
        new byte[] { 0xEA, 0x00, 0x05, 0x00, 0x00 }.CopyTo(ram.Memory, 0xFFFF0); // reset vector -> 0000:0500
        var setupBytes = Bytes(setup);
        setupBytes.CopyTo(ram.Memory, 0x500);
        Bytes(measured).CopyTo(ram.Memory, 0x500 + setupBytes.Length);
        ram.Memory[0x180] = 0x00; ram.Memory[0x181] = 0x07; ram.Memory[0x700] = 0xCF; // INT 60h -> IRET
        var cpu = new Cpu8086(ram, ram, is8088);
        cpu.Step();
        for (var i = 0; i < setupInstructions; i++) cpu.Step();
        return cpu.Step().Cycles;
    }

    public static TheoryData<string, string, int, string, int> Cases8086 => new()
    {
        { "inc ax", "", 0, "40", 2 },
        { "dec cx", "", 0, "49", 2 },
        { "nop", "", 0, "90", 3 },
        { "mov ax,bx", "", 0, "89 D8", 2 },
        { "push ax", Stack, 3, "50", 11 },
        { "pop ax", Stack, 3, "58", 8 },
        { "mov ax,[bx]", "BB 00 20", 1, "8B 07", 13 },
        { "mov [bx],ax", "BB 00 20", 1, "89 07", 14 },
        { "mov al,[bx]", "BB 00 20", 1, "8A 07", 13 },
        { "int 60h", Stack, 3, "CD 60", 51 },
        { "iret", Stack + " CD 60", 4, "", 32 },
        { "call near", Stack, 3, "E8 00 00", 19 },
        { "ret", Stack + " E8 00 00", 4, "C3", 16 },
        { "retf", Stack + " 9A 07 00 00 00", 4, "", 26 },
        { "movsw", "BE 00 20 BF 00 30", 2, "A5", 18 },
        { "rep movsw cx=256", "BE 00 20 BF 00 30 B9 00 01", 3, "F3 A5", 9 + (17 * 256) },
        { "rep stosb cx=256", "BF 00 30 B9 00 01", 2, "F3 AA", 9 + (10 * 256) },
        { "lodsw", "BE 00 20", 1, "AD", 12 },
        { "jne taken", "B8 01 00 3D 00 00", 2, "75 00", 16 },
        { "loop taken", "B9 05 00", 1, "E2 00", 17 },
        { "xlat", "BB 00 20", 1, "D7", 11 },
        { "mul cx (ax=0)", "B9 03 00", 1, "F7 E1", 118 },
        { "imul cx (ax=0)", "B9 03 00", 1, "F7 E9", 128 },
        { "div bx", "B8 FF 7F BB 00 20 31 D2", 3, "F7 F3", 144 },
    };

    /// <summary>8088: wartości z tabel 8086 plus 4 takty za każde słowo przesłane przez 8-bitową magistralę (instrukcje bajtowe i rejestrowe bez zmian).</summary>
    public static TheoryData<string, string, int, string, int> Cases8088 => new()
    {
        { "inc ax", "", 0, "40", 2 },
        { "nop", "", 0, "90", 3 },
        { "mov al,[bx]", "BB 00 20", 1, "8A 07", 13 },
        { "mov ax,[bx]", "BB 00 20", 1, "8B 07", 17 },
        { "mov [bx],ax", "BB 00 20", 1, "89 07", 18 },
        { "push ax", Stack, 3, "50", 15 },
        { "pop ax", Stack, 3, "58", 12 },
        { "int 60h", Stack, 3, "CD 60", 71 },   // 3 words pushed + 2 vector words
        { "iret", Stack + " CD 60", 4, "", 44 }, // 3 words popped
        { "call near", Stack, 3, "E8 00 00", 23 },
        { "ret", Stack + " E8 00 00", 4, "C3", 20 },
        { "movsw", "BE 00 20 BF 00 30", 2, "A5", 26 },
        { "rep movsw cx=256", "BE 00 20 BF 00 30 B9 00 01", 3, "F3 A5", 9 + (25 * 256) },
        { "rep stosb cx=256", "BF 00 30 B9 00 01", 2, "F3 AA", 9 + (10 * 256) },
        { "lodsw", "BE 00 20", 1, "AD", 16 },
        { "mul cx", "B9 03 00", 1, "F7 E1", 118 },
    };

    [Theory]
    [MemberData(nameof(Cases8088))]
    public void Instruction_ShouldCostTheIntelTimeOf8088_WhenTheBusIsEightBit(string name, string setup, int setupInstructions, string measured, int expected)
    {
        var cycles = measured.Length == 0 ? MeasureLast(setup, setupInstructions, is8088: true) : Measure(setup, setupInstructions, measured, is8088: true);
        Assert.True(cycles == expected, $"{name}: {cycles} clocks, expected {expected}");
    }

    [Fact]
    public void Cpu_ShouldReportItsModelName()
    {
        var ram = new Ram();
        Assert.Equal("Intel 8086", new Cpu8086(ram, ram).Name);
        Assert.Equal("Intel 8088", new Cpu8086(ram, ram, is8088: true).Name);
    }

    [Theory]
    [InlineData(false, 6, 4)]
    [InlineData(true, 4, 2)]
    public void ExactTiming_ShouldUseTheModelPrefetchQueue(bool is8088, int capacity, int expectedQueueCount)
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0x90;
        ram.Memory[0x501] = 0x90;
        var cpu = new Cpu8086(ram, ram, is8088) { ExactTimingEnabled = true };
        cpu.JumpFar(0, 0x500);

        Assert.Equal(capacity, cpu.PrefetchQueueCount);
        cpu.Step();
        Assert.Equal(expectedQueueCount, cpu.PrefetchQueueCount);
    }

    [Theory]
    [InlineData(0x500, 6)]
    [InlineData(0x501, 5)]
    public void ExactTiming_8086PrefetchQueue_ShouldRespectWordAlignment(ushort instructionPointer, int expectedCount)
    {
        var ram = new Ram();
        var cpu = new Cpu8086(ram, ram, exactTimingEnabled: true);

        cpu.JumpFar(0, instructionPointer);

        Assert.Equal(expectedCount, cpu.PrefetchQueueCount);
    }

    [Fact]
    public void ExactTiming_ShouldExecuteTheSeededQueueBeforeReadingMemory()
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0xF4;
        var cpu = new Cpu8086(ram, ram, exactTimingEnabled: true);
        cpu.JumpFar(0, 0x500);
        cpu.LoadPrefetchQueue([0x90, 0xF4]);

        cpu.Step();

        Assert.False(cpu.Halted);
        Assert.Equal(0x501L, cpu.GetRegister("IP"));
        Assert.Equal((byte)0xF4, cpu.PendingOpcode);
        Assert.Empty(cpu.CopyPrefetchQueue());
    }

    [Fact]
    public void ExactTiming_Aligned8086WordRead_ShouldLeaveTimeForPrefetch()
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0xA1; // MOV AX,[0600h]
        ram.Memory[0x501] = 0x00;
        ram.Memory[0x502] = 0x06;
        var cpu = new Cpu8086(ram, ram, exactTimingEnabled: true);
        cpu.JumpFar(0, 0x500);

        cpu.Step();

        Assert.Equal(4, cpu.PrefetchQueueCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExactTiming_ShouldDiscardSequentialPrefetchAfterBranch(bool is8088)
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0xEB; // JMP short +0Eh
        ram.Memory[0x501] = 0x0E;
        ram.Memory[0x510] = 0xF4; // HLT at the branch target
        var cpu = new Cpu8086(ram, ram, is8088) { ExactTimingEnabled = true };
        cpu.JumpFar(0, 0x500);

        cpu.Step();

        Assert.Equal(0x510L, cpu.GetRegister("IP"));
        Assert.True(cpu.PrefetchQueueCount > 0);
        cpu.Step();
        Assert.True(cpu.Halted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExactTiming_ShouldModelPrefetchThroughput(bool is8088)
    {
        var ram = new Ram();
        for (var offset = 0; offset < 16; offset++) ram.Memory[0x500 + offset] = 0x90;
        var cpu = new Cpu8086(ram, ram, is8088) { ExactTimingEnabled = true };
        cpu.JumpFar(0, 0x500);

        if (is8088)
        {
            for (var instruction = 0; instruction < 32 &&
                 (cpu.PrefetchQueueCount != 0 || cpu.PendingOpcode is not null); instruction++)
                cpu.Step();
            Assert.Equal(0, cpu.PrefetchQueueCount);
            Assert.Null(cpu.PendingOpcode);
            Assert.True(cpu.Step().Cycles > 3); // Empty queue stalls for the pending transfer or a new bus fetch.
            return;
        }

        for (var instruction = 0; instruction < 32; instruction++)
        {
            cpu.Step();
            Assert.True(cpu.PrefetchQueueCount > 0 || cpu.PendingOpcode is not null);
        }
    }

    [Fact]
    public void ExactTiming_ShouldResumeAnIncompletePrefetchTransferOnTheNextInstruction()
    {
        var ram = new Ram();
        Array.Fill(ram.Memory, (byte)0x90, 0x500, 16);
        var cpu = new Cpu8086(ram, ram, exactTimingEnabled: true);
        cpu.JumpFar(0, 0x500);
        cpu.LoadPrefetchQueue([0x90, 0x90, 0x90, 0x90]);

        cpu.Step();
        Assert.Equal(1, cpu.PrefetchTransferPhase);

        cpu.Step();
        Assert.Equal(0, cpu.PrefetchTransferPhase);
    }

    [Fact]
    public void ExactTiming_UnaryMemoryWrite_ShouldCarryT4AcrossInstructionBoundaryAndSnapshot()
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0xF6; // NOT byte [DI]
        ram.Memory[0x501] = 0x15;
        ram.Memory[0x502] = 0x90; // NOP
        ram.Memory[0x600] = 0x12;
        var cpu = new Cpu8086(ram, ram, exactTimingEnabled: true);
        cpu.JumpFar(0, 0x500);
        cpu.SetRegister("DI", 0x600);

        cpu.Step();

        var trace = cpu.LastStepBusTrace.ToArray();
        var writeStart = Array.FindLastIndex(trace, entry => entry.Contains(":MEMW:T1:00600:", StringComparison.Ordinal));
        Assert.True(writeStart >= 0);
        Assert.DoesNotContain(trace.Skip(writeStart + 1), entry => entry.Contains(":T4:", StringComparison.Ordinal));
        var snapshot = cpu.Capture();
        var restored = new Cpu8086(ram, ram);
        restored.Restore(snapshot);

        cpu.Step();
        var originalTrace = cpu.LastStepBusTrace.ToArray();
        restored.Step();

        Assert.Equal(originalTrace, restored.LastStepBusTrace);
        Assert.Contains(originalTrace, entry => entry.StartsWith("0:PASV:T4:00600:", StringComparison.Ordinal));
    }

    [Fact]
    public void ExactTiming_HaltedCpu_ShouldRecordIdleTStatesWithoutAllocatingPerTState()
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0xF4; // HLT
        var cpu = new Cpu8086(ram, ram, exactTimingEnabled: true);
        cpu.JumpFar(0, 0x500);
        for (var warmup = 0; warmup < 16; warmup++) cpu.Step();

        Assert.NotEmpty(cpu.LastStepBusTrace);
        Assert.All(cpu.LastStepBusTrace, entry => Assert.Matches("^[0-9]+:PASV:Ti$", entry));

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var step = 0; step < 10_000; step++) cpu.Step();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Każdy HLT to ok. 2 takty bezczynne na cykl; tekst tworzony na bieżąco dawał ponad 40 B na takt (setki tysięcy razy na sekundę).
        Assert.True(allocated < 4096, $"Zatrzymany CPU w trybie dokładnego czasu przydziela {allocated} B na 10 000 kroków.");
    }

    [Fact]
    public void Snapshot_ShouldPreserveExactTimingPrefetchState()
    {
        var ram = new Ram();
        Array.Fill(ram.Memory, (byte)0x90, 0x500, 16);
        var cpu = new Cpu8086(ram, ram, exactTimingEnabled: true);
        cpu.JumpFar(0, 0x500);
        cpu.LoadPrefetchQueue([0x90, 0x90, 0x90, 0x90]);
        cpu.Step();
        var snapshot = cpu.Capture();

        var restored = new Cpu8086(ram, ram);
        restored.Restore(snapshot);

        Assert.True(restored.ExactTimingEnabled);
        Assert.Equal(cpu.PrefetchQueueCount, restored.PrefetchQueueCount);
        Assert.Equal(cpu.PrefetchTransferPhase, restored.PrefetchTransferPhase);
        Assert.Equal(cpu.PendingOpcode, restored.PendingOpcode);
        Assert.Equal(cpu.CopyPrefetchQueue(), restored.CopyPrefetchQueue());

        Assert.Equal(cpu.Step().Cycles, restored.Step().Cycles);
        Assert.Equal(cpu.PrefetchTransferPhase, restored.PrefetchTransferPhase);
        Assert.Equal(cpu.CopyPrefetchQueue(), restored.CopyPrefetchQueue());
    }

    [Theory]
    [MemberData(nameof(Cases8086))]
    public void Instruction_ShouldCostWhatTheIntelManualSays_On8086(string name, string setup, int setupInstructions, string measured, int expected)
    {
        var cycles = measured.Length == 0 ? MeasureLast(setup, setupInstructions) : Measure(setup, setupInstructions, measured);
        Assert.True(cycles == expected, $"{name}: {cycles} clocks, expected {expected}");
    }

    /// <summary>Wykonuje program (setupInstructions instrukcji) i mierzy następną, która leży poza nim (IRET pod wektorem INT, RETF pod celem CALL FAR).</summary>
    private static int MeasureLast(string program, int instructions, bool is8088 = false)
    {
        var ram = new Ram();
        new byte[] { 0xEA, 0x00, 0x05, 0x00, 0x00 }.CopyTo(ram.Memory, 0xFFFF0);
        Bytes(program).CopyTo(ram.Memory, 0x500);
        ram.Memory[0x180] = 0x00; ram.Memory[0x181] = 0x07; ram.Memory[0x700] = 0xCF; // INT 60h -> IRET
        ram.Memory[0x710] = 0xCB;                                                      // far target of the retf case: RETF
        var cpu = new Cpu8086(ram, ram, is8088);
        cpu.Step();
        for (var i = 0; i < instructions; i++) cpu.Step();
        // INT 60h lands on the IRET at 0000:0700; CALL FAR 0000:0007 lands on 0000:0007, so give that target a RETF too.
        ram.Memory[0x007] = 0xCB;
        return cpu.Step().Cycles;
    }
}
