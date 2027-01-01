namespace WpfApp4.Emu.Machines.C128;

/// <summary>8563 indexed registers and independent video RAM.</summary>
public sealed class C128Vdc
{
    public const int Width = 640;
    public const int Height = 200;
    private readonly byte[] _registers = new byte[37];
    private readonly byte[] _ram;
    private byte _index;
    private byte _readLatch;
    private long _cycles;
    private long _busyUntil;
    private long _rasterCycles, _dotRemainder;
    private int _horizontalDot, _row, _rowRaster, _adjustLine = -1;
    private bool _displayEnabled;

    public C128Vdc(int ramSize = 0x4000)
    {
        if (ramSize is not (0x4000 or 0x10000)) throw new ArgumentOutOfRangeException(nameof(ramSize));
        _ram = new byte[ramSize];
    }

    public byte ReadStatus()
        => (byte)((_cycles >= _busyUntil ? 0x80 : 0) | (VerticalBlank() ? 0x20 : 0));

    private bool VerticalBlank()
    {
        SyncRaster();
        return !_displayEnabled;
    }

    private void SyncRaster()
    {
        // The VDC's 16 MHz clock continues independently of CPU register accesses.
        // Preserve the counters when software changes the raster geometry.
        long elapsed = _cycles - _rasterCycles;
        if (elapsed == 0) return;
        _rasterCycles = _cycles;
        long scaled = (elapsed % C128Machine.ClockHz) * 16_000_000 + _dotRemainder;
        long dots = (elapsed / C128Machine.ClockHz) * 16_000_000 + scaled / C128Machine.ClockHz;
        _dotRemainder = scaled % C128Machine.ClockHz;
        int lineDots = (_registers[0] + 1) * ((_registers[22] >> 4) + 1);
        dots += _horizontalDot;
        long lines = dots / lineDots;
        _horizontalDot = (int)(dots % lineDots);
        int rowLines = (_registers[9] & 0x1F) + 1;
        int adjust = _registers[5] & 0x1F;
        int lastRow = _registers[4] & 0x7F;
        while (lines > 0)
        {
            if (_row == 0 && _rowRaster == 0 && _adjustLine < 0)
            {
                int frameLines = (lastRow + 1) * rowLines + adjust;
                if (lines >= frameLines)
                {
                    lines %= frameLines;
                    _displayEnabled = (_registers[6] & 0x7F) != 0;
                }
            }
            if (lines == 0) break;
            if (_adjustLine >= 0)
            {
                int remaining = Math.Max(1, adjust - _adjustLine);
                if (lines < remaining) { _adjustLine += (int)lines; break; }
                lines -= remaining;
                _row = _rowRaster = 0;
                _adjustLine = -1;
                _displayEnabled = (_registers[6] & 0x7F) != 0;
                continue;
            }
            int toRowEnd = ((_registers[9] - _rowRaster) & 0x1F) + 1;
            if (lines < toRowEnd) { _rowRaster = (_rowRaster + (int)lines) & 0x1F; break; }
            lines -= toRowEnd;
            _rowRaster = 0;
            if (++_row > lastRow)
            {
                if (adjust != 0) { _adjustLine = 0; _row = 0; }
                else _row = 0;
            }
            _displayEnabled = _adjustLine < 0 && _row < (_registers[6] & 0x7F);
        }
    }

    private void MemoryBusy() => _busyUntil = _cycles + (VerticalBlank() ? 4 : 43);
    public int ScreenAddress => (_registers[12] << 8) | _registers[13];
    public int ScreenRowStride => _registers[1] + _registers[27];
    // R28 bit 4 selects 64K DRAM addressing. Mismatched chip sizes remap
    // the multiplexed address lines, as in VICE's vdc_ram_read/store.
    // https://github.com/VICE-Team/svn-mirror/blob/master/vice/src/vdc/vdc-mem.c
    private int RamAddress(int address)
    {
        address &= 0xFFFF;
        bool addressing64K = (_registers[28] & 0x10) != 0;
        if (_ram.Length == 0x10000)
            return addressing64K ? address : (address & 0x80FF) | ((address & 0x3F00) << 1) | (address & 0x0100);
        return addressing64K ? (address & 0x00FF) | ((address & 0x7E00) >> 1) : address & 0x3FFF;
    }

