using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Atari800.Chips;

/// <summary>Rejestry POKEY dźwięku, timerów, klawiatury, potencjometrów i przerwań.</summary>
public sealed class AtariPokey : IMemoryMapped, IAudioStreamSource, IAudioStreamAvailability
{
    public const int NtscClockHz = 1_789_773;
    public const int PalClockHz = 1_773_447;
    public const int ClockHz = NtscClockHz;
    private const int RingCapacity = 1 << 15;
    private const string Poly4Pattern = "000011101100101";
    private const string Poly5Pattern = "0000011100100010101111011010011";
    // Zmierzone spadki bitów DAC i stałe czasowe wzmacniaczy z dodatku E HWRM.
    private const double FirstAmplifierTimeConstantSeconds = 0.0026;
    private const double SecondAmplifierTimeConstantSeconds = 0.0247;
    // Tor głośnika GTIA: C23/R5/R6 ze schematu 800XL.
    private const double ConsoleSpeakerCouplingTimeConstantSeconds = 0.02209;
    private const double ConsoleSpeakerGain = 68d / 470;
    private const double MaximumDacDropVolts = 8.24;
    private static readonly double[] VolumeDacDropVolts = [0, 0.12, 0.26, 0.38, 0.56, 0.68, 0.82, 0.94, 1.12, 1.24, 1.38, 1.50, 1.68, 1.80, 1.94, 2.06];
    private readonly byte[] _writeRegisters = new byte[16];
    private readonly byte[] _potentiometers = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
    private readonly byte[] _paddleThresholds = [228, 228, 228, 228, 228, 228, 228, 228];
    private readonly byte[] _paddleCharge = new byte[8];
    private readonly bool[] _physicalKeyCodes = new bool[64];
    private readonly int[] _timerCycles = [0, 0, 0];
    private readonly int[] _audioTimerCycles = [1, 1, 1, 1];
    private readonly int[] _irqEnableCycles = new int[8];
    private readonly int[] _irqDisableCycles = new int[8];
    private readonly bool[] _audioOutputs = new bool[4];
    private readonly bool[] _highPassLatches = [true, true];
    private readonly uint[] _poly = [0x1FF, 0x1FFF, 1];
    private int _poly4Position, _poly5Position;
    private readonly double _clockHz;
    private readonly short[] _ring = new short[RingCapacity];
    private readonly object _ringGate = new();
    private int _readIndex, _sampleCount;
    private byte _irqEnable, _irqStatus = 0xF7, _keyCode = 0xFF, _keyStatus = 0xFF;
    private byte _allPots = 0xFF, _serialIn = 0xFF;
    private bool _initMode = true;
    private bool _breakPressed;
    private bool _physicalShift, _physicalControl, _breakScanState;
    private bool _keyboardShiftLatch, _keyboardControlLatch;
    private int _keyboardScanCode;
    private byte _keyboardCompareCode, _keyboardScanState;
    private bool _serialClockOutput, _serialOutputLine = true, _serialOutputPending, _serialTransmitting;
    private bool _twoToneOutput;
    private bool _serialInputLine = true, _serialClockInputLine = true, _serialReceiving, _serialReceiveHalfPhase;
    private byte _serialOutputData, _serialShiftRegister, _serialBitsRemaining, _serialByteOnLine;
    private byte _serialReceiveShiftRegister;
    private int _serialReceiveBitIndex = -1;
    private int _potScanCount;
    private int _paddleDischargeCycles;
    private int _paddleChargeCycleCountdown;
    private bool _paddleScanActive;
    private int _slow64CycleCountdown, _slow15CycleCountdown;
    private int _audioFilterSampleRate;
    private double _audioFirstStageAverage, _audioSecondStageAverage;
    private double _audioFirstStageDecay, _audioSecondStageDecay;
    private bool _consoleSpeakerSource = true;
    private double _consoleSpeakerAverage = 5;
    private double _consoleSpeakerDecay;
    private int _timerOneInitialReloadCyclesRemaining;
    private int _timerTwoInitialReloadCyclesRemaining;
    private int _thirdChannelInitialReloadCyclesRemaining;
    private int _fourthChannelInitialReloadCyclesRemaining;
    private int _twoToneResyncFirst, _twoToneResyncSecond;
    private double _sampleAccumulator;
    private short _lastSample;
    private bool _timersStartedDuringInit;

    public string Name => "Atari POKEY";
    public AtariPokey(double clockHz = ClockHz) => _clockHz = clockHz;
    public double ClockFrequencyHz => _clockHz;
    public byte ReadAudioRegister(int offset) => _writeRegisters[offset & 0x0F];
    public int SampleRate { get; set; } = 44_100;
    public bool HasAudioStream => true;

    public void SetConsoleSpeakerSource(bool source) => _consoleSpeakerSource = source;
    public bool Irq => (_irqStatus & GetEffectiveIrqEnable()) != GetEffectiveIrqEnable();

    /// <summary>A byte written to SEROUT has left the shift register (reported as its stop bit begins).</summary>
    public event Action<byte>? SerialByteSent;

    /// <summary>The transmit rate set by the timer that clocks the output: two underflows per bit.</summary>
    public int SerialOutputBaud =>
        (int)(_clockHz / (2 * Math.Max(1, GetAudioPeriod(IsSerialOutputClockedByTimer2() ? 1 : 3, _writeRegisters[8]))));

