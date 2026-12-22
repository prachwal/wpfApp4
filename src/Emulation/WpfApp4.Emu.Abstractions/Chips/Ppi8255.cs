using System.IO;
using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Abstractions.Chips;

/// <summary>8255 PPI: zatrzaski portów A/B/C, słowo sterujące, kolejka kodów klawiatury i liczniki opóźnień.</summary>
public sealed record Ppi8255State(
    byte[] Ports,
    byte Control,
    byte PortCInputs,
    long KeyboardClockLowCycles,
    long IrqDelayCycles,
    bool KeyboardResetPending,
    bool IbfA,
    bool ObfA,
    bool IntrInA,
    bool IntrOutA,
    bool IbfB,
    bool ObfB,
    bool IntrB,
    byte InputLatchA,
    byte InputLatchB,
    byte Inte,
    byte PortAInput,
    byte PortBInput,
    byte[] KeyboardScanCodes,
    bool? KeyboardLatched = null);

// perf-reviewed 2026-12-20: Advance(6) × 10 M, Release best of 5: 10,28 → 10,35 ms, 0 B (stan bez opóźnienia IRQ).
public sealed class Ppi8255 : IPortMapped
{
    public const int KeyboardScanCodeCapacity = 1024;
    /// <summary>Odstęp między kolejnymi kodami klawiatury XT (~1 ms przy 10 kbit/s): następny kod pojawia się dopiero po tym czasie od odczytu poprzedniego.</summary>
    public const int KeyboardInterval = 5_000;
    private readonly Queue<byte> _keyboardScanCodes = new();
    private readonly byte[] _ports = new byte[3];
    private byte _control = 0x9B;
    private byte _portCInputs = 0xFF;
    private readonly bool _ibm5150;
    private readonly bool _xtSwitches;
    private long _keyboardClockLowCycles;
    private long _irqDelayCycles;
    private bool _keyboardResetPending;
    private bool _keyboardLatched;
    // Tryby 1/2 (handshake). Flagi "pełny" dla wyjścia: _obfA/_obfB = true oznacza OBF# = 0 (bajt czeka na ACK).
    private bool _ibfA, _obfA, _intrInA, _intrOutA;
    private bool _ibfB, _obfB, _intrB;
    private byte _inputLatchA, _inputLatchB;
    // Bity INTE (ustawiane tylko przez BSR): 0x04 = INTE_B (PC2), 0x10 = INTE_A2 wejście (PC4), 0x40 = INTE_A1 wyjście (PC6).
    private byte _inte;

    public Ppi8255(bool ibm5150 = false, bool xtSwitches = false)
    {
        _ibm5150 = ibm5150;
        _xtSwitches = xtSwitches;
        Reset();
    }

    public string Name => "Intel 8255 PPI";
    public byte PortAInput { get; set; } = 0xFF;
    public byte PortBInput { get; set; } = 0xFF;
    public int AvailableScanCodeCapacity => KeyboardScanCodeCapacity - _keyboardScanCodes.Count;
    public event Action? ScanCodeConsumed;
    public event Action? KeyboardResetCompleted;
    public event Action<bool>? Timer2GateChanged;

    public bool TryEnqueueKeyScanCodes(ReadOnlySpan<byte> scanCodes)
    {
        if (scanCodes.Length > AvailableScanCodeCapacity) return false;
        var idle = _keyboardScanCodes.Count == 0 && _irqDelayCycles == 0;
        foreach (var scanCode in scanCodes) _keyboardScanCodes.Enqueue(scanCode);
        if (_ibm5150 || _xtSwitches) LatchXtScanCode();
        else if (idle && scanCodes.Length > 0) ScanCodeConsumed?.Invoke();
        return true;
    }

    private void LatchXtScanCode()
    {
        // PB6 releases the keyboard clock; PB7 must release the motherboard latch.
        if (_keyboardLatched || _irqDelayCycles != 0 || (_ports[1] & 0xC0) != 0x40 || _keyboardScanCodes.Count == 0) return;
        _keyboardLatched = true;
        ScanCodeConsumed?.Invoke();
    }

