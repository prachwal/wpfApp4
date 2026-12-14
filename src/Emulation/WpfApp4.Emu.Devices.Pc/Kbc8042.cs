using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Pc;

public sealed record Kbc8042ScheduledByte(long DueCycles, byte Value);

public sealed record Kbc8042State(
    int Version,
    byte[] OutputQueue, byte[] AuxiliaryQueue, Kbc8042ScheduledByte[] Scheduled,
    bool OutputIsAux, bool ExpectAuxByte, bool ExpectAuxParameter,
    long ElapsedCycles, long NextOutputDueCycles,
    byte CommandByte, byte OutputPort, byte OutputBuffer, byte InputPort,
    bool OutputBufferFull, bool InputBufferFull, bool SystemFlag, bool CommandPortWritten,
    bool ExpectCommandByte, bool ExpectOutputPort, bool ExpectKeyboardOutput, bool LoadingPassword,
    bool PasswordInstalled, bool SecurityEnabled, bool KeyboardDisabled, bool AuxiliaryDisabled,
    byte LastOutput, byte KeyboardScanSet, byte LedState, byte Typematic, byte KeyboardParameter,
    bool ExpectKeyboardParameter, bool ScanningEnabled, bool ControllerSelfTestPending, long ControllerSelfTestDelayCycles,
    bool MouseAttached, bool MouseStreaming, bool MouseRemote, bool MouseScaling21, byte MouseResolution,
    byte MouseSampleRate, byte MouseAuxCommand, int MouseDx, int MouseDy, byte MouseButtons, byte MouseReportedButtons,
    bool HasPendingHostMouse, int PendingMouseDx, int PendingMouseDy, byte PendingMouseButtons,
    string? LastRejectReason);

// perf-reviewed 2026-12-05: In/Out/Advance bez alokacji (kolejki i lista reużywane, bez LINQ i lambd); DrainHostMouse() uses a single volatile flag check on the idle hot path with zero allocations and zero locking when no host pointer event arrived.
public sealed class Kbc8042(Action? requestIrq1 = null, Action? clearIrq1 = null, Action? requestIrq12 = null, Action? clearIrq12 = null) : IPortMapped
{
    private static readonly Dictionary<byte, byte> Set2ToSet1 = new Dictionary<byte, byte>
    {
        [0x76]=0x01,[0x16]=0x02,[0x1E]=0x03,[0x26]=0x04,[0x25]=0x05,[0x2E]=0x06,[0x36]=0x07,[0x3D]=0x08,[0x3E]=0x09,[0x46]=0x0A,[0x45]=0x0B,
        [0x5A]=0x1C,[0x66]=0x0E,[0x0D]=0x0F,[0x29]=0x39,[0x4E]=0x0C,[0x55]=0x0D,[0x0E]=0x29,[0x5D]=0x2B,[0x54]=0x1A,[0x5B]=0x1B,[0x4C]=0x27,[0x52]=0x28,[0x41]=0x33,[0x49]=0x34,[0x4A]=0x35,
        [0x1C]=0x1E,[0x32]=0x30,[0x21]=0x2E,[0x23]=0x20,[0x24]=0x12,[0x2B]=0x21,[0x34]=0x22,[0x33]=0x23,[0x43]=0x17,[0x3B]=0x24,[0x42]=0x25,[0x4B]=0x26,[0x3A]=0x32,[0x31]=0x31,[0x44]=0x18,[0x4D]=0x19,[0x15]=0x10,[0x2D]=0x13,[0x1B]=0x1F,[0x2C]=0x14,[0x3C]=0x16,[0x2A]=0x2F,[0x1D]=0x11,[0x22]=0x2D,[0x35]=0x15,[0x1A]=0x2C,
        [0x12]=0x2A,[0x59]=0x36,[0x14]=0x1D,[0x11]=0x38,[0x58]=0x3A,[0x05]=0x3B,[0x06]=0x3C,[0x04]=0x3D,[0x0C]=0x3E,[0x03]=0x3F,[0x0B]=0x40,[0x83]=0x41,[0x0A]=0x42,[0x01]=0x43,[0x09]=0x44,[0x78]=0x57,[0x07]=0x58,[0x77]=0x45,[0x7E]=0x46,
        [0x70]=0x52,[0x71]=0x53,[0x6C]=0x47,[0x69]=0x4F,[0x7D]=0x49,[0x7A]=0x51,[0x75]=0x48,[0x72]=0x50,[0x6B]=0x4B,[0x74]=0x4D
    };
    private readonly Queue<byte> _outputQueue = new();
    private readonly Queue<byte> _auxQueue = new();
    private bool _outputIsAux;
    private bool _expectAuxByte;
    private bool _expectAuxParameter;
    private const long AckDelayCycles = 2_000;
    // ok. 1 ms przy 10 MHz: odstęp między bajtami klawiatury AT
    private const long OutputByteGapCycles = 10_000;
    private long _nextOutputDueCycles;
    private const long BatDelayCycles = 3_000_000;
    private readonly List<(long Due, byte Value)> _scheduled = [];
    private long _elapsedCycles;
    private byte _commandByte;
    private byte _outputPort = 1;
    private byte _outputBuffer = 0xAA;
    private byte _inputPort = 0xFF;
    private bool _outputBufferFull = true;
    private bool _inputBufferFull;
    private bool _systemFlag;
    private bool _commandPortWritten;
    private bool _expectCommandByte;
    private bool _expectOutputPort;
    private bool _expectKeyboardOutput;
    private bool _loadingPassword;
    private bool _passwordInstalled;
    private bool _securityEnabled;
    private bool _keyboardDisabled;
    private bool _auxiliaryDisabled;
    private byte _lastOutput = 0xAA;
    private byte _keyboardScanSet = 2;
    private byte _ledState;
    private byte _typematic = 0x2B;
    private byte _keyboardParameter;
    private bool _expectKeyboardParameter;
    private bool _scanningEnabled = true;
    private bool _controllerSelfTestPending;
    private long _controllerSelfTestDelayCycles;