    public bool SerialOutputLine => (_writeRegisters[0x0F] & 0x08) != 0 ? _twoToneOutput : _serialOutputLine;
    public bool SerialClockOutput => _serialClockOutput;
    public bool SerialInputLine => _serialInputLine;
    public bool SerialClockInputLine => _serialClockInputLine;

    public byte Read(uint offset) => (byte)(offset & 0x0F) switch
    {
        0x08 => _allPots,
        0x09 => _keyCode,
        0x0A => NextRandom(),
        0x0D => _serialIn,
        0x0E => _irqStatus,
        0x0F => _keyStatus,
        >= 0x00 and <= 0x07 => _potentiometers[offset & 7],
        _ => 0xFF
    };

    public void Write(uint offset, byte value)
    {
        var register = (int)(offset & 0x0F);
        if (register == 0 && _timerOneInitialReloadCyclesRemaining > 0)
        {
            var audctl = _writeRegisters[8];
            if ((audctl & 0x50) == 0x40)
            {
                var frequencyDelta = value - _writeRegisters[register];
                _timerCycles[0] += frequencyDelta;
                _audioTimerCycles[0] += frequencyDelta;
            }
            else if ((audctl & 0x50) == 0x50)
            {
                var frequencyDelta = value - _writeRegisters[register];
                _timerCycles[1] += frequencyDelta;
                _audioTimerCycles[1] += frequencyDelta;
            }
        }
        if (register == 4 && _thirdChannelInitialReloadCyclesRemaining > 0 && (_writeRegisters[8] & 0x28) == 0x20)
            _audioTimerCycles[2] += value - _writeRegisters[register];
        else if (register == 4 && _thirdChannelInitialReloadCyclesRemaining > 0 && (_writeRegisters[8] & 0x28) == 0x28)
        {
            var frequencyDelta = value - _writeRegisters[register];
            _timerCycles[2] += frequencyDelta;
            _audioTimerCycles[3] += frequencyDelta;
        }
        if (register == 2 && _timerTwoInitialReloadCyclesRemaining > 0 && (_writeRegisters[8] & 0x50) == 0x50)
        {
            var frequencyDelta = (value - _writeRegisters[register]) << 8;
            _timerCycles[1] += frequencyDelta;
            _audioTimerCycles[1] += frequencyDelta;
        }
        if (register == 6 && _fourthChannelInitialReloadCyclesRemaining > 0 && (_writeRegisters[8] & 0x28) == 0x28)
        {
            var frequencyDelta = (value - _writeRegisters[register]) << 8;
            _timerCycles[2] += frequencyDelta;
            _audioTimerCycles[3] += frequencyDelta;
        }
        _writeRegisters[register] = value;
        switch (register)
        {
            case 0x09: StartTimers(); break;
            case 0x0A: _keyStatus |= 0xE0; break;
            case 0x0B: StartPaddleScan(); break;
            case 0x0D:
                _serialOutputData = value;
                _serialOutputPending = true;
                break;
            case 0x0E:
                for (var bit = 0; bit < _irqEnableCycles.Length; bit++)
                {
                    var mask = 1 << bit;
                    if ((value & mask) != 0 && (_irqEnable & mask) == 0)
                    {
                        _irqEnableCycles[bit] = 0;
                        _irqDisableCycles[bit] = 0;
                    }
                    else if ((value & mask) == 0 && (_irqEnable & mask) != 0)
                        _irqDisableCycles[bit] = 2;
                }
                _irqEnable = value;
                _irqStatus |= (byte)(~value & 0xF7);
                break;
            case 0x0F:
                var wasInitializing = _initMode;
                if ((value & 0x08) == 0)
                {
                    _twoToneOutput = false;
                    _twoToneResyncFirst = 0;
                    _twoToneResyncSecond = 0;
                }
                _initMode = (value & 0x03) == 0;
                if ((value & 0x70) == 0) _serialClockOutput = false;
                if (_initMode && !wasInitializing)
                {
                    _poly4Position = 0;
                    _poly5Position = 0;
                    _slow64CycleCountdown = 0;
                    _slow15CycleCountdown = 0;
                    _serialOutputPending = false;
                    _serialTransmitting = false;
                    _serialBitsRemaining = 0;
                    _serialReceiving = false;
                    _serialReceiveHalfPhase = false;
                    _serialReceiveShiftRegister = 0;
                    _serialReceiveBitIndex = -1;
                    _keyStatus |= 0x02;
                    _irqStatus &= 0xF7;
                    _irqStatus |= 0x10;
                }
                if (wasInitializing && !_initMode)
                {
                    // Zegary POKEY startują przy wyjściu z INIT, także gdy skan klawiatury pozostaje wyłączony.
                    _poly[2] = (_writeRegisters[8] & 0x80) != 0 ? 0x1EEu : 1u;
                    _slow64CycleCountdown = 19;
                    _slow15CycleCountdown = 78;
                    if (_timersStartedDuringInit) StartTimerDeadlines(_writeRegisters[8], preserveMachineClockedTimers: true);
                    _timersStartedDuringInit = false;
                }

                if ((value & 0x02) == 0)
                {
                    _keyStatus |= 0x04;
                    _keyboardScanCode = 0;
                    _keyboardScanState = 0;
                }
                break;
        }
    }

