using System.Diagnostics;
using WpfApp4.Emu.Abstractions.Chips;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Devices.Pc.Tests;

public sealed class PcmProducerBenchmarkTests(ITestOutputHelper output)
{
    private const long ClockHz = 1_193_182;
    private const int AdvanceCycles = 4_096;
    private const int AdvanceCount = 512;
    private const int DrainEvery = 64;

    private sealed class SilentDma : ISoundBlasterDma
    {
        public bool ReadByte(out byte value, out bool terminalCount)
        {
            value = 0;
            terminalCount = false;
            return false;
        }
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void ReportsPcPcmProducerBaselines()
    {
        PrimeJit();
        WriteResult("Covox scalar reference", MeasureScalarCovox);
        WriteResult("Covox", MeasureCovox);
        WriteResult("PC speaker silence", MeasurePcSpeakerSilence);
        WriteSingleSampleSpeakerResult();
        WriteResult("SoundBlaster", MeasureSoundBlaster);
    }

    [Fact]
    public void CovoxAndSoundBlasterAdvanceAllocateNothingAfterWarmup()
    {
        var covox = new Covox(ClockHz);
        var soundBlaster = new SoundBlaster(ClockHz, new SilentDma(), () => { });
        for (var i = 0; i < 10_000; i++)
        {
            covox.Advance(100);
            soundBlaster.Advance(100);
        }

        var covoxAllocated = MeasureAllocations(() => covox.Advance(100));
        var soundBlasterAllocated = MeasureAllocations(() => soundBlaster.Advance(100));

        Assert.Equal(0, covoxAllocated);
        Assert.Equal(0, soundBlasterAllocated);
        output.WriteLine($"PCM producer Advance after warmup: Covox={covoxAllocated} B, SoundBlaster={soundBlasterAllocated} B");
    }