    // Mysz PS/2 (port pomocniczy). Wartości po resecie: strumień wyłączony, 100 próbek/s, rozdzielczość 4 zliczenia/mm, skalowanie 1:1.
    private volatile bool _mouseStreaming;
    private volatile bool _mouseRemote;
    private volatile bool _mouseAttached;
    private bool _mouseScaling21;
    private byte _mouseResolution = 2;
    private byte _mouseSampleRate = 100;
    private byte _mouseAuxCommand;
    private int _mouseDx;
    private int _mouseDy;
    private byte _mouseButtons;
    private byte _mouseReportedButtons;
    private readonly Lock _mouseGate = new();
    private volatile bool _hasPendingHostMouse;
    private int _pendingMouseDx, _pendingMouseDy;
    private byte _pendingMouseButtons;

    /// <summary>
    /// Czy do portu pomocniczego jest podłączona mysz hosta (kafelek ps2mouse). Przy false 8042 nadal odpowiada ACK-iem na D4h
    /// (BIOS Bochs w INT 15h/C2h czeka w nieskończonej pętli na bajt z portu 60h, gdy mysz milczy), ale mysz nigdy nie wysyła ruchu
    /// i nie zgłasza IRQ12: sterownik widzi nieruchome urządzenie, a BIOS nie wisi.
    /// </summary>
    public bool MouseAttached { get => _mouseAttached; set => _mouseAttached = value; }

    public bool IsMouseReporting => _mouseAttached && (_mouseStreaming || _mouseRemote);

    public string Name => "Intel 8042 keyboard controller";
    public bool A20Enabled => (_outputPort & 2) != 0;
    public bool KeyboardDisabled => _keyboardDisabled;
    public bool AuxiliaryDisabled => _auxiliaryDisabled;
    public bool SecurityEnabled => _securityEnabled;
    public byte CommandByte => _commandByte;
    public int BufferedOutputCount => _outputQueue.Count + (_outputBufferFull ? 1 : 0);
    public byte LedState => _ledState;
    public byte Typematic => _typematic;
    public byte KeyboardScanSet => _keyboardScanSet;
    public event Action? ResetRequested;
    /// <summary>Bajt faktycznie odebrany z portu 60h (OBF był 1); ponowny odczyt zatrzasku nie wywołuje zdarzenia.</summary>
    public event Action<byte>? OutputByteRead;
    /// <summary>Powód ostatniego odrzucenia TrySendKey/TrySendKeyTap (null, gdy przyjęto).</summary>
    public string? LastRejectReason { get; private set; }
    public IReadOnlyList<PortRange> Ports { get; } = [new(0x60, 0x60), new(0x64, 0x64)];

