using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// Turns the APU output (one sample per CPU cycle, <see cref="INesAudioSink.Push"/>) into a 44.1 kHz signed 16-bit mono stream
/// (<see cref="IAudioStreamSource"/>) with the analog chain of the console.
/// </summary>
/// <remarks>
/// Decimation: accumulate-and-dump (box filter). Every input sample falls into exactly one output sample and each output sample is
/// the mean of the 40-41 CPU cycles it covers, so nothing is point-sampled: the triangle at period 0/1 (flips every CPU cycle, about
/// 1.79 MHz) averages out instead of aliasing. The window edges come from an integer Bresenham accumulator (output rate added per push,
/// CPU clock subtracted per output sample), so the phase never drifts: exactly <c>cpuClockHz</c> pushes give <c>outputRate</c> samples.
/// Analog chain (at the output rate, after the box): first-order high-pass at 37 Hz (blocks DC; the brief's value, nesdev lists
/// 90 Hz and 442 Hz for the NES front loader and 37 Hz for the Famicom audio path), then first-order low-pass at 14 kHz (nesdev "APU
/// Mixer", "Audio output filters"). The second high-pass (~14 Hz) is not implemented: at 37 Hz it only removes more of the bass the
/// first one already shapes. The high-pass output has no DC, so the offset removal is the filter itself.
/// Filter design: the high-pass uses the RC (backward Euler) form, which is exact enough because 37 Hz is far below the sample rate
/// (the corner moves by well under 0.1 %). The low-pass is bilinear (Tustin), prewarped, because 14 kHz is a third of 44.1 kHz and the RC
/// form would put the real corner near 8.6 kHz. The box filter itself droops by sinc(f/outputRate) (-1.5 dB at 14 kHz), so the digital
/// corner is placed where the whole chain (box and low-pass) is -3 dB at 14 kHz, like the analog circuit; at 44.1 kHz that corner is about
/// 16.3 kHz. At 8 kHz the chain is about -0.8 dB. Frequency response is covered by NesAudioResamplerTests.
/// Scale: the mixer output 0..1 becomes a +-0.5 swing after the high-pass; <see cref="OutputScale"/> maps full mixer range to about
/// +-30000, and the result is clamped to the <see cref="short"/> range.
/// Threading: the emulator thread calls <see cref="Push"/>, the audio thread calls <see cref="ReadSamples"/>. The filter state and
/// the accumulators belong to the pushing thread only; the fixed ring is guarded by a short lock taken once per output sample
/// (44.1 k times a second, not per CPU cycle) and once per read. Overflow drops the oldest samples, underrun returns zeros.
/// </remarks>
public sealed class NesAudioResampler : IAudioStreamSource, INesAudioSink
{
    /// <summary>Ring size in output samples (power of two, about 0.74 s at 44.1 kHz).</summary>
    public const int RingCapacity = 1 << 15;

    /// <summary>Gain from the high-passed mixer value (full range about +-0.5) to <see cref="short"/> units.</summary>
    public const double OutputScale = 60_000.0;

    private const double HighPassHz = 37.0;
    private const double LowPassHz = 14_000.0;

    private readonly int _cpuClockHz;
    private readonly int _outputRate;
    private readonly double _highPassCoefficient;
    private readonly double _lowPassCoefficient; // b of H(z) = b (1 + z^-1) / (1 - (1 - 2b) z^-1)
    private readonly short[] _ring = new short[RingCapacity];
    private readonly object _ringGate = new();

    // Pushing thread only.
    private long _phase; // Bresenham: output rate per push, minus the CPU clock per output sample
    private float _sum;
    private int _count;
    private double _highPassInput;
    private double _highPassOutput;
    private double _lowPassInput;
    private double _lowPassOutput;

    // Guarded by _ringGate.
    private int _readIndex;
    private int _sampleCount;

