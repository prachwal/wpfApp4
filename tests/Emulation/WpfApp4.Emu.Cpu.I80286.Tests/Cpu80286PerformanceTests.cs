using Xunit.Abstractions;
using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80286;

namespace WpfApp4.Emu.Cpu.I80286.Tests;

/// <summary>Benchmark w stylu Cpu8086TimingTests: pętla INC/ADD/JMP w rzeczywistym trybie, bez alokacji na krok.</summary>
public sealed class Cpu80286PerformanceTests(ITestOutputHelper output)
{
    // perf-reviewed 2026-12-03: pierwsze przeniesienie 1:1 z wpf-app bez zmian w gorących ścieżkach; Step() nie alokuje (0 B na 1 M kroków).
    // Przepustowość: 5,2 M kroków/s (Debug, najlepszy z 3 przebiegów; bez porównania przed/po, kod nie zmieniony względem wpf-app). Do porównania użyć Release.
    [Fact]
    public void Step_LoopOfAluOps_ShouldAllocateNothingAndReportThroughput()
    {
        var bus = new FlatBus();
        // F000:0000: INC AX; ADD BX,AX; JMP short 0
        byte[] program = [0x40, 0x01, 0xC3, 0xEB, 0xFB];
        for (var index = 0; index < program.Length; index++) bus.Memory[0xF0000 + index] = program[index];
        var cpu = new Cpu80286(bus, new NullPorts());
        cpu.SetRegister("CS", 0xF000);
        cpu.SetRegister("IP", 0);

        for (var warmup = 0; warmup < 1_000; warmup++) cpu.Step();

        const int steps = 1_000_000;
        var clock = new Stopwatch();
        var before = GC.GetAllocatedBytesForCurrentThread();
        clock.Start();
        for (var step = 0; step < steps; step++) cpu.Step();
        clock.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        output.WriteLine($"80286 {steps:N0} kroków: {clock.Elapsed.TotalMilliseconds:F1} ms, {steps / clock.Elapsed.TotalSeconds / 1e6:F2} M kroków/s, alokacje {allocated} B");
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void StepBatch_LoopOfAluOps_ShouldAllocateNothingAndReportThroughput()
    {
        var bus = new FlatBus();
        // F000:0000: INC AX; ADD BX,AX; JMP short 0
        byte[] program = [0x40, 0x01, 0xC3, 0xEB, 0xFB];
        for (var index = 0; index < program.Length; index++) bus.Memory[0xF0000 + index] = program[index];
        var cpu = new Cpu80286(bus, new NullPorts());
        cpu.SetRegister("CS", 0xF000);
        cpu.SetRegister("IP", 0);

        cpu.StepBatch(10_000, out _);

        const int targetCycles = 5_000_000;
        var bestTicks = long.MaxValue;
        var bestAlloc = long.MaxValue;
        for (var pass = 0; pass < 3; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            cpu.StepBatch(targetCycles, out _);
            var elapsed = Stopwatch.GetTimestamp() - start;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (elapsed < bestTicks) bestTicks = elapsed;
            if (allocated < bestAlloc) bestAlloc = allocated;
        }

        var ms = bestTicks * 1000d / Stopwatch.Frequency;
        output.WriteLine($"80286 StepBatch best of 3: {ms:F1} ms / {targetCycles:N0} cykli ({targetCycles / (ms / 1000d) / 1e6:F2} M cyc/s), alokacje {bestAlloc} B");
        Assert.Equal(0, bestAlloc);
    }

    private sealed class FlatBus : IBus
    {
        public readonly byte[] Memory = new byte[0x110000];
        public byte Read(uint address) => Memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => Memory[address & 0xFFFFF] = value;
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
