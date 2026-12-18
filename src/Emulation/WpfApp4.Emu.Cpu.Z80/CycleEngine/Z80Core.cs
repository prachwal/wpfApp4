using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Cpu.Z80.CycleEngine;

// perf-reviewed 2026-12-02: Z80 +61%: dekodowanie i ścieżki pamięci/cykli z AggressiveInlining (commit 80f5d4f).
/// <summary>
/// Rdzeń Z80 w modelu cykl po cyklu. Jeden <see cref="Tick"/> = jeden T-state.
/// Zaimplementowane: NOP, LD, ALU, operacje 16-bitowe i sterowanie, prefiksy CB/ED/DD/FD, porty i instrukcje blokowe (Z1–Z10).
/// </summary>
public sealed partial class Z80Core : ICpuCore<Z80State>, IInterruptLines
{
    private enum MachineCycle : byte
    {
        OpcodeFetch,
        MemoryRead,
        MemoryWrite,
        Internal,
        PortRead,
        PortWrite,
    }

    private enum ReadPurpose : byte
    {
        Immediate,
        AbsoluteLow,
        AbsoluteHigh,
        RegisterFromHl,
        AccumulatorFromPair,
        AccumulatorFromAbsolute,
        AluOperand,
        AluImmediate,
        IncrementHl,
        PairImmediateLow,
        PairImmediateHigh,
        PairAddressLow,
        PairAddressHigh,
        PairMemoryLow,
        PairMemoryHigh,
        PopLow,
        PopHigh,
        ExchangeLow,
        ExchangeHigh,
        ControlLow,
        ControlHigh,
        RelativeOffset,
        ReturnLow,
        ReturnHigh,
        CbOperand,
        EdAbsoluteLow,
        EdAbsoluteHigh,
        EdPairLow,
        EdPairHigh,
        EdStackLow,
        EdStackHigh,
        EdNibble,
        EdBlockRead,
        IndexDisplacement,
        IndexCbOpcode,
    }

    private enum WritePurpose : byte
    {
        RegisterToHl,
        ImmediateToHl,
        AccumulatorToPair,
        AccumulatorToAbsolute,
        PairMemoryLow,
        PairMemoryHigh,
        PushHigh,
        PushLow,
        ExchangeHigh,
        ExchangeLow,
        CallHigh,
        CallLow,
        CbModify,
        EdAbsoluteLow,
        EdAbsoluteHigh,
        EdNibble,
        EdBlockWrite,
    }

    private readonly IMemoryBus _bus;
    private readonly IPortBus _ports;

    private Z80State _state;
    private bool _instructionActive;
    private bool _jammed;
    private bool _halted;
    private bool _cbPrefixActive;
    private bool _edPrefixActive;
    private bool _indexPrefixActive;
    private bool _indexIsIy;
    private bool _indexCbPrefixActive;
    private bool _pendingNmi;
    private bool _lastNmiLevel;
    private bool _ldAiRiCompleted;
    private long _cycles;
    private int _resetHoldTStates;
    private int _elapsedTStates;
    private int _instructionTStates;
    private int _memoryCycleStart;
    private int _haltTState;

    private MachineCycle _machineCycle;
    private ushort _refreshAddress;
    private ushort _cycleAddress;
    private ushort _pairAddress;
    private ushort _absoluteAddress;
    private ushort _portAddress;
    private ushort _indexDisplacementAddress;
    private ushort _indexCbOpcodeAddress;
    private bool _indexedImmediateRead;
    private byte _opcode;
    private byte _cbOpcode;
    private byte _edOpcode;
    private byte _registerCode;
    private byte _absoluteLow;
    private byte _cycleReadValue;
    private byte _cycleWriteValue;
    private ReadPurpose _readPurpose;
    private WritePurpose _writePurpose;

    public Z80Core(IMemoryBus bus, IPortBus ports)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(ports);