    public void SetPortCInput(int bit, bool high)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bit);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(bit, 8);
        var mask = (byte)(1 << bit);
        var wasHigh = (_portCInputs & mask) != 0;
        _portCInputs = high ? (byte)(_portCInputs | mask) : (byte)(_portCInputs & ~mask);
        if (wasHigh != high) OnPortCEdge(bit, high);
    }

    /// <summary>Linia STB grupy A (PC4, gdy port A jest wejściem w trybie 1 lub 2).</summary>
    public void SetStrobeA(bool high) => SetPortCInput(4, high);
    /// <summary>Linia ACK grupy A (PC6, gdy port A jest wyjściem w trybie 1 lub 2).</summary>
    public void SetAckA(bool high) => SetPortCInput(6, high);
    /// <summary>Linia STB grupy B (PC0, port B wejściowy w trybie 1).</summary>
    public void SetStrobeB(bool high) => SetPortCInput(0, high);
    /// <summary>Linia ACK grupy B (PC0, port B wyjściowy w trybie 1; ta sama linia co STB).</summary>
    public void SetAckB(bool high) => SetPortCInput(0, high);

    public byte In(ushort port) => (port & 3) switch
    {
        0 => PortAUsesInputLatch ? ReadInputLatchA() : ReadPortA(),
        1 => GroupBMode == 1 && PortBInputDir ? ReadInputLatchB() : ReadPort(1, (_control & 0x02) != 0 ? (byte)0xFF : (byte)0, GetPortBInput()),
        2 => ReadPortC(),
        3 => _control,
        _ => 0xFF
    };

    public void Out(ushort port, byte value)
    {
        switch (port & 3)
        {
            case 0:
                _ports[0] = value;
                if (PortAOutputHandshake) { _obfA = true; _intrOutA = false; }
                break;
            case 1:
                var previousGate = Timer2Gate;
                var previousPortB = _ports[1];
                _ports[1] = value;
                if (GroupBMode == 1 && !PortBInputDir) { _obfB = true; _intrB = false; }
                if ((_control & 0x02) == 0 && previousGate != Timer2Gate) Timer2GateChanged?.Invoke(Timer2Gate);
                if ((_ibm5150 || _xtSwitches) && (previousPortB & 0x80) == 0 && (value & 0x80) != 0 && _keyboardLatched)
                {
                    _keyboardScanCodes.TryDequeue(out _);
                    _keyboardLatched = false;
                    if (_keyboardScanCodes.Count > 0) _irqDelayCycles = KeyboardInterval;
                }
                if (_ibm5150 && (value & 0x40) != 0)
                {
                    _keyboardClockLowCycles = 0;
                    if (_keyboardResetPending && (value & 0x80) == 0)
                    {
                        _keyboardResetPending = false;
                        _keyboardScanCodes.Clear();
                        _keyboardScanCodes.Enqueue(0xAA);
                        _irqDelayCycles = 0;
                        _keyboardLatched = _ibm5150 || _xtSwitches;
                        KeyboardResetCompleted?.Invoke();
                    }
                }
                if (_ibm5150 || _xtSwitches) LatchXtScanCode();
                break;
            case 2: _ports[2] = value; break;
            case 3: WriteControl(value); break;
        }
    }

    /// <summary>Migawka portów, słowa sterującego, kolejki klawiatury i liczników opóźnień do zapisu stanu.</summary>
    public Ppi8255State CaptureState() => new(
        (byte[])_ports.Clone(), _control, _portCInputs, _keyboardClockLowCycles, _irqDelayCycles, _keyboardResetPending,
        _ibfA, _obfA, _intrInA, _intrOutA, _ibfB, _obfB, _intrB, _inputLatchA, _inputLatchB, _inte,
        PortAInput, PortBInput, _keyboardScanCodes.ToArray(), _ibm5150 || _xtSwitches ? _keyboardLatched : null);

    /// <summary>Przywraca stan z <see cref="CaptureState"/>. Nie zgłasza zdarzeń (IRQ klawiatury, bramka licznika 2).</summary>
    public void RestoreState(Ppi8255State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(state.Ports);
        ArgumentNullException.ThrowIfNull(state.KeyboardScanCodes);
        if (state.Ports.Length != _ports.Length)
            throw new InvalidDataException($"Stan układu: tablica {nameof(state.Ports)} ma {state.Ports.Length} elementów, oczekiwano {_ports.Length}.");
        if (state.KeyboardScanCodes.Length > KeyboardScanCodeCapacity)
            throw new InvalidDataException("Stan PPI: kolejka klawiatury jest za długa.");
        state.Ports.CopyTo(_ports, 0);
        _control = state.Control;
        _portCInputs = state.PortCInputs;
        _keyboardClockLowCycles = state.KeyboardClockLowCycles;
        _irqDelayCycles = state.IrqDelayCycles;
        _keyboardResetPending = state.KeyboardResetPending;
        _ibfA = state.IbfA;
        _obfA = state.ObfA;
        _intrInA = state.IntrInA;
        _intrOutA = state.IntrOutA;
        _ibfB = state.IbfB;
        _obfB = state.ObfB;
        _intrB = state.IntrB;
        _inputLatchA = state.InputLatchA;
        _inputLatchB = state.InputLatchB;
        _inte = state.Inte;
        PortAInput = state.PortAInput;
        PortBInput = state.PortBInput;
        _keyboardScanCodes.Clear();
        foreach (var scanCode in state.KeyboardScanCodes) _keyboardScanCodes.Enqueue(scanCode);
        _keyboardLatched = (_ibm5150 || _xtSwitches) && (state.KeyboardLatched ??
            (_keyboardScanCodes.Count > 0 && _irqDelayCycles == 0 && (_ports[1] & 0x80) == 0));
    }

    public void Reset()
    {
        var previousGate = Timer2Gate;
        Array.Clear(_ports);
        _control = 0x9B;
        _portCInputs = _ibm5150 ? (byte)0x3F : (byte)0xFF;
        PortAInput = PortBInput = 0xFF;
        _keyboardScanCodes.Clear();
        _keyboardClockLowCycles = 0;
        _irqDelayCycles = 0;
        _keyboardResetPending = false;
        _keyboardLatched = false;
        ClearHandshake();
        if (previousGate != Timer2Gate) Timer2GateChanged?.Invoke(Timer2Gate);
    }

    public void Advance(long cycles)
    {
        if (_irqDelayCycles > 0 && (_irqDelayCycles -= cycles) <= 0)
        {
            _irqDelayCycles = 0;
            if (_ibm5150 || _xtSwitches) LatchXtScanCode();
            else if (_keyboardScanCodes.Count > 0) ScanCodeConsumed?.Invoke();
        }
        // Holding the XT keyboard clock low for at least 20 ms requests its self-test.
        if (_ibm5150 && (_control & 2) == 0 && (_ports[1] & 0x40) == 0 && !_keyboardResetPending)
        {
            _keyboardClockLowCycles += cycles;
            if (_keyboardClockLowCycles >= 95_455) _keyboardResetPending = true;
        }
    }

    /// <summary>Zatrzask wyjściowy portu A.</summary>
    public byte PortA => _ports[0];

    /// <summary>Port B (5150: bit 0 = bramka timera 2, bit 1 = dane głośniczka).</summary>
    public byte PortB => _ports[1];

    /// <summary>Zatrzask wyjściowy portu C.</summary>
    public byte PortC => _ports[2];

    /// <summary>Przełączniki SW1 płyty 5150 (bit 0 = stacja dyskietek, bity 6-7 = liczba stacji − 1).</summary>
    public byte Sw1 { get; set; } = 0x2C;

    private byte ReadPortA()
    {
        if ((_control & 0x10) == 0)
            return _ports[0];
        if (!_ibm5150 && _keyboardScanCodes.Count == 0) return PortAInput;
        if (_ibm5150 && !_xtSwitches && (_ports[1] & 0x80) != 0) return Sw1;
        if (_ibm5150 || _xtSwitches)
            return _keyboardLatched && _keyboardScanCodes.TryPeek(out var latched) ? latched : (byte)0;
        // 5150 PB7 selects motherboard switches on port A: CGA 80 columns,
        // 64 KiB motherboard RAM, no FPU or floppy controller. SW2 supplies 576 KiB expansion.
        if (!_keyboardScanCodes.TryDequeue(out var scanCode)) return _ibm5150 ? (byte)0 : PortAInput;
        if (_keyboardScanCodes.Count > 0) _irqDelayCycles = KeyboardInterval;
        return scanCode;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte ReadPort(int index, byte inputMask, byte inputValue = 0xFF) =>
        (byte)((_ports[index] & ~inputMask) | (inputValue & inputMask));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte GetPortBInput() => _ibm5150
        ? (_control & 0x02) != 0 ? (byte)0xFF : (byte)0x00
        : (_control & 0x02) != 0 ? PortBInput : (byte)0x00;

    private bool Timer2Gate
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (_control & 0x02) != 0 || (_ports[1] & 0x01) != 0;
    }

    private int GroupAMode
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (_control & 0x40) != 0 ? 2 : (_control & 0x20) != 0 ? 1 : 0;
    }

    private int GroupBMode
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (_control & 0x04) != 0 ? 1 : 0;
    }

    private bool PortAInputDir
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (_control & 0x10) != 0;
    }

    private bool PortBInputDir
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (_control & 0x02) != 0;
    }

    private bool PortAUsesInputLatch
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => GroupAMode == 2 || (GroupAMode == 1 && PortAInputDir);
    }

    private bool PortAOutputHandshake
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => GroupAMode == 2 || (GroupAMode == 1 && !PortAInputDir);
    }

    private void ClearHandshake()
    {
        _ibfA = _obfA = _intrInA = _intrOutA = false;
        _ibfB = _obfB = _intrB = false;
        _inputLatchA = _inputLatchB = 0;
        _inte = 0;
    }

    private byte ReadInputLatchA()
    {
        _ibfA = false;
        _intrInA = false;
        return _inputLatchA;
    }

    private byte ReadInputLatchB()
    {
        _ibfB = false;
        _intrB = false;
        return _inputLatchB;
    }

    /// <summary>Port C: bity wyjściowe/wejściowe trybu 0, a w trybach 1–2 linie handshake nadpisują swoje bity statusu.</summary>
    // perf-reviewed 2026-12-21: Release, best of seven, 5M IBM5150 mode 0 reads: 44.46 -> 34.52 ms, 0 B.
    private byte ReadPortC() => ReadPortC(_portCInputs);

    /// <summary>Odczytuje port C z podanym stanem wejść bez generowania zboczy handshake.</summary>
    public byte ReadPortC(byte input)
    {
        var handshakeInputs = input;
        if (_ibm5150)
        {
            var switches = _xtSwitches
                ? (byte)((_ports[1] & 0x08) != 0 ? Sw1 >> 4 : Sw1 & 0x0F)
                : (byte)((_ports[1] & 4) != 0 ? 2 : 1);
            input = (byte)((input & 0xF0) | switches);
        }
        var value = ReadPort(2, PortCInputMask, input);
        if (GroupAMode != 0) value = ApplyGroupA(value, handshakeInputs);
        if (GroupBMode == 1) value = ApplyGroupB(value, handshakeInputs);
        return value;
    }

    // Grupa A w trybie 1: PC3 = INTR, PC4 = STB, PC5 = IBF (wejście) lub PC6 = ACK, PC7 = OBF# (wyjście); tryb 2: wszystkie.
    private byte ApplyGroupA(byte value, byte input)
    {
        byte mask = 0x08;
        int status = _intrInA || _intrOutA ? 0x08 : 0;
        if (GroupAMode == 2 || PortAInputDir)
        {
            mask |= 0x30;
            status |= (input & 0x10) | (_ibfA ? 0x20 : 0);
        }
        if (GroupAMode == 2 || !PortAInputDir)
        {
            mask |= 0xC0;
            status |= (input & 0x40) | (_obfA ? 0 : 0x80);
        }
        return (byte)((value & ~mask) | (status & mask));
    }

    // Grupa B w trybie 1: PC0 = STB lub ACK, PC1 = IBF lub OBF#, PC2 = INTR.
    private byte ApplyGroupB(byte value, byte input)
    {
        var inputB = PortBInputDir;
        int status = (input & 0x01)
            | (inputB ? (_ibfB ? 0x02 : 0) : (_obfB ? 0 : 0x02))
            | (_intrB ? 0x04 : 0);
        const byte mask = 0x07;
        return (byte)((value & ~mask) | (status & mask));
    }

    private void OnPortCEdge(int bit, bool high)
    {
        if (bit == 4 && PortAUsesInputLatch) StrobeInputA(high);
        else if (bit == 6 && PortAOutputHandshake) AckOutputA(high);
        else if (bit == 0 && GroupBMode == 1)
        {
            if (PortBInputDir) StrobeInputB(high);
            else AckOutputB(high);
        }
    }

    // STB opadający ładuje wejście do zatrzasku i ustawia IBF; narastający przy IBF i INTE daje INTR.
    private void StrobeInputA(bool high)
    {
        if (!high)
        {
            _inputLatchA = PortAInput;
            _ibfA = true;
        }
        else if (_ibfA && (_inte & 0x10) != 0) _intrInA = true;
    }

    // ACK opadający zwalnia OBF# (bajt odebrany); narastający przy zwolnionym buforze i INTE daje INTR.
    private void AckOutputA(bool high)
    {
        if (!high) _obfA = false;
        else if (!_obfA && (_inte & 0x40) != 0) _intrOutA = true;
    }

    private void StrobeInputB(bool high)
    {
        if (!high)
        {
            _inputLatchB = PortBInput;
            _ibfB = true;
        }
        else if (_ibfB && (_inte & 0x04) != 0) _intrB = true;
    }

    private void AckOutputB(bool high)
    {
        if (!high) _obfB = false;
        else if (!_obfB && (_inte & 0x04) != 0) _intrB = true;
    }

    private byte PortCInputMask
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (byte)((((_control >> 3) & 1) != 0 ? 0xF0 : 0) | ((_control & 1) != 0 ? 0x0F : 0));
    }

    private void WriteControl(byte value)
    {
        if ((value & 0x80) != 0)
        {
            var previousGate = Timer2Gate;
            _control = value;
            Array.Clear(_ports);
            ClearHandshake();
            if (previousGate != Timer2Gate) Timer2GateChanged?.Invoke(Timer2Gate);
            return;
        }

        var bit = (value >> 1) & 7;
        var mask = (byte)(1 << bit);
        _ports[2] = (value & 1) != 0 ? (byte)(_ports[2] | mask) : (byte)(_ports[2] & ~mask);
        if (bit is 2 or 4 or 6) _inte = (value & 1) != 0 ? (byte)(_inte | mask) : (byte)(_inte & ~mask);
    }
}