    private static long MeasureAllocations(Action action)
    {
        long best = long.MaxValue;
        for (var pass = 0; pass < 5; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 10_000; i++) action();
            best = Math.Min(best, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return best;
    }

    private static void PrimeJit()
    {
        var covox = new Covox(ClockHz);
        var soundBlaster = new SoundBlaster(ClockHz, new SilentDma(), () => { });
        var pit = new Pit8253();
        var ppi = new Ppi8255(ibm5150: true);
        var speaker = new PcSpeakerSound(new PcSpeaker(pit, ppi), ClockHz);
        speaker.Advance(AdvanceCycles * AdvanceCount);
        for (var i = 0; i < AdvanceCount; i++)
        {
            covox.Advance(AdvanceCycles);
            soundBlaster.Advance(AdvanceCycles);
        }
    }

    private void WriteResult(string producer, Func<(long Ticks, int Samples, long Dropped)> measure)
    {
        var elapsed = new long[5];
        var samples = 0;
        for (var trial = -1; trial < elapsed.Length; trial++)
        {
            var result = measure();
            Assert.Equal(0, result.Dropped);
            if (trial >= 0)
            {
                elapsed[trial] = result.Ticks;
                samples = result.Samples;
            }
        }

        Array.Sort(elapsed);
        var median = elapsed[2];
        output.WriteLine($"{producer}: advances={AdvanceCount}, cycles={AdvanceCount * AdvanceCycles}, samples={samples}, medianMs={median * 1000.0 / Stopwatch.Frequency:F3}, bestMs={elapsed[0] * 1000.0 / Stopwatch.Frequency:F3}, spreadMs={(elapsed[4] - elapsed[0]) * 1000.0 / Stopwatch.Frequency:F3}, samplesPerSecond={samples / (median / (double)Stopwatch.Frequency):F0}");
    }

    private static (long Ticks, int Samples, long Dropped) MeasureCovox()
    {
        var device = new Covox(ClockHz);
        device.Advance(1_000);
        var buffer = new short[16_384];
        var totalSamples = 0;
        long ticks = 0;
        for (var batch = 0; batch < AdvanceCount / DrainEvery; batch++)
        {
            var started = Stopwatch.GetTimestamp();
            for (var i = 0; i < DrainEvery; i++) device.Advance(AdvanceCycles);
            ticks += Stopwatch.GetTimestamp() - started;
            var available = device.AvailableSamples;
            totalSamples += device.ReadSamples(buffer.AsSpan(0, available));
        }
        return (ticks, totalSamples, device.AudioStats.Dropped);
    }

    private static (long Ticks, int Samples, long Dropped) MeasurePcSpeakerSilence()
    {
        var pit = new Pit8253();
        var ppi = new Ppi8255(ibm5150: true);
        var device = new PcSpeakerSound(new PcSpeaker(pit, ppi), ClockHz);
        ppi.Out(0x61, 0);
        device.Advance(1_000);
        var buffer = new short[16_384];
        var totalSamples = device.ReadSamples(buffer.AsSpan(0, device.AvailableSamples));
        long ticks = 0;
        for (var batch = 0; batch < AdvanceCount / DrainEvery; batch++)
        {
            var started = Stopwatch.GetTimestamp();
            for (var i = 0; i < DrainEvery; i++) device.Advance(AdvanceCycles);
            ticks += Stopwatch.GetTimestamp() - started;
            var available = device.AvailableSamples;
            totalSamples += device.ReadSamples(buffer.AsSpan(0, available));
        }
        return (ticks, totalSamples, 0);
    }

    private void WriteSingleSampleSpeakerResult()
    {
        const int advances = 10_000;
        var elapsed = new long[5];
        var samples = 0;
        for (var trial = -1; trial < elapsed.Length; trial++)
        {
            var pit = new Pit8253();
            var ppi = new Ppi8255(ibm5150: true);
            var device = new PcSpeakerSound(new PcSpeaker(pit, ppi), PcSpeakerSound.OutputSampleRate * 100L);
            ppi.Out(0x61, 0);
            var started = Stopwatch.GetTimestamp();
            for (var i = 0; i < advances; i++) device.Advance(100);
            var ticks = Stopwatch.GetTimestamp() - started;
            if (trial >= 0) elapsed[trial] = ticks;
            samples = device.AvailableSamples;
        }

        Array.Sort(elapsed);
        output.WriteLine($"PC speaker silence (one sample/Advance): advances={advances}, samples={samples}, medianMs={elapsed[2] * 1000.0 / Stopwatch.Frequency:F3}, bestMs={elapsed[0] * 1000.0 / Stopwatch.Frequency:F3}, spreadMs={(elapsed[4] - elapsed[0]) * 1000.0 / Stopwatch.Frequency:F3}, samplesPerSecond={samples / (elapsed[2] / (double)Stopwatch.Frequency):F0}");
    }

    private static (long Ticks, int Samples, long Dropped) MeasureScalarCovox()
    {
        var device = new ScalarCovoxReference(ClockHz);
        device.Advance(1_000);
        var buffer = new short[16_384];
        var totalSamples = 0;
        long ticks = 0;
        for (var batch = 0; batch < AdvanceCount / DrainEvery; batch++)
        {
            var started = Stopwatch.GetTimestamp();
            for (var i = 0; i < DrainEvery; i++) device.Advance(AdvanceCycles);
            ticks += Stopwatch.GetTimestamp() - started;
            var available = device.AudioStats.Buffered;
            totalSamples += device.Read(buffer.AsSpan(0, available));
        }
        return (ticks, totalSamples, device.AudioStats.Dropped);
    }

    private static (long Ticks, int Samples, long Dropped) MeasureSoundBlaster()
    {
        var device = new SoundBlaster(ClockHz, new SilentDma(), () => { });
        device.Advance(1_000);
        var buffer = new short[16_384];
        var totalSamples = 0;
        long ticks = 0;
        for (var batch = 0; batch < AdvanceCount / DrainEvery; batch++)
        {
            var started = Stopwatch.GetTimestamp();
            for (var i = 0; i < DrainEvery; i++) device.Advance(AdvanceCycles);
            ticks += Stopwatch.GetTimestamp() - started;
            var available = device.AudioStats.Buffered;
            totalSamples += device.MixInto(buffer.AsSpan(0, available));
        }
        return (ticks, totalSamples, device.AudioStats.Dropped);
    }

}
