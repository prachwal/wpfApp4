using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.ZxCassette;

/// <summary>
/// ZX80/ZX81 pulse cassette transport, ported from the source machine's <c>CassetteTape</c>
/// (E:\emulators\personal-002\lib\Devices\Cassette\CassetteTape.cs, the Sinclair parts).
///
/// <para><b>The waveform.</b> A tape is a list of (duration, level) segments timed in 1 MHz ticks
/// (µs of tape time; the runner feeds <see cref="Advance"/> in tape ticks, converted from the
/// 3.25 MHz CPU clock by <c>MachineTiming</c>'s device clock). The Sinclair ROM save loop emits,
/// per byte MSB first: a '0' bit as 4 square pulses of ~150 µs half-periods, a '1' bit as 9 of
/// them (the ZX80 ROM computes the pulse count as <c>SBC A,A / AND 05 / ADD A,04</c> — 4 or 9 —
/// at 0x01CE-0x01D5, which is where the source machine's 4/9 encoding comes from), and a
/// 1300 µs low gap after every bit. A parsed image starts with five seconds of low lead-in.</para>
///
/// <para><b>The wires.</b> LOAD reads the EAR input (<see cref="ReadSignal"/>, the level of the
/// pulse under the head while the motor runs, idle high past the end), SAVE drives the MIC output
/// (<see cref="WriteSignal"/>, latched from data bit 3 of every port write — both ROMs toggle it
/// through <c>OUT ($FF),A</c>/<c>OUT ($FD),A</c> with no address-bit gate, so the latch is
/// deliberately not gated on A0). MIC and EAR are separate heads: a MIC write never changes what
/// EAR reads — unlike the source machine, which fed the write straight back into its one shared
/// signal and would have hung the ZX81 LOAD leader loop (that loop writes the port between
/// samples, ROM 0x0352-0x0356).</para>
///
/// <para><b>Recording</b> is armed with <see cref="Record"/> like on a real recorder (REC+PLAY on
/// a fresh tape side; the loaded content is replaced): MIC level changes close and open segments
/// in the stream, <see cref="Advance"/> stretches the open one, <see cref="Stop"/> closes it.
/// <see cref="SaveCapture"/> decodes the stream back into the raw byte image: ~150 µs half-pulses
/// between long lows, at least 12 in a run → '1' (8 → '0'; both the real ROM's 8 and the source
/// machine's 9-pulse '1' decode), 8 bits MSB first per byte.</para>
/// </summary>
// perf-reviewed 2026-02-14: Advance is one integer loop over the pulse arrays (no allocations);
// the recording path appends only on MIC level changes (~once per 300 µs of tape time). The motor-off
// early return is the first instruction, so an inserted-but-stopped deck costs one compare per batch.
public sealed class ZxCassetteTape : IDevice
{
    /// <summary>Half-period of one tape pulse, in 1 MHz ticks — the ZX80 ROM's ~468 T at 3.25 MHz ≈ 144 µs, rounded to the 150 µs the ZX81 leader uses.</summary>
    public const int HalfPulseTicks = 150;

    /// <summary>Low gap after every bit (the ROM's inter-bit silence).</summary>
    public const int InterBitGapTicks = 1300;

    /// <summary>Five seconds of low lead-in before the first bit of a parsed image.</summary>
    public const int LeadInTicks = 5_000_000;

    /// <summary>Pulses per bit: '0' = 4 square pulses, '1' = 9 (the ZX80 ROM's own loop count).</summary>
    public const int ZeroBitPulses = 4;
    public const int OneBitPulses = 9;

    /// <summary>Half-pulses that mean '1' when decoding a recording; '0' is anything below (the real ROM saves 16, the source machine plays 18 — both above the threshold).</summary>
    private const int OneBitHalfPulseThreshold = 12;

    /// <summary>A ~150 µs half-pulse with this much slack still counts as one (the ROMs time the halves with DJNZ loops, ~144-150 µs).</summary>
    private const int HalfPulseSlackTicks = 75;

    private const string TapeNameExtension = ".p81";

    private List<int> _durations = [];
    private List<bool> _levels = [];
    private bool _initialLevel;
    private int _pulseIndex;
    private int _pulseRemaining;
    private bool _signal;
    private long _positionTicks;
    private long _lengthTicks;
    private long _recordingSegmentTicks;
    private bool _recordingLevel = true;

    public string Name => "ZX cassette deck";

    /// <summary>Name of the loaded image (file name), or null with no tape.</summary>
    public string? TapeName { get; private set; }

    public bool HasTape => TapeName is not null;