        _bus = bus;
        _ports = ports;
        _state = Z80State.Reset();
    }

    public ref Z80State State => ref _state;

    public bool Jammed => _jammed;

    /// <summary>Informuje, czy rdzeń wykonuje cykle HALT.</summary>
    public bool Halted => _halted;

    public bool IrqLevel { get; set; }

    public bool NmiLevel { get; set; }

    /// <summary>RESET aktywny przy wartości true; rdzeń przyjmuje go po 3 T-state.</summary>
    public bool ResetLevel { get; set; }

    /// <summary>Wartość magistrali danych podczas INTA; domyślne <c>FF</c> koduje <c>RST 38h</c>.</summary>
    public byte InterruptDataBus { get; set; } = 0xFF;

    public long Cycles => _cycles;

    private int _instructionWaits, _m1WaitRemaining;

    /// <summary>Insert one WAIT state per opcode fetch, as on a standard MSX.</summary>
    public bool M1Wait { get; set; }

    internal int InstructionTState => _elapsedTStates + _instructionWaits;

    private void StartM1Wait()
    {
        if (M1Wait) { _instructionWaits++; _m1WaitRemaining = 1; }
    }

    public ushort InstructionPc { get; private set; }

    public byte Opcode => _opcode;

    public int Pending => _interruptActive
        ? GetInterruptTStates() - _interruptElapsed
        : _instructionActive ? _instructionTStates - _elapsedTStates : 0;

    /// <summary>Włącza aktualizację <see cref="LastAddress"/>, <see cref="LastData"/> i <see cref="LastPins"/> w każdym T-stanie (domyślnie true w Z80Core, false w CpuZ80).</summary>
    public bool TrackPins { get; set; } = true;

    /// <summary>Watches the first opcode fetch of each instruction; null (the usual case) costs one test.</summary>
    public IZ80OpcodeFetchObserver? OpcodeFetchObserver { get; set; }

    /// <summary>Adres zewnętrznych szyn po ostatnim T-state (ignorowany, gdy wektor ma adres <c>null</c>).</summary>
    public ushort LastAddress { get; private set; }

    /// <summary>Dana zewnętrznych szyn po ostatnim T-state.</summary>
    public byte? LastData { get; private set; }

    /// <summary>Sygnały R/W/MRQ/IORQ po ostatnim T-state.</summary>
    public string LastPins { get; private set; } = "----";

    public void Reset(ushort pc = 0)
    {
        _state = Z80State.Reset();
        _state.PC = pc;
        _instructionActive = false;
        _jammed = false;
        _halted = false;
        _cycles = 0;
        _instructionWaits = _m1WaitRemaining = 0;
        _elapsedTStates = 0;
        _instructionTStates = 0;
        _machineCycle = MachineCycle.OpcodeFetch;
        _cbPrefixActive = false;
        _edPrefixActive = false;
        _indexPrefixActive = false;
        _indexCbPrefixActive = false;
        _indexIsIy = false;
        _indexedImmediateRead = false;
        _pendingNmi = false;
        _lastNmiLevel = NmiLevel;
        _ldAiRiCompleted = false;
        _resetHoldTStates = 0;
        _haltTState = 0;
        _interruptActive = false;
        _interruptKind = InterruptKind.None;
        _interruptElapsed = 0;
        _im0InstructionActive = false;
        _im0IndexCbNeedsAcknowledge = false;
        _im0IndexCbAwaitingOpcode = false;
        _im0AcknowledgeCount = 0;
        _im0TotalTStates = 0;
        _resetApplied = false;
    }

    /// <summary>Wykonuje jedną pełną instrukcję (lub 4 T-stany w HALT, lub sekwencję przerwania) i zwraca liczbę zużytych T-stanów.</summary>
    public int StepInstruction()
    {
        if (_jammed)
        {
            return 0;
        }

        if (ResetLevel || TrackPins || _interruptActive || _instructionActive || (_halted && _haltTState != 0))
        {
            return StepInstructionSlow();
        }

        _resetHoldTStates = 0;
        _resetApplied = false;
        _instructionWaits = 0;
        SampleNmiEdge();

        if (_halted)
        {
            if (TryBeginInterrupt())
            {
                return FinishInterruptSlow();
            }

            int haltCycles = M1Wait ? 5 : 4;
            _cycles += haltCycles;
            _bus.Read((ushort)(_state.PC - 1));
            _state.R = (byte)((_state.R + 1) & 0x7F);
            _refreshAddress = (ushort)((_state.I << 8) | _state.R);
            return haltCycles;
        }

        if (TryBeginInterrupt())
        {
            return FinishInterruptSlow();
        }

        InstructionPc = _state.PC;
        _cbPrefixActive = false;
        _edPrefixActive = false;
        _indexPrefixActive = false;
        _indexCbPrefixActive = false;
        _refreshAddress = (ushort)((_state.I << 8) | _state.R);

        byte opcode = OpcodeFetchObserver is null ? _bus.Read(_state.PC) : ReadObservedOpcode(_state.PC);
        _instructionWaits = M1Wait ? 1 : 0;
        _state.PC++;
        _opcode = opcode;
        _state.R = (byte)((_state.R + 1) & 0x7F);

        if (opcode is not (0xCB or 0xED or 0xDD or 0xFD))
        {
            int tStates = GetInstructionTStates(opcode);
            if (tStates == 4)
            {
                _cycles += 4 + _instructionWaits;
                CompleteInstruction();
                return 4 + _instructionWaits;
            }

            _cbOpcode = 0;
            _edOpcode = 0;
            _instructionTStates = tStates;
            _instructionActive = true;
            _elapsedTStates = 3;
            PrepareFollowingCycle();
            _elapsedTStates = 4;
        }
        else
        {
            if (M1Wait) _instructionWaits++;
            _cbOpcode = 0;
            _edOpcode = 0;
            _cbPrefixActive = opcode == 0xCB;
            _edPrefixActive = opcode == 0xED;
            _indexPrefixActive = opcode is 0xDD or 0xFD;
            _indexIsIy = opcode == 0xFD;
            _refreshAddress = (ushort)((_state.I << 8) | _state.R);
            _instructionActive = true;

            if (_cbPrefixActive)
            {
                _cbOpcode = _bus.Read(_state.PC);
                _state.PC++;
                _instructionTStates = GetCbInstructionTStates(_cbOpcode);
                _state.R = (byte)((_state.R + 1) & 0x7F);
                _elapsedTStates = 7;
                PrepareCbCycle();
                _elapsedTStates = 8;
            }
            else if (_edPrefixActive)
            {
                _edOpcode = _bus.Read(_state.PC);
                _state.PC++;
                _instructionTStates = GetEdInstructionTStates(_edOpcode);
                _state.R = (byte)((_state.R + 1) & 0x7F);
                _elapsedTStates = 7;
                PrepareEdCycle();
                _elapsedTStates = 8;
            }
            else
            {
                _opcode = _bus.Read(_state.PC);
                _state.PC++;
                _instructionTStates = GetInstructionTStates(_opcode) + 4;
                if (_opcode == 0xCB)
                {
                    _instructionTStates = 23;
                    _indexCbPrefixActive = true;
                }
                else if (UsesIndexedMemory(_opcode))
                {
                    _instructionTStates += _opcode == 0x36 ? 5 : 8;
                }

                _state.R = (byte)((_state.R + 1) & 0x7F);
                _elapsedTStates = 7;
                PrepareIndexInstruction();
                _elapsedTStates = 8;
            }
        }

        RunMachineCyclesFast();
        CompleteInstruction();
        _cycles += _instructionTStates + _instructionWaits;
        return _instructionTStates + _instructionWaits;
    }

    private byte ReadObservedOpcode(ushort address)
    {
        IZ80OpcodeFetchObserver observer = OpcodeFetchObserver!;
        observer.BeforeOpcodeFetch(address);
        byte opcode = _bus.Read(address);
        observer.AfterOpcodeFetch(address);
        return opcode;
    }

    private void RunMachineCyclesFast()
    {
        while (_elapsedTStates < _instructionTStates)
        {
            switch (_machineCycle)
            {
                case MachineCycle.MemoryRead:
                    _cycleReadValue = _bus.Read(_cycleAddress);
                    _indexedImmediateRead = false;
                    _elapsedTStates += 2;
                    CompleteMemoryRead(_cycleReadValue);
                    _elapsedTStates++;
                    break;
                case MachineCycle.MemoryWrite:
                    _bus.Write(_cycleAddress, _cycleWriteValue);
                    _elapsedTStates += 2;
                    CompleteMemoryWrite();
                    _elapsedTStates++;
                    break;
                case MachineCycle.Internal:
                    if (_internalRemaining > 1)
                    {
                        _elapsedTStates += _internalRemaining - 1;
                    }
                    _internalRemaining = 0;
                    CompleteInternalCycle();
                    _elapsedTStates++;
                    break;
                case MachineCycle.PortRead:
                    _elapsedTStates += 2;
                    _cycleReadValue = _ports.Input(_portAddress);
                    _elapsedTStates++;
                    CompletePortCycle(input: true);
                    _elapsedTStates++;
                    break;
                case MachineCycle.PortWrite:
                    _elapsedTStates += 2;
                    _ports.Output(_portAddress, _cycleWriteValue);
                    _elapsedTStates++;
                    CompletePortCycle(input: false);
                    _elapsedTStates++;
                    break;
                default:
                    _elapsedTStates++;
                    break;
            }
        }
    }

    private int FinishInterruptSlow()
    {
        long startCycles = _cycles;
        while (_interruptActive || _instructionActive)
        {
            _cycles++;
            if (_im0InstructionActive && !_interruptActive)
            {
                _im0TotalTStates++;
            }

            if (_interruptActive)
            {
                TickInterruptCycle();
            }
            else
            {
                TickActiveInstructionCycle();
            }
        }

        return checked((int)(_cycles - startCycles));
    }

    private int StepInstructionSlow()
    {
        long start = _cycles;
        do
        {
            Tick();
            if (_halted && Pending == 0 && IrqLevel && _state.IFF1)
            {
                while (Pending > 0)
                {
                    Tick();
                }

                break;
            }
        }
        while (Pending > 0);

        while (_halted && (_haltTState != 0 || _m1WaitRemaining != 0))
        {
            Tick();
        }

        return checked((int)(_cycles - start));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void TickActiveInstructionCycle()
    {
        if ((_cbPrefixActive || _edPrefixActive || _indexPrefixActive) && _elapsedTStates is >= 4 and < 8)
        {
            if (_cbPrefixActive)
            {
                TickCbOpcodeFetch(_elapsedTStates - 4);
            }
            else if (_edPrefixActive)
            {
                TickEdOpcodeFetch(_elapsedTStates - 4);
            }
            else
            {
                TickIndexOpcodeFetch(_elapsedTStates - 4);
            }
        }
        else if (_elapsedTStates < 4)
        {
            TickOpcodeFetch(_elapsedTStates);
        }
        else
        {
            TickMemoryCycle();
        }

        _elapsedTStates++;
        if (_elapsedTStates >= _instructionTStates)
        {
            CompleteInstruction();
        }
    }

    public void Tick()
    {
        _cycles++;
        if (TickResetLine())
        {
            return;
        }

        SampleNmiEdge();

        if (_m1WaitRemaining != 0)
        {
            _m1WaitRemaining--;
            if (TrackPins) { LastData = null; LastPins = "r-m-"; }
            return;
        }

        if (_jammed)
        {
            return;
        }

        if (_im0InstructionActive && !_interruptActive)
        {
            _im0TotalTStates++;
        }

        if (_interruptActive)
        {
            TickInterruptCycle();
            return;
        }

        if (_halted)
        {
            if (_haltTState == 0 && TryBeginInterrupt())
            {
                TickInterruptCycle();
                return;
            }

            TickHaltCycle();
            return;
        }

        if (!_instructionActive)
        {
            if (TryBeginInterrupt())
            {
                TickInterruptCycle();
                return;
            }

            BeginInstruction();
        }

        TickActiveInstructionCycle();
    }

    public void Stall()
    {
        // WAIT: zegar rdzenia biegnie, ale T-state instrukcji i rejestry pozostają bez zmian.
        _cycles++;
    }

    private void BeginInstruction()
    {
        _instructionWaits = 0;
        InstructionPc = _state.PC;
        _opcode = 0;
        _cbOpcode = 0;
        _edOpcode = 0;
        _cbPrefixActive = false;
        _edPrefixActive = false;
        _indexPrefixActive = false;
        _indexCbPrefixActive = false;
        _refreshAddress = (ushort)((_state.I << 8) | _state.R);
        _elapsedTStates = 0;
        _instructionTStates = 4;
        _machineCycle = MachineCycle.OpcodeFetch;
        _instructionActive = true;
    }

    private void TickOpcodeFetch(int tState)
    {
        switch (tState)
        {
            case 0:
                if (TrackPins)
                {
                    LastAddress = InstructionPc;
                    LastData = null;
                    LastPins = "----";
                }
                break;
            case 1:
                _opcode = OpcodeFetchObserver is null ? _bus.Read(_state.PC) : ReadObservedOpcode(_state.PC);
                StartM1Wait();
                _state.PC++;
                _cbPrefixActive = _opcode == 0xCB;
                _edPrefixActive = _opcode == 0xED;
                _indexPrefixActive = _opcode is 0xDD or 0xFD;
                _indexIsIy = _opcode == 0xFD;
                _instructionTStates = _cbPrefixActive || _edPrefixActive || _indexPrefixActive ? 8 : GetInstructionTStates(_opcode);
                if (TrackPins)
                {
                    LastAddress = InstructionPc;
                    LastData = null;
                    LastPins = "r-m-";
                }
                break;
            case 2:
                if (TrackPins)
                {
                    LastAddress = _refreshAddress;
                    LastData = _opcode;
                    LastPins = "----";
                }
                break;
            default:
                if (TrackPins)
                {
                    LastAddress = _refreshAddress;
                    LastData = null;
                    LastPins = "----";
                }
                _state.R = (byte)((_state.R + 1) & 0x7F);
                if (_cbPrefixActive || _edPrefixActive || _indexPrefixActive)
                {
                    _refreshAddress = (ushort)((_state.I << 8) | _state.R);
                }
                else
                {
                    PrepareFollowingCycle();
                }
                break;
        }
    }

}
