using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Atari800.Chips;

/// <summary>Kontroler ANTIC listy wyświetlania, rastra, NMI i DMA Atari 400/800.</summary>
public sealed class AtariAntic : IMemoryMapped
{
    public const int CyclesPerLine = 114;
    private const int OutputStartLine = 32;
    public const int Width = AtariGtia.Width;
    public const int Height = AtariGtia.Height;
    private static readonly byte[] ModeToDmaFetchRate = [0, 0, 3, 3, 3, 3, 2, 2, 1, 1, 2, 2, 2, 3, 3, 3];
    private static readonly byte[,] DmaClockPatterns =
    {
        { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 },
        { 0x01, 0x02, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80 },
        { 0x11, 0x22, 0x44, 0x88, 0x11, 0x22, 0x44, 0x88 },
        { 0x55, 0xAA, 0x55, 0xAA, 0x55, 0xAA, 0x55, 0xAA }
    };
    private static readonly byte[] ModeHeights = [1, 1, 8, 10, 8, 16, 8, 16, 8, 4, 4, 2, 1, 2, 1, 1];
    private static readonly byte[] ModeWidths = [0, 0, 40, 40, 40, 40, 20, 20, 10, 10, 20, 20, 20, 40, 40, 40];
    private readonly Func<ushort, byte> _readMemory;
    private readonly Func<byte> _readFloatingBus;
    private readonly AtariGtia _gtia;
    private readonly byte[] _registers = new byte[16];
    private readonly byte[] _pixels = new byte[Width + 64];
    private readonly byte[] _scrolledPixels = new byte[Width];
    private readonly byte[] _lineBuffer = new byte[48];
    private readonly bool[] _textNameDmaEnabled = new bool[48];
    private readonly int[] _columnFetchCycles = new int[48];
    private readonly int[] _columnXs = new int[48];
    private readonly int[] _columnRepeats = new int[48];
    private readonly bool[] _cpuStolenCycles = new bool[CyclesPerLine];
    private readonly bool[] _refreshDmaCycles = new bool[CyclesPerLine];
    private readonly bool[] _playfieldDmaCycles = new bool[CyclesPerLine];
    private readonly bool[] _abnormalPlayfieldFetchCycles = new bool[CyclesPerLine];
    private readonly bool[] _playerMissileDmaCycles = new bool[CyclesPerLine];
    private readonly ushort[] _playerDmaAddresses = new ushort[4];
    private ushort _displayListAddress, _screenAddress;
    private ushort _pmDmaBaseAddress;
    private ushort _pendingDisplayListWord;
    private byte? _pendingDmaControl;
    private byte _instruction, _mode, _modeRowsLeft, _scanRow, _dmaControl, _nmiEnable, _nmiStatus, _pendingNmiStatus;
    private byte? _pendingNmiEnable;
    private byte _characterBase, _pendingCharacterBase;
    private int _line, _cycle, _outputLine, _waitSyncLine, _waitSyncFirstCycleLine, _waitSyncFirstCycle, _dmaControlWriteDelay, _characterBaseWriteDelay, _nmiEnableWriteDelay;
    private int _lineDmaClockStart, _lineDmaClockStop;
    private int _lineBufferAddress, _lineBufferReadAddress;
    private bool _lineTextInvertState;
    private byte _mode8ShiftRegister;
    private byte _abnormalGraphicsOr;
    private byte _sharedDmaValue;
    private int _mode8ShiftBitsRemaining;
    private int _sharedDmaCycle;
    private bool _lineMode8DoubleShift, _mode8ShiftStarted;
    private byte _verticalScrollStartValue, _verticalScrollEndValue, _currentScanRow;
    private byte _abnormalDmaPattern, _dmaClockRate, _endingDmaPattern;
    private int _pmDmaRow;
    private int _lineByteCount, _lineUnitsPerByte, _lineMode, _lineScanRow, _linePlayfieldWidth, _lineStartFetchWidth, _lineStopFetchWidth, _lineHScroll;
    private byte _pendingDisplayListLow;
    private bool _displayListStopped, _waitingVbi, _extendedJump, _waitSync, _previousVerticalScroll, _modeLineFirstScanline, _scanlineStarted;
    private bool _playerDmaActive, _missileDmaActive, _singleLinePmDma, _pendingPlayfieldDraw, _pendingDrawScrolled, _pendingDrawHighResolutionText;
    private bool _lineModeFirstScanline, _lineCharacterMode;
    private bool _linePlayfieldStarted, _lineDmaClockStarted, _linePlayfieldDmaEnabled;
    private bool _pendingRefreshDma;
    private bool _fetchInstructionPending, _repeatInstructionPending, _fetchDisplayListWordPending, _fetchExtendedJumpPending, _renderScanlinePending;
    private bool _modeLineEndsVerticalScrollRegion;
    private bool _systemResetPending;
    private bool _gtiaVerticalBlankCollisionAnomaly;
    private long _frames;

    public AtariAntic(Func<ushort, byte> readMemory, AtariGtia gtia, bool pal = false, Func<byte>? readFloatingBus = null)
    {
        _readMemory = readMemory ?? throw new ArgumentNullException(nameof(readMemory));
        _readFloatingBus = readFloatingBus ?? (static () => 0xFF);
        _gtia = gtia ?? throw new ArgumentNullException(nameof(gtia));
        Pal = pal;
        Reset();
    }

    public string Name => "Atari ANTIC";
    public bool Pal { get; }
    public int TotalLines => Pal ? 312 : 262;
    public int RasterLine => _line;
    public int RasterCycle => _cycle;
    public int DisplayListAddress => _displayListAddress;
    public byte DmaClockPattern => _abnormalDmaPattern;
    public int LineBufferAddress => _lineBufferAddress;
    public int LineBufferReadAddress => _lineBufferReadAddress;
    public bool CpuStolenThisCycle
    {
        get
        {
            if (_cycle == 0 && !_scanlineStarted) StartScanline();
            var waitSyncStolen = _waitSync && (_line != _waitSyncFirstCycleLine || _cycle != _waitSyncFirstCycle);
            return _cpuStolenCycles[_cycle] || _refreshDmaCycles[_cycle] || _playfieldDmaCycles[_cycle] || _playerMissileDmaCycles[_cycle] || waitSyncStolen;
        }
    }
    public bool NmiAsserted => (_nmiStatus & 0x20) != 0 || (_nmiStatus & _nmiEnable & 0xC0) != 0;
    public long Frames => _frames;

    public void SignalSystemReset() => _systemResetPending = true;

    public void ResetForSystemButton()
    {
        _registers[0] = 0;
        _registers[0x0E] = 0;
        _dmaControl = 0;
        _pendingDmaControl = null;
        _dmaControlWriteDelay = 0;
        _nmiEnable = 0;
        _pendingNmiEnable = null;
        _nmiEnableWriteDelay = 0;
        _abnormalDmaPattern = 0;
        _dmaClockRate = 0;
        _endingDmaPattern = 0;
        Array.Clear(_playfieldDmaCycles);
        Array.Clear(_abnormalPlayfieldFetchCycles);
        _linePlayfieldDmaEnabled = false;
        _linePlayfieldStarted = false;
    }

    public byte Read(uint offset) => (byte)(offset & 0x0F) switch
    {
        0x0B => ReadVerticalCounter(),
        0x0E => 0xFF,
        0x0F => (byte)(_nmiStatus | 0x1F),
        _ => 0xFF
    };

