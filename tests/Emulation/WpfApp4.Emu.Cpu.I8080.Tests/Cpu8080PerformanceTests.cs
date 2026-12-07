using System.Diagnostics;
using System.Globalization;
using WpfApp4.Emu.Abstractions;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.I8080.Tests;

public sealed class Cpu8080PerformanceTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Performance")]
    public void Step_ShouldMeasureThroughputAndAllocations()
    {
        const int instructionCount = 1_000_000;
        var bus = new BenchmarkBus();
        bus.Write(0, 0xC3); // JMP 0000h: a deterministic, steady 10 T-state loop.
        var cpu = new Cpu8080(bus, new EmptyPorts());

        for (var warmup = 0; warmup < 10; warmup++)
        {
            cpu.Reset();
            for (var i = 0; i < instructionCount; i++)
                cpu.Step();
        }

        var best = TimeSpan.MaxValue;
        long bestAllocated = 0;
        var sampleTimes = new double[5];
        var stopwatch = new Stopwatch();
        for (var sample = 0; sample < 5; sample++)
        {
            var startCycles = cpu.TotalCycles;
            var startPc = cpu.ProgramCounter;
            var before = GC.GetAllocatedBytesForCurrentThread();
            stopwatch.Restart();
            for (var i = 0; i < instructionCount; i++)
                cpu.Step();
            stopwatch.Stop();

            var sampleAllocated = GC.GetAllocatedBytesForCurrentThread() - before;
            sampleTimes[sample] = stopwatch.Elapsed.TotalMilliseconds;
            Assert.Equal(startPc, cpu.ProgramCounter);
            Assert.Equal(instructionCount * 10L, cpu.TotalCycles - startCycles);
            if (stopwatch.Elapsed < best)
            {
                best = stopwatch.Elapsed;
                bestAllocated = sampleAllocated;
            }
        }

        output.WriteLine($"8080 {instructionCount:N0} JMP instructions: best of 5 = {best.TotalMilliseconds:F1} ms, samples [{string.Join(", ", sampleTimes.Select(time => time.ToString("F1", CultureInfo.InvariantCulture)))}] ms, allocations {bestAllocated:N0} B");
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void Step_ShouldMeasureMixedInstructionLoop()
    {
        const int loopCount = 1_000;
        const int instructionCount = 2 + loopCount * 1_277;
        const long expectedCycles = 20 + loopCount * 9_962L;
        var bus = new BenchmarkBus();
        byte[] program =
        [
            0x21, 0x00, 0x80,       // LXI H,8000h
            0x36, 0x01,             // MVI M,01h
            0x06, 0xFF,             // loop: MVI B,FFh
            0x7E,                   // body: MOV A,M
            0x86,                   // ADD M
            0x34,                   // INR M
            0x05,                   // DCR B
            0xC2, 0x07, 0x00,       // JNZ body
            0xC3, 0x05, 0x00,       // JMP loop
        ];
        for (var i = 0; i < program.Length; i++)
            bus.Write((uint)i, program[i]);

        var cpu = new Cpu8080(bus, new EmptyPorts());
        for (var warmup = 0; warmup < 10; warmup++)
        {
            cpu.Reset();
            for (var i = 0; i < instructionCount; i++)
                cpu.Step();
        }
        var best = TimeSpan.MaxValue;
        long bestAllocated = 0;
        var sampleTimes = new double[5];
        var stopwatch = new Stopwatch();
        for (var sample = 0; sample < 5; sample++)
        {
            cpu.Reset();
            var startCycles = cpu.TotalCycles;
            var before = GC.GetAllocatedBytesForCurrentThread();
            stopwatch.Restart();
            for (var i = 0; i < instructionCount; i++)
                cpu.Step();
            stopwatch.Stop();

            var sampleAllocated = GC.GetAllocatedBytesForCurrentThread() - before;
            sampleTimes[sample] = stopwatch.Elapsed.TotalMilliseconds;
            Assert.Equal(0x0005u, cpu.ProgramCounter);
            Assert.Equal(0, cpu.GetRegister("B"));
            Assert.Equal(expectedCycles, cpu.TotalCycles - startCycles);
            if (stopwatch.Elapsed < best)
            {
                best = stopwatch.Elapsed;
                bestAllocated = sampleAllocated;
            }
        }

        output.WriteLine($"8080 mixed loop, {instructionCount:N0} instructions: best of 5 = {best.TotalMilliseconds:F1} ms, samples [{string.Join(", ", sampleTimes.Select(time => time.ToString("F1", CultureInfo.InvariantCulture)))}] ms, allocations {bestAllocated:N0} B");
    }

    private sealed class BenchmarkBus : IBus
    {
        private readonly byte[] _memory = new byte[65536];

        public byte Read(uint address) => _memory[address & 0xFFFF];

        public void Write(uint address, byte value) => _memory[address & 0xFFFF] = value;
    }

    private sealed class EmptyPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;

        public void Out(ushort port, byte value) { }
    }
}
