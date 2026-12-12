using System.Diagnostics;
using Xunit.Abstractions;
using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Machines.Nes.Tests;

/// <summary>Timing-sensitive tests run alone: no other test collection runs while they measure.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class NesPerformanceTestGroup
{
    public const string Name = "NES performance";
}

/// <summary>
/// Run in Release for the numbers: <c>dotnet test tests/Emulation/WpfApp4.Emu.Machines.Nes.Tests -c Release --filter Category=Performance</c>.
/// The allocation check holds in Debug too; the speed check only applies to an optimised build.
/// </summary>
[Collection(NesPerformanceTestGroup.Name)]
public sealed class NesPerformanceBenchmarkTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Performance")]
    public void Ntsc_Cpu_Ppu_Bus_Loop_Allocates_Nothing_And_Measures_Throughput()
    {
        var timing = NesRegionTiming.Ntsc;
        var machine = NesMachine.Create(NesProfile.All[0], NesMachineTests.NmiCounterRom());
        var bus = machine.Bus;
        long warmup = (long)timing.WarmupCpuCycles * timing.CpuDivisor;
        RunUntil(machine, warmup + 100);
        bus.Write(0x2000, 0x80); // NMI on: the loop includes the NMI handler once per frame

        const int warmupFrames = 10;
        const int runs = 5;
        const int measuredFrames = 120;
        RunUntil(machine, bus.MasterClock + (warmupFrames * timing.MasterClocksPerFrame));

        double bestMs = double.MaxValue;
        long allocated = 0;
        for (int run = 0; run < runs; run++)
        {
            long end = bus.MasterClock + (measuredFrames * timing.MasterClocksPerFrame);
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            long t0 = Stopwatch.GetTimestamp();
            RunUntil(machine, end);
            double elapsedMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            allocated += GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            bestMs = Math.Min(bestMs, elapsedMs);
        }

        double msPerFrame = bestMs / measuredFrames;
        double cpuMhz = measuredFrames * timing.MasterClocksPerFrame / (double)timing.CpuDivisor / (bestMs / 1000.0) / 1_000_000.0;
        output.WriteLine($"[NES NTSC, {measuredFrames} frames, best of {runs}] {msPerFrame:F3} ms/frame | {1000.0 / msPerFrame:F0} FPS | {cpuMhz:F1} MHz CPU | alloc {allocated} B");

        Assert.Equal(0, allocated);
#if !DEBUG
        Assert.True(1000.0 / msPerFrame > 60.0, $"Expected more than 60 FPS, got {1000.0 / msPerFrame:F0}");
#endif
    }

    /// <summary>
    /// <c>StepFrame</c> on a program that renders with sprites, plays all five channels and does an OAM DMA every frame: the whole
    /// machine loop, the audio resampler included, allocates nothing. Prints the time per frame with and without the audio sink
    /// (same method, so the cost of the sink shows).
    /// </summary>
    [Fact]
    [Trait("Category", "Performance")]
    public void StepFrame_With_Audio_Allocates_Nothing_And_Measures_Sink_Cost()
    {
        double withSink = MeasureStepFrame(sinkAttached: true, out long allocatedWith);
        double withoutSink = MeasureStepFrame(sinkAttached: false, out long allocatedWithout);
        output.WriteLine($"[NES NTSC StepFrame, 120 frames, best of 5] with audio sink {withSink:F3} ms/frame, without {withoutSink:F3} ms/frame | alloc {allocatedWith} B / {allocatedWithout} B");

        Assert.Equal(0, allocatedWith);
        Assert.Equal(0, allocatedWithout);
    }

    private static double MeasureStepFrame(bool sinkAttached, out long allocated)
    {
        var machine = NesMachine.Create(NesProfile.All[0], NesMachineTests.StateTestRom());
        if (!sinkAttached)
        {
            machine.Bus.Apu.Sink = null;
        }

        var drain = new short[4096];
        for (int i = 0; i < 14; i++)
        {
            machine.StepFrame(); // the setup code, then rendering and sound on
        }

        double best = double.MaxValue;
        allocated = 0;
        for (int run = 0; run < 5; run++)
        {
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            long t0 = Stopwatch.GetTimestamp();
            for (int frame = 0; frame < 120; frame++)
            {
                machine.StepFrame();
                machine.Audio.ReadSamples(drain); // the host's audio thread, so the ring does not fill up
            }

            best = Math.Min(best, Stopwatch.GetElapsedTime(t0).TotalMilliseconds / 120);
            allocated += GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        }

        return best;
    }

    /// <summary>Background rendering on (a pattern in CHR RAM, a palette, $2001 = $0A): the per-dot render path must allocate nothing.</summary>
    [Fact]
    [Trait("Category", "Performance")]
    public void Ppu_Frame_Allocates_Nothing() => MeasurePpuFrame(0x0A, false, "background rendering on");

    /// <summary>Background and 64 sprites on ($2001 = $1E, sprites spread so that up to 8 share a line): evaluation, fetches and plotting allocate nothing.</summary>
    [Fact]
    [Trait("Category", "Performance")]
    public void Ppu_Frame_With_Sprites_Allocates_Nothing() => MeasurePpuFrame(0x1E, true, "background and 64 sprites on");

    private void MeasurePpuFrame(byte mask, bool sprites, string label)
    {
        var timing = NesRegionTiming.Ntsc;
        var machine = NesMachine.Create(NesProfile.All[0], NesMachineTests.NmiCounterRom());
        var bus = machine.Bus;
        RunUntil(machine, ((long)timing.WarmupCpuCycles * timing.CpuDivisor) + 100);
        bus.Write(0x2006, 0x00);
        bus.Write(0x2006, 0x00);
        for (int i = 0; i < 16; i++)
        {
            bus.Write(0x2007, (byte)(i < 8 ? 0xAA : 0x33)); // tile 0: a two-plane stripe pattern
        }

        bus.Write(0x2006, 0x3F);
        bus.Write(0x2006, 0x00);
        foreach (byte colour in new byte[] { 0x0F, 0x16, 0x2A, 0x30, 0x0F, 0x16, 0x2A, 0x30, 0x0F, 0x16, 0x2A, 0x30, 0x0F, 0x16, 0x2A, 0x30, 0x0F, 0x11, 0x21, 0x31 })
        {
            bus.Write(0x2007, colour);
        }

        if (sprites)
        {
            bus.Write(0x2003, 0x00);
            for (int i = 0; i < 64; i++)
            {
                bus.Write(0x2004, (byte)(10 + ((i / 8) * 28))); // y: 8 rows of 8 sprites
                bus.Write(0x2004, 0x00);                          // tile 0
                bus.Write(0x2004, (byte)(i & 3));                 // palette
                bus.Write(0x2004, (byte)((i % 8) * 30));          // x
            }
        }

        bus.Write(0x2006, 0x00);
        bus.Write(0x2006, 0x00);
        bus.Write(0x2000, 0x80);
        bus.Write(0x2001, mask);

        const int warmupFrames = 3;
        const int runs = 5;
        const int measuredFrames = 120;
        RunUntil(machine, bus.MasterClock + (warmupFrames * timing.MasterClocksPerFrame));

        double bestMs = double.MaxValue;
        long allocated = 0;
        for (int run = 0; run < runs; run++)
        {
            long end = bus.MasterClock + (measuredFrames * timing.MasterClocksPerFrame);
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            long t0 = Stopwatch.GetTimestamp();
            RunUntil(machine, end);
            double elapsedMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            allocated += GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            bestMs = Math.Min(bestMs, elapsedMs);
        }

        double msPerFrame = bestMs / measuredFrames;
        output.WriteLine($"[NES NTSC, {label}, {measuredFrames} frames, best of {runs}] {msPerFrame:F3} ms/frame | {1000.0 / msPerFrame:F0} FPS | alloc {allocated} B");

        Assert.Equal(0, allocated);
        Assert.NotEqual(0u, bus.Ppu.Frame[0]);
#if !DEBUG
        Assert.True(1000.0 / msPerFrame > 60.0, $"Expected more than 60 FPS, got {1000.0 / msPerFrame:F0}");
#endif
    }

    private static void RunUntil(NesMachine machine, long masterClock)
    {
        while (machine.Bus.MasterClock < masterClock)
        {
            machine.Cpu.Step();
        }
    }
}
