using System.Text;

namespace WpfApp4.Emu.Machines.Mtx;

public sealed record MtxFdxVideoState(byte[] Characters, byte[] Attributes, byte[] Registers,
    byte AddressHigh, byte AddressLow, byte Character, byte Attribute, byte Register);

// FDX 80-column board, ports 30h–33h and 38h–39h.
public sealed class MtxFdxVideo
{
    public const int Columns = 80, Rows = 24, Width = Columns * 8, Height = Rows * 10;
    private readonly byte[] _characters = new byte[2048], _attributes = new byte[2048], _registers = new byte[18];
    private readonly byte[] _visible = new byte[Columns * Rows];
    private readonly uint[] _frame = new uint[Width * Height];
    private static readonly byte[] Font = MtxFdxVideoFont.Create();
    private byte _addressHigh, _addressLow, _character, _attribute, _register;
    private bool _dirty = true;

    public MtxFdxVideo() => Reset();

    public void Reset()
    {
        Array.Fill(_characters, (byte)' ');
        Array.Fill(_attributes, (byte)7);
        Array.Clear(_registers);
        _registers[1] = Columns; _registers[6] = Rows; _registers[9] = 9;
        _registers[10] = 0x20; _registers[11] = 9;
        _addressHigh = _addressLow = _character = _attribute = _register = 0;
        _dirty = true;
    }

    public byte In(int port) => port switch
    {
        0x32 when (_addressHigh & 0x80) == 0 => _characters[Address],
        0x33 when (_addressHigh & 0x80) == 0 => _attributes[Address],
        0x38 => _register,
        0x39 when _register < _registers.Length => _registers[_register],
        _ => 0xff
    };

    private int Address => ((_addressHigh & 7) << 8) | _addressLow;

    public void Out(int port, byte value)
    {
        switch (port)
        {
            case 0x30:
                _addressLow = value;
                if ((_addressHigh & 0x80) == 0) break;
                if ((_addressHigh & 0x40) != 0) _characters[Address] = _character;
                if ((_addressHigh & 0x20) != 0) _attributes[Address] = _attribute;
                _dirty = true;
                break;
            case 0x31: _addressHigh = value; break;
            case 0x32: _character = value; break;
            case 0x33: _attribute = value; break;
            case 0x38: _register = (byte)(value & 0x1f); break;
            case 0x39 when _register < _registers.Length:
                _registers[_register] = value;
                _dirty = true;
                break;
        }
    }

    private int Start => ((_registers[12] & 7) << 8) | _registers[13];

    public string ReadText()
    {
        var text = new StringBuilder((Columns + 1) * Rows);
        for (int row = 0; row < Rows; row++)
        {
            for (int col = 0; col < Columns; col++)
            {
                byte ch = _characters[(Start + row * Columns + col) & 0x7ff];
                text.Append(ch is >= 32 and < 127 ? (char)ch : ' ');
            }
            if (row < Rows - 1) text.Append('\n');
        }
        return text.ToString();
    }

    public ReadOnlySpan<byte> VisibleCells()
    {
        for (int i = 0; i < _visible.Length; i++) _visible[i] = _characters[(Start + i) & 0x7ff];
        return _visible;
    }

    public ReadOnlySpan<uint> Render()
    {
        if (!_dirty) return _frame;
        int cursor = ((_registers[14] & 7) << 8) | _registers[15];
        bool cursorVisible = (_registers[10] & 0x60) != 0x20;
        for (int cell = 0; cell < Columns * Rows; cell++)
        {
            int address = (Start + cell) & 0x7ff;
            byte ch = _characters[address], attr = _attributes[address];
            uint foreground = Colour(attr & 7), background = Colour((attr >> 3) & 7);
            int origin = (cell / Columns) * 10 * Width + (cell % Columns) * 8;
            for (int y = 0; y < 10; y++)
            {
                byte bits = Font[ch * 10 + y];
                if (cursorVisible && address == cursor && y >= (_registers[10] & 0x1f) && y <= (_registers[11] & 0x1f))
                    bits ^= 0xff;
                for (int x = 0; x < 8; x++)
                    _frame[origin + y * Width + x] = (bits & (0x80 >> x)) != 0 ? foreground : background;
            }
        }
        _dirty = false;
        return _frame;
    }

    private static uint Colour(int colour) => 0xff000000u | ((colour & 1) != 0 ? 0xff0000u : 0)
        | ((colour & 2) != 0 ? 0x00ff00u : 0) | ((colour & 4) != 0 ? 0x0000ffu : 0);

    public MtxFdxVideoState Capture() => new((byte[])_characters.Clone(), (byte[])_attributes.Clone(),
        (byte[])_registers.Clone(), _addressHigh, _addressLow, _character, _attribute, _register);

    public void Restore(MtxFdxVideoState state)
    {
        state.Characters.CopyTo(_characters, 0); state.Attributes.CopyTo(_attributes, 0);
        state.Registers.CopyTo(_registers, 0);
        _addressHigh = state.AddressHigh; _addressLow = state.AddressLow;
        _character = state.Character; _attribute = state.Attribute; _register = state.Register;
        _dirty = true;
    }
}