    public void Write(uint offset, byte value)
    {
        var register = (int)(offset & 0x0F);
        var previousValue = _registers[register];
        _registers[register] = value;
        switch (register)
        {
            case 0x00:
                _pendingDmaControl = value;
                _dmaControlWriteDelay = 2;
                break;
            case 0x04:
                if (_scanlineStarted && previousValue != value && (_instruction & 0x10) != 0)
                    UpdatePlayfieldWidthForCurrentLine();
                break;
            case 0x02: _displayListAddress = (ushort)((_displayListAddress & 0xFF00) | value); break;
            case 0x03: _displayListAddress = (ushort)((_displayListAddress & 0x00FF) | value << 8); break;
            case 0x09:
                _pendingCharacterBase = value;
                _characterBaseWriteDelay = 2;
                break;
            case 0x0A:
                _waitSync = true;
                _waitSyncLine = (_cycle <= 103 ? _line : (_line + 1) % TotalLines);
                _waitSyncFirstCycleLine = _cycle == CyclesPerLine - 1 ? (_line + 1) % TotalLines : _line;
                _waitSyncFirstCycle = (_cycle + 1) % CyclesPerLine;
                break;
            case 0x0E:
                var newlyEnabled = (byte)(value & ~_nmiEnable & 0xC0);
                if (_cycle == 7 && newlyEnabled != 0)
                {
                    _nmiEnable &= value;
                    _pendingNmiEnable = value;
                    _nmiEnableWriteDelay = 2;
                }
                else
                {
                    _nmiEnable = value;
                    _pendingNmiEnable = null;
                    _nmiEnableWriteDelay = 0;
                }
                break;
            case 0x0F: _nmiStatus &= 0x1F; break;
        }
    }

    public void Advance(long cycles)
    {
        for (long index = 0; index < cycles; index++) Tick();
    }

    public void Tick()
    {
        if (_cycle == 0 && !_scanlineStarted) StartScanline();
        _gtia.SynchronizeCycle(_cycle);
        PrepareOverlappingDma(_cycle);
        if (_cycle == 0 && _missileDmaActive) FetchMissileDma();
        if (_cycle == 1) ProcessDisplayListInstruction();
        if (_cycle is >= 2 and <= 5 && _playerDmaActive) FetchPlayerDma(_cycle - 2);
        if (_cycle is 6 or 7) FetchDisplayListWordByte(_cycle - 6);
        if (_cycle == 8 && _renderScanlinePending)
        {
            RenderCurrentModeLine();
            _renderScanlinePending = false;
        }
        UpdatePlayfieldStartedForCurrentCycle();
        FetchPlayfieldData(_cycle);
        if (_cycle == 112)
        {
            if (_line is >= 8 and < 32 or >= 224 and < 248)
                _gtia.DrawCollisionLine(_line, _displayListStopped ? ReadOnlySpan<byte>.Empty : _pixels, _lineMode is 2 or 3 or 0x0F);
            else if (_gtiaVerticalBlankCollisionAnomaly && (_line >= 248 || _line < 8))
                _gtia.DrawCollisionLine(_line, _pixels, _lineMode is 2 or 3 or 0x0F, allowVerticalBlank: true);
            else
                DrawPendingPlayfieldLine();

            if (_line == 247)
                _gtiaVerticalBlankCollisionAnomaly = (_lineMode is 2 or 3 or 0x0F) && (_dmaControl & 0x03) != 0;
            else if (_line == 7)
                _gtiaVerticalBlankCollisionAnomaly = false;
        }
        if (_cycle == 7 && _pendingNmiStatus != 0)
        {
            if ((_pendingNmiStatus & 0x40) != 0) _nmiStatus &= 0x7F;
            if ((_pendingNmiStatus & 0x80) != 0) _nmiStatus &= 0xBF;
            _nmiStatus |= _pendingNmiStatus;
            _pendingNmiStatus = 0;
        }
        if (_cycle == 5 && _modeLineEndsVerticalScrollRegion && (_instruction & 0x80) != 0)
        {
            if (_currentScanRow == (_registers[5] & 0x0F)) _pendingNmiStatus |= 0x80;
            else _pendingNmiStatus &= 0x7F;
        }
        if (_cycle == 108) _verticalScrollEndValue = (byte)(_registers[5] & 0x0F);
        _cycle++;
        if (_pendingDmaControl.HasValue && --_dmaControlWriteDelay == 0)
        {
            var previousDmaControl = _dmaControl;
            var previousPlayfieldWidth = _dmaControl & 0x03;
            _dmaControl = _pendingDmaControl.Value;
            _pendingDmaControl = null;
            if (_scanlineStarted && previousPlayfieldWidth != (_dmaControl & 0x03))
                UpdatePlayfieldWidthForCurrentLine();
            if (_scanlineStarted && ((previousDmaControl ^ _dmaControl) & 0x1C) != 0)
                SchedulePlayerMissileDma();
        }
        if (_characterBaseWriteDelay > 0 && --_characterBaseWriteDelay == 0)
            _characterBase = _pendingCharacterBase;
        if (_pendingNmiEnable.HasValue && --_nmiEnableWriteDelay == 0)
        {
            _nmiEnable = _pendingNmiEnable.Value;
            _pendingNmiEnable = null;
        }
        ScheduleMemoryRefreshDma();
        if (_waitSync && _line == _waitSyncLine && _cycle == 105) _waitSync = false;
        if (_cycle == CyclesPerLine)
        {
            AdvanceDmaClockToNextScanline();
            _cycle = 0;
            _scanlineStarted = false;
            _line++;
            if (_line == TotalLines)
            {
                _line = 0;
                _outputLine = 0;
                _frames++;
                _displayListStopped = false;
            }
        }
    }

    public void Reset()
    {
        Array.Clear(_registers);
        Array.Clear(_pixels);
        Array.Clear(_scrolledPixels);
        _displayListAddress = 0;
        _screenAddress = 0;
        _instruction = 0;
        _mode = 0;
        _modeRowsLeft = 0;
        _scanRow = 0;
        _dmaControl = 0;
        _pendingDmaControl = null;
        _dmaControlWriteDelay = 0;
        _characterBase = 0;
        _pendingCharacterBase = 0;
        _characterBaseWriteDelay = 0;
        _nmiEnable = 0;
        _pendingNmiEnable = null;
        _nmiEnableWriteDelay = 0;
        _nmiStatus = 0;
        _pendingNmiStatus = 0;
        _systemResetPending = false;
        _gtiaVerticalBlankCollisionAnomaly = false;
        _line = 0;
        _cycle = 0;
        _lineDmaClockStart = 0;
        _lineDmaClockStop = 0;
        _lineBufferAddress = 0;
        _lineBufferReadAddress = 0;
        Array.Fill(_textNameDmaEnabled, true);
        _lineTextInvertState = false;
        _mode8ShiftRegister = 0;
        _abnormalGraphicsOr = 0;
        _sharedDmaValue = 0;
        _mode8ShiftBitsRemaining = 0;
        _sharedDmaCycle = -1;
        _lineMode8DoubleShift = false;
        _mode8ShiftStarted = false;
        _abnormalDmaPattern = 0;
        _dmaClockRate = 0;
        _endingDmaPattern = 0;
        _outputLine = 0;
        Array.Clear(_cpuStolenCycles);
        Array.Clear(_refreshDmaCycles);
        Array.Clear(_playfieldDmaCycles);
        Array.Clear(_abnormalPlayfieldFetchCycles);
        Array.Clear(_playerMissileDmaCycles);
        Array.Clear(_playerDmaAddresses);
        _displayListStopped = false;
        _waitingVbi = false;
        _extendedJump = false;
        _waitSync = false;
        _previousVerticalScroll = false;
        _modeLineFirstScanline = false;
        _waitSyncLine = 0;
        _waitSyncFirstCycleLine = 0;
        _waitSyncFirstCycle = 0;
        _verticalScrollEndValue = 0;
        _verticalScrollStartValue = 0;
        _currentScanRow = 0;
        _modeLineEndsVerticalScrollRegion = false;
        _frames = 0;
        _scanlineStarted = false;
        _pendingRefreshDma = false;
        _playerDmaActive = false;
        _missileDmaActive = false;
        _pendingPlayfieldDraw = false;
        _fetchInstructionPending = false;
        _repeatInstructionPending = false;
        _fetchDisplayListWordPending = false;
        _fetchExtendedJumpPending = false;
        _renderScanlinePending = false;
    }

