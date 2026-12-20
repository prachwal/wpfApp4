using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Runtime.Tests;

public sealed class CassetteSignalRecorderTests
{
    [Fact]
    public void MotorOffDoesNotAdvanceAndTransitionsKeepTheirCyclePositions()
    {
        CassetteSignalRecorder recorder = new();
        recorder.Start();
        recorder.Advance(10, false, true);
        recorder.Advance(100, true, false);
        recorder.Advance(10, true, true);
        recorder.Stop();
        recorder.Advance(100, false, true);
        CassetteSignalState state = recorder.Capture();
        Assert.Equal(20, state.Cycles);
        Assert.Collection(state.Edges,
            edge => Assert.Equal(new CassetteSignalEdge(0, false), edge),
            edge => Assert.Equal(new CassetteSignalEdge(10, true), edge));
        Assert.False(state.Recording);
    }

    [Fact]
    public void WaveContainsPcmAndRestoredRecordingContinues()
    {
        CassetteSignalRecorder recorder = new();
        recorder.Start();
        recorder.Advance(10, false, true);
        CassetteSignalState state = recorder.Capture();
        recorder.Start();
        recorder.Restore(state);
        recorder.Advance(10, true, true);
        byte[] wave = recorder.ToWave(44_100);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wave, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wave, 8, 4));
        Assert.Equal(40, BinaryPrimitives.ReadInt32LittleEndian(wave.AsSpan(40)));
        Assert.Equal((short)-16384, BinaryPrimitives.ReadInt16LittleEndian(wave.AsSpan(44)));
        Assert.Equal((short)16384, BinaryPrimitives.ReadInt16LittleEndian(wave.AsSpan(64)));
    }

    [Fact]
    public void StartingAgainDiscardsPreviousSignal()
    {
        CassetteSignalRecorder recorder = new();
        recorder.Start();
        recorder.Advance(1, true, true);
        Assert.True(recorder.HasSignal);
        recorder.Start();
        Assert.False(recorder.HasSignal);
        Assert.Throws<ArgumentOutOfRangeException>(() => recorder.ToWave(0));
    }
}
