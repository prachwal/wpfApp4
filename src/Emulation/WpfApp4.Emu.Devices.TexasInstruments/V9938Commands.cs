namespace WpfApp4.Emu.Devices.V9938;

public sealed partial class V9938
{
    private int _code, _operation, _sx, _sy, _dx, _dy, _nx, _ny, _cx, _cy, _tx, _ty, _error, _commandCycles;
    private bool _majorY, _ready;

    private V9938CommandState CaptureCommand() => new(_code, _operation, _sx, _sy, _dx, _dy,
        _nx, _ny, _cx, _cy, _tx, _ty, _error, _majorY, _ready, _commandCycles);

    private static void ValidateCommand(V9938CommandState state)
    {
        if (state.Code is < 0 or > 15 || state.Operation is < 0 or > 15 || state.CycleRemainder is < 0 or > 512
            || state.Nx is < 0 or > 1024 || state.Ny is < 0 or > 1024
            || state.X is < 0 or > 1024 || state.Y is < 0 or > 1024)
            throw new InvalidDataException("Invalid V9938 command state.");
    }

    private void RestoreCommand(V9938CommandState state)
    {
        _code = state.Code; _operation = state.Operation;
        _sx = state.Sx; _sy = state.Sy; _dx = state.Dx; _dy = state.Dy;
        _nx = state.Nx; _ny = state.Ny; _cx = state.X; _cy = state.Y;
        _tx = state.Tx; _ty = state.Ty; _error = state.Error;
        _majorY = state.MajorY; _ready = state.Ready; _commandCycles = state.CycleRemainder;
    }

    private void ResetCommand()
    {
        _code = _operation = _sx = _sy = _dx = _dy = _nx = _ny = _cx = _cy = _tx = _ty = _error = _commandCycles = 0;
        _majorY = _ready = false;
        _commandStage = 0;
        _sourceValid = _destinationValid = false;
        _status[2] &= 0x7E;
    }

    private int RegisterPair(int index, int mask) => (_reg[index] | (_reg[index + 1] << 8)) & mask;
    private int PixelWidth => Mode is 16 or 20 ? 512 : 256;
    private int PixelBits => Mode == 16 ? 2 : Mode == 28 ? 8 : 4;
    private int PixelsPerByte => 8 / PixelBits;

    private void StartCommand(byte value)
    {
        ResetCommand();
        int code = value >> 4;
        if (code < 4 || Mode is not (12 or 16 or 20 or 28)) return;
        _code = code;
        _operation = value & 15;
        _sx = RegisterPair(32, 511); _sy = RegisterPair(34, 1023);
        _dx = RegisterPair(36, 511); _dy = RegisterPair(38, 1023);
        _nx = RegisterPair(40, 511); _ny = RegisterPair(42, 1023);
        if (code >= 8)
        {
            if (_ny == 0) _ny = 1024;
            // Command rectangles stop at the horizontal edge. See openMSX VDPCmdEngine clipNX/clipNY.
            bool high = code >= 12;
            int unit = high ? PixelsPerByte : 1;
            int width = PixelWidth / unit;
            int first = (code == 10 ? _sx : _dx) / unit;
            int second = code is 9 or 13 ? _sx / unit : first;
            int count = code == 14 ? width : _nx / unit;
            if (count == 0) count = width;
            int available = first >= width || second >= width ? 1
                : (_reg[45] & 4) != 0 ? Math.Min(first, second) + 1 : width - Math.Max(first, second);
            _nx = Math.Min(count, available) * unit;
            if ((_reg[45] & 8) != 0)
            {
                int last = code == 10 ? _sy : _dy;
                if (code is 9 or 13 or 14) last = Math.Min(last, _sy);
                _ny = Math.Min(_ny, last + 1);
            }
        }
        _majorY = (_reg[45] & 1) != 0;
        _tx = code == 6 ? _sx : _dx; _ty = _dy;
        _error = ((_nx - 1) >> 1) & 1023;
        _status[2] |= 1;
        // Measured /CSW-to-first-access delays, in VDP clocks. openMSX's
        // port timestamp precedes /CSW by 18 clocks.
        // https://github.com/openMSX/openMSX/blob/master/src/video/VDPAccessSlots.hh
        _commandCycles = code switch { 4 => 45, 9 => 46, 10 => 58,
            12 or 13 or 14 => 82, 7 or 15 => 94, _ => 70 };
        _commandCycles += CommandSpriteDelay;
    }

    private int CommandSpriteDelay => DisplaySlotsActive && (_reg[8] & 2) == 0 ? 1 : 0;

