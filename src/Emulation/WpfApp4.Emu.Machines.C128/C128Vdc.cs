namespace WpfApp4.Emu.Machines.C128;

/// <summary>8563 indexed registers and independent video RAM.</summary>
public sealed class C128Vdc
{
    public const int Width = 640;
    public const int Height = 200;
    private readonly byte[] _registers = new byte[37];
    private readonly byte[] _ram;
    private byte _index;
    private long _cycles;

    public C128Vdc(int ramSize = 0x4000)
    {
        if (ramSize is not (0x4000 or 0x10000)) throw new ArgumentOutOfRangeException(nameof(ramSize));
        _ram = new byte[ramSize];
    }

    public byte ReadStatus() => (byte)(0x80 | ((_cycles % 19656) >= 18000 ? 0x20 : 0));
    public int ScreenAddress => (_registers[12] << 8) | _registers[13];
    public byte ReadVideoRam(int address) => _ram[address & (_ram.Length - 1)];
    public void Select(byte index) => _index = (byte)(index & 0x3F);
    public void Advance(long cycles) => _cycles += cycles;

    public byte ReadData()
    {
        if (_index >= _registers.Length) return 0xFF;
        if (_index != 31) return _registers[_index];
        byte value = _ram[UpdateAddress & (_ram.Length - 1)];
        UpdateAddress++;
        return value;
    }

    public void WriteData(byte value)
    {
        if (_index >= _registers.Length) return;
        _registers[_index] = value;
        if (_index == 31)
        {
            _ram[UpdateAddress & (_ram.Length - 1)] = value;
            UpdateAddress++;
        }
        else if (_index == 30)
        {
            ushort source = (ushort)((_registers[32] << 8) | _registers[33]);
            int count = value == 0 ? 256 : value;
            bool copy = (_registers[24] & 0x80) != 0;
            for (int i = 0; i < count; i++)
            {
                byte data = copy ? _ram[source++ & (_ram.Length - 1)] : _registers[31];
                _ram[UpdateAddress & (_ram.Length - 1)] = data;
                UpdateAddress++;
            }
            if (copy) { _registers[32] = (byte)(source >> 8); _registers[33] = (byte)source; }
        }
    }

    private ushort UpdateAddress
    {
        get => (ushort)((_registers[18] << 8) | _registers[19]);
        set { _registers[18] = (byte)(value >> 8); _registers[19] = (byte)value; }
    }

    /// <summary>Renders the standard 80-column text or bitmap display into 4-bit palette indices.</summary>
    public void Render(Span<byte> pixels)
    {
        if (pixels.Length < Width * Height) throw new ArgumentException("VDC frame buffer is too small.", nameof(pixels));
        int screen = (_registers[12] << 8) | _registers[13];
        int attributes = (_registers[20] << 8) | _registers[21];
        int character = (_registers[28] & 0xE0) << 8;
        int height = (_registers[9] & 0x1F) + 1;
        int mask = _ram.Length - 1;
        bool bitmap = (_registers[25] & 0x80) != 0;
        bool useAttributes = (_registers[25] & 0x40) != 0;
        for (int y = 0; y < Height; y++)
        {
            for (int col = 0; col < 80; col++)
            {
                int cell = (y / height) * 80 + col;
                byte attr = useAttributes ? _ram[(attributes + cell) & mask] : (byte)(_registers[26] >> 4);
                byte bits = bitmap ? _ram[(screen + y * 80 + col) & mask]
                    : _ram[(character + ((_ram[(screen + cell) & mask] | ((attr & 0x80) << 1)) * (height > 16 ? 32 : 16)) + y % height) & mask];
                if ((attr & 0x20) != 0 && y % height == (_registers[29] & 0x1F)) bits = 0xFF;
                if ((attr & 0x40) != 0) bits ^= 0xFF;
                if ((attr & 0x10) != 0 && (_cycles / 300000 & 1) != 0) bits = 0;
                byte foreground = (byte)(attr & 15), background = (byte)(_registers[26] & 15);
                for (int bit = 0; bit < 8; bit++)
                    pixels[y * Width + col * 8 + bit] = (bits & (0x80 >> bit)) != 0 ? foreground : background;
            }
        }
    }

    public C128VdcState Capture() => new((byte[])_registers.Clone(), (byte[])_ram.Clone(), _index, _cycles);
    public void Restore(C128VdcState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Registers.Length != _registers.Length || state.Ram.Length != _ram.Length)
            throw new ArgumentException("Invalid VDC state.", nameof(state));
        state.Registers.CopyTo(_registers, 0);
        state.Ram.CopyTo(_ram, 0);
        _index = state.Index;
        _cycles = state.Cycles;
    }
}

public sealed record C128VdcState(byte[] Registers, byte[] Ram, byte Index, long Cycles);
