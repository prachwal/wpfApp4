using System.Buffers.Binary;
using System.Threading;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.GameBoy;

/// <summary>DMG audio processing unit, clocked once per 4.194304 MHz T-cycle.</summary>
public sealed class GameBoyApu : IStereoAudioStreamSource
{
    private const int ClockRate = 4_194_304;
    private const int RingFrames = 4096;
    private const int StateSize = 83;
    private readonly short[] _samples = new short[RingFrames * 2];
    private readonly byte[] _waveRam = new byte[16];
    private PulseChannel _pulse1 = new(true);
    private PulseChannel _pulse2;
    private WaveChannel _wave;
    private NoiseChannel _noise;
    private int _writeFrame;
    private int _readFrame;
    private int _samplePhase;
    private int _frameDivider;
    private int _frameStep;
    private byte _nr50;
    private byte _nr51;
    private bool _powered;

    public GameBoyApu(int sampleRate = 44_100)
    {
        if (sampleRate is < 8_000 or > 192_000)
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        SampleRate = sampleRate;
        Reset();
    }

    public int SampleRate { get; }

    public bool HasAudioStream => SampleRate > 0;

    /// <summary>Captures deterministic emulator state. Queued host audio samples are excluded.</summary>
    public byte[] CaptureState()
    {
        var state = new byte[StateSize];
        state[0] = (byte)'G';
        state[1] = (byte)'B';
        state[2] = (byte)'A';
        state[3] = 1;
        state[4] = _powered ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt16LittleEndian(state.AsSpan(5), (ushort)_frameDivider);
        state[7] = (byte)_frameStep;
        BinaryPrimitives.WriteInt32LittleEndian(state.AsSpan(8), _samplePhase);
        state[12] = _nr50;
        state[13] = _nr51;
        _waveRam.CopyTo(state, 14);
        var offset = 30;
        _pulse1.Capture(state, ref offset);
        _pulse2.Capture(state, ref offset);
        _wave.Capture(state, ref offset);
        _noise.Capture(state, ref offset);
        return state;
    }

    /// <summary>Restores emulator state and clears any samples queued for the host audio thread.</summary>
    public void RestoreState(ReadOnlySpan<byte> state)
    {
        if (state.Length != StateSize || state[0] != (byte)'G' || state[1] != (byte)'B' || state[2] != (byte)'A' || state[3] != 1)
            throw new ArgumentException("Nieprawidłowy stan APU Game Boya.", nameof(state));

        var powered = state[4];
        var divider = BinaryPrimitives.ReadUInt16LittleEndian(state[5..]);
        var step = state[7];
        var samplePhase = BinaryPrimitives.ReadInt32LittleEndian(state[8..]);
        if (powered > 1 || divider >= 8192 || step > 7 || samplePhase is < 0 or >= ClockRate)
            throw new ArgumentException("Nieprawidłowy stan APU Game Boya.", nameof(state));

        var pulse1 = _pulse1;
        var pulse2 = _pulse2;
        var wave = _wave;
        var noise = _noise;
        var offset = 30;
        pulse1.Restore(state, ref offset);
        pulse2.Restore(state, ref offset);
        wave.Restore(state, ref offset);
        noise.Restore(state, ref offset);
        if (offset != StateSize)
            throw new ArgumentException("Nieprawidłowy stan APU Game Boya.", nameof(state));

        _powered = powered != 0;
        _frameDivider = divider;
        _frameStep = step;
        _samplePhase = samplePhase;
        _nr50 = state[12];
        _nr51 = state[13];
        state.Slice(14, _waveRam.Length).CopyTo(_waveRam);
        _pulse1 = pulse1;
        _pulse2 = pulse2;
        _wave = wave;
        _noise = noise;
        Volatile.Write(ref _readFrame, 0);
        Volatile.Write(ref _writeFrame, 0);
    }