    public NesAudioResampler(int cpuClockHz, int outputRate = 44_100)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cpuClockHz);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputRate);
        ArgumentOutOfRangeException.ThrowIfLessThan(cpuClockHz, outputRate);
        _cpuClockHz = cpuClockHz;
        _outputRate = outputRate;
        double dt = 1.0 / outputRate;
        double highPassRc = 1.0 / (2 * Math.PI * HighPassHz);
        _highPassCoefficient = highPassRc / (highPassRc + dt);

        // Bilinear low-pass; the digital corner is moved up so that box filter x low-pass is -3 dB at the analog corner.
        double cornerHz = Math.Min(LowPassHz, 0.45 * outputRate);
        double k = Math.Tan(Math.PI * cornerHz / outputRate);
        double boxGain = Math.Sin(Math.PI * cornerHz / outputRate) / (Math.PI * cornerHz / outputRate);
        double wanted = Math.Sqrt(0.5) / boxGain; // low-pass gain needed at the corner
        if (wanted < 1)
        {
            k /= Math.Sqrt((1 / (wanted * wanted)) - 1);
        }

        _lowPassCoefficient = k / (1 + k);
    }

    public int SampleRate => _outputRate;

    // perf-reviewed 2026-12-11: per CPU cycle three adds, one increment and one compare: no division, no allocation (0 B over 1 M
    // pushes, NesAudioResamplerTests), no virtual call besides the sink interface the APU already makes. The mean, the filters and the
    // ring lock run once per output sample (every 40-41 pushes). Measured (Release, 6 x 10 M pushes through the
    // INesAudioSink interface, ring drained, other agents building): 3.5-4.6 ns per Push before the bilinear low-pass (best 3.50), 3.9-6.3 ns
    // after it (best 3.94; runs are noisy, the filter runs per output sample so no real change is expected; ~7 ms per second of NTSC CPU time).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Push(float sample)
    {
        _sum += sample;
        _count++;
        _phase += _outputRate;
        if (_phase >= _cpuClockHz)
        {
            _phase -= _cpuClockHz;
            Emit();
        }
    }

    /// <summary>Copies the finished samples to the buffer and zeroes the rest (silence on underrun); returns the number of real samples.</summary>
    public int ReadSamples(Span<short> destination)
    {
        int count;
        lock (_ringGate)
        {
            count = Math.Min(destination.Length, _sampleCount);
            int first = Math.Min(count, RingCapacity - _readIndex);
            _ring.AsSpan(_readIndex, first).CopyTo(destination);
            _ring.AsSpan(0, count - first).CopyTo(destination[first..]);
            _readIndex = (_readIndex + count) & (RingCapacity - 1);
            _sampleCount -= count;
        }

        destination[count..].Clear();
        return count;
    }

    /// <summary>
    /// Saves or loads the filter state, the accumulators and the ring with its unread samples; the rates and filter coefficients are
    /// fixed by the constructor. Call it from the emulation thread; the ring part takes the lock the audio thread uses.
    /// </summary>
    public void SyncState(NesStateIo io)
    {
        ArgumentNullException.ThrowIfNull(io);
        io.Sync(ref _phase);
        io.Sync(ref _sum);
        io.Sync(ref _count);
        long bits = BitConverter.DoubleToInt64Bits(_highPassInput);
        io.Sync(ref bits);
        _highPassInput = BitConverter.Int64BitsToDouble(bits);
        bits = BitConverter.DoubleToInt64Bits(_highPassOutput);
        io.Sync(ref bits);
        _highPassOutput = BitConverter.Int64BitsToDouble(bits);
        bits = BitConverter.DoubleToInt64Bits(_lowPassInput);
        io.Sync(ref bits);
        _lowPassInput = BitConverter.Int64BitsToDouble(bits);
        bits = BitConverter.DoubleToInt64Bits(_lowPassOutput);
        io.Sync(ref bits);
        _lowPassOutput = BitConverter.Int64BitsToDouble(bits);
        lock (_ringGate)
        {
            io.Sync(ref _readIndex);
            io.Sync(ref _sampleCount);
            io.Sync(_ring);
            if ((uint)_readIndex >= RingCapacity || (uint)_sampleCount > RingCapacity)
            {
                throw new InvalidDataException("NES audio state has an invalid ring position.");
            }
        }
    }

    private void Emit()
    {
        double mean = _sum / _count;
        _sum = 0;
        _count = 0;

        // y[n] = a * (y[n-1] + x[n] - x[n-1])
        double highPassed = _highPassCoefficient * (_highPassOutput + mean - _highPassInput);
        _highPassInput = mean;
        _highPassOutput = highPassed;
        _lowPassOutput = (_lowPassCoefficient * (highPassed + _lowPassInput)) + ((1 - (2 * _lowPassCoefficient)) * _lowPassOutput);
        _lowPassInput = highPassed;

        double scaled = _lowPassOutput * OutputScale;
        short value = scaled >= short.MaxValue ? short.MaxValue : scaled <= short.MinValue ? short.MinValue : (short)scaled;

        lock (_ringGate)
        {
            if (_sampleCount == RingCapacity)
            {
                _readIndex = (_readIndex + 1) & (RingCapacity - 1); // overflow: drop the oldest
                _sampleCount--;
            }

            _ring[(_readIndex + _sampleCount) & (RingCapacity - 1)] = value;
            _sampleCount++;
        }
    }
}