    private void StartScanline()
    {
        _scanlineStarted = true;
        Array.Clear(_cpuStolenCycles);
        Array.Clear(_refreshDmaCycles);
        Array.Clear(_playfieldDmaCycles);
        Array.Clear(_abnormalPlayfieldFetchCycles);
        _lineByteCount = 0;
        _lineBufferAddress = 0;
        _lineBufferReadAddress = 0;
        _mode8ShiftRegister = 0;
        _mode8ShiftBitsRemaining = 0;
        _lineMode8DoubleShift = false;
        _mode8ShiftStarted = false;
        _pendingPlayfieldDraw = false;
        _linePlayfieldStarted = false;
        _pendingRefreshDma = false;
        _lineDmaClockStarted = false;
        _linePlayfieldDmaEnabled = false;
        _lineDmaClockStart = 0;
        _lineDmaClockStop = 0;
        _verticalScrollStartValue = (byte)(_registers[5] & 0x0F);
        _fetchInstructionPending = false;
        _repeatInstructionPending = false;
        _fetchDisplayListWordPending = false;
        _fetchExtendedJumpPending = false;
        _renderScanlinePending = false;
        _gtia.BeginLine(_outputLine);
        SchedulePlayerMissileDma();
        if (_line == 248)
        {
            _pendingNmiStatus = (byte)(0x40 | (_systemResetPending ? 0x20 : 0));
            _systemResetPending = false;
            _instruction &= 0xBF;
            _modeRowsLeft = 0;
            _scanRow = 0;
            _modeLineFirstScanline = false;
            if (_waitingVbi)
            {
                _waitingVbi = false;
                _displayListStopped = false;
            }
        }
        if (_line is < 8 or >= 248)
        {
            if (_line is >= 8 and < 200) DrawBlank();
            return;
        }

        if (_displayListStopped)
        {
            if (!_waitingVbi)
            {
                DrawBlank();
                return;
            }
            if (_modeRowsLeft == 0)
            {
                _mode = 1;
                StartModeLine();
            }
            _currentScanRow = _scanRow;
            ScheduleDliForCurrentScanline();
            _renderScanlinePending = true;
            return;
        }

        if (_modeRowsLeft == 0)
        {
            if ((_dmaControl & 0x20) != 0)
            {
                _fetchInstructionPending = true;
                MarkDmaCycle(1);
            }
            else _repeatInstructionPending = true;
        }
        else if (_extendedJump && _mode == 1)
        {
            _fetchExtendedJumpPending = true;
            _fetchDisplayListWordPending = true;
            MarkDmaCycle(6);
            MarkDmaCycle(7);
        }

        ScheduleCarriedDmaClockFetches();
        _currentScanRow = _scanRow;
        ScheduleDliForCurrentScanline();
        _renderScanlinePending = true;
    }

    private void ProcessDisplayListInstruction()
    {
        if (_fetchInstructionPending)
        {
            FetchInstruction();
            _fetchInstructionPending = false;
            _currentScanRow = _scanRow;
            ScheduleDliForCurrentScanline();
            _renderScanlinePending = true;
        }
        else if (_repeatInstructionPending)
        {
            RepeatInstruction();
            _repeatInstructionPending = false;
            _currentScanRow = _scanRow;
            ScheduleDliForCurrentScanline();
            _renderScanlinePending = true;
        }
    }

    private void FetchDisplayListWordByte(int byteIndex)
    {
        if (!_fetchDisplayListWordPending) return;
        var value = ReadDisplayListByte();
        if (byteIndex == 0)
        {
            _pendingDisplayListLow = value;
            return;
        }

        _pendingDisplayListWord = (ushort)(_pendingDisplayListLow | value << 8);
        if (_fetchExtendedJumpPending) _displayListAddress = _pendingDisplayListWord;
        else if ((_instruction & 0x0F) == 1)
        {
            _displayListAddress = _pendingDisplayListWord;
        }
        else _screenAddress = _pendingDisplayListWord;
        _fetchDisplayListWordPending = false;
        _fetchExtendedJumpPending = false;
    }

    private byte ReadVerticalCounter()
    {
        if (_line == TotalLines - 1 && _cycle >= 112) return 0;
        return (byte)((_line + (_cycle >= 111 ? 1 : 0)) >> 1);
    }

    private void RenderCurrentModeLine()
    {
        _currentScanRow = _scanRow;
        RenderModeLine();
        _modeLineFirstScanline = false;
        if (_modeRowsLeft > 0) _modeRowsLeft--;
        if (_modeRowsLeft == 0) _extendedJump = false;
        if (_modeRowsLeft > 0) _scanRow = (byte)((_scanRow + 1) & 0x0F);
        else _scanRow = 0;
    }

    private void SchedulePlayerMissileDma()
    {
        _playerDmaActive = false;
        _missileDmaActive = false;
        Array.Clear(_playerMissileDmaCycles);
        if (_line is < 8 or >= 248) return;
        var playerDma = (_dmaControl & 0x08) != 0;
        var missileDma = playerDma || (_dmaControl & 0x04) != 0;
        if (!playerDma && !missileDma) return;

        _singleLinePmDma = (_dmaControl & 0x10) != 0;
        _pmDmaBaseAddress = (ushort)((_registers[7] & (_singleLinePmDma ? 0xF8 : 0xFC)) << 8);
        _pmDmaRow = _singleLinePmDma ? _line : _line >> 1;
        _missileDmaActive = missileDma;
        _playerDmaActive = playerDma;
        if (missileDma) MarkPlayerMissileDmaCycle(0);
        if (!playerDma) return;
        for (var player = 0; player < 4; player++)
        {
            _playerDmaAddresses[player] = (ushort)(_pmDmaBaseAddress + (player * (_singleLinePmDma ? 0x100 : 0x80)) + _pmDmaRow + (_singleLinePmDma ? 0x400 : 0x200));
            MarkPlayerMissileDmaCycle(2 + player);
        }
    }

    private void FetchMissileDma()
    {
        var address = (ushort)(_pmDmaBaseAddress + (_singleLinePmDma ? 0x300 : 0x180) + _pmDmaRow);
        _gtia.SetMissileDmaLine(ReadSpecialDma(address), _line);
    }