    private int ReadPixel(int x, int y)
    {
        x &= PixelWidth - 1;
        int bits = PixelBits, perByte = 8 / bits;
        int address = ((y * (PixelWidth / perByte)) + x / perByte) & 0x1FFFF;
        int data = _executingCommand && _sourceValid ? _commandSource : Fetch(address);
        return (data >> (8 - bits * (1 + x % perByte))) & ((1 << bits) - 1);
    }

    private void WritePixel(int x, int y, int color, int operation)
    {
        // Codes 5–7 and 13–15 are invalid logical operations.
        if ((operation & 7) > 4) return;
        x &= PixelWidth - 1;
        int bits = PixelBits, perByte = 8 / bits, mask = (1 << bits) - 1;
        int address = Physical((y * (PixelWidth / perByte) + x / perByte) & 0x1FFFF);
        int shift = 8 - bits * (1 + x % perByte);
        color &= mask;
        if ((operation & 8) != 0 && color == 0) return;
        int prior = _executingCommand && _destinationValid ? _commandDestination : Vram[address];
        int old = (prior >> shift) & mask;
        int result = (operation & 7) switch
        {
            1 => old & color, 2 => old | color, 3 => old ^ color, 4 => ~color, _ => color
        };
        Vram[address] = (byte)((prior & ~(mask << shift)) | ((result & mask) << shift));
    }

    private void SupplyCommandData(byte value)
    {
        if (_code is 11 or 15 && _ready)
        {
            _reg[44] = value;
            _ready = false;
            _status[2] &= 0x7F;
        }
    }

    private void ConsumeCommandRead()
    {
        if (_code == 10 && _ready)
        {
            _ready = false;
            _status[2] &= 0x7F;
            if (_cy >= _ny) FinishCommand();
        }
    }

    private void FinishCommand()
    {
        _code = 0;
        _ready = false;
        _status[2] &= 0x7E;
    }

    private void AdvanceCommandSlot()
    {
        int accesses = _code switch { 5 or 7 or 8 or 11 => 2, 9 => 3, 13 or 14 => 2, _ => 1 };
        bool source = _code is 4 or 6 or 9 or 10 or 13 or 14;
        if (_commandStage == 0 && source)
        {
            int direction = (_reg[45] & 4) != 0 ? -1 : 1;
            int vertical = (_reg[45] & 8) != 0 ? -1 : 1;
            int x = _code switch { 4 => _sx, 6 => _tx, 14 => (_dx + _cx * direction) & -PixelsPerByte,
                13 => (_sx + _cx * direction) & -PixelsPerByte, _ => _sx + _cx * direction };
            int y = _code is 4 or 6 ? _sy : _sy + _cy * vertical;
            bool extended = (_reg[45] & (_code == 14 ? 0x20 : 0x10)) != 0;
            _commandSource = extended ? (byte)0xFF : Vram[PixelByteAddress(x, y)];
            _sourceValid = true;
        }
        else if ((_commandStage == 0 && _code is 5 or 7 or 8 or 11) || (_commandStage == 1 && _code == 9))
        {
            int direction = (_reg[45] & 4) != 0 ? -1 : 1;
            int vertical = (_reg[45] & 8) != 0 ? -1 : 1;
            int x = _code == 5 ? _dx : _code == 7 ? _tx : _dx + _cx * direction;
            int y = _code == 5 ? _dy : _code == 7 ? _ty : _dy + _cy * vertical;
            _commandDestination = (_reg[45] & 0x20) != 0 ? (byte)0xFF : Vram[PixelByteAddress(x, y)];
            _destinationValid = true;
        }
        if (++_commandStage < accesses)
        {
            _commandCycles = _code == 9 && _commandStage == 1 ? 32 : 24;
            _commandCycles += CommandSpriteDelay;
            return;
        }
        _commandStage = 0;
        int previousLine = _cy;
        int previousMinor = _majorY ? _tx : _ty;
        _executingCommand = true;
        try { StepCommand(); }
        finally { _executingCommand = _sourceValid = _destinationValid = false; }
        if (_code == 0) return;
        // Minimum master-clock delays between the last access and the next pixel.
        // Copy timing follows the hardware measurements used by openMSX.
        // https://github.com/openMSX/openMSX/commit/592ce96
        int pixelDelay = _code switch { 6 => 32, 7 => 84, 8 or 11 => 72, 9 => 60,
            12 => 46, 13 => 60, 14 => 36, _ => 32 };
        int lineDelay = _code == 7 ? ((_majorY ? _tx : _ty) != previousMinor ? 36 : 0)
            : _cy == previousLine ? 0 : _code switch
        {
            8 => 58, 9 => 68, 11 => 64, 12 => 58, 13 => 68, 14 => 68, _ => 0
        };
        _commandCycles = pixelDelay + lineDelay;
        _commandCycles += CommandSpriteDelay;
    }

