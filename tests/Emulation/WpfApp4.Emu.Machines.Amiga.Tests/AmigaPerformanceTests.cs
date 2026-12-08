using System.Diagnostics;
using WpfApp4.Emu.Machines.Amiga;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

// Alone: a collection triggered by another test skews the per-thread allocation counter.
[CollectionDefinition(nameof(AmigaPerformanceTests), DisableParallelization = true)]
[Collection(nameof(AmigaPerformanceTests))]
public sealed class AmigaPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void DeniseBitplaneRenderBestOfFiveAllocatesZeroBytes()
    {
        AmigaDenise denise = new(); byte[] ram = new byte[AmigaProfile.ChipRamBytes];
        denise.WriteRegister(0x100, 0x1000); denise.WriteRegister(0x0E2, 0x1000);
        for (int warm = 0; warm < 3; warm++) RenderFrame(denise, ram);
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(); long start = Stopwatch.GetTimestamp();
            for (int frame = 0; frame < 3; frame++) RenderFrame(denise, ram);
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated); best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Release best-of-5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 3 rendered frames, 0 B allocated.");
    }
    private static void RenderFrame(AmigaDenise denise, byte[] ram)
    { for (int line = 0; line < AmigaProfile.Height; line++) denise.RenderScanline(ram, line); }
}
