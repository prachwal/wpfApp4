namespace WpfApp4.Emu.Devices.Pc;

public enum SoundBlasterModel
{
    Sb2,
    Sb16
}

public sealed record SoundBlasterTransferState(
    SoundBlasterModel Model, bool Word, bool IsSigned, bool Stereo, bool Irq8, bool Irq16, byte MixerIndex,
    int AdpcmBits, int Predictor, int Step, bool NeedReference, byte Packed, int PackedRemaining,
    int PackedIndex, bool PackedEnd);

public sealed partial class SoundBlaster
{
    private readonly SoundBlasterModel _model;
    private readonly int _mixerIrq;
    private readonly byte _mixerDma;
    private bool _word, _signed, _stereo, _irq8, _irq16;
    private byte _mixerIndex, _packed;
    private int _adpcmBits, _predictor = 128, _adpcmStep, _packedRemaining, _packedIndex;
    private bool _needReference, _packedEnd;

    private byte ReadMixer() => _mixerIndex switch
    {
        0x80 => (byte)(_mixerIrq switch { 2 or 9 => 1, 5 => 2, 7 => 4, 10 => 8, _ => 0 }),
        0x81 => _mixerDma,
        0x82 => (byte)(0x20 | (_irq8 ? 1 : 0) | (_irq16 ? 2 : 0)),
        _ => 0xFF
    };

    private SoundBlasterTransferState CaptureTransfer() => new(_model, _word, _signed, _stereo,
        _irq8, _irq16, _mixerIndex, _adpcmBits, _predictor, _adpcmStep, _needReference, _packed,
        _packedRemaining, _packedIndex, _packedEnd);

    private static void ValidateTransfer(SoundBlasterTransferState? state)
    {
        if (state is null) return;
        if (state.Model is < SoundBlasterModel.Sb2 or > SoundBlasterModel.Sb16
            || state.AdpcmBits is not (0 or 2 or 3 or 4) || state.Predictor is < 0 or > 255
            || state.Step is < 0 or > 3 || state.PackedRemaining is < 0 or > 4
            || state.PackedIndex is < 0 or > 4
            || (state.Model == SoundBlasterModel.Sb2 && (state.Word || state.Stereo || state.IsSigned || state.Irq16)))
            throw new InvalidDataException("Nieprawidłowy stan transferu Sound Blaster.");
    }

    private void RestoreTransfer(SoundBlasterTransferState? state)
    {
        if (state is null)
        {
            ResetTransfer();
            _irq8 = _irqPending;
            return;
        }
        _word = state.Word;
        _signed = state.IsSigned;
        _stereo = state.Stereo;
        _irq8 = state.Irq8;
        _irq16 = state.Irq16;
        _mixerIndex = state.MixerIndex;
        _adpcmBits = state.AdpcmBits;
        _predictor = state.Predictor;
        _adpcmStep = state.Step;
        _needReference = state.NeedReference;
        _packed = state.Packed;
        _packedRemaining = state.PackedRemaining;
        _packedIndex = state.PackedIndex;
        _packedEnd = state.PackedEnd;
    }

    private void ResetTransfer()
    {
        _word = _signed = _stereo = _irq8 = _irq16 = _needReference = _packedEnd = false;
        _mixerIndex = _packed = 0;
        _adpcmBits = _adpcmStep = _packedRemaining = _packedIndex = 0;
        _predictor = 128;
        _irqPending = false;
    }

    private void RaiseDmaIrq(bool word)
    {
        if (word) _irq16 = true;
        else _irq8 = true;
        _irqPending = true;
        _raiseIrq();
    }

    private byte AcknowledgeWordIrq()
    {
        _irq16 = false;
        _irqPending = _irq8;
        return 0xFF;
    }

    private static int Sb16ParamCount(byte command, int fallback) => command switch
    {
        >= 0xB0 and <= 0xCF => 3,
        0x41 or 0x42 or 0x16 or 0x17 or 0x74 or 0x75 or 0x76 or 0x77 => 2,
        _ => fallback
    };

