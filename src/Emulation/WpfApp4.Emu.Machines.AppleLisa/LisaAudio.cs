using System.Runtime.CompilerServices;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.AppleLisa;

public sealed record LisaAudioSnapshot(bool Cb2Level, byte Volume, long CycleAccumulator);

/// <summary>
/// Apple Lisa speaker audio: VIA1 (<see cref="AppleLisaBus.CopsVia"/>) shift register CB2 output gated by the
/// 3-bit volume control on Port B (bits 0-2), resampled to 44.1 kHz PCM in a fixed zero-allocation ring buffer.
/// </summary>
public sealed class LisaAudio
{
    public const int SampleRate = 44_100;
    private const int RingCapacity = 16_384;
    private static readonly short[] VolumeLevels = [0, 1_200, 2_400, 3_600, 5_000, 6_500, 8_200, 10_000];

    private readonly short[] _ring = new short[RingCapacity];
    private int _readPos;
    private int _writePos;
    private int _count;
    private bool _cb2Level;
    private byte _volume;
    private long _cycleAccumulator;

    public LisaAudio(Via6522 copsVia)
    {
        ArgumentNullException.ThrowIfNull(copsVia);
        copsVia.Cb2OutputChanged += level => _cb2Level = level;
        copsVia.PortBOutputChanged += output => _volume = (byte)(output & 0x07);
    }

    public bool Cb2Level => _cb2Level;
    public byte Volume => _volume;

    public void Reset()
    {
        Array.Clear(_ring);
        _readPos = _writePos = _count = 0;
        _cb2Level = false;
        _volume = 0;
        _cycleAccumulator = 0;
    }

    public LisaAudioSnapshot Capture() => new(_cb2Level, _volume, _cycleAccumulator);

    public void Restore(LisaAudioSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _cb2Level = state.Cb2Level;
        _volume = (byte)(state.Volume & 0x07);
        _cycleAccumulator = Math.Max(0, state.CycleAccumulator);
        Array.Clear(_ring);
        _readPos = _writePos = _count = 0;
    }

    // perf-reviewed 2026-12-13: zero-allocation fixed ring buffer with integer accumulator; only emits samples at 44.1 kHz.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Advance(long cpuCycles)
    {
        if (cpuCycles <= 0) return;
        _cycleAccumulator += cpuCycles * SampleRate;
        if (_cycleAccumulator < AppleLisaProfile.CpuClockHz) return;
        EmitSamples();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void EmitSamples()
    {
        short sample = _volume == 0
            ? (short)0
            : (short)(_cb2Level ? VolumeLevels[_volume] : -VolumeLevels[_volume]);

        while (_cycleAccumulator >= AppleLisaProfile.CpuClockHz)
        {
            _cycleAccumulator -= AppleLisaProfile.CpuClockHz;
            _ring[_writePos] = sample;
            _writePos = (_writePos + 1) & (RingCapacity - 1);
            if (_count < RingCapacity)
                _count++;
            else
                _readPos = (_readPos + 1) & (RingCapacity - 1);
        }
    }

    public int ReadSamples(Span<short> destination)
    {
        int toRead = Math.Min(destination.Length, _count);
        for (int i = 0; i < toRead; i++)
        {
            destination[i] = _ring[_readPos];
            _readPos = (_readPos + 1) & (RingCapacity - 1);
        }
        _count -= toRead;
        return toRead;
    }
}