    private void FetchPlayerDma(int player) => _gtia.SetPlayerDmaLine(player, ReadSpecialDma(_playerDmaAddresses[player]), _line);

    private byte ReadSpecialDma(ushort address) => _sharedDmaCycle == _cycle ? _sharedDmaValue : _readMemory(address);

    private void PrepareOverlappingDma(int cycle)
    {
        _sharedDmaCycle = -1;
        if (!_abnormalPlayfieldFetchCycles[cycle] || !_linePlayfieldStarted) return;

        ushort specialAddress = 0;
        var hasSpecialDma = true;
        if (cycle == 0 && _missileDmaActive)
            specialAddress = (ushort)(_pmDmaBaseAddress + (_singleLinePmDma ? 0x300 : 0x180) + _pmDmaRow);
        else if (cycle is >= 2 and <= 5 && _playerDmaActive)
            specialAddress = _playerDmaAddresses[cycle - 2];
        else if (cycle == 1 && _fetchInstructionPending)
            specialAddress = _displayListAddress;
        else if (cycle is 6 or 7 && _fetchDisplayListWordPending)
            specialAddress = _displayListAddress;
        else hasSpecialDma = false;

        var hasCharacterData = TryGetCharacterDataAddress(cycle, out var characterDataAddress);
        if (!hasSpecialDma && !hasCharacterData) return;

        var playfieldAddress = _screenAddress++;
        var address = playfieldAddress;
        if (hasSpecialDma) address &= specialAddress;
        if (hasCharacterData) address &= characterDataAddress;
        _sharedDmaValue = _readMemory(address);
        _sharedDmaCycle = cycle;
    }

    private bool TryGetCharacterDataAddress(int cycle, out ushort address)
    {
        address = 0;
        if (!_lineCharacterMode || !_linePlayfieldDmaEnabled) return false;

        for (var column = 0; column < _lineByteCount; column++)
        {
            if (cycle != _columnFetchCycles[column] + 3) continue;
            var bufferAddress = (_lineBufferReadAddress + (_abnormalPlayfieldFetchCycles[cycle] ? 1 : 0)) % 63;
            var character = bufferAddress < _lineBuffer.Length ? _lineBuffer[bufferAddress] : (byte)0xFF;
            var descender = (character & 0x7F) is >= 0x60 and <= 0x7F;
            if (_lineMode == 2 && !descender && _lineScanRow is 8 or 9) return false;
            address = GetCharacterDataAddress(character);
            return true;
        }

        return false;
    }

    private ushort GetCharacterDataAddress(byte character)
    {
        var glyphRow = _lineScanRow & 7;
        if (_lineMode is 2 or 3)
        {
            if ((_registers[1] & 0x04) != 0) glyphRow = 7 - glyphRow;
            var descender = (character & 0x7F) is >= 0x60 and <= 0x7F;
            var blank = _lineMode == 2 && !descender && _lineScanRow is 8 or 9;
            var filler = _lineMode == 3 && (descender ? _lineScanRow < 2 : _lineScanRow is 8 or 9);
            var glyphCharacter = filler ? 0 : character & 0x7F;
            if (blank) return 0;
            return (ushort)(((_characterBase & 0xFC) << 8) + (glyphCharacter << 3) + glyphRow);
        }

        var doubled = _lineMode is 5 or 7;
        glyphRow = doubled ? _lineScanRow / 2 : _lineScanRow & 7;
        if ((_registers[1] & 0x04) != 0) glyphRow = 7 - glyphRow;
        var chbase = _lineMode is 4 or 5 ? _characterBase & 0xFC : _characterBase & 0xFE;
        var glyph = character & (_lineMode is 4 or 5 ? 0x7F : 0x3F);
        return (ushort)((chbase << 8) + (glyph << 3) + glyphRow);
    }

    private byte ReadCharacterDataByte(ushort address) => _sharedDmaCycle == _cycle ? _sharedDmaValue : _readMemory(address);

    private void DrawPendingPlayfieldLine()
    {
        if (!_pendingPlayfieldDraw) return;
        if (_pendingDrawScrolled)
        {
            Array.Clear(_scrolledPixels);
            var viewportWidth = _linePlayfieldWidth switch { 1 => Width * 4 / 5, 3 => Width, _ => Width };
            var viewportX = (Width - viewportWidth) / 2;
            var sourceX = 64 - _lineHScroll * 2;
            _pixels.AsSpan(sourceX, viewportWidth).CopyTo(_scrolledPixels.AsSpan(viewportX, viewportWidth));
        }
        _gtia.DrawPlayfieldLine(_outputLine++, _pendingDrawScrolled ? _scrolledPixels : _pixels, _pendingDrawHighResolutionText, _line);
        _pendingPlayfieldDraw = false;
    }

    private void FetchInstruction()
    {
        _extendedJump = false;
        _instruction = ReadDisplayListByte();
        _mode = (byte)(_instruction & 0x0F);
        if (_mode >= 2 && (_instruction & 0x40) != 0)
        {
            _fetchDisplayListWordPending = true;
            MarkDmaCycle(6);
            MarkDmaCycle(7);
        }
        else if (_mode == 1)
        {
            _fetchDisplayListWordPending = true;
            MarkDmaCycle(6);
            MarkDmaCycle(7);
            if ((_instruction & 0x40) != 0)
            {
                _waitingVbi = true;
                _displayListStopped = true;
            }
        }

        StartModeLine();
        if (_mode == 1) _extendedJump = !_waitingVbi && _modeRowsLeft > 1;
    }

    private void ScheduleDliForCurrentScanline()
    {
        if (_modeRowsLeft == 1 && (_instruction & 0x80) != 0 && !_modeLineEndsVerticalScrollRegion)
            _pendingNmiStatus = (byte)((_pendingNmiStatus & 0x40) | 0x80);
    }

    private void RepeatInstruction()
    {
        _mode = (byte)(_instruction & 0x0F);
        if (_mode == 1)
        {
            _modeRowsLeft = 1;
            _scanRow = 0;
            _modeLineFirstScanline = true;
            _previousVerticalScroll = false;
            return;
        }
        StartModeLine();
    }

    private void StartModeLine()
    {
        var verticalScroll = _mode >= 2 && (_instruction & 0x20) != 0;
        _modeLineEndsVerticalScrollRegion = _previousVerticalScroll && !verticalScroll;
        var scroll = _previousVerticalScroll && !verticalScroll ? _verticalScrollEndValue : _verticalScrollStartValue;
        var normalHeight = _mode == 0 ? (byte)(((_instruction >> 4) & 7) + 1) : ModeHeights[_mode];
        if (_previousVerticalScroll && !verticalScroll)
        {
            _scanRow = 0;
            _modeRowsLeft = (byte)(scroll + 1);
        }
        else if (!_previousVerticalScroll && verticalScroll)
        {
            _scanRow = scroll;
            _modeRowsLeft = (byte)(((normalHeight - 1 - scroll) & 0x0F) + 1);
        }
        else
        {
            _scanRow = 0;
            _modeRowsLeft = normalHeight;
        }
        _previousVerticalScroll = verticalScroll;
        _modeLineFirstScanline = true;
    }

