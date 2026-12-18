namespace WpfApp4.Emu.Devices.V9938;

public sealed record V9938State(byte[] Vram, byte[] Registers, byte[] Status, ushort[] Palette,
    int Address, byte Latch, bool ControlPending, bool PalettePending, byte PaletteLatch, byte ReadAhead,
    V9938CommandState Command, int Scanline, int BlinkFrames = 0, bool BlinkOn = false,
    V9938VramTimingState? VramTiming = null);

public sealed record V9938CommandState(int Code, int Operation, int Sx, int Sy, int Dx, int Dy,
    int Nx, int Ny, int X, int Y, int Tx, int Ty, int Error, bool MajorY, bool Ready, int CycleRemainder);

/// <summary>Yamaha V9938 with 128 KiB VRAM. Register and command definitions follow the V9938 data book.</summary>
public sealed partial class V9938
{
    public const int FrameWidth = 560, FrameHeight = 240, FrameSize = FrameWidth * FrameHeight;
    private readonly byte[] _reg = new byte[47], _status = new byte[10];
    private readonly ushort[] _palette = new ushort[16];
    private int _address, _scanline, _blinkFrames;
    private bool _blinkOn;
    private byte _latch, _paletteLatch, _readAhead;
    private bool _controlPending, _palettePending;
    public byte[] Vram { get; } = new byte[0x20000];
    public ReadOnlySpan<byte> Registers => _reg;
    public bool IntPending => ((_status[0] & 0x80) != 0 && (_reg[1] & 0x20) != 0)
        || ((_status[1] & 1) != 0 && (_reg[0] & 0x10) != 0);
    public int Mode => ((_reg[1] >> 4) & 1) | ((_reg[1] >> 2) & 2) | ((_reg[0] << 1) & 4)
        | ((_reg[0] << 1) & 8) | ((_reg[0] << 1) & 16);
    public int ScreenHeight => (_reg[9] & 0x80) != 0 ? 212 : 192;
    public byte ReadDisplayByte(int address) => Fetch(address);

    public V9938() => Reset();

    public void Reset()
    {
        Array.Clear(Vram);
        Array.Clear(_reg);
        Array.Clear(_status);
        ReadOnlySpan<ushort> defaults = [0x000, 0x000, 0x161, 0x373, 0x117, 0x237, 0x511, 0x267,
            0x711, 0x733, 0x661, 0x664, 0x141, 0x526, 0x555, 0x777];
        defaults.CopyTo(_palette);
        _status[1] = 0;
        _status[2] = 0x0C;
        _address = _scanline = 0;
        _latch = _paletteLatch = _readAhead = 0;
        _controlPending = _palettePending = false;
        _blinkFrames = 0;
        _blinkOn = false;
        ResetCommand();
        ResetVramTiming();
    }

    public V9938State CaptureState() => new((byte[])Vram.Clone(), (byte[])_reg.Clone(), (byte[])_status.Clone(),
        (ushort[])_palette.Clone(), _address, _latch, _controlPending, _palettePending, _paletteLatch,
        _readAhead, CaptureCommand(), _scanline, _blinkFrames, _blinkOn, CaptureVramTiming());

