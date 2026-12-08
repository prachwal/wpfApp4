using System.Diagnostics;
using WpfApp4.Emu.Machines.AtariSt;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.AtariSt.Tests;

public sealed class AtariStPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void ShifterFrameRenderHasZeroAllocationBestOfFive()
    {
        AtariStShifter shifter = new();
        byte[] ram = new byte[1024 * 1024];
        uint[] frame = new uint[AtariStShifter.Width * AtariStShifter.Height];
        shifter.Render(ram, frame);
        long best = long.MaxValue;
        long allocated = 0;
        for (int sample = 0; sample < 5; sample++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int frameIndex = 0; frameIndex < 20; frameIndex++) shifter.Render(ram, frame);
            long elapsed = Stopwatch.GetTimestamp() - start;
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (elapsed < best) best = elapsed;
        }
        double milliseconds = Stopwatch.GetElapsedTime(0, best).TotalMilliseconds;
        output.WriteLine($"Best of 5: {milliseconds:F3} ms / 20 Shifter frames; allocated {allocated} B.");
        Assert.Equal(0, allocated);
    }
}