    private bool ExecuteSb16(byte command)
    {
        if (command is >= 0xB0 and <= 0xCF)
        {
            bool word = command < 0xC0;
            bool recording = (command & 8) != 0;
            bool auto = (command & 4) != 0;
            int length = (_params[1] | _params[2] << 8) + 1;
            StartDma(length, auto, recording);
            _word = word;
            _signed = (_params[0] & 0x10) != 0;
            _stereo = (_params[0] & 0x20) != 0;
            return true;
        }
        switch (command)
        {
            case 0x41:
            case 0x42:
                _rate = Math.Clamp((_params[0] << 8) | _params[1], 1, OutputSampleRate);
                UpdateRateFilter();
                return true;
            case 0x16: case 0x17: case 0x74: case 0x75: case 0x76: case 0x77:
                StartAdpcm(Length(), command is 0x16 or 0x17 ? 2 : command is 0x76 or 0x77 ? 3 : 4,
                    (command & 1) != 0, false);
                return true;
            case 0x1F: case 0x7D: case 0x7F:
                StartAdpcm(_autoBlockLength, command == 0x1F ? 2 : command == 0x7F ? 3 : 4, true, true);
                return true;
            case 0xD5: if (_word) _paused = true; return true;
            case 0xD6: if (_word) _paused = false; return true;
            case 0xD9: if (_word) _autoInit = false; return true;
            case 0xE1: _output.Enqueue(0x04); _output.Enqueue(0x05); return true;
            case 0xF3: RaiseDmaIrq(true); return true;
            default: return false;
        }
    }

    private void StartAdpcm(int length, int bits, bool reference, bool auto)
    {
        StartDma(length, auto, false);
        _adpcmBits = bits;
        _needReference = reference;
    }

    private bool TryPlaybackSample(out short sample)
    {
        sample = 0;
        if (_adpcmBits != 0) return TryAdpcmSample(out sample);
        if (_word)
        {
            if (!_dma.ReadWord(out var word, out _)) return false;
            sample = _signed ? unchecked((short)word) : (short)(word - 32768);
        }
        else
        {
            if (!_dma.ReadByte(out var raw, out _)) return false;
            sample = _signed ? (short)(unchecked((sbyte)raw) << 8) : Sample(raw);
        }
        if (--_blockRemaining == 0) BlockEnded(true);
        return true;
    }

    private bool TryAdpcmSample(out short sample)
    {
        sample = 0;
        if (_packedRemaining == 0)
        {
            if (!_dma.ReadByte(out _packed, out _)) return false;
            _packedEnd = --_blockRemaining == 0;
            if (_needReference)
            {
                _needReference = false;
                _predictor = _packed;
                _adpcmStep = 0;
                sample = Sample(_packed);
                if (_packedEnd)
                {
                    BlockEnded(true);
                    if (_autoInit) _needReference = true;
                }
                return true;
            }
            _packedIndex = 0;
            _packedRemaining = _adpcmBits == 4 ? 2 : _adpcmBits == 3 ? 3 : 4;
        }
        int size = _adpcmBits == 3 && _packedIndex == 2 ? 2 : _adpcmBits;
        int shift = _adpcmBits switch
        {
            4 => 4 - 4 * _packedIndex,
            3 => 5 - 3 * _packedIndex + (_packedIndex == 2 ? 1 : 0),
            _ => 6 - 2 * _packedIndex
        };
        int code = (_packed >> shift) & ((1 << size) - 1);
        int sign = 1 << (size - 1);
        int delta = code & (sign - 1);
        int magnitude = delta << (_adpcmStep + (_adpcmBits == 2 ? 2 : 0));
        _predictor = Math.Clamp(_predictor + ((code & sign) == 0 ? magnitude : -magnitude), 0, 255);
        int limit = _adpcmBits == 4 ? 5 : _adpcmBits == 3 && size == 3 ? 3 : 1;
        if (delta >= limit) _adpcmStep = Math.Min(3, _adpcmStep + 1);
        else if (delta == 0) _adpcmStep = Math.Max(0, _adpcmStep - 1);
        sample = Sample((byte)_predictor);
        _packedIndex++;
        if (--_packedRemaining == 0 && _packedEnd)
        {
            BlockEnded(true);
            if (_autoInit) _needReference = true;
        }
        return true;
    }
}
