using System.Diagnostics;
using Xunit.Abstractions;
using WpfApp4.Emu.Machines.Apple2;

namespace WpfApp4.Modules.Apple2.Tests;

public sealed class Apple2AudioPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void OneSecondPcmGenerationDoesNotAllocatePerSample()
    {
        Apple2Speaker speaker = new();
        long bestAllocated = long.MaxValue;
        double bestMilliseconds = double.MaxValue;
        short[] samples = new short[Apple2Speaker.SampleRate];
        for (int pass = 0; pass < 5; pass++)
        {
            speaker.Reset();
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch stopwatch = Stopwatch.StartNew();
            speaker.AdvanceToCycle(Apple2Machine.ClockHz);
            int read = speaker.ReadSamples(samples);
            stopwatch.Stop();
            bestAllocated = Math.Min(bestAllocated, GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
            bestMilliseconds = Math.Min(bestMilliseconds, stopwatch.Elapsed.TotalMilliseconds);
            Assert.InRange(read, Apple2Speaker.SampleRate - 1, Apple2Speaker.SampleRate);
        }

        output.WriteLine($"Apple II speaker PCM: {bestMilliseconds:F2} ms / one second audio, {bestAllocated} bytes allocated (best of five).");
        Assert.InRange(bestAllocated, 0, 64);
    }
}
