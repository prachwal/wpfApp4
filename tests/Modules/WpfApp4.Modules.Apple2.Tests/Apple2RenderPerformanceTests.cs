using System.Diagnostics;
using Xunit.Abstractions;
using WpfApp4.Modules.Apple2.Services;

namespace WpfApp4.Modules.Apple2.Tests;

public sealed class Apple2RenderPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void TextFrameRenderingHasNoPerFrameAllocations()
    {
        using Apple2EmulatorSession session = new();
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];

        for (int i = 0; i < 20; i++)
        {
            long version = -1;
            _ = session.TryRender(ref version, frame);
        }

        long bestAllocated = long.MaxValue;
        double bestMilliseconds = double.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch stopwatch = Stopwatch.StartNew();
            bool renderedEveryFrame = true;
            for (int i = 0; i < 2_000; i++)
            {
                long version = -1;
                renderedEveryFrame &= session.TryRender(ref version, frame);
            }
            stopwatch.Stop();
            bestAllocated = Math.Min(bestAllocated, GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
            bestMilliseconds = Math.Min(bestMilliseconds, stopwatch.Elapsed.TotalMilliseconds);
            Assert.True(renderedEveryFrame);
        }

        output.WriteLine($"Apple II text render: {bestMilliseconds:F2} ms / 2,000 frames, {bestAllocated} bytes allocated (best of five).");
        Assert.InRange(bestAllocated, 0, 64);
    }

    [Fact]
    public void LoresFrameRenderingHasNoPerFrameAllocations()
    {
        using Apple2EmulatorSession session = new();
        session.WriteMemory(0xC050, [0]);
        session.WriteMemory(0xC056, [0]);
        session.WriteMemory(0x0400, [0x12]);
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];

        for (int i = 0; i < 20; i++)
        {
            long version = -1;
            _ = session.TryRender(ref version, frame);
        }

        long bestAllocated = long.MaxValue;
        double bestMilliseconds = double.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch stopwatch = Stopwatch.StartNew();
            bool renderedEveryFrame = true;
            for (int i = 0; i < 2_000; i++)
            {
                long version = -1;
                renderedEveryFrame &= session.TryRender(ref version, frame);
            }
            stopwatch.Stop();
            bestAllocated = Math.Min(bestAllocated, GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
            bestMilliseconds = Math.Min(bestMilliseconds, stopwatch.Elapsed.TotalMilliseconds);
            Assert.True(renderedEveryFrame);
        }

        output.WriteLine($"Apple II lo-res render: {bestMilliseconds:F2} ms / 2,000 frames, {bestAllocated} bytes allocated (best of five).");
        Assert.InRange(bestAllocated, 0, 64);
    }

    [Fact]
    public void HiResFrameRenderingHasNoPerFrameAllocations()
    {
        using Apple2EmulatorSession session = new();
        session.WriteMemory(0xC050, [0]);
        session.WriteMemory(0xC057, [0]);
        session.WriteMemory(0x2000, [0x55]);
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];

        for (int i = 0; i < 20; i++)
        {
            long version = -1;
            _ = session.TryRender(ref version, frame);
        }

        long bestAllocated = long.MaxValue;
        double bestMilliseconds = double.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch stopwatch = Stopwatch.StartNew();
            bool renderedEveryFrame = true;
            for (int i = 0; i < 2_000; i++)
            {
                long version = -1;
                renderedEveryFrame &= session.TryRender(ref version, frame);
            }
            stopwatch.Stop();
            bestAllocated = Math.Min(bestAllocated, GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
            bestMilliseconds = Math.Min(bestMilliseconds, stopwatch.Elapsed.TotalMilliseconds);
            Assert.True(renderedEveryFrame);
        }

        output.WriteLine($"Apple II hi-res render: {bestMilliseconds:F2} ms / 2,000 frames, {bestAllocated} bytes allocated (best of five).");
        Assert.InRange(bestAllocated, 0, 64);
    }
}