    public Kbc8042State CaptureState()
    {
        int index = 0;
        Kbc8042ScheduledByte[] scheduled = new Kbc8042ScheduledByte[_scheduled.Count];
        foreach ((long due, byte value) in _scheduled) scheduled[index++] = new Kbc8042ScheduledByte(due, value);
        int pendingDx, pendingDy;
        byte pendingButtons;
        bool hasPendingMouse;
        lock (_mouseGate)
        {
            pendingDx = _pendingMouseDx;
            pendingDy = _pendingMouseDy;
            pendingButtons = _pendingMouseButtons;
            hasPendingMouse = _hasPendingHostMouse;
        }

        return new Kbc8042State(
            1, _outputQueue.ToArray(), _auxQueue.ToArray(), scheduled,
            _outputIsAux, _expectAuxByte, _expectAuxParameter, _elapsedCycles, _nextOutputDueCycles,
            _commandByte, _outputPort, _outputBuffer, _inputPort,
            _outputBufferFull, _inputBufferFull, _systemFlag, _commandPortWritten,
            _expectCommandByte, _expectOutputPort, _expectKeyboardOutput, _loadingPassword,
            _passwordInstalled, _securityEnabled, _keyboardDisabled, _auxiliaryDisabled,
            _lastOutput, _keyboardScanSet, _ledState, _typematic, _keyboardParameter,
            _expectKeyboardParameter, _scanningEnabled, _controllerSelfTestPending, _controllerSelfTestDelayCycles,
            MouseAttached, _mouseStreaming, _mouseRemote, _mouseScaling21, _mouseResolution,
            _mouseSampleRate, _mouseAuxCommand, _mouseDx, _mouseDy, _mouseButtons, _mouseReportedButtons,
            hasPendingMouse, pendingDx, pendingDy, pendingButtons, LastRejectReason);
    }

    public static void ValidateState(Kbc8042State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != 1 || state.OutputQueue is null || state.AuxiliaryQueue is null || state.Scheduled is null
            || state.OutputQueue.Length > 16 || state.ElapsedCycles < 0 || state.NextOutputDueCycles < 0
            || (state.OutputPort & 0xFC) != 0 || state.KeyboardScanSet > 3 || state.LedState > 7
            || state.KeyboardParameter is not (0 or 0xED or 0xF0 or 0xF3)
            || state.MouseResolution > 3 || state.MouseAuxCommand is not (0 or 0xE8 or 0xF3)
            || (state.MouseButtons & 0xF8) != 0 || (state.MouseReportedButtons & 0xF8) != 0
            || (state.PendingMouseButtons & 0xF8) != 0
            || state.PendingMouseDx is < short.MinValue or > short.MaxValue
            || state.PendingMouseDy is < short.MinValue or > short.MaxValue
            || (state.ControllerSelfTestPending && state.ControllerSelfTestDelayCycles <= 0)
            || (!state.ControllerSelfTestPending && state.ControllerSelfTestDelayCycles > 0))
            throw new InvalidDataException("Stan KBC 8042 zawiera nieprawidłowe kolejki, liczniki lub zatrzaski.");

