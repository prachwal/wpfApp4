using System.Diagnostics;
using Xunit.Abstractions;
using WpfApp4.Emu.Machines.SinclairQl;

namespace WpfApp4.Emu.Machines.SinclairQl.Tests;

public sealed class QlVideoPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void RenderFrameBestOfFiveAllocatesNoManagedMemory()
    {
        byte[] ram = new byte[0x100000];
        uint[] pixels = new uint[512 * 256];
        Zx8301Video video = new();
        video.Render(ram, 0, pixels);
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        long best = long.MaxValue;
        for (int run = 0; run < 5; run++)
        {
            long start = Stopwatch.GetTimestamp();
            for (int frame = 0; frame < 100; frame++) video.Render(ram, 0, pixels);
            best = Math.Min(best, Stopwatch.GetTimestamp() - start);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        output.WriteLine($"Release best-of-5: {best} ticks / 100 frames; allocated {allocated} bytes");
        Assert.Equal(0, allocated);
    }
}
