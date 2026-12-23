using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class BiuEuTests(ITestOutputHelper output)
{
    private sealed class Ram : IBus, IPortBus
    {
        public readonly byte[] Memory = new byte[0x100000];
        public byte Read(uint address) => Memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => Memory[address & 0xFFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void SignedDivideFault_ShouldReadVectorBeforeStackWrites(bool word, bool late)
    {
        var ram = new Ram();
        ram.Memory[1] = 0x04; // INT 0 -> 0000:0400
        ram.Memory[0x400] = 0x90;
        ram.Memory[0x500] = word ? (byte)0xF7 : (byte)0xF6;
        ram.Memory[0x501] = 0xFB; // IDIV BX / BL
        ram.Memory[0x502] = ram.Memory[0x503] = 0x90;
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("SS", 0); cpu.SetRegister("SP", 0x1000);
        cpu.SetRegister("BX", 1); cpu.SetRegister("DX", late ? 0 : 0x200);
        cpu.SetRegister("AX", late ? (word ? 0x8000 : 0x0080) : (word ? 0x1234 : 0x0200));
        cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(ram.Memory.AsSpan(0x500, 4));
        cpu.Step();

        var trace = cpu.LastStepBusTrace.ToArray();
        var vector = Array.FindIndex(trace, t => t.Contains(":MEMR:T1:00000:", StringComparison.Ordinal));
        Assert.True(vector >= 0);
        int[] offsets = [0, 4, 11, 15, 23, 27, 37, 41, 50, 54, 58];
        string[] buses = ["MEMR", "MEMR", "MEMR", "MEMR", "MEMW", "MEMW", "MEMW", "MEMW", "CODE", "MEMW", "MEMW"];
        for (var i = 0; i < offsets.Length; i++)
            Assert.Contains($":{buses[i]}:T1:", trace[vector + offsets[i]], StringComparison.Ordinal);
        Assert.Equal(0x0FFA, cpu.GetRegister("SP"));
        Assert.Equal(0x0400, cpu.GetRegister("IP"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImmediateMemoryAlu_ShouldAllowCodeFetchBeforeWrite(bool word)
    {
        var ram = new Ram();
        byte[] code = word ? [0x36, 0x81, 0x07, 0xE5, 0xB9, 0x90, 0x90] : [0x80, 0x40, 0x9C, 0xFA, 0x90, 0x90];
        code.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.SetRegister("SS", 0);
        cpu.SetRegister("BX", 0x800); cpu.SetRegister("SI", 0x100);
        cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(ram.Memory.AsSpan(0x500, 4));
        cpu.Step();

        var events = cpu.LastStepBusTrace.Where(t => t.Contains(":T1:", StringComparison.Ordinal)).ToArray();
        var read = Array.FindLastIndex(events, t => t.Contains(":MEMR:T1:", StringComparison.Ordinal));
        var write = Array.FindIndex(events, t => t.Contains(":MEMW:T1:", StringComparison.Ordinal));
        Assert.True(read >= 0 && write > read);
        Assert.Contains(events[(read + 1)..write], t => t.Contains(":CODE:T1:", StringComparison.Ordinal));
        var readT = int.Parse(events[read].Split(':')[0], System.Globalization.CultureInfo.InvariantCulture);
        var writeT = int.Parse(events[write].Split(':')[0], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(12, writeT - readT);
    }

    // SST 8088 v2: register MOV and TEST hand off the next opcode after the EU operation.
    [Theory]
    [InlineData(0x88, false, 2)]
    [InlineData(0x89, false, 2)]
    [InlineData(0x8A, false, 2)]
    [InlineData(0x8B, false, 2)]
    [InlineData(0x88, true, 8)]
    [InlineData(0x89, true, 8)]
    [InlineData(0x8A, true, 8)]
    [InlineData(0x8B, true, 8)]
    public void MoveRegister_ShouldFollow8088QueueHandoff(byte opcode, bool empty, int cycles)
    {
        var ram = new Ram();
        new byte[] { opcode, 0xD3, 0x90, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(empty ? [] : ram.Memory.AsSpan(0x500, 4));
        if (empty) cpu.PrimeEmptyQueueInstruction();

        Assert.Equal(cycles, cpu.Step().Cycles);
    }

    [Theory]
    [InlineData(false, 14)]
    [InlineData(true, 0)]
    public void MoveByteFromMemory_ShouldFollow8088ReadHandoff(bool empty, int cycles)
    {
        var ram = new Ram();
        new byte[] { 0x8A, 0x17, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        ram.Memory[0x600] = 0x42;
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.SetRegister("BX", 0x600);
        cpu.Jump(0x500); cpu.LoadPrefetchQueue(empty ? [] : ram.Memory.AsSpan(0x500, 4));
        if (empty) cpu.PrimeEmptyQueueInstruction();

        int actualCycles = cpu.Step().Cycles;
        // Empty-queue timing remains partial; the data transfer must still complete.
        if (cycles != 0) Assert.Equal(cycles, actualCycles);
        Assert.Equal(0x42, (cpu.GetRegister("DX") & 0xFF));
    }

    [Fact]
    public void MoveByteFromMemory_On8086_ShouldRetainExistingTiming()
    {
        var ram = new Ram();
        new byte[] { 0x8A, 0x17, 0x90, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        ram.Memory[0x600] = 0x42;
        var cpu = new Cpu8086(ram, ram, is8088: false, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.SetRegister("BX", 0x600);
        cpu.Jump(0x500); cpu.LoadPrefetchQueue(ram.Memory.AsSpan(0x500, 4));

        Assert.Equal(14, cpu.Step().Cycles);
        Assert.Equal(0x42, cpu.GetRegister("DX") & 0xFF);
    }

    [Theory]
    [InlineData(0x88, 15)]
    [InlineData(0x89, 19)]
    public void MoveToMemory_ShouldRequest8088WriteAfterRegisterTransfer(byte opcode, int cycles)
    {
        var ram = new Ram();
        new byte[] { opcode, 0x07, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.SetRegister("BX", 0x600);
        cpu.SetRegister("AX", 0x1234); cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(ram.Memory.AsSpan(0x500, 4));

        Assert.Equal(cycles, cpu.Step().Cycles);
        Assert.Equal(0x34, ram.Memory[0x600]);
        if (opcode == 0x89) Assert.Equal(0x12, ram.Memory[0x601]);
    }

    [Theory]
    [InlineData(0xF6, false, 5)]
    [InlineData(0xF7, false, 7)]
    [InlineData(0xF6, true, 12)]
    [InlineData(0xF7, true, 16)]
    public void TestRegister_ShouldFollow8088QueueHandoff(byte opcode, bool empty, int cycles)
    {
        var ram = new Ram();
        new byte[] { opcode, 0xC3, 0x16, 0x36, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(empty ? [] : ram.Memory.AsSpan(0x500, 4));
        if (empty) cpu.PrimeEmptyQueueInstruction();

        Assert.Equal(cycles, cpu.Step().Cycles);
    }

    [Theory]
    [InlineData(0x89, 2)]
    [InlineData(0xF6, 5)]
    public void RegisterOperation_On8086_ShouldRetainExistingTiming(byte opcode, int cycles)
    {
        var ram = new Ram();
        new byte[] { opcode, 0xC3, 0x16, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: false, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.Jump(0x500); cpu.LoadPrefetchQueue(ram.Memory.AsSpan(0x500, 4));
        Assert.Equal(cycles, cpu.Step().Cycles);
    }

    // SST 8088 v2 86/87: XCHG [BX] allows a code fetch between the operand read and write.
    [Theory]
    [InlineData(0x86, 23)]
    [InlineData(0x87, 31)]
    public void ExchangeMemory_ShouldScheduleReadAndWriteAroundPrefetch(byte opcode, int cycles)
    {
        var ram = new Ram();
        new byte[] { opcode, 0x07, 0x90, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        ram.Memory[0x600] = 0x41;
        ram.Memory[0x601] = 0x23;
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.SetRegister("BX", 0x600);
        cpu.SetRegister("AX", 0xABCD); cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(ram.Memory.AsSpan(0x500, 4));

        Assert.Equal(cycles, cpu.Step().Cycles);
        var trace = cpu.LastStepBusTrace.ToArray();
        int read = Array.FindIndex(trace, s => s.Contains(":MEMR:T1:00600:", StringComparison.Ordinal));
        int write = Array.FindIndex(trace, s => s.Contains(":MEMW:T1:00600:", StringComparison.Ordinal));
        Assert.True(read >= 0 && write > read, string.Join(" ", trace));
        Assert.Contains(trace.Skip(read).Take(write - read), s => s.Contains(":CODE:T1:", StringComparison.Ordinal));
        Assert.Equal(0xCD, ram.Memory[0x600]);
        Assert.Equal(opcode == 0x87 ? 0x2341 : 0xAB41, cpu.GetRegister("AX"));
    }

    [Theory]
    [InlineData(0x86)]
    [InlineData(0x87)]
    public void ExchangeMemory_On8086_ShouldRetainExistingTiming(byte opcode)
    {
        var ram = new Ram();
        new byte[] { opcode, 0x07, 0x90, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: false, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.SetRegister("BX", 0x600);
        cpu.Jump(0x500); cpu.LoadPrefetchQueue(ram.Memory.AsSpan(0x500, 4));

        Assert.Equal(22, cpu.Step().Cycles);
    }

    // Timing from SingleStepTests/8088 v2 hardware traces, including an ignored segment prefix.
    [Theory]
    [InlineData(0x74, false, false, 0x40, 2, true, 17)]
    [InlineData(0x74, true, false, 0x40, 2, true, 18)]
    [InlineData(0x74, true, false, 0, 2, false, 8)]
    [InlineData(0xE2, false, true, 0, 2, true, 21)]
    [InlineData(0xE2, true, true, 0, 2, true, 22)]
    [InlineData(0xE0, false, false, 0, 2, true, 21)]
    [InlineData(0xE0, true, true, 0x40, 2, false, 12)]
    [InlineData(0xE1, true, false, 0x40, 2, true, 18)]
    [InlineData(0xE3, true, true, 0, 2, false, 12)]
    public void RelativeBranches_ShouldAccountForQueueAndEuWork(
        byte opcode, bool empty, bool prefix, int flags, int cx, bool taken, int cycles)
    {
        var ram = new Ram();
        int pos = 0x500;
        if (prefix) ram.Memory[pos++] = 0x26;
        ram.Memory[pos++] = opcode;
        ram.Memory[pos++] = (byte)(prefix ? 0xFD : 0xFE);
        ram.Memory[pos] = ram.Memory[pos + 1] = ram.Memory[pos + 2] = 0x90;
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("CX", cx); cpu.SetRegister("FLAGS", flags);
        cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(empty ? [] : ram.Memory.AsSpan(0x500, 4));
        if (empty) cpu.PrimeEmptyQueueInstruction();

        Assert.Equal(cycles, cpu.Step().Cycles);
        Assert.Equal(taken ? 0x500 : pos, cpu.GetRegister("IP"));
        Assert.Equal(flags, cpu.GetRegister("FLAGS") & 0x40);
    }

    [Theory]
    [InlineData(0xE0, 0, 2, true)]
    [InlineData(0xE0, 0x40, 2, false)]
    [InlineData(0xE1, 0x40, 2, true)]
    [InlineData(0xE1, 0x40, 1, false)]
    public void ConditionalLoops_On8086_ShouldPreserveFlags(byte opcode, int flags, int cx, bool taken)
    {
        var ram = new Ram();
        new byte[] { opcode, 0xFE, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: false, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("CX", cx); cpu.SetRegister("FLAGS", flags);
        cpu.Jump(0x500);
        cpu.Step();
        Assert.Equal(taken ? 0x500 : 0x502, cpu.GetRegister("IP"));
        Assert.Equal(cx - 1, cpu.GetRegister("CX"));
        Assert.Equal(flags, cpu.GetRegister("FLAGS") & 0x40);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConditionalBranch_ShouldAllocateNothing_WhenWarmed(bool exact)
    {
        var ram = new Ram();
        new byte[] { 0x39, 0xC0, 0x74, 0xFC }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: exact);
        cpu.SetRegister("CS", 0); cpu.Jump(0x500);
        void Run(int steps) { for (int i = 0; i < steps; i++) cpu.Step(); }
        Run(20000);
        double best = double.MaxValue;
        long allocated = long.MaxValue;
        for (int run = 0; run < 5; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            Run(250000);
            best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        output.WriteLine($"CMP/JZ 8088 exact={exact}: {best:F2} ms, {allocated} B");
        Assert.Equal(0, allocated);
    }

    // SST 8088 v2, MOV AX,[BX], with a full or empty instruction queue.
    [Theory]
    [InlineData(false, 18)]
    [InlineData(true, 21)]
    public void MovWordFromMemory_ShouldScheduleTheReadDuringAddressCalculation(bool empty, int cycles)
    {
        var ram = new Ram();
        new byte[] { 0x8B, 0x07, 0x90, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        ram.Memory[0x600] = 0x34; ram.Memory[0x601] = 0x12;
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.SetRegister("BX", 0x600);
        cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(empty ? [] : ram.Memory.AsSpan(0x500, 4));
        if (empty) cpu.PrimeEmptyQueueInstruction();

        int actual = cpu.Step().Cycles;
        // Empty-queue startup still differs by up to two clocks from the hardware trace.
        Assert.InRange(cycles - actual, 0, empty ? 2 : 0);
        Assert.Equal(0x1234, cpu.GetRegister("AX"));
        var trace = cpu.LastStepBusTrace;
        Assert.Contains(trace, s => s.Contains(":MEMR:T1:00600:", StringComparison.Ordinal));
        Assert.Contains(trace, s => s.Contains(":MEMR:T1:00601:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MovWordFromOddAddress_ShouldLoadBothBytes(bool is8088, bool exact)
    {
        var ram = new Ram();
        new byte[] { 0x8B, 0x07, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        ram.Memory[0x601] = 0x34; ram.Memory[0x602] = 0x12;
        var cpu = new Cpu8086(ram, ram, is8088, exactTimingEnabled: exact);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.SetRegister("BX", 0x601);
        cpu.Jump(0x500);
        cpu.Step();
        Assert.Equal(0x1234, cpu.GetRegister("AX"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MovAndBranch_ShouldAllocateNothing_WhenWarmed(bool exact)
    {
        var ram = new Ram();
        new byte[] { 0x8B, 0x07, 0xEB, 0xFC }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: exact);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.SetRegister("BX", 0x600);
        cpu.Jump(0x500);
        void Run(int steps) { for (int i = 0; i < steps; i++) cpu.Step(); }
        Run(20000);
        double best = double.MaxValue;
        long allocated = long.MaxValue;
        for (int run = 0; run < 5; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            Run(250000);
            best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        output.WriteLine($"MOV/JMP 8088 exact={exact}: {best:F2} ms, {allocated} B");
        Assert.Equal(0, allocated);
    }

    [Theory]
    [InlineData(0x01)] // ADD [disp16],AX
    [InlineData(0x03)] // ADD AX,[disp16]
    [InlineData(0x39)] // CMP [disp16],AX
    [InlineData(0x3B)] // CMP AX,[disp16]
    public void DirectMemoryOperand_ShouldFinishAddressDecodeBeforeRequestingTheBus(byte opcode)
    {
        var ram = new Ram();
        new byte[] { opcode, 0x06, 0xD6, 0x12, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.Jump(0x500);
        cpu.LoadPrefetchQueue([]);
        cpu.PrimeEmptyQueueInstruction();
        cpu.Step();

        var trace = cpu.LastStepBusTrace;
        int nextFetch = Enumerable.Range(0, trace.Count).First(i => trace[i].Contains(":CODE:T1:00504:", StringComparison.Ordinal));
        int read = Enumerable.Range(0, trace.Count).First(i => trace[i].Contains(":MEMR:T1:012D6:", StringComparison.Ordinal));
        Assert.True(nextFetch < read, $"Next code fetch {nextFetch}, memory read {read}");
    }

    // SST 8088 v2 D0/D1 register shifts, with full and empty queues.
    [Theory]
    [InlineData(0xD0, false, 2)]
    [InlineData(0xD0, true, 8)]
    [InlineData(0xD1, false, 2)]
    [InlineData(0xD1, true, 8)]
    public void ShiftRegister_ShouldWaitForTheNextOpcode(byte opcode, bool empty, int cycles)
    {
        var ram = new Ram();
        new byte[] { opcode, 0xC0, 0x90, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("AX", 1); cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(empty ? [] : ram.Memory.AsSpan(0x500, 4));
        if (empty) cpu.PrimeEmptyQueueInstruction();

        Assert.Equal(cycles, cpu.Step().Cycles);
        Assert.Equal(2, cpu.GetRegister("AX"));
    }

    [Theory]
    [InlineData(0xD0)]
    [InlineData(0xD1)]
    public void ShiftRegister_On8086_ShouldRetainExistingTiming(byte opcode)
    {
        var ram = new Ram();
        new byte[] { opcode, 0xC0, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: false, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("AX", 1); cpu.Jump(0x500);

        Assert.Equal(2, cpu.Step().Cycles);
        Assert.Equal(2, cpu.GetRegister("AX"));
    }

    // SST 8088 v2 D0.4/D1.4: direct-address SHL reads before writing and permits a code fetch between them.
    [Theory]
    [InlineData(0xD0, 21)]
    [InlineData(0xD1, 29)]
    public void ShiftMemory_ShouldInterleaveCodeFetchWithReadAndWrite(byte opcode, int cycles)
    {
        var ram = new Ram();
        new byte[] { opcode, 0x26, 0x89, 0xD9, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        ram.Memory[0xD989] = 0x41;
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(ram.Memory.AsSpan(0x500, 4));

        int actual = cpu.Step().Cycles;
        var trace = cpu.LastStepBusTrace.ToArray();
        Assert.True(actual == cycles, $"{actual} vs {cycles}: {string.Join(" ", trace)}");
        int read = Array.FindIndex(trace, s => s.Contains(":MEMR:T1:0D989:", StringComparison.Ordinal));
        int fetch = Array.FindIndex(trace, s => s.Contains(":CODE:T1:00505:", StringComparison.Ordinal));
        int write = Array.FindIndex(trace, s => s.Contains(":MEMW:T1:0D989:", StringComparison.Ordinal));
        Assert.True(read >= 0 && fetch > read && write > fetch, string.Join(" ", trace));
        Assert.Equal(0x82, ram.Memory[0xD989]);
    }

    // SST 8088 D0/D1 direct address, initially empty queue: displacement fetch precedes the operand read.
    [Theory]
    [InlineData(0xD0, 30)]
    [InlineData(0xD1, 38)]
    public void ShiftMemory_WithEmptyQueue_ShouldWaitForDisplacement(byte opcode, int cycles)
    {
        var ram = new Ram();
        new byte[] { opcode, 0x26, 0x89, 0xD9, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        ram.Memory[0xD989] = 0x41;
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.Jump(0x500);
        cpu.LoadPrefetchQueue([]);
        cpu.PrimeEmptyQueueInstruction();

        Assert.Equal(cycles, cpu.Step().Cycles);
        var trace = cpu.LastStepBusTrace.ToArray();
        int fetch = Array.FindIndex(trace, s => s.Contains(":CODE:T1:00504:", StringComparison.Ordinal));
        int read = Array.FindIndex(trace, s => s.Contains(":MEMR:T1:0D989:", StringComparison.Ordinal));
        int write = Array.FindIndex(trace, s => s.Contains(":MEMW:T1:0D989:", StringComparison.Ordinal));
        Assert.True(fetch >= 0 && read > fetch && write > read, string.Join(" ", trace));
        Assert.Equal(0x82, ram.Memory[0xD989]);
    }

    [Fact]
    public void ShiftMemory_On8086_ShouldRetainExistingBusTiming()
    {
        var ram = new Ram();
        new byte[] { 0xD1, 0x26, 0x89, 0xD9, 0x90, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        ram.Memory[0xD989] = 0x41;
        var cpu = new Cpu8086(ram, ram, is8088: false, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.Jump(0x500);

        Assert.Equal(29, cpu.Step().Cycles);
        var trace = cpu.LastStepBusTrace.ToArray();
        int read = Array.FindIndex(trace, s => s.Contains(":MEMR:T1:0D989:", StringComparison.Ordinal));
        int write = Array.FindIndex(trace, s => s.Contains(":MEMW:T1:0D989:", StringComparison.Ordinal));
        Assert.True(read >= 0 && write > read, string.Join(" ", trace));
        Assert.DoesNotContain(trace.Skip(read).Take(write - read), s => s.Contains(":CODE:T1:", StringComparison.Ordinal));
        Assert.Equal(0x82, ram.Memory[0xD989]);
    }

    // SST 8088 v2 register-immediate ALU traces, with full and empty queues.
    [Theory]
    [InlineData(0x80, false, 4)]
    [InlineData(0x80, true, 12)]
    [InlineData(0x81, false, 7)]
    [InlineData(0x81, true, 16)]
    [InlineData(0x83, false, 4)]
    [InlineData(0x83, true, 12)]
    public void ImmediateAluRegister_ShouldWaitForTheNextOpcode(byte opcode, bool empty, int cycles)
    {
        var ram = new Ram();
        new byte[] { opcode, 0xC7, 0x13, 0xF3, 0x90, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(empty ? [] : ram.Memory.AsSpan(0x500, 4));
        if (empty) cpu.PrimeEmptyQueueInstruction();

        Assert.Equal(cycles, cpu.Step().Cycles);
        Assert.Equal(opcode == 0x81 ? 0x504 : 0x503, cpu.GetRegister("IP"));
    }

    // SST 8088 v2 direct-address immediate ALU traces.
    [Theory]
    [InlineData(0x80, 0x06, 23)]
    [InlineData(0x80, 0x3E, 17)]
    [InlineData(0x81, 0x06, 33)]
    [InlineData(0x81, 0x3E, 25)]
    [InlineData(0x83, 0x06, 31)]
    [InlineData(0x83, 0x3E, 21)]
    public void ImmediateAluMemory_ShouldScheduleReadAndWrite(byte opcode, byte modrm, int cycles)
    {
        var ram = new Ram();
        new byte[] { opcode, modrm, 0x89, 0xD9, 0x34, 0x12, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(ram.Memory.AsSpan(0x500, 4));

        int actual = cpu.Step().Cycles;
        var trace = cpu.LastStepBusTrace.ToArray();
        Assert.True(actual == cycles, $"{actual} vs {cycles}: {string.Join(" ", trace)}");
        int read = Array.FindIndex(trace, s => s.Contains(":MEMR:T1:0D989:", StringComparison.Ordinal));
        int fetch = Array.FindIndex(trace, s => s.Contains(":CODE:T1:00505:", StringComparison.Ordinal));
        int write = Array.FindIndex(trace, s => s.Contains(":MEMW:T1:0D989:", StringComparison.Ordinal));
        Assert.True(read >= 0 && fetch > read, string.Join(" ", trace));
        if (modrm == 0x06) Assert.True(write > fetch, string.Join(" ", trace));
        else Assert.Equal(-1, write);
    }

    [Theory]
    [InlineData(0x80, 23)]
    [InlineData(0x81, 31)]
    [InlineData(0x83, 31)]
    public void ImmediateAluMemory_On8086_ShouldRetainExistingTiming(byte opcode, int cycles)
    {
        var ram = new Ram();
        new byte[] { opcode, 0x06, 0x89, 0xD9, 0x34, 0x12, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: false, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.Jump(0x500);
        Assert.Equal(cycles, cpu.Step().Cycles);
    }

    [Theory]
    [InlineData(0x80)]
    [InlineData(0x81)]
    [InlineData(0x83)]
    public void ImmediateAluRegister_On8086_ShouldKeepItsOwnTiming(byte opcode)
    {
        var ram = new Ram();
        new byte[] { opcode, 0xC7, 0x01, 0x00, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: false, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DI", 0x10); cpu.Jump(0x500);

        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(opcode == 0x80 ? 0x10 : 0x11, cpu.GetRegister("DI"));
        if (opcode == 0x80) Assert.Equal(1, cpu.GetRegister("BH"));
    }

    // SST 8088 v2: the final PUSH write overlaps the next opcode handoff.
    [Theory]
    [InlineData(0x50, true, 15, 8)]
    [InlineData(0x50, false, 14, 7)]
    [InlineData(0x58, true, 12, 4)]
    [InlineData(0x58, false, 13, 5)]
    public void StackRegister_ShouldFollowBusTrace(byte opcode, bool fullQueue, int cycles, int transferStart)
    {
        var ram = new Ram();
        new byte[] { opcode, 0x90, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("SS", 0); cpu.SetRegister("SP", 0x1000);
        cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(fullQueue ? ram.Memory.AsSpan(0x500, 4) : []);
        if (!fullQueue) cpu.PrimeEmptyQueueInstruction();

        Assert.Equal(cycles, cpu.Step().Cycles);
        string bus = opcode == 0x50 ? "MEMW" : "MEMR";
        string address = opcode == 0x50 ? "00FFE" : "01000";
        Assert.Contains(cpu.LastStepBusTrace, s => s.StartsWith($"{transferStart}:{bus}:T1:{address}:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0x50, 11)]
    [InlineData(0x58, 9)]
    public void StackRegister_On8086_ShouldRetainExistingTiming(byte opcode, int cycles)
    {
        var ram = new Ram();
        new byte[] { opcode, 0x90, 0x90, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: false, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("SS", 0); cpu.SetRegister("SP", 0x1000);
        cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(ram.Memory.AsSpan(0x500, 6));
        Assert.Equal(cycles, cpu.Step().Cycles);
    }

    [Fact]
    public void PushPopSegment_ShouldAllowPrefetchBeforeStackTransfers()
    {
        var ram = new Ram();
        new byte[] { 0x06, 0x07, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x1000); cpu.SetRegister("ES", 0x1234);
        cpu.Jump(0x500);
        cpu.LoadPrefetchQueue([]);
        cpu.PrimeEmptyQueueInstruction();
        cpu.Step();
        var push = cpu.LastStepBusTrace.ToArray();
        cpu.Step();
        var pop = cpu.LastStepBusTrace.ToArray();

        int write = Array.FindIndex(push, s => s.Contains(":MEMW:T1:00FFE:", StringComparison.Ordinal));
        int fetch = Array.FindIndex(push, s => s.Contains(":CODE:T1:00502:", StringComparison.Ordinal));
        int read = Array.FindIndex(pop, s => s.Contains(":MEMR:T1:00FFE:", StringComparison.Ordinal));
        int nextFetch = Array.FindIndex(pop, s => s.Contains(":CODE:T1:00503:", StringComparison.Ordinal));
        Assert.True(fetch >= 0 && write > fetch, string.Join(" ", push));
        Assert.True(nextFetch >= 0 && read > nextFetch, string.Join(" ", pop));
        Assert.Equal(0x1234, cpu.GetRegister("ES"));
        Assert.Equal(0x1000, cpu.GetRegister("SP"));
    }

    [Theory]
    [InlineData(0xAC)]
    [InlineData(0xAD)]
    public void Lods_ShouldHandOffTheSourceReadToTheBus(byte opcode)
    {
        var ram = new Ram();
        new byte[] { opcode, 0x90, 0x90, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.SetRegister("SI", 0x600);
        cpu.Jump(0x500);
        cpu.LoadPrefetchQueue([]);
        cpu.PrimeEmptyQueueInstruction();
        cpu.Step();
        var trace = cpu.LastStepBusTrace.ToArray();
        int read = Array.FindIndex(trace, s => s.Contains(":MEMR:T1:00600:", StringComparison.Ordinal));
        Assert.True(read >= 0 && trace[read].StartsWith("5:", StringComparison.Ordinal), string.Join(" ", trace));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AddMemory_ShouldLeaveExecutionTimeBetweenReadAndWrite(bool is8088)
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0x00; // ADD [BX],AL
        ram.Memory[0x501] = 0x07;
        ram.Memory[0x502] = 0x90;
        ram.Memory[0x600] = 3;
        var cpu = new Cpu8086(ram, ram, is8088, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("BX", 0x600);
        cpu.SetRegister("AX", 2);
        cpu.Jump(0x500);
        cpu.Step();

        var trace = cpu.LastStepBusTrace;
        int read = Enumerable.Range(0, trace.Count).First(i => trace[i].Contains(":MEMR:T1:", StringComparison.Ordinal));
        int write = Enumerable.Range(0, trace.Count).First(i => trace[i].Contains(":MEMW:T1:", StringComparison.Ordinal));
        Assert.True(write - read >= 11, $"Read-to-write distance: {write - read}");
        Assert.Contains(":PASV:T3:00600:05", trace[^1], StringComparison.Ordinal);
        Assert.Equal(5, ram.Memory[0x600]);

        cpu.Step();
        Assert.Contains(":PASV:T4:00600:", cpu.LastStepBusTrace[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShiftLeft_MultipleSteps_ShouldSetOverflowFromLastShift(bool word)
    {
        var ram = new Ram();
        var cpu = new Cpu8086(ram, ram, is8088: true);
        cpu.SetRegister("FLAGS", 0x0800);
        if (word) Assert.Equal((ushort)0, cpu.ExecuteShift16(4, 0x8000, 2));
        else Assert.Equal((byte)0, cpu.ExecuteShift8(4, 0x80, 2));
        Assert.Equal(0, cpu.GetRegister("FLAGS") & 0x0800);
    }

    [Theory]
    [InlineData(0, 0x40, true)]  // ROL
    [InlineData(1, 0x01, true)]  // ROR
    [InlineData(2, 0x40, true)]  // RCL
    [InlineData(3, 0x01, true)]  // RCR
    [InlineData(5, 0x80, false)] // SHR
    [InlineData(7, 0x80, false)] // SAR
    public void VariableShift_On8088_ShouldExposeHardwareOverflow(int op, int value, bool overflow)
    {
        var ram = new Ram();
        var cpu = new Cpu8086(ram, ram, is8088: true);
        cpu.SetRegister("FLAGS", 0x0800);
        cpu.ExecuteShift8(op, (byte)value, 2);
        Assert.Equal(overflow, (cpu.GetRegister("FLAGS") & 0x0800) != 0);
        cpu.SetRegister("FLAGS", 0x0800);
        // Right rotations shift a low bit into the high bit.
        cpu.ExecuteShift16(op, op is 1 or 3 ? (ushort)value : (ushort)(value << 8), 2);
        Assert.Equal(overflow, (cpu.GetRegister("FLAGS") & 0x0800) != 0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    public void VariableShift_On8086_ShouldRetainExistingOverflowPolicy(int op)
    {
        var ram = new Ram();
        var cpu = new Cpu8086(ram, ram, is8088: false);
        cpu.SetRegister("FLAGS", 0x0800);
        cpu.ExecuteShift8(op, 0x40, 2);
        Assert.NotEqual(0, cpu.GetRegister("FLAGS") & 0x0800);
        cpu.ExecuteShift16(op, 0x4000, 2);
        Assert.NotEqual(0, cpu.GetRegister("FLAGS") & 0x0800);
    }

    // Register operands and saved arithmetic flags from SST 8088 v2 divide-error vectors.
    [Theory]
    [InlineData(0xF6, 0xF1, 0xD92D, 0x3498, 0xE950, 0xB15D, 0xF8D7, 0x0080)]
    [InlineData(0xF7, 0xF1, 0x7B00, 0xA99B, 0x841C, 0x17F2, 0xF493, 0x0010)]
    [InlineData(0xF6, 0xFB, 0x6122, 0x7125, 0x3A24, 0xFF2C, 0xF843, 0x0014)]
    [InlineData(0xF7, 0xFB, 0x3215, 0xECC1, 0x20BC, 0xFD12, 0xF4D7, 0x0004)]
    [InlineData(0xF6, 0xFB, 0x35F4, 0x6745, 0xC376, 0x7542, 0xF8C6, 0x0004)]
    [InlineData(0xF7, 0xFB, 0x8312, 0x6D6F, 0x1F14, 0x8C28, 0xF013, 0x0094)]
    public void DivideFault_ShouldSaveCordFlags(
        byte opcode, byte modrm, int ax, int dx, int cx, int bx, int flags, int expected)
    {
        var ram = new Ram();
        ram.Memory[0x500] = opcode;
        ram.Memory[0x501] = modrm;
        var cpu = new Cpu8086(ram, ram, is8088: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("SS", 0); cpu.SetRegister("SP", 0x8000);
        cpu.SetRegister("AX", ax); cpu.SetRegister("DX", dx); cpu.SetRegister("CX", cx);
        cpu.SetRegister("BX", bx); cpu.SetRegister("FLAGS", flags);
        cpu.Jump(0x500);
        cpu.Step();

        Assert.Equal(0x7FFA, cpu.GetRegister("SP"));
        int saved = ram.Memory[0x7FFE] | ram.Memory[0x7FFF] << 8;
        Assert.Equal(expected, saved & 0x08D5);
    }

    [Fact]
    public void AamZero_ShouldSaveZeroSubtractionFlags()
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0xD4;
        ram.Memory[0x501] = 0;
        var cpu = new Cpu8086(ram, ram, is8088: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("SS", 0); cpu.SetRegister("SP", 0x8000);
        cpu.SetRegister("FLAGS", 0xF0D6);
        cpu.Jump(0x500);
        cpu.Step();
        int saved = ram.Memory[0x7FFE] | ram.Memory[0x7FFF] << 8;
        Assert.Equal(0x0044, saved & 0x08D5);
    }

    [Theory]
    [InlineData(false, false, 17, 12)]
    [InlineData(true, false, 18, 13)]
    [InlineData(false, true, 17, 12)]
    [InlineData(true, true, 22, 17)]
    public void ShortJump_ShouldFetchTargetAfterFlush(bool empty, bool prefix, int cycles, int targetT1)
    {
        var ram = new Ram();
        int pos = 0x500;
        if (prefix) ram.Memory[pos++] = 0x3E;
        ram.Memory[pos++] = 0xEB;
        ram.Memory[pos] = 0x0F;
        int target = pos + 1 + 0x0F;
        ram.Memory[target] = 0x90;
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0);
        cpu.Jump(0x500);
        if (empty)
        {
            cpu.LoadPrefetchQueue([]);
            cpu.PrimeEmptyQueueInstruction();
        }
        else cpu.LoadPrefetchQueue(ram.Memory.AsSpan(0x500, 4));

        Assert.Equal(cycles, cpu.Step().Cycles);
        Assert.Equal(target, cpu.GetRegister("IP"));
        Assert.StartsWith($"{targetT1}:CODE:T1:{target:X5}:", cpu.LastStepBusTrace[targetT1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 8)]
    public void EmptyQueue_ShouldStartWithFetchAtT2(bool prefix, int cycles)
    {
        var ram = new Ram();
        ram.Memory[0x500] = prefix ? (byte)0x3E : (byte)0x90;
        ram.Memory[0x501] = 0x90;
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0);
        cpu.Jump(0x500);
        cpu.LoadPrefetchQueue([]);
        cpu.PrimeEmptyQueueInstruction();

        Assert.Equal(cycles, cpu.Step().Cycles);
        Assert.StartsWith("0:CODE:T2:", cpu.LastStepBusTrace[0], StringComparison.Ordinal);
        Assert.StartsWith($"{cycles - 1}:CODE:T1:", cpu.LastStepBusTrace[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyQueue_ShouldPrefetchAfterTheOpcodeBeingFetched()
    {
        var ram = new Ram();
        new byte[] { 0xB8, 0x34, 0x12, 0x31, 0xDB, 0x89, 0xD9, 0x90 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0);
        cpu.Jump(0x500);
        cpu.LoadPrefetchQueue([]);
        cpu.PrimeEmptyQueueInstruction();
        var fetches = new List<string>();
        for (var step = 0; step < 3; step++)
        {
            cpu.Step();
            fetches.AddRange(cpu.LastStepBusTrace.Where(t => t.Contains(":CODE:T1:", StringComparison.Ordinal)));
        }
        Assert.True(fetches.Count >= 3);
        for (var index = 0; index < fetches.Count; index++)
            Assert.Contains($":CODE:T1:{0x502 + index:X5}:", fetches[index], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, 0x16, 0x69, 77)]
    [InlineData(false, 0xA1, 0x4B, 78)]
    [InlineData(true, 0x6A, 0xCF, 79)]
    [InlineData(true, 0x23, 0x1D, 82)]
    public void Aam_ShouldUseTheDivisionMicrocodeTiming(bool empty, byte al, byte divisor, int cycles)
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0xD4;
        ram.Memory[0x501] = divisor;
        ram.Memory[0x502] = ram.Memory[0x503] = 0x90;
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("AX", al);
        cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(empty ? [] : ram.Memory.AsSpan(0x500, 4));
        if (empty) cpu.PrimeEmptyQueueInstruction();

        Assert.Equal(cycles, cpu.Step().Cycles);
        Assert.Equal((al / divisor << 8) | (al % divisor), cpu.GetRegister("AX"));
    }

    [Theory]
    [InlineData(false, 77)]
    [InlineData(true, 80)]
    public void AamZeroDivisor_ShouldUseTheEarlyFaultTiming(bool empty, int cycles)
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0xD4;
        ram.Memory[0x501] = 0;
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0); cpu.SetRegister("SS", 0); cpu.SetRegister("SP", 0x1000);
        cpu.Jump(0x500);
        cpu.LoadPrefetchQueue(empty ? [] : ram.Memory.AsSpan(0x500, 4));
        if (empty) cpu.PrimeEmptyQueueInstruction();

        Assert.Equal(cycles, cpu.Step().Cycles);
        Assert.Equal(0x0FFA, cpu.GetRegister("SP"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AamAndBranch_ShouldAllocateNothing_WhenWarmed(bool exact)
    {
        var ram = new Ram();
        new byte[] { 0xD4, 0x0A, 0xEB, 0xFC }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: exact);
        cpu.SetRegister("CS", 0); cpu.Jump(0x500);
        void Run(int steps) { for (int i = 0; i < steps; i++) cpu.Step(); }
        Run(20000);
        double best = double.MaxValue;
        long allocated = long.MaxValue;
        for (int run = 0; run < 5; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            Run(250000);
            best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        output.WriteLine($"AAM/JMP 8088 exact={exact}: {best:F2} ms, {250000000 / best:F0} steps/s, {allocated} B");
        Assert.Equal(0, allocated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddAndBranch_ShouldAllocateNothing_WhenWarmed(bool exact)
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0x00; ram.Memory[0x501] = 0x07; // ADD [BX],AL
        ram.Memory[0x502] = 0xEB; ram.Memory[0x503] = 0xFC; // JMP 0500
        var cpu = new Cpu8086(ram, ram, is8088: true, exactTimingEnabled: exact);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.SetRegister("BX", 0x600);
        cpu.Jump(0x500);
        void Run(int steps) { for (int i = 0; i < steps; i++) cpu.Step(); }
        Run(20000);
        double best = double.MaxValue;
        long allocated = long.MaxValue;
        for (int run = 0; run < 5; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            Run(250000);
            best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        output.WriteLine($"8088 exact={exact}: {best:F2} ms, {250000000 / best:F0} steps/s, {allocated} B");
        Assert.Equal(0, allocated);
    }
}