    public byte ReadVideoRam(int address) => _ram[RamAddress(address)];
    public void Select(byte index) => _index = (byte)(index & 0x3F);
    public void Advance(long cycles) => _cycles += cycles;

    public byte ReadData()
    {
        if (_index >= _registers.Length) return 0xFF;
        if (_index != 31)
        {
            // Unused bits read high on the 8563.
            byte mask = _index switch
            {
                5 or 9 or 11 or 23 or 29 => 0xE0,
                8 => 0xFC,
                10 => 0x80,
                28 => 0x0F,
                36 => 0xF0,
                _ => 0
            };
            return (byte)(_registers[_index] | mask);
        }
        // R18/R19 and each R31 access prefetch the next byte into the data latch.
        // https://www.pagetable.com/docs/Commodore%20128%20Programmer%27s%20Reference%20Guide.pdf#page=337
        byte value = _readLatch;
        _registers[31] = value;
        UpdateAddress++;
        _readLatch = ReadVideoRam(UpdateAddress);
        MemoryBusy();
        return value;
    }

    public void WriteData(byte value)
    {
        if (_index >= _registers.Length) return;
        // The update interface is unavailable while VRAM is being accessed.
        // Hardware examples that omit the ready check can lose writes.
        // https://sourceforge.net/p/vice-emu/bugs/2049/
        if (_cycles < _busyUntil) return;
        if (_index is 16 or 17) return;
        if (_index is 0 or 4 or 5 or 6 or 9 or 22) SyncRaster();
        _registers[_index] = value;
        if (_index == 6 && _cycles == 0) _displayEnabled = (value & 0x7F) != 0;
        if (_index is 18 or 19)
        {
            _readLatch = ReadVideoRam(UpdateAddress);
            MemoryBusy();
        }
        else if (_index == 31)
        {
            _ram[RamAddress(UpdateAddress)] = value;
            UpdateAddress++;
            _readLatch = ReadVideoRam(UpdateAddress);
            MemoryBusy();
        }
        else if (_index == 30)
        {
            ushort source = (ushort)((_registers[32] << 8) | _registers[33]);
            int count = value == 0 ? 256 : value;
            // Approximate ready delays follow VICE's VDC model, in host CPU cycles.
            // https://github.com/VICE-Team/svn-mirror/blob/master/vice/src/vdc/vdc-mem.c
            bool copy = (_registers[24] & 0x80) != 0;
            _busyUntil = _cycles + (count * (copy ? 120 : 66) + 99) / 100;
            for (int i = 0; i < count; i++)
            {
                byte data = copy ? ReadVideoRam(source++) : _registers[31];
                _ram[RamAddress(UpdateAddress)] = data;
                UpdateAddress++;
            }
            if (copy)
            {
                _registers[31] = ReadVideoRam(source - 1);
                _registers[32] = (byte)(source >> 8); _registers[33] = (byte)source;
            }
            _readLatch = ReadVideoRam(UpdateAddress);
        }
    }

    private ushort UpdateAddress
    {
        get => (ushort)((_registers[18] << 8) | _registers[19]);
        set { _registers[18] = (byte)(value >> 8); _registers[19] = (byte)value; }
    }

