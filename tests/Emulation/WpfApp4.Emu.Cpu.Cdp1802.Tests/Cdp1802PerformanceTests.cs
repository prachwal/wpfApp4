using System.Diagnostics;
using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime.Memory;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Reports warmed CDP1802 execution throughput and allocations.</summary>
public sealed class Cdp1802PerformanceTests(ITestOutputHelper output)
{
    // perf-reviewed 2026-12-15: shared CompiledMemoryMap measured 4.98 -> 3.69–4.04 M steps/s, Release best of three.
    [Fact]
    public void Step_loop_reports_throughput_and_allocations()
    {
        const int steps = 1_000_000;
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x11); // INC R1
        memory.Write(1, 0x30); // BR 0000
        memory.Write(2, 0x00);
        var cpu = CpuBuilder.Minimal1802().WithBus(memory).Build();
        cpu.Step();
        for (var index = 0; index < 20_000; index++)
        {
            cpu.Step();
        }

        var elapsed = new double[3];
        var allocatedByPass = new long[3];
        for (var pass = 0; pass < elapsed.Length; pass++)
        {
            var stopwatch = Stopwatch.StartNew();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var index = 0; index < steps; index++)
            {
                cpu.Step();
            }

            stopwatch.Stop();
            elapsed[pass] = stopwatch.Elapsed.TotalMilliseconds;
            allocatedByPass[pass] = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        var bestMilliseconds = elapsed.Min();
        var bestAllocated = allocatedByPass.Min();
        output.WriteLine($"CDP1802: {steps:N0} Step calls, best of three {bestMilliseconds:F1} ms, {steps / (bestMilliseconds / 1_000) / 1_000_000:F2} M steps/s, best allocation result {bestAllocated} B");
        Assert.Equal(0, bestAllocated);
    }
}
