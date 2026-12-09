using System.Buffers.Binary;
using System.IO;
using Xunit;
using WpfApp4.Services;

namespace WpfApp4.Abstractions.Tests;

public sealed class StereoAudioTests
{
    [Fact]
    public void RecorderWritesStereoHeaderAndDuration()
    {
        string path = Path.Combine(Path.GetTempPath(), $"wpfapp4-stereo-{Guid.NewGuid():N}.wav");
        try
        {
            using (WavStreamRecorder recorder = new())
            {
                recorder.Start(path, 10, 2);
                recorder.WriteSamples([100, -100, 200, -200]);
                Assert.Equal(0.2, recorder.RecordedSeconds, precision: 6);
                recorder.Stop();
            }

            byte[] wav = File.ReadAllBytes(path);
            Assert.Equal((ushort)2, BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(22)));
            Assert.Equal((uint)40, BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(28)));
            Assert.Equal((ushort)4, BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(32)));
            Assert.Equal(new byte[] { 100, 0, 156, 255, 200, 0, 56, 255 }, wav[44..]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void RecorderKeepsMonoHeaderAndData()
    {
        string path = Path.Combine(Path.GetTempPath(), $"wpfapp4-mono-{Guid.NewGuid():N}.wav");
        try
        {
            using (WavStreamRecorder recorder = new())
            {
                recorder.Start(path, 10);
                recorder.WriteSamples([100, -100]);
                recorder.Stop();
            }

            byte[] wav = File.ReadAllBytes(path);
            Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(22)));
            Assert.Equal((ushort)2, BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(32)));
            Assert.Equal(new byte[] { 100, 0, 156, 255 }, wav[44..]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void StereoChannelModePreservesOrMutesExpectedChannel()
    {
        short[] samples = [100, 200, -300, -400];
        WinMmPcmPlayer.ApplyStereoChannelMode(samples, AudioOutputChannelMode.Left);
        Assert.Equal([100, 0, -300, 0], samples);

        samples = [100, 200, -300, -400];
        WinMmPcmPlayer.ApplyStereoChannelMode(samples, AudioOutputChannelMode.Right);
        Assert.Equal([0, 200, 0, -400], samples);

        samples = [100, 200];
        WinMmPcmPlayer.ApplyStereoChannelMode(samples, AudioOutputChannelMode.Both);
        Assert.Equal([100, 200], samples);
    }
}