    /// <summary>Advances the APU by one DMG clock tick.</summary>
    public void Tick()
    {
        if (_powered)
        {
            if (++_frameDivider == 8192)
            {
                _frameDivider = 0;
                ClockFrameSequencer();
            }

            _pulse1.Tick();
            _pulse2.Tick();
            _wave.Tick(_waveRam[_wave.Position >> 1]);
            _noise.Tick();
        }

        _samplePhase += SampleRate;
        if (_samplePhase >= ClockRate)
        {
            _samplePhase -= ClockRate;
            EmitSample();
        }
    }

    public void Reset()
    {
        _powered = false;
        _frameDivider = 0;
        _frameStep = 0;
        _samplePhase = 0;
        _nr50 = _nr51 = 0;
        _pulse1.Reset();
        _pulse2.Reset();
        _wave.Reset();
        _noise.Reset();
        Volatile.Write(ref _readFrame, 0);
        Volatile.Write(ref _writeFrame, 0);
        Array.Clear(_samples);
    }

    public byte ReadRegister(ushort address)
    {
        if (address is >= 0xFF30 and <= 0xFF3F)
            return _waveRam[address - 0xFF30];

        if (address == 0xFF26)
            return (byte)(0x70 | (_powered ? 0x80 : 0) | (_pulse1.Active ? 1 : 0) | (_pulse2.Active ? 2 : 0) | (_wave.Active ? 4 : 0) | (_noise.Active ? 8 : 0));

        if (!_powered && address is not (0xFF11 or 0xFF16 or 0xFF1B or 0xFF20 or 0xFF24 or 0xFF25))
            return 0xFF;

        return address switch
        {
            0xFF10 => (byte)(0x80 | _pulse1.ReadSweep()),
            0xFF11 => (byte)(_pulse1.DutyLengthRegister | 0x3F),
            0xFF12 => _pulse1.EnvelopeRegister,
            0xFF13 => 0xFF,
            0xFF14 => (byte)(0xBF | (_pulse1.LengthEnabled ? 0x40 : 0)),
            0xFF16 => (byte)(_pulse2.DutyLengthRegister | 0x3F),
            0xFF17 => _pulse2.EnvelopeRegister,
            0xFF18 => 0xFF,
            0xFF19 => (byte)(0xBF | (_pulse2.LengthEnabled ? 0x40 : 0)),
            0xFF1A => (byte)(0x7F | (_wave.DacEnabled ? 0x80 : 0)),
            0xFF1B => 0xFF,
            0xFF1C => (byte)(0x9F | (_wave.VolumeCode << 5)),
            0xFF1D => 0xFF,
            0xFF1E => (byte)(0xBF | (_wave.LengthEnabled ? 0x40 : 0)),
            0xFF20 => 0xFF,
            0xFF21 => _noise.EnvelopeRegister,
            0xFF22 => _noise.PolynomialRegister,
            0xFF23 => (byte)(0xBF | (_noise.LengthEnabled ? 0x40 : 0)),
            0xFF24 => _nr50,
            0xFF25 => _nr51,
            _ => 0xFF
        };
    }

