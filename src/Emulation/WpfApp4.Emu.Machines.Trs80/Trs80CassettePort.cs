using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Cassette;

namespace WpfApp4.Emu.Machines.Trs80;

/// <summary>
/// Cassette and video mode latch at I/O port $FF. Bits 0-1 drive the tape output (three levels), bit 2 the motor
/// relay, bit 3 selects 32 columns. Bit 7 of a read is a flip-flop: a rising edge from the tape sets it and any
/// write to the port clears it, so that CLOAD cannot miss a short pulse.
/// </summary>
public sealed class Trs80CassettePort : IDevice, IAudioStreamAvailability
{
    public const int AudioSampleRate = 44_100;
    private const int AudioBufferLength = 8192;
    private byte _latch;
    private bool _inputLevel;
    private bool _inputPulse;
    private readonly short[] _audioBuffer = new short[AudioBufferLength];
    private int _audioEnabled;
    private int _audioReadIndex;
    private int _audioWriteIndex;
    private int _audioResetGeneration;
    private int _audioReadGeneration;
    private long _audioCycleRemainder;
    private short _lastAudioSample;

    public Trs80CassettePort(long clockHz = Trs80Machine.ClockHz)
    {
        Deck = new CassetteDeck(
            () => (_latch & 0x04) != 0, SetTapeInput, () => (_latch & 0x03) == 0x01, clockHz, "TRS-80",
            sampleOut: () => (_latch & 0x03) switch
            {
                0x01 => 0xC0,
                0x02 => 0x40,
                _ => 0x80,
            });
    }

    public string Name => "TRS-80 cassette port";

    public int SampleRate => AudioSampleRate;

    public bool HasAudioStream => Volatile.Read(ref _audioEnabled) != 0;

    public void SetAudioEnabled(bool enabled)
    {
        Volatile.Write(ref _audioEnabled, enabled ? 1 : 0);
    }

    public int ReadSamples(Span<short> destination)
    {
        int read = 0;
        int readIndex = Volatile.Read(ref _audioReadIndex);
        int writeIndex = Volatile.Read(ref _audioWriteIndex);
        int resetGeneration = Volatile.Read(ref _audioResetGeneration);
        if (resetGeneration != _audioReadGeneration)
        {
            readIndex = writeIndex;
            _audioReadGeneration = resetGeneration;
            _lastAudioSample = 0;
        }

        if (Volatile.Read(ref _audioEnabled) == 0)
        {
            Volatile.Write(ref _audioReadIndex, writeIndex);
            _lastAudioSample = 0;
            destination.Clear();
            return 0;
        }
        while (read < destination.Length && readIndex != writeIndex)
        {
            _lastAudioSample = _audioBuffer[readIndex];
            destination[read++] = _lastAudioSample;
            readIndex = (readIndex + 1) & (AudioBufferLength - 1);
        }

        Volatile.Write(ref _audioReadIndex, readIndex);
        destination[read..].Fill(_lastAudioSample);
        return read;
    }

    /// <summary>The recorder. The computer only switches its motor; the buttons are pressed by the user.</summary>
    public CassetteDeck Deck { get; }

    /// <summary>Last byte written to the port; used by save states.</summary>
    public byte Latch => _latch;

    /// <summary>Told about the column mode whenever the latch changes.</summary>
    public Action<bool>? WideCharactersChanged { get; set; }

    public byte Read() => _inputPulse ? (byte)0x80 : (byte)0x00;

    public void Write(byte value)
    {
        _latch = value;
        _inputPulse = false;
        WideCharactersChanged?.Invoke((value & 0x08) != 0);
    }

    public void SetTapeInput(bool level)
    {
        if (level && !_inputLevel)
        {
            _inputPulse = true;
        }

        _inputLevel = level;
    }

    // RESET clears the latch (motor off). The recorder keys stay as the user left them.
    public void Reset()
    {
        _inputPulse = false;
        _audioCycleRemainder = 0;
        Volatile.Write(ref _audioWriteIndex, 0);
        Interlocked.Increment(ref _audioResetGeneration);
        Write(0);
    }

    // perf-reviewed 2026-12-14: audio-off best-of-five 8.309 -> 8.358 ms (30.811 -> 30.629 billion cycles/s, 40 -> 40 B); audio-on 13.503 ms (18.959 billion cycles/s, 40 B).
    public void Advance(long cycles)
    {
        Deck.Advance(cycles);
        if (Volatile.Read(ref _audioEnabled) == 0 || cycles <= 0)
        {
            return;
        }

        long phase = _audioCycleRemainder + cycles * AudioSampleRate;
        int sampleCount = (int)(phase / Trs80Machine.ClockHz);
        _audioCycleRemainder = phase % Trs80Machine.ClockHz;
        short sample = (short)(((_latch & 0x03) switch { 0x01 => 0xC0, 0x02 => 0x40, _ => 0x80 }) - 0x80 << 8);
        for (int i = 0; i < sampleCount; i++)
        {
            int writeIndex = _audioWriteIndex;
            int nextIndex = (writeIndex + 1) & (AudioBufferLength - 1);
            if (nextIndex == Volatile.Read(ref _audioReadIndex))
            {
                continue;
            }

            _audioBuffer[writeIndex] = sample;
            Volatile.Write(ref _audioWriteIndex, nextIndex);
        }
    }
}