    private void RenderModeLine(bool rebuildForWidthChange = false)
    {
        var previousDmaClockStop = _lineDmaClockStop;
        var previousHScroll = _lineHScroll;
        if (!rebuildForWidthChange) Array.Clear(_pixels);
        _lineByteCount = 0;
        if (!rebuildForWidthChange)
        {
            _lineMode = _mode;
            _lineScanRow = _scanRow;
            _lineModeFirstScanline = _modeLineFirstScanline;
            _lineCharacterMode = _mode is >= 2 and <= 7;
        }
        if (_mode < 2)
        {
            _abnormalDmaPattern = 0;
            _dmaClockRate = 0;
            DrawBlank();
            return;
        }

        UpdateDmaClockRate(_mode);

        var playfieldWidth = _dmaControl & 0x03;
        if (playfieldWidth == 0)
        {
            _linePlayfieldDmaEnabled = false;
            if (!rebuildForWidthChange) _lineStartFetchWidth = _lineStopFetchWidth = 0;
            DrawBlank();
            return;
        }

        var horizontalScroll = (_instruction & 0x10) != 0;
        var fetchWidth = horizontalScroll ? Math.Min(3, playfieldWidth + 1) : playfieldWidth;
        if (!rebuildForWidthChange)
        {
            _lineStartFetchWidth = fetchWidth;
            _lineStopFetchWidth = fetchWidth;
            _linePlayfieldDmaEnabled = true;
        }
        var normalByteCount = ModeWidths[_mode];
        var byteCount = _lineStopFetchWidth switch
        {
            1 => normalByteCount * 4 / 5,
            3 => normalByteCount * 6 / 5,
            _ => normalByteCount
        };
        var unitsPerByte = _mode switch { 8 or 0x0A or 0x0D or 0x0E => 4, 9 or 0x0B or 0x0C or 0x0F => 8, _ => 8 };
        var repeat = Width / (normalByteCount * unitsPerByte);
        var left = (Width - byteCount * unitsPerByte * repeat) / 2 + 32;
        var fetchInterval = FetchInterval(_mode);
        var fetchStart = _mode <= 7
            ? _lineStartFetchWidth switch { 1 => 26, 3 => 10, _ => 18 }
            : _lineStartFetchWidth switch { 1 => 28, 3 => 12, _ => 20 };
        if (horizontalScroll) fetchStart += (_registers[4] & 0x0F) >> 1;
        var stopDeadline = (fetchWidth switch { 1 => 88, 2 => 96, 3 => 104, _ => 114 })
            + (horizontalScroll ? (_registers[4] & 0x0F) >> 1 : 0);
        if (rebuildForWidthChange && _lineDmaClockStart > 0 && _cycle < _lineDmaClockStart)
        {
            var startDeadline = (fetchWidth switch { 1 => 24, 2 => 16, 3 => 8, _ => 114 })
                + (horizontalScroll ? (_registers[4] & 0x0F) >> 1 : 0);
            if (_cycle > startDeadline && fetchStart > _lineDmaClockStart)
                fetchStart = _lineDmaClockStart;
        }
        var characterMode = _mode is >= 2 and <= 7;
        if (!rebuildForWidthChange || !_lineDmaClockStarted) _lineDmaClockStart = fetchStart;
        var dmaClockStop = fetchStart + byteCount * fetchInterval;
        var currentHScroll = _registers[4] & 0x0F;
        if (rebuildForWidthChange && horizontalScroll && currentHScroll != previousHScroll
            && _cycle > stopDeadline && dmaClockStop != previousDmaClockStop)
            dmaClockStop = previousDmaClockStop;
        _lineDmaClockStop = dmaClockStop;
        _lineByteCount = byteCount;
        _lineUnitsPerByte = unitsPerByte;
        _lineMode = _mode;
        _lineScanRow = _scanRow;
        _linePlayfieldWidth = playfieldWidth;
        _lineHScroll = _registers[4] & 0x0F;
        if (!rebuildForWidthChange) _lineModeFirstScanline = _modeLineFirstScanline;
        _lineCharacterMode = characterMode;
        for (var column = 0; column < byteCount; column++)
        {
            var x = left + column * unitsPerByte * repeat + (horizontalScroll ? 32 : 0);
            var fetchCycle = fetchStart + column * fetchInterval;
            _columnXs[column] = x;
            _columnRepeats[column] = repeat;
            _columnFetchCycles[column] = fetchCycle;
            if (characterMode)
            {
                if (_lineModeFirstScanline) MarkPlayfieldDmaCycle(fetchCycle);
                MarkPlayfieldDmaCycle(fetchCycle + 3);
            }
            else if (_lineModeFirstScanline)
                MarkPlayfieldDmaCycle(fetchCycle);

        }

        ScheduleAbnormalPlayfieldFetches(fetchStart, fetchInterval);
        _lineMode8DoubleShift = false;
        if (_mode == 8)
        {
            for (var cycle = 0; cycle < CyclesPerLine; cycle++)
            {
                if (!_abnormalPlayfieldFetchCycles[cycle] || ((cycle ^ fetchStart) & 1) == 0) continue;
                _lineMode8DoubleShift = true;
                break;
            }
        }
        if (!rebuildForWidthChange)
        {
            _mode8ShiftRegister = 0;
            _mode8ShiftBitsRemaining = 0;
            _mode8ShiftStarted = false;
        }

        if (_line >= OutputStartLine && _line < OutputStartLine + Height && _outputLine < Height)
        {
            _pendingDrawScrolled = horizontalScroll;
            _pendingDrawHighResolutionText = _mode is 2 or 3 or 0x0F;
            _pendingPlayfieldDraw = true;
        }
    }

    private void FetchPlayfieldData(int cycle)
    {
        if (_abnormalPlayfieldFetchCycles[cycle])
        {
            if (_linePlayfieldStarted)
            {
                if (_modeLineFirstScanline || _lineModeFirstScanline)
                WriteLineBuffer(ReadPlayfieldByte(cycle, _linePlayfieldDmaEnabled, abnormal: true));
                else AdvanceLineBufferAddress();
                var bufferedValue = _lineCharacterMode ? ReadLineBuffer() : ReadBitmapLineBuffer(cycle);
                if (_lineMode == 8) LoadMode8ShiftRegister(bufferedValue, merge: true);
                else if (_lineCharacterMode) _abnormalGraphicsOr |= bufferedValue;
                else OrAbnormalBitmapShiftRegister(bufferedValue, cycle);
            }
        }
        if (_lineByteCount == 0)
        {
            AdvanceMode8ShiftRegister(cycle);
            return;
        }
        for (var column = 0; column < _lineByteCount; column++)
        {
            var fetchCycle = _columnFetchCycles[column];
            if (_lineCharacterMode)
            {
                if (cycle == fetchCycle) _textNameDmaEnabled[column] = _linePlayfieldDmaEnabled;
                if (_lineModeFirstScanline && cycle == fetchCycle)
                {
                    var character = ReadPlayfieldByte(cycle, _linePlayfieldDmaEnabled);
                    if (_linePlayfieldStarted) WriteLineBuffer(character);
                }
                if (cycle != fetchCycle + 3) continue;
                if (!_linePlayfieldDmaEnabled) continue;
                if (_lineMode is 2 or 3)
                {
                    var character = ReadLineBuffer();
                    if (_textNameDmaEnabled[column]) _lineTextInvertState = (character & 0x80) != 0;
                    RenderText(column, _columnXs[column], _columnRepeats[column], cycle > 105, character);
                }
                else
                    RenderColorCharacter(column, _columnXs[column], _columnRepeats[column], _lineUnitsPerByte, cycle > 105, ReadLineBuffer());
            }
            else if (cycle == fetchCycle)
            {
                if (_lineModeFirstScanline)
                {
                    var value = ReadPlayfieldByte(cycle, _linePlayfieldDmaEnabled);
                    if (_linePlayfieldStarted) WriteLineBuffer(value);
                }
                var displayValue = ReadBitmapLineBuffer(cycle);
                if (_lineMode == 8)
                {
                    if (_linePlayfieldDmaEnabled) LoadMode8ShiftRegister(displayValue, merge: false);
                }
                else if (_linePlayfieldDmaEnabled)
                    RenderBitmap(column, _columnXs[column], _columnRepeats[column], displayValue);
            }
        }
        AdvanceMode8ShiftRegister(cycle);
    }

