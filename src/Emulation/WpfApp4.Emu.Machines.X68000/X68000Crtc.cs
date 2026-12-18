using WpfApp4.Emu.Abstractions.Chips;

namespace WpfApp4.Emu.Machines.X68000;

public sealed record X68000CrtcState(long HorizontalPhase, int Line, ushort Operation);

/// <summary>CRTC timing and text raster transfers, clocked from the CPU's elapsed cycles.</summary>
public sealed class X68000Crtc
{
    private readonly ushort[] _registers;
    private readonly byte[] _tvram;
    private readonly Mfp68901 _mfp;
    private readonly int _cpuHz;
    private long _phase;
    private int _line;
    private ushort _operation;
    private long _lineLength;
    private long _displayBegin;
    private long _displayEnd;
    private long _pinSample;
    private long _pixelHz;
    private long _nextEvent;
    private int _lines;
    private int _verticalBegin;
    private int _verticalEnd;
    private int _rasterLine;

    public X68000Crtc(ushort[] registers, byte[] tvram, Mfp68901 mfp, int cpuHz)
    {
        _registers = registers;
        _tvram = tvram;
        _mfp = mfp;
        _cpuHz = cpuHz;
        Configure();
    }

    public ushort Operation { get => _operation; set => _operation = (ushort)(value & ~2); }

    public void Configure()
    {
        int mode = _registers[20] & 31;
        int divisorTwice = mode switch { 0 => 16, 0x16 => 4, 0x10 => 12, 0x11 or 0x15 => 6, 0x19 => 3, _ => 8 };
        _pixelHz = ((mode & 16) != 0 ? 69_551_990L : 38_863_630L) * 2 / divisorTwice;
        bool interlace = (_registers[20] & 0x08) != 0 ||
            ((_registers[20] & 0x0C) == 4 && (mode & 16) == 0);
        int multiplier = interlace ? 2 : 1;
        _lineLength = Math.Max(1, ((_registers[0] & 0xFF) + 1) * 8) * (long)_cpuHz;
        _displayBegin = Math.Min(_lineLength, ((_registers[2] & 0xFF) * 8L + 1) * _cpuHz);
        _displayEnd = Math.Min(_lineLength, (_registers[3] & 0xFF) * 8L * _cpuHz);
        _pinSample = Math.Min(_lineLength, 2L * _cpuHz);
        _lines = Math.Max(1, ((_registers[4] & 0x3FF) + 1) * multiplier);
        _verticalBegin = ((_registers[6] & 0x3FF) + 1) * multiplier;
        // MAME's VINAS timing uses the final display line plus one, or plus
        // two during graphics double scan. Interlaced raster numbers span two lines.
        bool doubleScan = (mode & 0x1E) == 0x10;
        _verticalEnd = (_registers[7] & 0x3FF) * multiplier + (doubleScan ? 2 : 1);
        _rasterLine = (_registers[9] & 0x3FF) * multiplier;
        if (_phase >= _lineLength) _phase = 0;
        if (_line >= _lines) _line = 0;
        FindNextEvent();
        UpdatePins();
    }

    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        if (cycles <= _cpuHz)
        {
            AdvanceUnits(cycles * _pixelHz);
            return;
        }
        long frameLength = _lineLength * _lines;
        // Long advances can exceed a 64-bit pixel-clock product.
        UInt128 units = (UInt128)(ulong)cycles * (ulong)_pixelHz;
        long wholeFrames = (long)(units / (ulong)frameLength);
        long remaining = (long)(units % (ulong)frameLength);
        if (wholeFrames > 0)
        {
            AdvanceUnits(frameLength);
            long skipped = wholeFrames - 1;
            if (skipped > 0 && _verticalBegin < _verticalEnd && _verticalBegin < _lines)
            {
                _mfp.ClockTimerAEvent(true, skipped);
                _mfp.ClockTimerAEvent(false, skipped);
            }
        }
        AdvanceUnits(remaining);
    }

    private void AdvanceUnits(long remaining)
    {
        while (remaining >= _nextEvent - _phase)
        {
            remaining -= _nextEvent - _phase;
            _phase = _nextEvent;
            if (_phase == _lineLength)
            {
                _phase = 0;
                _line = (_line + 1) % _lines;
            }
            else if ((_phase == _displayBegin || _phase == _displayEnd) && (_operation & 8) != 0)
            {
                CopyRaster();
            }
            UpdatePins();
            FindNextEvent();
        }
        _phase += remaining;
    }

    private void FindNextEvent()
    {
        _nextEvent = _lineLength;
        if (_pinSample > _phase) _nextEvent = Math.Min(_nextEvent, _pinSample);
        if (_displayBegin > _phase) _nextEvent = Math.Min(_nextEvent, _displayBegin);
        if (_displayEnd > _phase) _nextEvent = Math.Min(_nextEvent, _displayEnd);
    }

    private void UpdatePins()
    {
        // MAME wires inverted display blanking to GPIP4/7 and the raster pulse to GPIP6.
        bool horizontalDisplay = _phase >= _displayBegin && _phase < _displayEnd;
        bool verticalDisplay = _line >= _verticalBegin && _line < _verticalEnd;
        // V-DISP remains asserted from horizontal position 2 until the next vertical boundary.
        if (_phase < _pinSample) verticalDisplay = _line > _verticalBegin && _line <= _verticalEnd;
        bool raster = horizontalDisplay && _line == _rasterLine;
        byte pins = (byte)(_mfp.GpipInput & ~0xD0);
        if (!verticalDisplay) pins |= 0x10;
        if (!raster) pins |= 0x40;
        if (!horizontalDisplay) pins |= 0x80;
        if (pins != _mfp.GpipInput)
        {
            if (((pins ^ _mfp.GpipInput) & 0x10) != 0) _mfp.ClockTimerAEvent((pins & 0x10) != 0);
            _mfp.GpipInput = pins;
        }
    }

    private void CopyRaster()
    {
        int source = (_registers[22] >> 8) * 512;
        int destination = (_registers[22] & 255) * 512;
        for (int plane = 0; plane < 4; plane++)
        {
            if ((_registers[21] & (1 << plane)) == 0) continue;
            int offset = plane * 0x20000;
            _tvram.AsSpan(offset + source, 512).CopyTo(_tvram.AsSpan(offset + destination, 512));
        }
    }

    public void Reset() { _phase = 0; _line = 0; _operation = 0; Configure(); }
    public X68000CrtcState Capture() => new(_phase, _line, _operation);
    public void Restore(X68000CrtcState state)
    {
        if (state.HorizontalPhase < 0 || state.HorizontalPhase >= _lineLength || state.Line < 0 || state.Line >= _lines)
            throw new ArgumentException("Invalid CRTC phase.", nameof(state));
        _phase = state.HorizontalPhase; _line = state.Line; _operation = state.Operation;
        FindNextEvent();
    }

    public void WriteTextByte(int offset, byte value)
    {
        byte mask = (_registers[21] & 0x200) == 0 ? (byte)0xFF :
            (byte)~((offset & 1) == 0 ? _registers[23] >> 8 : _registers[23]);
        if ((_registers[21] & 0x100) == 0) Write(offset);
        else
        {
            int planes = (_registers[21] >> 4) & 15;
            for (int plane = 0; plane < 4; plane++)
                if ((planes & (1 << plane)) != 0) Write((offset & 0x1FFFF) + plane * 0x20000);
        }
        void Write(int target) => _tvram[target] = (byte)((_tvram[target] & ~mask) | (value & mask));
    }
}