    public void WriteRegister(ushort address, byte value)
    {
        if (address is >= 0xFF30 and <= 0xFF3F)
        {
            _waveRam[address - 0xFF30] = value;
            return;
        }

        if (address == 0xFF26)
        {
            var power = (value & 0x80) != 0;
            if (_powered && !power)
                PowerOff();
            else if (!_powered && power)
            {
                _powered = true;
                _frameDivider = 0;
                _frameStep = 0;
            }
            return;
        }

        if (!_powered)
        {
            if (address == 0xFF11) _pulse1.WriteDutyLength(value);
            else if (address == 0xFF16) _pulse2.WriteDutyLength(value);
            else if (address == 0xFF1B) _wave.WriteLength(value);
            else if (address == 0xFF20) _noise.WriteLength(value);
            return;
        }

        switch (address)
        {
            case 0xFF10: _pulse1.WriteSweep(value); break;
            case 0xFF11: _pulse1.WriteDutyLength(value); break;
            case 0xFF12: _pulse1.WriteEnvelope(value); break;
            case 0xFF13: _pulse1.WriteFrequencyLow(value); break;
            case 0xFF14: _pulse1.WriteFrequencyHigh(value); break;
            case 0xFF16: _pulse2.WriteDutyLength(value); break;
            case 0xFF17: _pulse2.WriteEnvelope(value); break;
            case 0xFF18: _pulse2.WriteFrequencyLow(value); break;
            case 0xFF19: _pulse2.WriteFrequencyHigh(value); break;
            case 0xFF1A: _wave.WriteDac(value); break;
            case 0xFF1B: _wave.WriteLength(value); break;
            case 0xFF1C: _wave.WriteVolume(value); break;
            case 0xFF1D: _wave.WriteFrequencyLow(value); break;
            case 0xFF1E: _wave.WriteFrequencyHigh(value); break;
            case 0xFF20: _noise.WriteLength(value); break;
            case 0xFF21: _noise.WriteEnvelope(value); break;
            case 0xFF22: _noise.WritePolynomial(value); break;
            case 0xFF23: _noise.WriteControl(value); break;
            case 0xFF24: _nr50 = value; break;
            case 0xFF25: _nr51 = value; break;
        }
    }

    public int ReadStereoSamples(Span<short> interleaved)
    {
        var frames = interleaved.Length / 2;
        var read = Volatile.Read(ref _readFrame);
        var write = Volatile.Read(ref _writeFrame);
        var available = Math.Min(frames, write - read);
        for (var i = 0; i < available; i++)
        {
            var index = ((read + i) % RingFrames) * 2;
            interleaved[i * 2] = _samples[index];
            interleaved[i * 2 + 1] = _samples[index + 1];
        }
        if (available < frames)
        {
            var lastLeft = available == 0 ? (short)0 : interleaved[(available - 1) * 2];
            var lastRight = available == 0 ? (short)0 : interleaved[(available - 1) * 2 + 1];
            for (var i = available; i < frames; i++)
            {
                interleaved[i * 2] = lastLeft;
                interleaved[i * 2 + 1] = lastRight;
            }
        }
        Volatile.Write(ref _readFrame, read + available);
        return available;
    }

    public int ReadSamples(Span<short> destination)
    {
        var frames = destination.Length;
        var read = Volatile.Read(ref _readFrame);
        var write = Volatile.Read(ref _writeFrame);
        var available = Math.Min(frames, write - read);
        for (var i = 0; i < available; i++)
        {
            var index = ((read + i) % RingFrames) * 2;
            destination[i] = (short)((_samples[index] + _samples[index + 1]) / 2);
        }
        var last = available == 0 ? (short)0 : destination[available - 1];
        destination[available..].Fill(last);
        Volatile.Write(ref _readFrame, read + available);
        return available;
    }

    private void ClockFrameSequencer()
    {
        if ((_frameStep & 1) == 0)
        {
            _pulse1.ClockLength();
            _pulse2.ClockLength();
            _wave.ClockLength();
            _noise.ClockLength();
        }
        if (_frameStep is 2 or 6)
            _pulse1.ClockSweep();
        if (_frameStep == 7)
        {
            _pulse1.ClockEnvelope();
            _pulse2.ClockEnvelope();
            _noise.ClockEnvelope();
        }
        _frameStep = (_frameStep + 1) & 7;
    }

    private void PowerOff()
    {
        _powered = false;
        _frameDivider = 0;
        _frameStep = 0;
        _nr50 = _nr51 = 0;
        _pulse1.Reset();
        _pulse2.Reset();
        _wave.Reset();
        _noise.Reset();
    }