    /// <summary>Renders the standard 80-column text or bitmap display into 4-bit palette indices.</summary>
    // perf-reviewed 2026-12-19: Release, 20 text frames, best of five: 5.45 -> 5.67 ms, 0 B with vertical scroll.
    // R24 skips scanlines at the top of the display.
    // https://www.pagetable.com/docs/Commodore%20128%20Programmer%27s%20Reference%20Guide.pdf#page=338
    public void Render(Span<byte> pixels)
    {
        if (pixels.Length < Width * Height) throw new ArgumentException("VDC frame buffer is too small.", nameof(pixels));
        int screen = (_registers[12] << 8) | _registers[13];
        int attributes = (_registers[20] << 8) | _registers[21];
        int character = (_registers[28] & 0xE0) << 8;
        int height = (_registers[9] & 0x1F) + 1;
        int scroll = _registers[24] & 0x1F;
        int stride = ScreenRowStride;
        int columns = Math.Min(80, (int)_registers[1]);
        byte background = (byte)(_registers[26] & 15);
        bool bitmap = (_registers[25] & 0x80) != 0;
        bool useAttributes = (_registers[25] & 0x40) != 0;
        int cursorMode = (_registers[10] >> 5) & 3;
        int cursorStart = _registers[10] & 0x1F;
        int cursorEnd = _registers[11] & 0x1F;
        int cursorAddress = (_registers[14] << 8) | _registers[15];
        bool cursorOn = !bitmap && cursorMode switch
        {
            0 => true,
            2 => (_cycles / 160_000 & 1) == 0,
            3 => (_cycles / 320_000 & 1) == 0,
            _ => false
        };
        for (int y = 0; y < Height; y++)
        {
            int sourceY = y + scroll;
            int rowRaster = sourceY % height;
            if (columns < 80) pixels.Slice(y * Width + columns * 8, Width - columns * 8).Fill(background);
            for (int col = 0; col < columns; col++)
            {
                int cell = (sourceY / height) * stride + col;
                int screenCell = (screen + cell) & 0xFFFF;
                byte attr = useAttributes ? ReadVideoRam(attributes + cell) : (byte)(_registers[26] >> 4);
                // Bitmap scanlines advance independently of the character/attribute row counter.
                byte bits = bitmap ? ReadVideoRam(screen + y * stride + col)
                    : ReadVideoRam(character + ((ReadVideoRam(screen + cell) | ((attr & 0x80) << 1)) * (height > 16 ? 32 : 16)) + rowRaster);
                if (!bitmap)
                {
                    if ((attr & 0x20) != 0 && rowRaster == (_registers[29] & 0x1F)) bits = 0xFF;
                    if ((attr & 0x10) != 0 && (_cycles / 300000 & 1) != 0) bits = 0;
                    if ((attr & 0x40) != 0) bits ^= 0xFF;
                    if (cursorOn && screenCell == cursorAddress && rowRaster >= cursorStart && rowRaster <= cursorEnd) bits ^= 0xFF;
                }
                if ((_registers[24] & 0x40) != 0) bits ^= 0xFF;
                byte foreground = (byte)(attr & 15);
                byte pixelBackground = bitmap && useAttributes ? (byte)(attr >> 4) : background;
                for (int bit = 0; bit < 8; bit++)
                    pixels[y * Width + col * 8 + bit] = (bits & (0x80 >> bit)) != 0 ? foreground : pixelBackground;
            }
        }
    }

    public C128VdcState Capture()
    {
        SyncRaster();
        return new((byte[])_registers.Clone(), (byte[])_ram.Clone(), _index, _cycles, _busyUntil,
            new(_dotRemainder, _horizontalDot, _row, _rowRaster, _adjustLine, _displayEnabled), _readLatch);
    }
    public void Restore(C128VdcState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Registers.Length != _registers.Length || state.Ram.Length != _ram.Length)
            throw new ArgumentException("Invalid VDC state.", nameof(state));
        if (state.Cycles < 0 || state.Raster is { } position &&
            (position.DotRemainder < 0 || position.DotRemainder >= C128Machine.ClockHz
             || position.HorizontalDot is < 0 or >= 4096 || position.Row is < 0 or > 127
             || position.RowRaster is < 0 or > 31 || position.AdjustLine is < -1 or > 31))
            throw new ArgumentException("Invalid VDC raster state.", nameof(state));
        state.Registers.CopyTo(_registers, 0);
        state.Ram.CopyTo(_ram, 0);
        _index = state.Index;
        _cycles = state.Cycles;
        _busyUntil = state.BusyUntil;
        _readLatch = state.ReadLatch ?? ReadVideoRam(UpdateAddress);
        _rasterCycles = _cycles;
        if (state.Raster is { } raster)
        {
            _dotRemainder = raster.DotRemainder;
            _horizontalDot = raster.HorizontalDot;
            _row = raster.Row;
            _rowRaster = raster.RowRaster;
            _adjustLine = raster.AdjustLine;
            _displayEnabled = raster.DisplayEnabled;
        }
        else
        {
            _rasterCycles = _dotRemainder = 0;
            _horizontalDot = _row = _rowRaster = 0;
            _adjustLine = -1;
            _displayEnabled = (_registers[6] & 0x7F) != 0;
            SyncRaster();
        }
    }
}

public sealed record C128VdcRasterState(long DotRemainder, int HorizontalDot, int Row, int RowRaster, int AdjustLine,
    bool DisplayEnabled = false);
public sealed record C128VdcState(byte[] Registers, byte[] Ram, byte Index, long Cycles, long BusyUntil = 0,
    C128VdcRasterState? Raster = null, byte? ReadLatch = null);
