using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.X68000;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.X68000.Tests;

public sealed class X68000PerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void BusAdvanceBestOfFiveAllocatesZeroBytes()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        for (int i = 0; i < 10_000; i++) bus.Advance(10);
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < 1_000_000; i++) bus.Advance(10);
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Release best-of-five bus.Advance(10): {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 1M calls, 0 B allocated.");
    }

    [Fact]
    public void TvramRenderBestOfFiveAllocatesZeroBytes()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        uint[] frame = new uint[X68000Profile.Width * X68000Profile.Height];
        X68000TextVideo.Render(bus, frame);
        X68000TextVideo.Render(bus, frame);
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            X68000TextVideo.Render(bus, frame);
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Release best-of-five TVRAM render: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 1024x1024 frame, 0 B allocated.");
    }
}
