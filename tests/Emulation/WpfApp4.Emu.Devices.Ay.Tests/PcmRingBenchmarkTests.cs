using System.Diagnostics;
using Xunit.Abstractions;
using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.Devices.Ay.Tests;

public sealed class PcmRingBenchmarkTests(ITestOutputHelper output)
{
    [Fact]
    public async Task ReportsScalarAndSpanWriteCosts()
    {
        const int trials = 5;
        int[] blockSizes = [0, 1, 4, 16, 64, 128, 256];
        var samples = new short[256];

        foreach (var capacity in new[] { 4_096, 16_384, 524_288 })
        {
            foreach (var sampleCount in new[] { capacity / 2, capacity * 4 })
            {
                foreach (var withConsumer in new[] { false, true })
                {
                    foreach (var blockSize in blockSizes)
                    {
                        var timings = new double[trials];
                        for (var trial = -1; trial < trials; trial++)
                        {
                            var ring = new PcmRing(capacity: capacity);
                            var consumerStop = 0;
                            var runConsumer = withConsumer;
                            var consumer = runConsumer ? Task.Run(() => Consume(ring, () => Volatile.Read(ref consumerStop) != 0)) : Task.CompletedTask;
                            var elapsed = MeasureWrite(ring, samples.AsSpan(0, Math.Max(1, blockSize)), sampleCount, blockSize == 0);
                            Volatile.Write(ref consumerStop, 1);
                            if (runConsumer) await consumer;

                            if (trial >= 0)
                            {
                                timings[trial] = elapsed;
                            }
                        }

                        Array.Sort(timings);
                        var median = timings[2];
                        var best = timings[0];
                        var nsPerSample = median * 1_000_000_000 / Stopwatch.Frequency / sampleCount;
                        var callsPerSecond = sampleCount / (double)Math.Max(1, blockSize) / (median / Stopwatch.Frequency);
                        var method = blockSize == 0 ? "scalar" : $"span:{blockSize}";
                        output.WriteLine($"capacity={capacity}, samples={sampleCount}, consumer={withConsumer}, method={method}, medianMs={median * 1000 / Stopwatch.Frequency:F3}, bestMs={best * 1000 / Stopwatch.Frequency:F3}, nsPerSample={nsPerSample:F2}, callsPerSecond={callsPerSecond:F0}");
                    }
                }
            }
        }
    }

    [Fact]
    public async Task ReportsSpscScalarWriteCosts()
    {
        const int trials = 5;
        foreach (var capacity in new[] { 4_096, 16_384, 524_288 })
        {
            foreach (var sampleCount in new[] { capacity / 2, capacity * 4 })
            {
                foreach (var withConsumer in new[] { false, true })
                {
                    var timings = new double[trials];
                    for (var trial = -1; trial < trials; trial++)
                    {
                        var ring = new PcmRing(capacity: capacity);
                        var consumerStop = 0;
                        var consumer = withConsumer ? Task.Run(() => Consume(ring, () => Volatile.Read(ref consumerStop) != 0)) : Task.CompletedTask;
                        var started = Stopwatch.GetTimestamp();
                        for (var i = 0; i < sampleCount; i++) ring.WriteSpsc((short)i);
                        var elapsed = Stopwatch.GetTimestamp() - started;
                        Volatile.Write(ref consumerStop, 1);
                        if (withConsumer) await consumer;
                        if (trial >= 0) timings[trial] = elapsed;
                    }

                    Array.Sort(timings);
                    var median = timings[2];
                    var best = timings[0];
                    var nsPerSample = median * 1_000_000_000 / Stopwatch.Frequency / sampleCount;
                    var callsPerSecond = sampleCount / (median / Stopwatch.Frequency);
                    output.WriteLine($"capacity={capacity}, samples={sampleCount}, consumer={withConsumer}, method=spsc-scalar, medianMs={median * 1000 / Stopwatch.Frequency:F3}, bestMs={best * 1000 / Stopwatch.Frequency:F3}, spreadMs={(timings[4] - best) * 1000 / Stopwatch.Frequency:F3}, nsPerSample={nsPerSample:F2}, callsPerSecond={callsPerSecond:F0}");
                }
            }
        }
    }

    [Fact]
    public void ScalarAndSpanWritesAllocateNothingAfterWarmup()
    {
        var ring = new PcmRing(capacity: 524_288);
        short[] samples = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        for (var i = 0; i < 10_000; i++)
        {
            ring.Write((short)i);
            ring.WriteSpsc((short)i);
            ring.Write(samples);
        }

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10_000; i++) ring.Write((short)i);
        var scalarAllocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10_000; i++) ring.WriteSpsc((short)i);
        var spscAllocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10_000; i++) ring.Write(samples);
        var spanAllocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        Assert.Equal(0, scalarAllocated);
        Assert.Equal(0, spscAllocated);
        Assert.Equal(0, spanAllocated);
        output.WriteLine($"PcmRing Write after warmup: scalar={scalarAllocated} B, spsc={spscAllocated} B, span(16)={spanAllocated} B");
    }

    private static double MeasureWrite(PcmRing ring, ReadOnlySpan<short> samples, int sampleCount, bool scalar)
    {
        if (scalar)
        {
            var value = samples[0];
            var started = Stopwatch.GetTimestamp();
            for (var i = 0; i < sampleCount; i++) ring.Write(value);
            return Stopwatch.GetTimestamp() - started;
        }

        var iterations = sampleCount / samples.Length;
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < iterations; i++) ring.Write(samples);
        return Stopwatch.GetTimestamp() - start;
    }

    private static void Consume(PcmRing ring, Func<bool> isComplete)
    {
        var buffer = new short[256];
        while (!isComplete() || ring.Count > 0)
        {
            if (ring.Read(buffer) == 0) Thread.Yield();
        }
    }
}
