using System.Diagnostics;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Zx81.Tests;

/// <summary>
/// Hot-path benchmarks for the ZX81 machine (the <c>Cpu6502PerformanceTests</c> pattern): a timing
/// pass over real machine frames, and an allocation check that the bus/ULA fetch path plus the
/// two-tier pump (the <c>perf-reviewed</c> targets) allocate nothing — asserted on the <b>best</b>
/// of five passes, never on every pass, because other test threads add bytes to a single measurement.
/// </summary>
public sealed class Zx81PerformanceTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Performance")]
    public void Frames_ShouldRunAtReasonableSpeed()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.NmiLoopRom());
        for (int i = 0; i < 5; i++)
        {
            _ = built.Machine.Run(Zx81Machine.FrameCycles, CancellationToken.None); // warm-up
        }

        var watch = Stopwatch.StartNew();
        const int frames = 200;
        for (int i = 0; i < frames; i++)
        {
            _ = built.Machine.Run(Zx81Machine.FrameCycles, CancellationToken.None);
        }

        watch.Stop();
        double msPerFrame = watch.Elapsed.TotalMilliseconds / frames;
        output.WriteLine($"ZX81 {frames} klatek pętli NMI/R-wrap: {watch.Elapsed.TotalMilliseconds:F1} ms łącznie, {msPerFrame:F3} ms/klatkę.");
        Assert.True(msPerFrame < 10, $"frame time {msPerFrame:F3} ms");
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void UlaBusAndPumpHotPath_BestOfFive_AllocatesZeroBytes()
    {
        byte[] rom = Zx81TestMachine.MakeRom();
        rom[0x1F30] = 0x3C;
        BuiltMachine built = Zx81Machine.Create(rom);
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        bus.Cpu!.SetRegister("I", 0x0E);
        bus.Ports.Out(0x00FE, 0); // NMI tier on: the pump's accumulator branch runs every step

        RunHotPath(built, 64); // warm-up: tiered JIT, caches
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            RunHotPath(built, 4_096);
            long after = GC.GetAllocatedBytesForCurrentThread();
            best = Math.Min(best, after - before);
        }

        output.WriteLine($"Najlepszy przebieg: {best} bajtów.");
        Assert.Equal(0, best);
    }

    private static void RunHotPath(BuiltMachine built, int iterations)
    {
        // The exact per-instruction path the ROM's display routine and the pump drive: real steps
        // through the two-tier pump (NMI accumulate, R-wrap probe), NOP-injected M1 fetch pairs on
        // display bytes, scanline flushes, plus ordinary RAM and port traffic.
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        for (int i = 0; i < iterations; i++)
        {
            uint address = (uint)(Zx81Bus.RamStart + (i & 0x3FF));
            bus.Write(address, (byte)(i & 0x3F)); // bit 6 clear: display data
            bus.BeforeOpcodeFetch((ushort)(0x8000 + (i & 0x3FF)));
            _ = bus.Read((ushort)(0x8000 + (i & 0x3FF)));
            bus.AfterOpcodeFetch(0);
            bus.Ula.FlushScanline((byte)(24 - (i & 1)));
            _ = bus.Read(address);
            _ = bus.Ports.In(0xFEFE);
            _ = built.Machine.Run(1, CancellationToken.None);
        }
    }
}