    private void EmitSample()
    {
        var right = 0;
        var left = 0;
        MixChannel(0, _pulse1.Output, ref left, ref right);
        MixChannel(1, _pulse2.Output, ref left, ref right);
        MixChannel(2, _wave.Output, ref left, ref right);
        MixChannel(3, _noise.Output, ref left, ref right);
        var rightVolume = (_nr50 & 7) + 1;
        var leftVolume = ((_nr50 >> 4) & 7) + 1;
        left = (left * leftVolume * 256) / 4;
        right = (right * rightVolume * 256) / 4;

        var write = Volatile.Read(ref _writeFrame);
        var read = Volatile.Read(ref _readFrame);
        if (write - read >= RingFrames) return;
        var index = (write % RingFrames) * 2;
        _samples[index] = Clamp(left);
        _samples[index + 1] = Clamp(right);
        Volatile.Write(ref _writeFrame, write + 1);
    }

    private void MixChannel(int channel, int sample, ref int left, ref int right)
    {
        if ((_nr51 & (1 << channel)) != 0) right += sample;
        if ((_nr51 & (1 << (channel + 4))) != 0) left += sample;
    }

    private static short Clamp(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);

    private struct PulseChannel(bool hasSweep)
    {
        private static readonly byte[] DutyMasks = [0b0000_0001, 0b1000_0001, 0b1000_0111, 0b0111_1110];
        private readonly bool _hasSweep = hasSweep;
        private byte _dutyLength;
        private byte _envelope;
        private byte _sweep;
        private int _frequency;
        private int _timer;
        private int _dutyPosition;
        private int _length;
        private int _volume;
        private int _envelopeTimer;
        private int _sweepTimer;
        private int _sweepShadow;
        private bool _enabled;
        private bool _lengthEnabled;
        private bool _dacEnabled;
        private bool _sweepEnabled;
        private bool _negateUsed;
        public readonly bool Active => _enabled;
        public readonly bool LengthEnabled => _lengthEnabled;
        public readonly byte DutyLengthRegister => _dutyLength;
        public readonly byte EnvelopeRegister => _envelope;
        public readonly int Output => _enabled && _dacEnabled && (DutyMasks[_dutyLength >> 6] & (1 << _dutyPosition)) != 0 ? _volume : 0;

        public readonly void Capture(Span<byte> state, ref int offset)
        {
            state[offset++] = _dutyLength;
            state[offset++] = _envelope;
            state[offset++] = _sweep;
            BinaryPrimitives.WriteUInt16LittleEndian(state[offset..], (ushort)_frequency); offset += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(state[offset..], (ushort)_timer); offset += 2;
            state[offset++] = (byte)_dutyPosition;
            state[offset++] = (byte)_length;
            state[offset++] = (byte)_volume;
            state[offset++] = (byte)_envelopeTimer;
            state[offset++] = (byte)_sweepTimer;
            BinaryPrimitives.WriteUInt16LittleEndian(state[offset..], (ushort)_sweepShadow); offset += 2;
            state[offset++] = (byte)((_enabled ? 1 : 0) | (_lengthEnabled ? 2 : 0) | (_dacEnabled ? 4 : 0) | (_sweepEnabled ? 8 : 0) | (_negateUsed ? 16 : 0));
        }

        public void Restore(ReadOnlySpan<byte> state, ref int offset)
        {
            _dutyLength = state[offset++];
            _envelope = state[offset++];
            _sweep = state[offset++];
            _frequency = BinaryPrimitives.ReadUInt16LittleEndian(state[offset..]); offset += 2;
            _timer = BinaryPrimitives.ReadUInt16LittleEndian(state[offset..]); offset += 2;
            _dutyPosition = state[offset++];
            _length = state[offset++];
            _volume = state[offset++];
            _envelopeTimer = state[offset++];
            _sweepTimer = state[offset++];
            _sweepShadow = BinaryPrimitives.ReadUInt16LittleEndian(state[offset..]); offset += 2;
            var flags = state[offset++];
            _enabled = (flags & 1) != 0;
            _lengthEnabled = (flags & 2) != 0;
            _dacEnabled = (flags & 4) != 0;
            _sweepEnabled = (flags & 8) != 0;
            _negateUsed = (flags & 16) != 0;
            if ((_sweep & 0x80) != 0 || _frequency > 2047 || _timer > 8192 || _dutyPosition > 7 || _length > 64 || _volume > 15 || _envelopeTimer > 8 || _sweepTimer > 8 || _sweepShadow > 2047 || (flags & 0xE0) != 0)
                throw new ArgumentException("Nieprawidłowy stan kanału pulse APU.", nameof(state));
        }

