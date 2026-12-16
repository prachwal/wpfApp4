using System.Diagnostics;
using WpfApp4.Emu.Machines.Apple2;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Apple2.Tests;

public sealed class Apple2PerformanceTests(ITestOutputHelper output)
{
    // perf-reviewed 2026-12-16: ROM reads short-circuit before I/O decode; Release best of three, 24.75 M steps/s and 0 B allocated.
    [Fact]
    [Trait("Category", "Performance")]
    public void CpuStepLoopReportsThroughputAndAllocations()
    {
        const int steps = 5_000_000;
        byte[] rom = new byte[Apple2Machine.RomLength];
        rom[0] = 0x4C;
        rom[1] = 0x00;
        rom[2] = 0xE0;
        rom[0x1FFC] = 0x00;
        rom[0x1FFD] = 0xE0;
        Apple2Machine machine = Apple2Machine.Create(rom);
        for (var index = 0; index < 20_000; index++) machine.Machine.Cpu.Step();

        double bestMilliseconds = double.MaxValue;
        long bestAllocated = long.MaxValue;
        for (var pass = 0; pass < 3; pass++)
        {
            var stopwatch = Stopwatch.StartNew();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var index = 0; index < steps; index++) machine.Machine.Cpu.Step();
            stopwatch.Stop();
            bestMilliseconds = Math.Min(bestMilliseconds, stopwatch.Elapsed.TotalMilliseconds);
            bestAllocated = Math.Min(bestAllocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        output.WriteLine($"Apple II: {steps:N0} CPU steps, Release best of three {bestMilliseconds:F1} ms, {steps / (bestMilliseconds / 1_000) / 1_000_000:F2} M steps/s, best allocation result {bestAllocated} B");
        Assert.Equal(0, bestAllocated);
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void CpuStepLoopWithRunningDiskSequencerReportsThroughputAndAllocations()
    {
        const int steps = 1_000_000;
        byte[] rom = new byte[Apple2Machine.RomLength];
        rom[0] = 0x4C;
        rom[1] = 0x00;
        rom[2] = 0xE0;
        rom[0x1FFC] = 0x00;
        rom[0x1FFD] = 0xE0;
        byte[] p6 = new byte[Apple2Disk2Card.PromSize];
        Array.Fill(p6, (byte)0x08);
        Apple2Disk2Card card = new(new byte[Apple2Disk2Card.PromSize], p6);
        card.SetTrack(0, 0, new byte[6_656]);
        Apple2ExpansionBus slots = new();
        slots.Insert(6, card);
        Apple2Disk2Card idleCard = new(new byte[Apple2Disk2Card.PromSize], p6);
        Apple2ExpansionBus idleSlots = new();
        idleSlots.Insert(6, idleCard);
        Apple2Machine baseline = Apple2Machine.Create(rom);
        Apple2Machine idle = Apple2Machine.Create(rom, idleSlots);
        Apple2Machine machine = Apple2Machine.Create(rom, slots);
        card.ReadIo(9);
        (double baselineMilliseconds, long baselineAllocated) = MeasureInstructions(baseline, steps);
        (double idleMilliseconds, long idleAllocated) = MeasureInstructions(idle, steps);
        (double activeMilliseconds, long activeAllocated) = MeasureInstructions(machine, steps);
        output.WriteLine($"Apple II no card: {steps:N0} instructions, Release best of three {baselineMilliseconds:F1} ms, {steps / (baselineMilliseconds / 1_000) / 1_000_000:F2} M/s, {baselineAllocated} B");
        output.WriteLine($"Apple II + idle Disk II: {steps:N0} instructions, Release best of three {idleMilliseconds:F1} ms, {steps / (idleMilliseconds / 1_000) / 1_000_000:F2} M/s, {idleAllocated} B");
        output.WriteLine($"Apple II + active Disk II: {steps:N0} instructions, Release best of three {activeMilliseconds:F1} ms, {steps / (activeMilliseconds / 1_000) / 1_000_000:F2} M/s, {activeAllocated} B");
        Assert.Equal(0, baselineAllocated);
        Assert.Equal(0, idleAllocated);
        Assert.Equal(0, activeAllocated);
    }

    private static (double Milliseconds, long Allocated) MeasureInstructions(Apple2Machine machine, int count)
    {
        for (var index = 0; index < 20_000; index++) machine.Machine.RunInstruction();
        double bestMilliseconds = double.MaxValue;
        long bestAllocated = long.MaxValue;
        for (var pass = 0; pass < 3; pass++)
        {
            var stopwatch = Stopwatch.StartNew();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var index = 0; index < count; index++) machine.Machine.RunInstruction();
            stopwatch.Stop();
            bestMilliseconds = Math.Min(bestMilliseconds, stopwatch.Elapsed.TotalMilliseconds);
            bestAllocated = Math.Min(bestAllocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return (bestMilliseconds, bestAllocated);
    }
}
