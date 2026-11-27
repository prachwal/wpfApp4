using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Crtc;

public sealed class Crtc6545 : IMemoryMapped, IPortMapped
{
    private readonly byte[] _registers = new byte[18];
    private readonly int _charClockDivider;
    private uint _selectedRegister;
    private long _cpuCycles;
    private int _column, _row, _raster, _verticalAdjust;
    private bool _inVerticalAdjust, _interlaceField;
    private bool _syncConfigured, _hasAdvanced;
    private ushort _lightpenAddress, _lastCharacterAddress;
    private bool _lightpenFlag, _hasCharacterAddress;
    private long _frame;

    public Crtc6545(int charClockDivider = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(charClockDivider);
        _charClockDivider = charClockDivider;
    }

    public string Name => "CRTC 6545";
    /// <summary>Kopia 18 rejestrów (tylko odczyt, np. do migawki).</summary>
    public byte[] RegisterValues => (byte[])_registers.Clone();
    public byte SelectedRegister => (byte)_selectedRegister;
    public int RasterLine => _raster;
    public int CharColumn => _column;
    public int CharRow => _row;
    public long FrameCount => _frame;
    public ushort StartAddress => (ushort)(((_registers[12] << 8) | _registers[13]) & 0x3FFF);

    /// <summary>
    /// Liczba wyświetlanych kolumn (R1). Uwaga: KERNAL 8032 zostawia tu 40 mimo 80 kolumn - szerokość obrazu
    /// wynika z modelu (jak <c>petres.rom_video</c> w VICE), a R1 jest tylko stanem rejestru.
    /// </summary>
    public int DisplayedColumns => _registers[1];

    /// <summary>Liczba wyświetlanych wierszy tekstu (R6); 0, gdy KERNAL jeszcze nie zaprogramował CRTC.</summary>
    public int DisplayedRows => _registers[6];

    /// <summary>Wysokość komórki znaku w liniach rastra (R9 + 1).</summary>
    public int RasterLinesPerRow => _registers[9] + 1;
    public ushort CursorAddress => (ushort)(((_registers[14] << 8) | _registers[15]) & 0x3FFF);
    public ushort DisplayAddress => (ushort)((StartAddress + _row * _registers[1] + _column) & 0x3FFF);
    public bool HSync => (_syncConfigured || _hasAdvanced) && PulseActive(_column, _registers[2], (_registers[3] & 0x0F) is 0 ? 16 : _registers[3] & 0x0F, _registers[0] + 1);
    public bool VSync => (_syncConfigured || _hasAdvanced) && GetVerticalRetraceElapsedCharacterClocks() >= 0;
    public bool VerticalRetraceStatus
    {
        get
        {
            var elapsed = GetVerticalRetraceElapsedCharacterClocks();
            return (_syncConfigured || _hasAdvanced) && elapsed >= 0 && elapsed < (long)VerticalSyncWidth * (_registers[0] + 1) - 5;
        }
    }
    public bool VerticalBlanking => _row >= _registers[6] || _inVerticalAdjust;
    public bool DisplayEnable
    {
        get
        {
            var skew = (_registers[8] & 0x10) != 0 ? 1 : 0;
            return _column >= skew && _column - skew < _registers[1]
                && _row < _registers[6] && !_inVerticalAdjust;
        }
    }
    public bool CursorEnable => CursorVisible;
    public bool CursorVisible
    {
        get
        {
            if (!DisplayEnable) return false;
            var cursorStart = _registers[10] & 0x1F;
            var cursorEnd = _registers[11] & 0x1F;
            if ((_registers[8] & 0x03) == 0x03)
            {
                var fieldParity = _interlaceField ? 1 : 0;
                if ((cursorStart & 1) != fieldParity || (cursorEnd & 1) != fieldParity) return false;
            }
            var inCursorRaster = cursorStart <= cursorEnd
                ? _raster >= cursorStart && _raster <= cursorEnd
                : _raster >= cursorStart || _raster <= cursorEnd;
            var cursorAddress = (_registers[8] & 0x20) != 0 ? _lastCharacterAddress : DisplayAddress;
            if (cursorAddress != CursorAddress || !inCursorRaster || ((_registers[8] & 0x20) != 0 && !_hasCharacterAddress)) return false;
            return ((_registers[10] >> 5) & 3) switch
            {
                0 => true,
                1 => false,
                2 => (_frame & 15) < 8,
                _ => (_frame & 31) < 16
            };
        }
    }

    private int VerticalSyncWidth => ((_registers[3] >> 4) & 0x0F) is 0 ? 16 : (_registers[3] >> 4) & 0x0F;

    private long GetVerticalRetraceElapsedCharacterClocks()
    {
        var syncRow = _registers[7] & 0x7F;
        if (_row < syncRow) return -1;
        var characterHeight = _registers[9] + 1;
        var scanline = _inVerticalAdjust
            ? (long)(_row - syncRow + 1) * characterHeight + _verticalAdjust
            : (long)(_row - syncRow) * characterHeight + _raster;
        var horizontalTotal = _registers[0] + 1;
        var elapsed = scanline * horizontalTotal + _column;
        if ((_registers[8] & 0x01) != 0 && _interlaceField) elapsed -= horizontalTotal / 2;
        var syncDuration = (long)VerticalSyncWidth * horizontalTotal;
        return elapsed < 0 || elapsed >= syncDuration ? -1 : elapsed;
    }

    public void LightpenStrobe()
    {
        _lightpenAddress = _hasCharacterAddress ? _lastCharacterAddress : DisplayAddress;
        _lightpenFlag = true;
    }

