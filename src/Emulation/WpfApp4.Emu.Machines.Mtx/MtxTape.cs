using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.Mtx;

public sealed record MtxTapeSnapshot(int Position, long Remaining, int Preamble, int Bit, bool Half, bool Motor, bool Playing, bool Output);

/// <summary>MTX byte images and CAS files containing little-endian pulse intervals in Z80 clocks.</summary>
public sealed class MtxTape
{
    private const int Zero = 0x348, One = 0x690;
    private readonly byte[] _image;
    private readonly bool _cas;
    private int _position, _preamble = 1500, _bit;
    private long _remaining;
    private bool _half, _motor = true, _output;
    public bool Playing { get; set; } = true;
    public MtxTape(byte[] image, bool cas)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length == 0 || (cas && (image.Length & 1) != 0)) throw new InvalidDataException("Invalid MTX tape image.");
        _image = (byte[])image.Clone();
        _cas = cas;
    }
    public void SetMotor(bool on) => _motor = on;
    public void ResetMotor() => _motor = true;
    public void WriteSignal(bool value) => _output = value;
    public bool Output => _output;
    public void Rewind()
    {
        _position = _bit = 0; _preamble = 1500; _remaining = 0; _half = false;
    }
    public void Advance(long cycles, Action pulse)
    {
        if (!_motor || !Playing) return;
        while (cycles >= _remaining)
        {
            cycles -= _remaining;
            if (_cas)
            {
                if (_position >= _image.Length) { Playing = false; return; }
                pulse();
                _remaining = BinaryPrimitives.ReadUInt16LittleEndian(_image.AsSpan(_position, 2));
                _position += 2;
            }
            else
            {
                if (_position >= _image.Length) { Playing = false; return; }
                pulse();
                if (_preamble > 0) _remaining = --_preamble == 0 ? One : Zero;
                else
                {
                    _remaining = (_image[_position] & (1 << _bit)) != 0 ? One : Zero;
                    if (_half && ++_bit == 8) { _bit = 0; _position++; }
                    _half = !_half;
                }
            }
        }
        _remaining -= cycles;
    }
    public MtxTapeSnapshot Capture() => new(_position, _remaining, _preamble, _bit, _half, _motor, Playing, _output);
    public void Restore(MtxTapeSnapshot state)
    {
        _position = state.Position; _remaining = state.Remaining; _preamble = state.Preamble; _bit = state.Bit;
        _half = state.Half; _motor = state.Motor; Playing = state.Playing; _output = state.Output;
    }
}
