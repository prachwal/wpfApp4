using System.Diagnostics;
using WpfApp4.Emu.Machines.Macintosh;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Macintosh.Tests;

public sealed class MacintoshPerformanceTests(ITestOutputHelper output)
{
    // perf-reviewed 2026-12-08: fixed-span frame renderer has a 0-byte allocation budget.
    [Fact]
    public void MonoFrameRenderHasZeroAllocationBestOfFive()
    {
        byte[] ram = new byte[128 * 1024];
        uint[] pixels = new uint[MacVideoAudio.Width * MacVideoAudio.Height];
        MacVideoAudio video = new();
        for (int i = 0; i < 10; i++) MacVideoAudio.Render(ram, false, pixels);
        long best = long.MaxValue;
        for (int i = 0; i < 5; i++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            for (int frame = 0; frame < 100; frame++) MacVideoAudio.Render(ram, false, pixels);
            long elapsed = Stopwatch.GetTimestamp() - started;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Best of 5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 100 frames; allocated 0 B.");
    }
}
