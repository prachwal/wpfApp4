namespace WpfApp4.Emu.Devices.V9938;

public sealed partial class V9938
{
    private int _code, _operation, _sx, _sy, _dx, _dy, _nx, _ny, _cx, _cy, _tx, _ty, _error, _commandCycles;
    private bool _majorY, _ready;

    private V9938CommandState CaptureCommand() => new(_code, _operation, _sx, _sy, _dx, _dy,
        _nx, _ny, _cx, _cy, _tx, _ty, _error, _majorY, _ready, _commandCycles);

    private static void ValidateCommand(V9938CommandState state)
    {
        if (state.Code is < 0 or > 15 || state.Operation is < 0 or > 15 || state.CycleRemainder is < 0 or > 7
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
            if (_nx == 0) _nx = PixelWidth;
            if (_ny == 0) _ny = 1024;
        }
        if (code == 14) _nx = (_reg[45] & 4) != 0 ? _dx + 1 : PixelWidth - _dx;
        if (code == 6) _status[2] &= 0xEF;
        _majorY = (_reg[45] & 1) != 0;
        _tx = code == 6 ? _sx : _dx; _ty = _dy;
        _error = _nx / 2;
        _status[2] |= 1;
    }

    private int ReadPixel(int x, int y)
    {
        x &= PixelWidth - 1;
        int bits = PixelBits, perByte = 8 / bits;
        int address = ((y * (PixelWidth / perByte)) + x / perByte) & 0x1FFFF;
        return (Fetch(address) >> (8 - bits * (1 + x % perByte))) & ((1 << bits) - 1);
    }

    private void WritePixel(int x, int y, int color, int operation)
    {
        x &= PixelWidth - 1;
        int bits = PixelBits, perByte = 8 / bits, mask = (1 << bits) - 1;
        int address = Physical((y * (PixelWidth / perByte) + x / perByte) & 0x1FFFF);
        int shift = 8 - bits * (1 + x % perByte);
        color &= mask;
        if ((operation & 8) != 0 && color == 0) return;
        int old = (Vram[address] >> shift) & mask;
        int result = (operation & 7) switch
        {
            1 => old & color, 2 => old | color, 3 => old ^ color, 4 => ~color, _ => color
        };
        Vram[address] = (byte)((Vram[address] & ~(mask << shift)) | ((result & mask) << shift));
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

    public void AdvanceCommand(long cycles)
    {
        if (_code == 0 || _ready) return;
        long steps = (cycles + _commandCycles) / 8;
        _commandCycles = (int)((cycles + _commandCycles) % 8);
        while (steps-- > 0 && _code != 0 && !_ready) StepCommand();
    }

    private void StepCommand()
    {
        int xDirection = (_reg[45] & 4) != 0 ? -1 : 1;
        int yDirection = (_reg[45] & 8) != 0 ? -1 : 1;
        int x = _dx + _cx * xDirection, y = _dy + _cy * yDirection;
        int sx = _sx + _cx * xDirection, sy = _sy + _cy * yDirection;
        if (_code == 4)
        {
            _status[7] = _reg[44] = (byte)ReadPixel(_sx, _sy);
            FinishCommand();
            return;
        }
        if (_code == 5)
        {
            WritePixel(_dx, _dy, _reg[44], _operation);
            FinishCommand();
            return;
        }
        if (_code == 6)
        {
            bool equal = ReadPixel(_tx, _sy) == (_reg[44] & ((1 << PixelBits) - 1));
            if (equal != ((_reg[45] & 2) != 0))
            {
                _status[2] |= 0x10;
                _status[8] = (byte)_tx; _status[9] = (byte)(0xFC | ((_tx >> 8) & 1));
                FinishCommand();
            }
            else
            {
                _tx += xDirection;
                if (_tx < 0 || _tx >= PixelWidth) { _status[2] &= 0xEF; FinishCommand(); }
            }
            return;
        }
        if (_code == 7)
        {
            WritePixel(_tx, _ty, _reg[44], _operation);
            if (_cx++ >= _nx) { FinishCommand(); return; }
            if (_majorY) _ty += yDirection; else _tx += xDirection;
            _error -= _ny;
            if (_error < 0)
            {
                _error += _nx;
                if (_majorY) _tx += xDirection; else _ty += yDirection;
            }
            return;
        }
        bool high = _code >= 12;
        int step = high ? PixelsPerByte : 1;
        if (high)
        {
            x &= -step; sx &= -step;
            if (_code == 14) { sx = x; sy = _sy + _cy * yDirection; }
            int color = _code is 13 or 14 ? ReadPixel(sx, sy) : 0;
            if (_code is 13 or 14)
            {
                for (int p = 0; p < step; p++) WritePixel(x + p, y, ReadPixel(sx + p, sy), 0);
            }
            else
            {
                _ = color;
                for (int p = 0; p < step; p++)
                    WritePixel(x + p, y, _reg[44] >> (8 - PixelBits * (p + 1)), 0);
            }
        }
        else if (_code == 10) _status[7] = _reg[44] = (byte)ReadPixel(sx, sy);
        else WritePixel(x, y, _code == 9 ? ReadPixel(sx, sy) : _reg[44], _operation);

        _cx += step;
        if (_cx >= _nx || _dx + _cx * xDirection < 0 || _dx + _cx * xDirection >= PixelWidth)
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