    private int PixelByteAddress(int x, int y)
    {
        x &= PixelWidth - 1;
        return Physical((y * (PixelWidth / PixelsPerByte) + x / PixelsPerByte) & 0x1FFFF);
    }

    // perf-reviewed 2026-12-18: Release, 1000 LMMM 8x8, best of 5: 45.31 -> 46.27 ms, 0 B.
    private void StepCommand()
    {
        // The machine has 128 KiB of base VRAM and no expansion VRAM.
        bool write = (_reg[45] & 0x20) == 0;
        int xDirection = (_reg[45] & 4) != 0 ? -1 : 1;
        int yDirection = (_reg[45] & 8) != 0 ? -1 : 1;
        int x = _dx + _cx * xDirection, y = _dy + _cy * yDirection;
        int sx = _sx + _cx * xDirection, sy = _sy + _cy * yDirection;
        if (_code == 4)
        {
            _status[7] = _reg[44] = (_reg[45] & 0x10) != 0 ? (byte)0xFF : (byte)ReadPixel(_sx, _sy);
            FinishCommand();
            return;
        }
        if (_code == 5)
        {
            if (write) WritePixel(_dx, _dy, _reg[44], _operation);
            FinishCommand();
            return;
        }
        if (_code == 6)
        {
            int pixel = (_reg[45] & 0x10) != 0 ? 0xFF : ReadPixel(_tx, _sy);
            bool equal = pixel == (_reg[44] & ((1 << PixelBits) - 1));
            if (equal != ((_reg[45] & 2) != 0))
            {
                _status[2] |= 0x10;
                _status[8] = (byte)_tx; _status[9] = (byte)(0xFC | ((_tx >> 8) & 1));
                FinishCommand();
            }
            else
            {
                _tx += xDirection;
                // Reaching the edge leaves BD unchanged (V9938 SRCH).
                if (_tx < 0 || _tx >= PixelWidth) FinishCommand();
            }
            return;
        }
        if (_code == 7)
        {
            if (write) WritePixel(_tx, _ty, _reg[44], _operation);
            // NX is the major-axis length in both orientations. Hardware checks
            // the top edge when Y advances and the horizontal edge after drawing.
            if (_majorY) _ty += yDirection;
            else _tx += xDirection;
            if ((_majorY && _ty < 0) || (!_majorY && (_cx >= _nx || (_tx & PixelWidth) != 0)))
            {
                FinishCommand();
                return;
            }
            if (_error < _ny)
            {
                _error += _nx;
                if (_majorY) _tx += xDirection; else _ty += yDirection;
                if (_ty < 0) { FinishCommand(); return; }
            }
            _error = (_error - _ny) & 1023;
            if (_majorY && (_cx >= _nx || (_tx & PixelWidth) != 0)) { FinishCommand(); return; }
            _cx++;
            return;
        }
        bool high = _code >= 12;
        int step = high ? PixelsPerByte : 1;
        if (high)
        {
            x &= -step; sx &= -step;
            if (_code == 14) { sx = x; sy = _sy + _cy * yDirection; }
            int color = _code is 13 or 14 ? ReadPixel(sx, sy) : 0;
            if (write && _code is 13 or 14)
            {
                for (int p = 0; p < step; p++) WritePixel(x + p, y, ReadPixel(sx + p, sy), 0);
            }
            else if (write)
            {
                _ = color;
                for (int p = 0; p < step; p++)
                    WritePixel(x + p, y, _reg[44] >> (8 - PixelBits * (p + 1)), 0);
            }
        }
        else if (_code == 10) _status[7] = _reg[44] = (_reg[45] & 0x10) != 0 ? (byte)0xFF : (byte)ReadPixel(sx, sy);
        else if (write) WritePixel(x, y, _code == 9 ? ReadPixel(sx, sy) : _reg[44], _operation);

        _cx += step;
        if (_cx >= _nx)
        {
            _cx = 0;
            _cy++;
        }
        if (_cy >= _ny)
        {
            if (_code == 10) { _ready = true; _status[2] |= 0x80; }
            else FinishCommand();
            return;
        }
        if (_code is 10 or 11 or 15)
        {
            _ready = true;
            _status[2] |= 0x80;
        }
    }
}
