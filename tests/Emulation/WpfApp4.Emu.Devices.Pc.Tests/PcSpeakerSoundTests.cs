using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class PcSpeakerSoundTests
{
    [Fact]
    public void SilentAdvancePublishesEverySampleAsZero()
    {
        const long clockHz = 4_800_000;
        const long cycles = 40_000;
        var pit = new Pit8253();
        var ppi = new Ppi8255(ibm5150: true);
        var sound = new PcSpeakerSound(new PcSpeaker(pit, ppi), clockHz);
        ppi.Out(0x61, 0);

        sound.Advance(cycles);

        var expectedCount = (int)(cycles * PcSpeakerSound.OutputSampleRate / clockHz);
        Assert.Equal(expectedCount, sound.AvailableSamples);
        var samples = new short[expectedCount];
        Assert.Equal(expectedCount, sound.ReadSamples(samples));
        Assert.All(samples, sample => Assert.Equal(0, sample));
    }

    [Fact]
    public void SingleSampleSilence_UsesScalarPcmWrite()
    {
        var pit = new Pit8253();
        var ppi = new Ppi8255(ibm5150: true);
        var sound = new PcSpeakerSound(new PcSpeaker(pit, ppi), PcSpeakerSound.OutputSampleRate * 100L);
        sound.Pcm.SetWriteDiagnosticsEnabled(enabled: true, reset: true);

        sound.Advance(100);

        var diagnostics = sound.Pcm.GetWriteDiagnostics();
        Assert.Equal(1, diagnostics.ScalarWriteCalls);
        Assert.Equal(0, diagnostics.SpanWriteCalls);
        Assert.Equal(1, diagnostics.Samples);
        var sample = new short[1];
        Assert.Equal(1, sound.ReadSamples(sample));
        Assert.Equal((short)0, sample[0]);
    }

    [Fact]
    public void SingleSampleSilence_DoesNotAllocateAfterWarmup()
    {
        var pit = new Pit8253();
        var ppi = new Ppi8255(ibm5150: true);
        var sound = new PcSpeakerSound(new PcSpeaker(pit, ppi), PcSpeakerSound.OutputSampleRate * 100L);
        for (var i = 0; i < 1_000; i++) sound.Advance(100);

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10_000; i++) sound.Advance(100);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        Assert.Equal(0, allocated);
    }

    [Fact]
    public void ModeZeroPulse_ProducesPcm()
    {
        var pit = new Pit8253();
        var ppi = new Ppi8255(ibm5150: true);
        var sound = new PcSpeakerSound(new PcSpeaker(pit, ppi), 4_800_000);
        ppi.Out(0x61, 3);
        pit.Out(0x43, 0xB0);
        pit.Out(0x42, 40);
        pit.Out(0x42, 0);
        pit.Advance(800, sound);
        var samples = new short[7];
        sound.MixInto(samples);
        Assert.Contains(samples, sample => sample != 0);
    }

    [Fact]
    public void ModeZeroPulse_DependsOnCount_AndNotAdvanceBatchSize()
    {
        static short[] Render(byte count, bool split)
        {
            var pit = new Pit8253();
            var ppi = new Ppi8255(ibm5150: true);
            var sound = new PcSpeakerSound(new PcSpeaker(pit, ppi), 4_800_000);
            ppi.Out(0x61, 3);
            pit.Out(0x43, 0xB0);
            pit.Out(0x42, count);
            pit.Out(0x42, 0);
            if (split) for (var i = 0; i < 800; i++) pit.Advance(1, sound);
            else pit.Advance(800, sound);
            var samples = new short[7];
            Assert.Equal(samples.Length, sound.MixInto(samples));
            return samples;
        }

        var shortPulse = Render(10, false);
        Assert.Equal(shortPulse, Render(10, true));
        Assert.NotEqual(shortPulse[0], Render(20, false)[0]);
    }

    [Fact]
    public void Port61DataBit_ProducesDirectPcm_AndResetClearsHistory()
    {
        var pit = new Pit8253();
        var ppi = new Ppi8255(ibm5150: true);
        var sound = new PcSpeakerSound(new PcSpeaker(pit, ppi), 4_800_000);
        pit.Out(0x43, 0xB6); // mode 3 sets OUT2 high, even with gate closed
        pit.SetGate(2, false);
        ppi.Out(0x61, 2);
        pit.Advance(220, sound);
        ppi.Out(0x61, 0);
        pit.Advance(220, sound);
        var samples = new short[4];
        Assert.Equal(4, sound.MixInto(samples));
        Assert.True(samples[0] > 0);
        Assert.True(samples[2] < 0);
        sound.Reset();
        pit.Advance(220, sound);
        Array.Clear(samples);
        sound.MixInto(samples);
        Assert.All(samples, sample => Assert.Equal(0, sample));
    }

    [Fact]
    public void Snapshot_RestoresPartialSampleAndFilterHistory()
    {
        var pit = new Pit8253();
        var ppi = new Ppi8255(ibm5150: true);
        var sound = new PcSpeakerSound(new PcSpeaker(pit, ppi), 4_800_000);
        ppi.Out(0x61, 3);
        pit.Out(0x43, 0xB6);
        pit.Out(0x42, 40);
        pit.Out(0x42, 0);
        pit.Advance(127, sound);
        sound.MixInto(new short[1]); // host odebrał już pełną próbkę; migawka zachowuje próbkę niepełną
        var pitState = pit.CaptureState();
        var soundState = sound.CaptureState();
        var ppiState = ppi.CaptureState();
        pit.Advance(1200, sound);
        var expected = new short[11];
        sound.MixInto(expected);
        pit.RestoreState(pitState);
        ppi.RestoreState(ppiState);
        sound.RestoreState(soundState);
        pit.Advance(1200, sound);
        var actual = new short[11];
        sound.MixInto(actual);
        Assert.Equal(expected, actual);
    }
}