    private void LoadMode8ShiftRegister(byte value, bool merge)
    {
        if (merge) _mode8ShiftRegister |= value;
        else _mode8ShiftRegister = value;
        _mode8ShiftBitsRemaining = 8;
        _mode8ShiftStarted = true;
    }

    private void OrAbnormalBitmapShiftRegister(byte value, int cycle)
    {
        if (_lineByteCount == 0) return;
        var sampleCount = _lineMode is 8 or 0x0A or 0x0D or 0x0E ? 4 : 8;
        var pixelWidth = _lineUnitsPerByte * _columnRepeats[0] / sampleCount;
        var firstPixel = _columnXs[0] + (cycle - _columnFetchCycles[0]) * 4;
        for (var sample = 0; sample < sampleCount; sample++)
        {
            var color = sampleCount == 4
                ? (byte)((value >> (6 - sample * 2)) & 0x03)
                : (byte)((value & (0x80 >> sample)) != 0 ? _lineMode == 0x0F ? 2 : 1 : 0);
            var start = firstPixel + sample * pixelWidth;
            var end = Math.Min(_pixels.Length, start + pixelWidth);
            for (var pixel = Math.Max(0, start); pixel < end; pixel++)
                _pixels[pixel] |= color;
        }
    }

    private void AdvanceMode8ShiftRegister(int cycle)
    {
        if (_lineMode != 8 || !_mode8ShiftStarted || !_linePlayfieldDmaEnabled) return;
        var firstFetch = _columnFetchCycles[0];
        var elapsed = cycle - firstFetch;
        if (elapsed < 0 || (!_lineMode8DoubleShift && (elapsed & 1) != 0)) return;

        var color = (byte)0;
        if (_mode8ShiftBitsRemaining > 0)
        {
            color = (byte)(_mode8ShiftRegister >> 6);
            _mode8ShiftRegister <<= 2;
            _mode8ShiftBitsRemaining -= 2;
        }

        var pixelWidth = _lineMode8DoubleShift ? 4 : 8;
        var x = _columnXs[0] + elapsed * pixelWidth / (_lineMode8DoubleShift ? 1 : 2);
        FillPixels(x, pixelWidth, color);
    }

    private void WriteLineBuffer(byte value)
    {
        if (_lineBufferAddress < _lineBuffer.Length) _lineBuffer[_lineBufferAddress] = value;
        AdvanceLineBufferAddress();
    }

    private void AdvanceLineBufferAddress() => _lineBufferAddress = (_lineBufferAddress + 1) % 63;

    private byte ReadLineBuffer()
    {
        var value = _lineBufferReadAddress < _lineBuffer.Length ? _lineBuffer[_lineBufferReadAddress] : (byte)0xFF;
        _lineBufferReadAddress = (_lineBufferReadAddress + 1) % 63;
        return value;
    }

    private byte ReadBitmapLineBuffer(int cycle)
    {
        var address = _lineBufferReadAddress;
        if (HasBitmapFetchAtCycle(cycle + 1)) address = (address + 1) % 63;
        var value = address < _lineBuffer.Length ? _lineBuffer[address] : (byte)0xFF;
        _lineBufferReadAddress = (_lineBufferReadAddress + 1) % 63;
        return value;
    }

    private bool HasBitmapFetchAtCycle(int cycle)
    {
        if ((uint)cycle >= CyclesPerLine || _lineByteCount == 0) return false;
        if (_abnormalPlayfieldFetchCycles[cycle]) return true;
        for (var column = 0; column < _lineByteCount; column++)
            if (_columnFetchCycles[column] == cycle) return true;
        return false;
    }

    private byte ReadPlayfieldByte(int cycle, bool dmaEnabled = true, bool abnormal = false)
    {
        if (_sharedDmaCycle == cycle) return _sharedDmaValue;
        var address = _screenAddress++;
        return dmaEnabled && cycle is > 0 and <= 105 && !(abnormal && cycle == 105)
            ? _readMemory(address)
            : _readFloatingBus();
    }

    private void UpdatePlayfieldStartedForCurrentCycle()
    {
        if (!_lineDmaClockStarted && _linePlayfieldDmaEnabled && _lineByteCount > 0)
        {
            var dmaClockStart = _lineDmaClockStart - (_lineMode >= 8 ? 2 : 0);
            if (dmaClockStart != 0 && _cycle >= dmaClockStart) _lineDmaClockStarted = true;
        }
        if (_linePlayfieldStarted || !_linePlayfieldDmaEnabled || _lineByteCount == 0) return;
        var firstFetch = _columnFetchCycles[0];
        var startCycle = firstFetch - (_lineCharacterMode ? 2 : 4);
        if (firstFetch != 0 && _cycle >= startCycle) _linePlayfieldStarted = true;
    }

    private static int FetchInterval(byte mode) => mode switch
    {
        2 or 3 or 4 or 5 or 0x0D or 0x0E or 0x0F => 2,
        6 or 7 or 0x0A or 0x0B or 0x0C => 4,
        8 or 9 => 8,
        _ => 2
    };

    private void ScheduleMemoryRefreshDma()
    {
        var cycle = _cycle;
        if (cycle is < 25 or > 106) return;

        var refreshDue = cycle <= 57 && (cycle - 25) % 4 == 0;
        if (refreshDue)
        {
            if (!IsDmaCycleStolen(cycle))
            {
                MarkRefreshDmaCycle(cycle);
                _pendingRefreshDma = false;
            }
            else if (!_pendingRefreshDma)
                _pendingRefreshDma = true;
        }
        else if (_pendingRefreshDma && !IsDmaCycleStolen(cycle))
        {
            MarkRefreshDmaCycle(cycle);
            _pendingRefreshDma = false;
        }
    }

    private void MarkDmaCycle(int cycle)
    {
        if ((uint)cycle < CyclesPerLine && cycle <= 105) _cpuStolenCycles[cycle] = true;
    }

    private void MarkPlayfieldDmaCycle(int cycle)
    {
        if ((uint)cycle < CyclesPerLine && cycle is > 0 and <= 105) _playfieldDmaCycles[cycle] = true;
    }

    private void MarkPlayerMissileDmaCycle(int cycle)
    {
        if ((uint)cycle < CyclesPerLine && cycle <= 105) _playerMissileDmaCycles[cycle] = true;
    }