    /// <summary>True when a recording is armed (the deck is writing whatever MIC carries).</summary>
    public bool IsRecording { get; private set; }

    /// <summary>True when anything was recorded since the tape was inserted or last written back.</summary>
    public bool HasUnsavedRecording { get; private set; }

    public bool MotorRunning { get; private set; }

    public bool AtEnd => _pulseIndex >= _durations.Count;

    public int PulseCount => _durations.Count;

    /// <summary>Tape position in 1 MHz ticks — the deck's counter, for the panel's progress.</summary>
    public long PositionTicks => _positionTicks;

    /// <summary>Tape length in 1 MHz ticks.</summary>
    public long LengthTicks => _lengthTicks;

    /// <summary>True when <paramref name="name"/> is a full dump carrying its own name terminator (0x80) — no synthetic one is prepended.</summary>
    public static bool HasFileNameTerminator(string name) =>
        name.EndsWith(TapeNameExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Parses a raw ZX80 cassette image (<c>.o</c>/<c>.80</c>, verbatim) into the ROM cassette waveform.</summary>
    public static ZxCassetteTape ParseZx80(string name, ReadOnlySpan<byte> data) => ParseSinclair(name, data, withSyntheticTerminator: false);

    /// <summary>Parses a raw ZX81 cassette image: a <c>.p</c> gets a synthetic name terminator
    /// (0x80) in front, exactly like the source machine's parse; a <c>.p81</c> dump is verbatim.</summary>
    public static ZxCassetteTape ParseZx81(string name, ReadOnlySpan<byte> data) =>
        ParseSinclair(name, data, withSyntheticTerminator: !HasFileNameTerminator(name));

    private static ZxCassetteTape ParseSinclair(string name, ReadOnlySpan<byte> data, bool withSyntheticTerminator)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (data.IsEmpty)
        {
            throw new InvalidDataException("Empty ZX80/ZX81 tape image.");
        }

        var tape = new ZxCassetteTape { TapeName = name, _initialLevel = false };
        tape._durations.Add(LeadInTicks);
        tape._levels.Add(false); // five seconds of low-level silence before the first bit
        if (withSyntheticTerminator)
        {
            EncodeByte(tape, 0x80); // the synthetic name terminator in front of a bare .p dump
        }

        foreach (byte value in data)
        {
            EncodeByte(tape, value);
        }

        tape.Rewind();
        tape._lengthTicks = tape._durations.Sum(static d => (long)d);
        return tape;
    }

    /// <summary>Encodes one byte MSB first: '0' = 4 square pulses, '1' = 9, then the 1300 µs gap — the ZX80 ROM's own save loop (0x01CE-0x01E6).</summary>
    private static void EncodeByte(ZxCassetteTape tape, byte value)
    {
        for (int bit = 7; bit >= 0; bit--)
        {
            int pulseCount = (value & (1 << bit)) == 0 ? ZeroBitPulses : OneBitPulses;
            for (int pulse = 0; pulse < pulseCount; pulse++)
            {
                tape._durations.Add(HalfPulseTicks);
                tape._levels.Add(true);
                tape._durations.Add(HalfPulseTicks);
                tape._levels.Add(false);
            }

            tape._durations.Add(InterBitGapTicks);
            tape._levels.Add(false);
        }
    }

    /// <summary>Inserts a parsed image into this deck (a copy; the source is left untouched).</summary>
    public void LoadFrom(ZxCassetteTape source)
    {
        ArgumentNullException.ThrowIfNull(source);
        TapeName = source.TapeName;
        _durations = [.. source._durations];
        _levels = [.. source._levels];
        _initialLevel = source._initialLevel;
        IsRecording = false;
        HasUnsavedRecording = false;
        Rewind();
        _lengthTicks = source._lengthTicks;
    }

    /// <summary>The transport motor: on while the ZX80 user keeps the deck rolling (the source
    /// machine's ZX80 turns it on with the tape load), on the ZX81 driven per step by the pump
    /// while the ROM runs its SAVE/LOAD code.</summary>
    public void SetMotor(bool running) => MotorRunning = running;

    /// <summary>PLAY: motor on, the head over the start of the side.</summary>
    public void Play() => SetMotor(true);

    /// <summary>REC+PLAY on a fresh side: the loaded content is replaced and MIC is recorded from
    /// the start — the same fresh-side semantics the Commodore deck's record uses.</summary>
    public void Record()
    {
        _durations = [];
        _levels = [];
        _initialLevel = true;
        _recordingSegmentTicks = 0;
        _recordingLevel = true;
        IsRecording = true;
        HasUnsavedRecording = false;
        Rewind();
        SetMotor(true);
    }