    public void SetKey(byte? keyCode, bool shift = false, bool control = false)
    {
        Array.Clear(_physicalKeyCodes);
        if (keyCode.HasValue) _physicalKeyCodes[keyCode.Value & 0x3F] = true;
        _physicalShift = shift;
        _physicalControl = control;
    }

    public void SetKeys(IEnumerable<byte> keyCodes, bool shift = false, bool control = false)
    {
        ArgumentNullException.ThrowIfNull(keyCodes);
        Array.Clear(_physicalKeyCodes);
        foreach (var keyCode in keyCodes) _physicalKeyCodes[keyCode & 0x3F] = true;
        _physicalShift = shift;
        _physicalControl = control;
    }

    public void SetBreak(bool pressed)
    {
        _breakPressed = pressed;
    }

    private void AdvanceKeyboardScan()
    {
        if ((_writeRegisters[0x0F] & 0x02) == 0) return;

        if (_keyboardScanCode == 0x00)
            _keyboardControlLatch = IsKeyboardModifierDown(_keyboardScanCode);
        else if (_keyboardScanCode == 0x10)
        {
            _keyboardShiftLatch = IsKeyboardModifierDown(_keyboardScanCode);
            _keyStatus = (byte)((_keyStatus & 0xF7) | (_keyboardShiftLatch ? 0 : 0x08));
        }
        else if (_keyboardScanCode == 0x30)
        {
            var breakDown = IsKeyboardModifierDown(_keyboardScanCode);
            if (breakDown && !_breakScanState && CanLatchInterrupt(7))
                _irqStatus &= 0x7F;
            _breakScanState = breakDown;
        }

        var sampledDown = IsKeyboardKeyDown(_keyboardScanCode);
        var debounceEnabled = (_writeRegisters[0x0F] & 0x01) != 0;
        var compareMatches = !debounceEnabled || _keyboardScanCode == _keyboardCompareCode;
        switch (_keyboardScanState)
        {
            case 0:
                if (sampledDown)
                {
                    _keyboardCompareCode = (byte)_keyboardScanCode;
                    _keyboardScanState = 1;
                }
                break;
            case 1:
                if (compareMatches)
                {
                    if (!sampledDown) _keyboardScanState = 0;
                    else
                    {
                        LatchKeyboardKey(_keyboardScanCode);
                        _keyboardScanState = 3;
                    }
                }
                else if (sampledDown) _keyboardScanState = 0;
                break;
            case 2:
                if (compareMatches && !sampledDown)
                {
                    _keyStatus |= 0x04;
                    _keyboardScanState = 0;
                }
                else if (sampledDown) _keyboardScanState = 3;
                break;
            case 3:
                if (compareMatches && !sampledDown)
                {
                    if (debounceEnabled) _keyboardScanState = 2;
                    else
                    {
                        _keyStatus |= 0x04;
                        _keyboardScanState = 0;
                    }
                }
                break;
        }

        _keyboardScanCode = (_keyboardScanCode + 1) & 0x3F;
    }

    private bool IsKeyboardKeyDown(int keyCode)
    {
        return (GetKeyboardInputColumns(keyCode) & (1 << (keyCode & 7))) != 0;
    }

    private bool IsKeyboardModifierDown(int keyCode)
    {
        return (GetKeyboardInputColumns(keyCode) & (1 << 8)) != 0;
    }

    private ushort GetKeyboardInputColumns(int keyCode)
    {
        byte rows = (byte)(1 << (keyCode >> 3));
        ushort columns = 0;
        var pressed = false;
        for (var index = 0; index < _physicalKeyCodes.Length; index++)
        {
            if (_physicalKeyCodes[index])
            {
                pressed = true;
                break;
            }
        }

        if (!pressed && !_physicalShift && !_physicalControl && !_breakPressed) return 0;
        var changed = true;
        while (changed)
        {
            var previousRows = rows;
            var previousColumns = columns;
            for (var index = 0; index < _physicalKeyCodes.Length; index++)
            {
                if (!_physicalKeyCodes[index]) continue;
                var rowMask = (byte)(1 << (index >> 3));
                var columnMask = (ushort)(1 << (index & 7));
                if ((rows & rowMask) != 0) columns |= columnMask;
                if ((columns & columnMask) != 0) rows |= rowMask;
            }

            if (_physicalControl) ConnectModifier(0, ref rows, ref columns);
            if (_physicalShift) ConnectModifier(2, ref rows, ref columns);
            if (_breakPressed) ConnectModifier(6, ref rows, ref columns);
            changed = rows != previousRows || columns != previousColumns;
        }

        return columns;
    }

    private static void ConnectModifier(int row, ref byte rows, ref ushort columns)
    {
        var rowMask = (byte)(1 << row);
        const ushort modifierColumnMask = 1 << 8;
        if ((rows & rowMask) != 0) columns |= modifierColumnMask;
        if ((columns & modifierColumnMask) != 0) rows |= rowMask;
    }