        public void Reset()
        {
            _dutyLength = _envelope = _sweep = 0;
            _frequency = _timer = _dutyPosition = _length = _volume = 0;
            _envelopeTimer = _sweepTimer = _sweepShadow = 0;
            _enabled = _lengthEnabled = _dacEnabled = _sweepEnabled = false;
        }
        public readonly byte ReadSweep() => (byte)(_sweep | 0x80);
        public void WriteSweep(byte value)
        {
            if ((_sweep & 8) != 0 && (value & 8) == 0 && _negateUsed) _enabled = false;
            _sweep = (byte)(value & 0x7F);
        }
        public void WriteDutyLength(byte value) { _dutyLength = value; _length = 64 - (value & 0x3F); }
        public void WriteEnvelope(byte value) { _envelope = value; _dacEnabled = (value & 0xF8) != 0; if (!_dacEnabled) _enabled = false; }
        public void WriteFrequencyLow(byte value) => _frequency = (_frequency & 0x700) | value;
        public void WriteFrequencyHigh(byte value)
        {
            _frequency = (_frequency & 0xFF) | ((value & 7) << 8);
            _lengthEnabled = (value & 0x40) != 0;
            if ((value & 0x80) != 0) Trigger();
        }
        public void Tick()
        {
            if (_timer > 0) _timer--;
            if (_timer == 0) { _timer = Math.Max(1, (2048 - _frequency) * 4); _dutyPosition = (_dutyPosition + 1) & 7; }
        }
        public void ClockLength() { if (_lengthEnabled && _length > 0 && --_length == 0) _enabled = false; }
        public void ClockEnvelope()
        {
            if (!_enabled || (_envelope & 7) == 0) return;
            if (_envelopeTimer > 0) _envelopeTimer--;
            if (_envelopeTimer == 0) { _envelopeTimer = _envelope & 7; var next = _volume + ((_envelope & 8) != 0 ? 1 : -1); if (next is >= 0 and <= 15) _volume = next; }
        }
        public void ClockSweep()
        {
            if (!_hasSweep || !_sweepEnabled || --_sweepTimer > 0) return;
            _sweepTimer = (_sweep >> 4) & 7; if (_sweepTimer == 0) _sweepTimer = 8;
            if (((_sweep >> 4) & 7) == 0) return;
            var next = CalculateSweep();
            if (next > 2047 || next < 0) { _enabled = false; return; }
            if ((_sweep & 7) != 0) { _sweepShadow = next; _frequency = next; _timer = Math.Max(1, (2048 - next) * 4); if (CalculateSweep() > 2047) _enabled = false; }
        }
        private int CalculateSweep()
        {
            var delta = _sweepShadow >> (_sweep & 7);
            if ((_sweep & 8) != 0) { _negateUsed = true; return _sweepShadow - delta; }
            return _sweepShadow + delta;
        }
        private void Trigger()
        {
            _enabled = _dacEnabled;
            if (_length == 0) _length = 64;
            _timer = Math.Max(1, (2048 - _frequency) * 4);
            _dutyPosition = 0;
            _volume = _envelope >> 4;
            _envelopeTimer = _envelope & 7; if (_envelopeTimer == 0) _envelopeTimer = 8;
            if (_hasSweep) { _sweepShadow = _frequency; _sweepTimer = (_sweep >> 4) & 7; if (_sweepTimer == 0) _sweepTimer = 8; _sweepEnabled = ((_sweep >> 4) & 7) != 0 || (_sweep & 7) != 0; _negateUsed = false; if ((_sweep & 7) != 0 && CalculateSweep() > 2047) _enabled = false; }
        }
    }