    private bool IsDmaCycleStolen(int cycle) => _cpuStolenCycles[cycle] || _playfieldDmaCycles[cycle] || _playerMissileDmaCycles[cycle];

    private void UpdatePlayfieldWidthForCurrentLine()
    {
        if (_lineMode < 2) return;
        var width = _dmaControl & 0x03;
        var horizontalScroll = (_instruction & 0x10) != 0;
        var fetchWidth = width == 0 ? 0 : horizontalScroll ? Math.Min(3, width + 1) : width;
        var previousStopFetchWidth = _lineStopFetchWidth;
        if (fetchWidth > 0 && _linePlayfieldStarted && !_linePlayfieldDmaEnabled)
        {
            _linePlayfieldDmaEnabled = true;
            _lineStartFetchWidth = fetchWidth;
            _lineStopFetchWidth = fetchWidth;
            Array.Clear(_playfieldDmaCycles);
            RenderModeLine(rebuildForWidthChange: true);
            return;
        }
        var startDeadline = (fetchWidth switch { 1 => 24, 2 => 16, 3 => 8, _ => 114 })
            + (horizontalScroll ? (_registers[4] & 0x0F) >> 1 : 0);
        var stopDeadline = (fetchWidth switch { 1 => 88, 2 => 96, 3 => 104, _ => 114 })
            + (horizontalScroll ? (_registers[4] & 0x0F) >> 1 : 0);
        var previousStopDeadline = (previousStopFetchWidth switch { 1 => 88, 2 => 96, 3 => 104, _ => 114 })
            + (horizontalScroll ? (_registers[4] & 0x0F) >> 1 : 0);
        var horizontalScrollValue = _registers[4] & 0x0F;
        if (horizontalScroll && horizontalScrollValue < _lineHScroll && _cycle > startDeadline && _cycle < _lineDmaClockStart)
        {
            _lineStartFetchWidth = 0;
            _linePlayfieldDmaEnabled = false;
            DisablePlayfieldForCurrentLine();
            return;
        }
        if (_cycle <= startDeadline) _lineStartFetchWidth = fetchWidth;
        else if (fetchWidth > _lineStartFetchWidth && !_linePlayfieldStarted) _lineStartFetchWidth = 0;
        if (fetchWidth < _lineStopFetchWidth && _cycle > stopDeadline) _lineStopFetchWidth = 3;
        else if (fetchWidth <= previousStopFetchWidth || _cycle <= previousStopDeadline) _lineStopFetchWidth = fetchWidth;

        Array.Clear(_playfieldDmaCycles);
        if (_lineStartFetchWidth == 0 || _lineStopFetchWidth == 0)
        {
            _linePlayfieldDmaEnabled = false;
            DisablePlayfieldForCurrentLine(keepFetchSchedule: _linePlayfieldStarted);
            return;
        }

        _linePlayfieldDmaEnabled = true;
        RenderModeLine(rebuildForWidthChange: true);
    }

    private void DisablePlayfieldForCurrentLine(bool keepFetchSchedule = false)
    {
        for (var column = 0; column < _lineByteCount; column++)
        {
            var displayCycle = _columnFetchCycles[column] + (_lineCharacterMode ? 3 : 0);
            if (displayCycle < _cycle) continue;
            var firstPixel = Math.Clamp(_columnXs[column], 0, _pixels.Length);
            Array.Clear(_pixels, firstPixel, _pixels.Length - firstPixel);
            break;
        }
        if (!keepFetchSchedule) _lineByteCount = 0;
    }

    private void MarkRefreshDmaCycle(int cycle)
    {
        if ((uint)cycle < CyclesPerLine && cycle <= 106) _refreshDmaCycles[cycle] = true;
    }

    private void UpdateDmaClockRate(byte mode)
    {
        var rate = ModeToDmaFetchRate[mode];
        if (rate == 1) _abnormalDmaPattern |= _endingDmaPattern;
        else if (rate == 2) _abnormalDmaPattern = (byte)((_abnormalDmaPattern & 0x0F) * 0x11);
        else if (rate == 3) _abnormalDmaPattern = (byte)((_abnormalDmaPattern & 0x03) * 0x55);
        _dmaClockRate = rate;
    }

    private void AdvanceDmaClockToNextScanline()
    {
        _endingDmaPattern = 0;
        if (_line >= 247 || _lineMode < 2)
        {
            _abnormalDmaPattern = 0;
            _dmaClockRate = 0;
            return;
        }

        if (_lineDmaClockStarted)
        {
            var rate = ModeToDmaFetchRate[_lineMode];
            var start = _lineDmaClockStart - (_lineMode >= 8 ? 2 : 0);
            var stop = _lineDmaClockStop - (_lineMode >= 8 ? 2 : 0);
            // Nazwa znaku w szybkich trybach tekstowych jest żądana dwa cykle przed bitmapowym fetch'em.
            var lateFetchBase = rate == 3 && _lineMode is >= 2 and <= 5 ? 107 : 109;
            var dangerOffset = stop - (16 >> rate) - lateFetchBase;
            var lateFetchCycle = stop - (16 >> rate);
            if (stop > start && dangerOffset >= 0 && lateFetchCycle is >= 109 and <= 111)
                _endingDmaPattern = (byte)((DmaClockPatterns[rate, 7] >> (4 - dangerOffset)) & 0x38);
            if (start < CyclesPerLine) _abnormalDmaPattern |= DmaClockPatterns[rate, start & 7];
            if (_linePlayfieldDmaEnabled) _abnormalDmaPattern &= (byte)~DmaClockPatterns[rate, stop & 7];
        }

        _abnormalDmaPattern = (byte)((_abnormalDmaPattern << 6) | (_abnormalDmaPattern >> 2));
    }

    private void ScheduleAbnormalPlayfieldFetches(int fetchStart, int fetchInterval)
    {
        Array.Clear(_abnormalPlayfieldFetchCycles, _cycle, CyclesPerLine - _cycle);
        if (_lineByteCount == 0 || _lineMode < 2 || _abnormalDmaPattern == 0) return;

        var mode = _lineMode;
        var rate = ModeToDmaFetchRate[mode];
        var fetchDelay = mode >= 8 ? 2 : 0;
        var clock = _abnormalDmaPattern;
        if (mode >= 8) clock = (byte)((clock << 2) | (clock >> 6));

        var start = _lineDmaClockStart - (mode >= 8 ? 2 : 0);
        var stop = _lineDmaClockStop - (mode >= 8 ? 2 : 0);
        ScheduleDmaClockRange(0, start, clock, fetchStart, fetchInterval, fetchDelay);

        clock |= DmaClockPatterns[rate, start & 7];
        ScheduleDmaClockRange(start, stop, clock, fetchStart, fetchInterval, fetchDelay);

        clock &= (byte)~DmaClockPatterns[rate, stop & 7];
        ScheduleDmaClockRange(stop, CyclesPerLine, clock, fetchStart, fetchInterval, fetchDelay);
    }

    private void ScheduleCarriedDmaClockFetches()
    {
        if (_lineMode < 2 || _abnormalDmaPattern == 0) return;

        _linePlayfieldDmaEnabled = true;
        _linePlayfieldStarted = true;
        for (var cycle = 0; cycle < 8; cycle++)
        {
            if ((_abnormalDmaPattern & (1 << cycle)) == 0) continue;
            _abnormalPlayfieldFetchCycles[cycle] = true;
            if (_modeRowsLeft == 0) MarkPlayfieldDmaCycle(cycle);
        }
    }

