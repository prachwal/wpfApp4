using System.Diagnostics;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Runtime;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Tests.Machines;

/// <summary>Timing-sensitive tests run alone: no other test collection runs while they measure.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PerformanceTestGroup
{
    public const string Name = "C64 performance";
}

[Collection(PerformanceTestGroup.Name)]
public sealed class C64PerformanceBenchmarkTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Performance")]
    public void C64CycleMachine_Benchmark250PalFrames_MeasureThroughputAndAllocations()
    {
        const int warmupFrames = 20;
        const int measuredFrames = 250;
        C64RegionTiming timing = C64RegionTiming.Pal;

        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms());
        built.Machine.Reset();

        // Warmup JIT
        for (int i = 0; i < warmupFrames; i++)
        {
            built.Machine.Run(timing.FrameCycles, CancellationToken.None);
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        Stopwatch sw = Stopwatch.StartNew();
        for (int i = 0; i < measuredFrames; i++)
        {
            built.Machine.Run(timing.FrameCycles, CancellationToken.None);
        }
        sw.Stop();
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();

        long totalCycles = (long)measuredFrames * timing.FrameCycles;
        double totalMs = sw.Elapsed.TotalMilliseconds;
        double msPerFrame = totalMs / measuredFrames;
        double maxFps = 1000.0 / msPerFrame;
        double effectiveMhz = (totalCycles / sw.Elapsed.TotalSeconds) / 1_000_000.0;
        long totalAllocBytes = allocAfter - allocBefore;
        double allocPerFrame = (double)totalAllocBytes / measuredFrames;

        output.WriteLine($"[C64CycleMachine 250 PAL frames] Total={totalMs:F1} ms | {msPerFrame:F2} ms/frame | MaxFPS={maxFps:F1} | Speed={effectiveMhz:F2} MHz | Alloc={totalAllocBytes} B ({allocPerFrame:F1} B/frame)");
        Assert.True(maxFps > 10.0, $"Expected > 10 FPS, got {maxFps:F1}");
    }
}
