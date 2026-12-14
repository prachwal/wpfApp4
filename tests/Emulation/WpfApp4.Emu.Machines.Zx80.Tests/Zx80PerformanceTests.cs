using System.Diagnostics;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Zx80.Tests;

/// <summary>
/// Hot-path benchmarks for the ZX80 machine (the <c>Cpu6502PerformanceTests</c> pattern): a timing
/// pass over real machine frames, and an allocation check that the bus/ULA fetch path (the
/// <c>perf-reviewed</c> targets) allocates nothing — asserted on the <b>best</b> of five passes,
/// never on every pass, because other test threads add bytes to a single measurement.
/// </summary>
public sealed class Zx80PerformanceTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Performance")]
    public void Frames_ShouldRunAtReasonableSpeed()
    {
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.HaltLoopRom());
        for (int i = 0; i < 5; i++)
        {
            _ = built.Machine.Run(Zx80Machine.FrameCycles, CancellationToken.None); // warm-up
        }

        var watch = Stopwatch.StartNew();
        const int frames = 200;
        for (int i = 0; i < frames; i++)
        {
            _ = built.Machine.Run(Zx80Machine.FrameCycles, CancellationToken.None);
        }

        watch.Stop();
        double msPerFrame = watch.Elapsed.TotalMilliseconds / frames;
        output.WriteLine($"ZX80 {frames} klatek HALT-pętli: {watch.Elapsed.TotalMilliseconds:F1} ms łącznie, {msPerFrame:F3} ms/klatkę.");
        Assert.True(msPerFrame < 10, $"frame time {msPerFrame:F3} ms");
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void UlaAndBusHotPath_BestOfFive_AllocatesZeroBytes()
    {
        byte[] rom = Zx80TestMachine.MakeRom();
        rom[0x0F30] = 0x3C;
        BuiltMachine built = Zx80Machine.Create(rom);
        Zx80Bus bus = Zx80TestMachine.Bus(built);
        bus.Cpu!.SetRegister("I", 0x0E);

        RunHotPath(bus, 64); // warm-up: tiered JIT, caches
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            RunHotPath(bus, 4_096);
            long after = GC.GetAllocatedBytesForCurrentThread();
            best = Math.Min(best, after - before);
        }

        output.WriteLine($"Najlepszy przebieg: {best} bajtów.");
        Assert.Equal(0, best);
    }

    private static void RunHotPath(Zx80Bus bus, int iterations)
    {
        // The exact per-fetch path the ROM's display routine drives: read, NOP-injected M1 fetch
        // pair (bus read inside the window), scanline flush, plus ordinary RAM traffic.
        for (int i = 0; i < iterations; i++)
        {
            uint address = (uint)(Zx80Bus.RamStart + (i & 0x3FF));
            bus.Write(address, (byte)(i & 0x3F)); // bit 6 clear: display data
            bus.BeforeOpcodeFetch((ushort)(0x8000 + (i & 0x3FF)));
            _ = bus.Read((ushort)(0x8000 + (i & 0x3FF)));
            bus.AfterOpcodeFetch(0);
            bus.Ula.FlushScanline((byte)(24 - (i & 1)));
            _ = bus.Read(address);
            _ = bus.Ports.In(0xFEFE);
        }
    }
}
