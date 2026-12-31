using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.Devices.Ay.Tests;

public sealed class PcmRingDiagnosticsTests
{
    [Fact]
    public void Diagnostics_AreDisabledUntilEnabled()
    {
        var ring = new PcmRing(capacity: 32);
        ring.Write((short)1);
        ring.Write(new short[] { 2, 3 });

        var stats = ring.GetWriteDiagnostics();
        Assert.Equal(0, stats.ScalarWriteCalls);
        Assert.Equal(0, stats.SpanWriteCalls);
        Assert.Equal(0, stats.Samples);
    }

    [Fact]
    public void Diagnostics_CountScalarSpanAndBoundaryBuckets()
    {
        var ring = new PcmRing(capacity: 16_384);
        ring.SetWriteDiagnosticsEnabled(true, reset: true);
        ring.Write((short)7);
        ring.Write(ReadOnlySpan<short>.Empty);
        int[] lengths = [1, 2, 8, 9, 32, 33, 128, 129, 512, 513, 2_048, 2_049, 8_192, 8_193];
        foreach (int length in lengths) ring.Write(new short[length]);

        var stats = ring.GetWriteDiagnostics();
        Assert.Equal(1, stats.ScalarWriteCalls);
        Assert.Equal(lengths.Length + 1, stats.SpanWriteCalls);
        Assert.Equal(1 + lengths.Sum(), stats.Samples);
        Assert.Collection(stats.SpanBlockHistogram,
            value => Assert.Equal(1, value), value => Assert.Equal(2, value), value => Assert.Equal(2, value),
            value => Assert.Equal(2, value), value => Assert.Equal(2, value), value => Assert.Equal(2, value),
            value => Assert.Equal(2, value), value => Assert.Equal(1, value));
    }

    [Fact]
    public void Reset_ClearsCountersAndLeavesDiagnosticsEnabled()
    {
        var ring = new PcmRing(capacity: 32);
        ring.SetWriteDiagnosticsEnabled(true, reset: true);
        ring.Write((short)1);
        ring.SetWriteDiagnosticsEnabled(true, reset: true);
        ring.Write((short)2);

        var stats = ring.GetWriteDiagnostics();
        Assert.True(ring.WriteDiagnosticsEnabled);
        Assert.Equal(1, stats.ScalarWriteCalls);
        Assert.Equal(1, stats.Samples);
    }

    [Fact]
    public void DisabledWrites_AllocateNothingAfterWarmup()
    {
        var ring = new PcmRing(capacity: 32);
        Span<short> samples = stackalloc short[4];
        for (int i = 0; i < 32; i++) { ring.Write((short)i); ring.Write(samples); }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1_000; i++) { ring.Write((short)i); ring.Write(samples); }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