    private void ScheduleDmaClockRange(int start, int stop, byte pattern, int fetchStart, int fetchInterval, int fetchDelay)
    {
        for (var clockCycle = Math.Max(start, _cycle - fetchDelay); clockCycle < Math.Min(stop, CyclesPerLine); clockCycle++)
        {
            if ((pattern & (1 << (clockCycle & 7))) == 0) continue;
            var cycle = clockCycle + fetchDelay;
            if (cycle < _cycle || cycle >= CyclesPerLine) continue;
            if (cycle >= fetchStart && (cycle - fetchStart) % fetchInterval == 0) continue;

            _abnormalPlayfieldFetchCycles[cycle] = true;
            if ((_modeLineFirstScanline || _lineModeFirstScanline) && cycle < 105) MarkPlayfieldDmaCycle(cycle);
        }
    }

    private void RenderText(int column, int x, int repeat, bool virtualFetch, byte character)
    {
        var descender = (character & 0x7F) is >= 0x60 and <= 0x7F;
        var blank = _lineMode == 2 && !descender && _lineScanRow is 8 or 9;
        var filler = _lineMode == 3 && (descender ? _lineScanRow < 2 : _lineScanRow is 8 or 9);
        var glyphRow = (byte)(_lineScanRow & 7);
        if ((_registers[1] & 0x04) != 0) glyphRow = (byte)(7 - glyphRow);
        var glyphCharacter = filler ? 0 : character & 0x7F;
        var glyphAddress = (ushort)(((_characterBase & 0xFC) << 8) + (glyphCharacter << 3) + glyphRow);
        var glyph = blank ? (byte)0 : virtualFetch ? _readFloatingBus() : ReadCharacterDataByte(glyphAddress);
        glyph |= _abnormalGraphicsOr;
        _abnormalGraphicsOr = 0;
        if (_lineTextInvertState)
        {
            if ((_registers[1] & 0x01) != 0) glyph = 0;
            if ((_registers[1] & 0x02) != 0) glyph ^= 0xFF;
        }
        for (var bit = 0; bit < 8; bit++)
            FillPixels(x + bit * repeat, repeat, (byte)((glyph & (0x80 >> bit)) != 0 ? 2 : 0));
    }

    private void RenderColorCharacter(int column, int x, int repeat, int unitsPerByte, bool virtualFetch, byte character)
    {
        var doubled = _lineMode is 5 or 7;
        var glyph = character & (_lineMode is 4 or 5 ? 0x7F : 0x3F);
        var glyphRow = doubled ? _lineScanRow / 2 : (byte)(_lineScanRow & 7);
        if ((_registers[1] & 0x04) != 0) glyphRow = (byte)(7 - glyphRow);
        var chbase = _lineMode is 4 or 5 ? _characterBase & 0xFC : _characterBase & 0xFE;
        var glyphByte = virtualFetch ? _readFloatingBus() : ReadCharacterDataByte((ushort)((chbase << 8) + glyph * 8 + glyphRow));
        glyphByte |= _abnormalGraphicsOr;
        _abnormalGraphicsOr = 0;
        for (var unit = 0; unit < unitsPerByte; unit++)
        {
            var bits = _lineMode is 4 or 5 ? (glyphByte >> (6 - unit / 2 * 2)) & 3 : (glyphByte >> (7 - unit)) & 1;
            var color = _lineMode is 4 or 5
                ? bits switch { 0 => (byte)0, 1 => (byte)1, 2 => (byte)2, _ => (byte)((character & 0x80) != 0 ? 4 : 3) }
                : bits == 0 ? (byte)0 : (byte)(((character >> 6) & 3) + 1);
            FillPixels(x + unit * repeat, repeat, color);
        }
    }

    private void RenderBitmap(int column, int x, int repeat, byte value)
    {
        if (_lineMode is 8 or 0x0A or 0x0D or 0x0E)
        {
            for (var pair = 0; pair < 4; pair++)
                FillPixels(x + pair * repeat, repeat, (byte)((value >> (6 - pair * 2)) & 3));
            return;
        }
        for (var bit = 0; bit < 8; bit++)
        {
            var set = (value & (0x80 >> bit)) != 0;
            FillPixels(x + bit * repeat, repeat, _lineMode == 0x0F ? (byte)(set ? 2 : 0) : (byte)(set ? 1 : 0));
        }
    }

    private void FillPixels(int x, int count, byte color)
    {
        var end = Math.Min(_pixels.Length, x + count);
        x = Math.Max(0, x);
        if (end > x) _pixels.AsSpan(x, end - x).Fill(color);
    }

    private void DrawBlank()
    {
        if (_line >= OutputStartLine && _line < OutputStartLine + Height && _outputLine < Height)
        {
            Array.Clear(_pixels);
            _lineByteCount = 0;
            _pendingDrawScrolled = false;
            _pendingDrawHighResolutionText = false;
            _pendingPlayfieldDraw = true;
        }
    }

    private byte ReadDisplayListByte()
    {
        var address = _displayListAddress;
        _displayListAddress = (ushort)((_displayListAddress & 0xFC00) | ((_displayListAddress + 1) & 0x03FF));
        return _sharedDmaCycle == _cycle ? _sharedDmaValue : _readMemory(address);
    }

    public AtariAnticStateSnapshot CaptureState() => new(
        (byte[])_registers.Clone(),
        _displayListAddress,
        _screenAddress,
        _pmDmaBaseAddress,
        _instruction,
        _mode,
        _modeRowsLeft,
        _scanRow,
        _dmaControl,
        _nmiEnable,
        _nmiStatus,
        _characterBase,
        _line,
        _cycle,
        _outputLine,
        _frames,
        _displayListStopped,
        _waitingVbi);

    public void RestoreState(AtariAnticStateSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        Reset();
        Array.Copy(state.Registers, _registers, Math.Min(state.Registers.Length, _registers.Length));
        _displayListAddress = state.DisplayListAddress;
        _screenAddress = state.ScreenAddress;
        _pmDmaBaseAddress = state.PmDmaBaseAddress;
        _instruction = state.Instruction;
        _mode = state.Mode;
        _modeRowsLeft = state.ModeRowsLeft;
        _scanRow = state.ScanRow;
        _dmaControl = state.DmaControl;
        _nmiEnable = state.NmiEnable;
        _nmiStatus = state.NmiStatus;
        _characterBase = state.CharacterBase;
        _line = state.Line;
        _cycle = state.Cycle;
        _outputLine = state.OutputLine;
        _frames = state.Frames;
        _displayListStopped = state.DisplayListStopped;
        _waitingVbi = state.WaitingVbi;
    }
}

public sealed record AtariAnticStateSnapshot(
    byte[] Registers,
    ushort DisplayListAddress,
    ushort ScreenAddress,
    ushort PmDmaBaseAddress,
    byte Instruction,
    byte Mode,
    byte ModeRowsLeft,
    byte ScanRow,
    byte DmaControl,
    byte NmiEnable,
    byte NmiStatus,
    byte CharacterBase,
    int Line,
    int Cycle,
    int OutputLine,
    long Frames,
    bool DisplayListStopped,
    bool WaitingVbi);