    private struct WaveChannel
    {
        private byte _dac;
        private byte _volume;
        private int _frequency;
        private int _timer;
        private int _length;
        private int _position;
        private bool _enabled;
        private bool _lengthEnabled;
        public readonly bool Active => _enabled;
        public readonly bool DacEnabled => (_dac & 0x80) != 0;
        public readonly bool LengthEnabled => _lengthEnabled;
        public readonly byte VolumeCode => (byte)((_volume >> 5) & 3);
        public readonly int Position => _position;
        public int Output { get; private set; }
        public readonly void Capture(Span<byte> state, ref int offset)
        {
            state[offset++] = _dac;
            state[offset++] = _volume;
            BinaryPrimitives.WriteUInt16LittleEndian(state[offset..], (ushort)_frequency); offset += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(state[offset..], (ushort)_timer); offset += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(state[offset..], (ushort)_length); offset += 2;
            state[offset++] = (byte)_position;
            state[offset++] = (byte)Output;
            state[offset++] = (byte)((_enabled ? 1 : 0) | (_lengthEnabled ? 2 : 0));
        }
        public void Restore(ReadOnlySpan<byte> state, ref int offset)
        {
            _dac = state[offset++];
            _volume = state[offset++];
            _frequency = BinaryPrimitives.ReadUInt16LittleEndian(state[offset..]); offset += 2;
            _timer = BinaryPrimitives.ReadUInt16LittleEndian(state[offset..]); offset += 2;
            _length = BinaryPrimitives.ReadUInt16LittleEndian(state[offset..]); offset += 2;
            _position = state[offset++];
            Output = state[offset++];
            var flags = state[offset++];
            _enabled = (flags & 1) != 0;
            _lengthEnabled = (flags & 2) != 0;
            if ((_dac & 0x7F) != 0 || (_volume & 0x9F) != 0 || _frequency > 2047 || _timer > 4096 || _length > 256 || _position > 31 || Output > 15 || (flags & 0xFC) != 0)
                throw new ArgumentException("Nieprawidłowy stan kanału wave APU.", nameof(state));
        }
        public void Reset() { _dac = _volume = 0; _frequency = _timer = _length = _position = Output = 0; _enabled = _lengthEnabled = false; }
        public void WriteDac(byte value) { _dac = (byte)(value & 0x80); if (!DacEnabled) _enabled = false; }
        public void WriteLength(byte value) => _length = 256 - value;
        public void WriteVolume(byte value) => _volume = (byte)(value & 0x60);
        public void WriteFrequencyLow(byte value) => _frequency = (_frequency & 0x700) | value;
        public void WriteFrequencyHigh(byte value) { _frequency = (_frequency & 0xFF) | ((value & 7) << 8); _lengthEnabled = (value & 0x40) != 0; if ((value & 0x80) != 0) Trigger(); }
        public void Tick(byte waveByte)
        {
            if (_timer > 0) _timer--;
            if (_timer == 0) { _timer = Math.Max(1, (2048 - _frequency) * 2); _position = (_position + 1) & 31; }
            var sample = (_position & 1) == 0 ? waveByte >> 4 : waveByte & 0x0F;
            Output = !_enabled || _volume == 0 ? 0 : (sample >> ((_volume >> 5) - 1)) & 0x0F;
        }
        public void ClockLength() { if (_lengthEnabled && _length > 0 && --_length == 0) _enabled = false; }
        private void Trigger() { _enabled = DacEnabled; if (_length == 0) _length = 256; _timer = Math.Max(1, (2048 - _frequency) * 2); _position = 0; }
    }

