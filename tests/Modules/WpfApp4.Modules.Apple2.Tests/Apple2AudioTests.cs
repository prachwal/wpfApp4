using System.IO;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Modules.Apple2.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Apple2.Tests;

public sealed class Apple2AudioTests
{
    [Fact]
    public void SpeakerProducesExpectedToneAndFiniteClick()
    {
        Apple2Speaker speaker = new();
        const int halfPeriodCycles = Apple2Machine.ClockHz / 880;
        for (long cycle = 0; cycle <= Apple2Machine.ClockHz; cycle += halfPeriodCycles)
            speaker.Toggle(cycle);
        speaker.AdvanceToCycle(Apple2Machine.ClockHz + halfPeriodCycles);
        short[] samples = new short[Apple2Speaker.SampleRate];
        int count = speaker.ReadSamples(samples);

        string path = Path.Combine(Path.GetTempPath(), $"apple2-tone-{Guid.NewGuid():N}.wav");
        try
        {
            using (WavStreamRecorder recorder = new())
            {
                recorder.Start(path, Apple2Speaker.SampleRate);
                recorder.WriteSamples(samples.AsSpan(0, count));
                recorder.Stop();
            }
            byte[] wave = File.ReadAllBytes(path);
            Assert.Equal(count * sizeof(short), BitConverter.ToInt32(wave, 40));
            short[] wavSamples = new short[count];
            Buffer.BlockCopy(wave, 44, wavSamples, 0, count * sizeof(short));
            samples = wavSamples;
        }
        finally
        {
            File.Delete(path);
        }

        int crossings = 0;
        for (int i = 1; i < count; i++)
            if ((samples[i - 1] < 0 && samples[i] >= 0) || (samples[i - 1] >= 0 && samples[i] < 0)) crossings++;
        Assert.InRange(crossings / 2, 430, 450);

        speaker.Reset();
        speaker.Toggle(0);
        speaker.AdvanceToCycle(Apple2Machine.ClockHz);
        count = speaker.ReadSamples(samples);
        Assert.True(Math.Abs(samples[0]) > 1_000);
        Assert.True(Math.Abs(samples[count - 1]) < 100);

        short[] mutedOutput = new short[count];
        samples.AsSpan(0, count).CopyTo(mutedOutput);
        WinMmPcmPlayer.ApplyVolume(mutedOutput, volumePercent: 80, muted: true);
        Assert.All(mutedOutput, sample => Assert.Equal((short)0, sample));
        Assert.True(Math.Abs(samples[0]) > 1_000);
    }

    [Fact]
    public void CpuSoftSwitchAccessesProduceCycleTimedPcmTone()
    {
        byte[] rom = new byte[Apple2Machine.RomLength];
        byte[] code = [0xA2, 0xFF, 0xAD, 0x30, 0xC0, 0xA0, 0xFF, 0x88, 0xD0, 0xFD, 0xCA, 0xD0, 0xF5, 0x4C, 0x02, 0xE0];
        code.CopyTo(rom, 0);
        rom[0x1FFC] = 0x00;
        rom[0x1FFD] = 0xE0;
        Apple2Speaker speaker = new();
        Apple2Machine machine = Apple2Machine.Create(rom, speakerClick: speaker.Toggle);
        _ = machine.Machine.Run(Apple2Machine.ClockHz, CancellationToken.None);
        speaker.AdvanceToCycle(machine.Machine.Cpu.TotalCycles);
        short[] samples = new short[Apple2Speaker.SampleRate];
        int count = speaker.ReadSamples(samples);

        int crossings = 0;
        for (int i = 1; i < count; i++)
            if ((samples[i - 1] < 0 && samples[i] >= 0) || (samples[i - 1] >= 0 && samples[i] < 0)) crossings++;
        Assert.InRange(crossings / 2, 350, 450);
    }

    [Fact]
    public void SpeakerSoftSwitchUsesCpuCycleAndCassetteSwitchRemainsIndependent()
    {
        long cycle = 123;
        long speakerCycle = -1;
        byte[] rom = new byte[Apple2Bus.RomLength];
        Apple2CassetteInterface cassette = new();
        Apple2Bus bus = new(rom, speakerClick: value => speakerCycle = value, cassette: cassette);
        bus.SetCycleSource(() => cycle);

        bus.Write(0xC030, 0);
        Assert.Equal(cycle, speakerCycle);
        Assert.False(cassette.OutputLevel);
        bus.Peek(0xC030);
        Assert.Equal(cycle, speakerCycle);
        bus.Write(0xC020, 0);
        Assert.True(cassette.OutputLevel);
        Assert.Equal(cycle, speakerCycle);
    }

    [Fact]
    public void SessionRecordsCycleTimedSamplesAndResetClearsQueuedAudio()
    {
        using Apple2EmulatorSession session = new();
        string path = Path.Combine(Path.GetTempPath(), $"apple2-{Guid.NewGuid():N}.wav");
        try
        {
            session.StartWavRecording(path);
            session.StepFrame();
            Assert.Equal(path, session.StopWavRecording());
            short[] samples = new short[Apple2Speaker.SampleRate];
            int count = session.ReadSamples(samples);
            Assert.InRange(count, 730, 740);

            byte[] wave = File.ReadAllBytes(path);
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wave, 0, 4));
            Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(wave, 8, 4));
            Assert.Equal(count * sizeof(short), BitConverter.ToInt32(wave, 40));

            session.StepFrame();
            session.ResetAudioEpoch();
            Assert.Equal(0, session.ReadSamples(samples));

            session.StepFrame();
            byte[] state = session.SaveState();
            session.StepFrame();
            session.LoadState(state);
            Assert.Equal(0, session.ReadSamples(samples));

            session.StepFrame();
            session.Reset();
            Assert.Equal(0, session.ReadSamples(samples));

        }
        finally
        {
            File.Delete(path);
        }
    }
}