    /// <summary>Stops the transport and closes the open recording segment.</summary>
    public void Stop()
    {
        CloseRecordingSegment();
        IsRecording = false;
        SetMotor(false);
    }

    public void Rewind()
    {
        _pulseIndex = 0;
        _signal = _initialLevel;
        _pulseRemaining = _durations.Count == 0 ? 0 : _durations[0];
        _positionTicks = 0;
    }

    /// <summary>Takes the tape out: the recording is the caller's to write back first.</summary>
    public void Eject()
    {
        Stop();
        TapeName = null;
        _durations = [];
        _levels = [];
        _initialLevel = true;
        _positionTicks = _lengthTicks = 0;
        Rewind();
    }

    /// <summary>EAR input: the pulse under the head while the motor runs; idle high without a tape,
    /// past the end or with the motor off; while recording, the level being written.</summary>
    public bool ReadSignal()
    {
        if (!MotorRunning)
        {
            return true;
        }

        if (IsRecording)
        {
            return _recordingLevel;
        }

        return AtEnd || _signal;
    }

    /// <summary>MIC output: latched from data bit 3 of every port write; while a recording is armed
    /// and the motor runs, level changes are captured into the stream (the head is writing).</summary>
    public void WriteSignal(bool level)
    {
        if (!IsRecording || !MotorRunning || level == _recordingLevel)
        {
            return;
        }

        CloseRecordingSegment();
        _recordingLevel = level;
    }

    /// <summary>One 1 MHz tick (the source machine's per-instruction tick).</summary>
    public void Tick() => Advance(1);

    /// <summary>Advances the transport by <paramref name="cycles"/> tape ticks (1 MHz).</summary>
    public void Advance(long cycles)
    {
        if (cycles <= 0)
        {
            return;
        }

        if (IsRecording)
        {
            if (!MotorRunning)
            {
                return;
            }

            // The open segment stretches until the MIC level changes (WriteSignal) or the transport stops.
            _recordingSegmentTicks += cycles;
            _positionTicks += cycles;
            if (_positionTicks > _lengthTicks)
            {
                _lengthTicks = _positionTicks;
            }

            return;
        }

        if (!MotorRunning || AtEnd)
        {
            return;
        }

        long remaining = cycles;
        while (remaining > 0)
        {
            long step = Math.Min(remaining, _pulseRemaining);
            _pulseRemaining -= (int)step;
            _positionTicks += step;
            remaining -= step;
            if (_pulseRemaining > 0)
            {
                return;
            }

            _pulseIndex++;
            if (AtEnd)
            {
                _pulseRemaining = 0;
                return;
            }

            _signal = _levels[_pulseIndex];
            _pulseRemaining = _durations[_pulseIndex];
        }
    }

    /// <summary>Decodes the pulse stream into the raw ZX80/ZX81 byte image: ~150 µs half-pulses
    /// between long lows, at least 12 in a run → '1' (8 → '0'), 8 bits MSB first per byte.</summary>
    public byte[] SaveCapture()
    {
        List<byte> bytes = [];
        byte current = 0;
        int bits = 0;
        int halfPulses = 0;

        void FlushBit(bool one)
        {
            current = (byte)((current << 1) | (one ? 1 : 0));
            if (++bits == 8)
            {
                bits = 0;
                bytes.Add(current);
                current = 0;
            }
        }

        for (int i = 0; i < _durations.Count; i++)
        {
            if (IsHalfPulse(_durations[i]))
            {
                halfPulses++;
                continue;
            }

            if (halfPulses > 0)
            {
                FlushBit(halfPulses >= OneBitHalfPulseThreshold);
                halfPulses = 0;
            }
        }

        if (halfPulses > 0)
        {
            FlushBit(halfPulses >= OneBitHalfPulseThreshold); // a recording stopped mid-gap still ends its last bit
        }

        return [.. bytes];
    }

    public void Reset()
    {
        Stop();
        Rewind();
    }

    private void CloseRecordingSegment()
    {
        if (!IsRecording)
        {
            return;
        }

        if (_recordingSegmentTicks > 0)
        {
            _durations.Add((int)Math.Min(_recordingSegmentTicks, int.MaxValue));
            _levels.Add(_recordingLevel);
            HasUnsavedRecording = true;
        }

        _recordingSegmentTicks = 0;
    }

    private static bool IsHalfPulse(int ticks) => Math.Abs(ticks - HalfPulseTicks) <= HalfPulseSlackTicks;
}