    public void RestoreState(V9938State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Vram.Length != Vram.Length || state.Registers.Length != _reg.Length || state.Status.Length != _status.Length
            || state.Palette.Length != 16 || state.Address is < 0 or > 0x1FFFF || state.Scanline is < 0 or > 313
            || state.BlinkFrames is < 0 or > 150)
            throw new InvalidDataException("Invalid V9938 state.");
        ValidateCommand(state.Command);
        state.Vram.CopyTo(Vram, 0);
        state.Registers.CopyTo(_reg, 0);
        state.Status.CopyTo(_status, 0);
        state.Palette.CopyTo(_palette, 0);
        _address = state.Address;
        _latch = state.Latch;
        _controlPending = state.ControlPending;
        _palettePending = state.PalettePending;
        _paletteLatch = state.PaletteLatch;
        _readAhead = state.ReadAhead;
        _scanline = state.Scanline;
        _blinkFrames = state.BlinkFrames;
        _blinkOn = state.BlinkOn;
        RestoreCommand(state.Command);
        RestoreVramTiming(state.VramTiming);
    }

    // Graphics 6 and 7 interleave the two 64 KiB banks on the low address bit.
    private int Physical(int address) => Mode is 20 or 28
        ? ((address >> 1) & 0xFFFF) | ((address & 1) << 16) : address & 0x1FFFF;

    private void IncrementAddress()
    {
        // Legacy MSX1 modes wrap within the selected 16 KiB page.
        int next = _address + 1;
        _address = (Mode & 0x18) != 0 ? next & 0x1FFFF : (_address & 0x1C000) | (next & 0x3FFF);
        _reg[14] = (byte)(_address >> 14);
    }

    public byte Read(int port)
    {
        _controlPending = false;
        if ((port & 3) == 0)
        {
            byte value = _readAhead;
            RequestCpuVram(1);
            return value;
        }
        if ((port & 3) != 1) return 0xFF;
        int index = _reg[15] & 15;
        if (index >= _status.Length) return 0xFF;
        byte result = index == 2 ? (byte)(_status[2] | (_scanline >= ScreenHeight ? 0x40 : 0)) : _status[index];
        if (index == 0) _status[0] &= 0x1F;
        if (index == 1) _status[1] &= 0xFE;
        if (index == 7) ConsumeCommandRead();
        return result;
    }

    public void Write(int port, byte value)
    {
        switch (port & 3)
        {
            case 0:
                _controlPending = false;
                RequestCpuVram(2, value);
                _readAhead = value;
                break;
            case 1:
                if (!_controlPending) { _latch = value; _controlPending = true; break; }
                _controlPending = false;
                if ((value & 0x80) != 0) WriteRegister(value & 0x3F, _latch);
                else
                {
                    _address = ((_reg[14] & 7) << 14) | ((value & 0x3F) << 8) | _latch;
                    if ((value & 0x40) == 0)
                        RequestCpuVram(1);
                }
                break;
            case 2:
                if (!_palettePending) { _paletteLatch = value; _palettePending = true; }
                else
                {
                    int index = _reg[16] & 15;
                    _palette[index] = (ushort)(((_paletteLatch & 0x70) << 4) | ((value & 7) << 4) | (_paletteLatch & 7));
                    _reg[16] = (byte)((index + 1) & 15);
                    _palettePending = false;
                }
                break;
            case 3:
                int target = _reg[17] & 0x3F;
                if (target != 17) WriteRegister(target, value);
                if ((_reg[17] & 0x80) == 0) _reg[17] = (byte)((target + 1) & 0x3F);
                break;
        }
    }

    private void WriteRegister(int index, byte value)
    {
        if (index >= _reg.Length) return;
        _reg[index] = value;
        if (index == 14) _address = ((_reg[14] & 7) << 14) | (_address & 0x3FFF);
        if (index == 44) SupplyCommandData(value);
        if (index == 46) StartCommand(value);
    }

    public void Scanline(int line)
    {
        _scanline = line;
        if (line == 0)
        {
            _status[2] ^= 2;
            int on = (_reg[13] >> 4) * 10, off = (_reg[13] & 15) * 10;
            if (on != 0 && off != 0)
            {
                if (++_blinkFrames >= (_blinkOn ? on : off)) { _blinkOn = !_blinkOn; _blinkFrames = 0; }
            }
            else { _blinkOn = on != 0; _blinkFrames = 0; }
        }
        if (line == ScreenHeight) _status[0] |= 0x80;
        if (line < ScreenHeight && ((line + _reg[23]) & 255) == _reg[19]) _status[1] |= 1;
    }

    public void Advance(long cycles) => AdvanceVram(cycles);
}