    public byte Read(uint offset) => offset switch
    {
        0 => (byte)((VerticalRetraceStatus ? 0x20 : 0) | (_lightpenFlag ? 0x40 : 0)),
        1 => ReadRegister((int)_selectedRegister),
        _ => 0xFF
    };

    public void Write(uint offset, byte value)
    {
        if (offset == 0) _selectedRegister = (uint)(value & 0x1F);
        else if (offset == 1 && _selectedRegister < 18) WriteRegister((int)_selectedRegister, value);
    }

    public byte In(ushort port) => port switch { 0 => Read(0), 1 => Read(1), _ => 0xFF };
    public void Out(ushort port, byte value) { if (port < 2) Write(port, value); }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        var clocks = cycles / _charClockDivider;
        var remainder = cycles % _charClockDivider + _cpuCycles;
        if (remainder >= _charClockDivider)
        {
            clocks++;
            remainder -= _charClockDivider;
        }
        _cpuCycles = remainder;
        if (clocks > 0) _hasAdvanced = true;
        SkipWholeFramePairs(ref clocks);
        for (long i = 0; i < clocks; i++) AdvanceCharClock();
    }

    private void SkipWholeFramePairs(ref long clocks)
    {
        var interlaceMode = _registers[8] & 0x03;
        var interlaceVideo = interlaceMode == 0x03;
        var firstFieldRasterLines = interlaceVideo ? _registers[9] / 2 + 1 : _registers[9] + 1;
        var secondFieldRasterLines = interlaceVideo ? Math.Max(1, (_registers[9] + 1) / 2) : firstFieldRasterLines;
        var horizontalTotal = _registers[0] + 1;
        var firstFrameClocks = ((long)(_registers[4] + 1) * firstFieldRasterLines + _registers[5]) * horizontalTotal;
        var secondFrameClocks = ((long)(_registers[4] + 1) * secondFieldRasterLines + _registers[5]) * horizontalTotal;
        var framePairClocks = firstFrameClocks + secondFrameClocks;
        if (clocks < framePairClocks) return;

        while (clocks > framePairClocks && !IsFrameStart(interlaceVideo))
        {
            AdvanceCharClock();
            clocks--;
        }
        if (!IsFrameStart(interlaceVideo)) return;

        var framePairs = clocks / framePairClocks;
        if (framePairs == 0) return;

        var skippedFrames = framePairs * 2;
        _frame = unchecked(_frame + skippedFrames);
        if ((interlaceMode & 0x01) != 0 && (skippedFrames & 1) != 0) _interlaceField = !_interlaceField;
        _lastCharacterAddress = (ushort)((StartAddress + _registers[4] * _registers[1] + _registers[0]) & 0x3FFF);
        _hasCharacterAddress = true;
        clocks -= framePairs * framePairClocks;
    }

    private bool IsFrameStart(bool interlaceVideo) =>
        _column == 0 && _row == 0 && !_inVerticalAdjust && _raster == (interlaceVideo && _interlaceField ? 1 : 0);

    public void Reset()
    {
        Array.Clear(_registers);
        _selectedRegister = 0;
        _cpuCycles = 0;
        _column = _row = _raster = _verticalAdjust = 0;
        _inVerticalAdjust = _interlaceField = false;
        _syncConfigured = _hasAdvanced = false;
        _lightpenAddress = _lastCharacterAddress = 0;
        _lightpenFlag = _hasCharacterAddress = false;
        _frame = 0;
    }

    private byte ReadRegister(int register)
    {
        if ((uint)register >= (uint)_registers.Length) return 0xFF;
        if (register is <= 13) return 0;
        if (register is 16 or 17)
        {
            _lightpenFlag = false;
            return register == 16 ? (byte)(_lightpenAddress >> 8 & 0x3F) : (byte)_lightpenAddress;
        }
        return (byte)(_registers[register] & (register is 12 or 14 ? 0x3F : 0xFF));
    }

    private void WriteRegister(int register, byte value)
    {
        if (register is 16 or 17) return;
        if (register == 3) _syncConfigured = true;
        _registers[register] = register is 4 or 6 or 7
            ? (byte)(value & 0x7F)
            : register is 12 or 14 ? (byte)(value & 0x3F)
            : register is 5 or 9 or 11 ? (byte)(value & 0x1F)
            : register == 10 ? (byte)(value & 0x7F)
            : register == 8 ? (byte)(value & 0x3F)
            : value;
    }

    private void AdvanceCharClock()
    {
        _lastCharacterAddress = DisplayAddress;
        _hasCharacterAddress = true;
        if (_column < _registers[0]) { _column++; return; }
        _column = 0;
        if (_inVerticalAdjust)
        {
            if (_verticalAdjust + 1 < _registers[5]) { _verticalAdjust++; return; }
            StartNextFrame();
            return;
        }
        var interlaceMode = _registers[8] & 0x03;
        var interlaceVideo = interlaceMode == 0x03;
        var rasterStep = interlaceVideo ? 2 : 1;
        if (_raster + rasterStep <= _registers[9]) { _raster += rasterStep; return; }
        _raster = interlaceVideo && _interlaceField ? 1 : 0;
        if (_row < _registers[4]) { _row++; return; }
        if (_registers[5] > 0) { _inVerticalAdjust = true; _verticalAdjust = 0; return; }
        StartNextFrame();
    }

    private void StartNextFrame()
    {
        _interlaceField = (_registers[8] & 0x01) != 0 && !_interlaceField;
        _row = _verticalAdjust = 0;
        _raster = (_registers[8] & 0x03) == 0x03 && _interlaceField ? 1 : 0;
        _inVerticalAdjust = false;
        _frame++;
    }

    private static bool PulseActive(int position, int start, int width, int total)
    {
        if (width == 0) return false;
        start %= total;
        return (position - start + total) % total < width;
    }
}