        foreach (Kbc8042ScheduledByte item in state.Scheduled)
            if (item is null || item.DueCycles < 0)
                throw new InvalidDataException("Stan KBC 8042 zawiera nieprawidłowy zaplanowany bajt.");
    }

    public void RestoreState(Kbc8042State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidateState(state);
        _outputQueue.Clear();
        foreach (byte value in state.OutputQueue) _outputQueue.Enqueue(value);
        _auxQueue.Clear();
        foreach (byte value in state.AuxiliaryQueue) _auxQueue.Enqueue(value);
        _scheduled.Clear();
        foreach (Kbc8042ScheduledByte item in state.Scheduled) _scheduled.Add((item.DueCycles, item.Value));
        _outputIsAux = state.OutputIsAux;
        _expectAuxByte = state.ExpectAuxByte;
        _expectAuxParameter = state.ExpectAuxParameter;
        _elapsedCycles = state.ElapsedCycles;
        _nextOutputDueCycles = state.NextOutputDueCycles;
        _commandByte = state.CommandByte;
        _outputPort = state.OutputPort;
        _outputBuffer = state.OutputBuffer;
        _inputPort = state.InputPort;
        _outputBufferFull = state.OutputBufferFull;
        _inputBufferFull = state.InputBufferFull;
        _systemFlag = state.SystemFlag;
        _commandPortWritten = state.CommandPortWritten;
        _expectCommandByte = state.ExpectCommandByte;
        _expectOutputPort = state.ExpectOutputPort;
        _expectKeyboardOutput = state.ExpectKeyboardOutput;
        _loadingPassword = state.LoadingPassword;
        _passwordInstalled = state.PasswordInstalled;
        _securityEnabled = state.SecurityEnabled;
        _keyboardDisabled = state.KeyboardDisabled;
        _auxiliaryDisabled = state.AuxiliaryDisabled;
        _lastOutput = state.LastOutput;
        _keyboardScanSet = state.KeyboardScanSet;
        _ledState = state.LedState;
        _typematic = state.Typematic;
        _keyboardParameter = state.KeyboardParameter;
        _expectKeyboardParameter = state.ExpectKeyboardParameter;
        _scanningEnabled = state.ScanningEnabled;
        _controllerSelfTestPending = state.ControllerSelfTestPending;
        _controllerSelfTestDelayCycles = state.ControllerSelfTestDelayCycles;
        MouseAttached = state.MouseAttached;
        _mouseStreaming = state.MouseStreaming;
        _mouseRemote = state.MouseRemote;
        _mouseScaling21 = state.MouseScaling21;
        _mouseResolution = state.MouseResolution;
        _mouseSampleRate = state.MouseSampleRate;
        _mouseAuxCommand = state.MouseAuxCommand;
        _mouseDx = state.MouseDx;
        _mouseDy = state.MouseDy;
        _mouseButtons = state.MouseButtons;
        _mouseReportedButtons = state.MouseReportedButtons;
        lock (_mouseGate)
        {
            _hasPendingHostMouse = state.HasPendingHostMouse;
            _pendingMouseDx = state.PendingMouseDx;
            _pendingMouseDy = state.PendingMouseDy;
            _pendingMouseButtons = state.PendingMouseButtons;
        }
        LastRejectReason = state.LastRejectReason;
    }

    public byte In(ushort port) => port switch
    {
        0x60 => ReadOutputBuffer(),
        0x64 => ReadStatus(),
        _ => 0xFF
    };

    public void Out(ushort port, byte value)
    {
        if (port is not (0x60 or 0x64)) return;
        _inputBufferFull = true;
        if (port == 0x64) WriteCommand(value);
        else WriteData(value);
    }

    public void Reset()
    {
        _commandByte = 0;
        _outputPort = 1;
        _outputBuffer = 0xAA;
        _inputPort = 0xFF;
        _outputBufferFull = true;
        _inputBufferFull = false;
        _systemFlag = false;
        _commandPortWritten = false;
        _expectCommandByte = false;
        _expectOutputPort = false;
        _expectKeyboardOutput = false;
        _loadingPassword = false;
        _passwordInstalled = false;
        _securityEnabled = false;
        _keyboardDisabled = false;
        _auxiliaryDisabled = false;
        _outputQueue.Clear();
        _auxQueue.Clear();
        _outputIsAux = _expectAuxByte = _expectAuxParameter = false;
        ResetMouse();
        _mouseButtons = 0;
        _mouseReportedButtons = 0;
        lock (_mouseGate)
        {
            _pendingMouseDx = _pendingMouseDy = 0;
            _pendingMouseButtons = 0;
            _hasPendingHostMouse = false;
        }
        _lastOutput = 0xAA;
        _keyboardScanSet = 2;
        _ledState = 0;
        _typematic = 0x2B;
        _keyboardParameter = 0;
        _expectKeyboardParameter = false;
        _scanningEnabled = true;
        _controllerSelfTestPending = false;
        _controllerSelfTestDelayCycles = 0;
        _scheduled.Clear();
        _nextOutputDueCycles = 0;
    }

    private void ScheduleOutput(byte value, long delayCycles) => _scheduled.Add((_elapsedCycles + delayCycles, value));

    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        _inputBufferFull = false;
        _elapsedCycles += cycles;
        while (_scheduled.Count > 0 && _scheduled[0].Due <= _elapsedCycles)
        {
            QueueOutput(_scheduled[0].Value, irq: true);
            _scheduled.RemoveAt(0);
        }
        if (!_outputBufferFull && _outputQueue.Count > 0 && _elapsedCycles >= _nextOutputDueCycles) PumpOutput();
        DrainHostMouse();
        FlushMouseMotion();
        PumpAux();
        if (!_controllerSelfTestPending) return;
        _controllerSelfTestDelayCycles -= cycles;
        if (_controllerSelfTestDelayCycles > 0) return;
        _controllerSelfTestPending = false;
        QueueOutput(0x55);
    }

    public void SetInputPort(byte value) => _inputPort = value;

    /// <summary>Reset systemowy (impuls FEh): klawiatura przechodzi BAT i wysyła AAh; stan kontrolera (A20, bajt komend) zostaje.</summary>
    public void SignalKeyboardBat()
    {
        _outputQueue.Clear();
        _scheduled.Clear();
        _outputBufferFull = false;
        QueueOutput(0xAA, irq: true);
    }

    private string? KeyboardBlockReason() => _keyboardDisabled ? "klawiatura wyłączona" : !_scanningEnabled || _keyboardScanSet != 2 ? "skaner wyłączony" : null;

    public bool TrySendKey(byte set2Code, bool pressed, bool extended = false)
    {
        LastRejectReason = KeyboardBlockReason();
        if (LastRejectReason is not null) return false;
        Span<byte> sequence = stackalloc byte[3];
        var length = 0;
        if (extended) sequence[length++] = 0xE0;
        if (!pressed) sequence[length++] = 0xF0;
        sequence[length++] = set2Code;
        if ((_commandByte & 0x40) != 0)
        {
            if (!Set2ToSet1.TryGetValue(set2Code, out var translated)) { LastRejectReason = "brak tłumaczenia set 1"; return false; }
            length = 0;
            if (extended) sequence[length++] = 0xE0;
            sequence[length++] = pressed ? translated : (byte)(translated | 0x80);
        }
        if (BufferedOutputCount + length > 16) { LastRejectReason = "bufor 8042 pełny"; return false; }
        LastRejectReason = null;
        for (var i = 0; i < length; i++) QueueOutput(sequence[i], irq: true);
        return true;
    }

    public bool TrySendKeyTap(byte set2Code, bool extended = false, bool shifted = false, bool control = false)
    {
        LastRejectReason = KeyboardBlockReason();
        if (LastRejectReason is not null) return false;
        Span<byte> sequence = stackalloc byte[10];
        var length = 0;
        if (control) AppendKey(sequence, ref length, 0x14, pressed: true, extended: false);
        if (shifted) AppendKey(sequence, ref length, 0x12, pressed: true, extended: false);
        AppendKey(sequence, ref length, set2Code, pressed: true, extended);
        AppendKey(sequence, ref length, set2Code, pressed: false, extended);
        if (shifted) AppendKey(sequence, ref length, 0x12, pressed: false, extended: false);
        if (control) AppendKey(sequence, ref length, 0x14, pressed: false, extended: false);
        if (BufferedOutputCount + length > 16) { LastRejectReason = "bufor 8042 pełny"; return false; }
        LastRejectReason = null;
        for (var i = 0; i < length; i++) QueueOutput(sequence[i], irq: true);
        return true;
    }

    private void AppendKey(Span<byte> sequence, ref int length, byte set2Code, bool pressed, bool extended)
    {
        if (extended) sequence[length++] = 0xE0;
        if ((_commandByte & 0x40) != 0)
        {
            if (!Set2ToSet1.TryGetValue(set2Code, out var translated)) throw new InvalidOperationException($"Missing set 2 translation for {set2Code:X2}.");
            sequence[length++] = pressed ? translated : (byte)(translated | 0x80);
        }
        else
        {
            if (!pressed) sequence[length++] = 0xF0;
            sequence[length++] = set2Code;
        }
    }

    // Bit 4 statusu to "keyboard inhibit" z wejścia P1 bit 7 (0 = zablokowana klawiatura, 1 = odblokowana),
    // a nie bit wyłączenia interfejsu z bajtu komend (AD/AE go nie zmieniają).
    private byte ReadStatus() => (byte)((_outputBufferFull ? 1 : 0) | (_inputBufferFull ? 2 : 0) | (_systemFlag ? 4 : 0) | (_commandPortWritten ? 8 : 0) | (_outputBufferFull && _outputIsAux ? 0x20 : 0) | ((_inputPort & 0x80) != 0 ? 0x10 : 0));

    private byte ReadOutputBuffer()
    {
        // Port 60h to zatrzask: ponowny odczyt przy pustym buforze (OBF=0) zwraca ten sam bajt. Gra, która w INT 9 czyta 60h
        // i potem woła handler BIOS (Prince of Persia), inaczej oddawała BIOS-owi FFh i klawisz nie trafiał do bufora INT 16h.
        if (!_outputBufferFull) return _outputBuffer;
        _outputBufferFull = false;
        var wasAux = _outputIsAux;
        _outputIsAux = false;
        var value = _outputBuffer;
        // Następny bajt z kolejki (np. drugi bajt strzałki E0 4B) wchodzi do bufora po odstępie, jak z klawiatury, a nie od razu:
        // inaczej handler INT 9 wywołujący BIOS zabiera bajty, które gra miała przeczytać sama.
        _nextOutputDueCycles = _elapsedCycles + OutputByteGapCycles;
        // Linia IRQ1 jest poziomowa: po odczycie pustego bufora przestaje zgłaszać przerwanie (bez tego PIC trzyma zaległe IRQ1).
        if (!_outputBufferFull) { if (wasAux) clearIrq12?.Invoke(); else clearIrq1?.Invoke(); }
        OutputByteRead?.Invoke(value);
        return value;
    }

    private void QueueOutput(byte value, bool irq = false)
    {
        // Bajty czekające w kolejce idą przed nowym, nawet gdy bufor wyjściowy jest już pusty (PumpOutput czeka na odstęp):
        // inaczej nowy bajt wyprzedza kolejkę i kody klawiszy przychodzą w złej kolejności.
        if (_outputBufferFull || _outputQueue.Count > 0)
        {
            if (BufferedOutputCount < 16) _outputQueue.Enqueue(value);
            return;
        }
        _outputBuffer = value;
        _outputIsAux = false;
        _lastOutput = value;
        _outputBufferFull = true;
        if (irq && (_commandByte & 1) != 0) requestIrq1?.Invoke();
    }

    private void PumpOutput()
    {
        if (_outputBufferFull || _outputQueue.Count == 0) return;
        _outputBuffer = _outputQueue.Dequeue();
        _outputIsAux = false;
        _lastOutput = _outputBuffer;
        _outputBufferFull = true;
        if ((_commandByte & 1) != 0) requestIrq1?.Invoke();
    }

    private void WriteCommand(byte command)
    {
        _commandPortWritten = true;
        _expectCommandByte = false;
        _expectOutputPort = false;
        _expectKeyboardOutput = false;
        _expectAuxByte = false;
        _loadingPassword = false;
        switch (command)
        {
            case 0x20: QueueOutput(_commandByte); break;
            case 0x60: _expectCommandByte = true; break;
            case 0xA4: QueueOutput(_passwordInstalled ? (byte)0xFA : (byte)0xF1); break;
            case 0xA5: _loadingPassword = true; _expectKeyboardOutput = true; break;
            case 0xA6: _securityEnabled = true; break;
            case 0xA7: _commandByte |= 0x20; _auxiliaryDisabled = true; break;
            case 0xA8: _commandByte &= 0xDF; _auxiliaryDisabled = false; break;
            case 0xA9: QueueOutput(0); break;
            case 0xAA:
                _commandByte = 0x70;
                _outputPort |= 0x02;
                _keyboardDisabled = true;
                _auxiliaryDisabled = true;
                _systemFlag = true;
                _expectCommandByte = false;
                _expectOutputPort = false;
                _expectKeyboardOutput = false;
                _expectKeyboardParameter = false;
                _outputQueue.Clear();
                _outputBufferFull = false;
                _controllerSelfTestPending = true;
                _controllerSelfTestDelayCycles = 60_000;
                break;
            case 0xAB: QueueOutput(0); break;
            case 0xAD: _commandByte |= 0x10; _keyboardDisabled = true; break;
            case 0xAE: _commandByte &= 0xEF; _keyboardDisabled = false; break;
            case 0xC0: QueueOutput(_inputPort); break;
            case 0xD0: QueueOutput(_outputPort); break;
            case 0xD1: _expectOutputPort = true; break;
            case 0xD2: _expectKeyboardOutput = true; break;
            case 0xD4: _expectAuxByte = true; break;
            case 0xDD: _outputPort &= 0xFD; break;
            case 0xDF: _outputPort |= 0x02; break;
            // Test inputs: T0 to linia zegara klawiatury (przy wyłączonym interfejsie 8042 trzyma ją w 0), T1 to linia danych.
            case 0xE0: QueueOutput((byte)(0x02 | (_keyboardDisabled ? 0 : 0x01))); break;
            default:
                if ((command & 0xF0) == 0xF0) PulseOutputPort((byte)(command & 0x0F));
                break;
        }
    }

    private void WriteData(byte value)
    {
        _commandPortWritten = false;
        if (_expectCommandByte)
        {
            _commandByte = value;
            _expectCommandByte = false;
            _keyboardDisabled = (value & 0x10) != 0;
            _auxiliaryDisabled = (value & 0x20) != 0;
        }
        else if (_expectOutputPort)
        {
            _expectOutputPort = false;
            WriteOutputPort(value);
        }
        else if (_expectAuxByte)
        {
            _expectAuxByte = false;
            ProcessAuxByte(value);
        }
        else if (_expectKeyboardOutput)
        {
            if (_loadingPassword && value == 0)
            {
                _passwordInstalled = true;
                _loadingPassword = false;
                _expectKeyboardOutput = false;
            }
            else if (_loadingPassword) _expectKeyboardOutput = true;
            else
            {
                _expectKeyboardOutput = false;
                QueueOutput(value, irq: true);
            }
        }
        else if (_expectKeyboardParameter)
        {
            _expectKeyboardParameter = false;
            switch (_keyboardParameter)
            {
                case 0xED: _ledState = (byte)(value & 7); QueueOutput(0xFA, irq: true); break;
                case 0xF0:
                    if (value == 0) { QueueOutput(0xFA, irq: true); QueueOutput(_keyboardScanSet, irq: true); }
                    else if (value <= 3) { _keyboardScanSet = value; QueueOutput(0xFA, irq: true); }
                    else QueueOutput(0xFE, irq: true);
                    break;
                case 0xF3: _typematic = value; QueueOutput(0xFA, irq: true); break;
            }
        }
        else ProcessKeyboardCommand(value);
    }

    private void ProcessKeyboardCommand(byte command)
    {
        switch (command)
        {
            case 0xED: case 0xF0: case 0xF3:
                _keyboardParameter = command; _expectKeyboardParameter = true; QueueOutput(0xFA, irq: true); break;
            case 0xF2: QueueOutput(0xFA, irq: true); QueueOutput(0xAB, irq: true); QueueOutput(0x83, irq: true); break;
            case 0xF4: _scanningEnabled = true; QueueOutput(0xFA, irq: true); break;
            case 0xF5: _scanningEnabled = false; QueueOutput(0xFA, irq: true); break;
            case 0xF6: _scanningEnabled = true; _keyboardScanSet = 2; _ledState = 0; _typematic = 0x2B; QueueOutput(0xFA, irq: true); break;
            case 0xFE: QueueOutput(_lastOutput, irq: true); break;
            case 0xFD: QueueOutput(0xAA, irq: true); break;
            case 0xFF:
                // ACK po krótkiej chwili, a BAT (AAh) po ok. 0,5 s, jak prawdziwa klawiatura: BIOS czyta ACK od razu, AAh dopiero w obsłudze IRQ1.
                ScheduleOutput(0xFA, AckDelayCycles); _keyboardScanSet = 2; _ledState = 0; _typematic = 0x2B;
                ScheduleOutput(0xAA, BatDelayCycles); break;
            default: QueueOutput(0xFE, irq: true); break;
        }
    }

    /// <summary>
    /// Mysz PS/2 na porcie pomocniczym (komenda D4h): tryb strumieniowy i zdalny, bez rozszerzenia IntelliMouse (ID zawsze 00h).
    /// Odpowiedzi na polecenia nie zależą od bitu 5 bajtu komend (wyłączony zegar myszy): BIOS wyłącza go przed resetem myszy.
    /// IRQ12 dostaje tylko podłączona mysz (<see cref="MouseAttached"/>) i tylko przy bicie 1 bajtu komend.
    /// </summary>
    private void ProcessAuxByte(byte value)
    {
        if (_expectAuxParameter)
        {
            _expectAuxParameter = false;
            if (_mouseAuxCommand == 0xE8) _mouseResolution = (byte)(value & 3);
            else _mouseSampleRate = value;
            _auxQueue.Enqueue(0xFA);
            PumpAux();
            return;
        }
        switch (value)
        {
            case 0xFF: ResetMouse(); _auxQueue.Enqueue(0xFA); _auxQueue.Enqueue(0xAA); _auxQueue.Enqueue(0x00); break;
            case 0xF6: ResetMouse(); _auxQueue.Enqueue(0xFA); break;
            case 0xF5: _mouseStreaming = false; _auxQueue.Enqueue(0xFA); break;
            case 0xF4:
                DrainHostMouse();
                _mouseStreaming = true;
                _mouseDx = _mouseDy = 0;
                _mouseReportedButtons = _mouseButtons;
                _auxQueue.Enqueue(0xFA);
                break;
            case 0xF2: _auxQueue.Enqueue(0xFA); _auxQueue.Enqueue(0x00); break;
            case 0xF0: _mouseRemote = true; _auxQueue.Enqueue(0xFA); break;
            case 0xEA: _mouseRemote = false; _auxQueue.Enqueue(0xFA); break;
            case 0xE6: _mouseScaling21 = false; _auxQueue.Enqueue(0xFA); break;
            case 0xE7: _mouseScaling21 = true; _auxQueue.Enqueue(0xFA); break;
            case 0xE9:
                // Status: bit 6 tryb zdalny, 5 raportowanie włączone, 4 skalowanie 2:1, 2 lewy, 1 środkowy, 0 prawy przycisk.
                _auxQueue.Enqueue(0xFA);
                _auxQueue.Enqueue((byte)((_mouseRemote ? 0x40 : 0) | (_mouseStreaming ? 0x20 : 0) | (_mouseScaling21 ? 0x10 : 0)
                    | ((_mouseButtons & 1) << 2) | ((_mouseButtons & 4) >> 1) | ((_mouseButtons & 2) >> 1)));
                _auxQueue.Enqueue(_mouseResolution);
                _auxQueue.Enqueue(_mouseSampleRate);
                break;
            case 0xEB: _auxQueue.Enqueue(0xFA); DrainHostMouse(); EnqueueMousePacket(); break;
            case 0xE8: case 0xF3: _mouseAuxCommand = value; _auxQueue.Enqueue(0xFA); _expectAuxParameter = true; break;
            default: _auxQueue.Enqueue(0xFA); break;
        }
        PumpAux();
    }

    private void ResetMouse()
    {
        _mouseStreaming = _mouseRemote = _mouseScaling21 = false;
        _mouseResolution = 2;
        _mouseSampleRate = 100;
        _mouseDx = _mouseDy = 0;
        lock (_mouseGate)
        {
            _pendingMouseDx = _pendingMouseDy = 0;
        }
    }

    /// <summary>
    /// Ruch myszy z hosta: <paramref name="dx"/> dodatnie w prawo, <paramref name="dy"/> dodatnie w dół (jak współrzędne ekranu; do pakietu trafia zanegowane),
    /// <paramref name="buttons"/>: bit 0 lewy, bit 1 prawy, bit 2 środkowy. Ruch kumuluje się bezpiecznie wielowątkowo do wysłania pakietu w <see cref="Advance"/>.
    /// Zwraca false, gdy myszy nie podłączono albo sterownik jej nie włączył (F4 / tryb zdalny); wtedy zapamiętywane są tylko przyciski.
    /// </summary>
    public bool TryMoveMouse(int dx, int dy, byte buttons)
    {
        lock (_mouseGate)
        {
            _pendingMouseButtons = (byte)(buttons & 7);
            if (!_mouseAttached || !(_mouseStreaming || _mouseRemote))
            {
                _hasPendingHostMouse = true;
                return false;
            }

            _pendingMouseDx = (int)Math.Clamp((long)_pendingMouseDx + dx, short.MinValue, short.MaxValue);
            _pendingMouseDy = (int)Math.Clamp((long)_pendingMouseDy - dy, short.MinValue, short.MaxValue);
            _hasPendingHostMouse = true;
            return true;
        }
    }

    // perf-reviewed 2026-12-05: single volatile flag check on the idle hot path with zero allocations and zero locking when no host pointer event arrived.
    private void DrainHostMouse()
    {
        if (!_hasPendingHostMouse) return;
        lock (_mouseGate)
        {
            _mouseButtons = _pendingMouseButtons;
            if (_mouseAttached && (_mouseStreaming || _mouseRemote))
            {
                _mouseDx += _pendingMouseDx;
                _mouseDy += _pendingMouseDy;
            }

            _pendingMouseDx = _pendingMouseDy = 0;
            _hasPendingHostMouse = false;
        }
    }

    private void FlushMouseMotion()
    {
        if (!MouseAttached || !_mouseStreaming || _mouseRemote || _auxiliaryDisabled) return;
        if (_mouseDx == 0 && _mouseDy == 0 && _mouseButtons == _mouseReportedButtons) return;
        // Jeden pakiet naraz: następny dopiero, gdy poprzedni został w całości odebrany (kolejka pusta, bufor wyjściowy wolny).
        if (_auxQueue.Count > 0 || _outputBufferFull || _outputQueue.Count > 0) return;
        EnqueueMousePacket();
    }

    /// <summary>Pakiet 3-bajtowy: przyciski i znaki, dx, dy (dopełnienie do dwóch z bitem znaku w pierwszym bajcie). Przekroczenie zakresu -256..255 ustawia bit overflow, reszta ruchu przepada jak w sprzęcie.</summary>
    private void EnqueueMousePacket()
    {
        var dx = Math.Clamp(_mouseDx, -256, 255);
        var dy = Math.Clamp(_mouseDy, -256, 255);
        var header = 0x08 | (_mouseButtons & 7);
        if (dx < 0) header |= 0x10;
        if (dy < 0) header |= 0x20;
        if (dx != _mouseDx) header |= 0x40;
        if (dy != _mouseDy) header |= 0x80;
        _auxQueue.Enqueue((byte)header);
        _auxQueue.Enqueue((byte)dx);
        _auxQueue.Enqueue((byte)dy);
        _mouseDx = _mouseDy = 0;
        _mouseReportedButtons = _mouseButtons;
    }

    private void PumpAux()
    {
        if (_outputBufferFull || _outputQueue.Count > 0 || _auxQueue.Count == 0) return;
        _outputBuffer = _auxQueue.Dequeue();
        _lastOutput = _outputBuffer;
        _outputIsAux = true;
        _outputBufferFull = true;
        if (MouseAttached && (_commandByte & 2) != 0) requestIrq12?.Invoke();
    }

    private void WriteOutputPort(byte value)
    {
        _outputPort = (byte)((_outputPort & 0xFC) | (value & 3));
        if ((value & 1) == 0) ResetRequested?.Invoke();
    }

    private void PulseOutputPort(byte mask)
    {
        if ((mask & 1) == 0) ResetRequested?.Invoke();
    }
}