    private struct NoiseChannel
    {
        private static readonly int[] Divisors = [8, 16, 32, 48, 64, 80, 96, 112];
        private byte _envelope;
        private byte _polynomial;
        private int _length;
        private int _timer;
        private int _lfsr;
        private int _volume;
        private int _envelopeTimer;
        private bool _enabled;
        private bool _lengthEnabled;
        private bool _dacEnabled;
        public readonly bool Active => _enabled;
        public readonly bool LengthEnabled => _lengthEnabled;
        public readonly byte EnvelopeRegister => _envelope;
        public readonly byte PolynomialRegister => _polynomial;
        public readonly int Output => _enabled && _dacEnabled && (_lfsr & 1) == 0 ? _volume : 0;
        public readonly void Capture(Span<byte> state, ref int offset)
        {
            state[offset++] = _envelope;
            state[offset++] = _polynomial;
            state[offset++] = (byte)_length;
            BinaryPrimitives.WriteInt32LittleEndian(state[offset..], _timer); offset += 4;
            BinaryPrimitives.WriteUInt16LittleEndian(state[offset..], (ushort)_lfsr); offset += 2;
            state[offset++] = (byte)_volume;
            state[offset++] = (byte)_envelopeTimer;
            state[offset++] = (byte)((_enabled ? 1 : 0) | (_lengthEnabled ? 2 : 0) | (_dacEnabled ? 4 : 0));
        }
        public void Restore(ReadOnlySpan<byte> state, ref int offset)
        {
            _envelope = state[offset++];
            _polynomial = state[offset++];
            _length = state[offset++];
            _timer = BinaryPrimitives.ReadInt32LittleEndian(state[offset..]); offset += 4;
            _lfsr = BinaryPrimitives.ReadUInt16LittleEndian(state[offset..]); offset += 2;
            _volume = state[offset++];
            _envelopeTimer = state[offset++];
            var flags = state[offset++];
            _enabled = (flags & 1) != 0;
            _lengthEnabled = (flags & 2) != 0;
            _dacEnabled = (flags & 4) != 0;
            if (_length > 64 || _timer is < 0 or > 3_670_016 || _lfsr > 0x7FFF || _volume > 15 || _envelopeTimer > 8 || (flags & 0xF8) != 0)
                throw new ArgumentException("Nieprawidłowy stan kanału noise APU.", nameof(state));
        }
        public void Reset() { _envelope = _polynomial = 0; _length = _timer = _volume = _envelopeTimer = 0; _lfsr = 0x7FFF; _enabled = _lengthEnabled = _dacEnabled = false; }
        public void WriteLength(byte value) => _length = 64 - (value & 0x3F);
        public void WriteEnvelope(byte value) { _envelope = value; _dacEnabled = (value & 0xF8) != 0; if (!_dacEnabled) _enabled = false; }
        public void WritePolynomial(byte value) => _polynomial = value;
        public void WriteControl(byte value) { _lengthEnabled = (value & 0x40) != 0; if ((value & 0x80) != 0) Trigger(); }
        public void Tick()
        {
            if (_timer > 0) _timer--;
            if (_timer != 0) return;
            var divisor = Divisors[_polynomial & 7] << (_polynomial >> 4);
            _timer = Math.Max(1, divisor);
            var xor = (_lfsr ^ (_lfsr >> 1)) & 1;
            _lfsr = (_lfsr >> 1) | (xor << 14);
            if ((_polynomial & 8) != 0) _lfsr = (_lfsr & ~(1 << 6)) | (xor << 6);
        }
        public void ClockLength() { if (_lengthEnabled && _length > 0 && --_length == 0) _enabled = false; }
        public void ClockEnvelope()
        {
            if (!_enabled || (_envelope & 7) == 0) return;
            if (_envelopeTimer > 0) _envelopeTimer--;
            if (_envelopeTimer == 0) { _envelopeTimer = _envelope & 7; var next = _volume + ((_envelope & 8) != 0 ? 1 : -1); if (next is >= 0 and <= 15) _volume = next; }
        }
        private void Trigger() { _enabled = _dacEnabled; if (_length == 0) _length = 64; _timer = Math.Max(1, Divisors[_polynomial & 7] << (_polynomial >> 4)); _lfsr = 0x7FFF; _volume = _envelope >> 4; _envelopeTimer = _envelope & 7; if (_envelopeTimer == 0) _envelopeTimer = 8; }
    }
}
