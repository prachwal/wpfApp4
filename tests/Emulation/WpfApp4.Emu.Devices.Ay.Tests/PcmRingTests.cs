using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.Devices.Ay.Tests;

public sealed class PcmRingTests
{
    [Fact]
    public void WritesReadsAndClearsMatchReferenceModel()
    {
        var ring = new PcmRing(sampleRate: 44_100, capacity: 8);
        var reference = new ReferenceRing(8);
        var random = new Random(0x61);
        var destination = new short[11];

        for (var operation = 0; operation < 10_000; operation++)
        {
            switch (random.Next(5))
            {
                case 0:
                case 1:
                    var samples = new short[random.Next(0, 20)];
                    for (var i = 0; i < samples.Length; i++) samples[i] = (short)random.Next(short.MinValue, short.MaxValue + 1);
                    ring.Write(samples);
                    reference.Write(samples);
                    break;
                case 2:
                    var sample = (short)random.Next(short.MinValue, short.MaxValue + 1);
                    ring.Write(sample);
                    reference.Write([sample]);
                    break;
                case 3:
                    var length = random.Next(destination.Length + 1);
                    var actual = new short[length];
                    var expected = new short[length];
                    Assert.Equal(reference.Read(expected), ring.Read(actual));
                    Assert.Equal(expected, actual);
                    break;
                default:
                    ring.Clear();
                    reference.Clear();
                    break;
            }

            Assert.Equal(reference.Count, ring.Count);
            Assert.Equal(reference.Stats, ring.Stats);
            Assert.Equal(reference.CopyRecent(random.Next(12)), ring.CopyRecent(reference.LastCopyCount));
        }
    }

    [Fact]
    public void SpanWriteHandlesWrapAndWritesLargerThanCapacity()
    {
        var ring = new PcmRing(capacity: 4);
        ring.Write(new short[] { 1, 2, 3 });
        ring.Write(new short[] { 4, 5, 6 });

        var actual = new short[4];
        Assert.Equal(4, ring.Read(actual));
        Assert.Collection(actual, value => Assert.Equal(3, value), value => Assert.Equal(4, value),
            value => Assert.Equal(5, value), value => Assert.Equal(6, value));

        ring.Write(new short[] { 7, 8, 9, 10, 11, 12 });
        Assert.Equal(4, ring.Count);
        Assert.Equal((4L, 0L, 4), ring.Stats);
        Assert.Collection(ring.CopyRecent(4), value => Assert.Equal(9, value), value => Assert.Equal(10, value),
            value => Assert.Equal(11, value), value => Assert.Equal(12, value));
    }

    [Fact]
    public void SpscWritePreservesDropOldestAndMissingCounters()
    {
        var ring = new PcmRing(capacity: 4);
        ring.SetWriteDiagnosticsEnabled(enabled: true, reset: true);
        for (short sample = 1; sample <= 6; sample++) ring.WriteSpsc(sample);

        var destination = new short[5];
        Assert.Equal(4, ring.Read(destination));
        Assert.Collection(destination.AsSpan(0, 4).ToArray(), value => Assert.Equal((short)3, value),
            value => Assert.Equal((short)4, value), value => Assert.Equal((short)5, value), value => Assert.Equal((short)6, value));
        Assert.Equal((2L, 1L, 0), ring.Stats);
        var diagnostics = ring.GetWriteDiagnostics();
        Assert.Equal(6, diagnostics.ScalarWriteCalls);
        Assert.Equal(0, diagnostics.SpanWriteCalls);
        Assert.Equal(6, diagnostics.Samples);
    }

    [Fact]
    public async Task SingleProducerConsumerKeepsSamplesOrderedAndUncorrupted()
    {
        const int sampleCount = 60_000;
        var ring = new PcmRing(capacity: 256);
        var start = new ManualResetEventSlim();
        var producer = Task.Run(() =>
        {
            start.Wait();
            for (var i = 0; i < sampleCount; i++) ring.Write((short)(i + short.MinValue));
        });
        var diagnostics = Task.Run(() =>
        {
            start.Wait();
            while (!producer.IsCompleted)
            {
                Assert.InRange(ring.Stats.Buffered, 0, 256);
                Thread.Yield();
            }
        });

        var previous = short.MaxValue;
        var destination = new short[17];
        start.Set();
        while (!producer.IsCompleted || ring.Count > 0)
        {
            var count = ring.Read(destination);
            for (var i = 0; i < count; i++)
            {
                var sample = destination[i];
                var sequenceDistance = (ushort)(sample - previous);
                Assert.InRange(sequenceDistance, (ushort)1, (ushort)sampleCount);
                previous = sample;
            }
            if (count == 0) Thread.Yield();
        }
        await producer;
        await diagnostics;
        var statsBeforeClear = ring.Stats;
        ring.Clear();
        Assert.Equal(0, ring.Count);
        Assert.Equal(statsBeforeClear.Dropped, ring.Stats.Dropped);
        Assert.Equal(statsBeforeClear.Missing, ring.Stats.Missing);
    }

    [Fact]
    public async Task SpscWriteWithConcurrentConsumerKeepsSamplesOrderedAndUncorrupted()
    {
        const int sampleCount = 60_000;
        var ring = new PcmRing(capacity: 256);
        var start = new ManualResetEventSlim();
        var producer = Task.Run(() =>
        {
            start.Wait();
            for (var i = 0; i < sampleCount; i++) ring.WriteSpsc((short)(i + short.MinValue));
        });
        var previous = short.MaxValue;
        var destination = new short[17];
        start.Set();
        while (!producer.IsCompleted || ring.Count > 0)
        {
            var count = ring.Read(destination);
            for (var i = 0; i < count; i++)
            {
                var sequenceDistance = (ushort)(destination[i] - previous);
                Assert.InRange(sequenceDistance, (ushort)1, (ushort)sampleCount);
                previous = destination[i];
            }
            if (count == 0) Thread.Yield();
        }
        await producer;
        Assert.Equal(0, ring.Count);
        Assert.InRange(ring.Stats.Dropped, 0, sampleCount);
    }

    private sealed class ReferenceRing(int capacity)
    {
        private readonly Queue<short> _samples = new(capacity);
        private long _dropped;
        private long _missing;

        public int Count => _samples.Count;
        public (long Dropped, long Missing, int Buffered) Stats => (_dropped, _missing, Count);
        public int LastCopyCount { get; private set; }

        public void Write(ReadOnlySpan<short> samples)
        {
            foreach (var sample in samples)
            {
                if (_samples.Count == capacity)
                {
                    _samples.Dequeue();
                    _dropped++;
                }
                _samples.Enqueue(sample);
            }
        }

        public int Read(Span<short> destination)
        {
            var count = Math.Min(destination.Length, _samples.Count);
            for (var i = 0; i < count; i++) destination[i] = _samples.Dequeue();
            _missing += destination.Length - count;
            return count;
        }

        public void Clear() => _samples.Clear();

        public short[] CopyRecent(int count)
        {
            LastCopyCount = Math.Clamp(count, 0, _samples.Count);
            return _samples.TakeLast(LastCopyCount).ToArray();
        }
    }
}
