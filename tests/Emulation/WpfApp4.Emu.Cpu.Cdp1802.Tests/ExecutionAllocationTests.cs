using System.Runtime.InteropServices;
using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Memory;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Allocation checks for warmed execution without an observer.</summary>
public sealed class ExecutionAllocationTests
{
    private readonly ITestOutputHelper output;

    public ExecutionAllocationTests(ITestOutputHelper output) => this.output = output;

    [Fact]
    public void Step_allocates_no_managed_memory_after_warmup()
    {
        const int cycles = 40000;
        var cpu = CreateCpu();
        cpu.Step(); // INIT is outside the measurement.
        for (var index = 0; index < cycles; index++)
        {
            cpu.Step();
        }

        var previousRegister = cpu.State.Registers[1];
        var previousClocks = cpu.State.TotalClocks;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < cycles; index++)
        {
            cpu.Step();
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Report("Step", cycles, allocated);
        Assert.Equal(0, allocated);
        Assert.Equal(previousClocks + (cycles * 8L), cpu.State.TotalClocks);
        Assert.Equal(unchecked((ushort)(previousRegister + (cycles / 4))), cpu.State.Registers[1]);
        Assert.Equal((ushort)0, cpu.State.Registers[0]);
        Assert.Null(cpu.State.Trap);
    }

    [Fact]
    public void Run_allocates_no_managed_memory_after_warmup()
    {
        const int runs = 10000;
        var cpu = CreateCpu();
        cpu.Step();
        for (var index = 0; index < runs; index++)
        {
            cpu.Run(32);
        }

        var previousRegister = cpu.State.Registers[1];
        var previousClocks = cpu.State.TotalClocks;
        var executedClocks = 0L;
        var unexpectedStatus = false;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < runs; index++)
        {
            var result = cpu.Run(32);
            executedClocks += result.Clocks;
            unexpectedStatus |= result.Status != StepStatus.BudgetExhausted;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Report("Run(32)", runs, allocated);
        Assert.Equal(0, allocated);
        Assert.False(unexpectedStatus);
        Assert.Equal(runs * 32L, executedClocks);
        Assert.Equal(previousClocks + executedClocks, cpu.State.TotalClocks);
        Assert.Equal(unchecked((ushort)(previousRegister + runs)), cpu.State.Registers[1]);
        Assert.Equal((ushort)0, cpu.State.Registers[0]);
        Assert.Null(cpu.State.Trap);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mixed_program_with_alu_long_branch_and_output_allocates_nothing(bool extended)
    {
        const int iterations = 2000;
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        byte[] program = [0xF8, 0x42, 0xFC, 0x01, 0x61, 0xC0, 0x00, 0x00];
        for (ushort index = 0; index < program.Length; index++)
        {
            memory.Write(index, program[index]);
        }

        var io = new CountingIo();
        var dma = new StubDma();
        var builder = extended ? CpuBuilder.Cdp1805Ac() : CpuBuilder.Cdp1802();
        if (extended)
        {
            builder.WithInternalRam(0x8000);
        }

        var cpu = builder.WithBus(memory).WithIo(io).WithDma(dma).Build();
        cpu.Step();
        cpu.State.X = 2;
        cpu.State.Registers[2] = 0x2000;
        if (extended)
        {
            cpu.State.Counter = 250;
            cpu.State.CounterHolding = 250;
            cpu.State.CounterMode = CounterTimerMode.Timer;
            cpu.State.CounterInterruptEnable = false;
        }

        for (var index = 0; index < iterations; index++)
        {
            cpu.Run(72);
        }

        var previousWrites = io.Writes;
        var previousPointer = cpu.State.Registers[2];
        var previousClocks = cpu.State.TotalClocks;
        var previousCounter = cpu.State.Counter;
        var executedClocks = 0L;
        var unexpectedStatus = false;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < iterations; index++)
        {
            var result = cpu.Run(72);
            executedClocks += result.Clocks;
            unexpectedStatus |= result.Status != StepStatus.BudgetExhausted;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
#if DEBUG
        const string configuration = "Debug";
#else
        const string configuration = "Release";
#endif
        output.WriteLine($"Runtime: {RuntimeInformation.FrameworkDescription}; configuration: {configuration}; preset: {(extended ? "Cdp1805Ac, timer active" : "Cdp1802")}; Hardware; observer: none");
        output.WriteLine($"Program: F8 42 FC 01 61 C0 00 00; {iterations} Run(72); allocated: {allocated} bytes");
        Assert.Equal(0, allocated);
        Assert.False(unexpectedStatus);
        Assert.Equal(iterations * 72L, executedClocks);
        Assert.Equal(previousClocks + executedClocks, cpu.State.TotalClocks);
        Assert.Equal(previousWrites + iterations, io.Writes);
        Assert.Equal(unchecked((ushort)(previousPointer + iterations)), cpu.State.Registers[2]);
        Assert.Equal((byte)0x43, cpu.State.D);
        Assert.Equal((ushort)0, cpu.State.Registers[0]);
        Assert.Null(cpu.State.Trap);
        if (extended)
        {
            Assert.NotEqual(previousCounter, cpu.State.Counter);
            Assert.Equal(CounterTimerMode.Timer, cpu.State.CounterMode);
        }
    }

    private static Cpu CreateCpu()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x11); // INC R1
        memory.Write(1, 0x30); // BR 0000
        memory.Write(2, 0x00);
        return CpuBuilder.Minimal1802().WithBus(memory).Build();
    }

    private void Report(string operation, int iterations, long allocated)
    {
#if DEBUG
        const string configuration = "Debug";
#else
        const string configuration = "Release";
#endif
        output.WriteLine($"Runtime: {RuntimeInformation.FrameworkDescription}; configuration: {configuration}; preset: Minimal1802; profile: Hardware; observer: none");
        output.WriteLine($"Program: 11 30 00 (INC R1; BR 0000); {operation}: {iterations} iterations; allocated: {allocated} bytes");
    }

    private sealed class CountingIo : IPortBus
    {
        public int Writes { get; private set; }

        public byte In(ushort port) => 0;

        public void Out(ushort port, byte value) => Writes++;
    }

    private sealed class StubDma : IDmaBus
    {
        public byte ReadInput() => 0;

        public void WriteOutput(byte value)
        {
        }
    }
}