    private void LatchKeyboardKey(int keyCode)
    {
        var keyboardIrqEnabled = CanLatchInterrupt(6);
        if (keyboardIrqEnabled && (_irqStatus & 0x40) == 0) _keyStatus &= 0xBF;
        _keyCode = (byte)(keyCode | (_keyboardShiftLatch ? 0x40 : 0) | (_keyboardControlLatch ? 0x80 : 0));
        _keyStatus = (byte)((_keyStatus & 0xF3) | (_keyboardShiftLatch ? 0 : 0x08));
        if (keyboardIrqEnabled) _irqStatus &= 0xBF;
    }

    public void SetPaddle(int index, byte value)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, 8u);
        _paddleThresholds[index] = (byte)Math.Min((int)value, 229);
        if (!_paddleScanActive) return;

        var maximum = (_writeRegisters[0x0F] & 0x04) != 0 ? 229 : 228;
        var mask = (byte)(1 << index);
        _potentiometers[index] = (byte)_potScanCount;
        if (_paddleCharge[index] < Math.Min(_paddleThresholds[index], maximum)) _allPots |= mask;
        else _allPots &= (byte)~mask;
    }

    public void SetSerialInputLine(bool high)
    {
        var wasHigh = _serialInputLine;
        _serialInputLine = high;
        if (high) _keyStatus |= 0x10;
        else _keyStatus &= 0xEF;
        if (wasHigh && !high && IsAsynchronousSerialReceiveEnabled() && !_initMode && !_serialReceiving)
        {
            _serialReceiving = true;
            _serialReceiveHalfPhase = false;
            _serialReceiveBitIndex = -1;
            _serialReceiveShiftRegister = 0;
            var audctl = _writeRegisters[8];
            _audioTimerCycles[2] = GetAudioPeriod(2, audctl);
            _audioTimerCycles[3] = GetAudioPeriod(3, audctl);
            _timerCycles[2] = GetAudioPeriod(3, audctl);
        }
    }

    public void SetSerialClockInputLine(bool high)
    {
        var wasHigh = _serialClockInputLine;
        _serialClockInputLine = high;
        var clockMode = _writeRegisters[0x0F] & 0x70;
        if (!wasHigh || high || _initMode) return;
        if (clockMode is 0x00 or 0x40) ClockSerialInput();
        if (clockMode is 0x00 or 0x10) ClockSerialOutput();
    }

    public void SetSerialInput(byte value) => ReceiveSerialByte(value);

    private void ReceiveSerialByte(byte value)
    {
        _serialIn = value;
        if (!CanLatchInterrupt(5)) return;
        if ((_irqStatus & 0x20) == 0) _keyStatus &= 0xDF;
        _irqStatus &= 0xDF;
    }

    public void Reset()
    {
        Array.Clear(_writeRegisters);
        Array.Fill(_potentiometers, (byte)0xFF);
        Array.Fill(_paddleThresholds, (byte)228);
        Array.Clear(_timerCycles);
        Array.Fill(_audioTimerCycles, 1);
        Array.Clear(_irqEnableCycles);
        Array.Clear(_irqDisableCycles);
        Array.Clear(_audioOutputs);
        Array.Fill(_highPassLatches, true);
        _poly4Position = 0;
        _poly5Position = 0;
        _slow64CycleCountdown = 0;
        _slow15CycleCountdown = 0;
        _poly[0] = 0x1FF;
        _poly[1] = 0x1FFF;
        _poly[2] = 1;
        _irqEnable = 0;
        _irqStatus = 0xF7;
        _keyCode = 0xFF;
        _keyStatus = 0xFF;
        _breakPressed = false;
        Array.Clear(_physicalKeyCodes);
        _physicalShift = false;
        _physicalControl = false;
        _keyboardShiftLatch = false;
        _keyboardControlLatch = false;
        _breakScanState = false;
        _keyboardScanCode = 0;
        _keyboardCompareCode = 0;
        _keyboardScanState = 0;
        _serialInputLine = true;
        _serialClockInputLine = true;
        _serialReceiving = false;
        _serialReceiveHalfPhase = false;
        _serialReceiveShiftRegister = 0;
        _serialReceiveBitIndex = -1;
        _serialClockOutput = false;
        _serialOutputLine = true;
        _serialOutputPending = false;
        _serialTransmitting = false;
        _serialOutputData = 0;
        _serialShiftRegister = 0;
        _serialBitsRemaining = 0;
        _twoToneOutput = false;
        _twoToneResyncFirst = 0;
        _twoToneResyncSecond = 0;
        _allPots = 0xFF;
        _initMode = true;
        _potScanCount = 0;
        Array.Clear(_paddleCharge);
        _paddleDischargeCycles = 0;
        _paddleScanActive = false;
        _timersStartedDuringInit = false;
        _timerOneInitialReloadCyclesRemaining = 0;
        _timerTwoInitialReloadCyclesRemaining = 0;
        _thirdChannelInitialReloadCyclesRemaining = 0;
        _fourthChannelInitialReloadCyclesRemaining = 0;
        _serialIn = 0xFF;
        _sampleAccumulator = 0;
        _lastSample = 0;
        _audioFilterSampleRate = 0;
        _audioFirstStageAverage = 0;
        _audioSecondStageAverage = 0;
        _audioFirstStageDecay = 0;
        _audioSecondStageDecay = 0;
        _consoleSpeakerSource = true;
        _consoleSpeakerAverage = 5;
        _consoleSpeakerDecay = 0;
        lock (_ringGate) { _readIndex = 0; _sampleCount = 0; }
    }

    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        for (long cycle = 0; cycle < cycles; cycle++)
        {
            if (_timerOneInitialReloadCyclesRemaining > 0) _timerOneInitialReloadCyclesRemaining--;
            if (_timerTwoInitialReloadCyclesRemaining > 0) _timerTwoInitialReloadCyclesRemaining--;
            if (_thirdChannelInitialReloadCyclesRemaining > 0) _thirdChannelInitialReloadCyclesRemaining--;
            if (_fourthChannelInitialReloadCyclesRemaining > 0) _fourthChannelInitialReloadCyclesRemaining--;
            AdvanceTwoToneResync();
            for (var bit = 0; bit < _irqEnableCycles.Length; bit++)
            {
                if ((_irqEnable & (1 << bit)) != 0 && _irqEnableCycles[bit] < 4) _irqEnableCycles[bit]++;
                if (_irqDisableCycles[bit] > 0) _irqDisableCycles[bit]--;
            }

            var paddleChargeTick = false;
            if ((_writeRegisters[0x0F] & 0x04) != 0 && _paddleScanActive && --_paddleChargeCycleCountdown == 0)
            {
                _paddleChargeCycleCountdown = 114;
                paddleChargeTick = true;
            }

            if (!_initMode)
            {
                if (--_slow64CycleCountdown == 0) _slow64CycleCountdown = 28;
                if (--_slow15CycleCountdown == 0)
                {
                    _slow15CycleCountdown = 114;
                    AdvanceKeyboardScan();
                    if ((_writeRegisters[0x0F] & 0x04) == 0) AdvancePaddleScanSlowClock();
                }
            }

            for (var timer = 0; timer < 3; timer++)
            {
                if (_timerCycles[timer] <= 0) continue;
                if (timer == 2 && IsAsynchronousSerialReceiveEnabled() && !_serialReceiving && !_serialOutputPending && !_serialTransmitting) continue;
                if (_initMode && !IsMachineClocked(timer switch { 0 => 0, 1 => 1, _ => 3 }, _writeRegisters[8])) continue;
                if (--_timerCycles[timer] != 0) continue;
                if (CanLatchInterrupt(timer)) _irqStatus &= (byte)~(1 << timer);
                _timerCycles[timer] = GetAudioPeriod(timer switch { 0 => 0, 1 => 1, _ => 3 }, _writeRegisters[8]);
            }

            AdvanceAudioTimers();

            _sampleAccumulator += SampleRate;
            if (_sampleAccumulator >= _clockHz)
            {
                _sampleAccumulator -= _clockHz;
                EmitSample(RenderSample());
            }

            AdvancePolynomials();
            AdvancePaddles(paddleChargeTick);
        }
    }

    public int ReadSamples(Span<short> destination)
    {
        lock (_ringGate)
        {
            var count = Math.Min(destination.Length, _sampleCount);
            for (var index = 0; index < count; index++) destination[index] = _ring[(_readIndex + index) & (RingCapacity - 1)];
            _readIndex = (_readIndex + count) & (RingCapacity - 1);
            _sampleCount -= count;
            destination[count..].Fill(_lastSample);
            return count;
        }
    }

    private void StartTimers()
    {
        var audctl = _writeRegisters[0x08];
        var imminentDeadlines = (int[])_timerCycles.Clone();
        StartTimerDeadlines(audctl);
        for (var timer = 0; timer < _timerCycles.Length; timer++)
            if (imminentDeadlines[timer] is > 0 and < 4)
                _timerCycles[timer] = imminentDeadlines[timer];
        _timersStartedDuringInit = _initMode;
        for (var channel = 0; channel < _audioTimerCycles.Length; channel++)
        {
            _audioTimerCycles[channel] = GetAudioPeriod(channel, audctl);
            _audioOutputs[channel] = true;
        }
        Array.Fill(_highPassLatches, true);
        _irqStatus |= 0x07;
        _timerOneInitialReloadCyclesRemaining = (_writeRegisters[8] & 0x50) switch { 0x40 => 3, 0x50 => 6, _ => 0 };
        _timerTwoInitialReloadCyclesRemaining = (_writeRegisters[8] & 0x50) == 0x50 ? 3 : 0;
        _thirdChannelInitialReloadCyclesRemaining = (_writeRegisters[8] & 0x28) switch { 0x20 => 3, 0x28 => 6, _ => 0 };
        _fourthChannelInitialReloadCyclesRemaining = (_writeRegisters[8] & 0x28) == 0x28 ? 3 : 0;
    }

    private byte GetEffectiveIrqEnable()
    {
        var mask = _irqEnable;
        for (var bit = 0; bit < _irqDisableCycles.Length; bit++)
            if (_irqDisableCycles[bit] > 0) mask |= (byte)(1 << bit);
        return mask;
    }

    private bool CanLatchInterrupt(int bit) =>
        (_irqEnable & (1 << bit)) != 0
            ? _irqEnableCycles[bit] >= 4
            : _irqDisableCycles[bit] > 0;

    private void StartTimerDeadlines(byte audctl, bool preserveMachineClockedTimers = false)
    {
        for (var timer = 0; timer < _timerCycles.Length; timer++)
        {
            var channel = timer switch { 0 => 0, 1 => 1, _ => 3 };
            var period = GetAudioPeriod(channel, audctl);
            if (IsMachineClocked(channel, audctl))
            {
                if (!preserveMachineClockedTimers)
                    _timerCycles[timer] = timer == 0 && (audctl & 0x40) != 0 ? period + 4 : period;
                continue;
            }

            var divider = (audctl & 0x01) != 0 ? 114 : 28;
            var untilClock = (audctl & 0x01) != 0 ? _slow15CycleCountdown : _slow64CycleCountdown;
            var ticks = period / divider;
            _timerCycles[timer] = untilClock + (ticks - 1) * divider + 5;
        }
    }

    private void StartPaddleScan()
    {
        _allPots = 0xFF;
        _potScanCount = 0;
        _paddleDischargeCycles = 0;
        _paddleScanActive = true;
        _paddleChargeCycleCountdown = 114;
        var maximum = (_writeRegisters[0x0F] & 0x04) != 0 ? 229 : 228;
        for (var pot = 0; pot < _paddleThresholds.Length; pot++)
        {
            var mask = (byte)(1 << pot);
            if (_paddleCharge[pot] >= Math.Min(_paddleThresholds[pot], maximum))
            {
                _allPots &= (byte)~mask;
                continue;
            }

            _potentiometers[pot] = 0;
        }
    }

    private void AdvancePaddles(bool paddleChargeTick)
    {
        if ((_writeRegisters[0x0F] & 0x04) != 0)
        {
            AdvancePaddleCounter(229, paddleChargeTick);
            return;
        }

        if (!_paddleScanActive && _paddleDischargeCycles > 0 && --_paddleDischargeCycles == 0)
            Array.Clear(_paddleCharge);
    }

    private void AdvancePaddleScanSlowClock()
    {
        if ((_writeRegisters[0x0F] & 0x04) != 0) return;
        AdvancePaddleCounter(228, advanceCharge: true);
    }

    private void AdvancePaddleCounter(int maximum, bool advanceCharge)
    {
        if (!_paddleScanActive) return;
        if (++_potScanCount > maximum) _potScanCount = maximum;
        for (var pot = 0; pot < _paddleThresholds.Length; pot++)
        {
            var mask = (byte)(1 << pot);
            if ((_allPots & mask) == 0) continue;
            if (advanceCharge && _paddleCharge[pot] < _paddleThresholds[pot]) _paddleCharge[pot]++;
            _potentiometers[pot] = (byte)_potScanCount;
            if (_paddleCharge[pot] >= Math.Min(_paddleThresholds[pot], maximum)) _allPots &= (byte)~mask;
        }

        if (_potScanCount >= maximum)
        {
            _allPots = 0;
            _paddleScanActive = false;
            _paddleDischargeCycles = 33;
        }
    }

    private byte NextRandom()
    {
        if (_initMode) return 0xFF;
        var shortMode = (_writeRegisters[8] & 0x80) != 0;
        var shift = shortMode ? 1 : 9;
        return (byte)(_poly[2] >> shift);
    }

    private void AdvancePolynomials()
    {
        if (_initMode) return;
        var shortMode = (_writeRegisters[8] & 0x80) != 0;
        var width = shortMode ? 9 : 17;
        var feedback = (_poly[2] ^ (_poly[2] >> 5)) & 1;
        _poly[2] = ((_poly[2] >> 1) | (feedback << (width - 1))) & ((1u << width) - 1);
        _poly4Position = (_poly4Position + 1) % Poly4Pattern.Length;
        _poly5Position = _poly5Position == Poly5Pattern.Length - 1 ? 3 : _poly5Position + 1;
    }

    private void AdvanceAudioTimers()
    {
        var audctl = _writeRegisters[8];
        for (var channel = 0; channel < _audioTimerCycles.Length; channel++)
        {
            if (channel >= 2 && IsAsynchronousSerialReceiveEnabled() && !_serialReceiving && !_serialOutputPending && !_serialTransmitting) continue;
            if (_initMode && !IsMachineClocked(channel, audctl)) continue;
            if (--_audioTimerCycles[channel] > 0) continue;
            _audioTimerCycles[channel] = GetAudioPeriod(channel, audctl);

            if (channel == 3 && (_serialReceiving || IsSynchronousSerialReceiveClockedByTimer4())) ClockSerialInput();
            if (channel == 3 && IsSerialOutputClockedByTimer4()) ClockSerialOutput();
            else if (channel == 1 && IsSerialOutputClockedByTimer2()) ClockSerialOutput();

            var control = _writeRegisters[channel * 2 + 1];
            if ((_writeRegisters[0x0F] & 0x08) != 0 && channel <= 1
                && (channel == 1 || ((_writeRegisters[0x0F] & 0x80) == 0 && _serialOutputLine)))
            {
                _twoToneOutput = !_twoToneOutput;
                if (_twoToneResyncFirst == 0) _twoToneResyncFirst = 2;
                else if (_twoToneResyncFirst < 2 && _twoToneResyncSecond == 0) _twoToneResyncSecond = 2;
            }
            if (channel == 2 && (audctl & 0x04) != 0) _highPassLatches[0] = _audioOutputs[0];
            if (channel == 3 && (audctl & 0x02) != 0) _highPassLatches[1] = _audioOutputs[1];
            var poly5Index = (_poly5Position - channel + Poly5Pattern.Length) % Poly5Pattern.Length;
            if (!_initMode && (control & 0x80) == 0 && Poly5Pattern[poly5Index] == '0') continue;
            if ((control & 0x20) != 0)
            {
                _audioOutputs[channel] = !_audioOutputs[channel];
            }
            else
            {
                var noiseBit = !_initMode && ((control & 0x40) != 0
                    ? Poly4Pattern[(_poly4Position - channel + Poly4Pattern.Length) % Poly4Pattern.Length] == '1'
                    : ((_poly[2] >> channel) & 1) == 0);
                _audioOutputs[channel] = noiseBit;
            }
        }
    }

    private bool IsSerialOutputClockedByTimer4() => (_writeRegisters[0x0F] & 0x70) is 0x20 or 0x30 or 0x40 or 0x50;

    private bool IsSerialOutputClockedByTimer2() => (_writeRegisters[0x0F] & 0x70) is 0x60 or 0x70;

    private bool IsAsynchronousSerialReceiveEnabled() => (_writeRegisters[0x0F] & 0x10) != 0;

    private bool IsSynchronousSerialReceiveClockedByTimer4() => (_writeRegisters[0x0F] & 0x70) is 0x20 or 0x60;

    private void AdvanceTwoToneResync()
    {
        var reload = false;
        if (_twoToneResyncFirst > 0 && --_twoToneResyncFirst == 0) reload = true;
        if (_twoToneResyncSecond > 0 && --_twoToneResyncSecond == 0) reload = true;
        if (!reload) return;

        var audctl = _writeRegisters[8];
        for (var channel = 0; channel < 2; channel++)
        {
            var period = GetAudioPeriod(channel, audctl);
            var delayedReload = IsMachineClocked(channel, audctl) ? period + 1 : period - 1;
            _audioTimerCycles[channel] = delayedReload;
            _timerCycles[channel] = delayedReload;
        }
    }

    private void ClockSerialInput()
    {
        if (_serialReceiveBitIndex < 0)
        {
            if (_serialInputLine)
            {
                _serialReceiving = false;
                return;
            }
            _serialReceiveBitIndex = 0;
            _keyStatus &= 0xFD;
            _serialReceiving = true;
            if ((_writeRegisters[0x0F] & 0x70) is 0x00 or 0x20 or 0x30 or 0x50)
                _serialClockOutput = true;
            return;
        }

        if (!_serialReceiveHalfPhase)
        {
            _serialReceiveHalfPhase = true;
            return;
        }

        _serialReceiveHalfPhase = false;
        if (_serialReceiveBitIndex < 8)
        {
            if (_serialInputLine) _serialReceiveShiftRegister |= (byte)(1 << _serialReceiveBitIndex);
            _serialReceiveBitIndex++;
            return;
        }

        if (!_serialInputLine) _keyStatus &= 0x7F;
        ReceiveSerialByte(_serialReceiveShiftRegister);
        _serialReceiving = false;
        _serialReceiveBitIndex = -1;
        _serialReceiveHalfPhase = false;
        _serialReceiveShiftRegister = 0;
        _keyStatus |= 0x02;
    }

    private void ClockSerialOutput()
    {
        _serialClockOutput = !_serialClockOutput;
        if (!_serialClockOutput) return;

        if (!_serialTransmitting)
        {
            if (!_serialOutputPending)
            {
                _irqStatus &= 0xF7;
                return;
            }

            _serialShiftRegister = _serialByteOnLine = _serialOutputData;
            _serialBitsRemaining = 9;
            _serialOutputPending = false;
            _serialTransmitting = true;
            _serialOutputLine = false;
            _irqStatus |= 0x08;
            if (CanLatchInterrupt(4)) _irqStatus &= 0xEF;
            return;
        }

        if (_serialBitsRemaining > 1)
        {
            _serialOutputLine = (_serialShiftRegister & 1) != 0;
            _serialShiftRegister >>= 1;
            _serialBitsRemaining--;
            return;
        }

        if (_serialBitsRemaining == 1)
        {
            _serialOutputLine = true;
            _serialBitsRemaining = 0;
            SerialByteSent?.Invoke(_serialByteOnLine);
            return;
        }

        _serialTransmitting = false;
        _irqStatus &= 0xF7;
        if (_serialOutputPending)
        {
            _serialShiftRegister = _serialByteOnLine = _serialOutputData;
            _serialBitsRemaining = 9;
            _serialOutputPending = false;
            _serialTransmitting = true;
            _serialOutputLine = false;
            _irqStatus |= 0x08;
            if (CanLatchInterrupt(4)) _irqStatus &= 0xEF;
        }
    }

    private short RenderSample()
    {
        var mixedDacDrop = 0d;
        var audctl = _writeRegisters[8];
        for (var channel = 0; channel < 4; channel++)
        {
            var control = _writeRegisters[channel * 2 + 1];
            var volume = control & 0x0F;
            if (volume == 0) continue;
            var high = (control & 0x10) != 0;
            if (!high)
            {
                high = _audioOutputs[channel];
                if (channel < 2)
                {
                    var filterEnabled = (audctl & (channel == 0 ? 0x04 : 0x02)) != 0;
                    high ^= filterEnabled ? _highPassLatches[channel] : true;
                }
            }
            if (high) mixedDacDrop += VolumeDacDropVolts[volume];
        }

        if (_audioFilterSampleRate != SampleRate)
        {
            _audioFilterSampleRate = SampleRate;
            _audioFirstStageDecay = 1 - Math.Exp(-1 / (FirstAmplifierTimeConstantSeconds * SampleRate));
            _audioSecondStageDecay = 1 - Math.Exp(-1 / (SecondAmplifierTimeConstantSeconds * SampleRate));
            _consoleSpeakerDecay = 1 - Math.Exp(-1 / (ConsoleSpeakerCouplingTimeConstantSeconds * SampleRate));
        }

        var normalizedInput = Math.Clamp(mixedDacDrop / MaximumDacDropVolts, 0, 1);
        var amplifiedInput = normalizedInput <= 0.14
            ? 2.171 * normalizedInput
            : 2.171 * (0.14 + (1 - Math.Exp(-2.85 * (normalizedInput - 0.14))) / 2.85);
        var firstStageOutput = amplifiedInput - _audioFirstStageAverage;
        _audioFirstStageAverage += firstStageOutput * _audioFirstStageDecay;
        var consoleSpeakerInput = _consoleSpeakerSource ? 5d : 0;
        var consoleSpeakerHighPass = consoleSpeakerInput - _consoleSpeakerAverage;
        _consoleSpeakerAverage += consoleSpeakerHighPass * _consoleSpeakerDecay;
        var consoleSpeakerOutput = -consoleSpeakerHighPass * ConsoleSpeakerGain / MaximumDacDropVolts;
        var secondStageInput = firstStageOutput + consoleSpeakerOutput;
        var secondStageOutput = secondStageInput - _audioSecondStageAverage;
        _audioSecondStageAverage += secondStageOutput * _audioSecondStageDecay;
        return (short)Math.Clamp((int)Math.Round(-secondStageOutput * short.MaxValue), short.MinValue, short.MaxValue);
    }

    private int GetAudioPeriod(int channel, byte audctl)
    {
        var divisor = _writeRegisters[channel * 2];
        var baseDivider = (audctl & 0x01) != 0 ? 114 : 28;
        var channelFast = channel == 0 && (audctl & 0x40) != 0
            || channel == 2 && (audctl & 0x20) != 0;
        if (channelFast)
        {
            return divisor + 4;
        }

        var joined = channel == 1 && (audctl & 0x10) != 0
            || channel == 3 && (audctl & 0x08) != 0;
        if (!joined)
        {
            return (divisor + 1) * baseDivider;
        }

        var lowChannelFast = channel == 1 && (audctl & 0x40) != 0
            || channel == 3 && (audctl & 0x20) != 0;
        var lowByte = _writeRegisters[channel * 2 - 2];
        var combinedPeriod = divisor << 8 | lowByte;
        return lowChannelFast ? combinedPeriod + 7 : (combinedPeriod + 1) * baseDivider;
    }

    private static bool IsMachineClocked(int channel, byte audctl) => channel switch
    {
        0 => (audctl & 0x40) != 0,
        1 => (audctl & 0x50) == 0x50,
        2 => (audctl & 0x20) != 0,
        3 => (audctl & 0x28) == 0x28,
        _ => false
    };

    private void EmitSample(short sample)
    {
        lock (_ringGate)
        {
            var writeIndex = (_readIndex + _sampleCount) & (RingCapacity - 1);
            _ring[writeIndex] = sample;
            if (_sampleCount == RingCapacity) _readIndex = (_readIndex + 1) & (RingCapacity - 1);
            else _sampleCount++;
            _lastSample = sample;
        }
    }

    public AtariPokeyStateSnapshot CaptureState() => new(
        (byte[])_writeRegisters.Clone(),
        _irqEnable,
        _irqStatus,
        _keyCode,
        _keyStatus,
        _initMode,
        (int[])_timerCycles.Clone(),
        (int[])_audioTimerCycles.Clone(),
        (uint[])_poly.Clone(),
        _poly4Position,
        _poly5Position);

    public void RestoreState(AtariPokeyStateSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        Reset();
        Array.Copy(state.WriteRegisters, _writeRegisters, Math.Min(state.WriteRegisters.Length, _writeRegisters.Length));
        _irqEnable = state.IrqEnable;
        _irqStatus = state.IrqStatus;
        _keyCode = state.KeyCode;
        _keyStatus = state.KeyStatus;
        _initMode = state.InitMode;
        Array.Copy(state.TimerCycles, _timerCycles, Math.Min(state.TimerCycles.Length, _timerCycles.Length));
        Array.Copy(state.AudioTimerCycles, _audioTimerCycles, Math.Min(state.AudioTimerCycles.Length, _audioTimerCycles.Length));
        Array.Copy(state.Poly, _poly, Math.Min(state.Poly.Length, _poly.Length));
        _poly4Position = state.Poly4Position;
        _poly5Position = state.Poly5Position;
    }
}

public sealed record AtariPokeyStateSnapshot(
    byte[] WriteRegisters,
    byte IrqEnable,
    byte IrqStatus,
    byte KeyCode,
    byte KeyStatus,
    bool InitMode,
    int[] TimerCycles,
    int[] AudioTimerCycles,
    uint[] Poly,
    int Poly4Position,
    int Poly5Position);
