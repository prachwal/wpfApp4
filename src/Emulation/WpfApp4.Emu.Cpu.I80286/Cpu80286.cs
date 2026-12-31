// Pochodzi z: personal-007/src/Personal.Cpu.Intel80286/Intel80286Cpu.cs (autor: Przemyslaw Rachwal), licencja MIT.
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;

namespace WpfApp4.Emu.Cpu.I80286;

/// <summary>
/// Intel 80286 CPU — fresh implementation (not a wrap; the 80286 is source-compatible but not
/// binary-compatible with the 8080 family, see docs/emulation/archive/tasks/E24-cpu-80286.md). ModR/M-driven
/// opcode dispatch: the base 256-entry table plus a second dispatch layer (ModR/M's <c>reg</c>
/// field) for the GRP1-GRP5 sub-opcode families. See docs/emulation/archive/tasks/E24-cpu-80286.md for implementation
/// decisions and source links.
/// was built from (registers/memory, encoding, opcode reference, exact flag/BCD formulas, quirks).
/// </summary>
public sealed partial class Cpu80286 : IDebuggableCpu, IInterruptible, IPicInterruptTarget, ICpuInstructionSlice, ICpuBatchRunner, ICoprocessorHost, ICpuShutdownState, WpfApp4.Emu.Abstractions.Snapshots.IMachineSnapshot
{
    private const int InterruptServiceCycles = 50;
    private const int HaltedStepCycles = 2;
    private static readonly FaultAbortException FaultAbort = new();
    private readonly IBus _bus;
    private readonly Func<uint, bool>? _memoryWaitState;
    private Cpu80286State _state;
    private readonly Cpu80286PortAdapter _ports;
    private int _protectedFaultDeliveryDepth;

    internal ushort? _segmentOverride;
    private Cpu80286SegmentRegister _segmentOverrideRegister;
    private RepPrefix _repPrefix;
    private bool _repContinuation;
    private byte? _repDecodedOpcode;
    private ushort _repNextIp;
    private bool _instructionHadPrefix;
    private bool _sliceRepeatingString;
    /// <summary>Set just before a string instruction touches its destination operand (ES), so a
    /// fault there can apply the 80286's extra CX decrement.</summary>
    private bool _stringDestinationFault;
    /// <summary>ENTER restores SS:SP from the start of the instruction before delivering a fault, so the
    /// exception frame lands on the pre-instruction stack.</summary>
    private bool _restoreStackOnFault;
    private ushort _instructionStartIp;
    private ushort _instructionStartSp;
    private ushort _instructionStartSs;
    private int _instructionByteCount;
    private ushort _repInstructionStartIp;
    private ushort _repInterruptReturnIp;
    private bool _trapPending;
    private bool _maskableInterruptShadow;
    private bool _interruptShadowForCurrentStep;
    private ushort _lastPrefixIp;
    // Real-80286 single-step quirk: after IRET/POPF (which load a fresh FLAGS that may re-set TF),
    // the trap is NOT taken immediately — the CPU executes ONE more instruction first and only
    // then fires the Trace Interrupt (see StackOverflow "does single step interrupt clear TF";
    // ecm: "after an interrupt call, iret runs one more instruction and then causes a Trace
    // Interrupt"). Without this, a single-step handler that returns via IRET re-traps on the same
    // return address forever (found live: skiselev's 8088_bios CPU-detection code spun in its
    // TF-based 8088-variant test). This flag defers the pending trap by one instruction.
    private bool _suppressSingleStep;
    private int _extraCyclesThisStep;
    private bool _eaExtraCycleThisStep;
    private readonly byte[] _prefetchBytes = new byte[6];
    private readonly ushort[] _prefetchOffsets = new ushort[6];
    private readonly ushort[] _prefetchSegments = new ushort[6];
    private int _prefetchHead;
    private int _prefetchCount;
    private int _prefetchTransferPhase;
    private ushort _prefetchTransferSegment;
    private ushort _prefetchTransferOffset;
    private byte _prefetchTransferLow;
    private byte _prefetchTransferHigh;
    private int _prefetchTransferByteCount;
    private BusOwner _busPreparationOwner;
    private BusPreparationPhase _busPreparationPhase;
    private ushort _busPreparationSegment;
    private ushort _busPreparationOffset;
    private int _busPreparationByteCount;
    private bool _busPreparationCommitted;
    private bool _prefetchHasFetched;
    private bool _prefetchStoppedByFullQueue;
    private int _lastModRmByteTState;
    private int _euReadRequestTState = -1;
    private bool _euReadRequestPending;
    private bool _exactStepCyclesFollowTrace;
    private readonly List<BusTState> _lastStepBusTrace = [];
    private int _stepTraceTState;
    private bool _exactTimingEnabled;
    private bool _hasPendingOpcode;
    private byte _pendingOpcode;
    private ushort _pendingOpcodeAddress;

    private OpcodeTable<byte, Action<byte>> Opcodes { get; } = new();

    /// <summary>
    /// Fixed-cost opcode table (no ModR/M operand or a single always-taken cost) — see
    /// docs/emulation/archive/tasks/E24-cpu-80286.md. Lower confidence than the other CPUs in this repo (that
    /// doc's own caveat: no clean primary-source scan found this session, representative
    /// categories rather than an exhaustive verified table). ModR/M-driven instructions whose cost
    /// depends on register-vs-memory (resolved only after decoding the second byte, invisible to a
    /// byte-keyed table) are NOT here — their handlers add cost directly via
    /// <see cref="_extraCyclesThisStep"/> instead; see the EA-cost hook in
    /// <see cref="ComputeEffectiveAddress"/> and each such handler below.
    /// </summary>
    private OpcodeTable<byte, int> BaseCycles { get; } = new();

    /// <inheritdoc/>
    public int LastStepCycles { get; private set; }

    /// <inheritdoc/>
    public long TotalCycles { get; private set; }

    public bool IsInstructionSliceContinuation => _repContinuation;
    public Cpu80286(IBus bus, IPortBus ports, bool exactTimingEnabled = false, Func<uint, bool>? memoryWaitState = null)
    {
        _exactTimingEnabled = exactTimingEnabled;
        _memoryWaitState = memoryWaitState;
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(ports);
        _bus = bus;
        _state = new Cpu80286State();
        _ports = new Cpu80286PortAdapter(ports);
        RegisterAluFamily();
        RegisterDataTransfer();
        RegisterGroups();
        RegisterStringOps();
        RegisterControlTransfer();
        RegisterProcessorControl();
        RegisterAdvancedInstructions();
        RegisterCoprocessorEsc();
        RegisterBaseCycles();
        Reset();
    }

    private ICoprocessor8087? _coprocessor;

    /// <summary>Włącza kolejkę instrukcji 8088/80286. Koszt jej napełniania nakłada się na wolne takty instrukcji.</summary>
    public bool ExactTimingEnabled
    {
        get => _exactTimingEnabled;
        set
        {
            if (_exactTimingEnabled == value) return;
            _exactTimingEnabled = value;
            ClearPrefetchQueue();
            if (value) FillPrefetchQueue(PrefetchCapacity * 4 + 2, initializeQueue: true);
        }
    }

    /// <summary>Liczba bajtów aktualnie oczekujących w kolejce rozkazów (diagnostyka).</summary>
    public int PrefetchQueueCount => _exactTimingEnabled ? _prefetchCount : 0;

    internal int PrefetchTransferPhase => _prefetchTransferPhase;

    internal IReadOnlyList<string> LastStepBusTrace => _lastStepBusTrace.ConvertAll(static entry => entry.ToString());

    internal byte? PendingOpcode => _hasPendingOpcode ? _pendingOpcode : null;

    private const int PrefetchCapacity = 6;

    /// <summary>Podłącza koprocesor 8087 (null = brak; ESC są wtedy rozkazami bez skutku, jak w maszynie bez 8087).</summary>
    public void AttachCoprocessor(ICoprocessor8087? coprocessor) => _coprocessor = coprocessor;

    ushort ICoprocessorHost.AX
    {
        get => _state.AX;
        set => _state.AX = value;
    }

    ushort ICoprocessorHost.InstructionOffset => _instructionStartIp;

    int ICoprocessorHost.LinearAddress(ushort segment, ushort offset) => PhysicalAddress(segment, offset);

    public string Name => "Intel 80286";
    public uint ProgramCounter => (uint)PhysicalAddress(_state.CS, _state.IP);
    private readonly RegisterValue[] _registers = new RegisterValue[23];

    public IReadOnlyList<RegisterValue> Registers
    {
        get
        {
            _registers[0] = new("AX", _state.AX, 16);
            _registers[1] = new("BX", _state.BX, 16);
            _registers[2] = new("CX", _state.CX, 16);
            _registers[3] = new("DX", _state.DX, 16);
            _registers[4] = new("AH", _state.AH, 8);
            _registers[5] = new("AL", _state.AL, 8);
            _registers[6] = new("BH", _state.BH, 8);
            _registers[7] = new("BL", _state.BL, 8);
            _registers[8] = new("CH", _state.CH, 8);
            _registers[9] = new("CL", _state.CL, 8);
            _registers[10] = new("DH", _state.DH, 8);
            _registers[11] = new("DL", _state.DL, 8);
            _registers[12] = new("SP", _state.SP, 16);
            _registers[13] = new("BP", _state.BP, 16);
            _registers[14] = new("SI", _state.SI, 16);
            _registers[15] = new("DI", _state.DI, 16);
            _registers[16] = new("CS", _state.CS, 16);
            _registers[17] = new("DS", _state.DS, 16);
            _registers[18] = new("SS", _state.SS, 16);
            _registers[19] = new("ES", _state.ES, 16);
            _registers[20] = new("IP", _state.IP, 16);
            _registers[21] = new("FLAGS", _state.Flags, 16);
            _registers[22] = new("MSW", _state.MachineStatusWord, 16);
            return _registers;
        }
    }

    public long GetRegister(string name) => name.ToUpperInvariant() switch
    {
        "AX" => _state.AX, "BX" => _state.BX, "CX" => _state.CX, "DX" => _state.DX,
        "AH" => _state.AH, "AL" => _state.AL, "BH" => _state.BH, "BL" => _state.BL,
        "CH" => _state.CH, "CL" => _state.CL, "DH" => _state.DH, "DL" => _state.DL,
        "SP" => _state.SP, "BP" => _state.BP, "SI" => _state.SI, "DI" => _state.DI,
        "CS" => _state.CS, "DS" => _state.DS, "SS" => _state.SS, "ES" => _state.ES,
        "IP" => _state.IP, "PC" => ProgramCounter, "FLAGS" => _state.Flags, "MSW" => _state.MachineStatusWord,
        _ => throw new ArgumentException($"Nieznany rejestr 80286: {name}.", nameof(name))
    };

    public void SetRegister(string name, long value)
    {
        _repContinuation = false;
        _hasPendingOpcode = false;
        var registerValue = unchecked((ushort)value);
        switch (name.ToUpperInvariant())
        {
            case "AX": _state.AX = registerValue; break; case "BX": _state.BX = registerValue; break;
            case "CX": _state.CX = registerValue; break; case "DX": _state.DX = registerValue; break;
            case "AH": _state.AH = (byte)registerValue; break; case "AL": _state.AL = (byte)registerValue; break;
            case "BH": _state.BH = (byte)registerValue; break; case "BL": _state.BL = (byte)registerValue; break;
            case "CH": _state.CH = (byte)registerValue; break; case "CL": _state.CL = (byte)registerValue; break;
            case "DH": _state.DH = (byte)registerValue; break; case "DL": _state.DL = (byte)registerValue; break;
            case "SP": _state.SP = registerValue; break; case "BP": _state.BP = registerValue; break;
            case "SI": _state.SI = registerValue; break; case "DI": _state.DI = registerValue; break;
            case "CS": SetSegmentSelector(1, registerValue, RealModeSegmentCache(1, registerValue)); _state.ProtectedModeEntryPending = false; break;
            case "DS": SetSegmentSelector(3, registerValue, RealModeSegmentCache(3, registerValue)); break;
            case "SS": SetSegmentSelector(2, registerValue, RealModeSegmentCache(2, registerValue)); break;
            case "ES": SetSegmentSelector(0, registerValue, RealModeSegmentCache(0, registerValue)); break;
            case "IP": _state.IP = registerValue; break;
            case "MSW": _state.MachineStatusWord = (ushort)(registerValue & 0x000F); break;
            case "PC":
            {
                var physicalAddress = unchecked((uint)value) & 0xFFFFFF;
                if (physicalAddress > 0xFFFFF)
                {
                    _state.CS = 0xFFFF;
                    _state.IP = (ushort)(physicalAddress - 0xFFFF0);
                }
                else
                {
                    _state.CS = (ushort)(physicalAddress >> 4);
                    _state.IP = (ushort)(physicalAddress & 0x0F);
                }
                break;
            }
            case "FLAGS": _state.Flags = registerValue; break;
            default: throw new ArgumentException($"Nieznany rejestr 80286: {name}.", nameof(name));
        }
        ClearPrefetchQueue();
        if (_exactTimingEnabled) FillPrefetchQueue(PrefetchCapacity * 4 + 2, initializeQueue: true);
    }

    public void Reset()
    {
        _state.Reset();
        _protectedFaultDeliveryDepth = 0;
        TotalCycles = 0;
        LastStepCycles = 0;
        _trapPending = _maskableInterruptShadow = _suppressSingleStep = _interruptShadowForCurrentStep = false;
        _segmentOverride = null;
        _segmentOverrideRegister = Cpu80286SegmentRegister.Unspecified;
        _repPrefix = RepPrefix.None;
        _repContinuation = false;
        _sliceRepeatingString = false;
        _instructionStartIp = 0;
        _instructionByteCount = 0;
        _repInstructionStartIp = _repInterruptReturnIp = 0;
        _extraCyclesThisStep = 0;
        ClearPrefetchQueue();
        _hasPendingOpcode = false;
        if (_exactTimingEnabled) FillPrefetchQueue(PrefetchCapacity * 4 + 2, initializeQueue: true);
        InterruptVector = 0;
    }

    private void ClearPrefetchQueue()
    {
        _prefetchHead = 0;
        _prefetchCount = 0;
        _prefetchTransferPhase = 0;
        _prefetchTransferByteCount = 0;
        _busPreparationOwner = BusOwner.None;
        _busPreparationPhase = BusPreparationPhase.None;
        _busPreparationByteCount = 0;
        _busPreparationCommitted = false;
        _prefetchHasFetched = false;
        _prefetchStoppedByFullQueue = false;
        _euReadRequestTState = -1;
        _euReadRequestPending = false;
    }

    private void FlushPrefetchQueue()
    {
        _hasPendingOpcode = false;
        ClearPrefetchQueue();
    }

    private void PrefetchNextOpcode()
    {
        if (!_exactTimingEnabled || _state.Halted || _repContinuation || _hasPendingOpcode || _prefetchCount == 0)
            return;
        var head = _prefetchHead;
        if (_prefetchSegments[head] != _state.CS || _prefetchOffsets[head] != _state.IP)
            return;
        _pendingOpcodeAddress = _state.IP;
        _pendingOpcode = _prefetchBytes[head];
        _prefetchHead = (head + 1) % PrefetchCapacity;
        _prefetchCount--;
        OnPrefetchQueuePop();
        _hasPendingOpcode = true;
    }

    private void EnqueuePrefetchByte(ushort segment, ushort offset, byte value)
    {
        if (_prefetchCount == PrefetchCapacity) return;
        var slot = (_prefetchHead + _prefetchCount) % PrefetchCapacity;
        _prefetchSegments[slot] = segment;
        _prefetchOffsets[slot] = offset;
        _prefetchBytes[slot] = value;
        _prefetchCount++;
    }

    internal void LoadPrefetchQueue(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > PrefetchCapacity)
            throw new ArgumentOutOfRangeException(nameof(bytes), "Kolejka prefetch przekracza pojemność tego modelu CPU.");
        ClearPrefetchQueue();
        _hasPendingOpcode = false;
        for (var index = 0; index < bytes.Length; index++)
            EnqueuePrefetchByte(_state.CS, (ushort)(_state.IP + index), bytes[index]);
        _prefetchStoppedByFullQueue = _prefetchCount >= 5;
        if (!_prefetchStoppedByFullQueue)
            TryStartPrefetchPreparation(initializeQueue: false, duringTransfer: false, startAtTs: true);
    }

    internal byte[] CopyPrefetchQueue()
    {
        var result = new byte[_prefetchCount];
        for (var index = 0; index < result.Length; index++)
            result[index] = _prefetchBytes[(_prefetchHead + index) % PrefetchCapacity];
        return result;
    }

    // perf-reviewed 2026-12-23: REP MOVS Dhrystone exact 505.4 -> 529.4/s;
    // Release MOV/JMP 20k best-of-five, no wait/wait 14.5/15.9 -> 14.5/16.5 ms, 0 B.
    private void RefillPrefetchQueue()
    {
        if (!_exactTimingEnabled) return;
        if (_repContinuation && _repDecodedOpcode.HasValue)
        {
            // The debugger sees the restart address while a REP is sliced. The
            // instruction queue continues from the byte after the instruction.
            var restartIp = _state.IP;
            _state.IP = _repNextIp;
            try { RefillPrefetchQueueAtCurrentIp(); }
            finally { _state.IP = restartIp; }
            return;
        }
        RefillPrefetchQueueAtCurrentIp();
    }

    private void RefillPrefetchQueueAtCurrentIp()
    {
        if (_prefetchCount != 0)
        {
            var head = _prefetchHead;
            if (_prefetchSegments[head] != _state.CS || _prefetchOffsets[head] != _state.IP)
                ClearPrefetchQueue();
        }
        if (_stepTraceTState > LastStepCycles)
        {
            TotalCycles += _stepTraceTState - LastStepCycles;
            LastStepCycles = _stepTraceTState;
        }
        AdvancePrefetchCycles(LastStepCycles - _stepTraceTState);
    }

    private void AdvancePrefetchCycles(int cycles)
    {
        if (!_exactTimingEnabled || cycles <= 0) return;
        FillPrefetchQueue(cycles);
    }

    private void RecordBusTState(string bus, int phase, uint address, byte? data = null)
    {
        _lastStepBusTrace.Add(new BusTState(_stepTraceTState, bus, phase, address, data is { } value ? value : -1));
        if (phase == 2 && bus is "CODE" or "MEMR" or "MEMW" && _busPreparationOwner == BusOwner.None && !_euReadRequestPending)
            TryStartPrefetchPreparation(initializeQueue: false, duringTransfer: bus == "CODE", startAtTs: bus != "CODE");
        _stepTraceTState++;
        if (phase == 2) AdvanceBusPreparation();
    }

    private void RecordIdleTState()
    {
        _lastStepBusTrace.Add(new BusTState(_stepTraceTState, "PASV", 0, 0, -1));
        _stepTraceTState++;
    }

    // perf-reviewed 2026-12-23: Release exact MOV/JMP, 20k steps best of 5: no RAM wait 13.6 ms,
    // RAM wait 16.3 ms, both 0 B (Cpu80286WaitPerformanceTests).
    private void RecordMemoryBusTState(string bus, int phase, uint address, byte? data = null)
    {
        RecordBusTState(bus, phase, address, data);
        if (phase == 1 && _memoryWaitState?.Invoke(address) == true)
        {
            RecordBusTState("WAIT", 5, address, data);
            _extraCyclesThisStep++;
        }
    }

    private bool PrefetchNeedsWait() => _memoryWaitState is not null &&
        _memoryWaitState((uint)PhysicalAddress(_prefetchTransferSegment, _prefetchTransferOffset, Cpu80286SegmentRegister.CS, execute: true));

    private int RemainingPrefetchCycles() => _prefetchTransferPhase == 5 ? 1
        : 1 + (PrefetchNeedsWait() ? 1 : 0);

    /// <summary>
    /// Takt magistrali zapisany jako dane. Tekst jest składany dopiero przy odczycie <see cref="LastStepBusTrace"/>:
    /// zatrzymany procesor (HLT) w trybie dokładnego czasu produkuje takt bezczynny co 2 cykle, więc łańcuchy
    /// tworzone na bieżąco dawały ok. 270 MB/s śmieci w bezczynnym DOS-ie. Phase 0 oznacza bezczynny takt Ti.
    /// </summary>
    private readonly record struct BusTState(int TState, string Bus, int Phase, uint Address, int Data)
    {
        public override string ToString() => Phase == 0
            ? $"{TState}:{Bus}:Ti"
            : Phase == 5
                ? $"{TState}:{Bus}:Tw:{Address:X5}:"
            : Data < 0
                ? $"{TState}:{Bus}:T{Phase}:{Address:X5}:"
                : $"{TState}:{Bus}:T{Phase}:{Address:X5}:{(byte)Data:X2}";
    }

    internal void AdvanceExactIdleCycles(int cycles)
    {
        if (!_exactTimingEnabled || cycles <= 0) return;
        AdvancePrefetchCycles(cycles);
    }

    private void StallForPrefetchTransfer()
    {
        if (!_exactTimingEnabled || _prefetchTransferPhase == 0) return;
        var remainingTransferCycles = RemainingPrefetchCycles();
        AdvancePrefetchCycles(remainingTransferCycles);
    }

    private void FillPrefetchQueue(int availableCycles, bool initializeQueue = false)
    {
        if (!_exactTimingEnabled) return;
        while (availableCycles-- > 0)
        {
            var euRequestDue = _euReadRequestTState >= 0 && _stepTraceTState >= _euReadRequestTState;
            if (_prefetchTransferPhase != 0)
            {
                // Ts (T1), optional wait, then Tc (T2). Intel repeats Tc for waits.
                var phase = _prefetchTransferPhase == 1 && PrefetchNeedsWait() ? 5 : 2;
                RecordPrefetchTransferTState(phase);
                if (phase == 2) CompletePrefetchTransfer();

                if (euRequestDue || _euReadRequestPending)
                {
                    _euReadRequestPending = true;
                    if (phase == 2 && _busPreparationOwner != BusOwner.Eu)
                        StartBusPreparation(BusOwner.Eu, BusPreparationPhase.Ts, _state.DS, 0, 0);
                }
                else if (phase == 2 && _busPreparationOwner == BusOwner.None)
                {
                    TryStartPrefetchPreparation(initializeQueue: false, duringTransfer: true);
                }
                continue;
            }

            if (_busPreparationOwner == BusOwner.Prefetch && _busPreparationPhase == BusPreparationPhase.Ready)
            {
                if ((euRequestDue || _euReadRequestPending) && !_busPreparationCommitted)
                {
                    _euReadRequestPending = true;
                    ClearBusPreparation();
                    StartBusPreparation(BusOwner.Eu, BusPreparationPhase.Tr, _state.DS, 0, 0);
                    RecordIdleTState();
                    AdvanceBusPreparation();
                    continue;
                }

                StartPreparedPrefetchTransfer();
                RecordPrefetchTransferTState(1);
                continue;
            }

            if (euRequestDue) _euReadRequestPending = true;
            if (_euReadRequestPending)
            {
                if (_busPreparationOwner == BusOwner.Prefetch && _busPreparationPhase == BusPreparationPhase.Ts)
                {
                    RecordIdleTState();
                    AdvanceBusPreparation();
                    continue;
                }

                if (_busPreparationOwner == BusOwner.Prefetch)
                    ClearBusPreparation();
                if (_busPreparationOwner == BusOwner.None)
                    StartBusPreparation(BusOwner.Eu, BusPreparationPhase.Tr, _state.DS, 0, 0);
                RecordIdleTState();
                AdvanceBusPreparation();
                continue;
            }

            if (_busPreparationOwner != BusOwner.None)
            {
                RecordIdleTState();
                AdvanceBusPreparation();
                continue;
            }

            if (TryStartPrefetchPreparation(initializeQueue, duringTransfer: false))
            {
                initializeQueue = false;
                RecordIdleTState();
                AdvanceBusPreparation();
                continue;
            }

            initializeQueue = false;
            RecordIdleTState();
        }
    }

    private void RecordPrefetchTransferTState(int phase)
    {
        var busAddress = (uint)PhysicalAddress(_prefetchTransferSegment, _prefetchTransferOffset, Cpu80286SegmentRegister.CS, execute: true);
        if (phase == 5)
        {
            _prefetchTransferPhase = phase;
            RecordBusTState("WAIT", 5, busAddress);
            return;
        }
        byte? busData = null;
        if (phase == 2)
        {
            _prefetchTransferLow = _bus.Read(busAddress);
            if (_prefetchTransferByteCount == 2)
                _prefetchTransferHigh = _bus.Read((uint)PhysicalAddress(_prefetchTransferSegment, (ushort)(_prefetchTransferOffset + 1), Cpu80286SegmentRegister.CS, execute: true));
            busData = _prefetchTransferLow;
        }
        _prefetchTransferPhase = phase;
        RecordBusTState("CODE", phase, busAddress, busData);
        if (phase == 2)
        {
            EnqueuePrefetchByte(_prefetchTransferSegment, _prefetchTransferOffset, _prefetchTransferLow);
            if (_prefetchTransferByteCount == 2)
                EnqueuePrefetchByte(_prefetchTransferSegment, (ushort)(_prefetchTransferOffset + 1), _prefetchTransferHigh);
        }
    }

    private void CompletePrefetchTransfer()
    {
        _prefetchTransferPhase = 0;
        _prefetchTransferByteCount = 0;
        _prefetchHasFetched = true;
        _prefetchStoppedByFullQueue = _prefetchCount >= 5;
    }

    private bool TryStartPrefetchPreparation(bool initializeQueue, bool duringTransfer, bool startAtTs = false,
        bool fullQueueRestart = false)
    {
        if (_busPreparationOwner != BusOwner.None) return false;
        ushort segment;
        ushort offset;
        int queuedBytes = _prefetchCount;
        if (duringTransfer)
        {
            segment = _prefetchTransferSegment;
            offset = (ushort)(_prefetchTransferOffset + _prefetchTransferByteCount);
            queuedBytes += _prefetchTransferByteCount;
        }
        else if (_prefetchCount == 0)
        {
            segment = _state.CS;
            offset = _state.IP;
        }
        else
        {
            var tail = (_prefetchHead + _prefetchCount - 1) % PrefetchCapacity;
            segment = _prefetchSegments[tail];
            offset = (ushort)(_prefetchOffsets[tail] + 1);
        }

        var byteCount = (offset & 1) != 0 ? 1 : 2;
        var canStart = initializeQueue ||
            queuedBytes <= 4 && queuedBytes + byteCount <= PrefetchCapacity;
        if (!canStart) return false;

        StartBusPreparation(BusOwner.Prefetch,
            duringTransfer || initializeQueue || startAtTs ? BusPreparationPhase.Ts : BusPreparationPhase.Tr,
            segment, offset, byteCount);
        _busPreparationCommitted = fullQueueRestart || duringTransfer;
        return true;
    }

    private void OnPrefetchQueuePop(bool currentCycle = false)
    {
        if (_exactTimingEnabled && _prefetchStoppedByFullQueue && _prefetchTransferPhase == 0 &&
            _busPreparationOwner == BusOwner.None &&
            TryStartPrefetchPreparation(initializeQueue: false, duringTransfer: false,
                startAtTs: !currentCycle, fullQueueRestart: true))
            _prefetchStoppedByFullQueue = false;
    }

    private void StartPreparedPrefetchTransfer()
    {
        _prefetchTransferSegment = _busPreparationSegment;
        _prefetchTransferOffset = _busPreparationOffset;
        _prefetchTransferByteCount = _busPreparationByteCount;
        ClearBusPreparation();
    }

    private void StartBusPreparation(BusOwner owner, BusPreparationPhase phase, ushort segment, ushort offset, int byteCount)
    {
        _busPreparationOwner = owner;
        _busPreparationPhase = phase;
        _busPreparationSegment = segment;
        _busPreparationOffset = offset;
        _busPreparationByteCount = byteCount;
    }

    private void AdvanceBusPreparation()
    {
        _busPreparationPhase = _busPreparationPhase switch
        {
            BusPreparationPhase.Tr => BusPreparationPhase.Ts,
            BusPreparationPhase.Ts => BusPreparationPhase.T0,
            BusPreparationPhase.T0 => BusPreparationPhase.Ready,
            _ => _busPreparationPhase
        };
    }

    private void ClearBusPreparation()
    {
        _busPreparationOwner = BusOwner.None;
        _busPreparationPhase = BusPreparationPhase.None;
        _busPreparationByteCount = 0;
        _busPreparationCommitted = false;
    }

    private void ScheduleEuMemoryRead(int effectiveAddressCycles)
    {
        if (!_exactTimingEnabled) return;
        _euReadRequestTState = _lastModRmByteTState + effectiveAddressCycles - 2;
    }

    private void ConsumeEuMemoryReadRequest()
    {
        if (!_exactTimingEnabled || _euReadRequestTState < 0) return;
        while (_busPreparationOwner != BusOwner.Eu || _busPreparationPhase != BusPreparationPhase.Ready || _prefetchTransferPhase != 0)
            AdvancePrefetchCycles(1);
        _euReadRequestTState = -1;
        _euReadRequestPending = false;
        ClearBusPreparation();
    }

    public CpuStepResult Step()
    {
        if (_exactTimingEnabled)
        {
            _lastStepBusTrace.Clear();
            _stepTraceTState = 0;
            _exactStepCyclesFollowTrace = false;
            ExecuteStep(sliceRepeatingString: false);
            RefillPrefetchQueue();
            PrefetchNextOpcode();
        }
        else
        {
            ExecuteStep(sliceRepeatingString: false);
        }
        _coprocessor?.Elapse(LastStepCycles);
        return new CpuStepResult(LastStepCycles, Halted);
    }

    public CpuStepResult StepSlice()
    {
        if (_exactTimingEnabled)
        {
            _lastStepBusTrace.Clear();
            _stepTraceTState = 0;
            _exactStepCyclesFollowTrace = false;
            ExecuteStep(sliceRepeatingString: true);
            RefillPrefetchQueue();
            if (!_repContinuation) PrefetchNextOpcode();
        }
        else
        {
            ExecuteStep(sliceRepeatingString: true);
        }
        _coprocessor?.Elapse(LastStepCycles);
        return new CpuStepResult(LastStepCycles, Halted);
    }

    // perf-reviewed 2026-12-31 (286-01): ICpuBatchRunner.StepBatch skips per-step Machine.cs dispatch, trace clear, and prefetch calls in non-exact mode.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public int StepBatch(int maxCycles, out bool halted)
    {
        if (maxCycles <= 0) { halted = Halted; return 0; }
        var cycles = 0;
        var coproc = _coprocessor;
        if (_exactTimingEnabled)
        {
            while (cycles < maxCycles && !_state.Shutdown)
            {
                var step = StepSlice();
                cycles += step.Cycles;
                if (step.Halted || _repContinuation || _state.PendingNmi || (_state.PendingMaskableInterrupt && _state.IF && !_maskableInterruptShadow))
                    break;
                if (step.Cycles == 0) break;
            }
            halted = Halted;
            return cycles;
        }
        while (cycles < maxCycles && !_state.Shutdown)
        {
            ExecuteStep(sliceRepeatingString: true);
            var stepCycles = LastStepCycles;
            if (coproc is not null) coproc.Elapse(stepCycles);
            cycles += stepCycles;
            if (_state.Halted || _repContinuation || _state.PendingNmi || (_state.PendingMaskableInterrupt && _state.IF && !_maskableInterruptShadow))
                break;
            if (stepCycles == 0) break;
        }
        halted = Halted;
        return cycles;
    }

    private void ExecuteStep(bool sliceRepeatingString)
    {
        _sliceRepeatingString = sliceRepeatingString;
        try
        {
            _extraCyclesThisStep = 0;
            _eaExtraCycleThisStep = false;
            var maskableInterruptShadow = _maskableInterruptShadow;

            if (_state.PendingNmi)
            {
                _hasPendingOpcode = false;
                RewindRepForInterrupt();
                _state.PendingNmi = false;
                ServiceInterrupt(2);
                LastStepCycles = InterruptServiceCycles + _extraCyclesThisStep;
                TotalCycles += LastStepCycles;
                return;
            }

            if (_state.PendingMaskableInterrupt && _state.IF && !maskableInterruptShadow)
            {
                _hasPendingOpcode = false;
                RewindRepForInterrupt();
                _state.PendingMaskableInterrupt = false;
                ServiceInterrupt(_state.MaskableInterruptVector);
                LastStepCycles = InterruptServiceCycles + _extraCyclesThisStep;
                TotalCycles += LastStepCycles;
                return;
            }

            if (_trapPending)
            {
                _hasPendingOpcode = false;
                RewindRepForInterrupt();
                _trapPending = false;
                ServiceInterrupt(1);
                LastStepCycles = InterruptServiceCycles + _extraCyclesThisStep;
                TotalCycles += LastStepCycles;
                return;
            }

            if (_state.Halted)
            {
                _repContinuation = false;
                _maskableInterruptShadow = false;
                LastStepCycles = HaltedStepCycles;
                TotalCycles += LastStepCycles;
                return;
            }

            _maskableInterruptShadow = false;
            _interruptShadowForCurrentStep = maskableInterruptShadow;
            ExecuteOneInstruction();
            _interruptShadowForCurrentStep = false;
            _trapPending = _state.TF && !_suppressSingleStep;
            _suppressSingleStep = false;
        }
        finally
        {
            _sliceRepeatingString = false;
        }
    }

    private void RewindRepForInterrupt()
    {
        if (_repContinuation) _state.IP = _repInterruptReturnIp;
        _repContinuation = false;
    }

    /// <summary>Requests the maskable interrupt (INTR-equivalent) with the given 8-bit vector.</summary>
    /// <summary>Requests a maskable interrupt with the given vector.</summary>
    /// <returns>true if accepted (always true for 80286).</returns>
    public bool RequestInterrupt(byte vector)
    {
        _state.MaskableInterruptVector = vector;
        _state.PendingMaskableInterrupt = true;
        return true;
    }

    /// <summary>Jump to address without resetting CPU state (e.g., boot ROM entry).</summary>
    public void Jump(ushort address)
    {
        _repContinuation = false;
        _hasPendingOpcode = false;
        _state.IP = address;
        _state.Halted = false;
        ClearPrefetchQueue();
        if (_exactTimingEnabled) FillPrefetchQueue(PrefetchCapacity * 4 + 2, initializeQueue: true);
    }

    /// <summary>Far jump to CS:IP without resetting other state (e.g., 80286 reset vector F000:FFF0).</summary>
    /// <param name="segment">New code segment.</param>
    /// <param name="offset">New instruction pointer.</param>
    public void JumpFar(ushort segment, ushort offset)
    {
        _repContinuation = false;
        _hasPendingOpcode = false;
        SetSegmentSelector(1, segment, RealModeSegmentCache(1, segment));
        _state.IP = offset;
        _state.Halted = false;
        ClearPrefetchQueue();
        if (_exactTimingEnabled) FillPrefetchQueue(PrefetchCapacity * 4 + 2, initializeQueue: true);
    }

    /// <summary>Whether the CPU is halted (HLT instruction).</summary>
    public bool Halted => _state.Halted;

    /// <summary>Whether protected-mode exception delivery failed twice and shut the processor down.</summary>
    public bool Shutdown => _state.Shutdown;

    /// <summary>Bus activity from the last instruction (OR of all memory/I/O cycles).</summary>
    /// <summary>Current instruction pointer (offset into CS segment).</summary>
    public ushort InstructionPointer => _state.IP;

    /// <summary>Current code segment — paired with <see cref="InstructionPointer"/> to identify
    /// the architectural CS:IP address, e.g. for a caller patching a known ROM address at runtime
    /// (see PcSystem's GLaBIOS boot-device patch).</summary>
    public ushort CodeSegment => _state.CS;

    /// <summary>Whether interrupts are enabled (Interrupt Flag).</summary>
    public bool InterruptsEnabled => _state.IF;

    /// <summary>Whether the CPU can accept a maskable interrupt at the next instruction boundary.</summary>
    public bool CanAcceptMaskableInterrupt =>
        _state.IF && !_maskableInterruptShadow && !_state.PendingNmi && !_state.PendingMaskableInterrupt;

    /// <summary>DL register (low byte of DX) — the INT 13h drive-select convention (0x00=A:,
    /// 0x80=C:); exposed for a caller patching it at a known ROM address (see PcSystem's GLaBIOS
    /// boot-device patch).</summary>
    public byte DL
    {
        get => _state.DL;
        set => _state.DL = value;
    }

    /// <summary>DX register (diagnostyka).</summary>
    public ushort DX => _state.DX;

    /// <summary>AL register (diagnostyka).</summary>
    public byte AL => _state.AL;

    /// <summary>AX register (diagnostyka).</summary>
    public ushort AX => _state.AX;

    /// <summary>BX register (diagnostyka).</summary>
    public ushort BX => _state.BX;

    /// <summary>CX register (diagnostyka).</summary>
    public ushort CX => _state.CX;

    /// <summary>SI register (diagnostyka).</summary>
    public ushort SI => _state.SI;

    /// <summary>Flaga zero (diagnostyka).</summary>
    public bool ZF => _state.ZF;

    /// <summary>Flaga carry (diagnostyka).</summary>
    public bool CF => _state.CF;

    /// <summary>DS register (diagnostyka).</summary>
    public ushort DS => _state.DS;

    /// <summary>ES register (diagnostyka).</summary>
    public ushort ES => _state.ES;

    /// <summary>Requests the non-maskable interrupt (fixed vector 2) — always accepted.</summary>
    public void SetIrq(bool asserted)
    {
        if (asserted) RequestInterrupt(InterruptVector);
        else _state.PendingMaskableInterrupt = false;
    }

    public byte InterruptVector { get; set; }

    public void RaiseNmi() => _state.PendingNmi = true;

    public void RaiseInterrupt(byte vector) => RequestInterrupt(vector);

    public void RaiseMaskableInterrupt(byte vector) => RaiseInterrupt(vector);

    public void Restore(CpuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.CpuName != Name || snapshot.FormatVersion != 1)
            throw new ArgumentException("Migawka nie pasuje do rdzenia Intel 80286.", nameof(snapshot));
        var restored = JsonSerializer.Deserialize<CpuSnapshotState>(snapshot.State)
            ?? throw new ArgumentException("Nieprawidłowa migawka Intel 80286.", nameof(snapshot));
        _state = restored.State;
        _trapPending = restored.TrapPending;
        _maskableInterruptShadow = restored.MaskableInterruptShadow;
        _suppressSingleStep = restored.SuppressSingleStep;
        InterruptVector = restored.InterruptVector;
        _repContinuation = restored.RepContinuation;
        _repDecodedOpcode = restored.RepDecodedOpcode;
        _repNextIp = restored.RepNextIp;
        if (_repDecodedOpcode.HasValue)
        {
            _repPrefix = restored.RepPrefix;
            _segmentOverride = restored.RepSegmentOverride;
            _segmentOverrideRegister = restored.RepSegmentRegister;
        }
        _repInstructionStartIp = restored.RepInstructionStartIp;
        _repInterruptReturnIp = restored.RepInterruptReturnIp;
        _sliceRepeatingString = false;
        if (restored.ExactTimingEnabled is { } exactTimingEnabled)
        {
            _exactTimingEnabled = exactTimingEnabled;
            ClearPrefetchQueue();
            if (restored.PrefetchBytes is { } prefetchBytes && restored.PrefetchOffsets is { } prefetchOffsets &&
                restored.PrefetchSegments is { } prefetchSegments)
            {
                for (var index = 0; index < prefetchBytes.Length; index++)
                    EnqueuePrefetchByte(prefetchSegments[index], prefetchOffsets[index], prefetchBytes[index]);
            }
            _prefetchTransferPhase = restored.PrefetchTransferPhase;
            _prefetchTransferSegment = restored.PrefetchTransferSegment;
            _prefetchTransferOffset = restored.PrefetchTransferOffset;
            _prefetchTransferLow = restored.PrefetchTransferLow;
            _prefetchTransferHigh = restored.PrefetchTransferHigh;
            _prefetchTransferByteCount = restored.PrefetchTransferByteCount;
            _busPreparationOwner = restored.BusPreparationOwner;
            _busPreparationPhase = restored.BusPreparationPhase;
            _busPreparationSegment = restored.BusPreparationSegment;
            _busPreparationOffset = restored.BusPreparationOffset;
            _busPreparationByteCount = restored.BusPreparationByteCount;
            _busPreparationCommitted = restored.BusPreparationCommitted;
            _prefetchHasFetched = restored.PrefetchHasFetched;
            _prefetchStoppedByFullQueue = restored.PrefetchStoppedByFullQueue;
            _hasPendingOpcode = restored.HasPendingOpcode;
            _pendingOpcode = restored.PendingOpcode;
            _pendingOpcodeAddress = restored.PendingOpcodeAddress;
            if (restored.BusTimingVersion == 0)
            {
                // Older snapshots used T1..T4. T3 had already sampled the data.
                if (_prefetchTransferPhase is 3 or 5 or 4)
                {
                    EnqueuePrefetchByte(_prefetchTransferSegment, _prefetchTransferOffset, _prefetchTransferLow);
                    if (_prefetchTransferByteCount == 2)
                        EnqueuePrefetchByte(_prefetchTransferSegment, (ushort)(_prefetchTransferOffset + 1), _prefetchTransferHigh);
                    CompletePrefetchTransfer();
                }
                else if (_prefetchTransferPhase == 2) _prefetchTransferPhase = 1;
            }
        }
        TotalCycles = restored.TotalCycles;
        LastStepCycles = 0;
    }

    public CpuSnapshot Capture()
    {
        var prefetchBytes = new byte[_prefetchCount];
        var prefetchOffsets = new ushort[_prefetchCount];
        var prefetchSegments = new ushort[_prefetchCount];
        for (var index = 0; index < _prefetchCount; index++)
        {
            var slot = (_prefetchHead + index) % PrefetchCapacity;
            prefetchBytes[index] = _prefetchBytes[slot];
            prefetchOffsets[index] = _prefetchOffsets[slot];
            prefetchSegments[index] = _prefetchSegments[slot];
        }

        var snapshotState = new CpuSnapshotState(_state, TotalCycles, _trapPending, _maskableInterruptShadow,
            _suppressSingleStep, InterruptVector, _repContinuation, _repInstructionStartIp, _repInterruptReturnIp,
            _exactTimingEnabled, prefetchBytes, prefetchOffsets, prefetchSegments, _prefetchTransferPhase,
            _prefetchTransferSegment, _prefetchTransferOffset, _prefetchTransferLow, _prefetchTransferHigh,
            _prefetchTransferByteCount, _hasPendingOpcode, _pendingOpcode, _pendingOpcodeAddress,
            _busPreparationOwner, _busPreparationPhase, _busPreparationSegment, _busPreparationOffset,
            _busPreparationByteCount, _busPreparationCommitted, _prefetchHasFetched, _prefetchStoppedByFullQueue,
            false, 0,
            _repContinuation ? _repDecodedOpcode : null, _repNextIp, _repPrefix,
            _segmentOverride, _segmentOverrideRegister, 1);
        return new CpuSnapshot(Name, 1, JsonSerializer.SerializeToUtf8Bytes(snapshotState));
    }

    /// <summary>Pushes FLAGS, then CS, then IP (in that order — IP ends up on top, popped first by
    /// IRET), clears IF/TF, then loads CS:IP from the vector table entry at physical address
    /// vector*4 (offset word, then segment word). See docs/emulation/archive/tasks/E24-cpu-80286.md.</summary>
    internal void ServiceInterrupt(byte vector, bool software = false)
    {
        if (_state.ProtectedModeEnabled)
        {
            ServiceProtectedInterrupt(vector, false, 0, software);
            return;
        }

        Push16(_state.Flags);
        _state.IF = false;
        _state.TF = false;
        Push16(_state.CS);
        Push16(_state.IP);
        _state.Halted = false;

        int vectorAddr = vector * 4;
        var newIp = ReadMem16(0, (ushort)vectorAddr);
        var newCs = ReadMem16(0, (ushort)(vectorAddr + 2));
        _state.IP = newIp;
        SetSegmentSelector(1, newCs, RealModeSegmentCache(1, newCs));
        FlushPrefetchQueue();
    }

    private int _realModeFaultDeliveryDepth;

    private void ServiceFault(byte vector)
    {
        ServiceFault(vector, hasErrorCode: false, errorCode: 0);
    }

    private void ServiceFault(byte vector, ushort errorCode)
    {
        ServiceFault(vector, hasErrorCode: true, errorCode);
    }

    private void ServiceFault(byte vector, bool hasErrorCode, ushort errorCode)
    {
        _state.IP = _instructionStartIp;
        if (!_state.ProtectedModeEnabled)
        {
            if (_restoreStackOnFault)
            {
                _state.SS = _instructionStartSs;
                _state.SP = _instructionStartSp;
            }
            // Błąd podczas dostarczania błędu (np. zapis słowa na stos przy SP=0 przekracza limit segmentu): na 286 to wyłączenie (shutdown),
            // a nie rekurencja bez końca, która przepełniała stos procesu emulatora.
            if (_realModeFaultDeliveryDepth >= 1)
            {
                _state.Shutdown = true;
                _state.Halted = true;
                throw FaultAbort;
            }
            _realModeFaultDeliveryDepth++;
            try { ServiceInterrupt(vector); }
            finally { _realModeFaultDeliveryDepth--; }
            throw FaultAbort;
        }
        if (_protectedFaultDeliveryDepth >= 2)
        {
            _state.Shutdown = true;
            _state.Halted = true;
            throw FaultAbort;
        }
        if (_protectedFaultDeliveryDepth == 1)
        {
            vector = 8;
            hasErrorCode = true;
            errorCode = 0;
        }
        _protectedFaultDeliveryDepth++;
        try
        {
            ServiceProtectedInterrupt(vector, hasErrorCode, errorCode, software: false);
        }
        finally
        {
            _protectedFaultDeliveryDepth--;
        }
        throw FaultAbort;
    }

    private void ServiceProtectedInterrupt(byte vector, bool hasErrorCode, ushort errorCode, bool software)
    {
        uint gateOffset = (uint)vector * 8;
        ushort gateErrorCode = (ushort)(gateOffset + 2);
        if (gateOffset + 7 > _state.IdtrLimit)
        {
            ServiceFault(13, gateErrorCode);
            return;
        }
        uint gateAddress = (_state.IdtrBase + gateOffset) & 0x00FF_FFFF;
        ushort targetIp = (ushort)(_bus.Read(gateAddress) | (_bus.Read(gateAddress + 1) << 8));
        ushort targetSelector = (ushort)(_bus.Read(gateAddress + 2) | (_bus.Read(gateAddress + 3) << 8));
        byte access = _bus.Read(gateAddress + 5);
        byte gateType = (byte)(access & 0x1F);
        if ((access & 0x10) != 0 || gateType is not (5 or 6 or 7) ||
            (software && CurrentPrivilegeLevel > ((access >> 5) & 3)))
        {
            ServiceFault(13, gateErrorCode);
            return;
        }
        if ((access & 0x80) == 0)
        {
            ServiceFault(11, gateErrorCode);
            return;
        }
        if (gateType == 5)
        {
            SwitchTask(targetSelector, nested: true);
            if (hasErrorCode && !_state.Shutdown) Push16(errorCode);
            return;
        }
        if (!TryReadDescriptor(targetSelector, out var code, out uint codeAddress))
        {
            ServiceFault(13, (ushort)(targetSelector & 0xFFFC));
            return;
        }
        byte codeType = (byte)(code.AccessRights & 0x0F);
        bool conforming = (codeType & 0x04) != 0;
        int dpl = (code.AccessRights >> 5) & 3;
        int oldCpl = CurrentPrivilegeLevel;
        if ((code.AccessRights & 0x18) != 0x18 || dpl > oldCpl || (conforming && dpl > oldCpl))
        {
            ServiceFault(13, (ushort)(targetSelector & 0xFFFC));
            return;
        }
        if ((code.AccessRights & 0x80) == 0)
        {
            ServiceFault(11, (ushort)(targetSelector & 0xFFFC));
            return;
        }
        if (targetIp > code.Limit)
        {
            ServiceFault(13, 0);
            return;
        }

        ushort oldSs = _state.SS;
        ushort oldSp = _state.SP;
        ushort oldCs = _state.CS;
        ushort returnIp = _state.IP;
        ushort oldFlags = _state.Flags;
        Cpu80286SegmentCache stack = _state.SsCache;
        ushort newSp = oldSp;
        bool privilegeChange = !conforming && dpl < oldCpl;
        if (privilegeChange)
        {
            uint tssOffset = (uint)(dpl * 4 + 2);
            if (!_state.TrCache.Valid || tssOffset + 3 > _state.TrCache.Limit)
            {
                ServiceFault(10, (ushort)(_state.TrSelector & 0xFFFC));
                return;
            }
            uint tssAddress = (_state.TrCache.Base + tssOffset) & 0x00FF_FFFF;
            newSp = (ushort)(_bus.Read(tssAddress) | (_bus.Read(tssAddress + 1) << 8));
            ushort stackSelector = (ushort)(_bus.Read(tssAddress + 2) | (_bus.Read(tssAddress + 3) << 8));
            if ((stackSelector & 0xFFFC) == 0 || !TryReadDescriptor(stackSelector, out stack, out uint stackAddress))
            {
                ServiceFault(10, (ushort)(stackSelector & 0xFFFC));
                return;
            }
            byte stackAccess = stack.AccessRights;
            if ((stackSelector & 3) != dpl || ((stackAccess >> 5) & 3) != dpl ||
                (stackAccess & 0x1A) != 0x12)
            {
                ServiceFault(10, (ushort)(stackSelector & 0xFFFC));
                return;
            }
            if ((stackAccess & 0x80) == 0)
            {
                ServiceFault(12, (ushort)(stackSelector & 0xFFFC));
                return;
            }
            int requiredBytes = hasErrorCode ? 12 : 10;
            if (newSp < requiredBytes || newSp - 1 > stack.Limit)
            {
                ServiceFault(12, 0);
                return;
            }
            if ((stackAccess & 1) == 0)
            {
                stackAccess |= 1;
                _bus.Write((stackAddress + 5) & 0x00FF_FFFF, stackAccess);
                stack = stack with { AccessRights = stackAccess };
            }
        }

        byte accessed = (byte)(code.AccessRights | 1);
        if (accessed != code.AccessRights)
            _bus.Write((codeAddress + 5) & 0x00FF_FFFF, accessed);
        if (privilegeChange)
        {
            _state.SS = stack.Selector;
            _state.SsCache = stack;
            _state.SP = newSp;
            _state.CS = (ushort)((targetSelector & 0xFFFC) | dpl);
            _state.ProtectedModeEntryPending = false;
            _state.CsCache = code with { Selector = _state.CS, AccessRights = accessed };
            _state.IP = targetIp;
            Push16(oldSs);
            Push16(oldSp);
        }
        Push16(oldFlags);
        Push16(oldCs);
        Push16(returnIp);
        if (hasErrorCode) Push16(errorCode);
        if (!privilegeChange)
        {
            _state.CS = (ushort)((targetSelector & 0xFFFC) | oldCpl);
            _state.ProtectedModeEntryPending = false;
            _state.CsCache = code with { Selector = _state.CS, AccessRights = accessed };
            _state.IP = targetIp;
        }
        _state.TF = false;
        if (gateType == 6) _state.IF = false;
        _state.NT = false;
        _state.Halted = false;
        FlushPrefetchQueue();
    }

    private void ExecuteOneInstruction()
    {
        _instructionStartIp = _repContinuation ? _repInstructionStartIp : _state.IP;
        _instructionStartSp = _state.SP;
        _instructionStartSs = _state.SS;
        _instructionByteCount = 0;
        byte opcode = 0;
        if (_repContinuation && _repDecodedOpcode is { } repeatedOpcode)
        {
            _state.IP = _repNextIp;
            _instructionHadPrefix = true;
            _lastPrefixIp = _repInterruptReturnIp;
            opcode = repeatedOpcode;
            goto dispatch;
        }
        _instructionHadPrefix = _repContinuation;
        _segmentOverride = null;
        _segmentOverrideRegister = Cpu80286SegmentRegister.Unspecified;
        _repPrefix = RepPrefix.None;
        _restoreStackOnFault = false;
        ushort opcodeAddress = _state.IP;
        var opcodeAlreadyRead = false;
        while (true)
        {
            if (!opcodeAlreadyRead)
            {
                opcodeAddress = _state.IP;
                opcode = ReadImm8();
            }
            opcodeAlreadyRead = false;
            switch (opcode)
            {
                case 0x26: _instructionHadPrefix = true; _lastPrefixIp = opcodeAddress; _segmentOverride = _state.ES; _segmentOverrideRegister = Cpu80286SegmentRegister.ES; if (!_repContinuation) _extraCyclesThisStep += 2; goto advancePrefix;
                case 0x2E: _instructionHadPrefix = true; _lastPrefixIp = opcodeAddress; _segmentOverride = _state.CS; _segmentOverrideRegister = Cpu80286SegmentRegister.CS; if (!_repContinuation) _extraCyclesThisStep += 2; goto advancePrefix;
                case 0x36: _instructionHadPrefix = true; _lastPrefixIp = opcodeAddress; _segmentOverride = _state.SS; _segmentOverrideRegister = Cpu80286SegmentRegister.SS; if (!_repContinuation) _extraCyclesThisStep += 2; goto advancePrefix;
                case 0x3E: _instructionHadPrefix = true; _lastPrefixIp = opcodeAddress; _segmentOverride = _state.DS; _segmentOverrideRegister = Cpu80286SegmentRegister.DS; if (!_repContinuation) _extraCyclesThisStep += 2; goto advancePrefix;
                case 0xF0: _instructionHadPrefix = true; _lastPrefixIp = opcodeAddress; if (!_repContinuation) _extraCyclesThisStep += 2; goto advancePrefix; // LOCK; bus locking is not modeled
                case 0xF2: _instructionHadPrefix = true; _lastPrefixIp = opcodeAddress; _repPrefix = RepPrefix.F2; goto advancePrefix;
                case 0xF3: _instructionHadPrefix = true; _lastPrefixIp = opcodeAddress; _repPrefix = RepPrefix.F3; goto advancePrefix;
                default: goto dispatch;
            }

        advancePrefix:
            AdvancePrefetchCycles(1);
            opcodeAddress = _state.IP;
            opcode = ReadImm8(currentCycleQueuePop: true);
            AdvancePrefetchCycles(1);
            opcodeAlreadyRead = true;
            continue;
        }

    dispatch:
        if (!_exactTimingEnabled && !_instructionHadPrefix)
        {
            switch (opcode)
            {
                case 0x90: // NOP
                    LastStepCycles = 3;
                    TotalCycles += 3;
                    return;
                case >= 0x40 and <= 0x47: // INC reg16
                {
                    var reg = opcode & 7;
                    SetReg16(reg, Inc16(GetReg16(reg)));
                    LastStepCycles = 2;
                    TotalCycles += 2;
                    return;
                }
                case >= 0x48 and <= 0x4F: // DEC reg16
                {
                    var reg = opcode & 7;
                    SetReg16(reg, Dec16(GetReg16(reg)));
                    LastStepCycles = 2;
                    TotalCycles += 2;
                    return;
                }
                case >= 0xB8 and <= 0xBF: // MOV reg16,imm16
                    SetReg16(opcode & 7, ReadImm16());
                    LastStepCycles = 2;
                    TotalCycles += 2;
                    return;
                case 0xEB: // JMP rel8
                {
                    var rel = (sbyte)ReadImm8();
                    var target = unchecked((ushort)(_state.IP + rel));
                    if (!_state.ProtectedModeEnabled || target <= _state.CsCache.Limit)
                    {
                        _state.IP = target;
                        LastStepCycles = 7;
                        TotalCycles += 7;
                        return;
                    }
                    _state.IP = unchecked((ushort)(_state.IP - 1));
                    break;
                }
            }
        }
        try
        {
            if (!Opcodes.TryResolve(opcode, out var handler)) RaiseUndefinedOpcode();
            handler!(opcode);
        }
        catch (FaultAbortException)
        {
            LastStepCycles = InterruptServiceCycles + _extraCyclesThisStep;
            TotalCycles += LastStepCycles;
            return;
        }
        int baseCycles = BaseCycles.TryResolve(opcode, out var cost) ? cost : 0;
        if (_eaExtraCycleThisStep && !(_exactTimingEnabled && _exactStepCyclesFollowTrace))
            _extraCyclesThisStep++;
        LastStepCycles = _exactTimingEnabled && _exactStepCyclesFollowTrace
            ? _stepTraceTState
            : baseCycles + _extraCyclesThisStep;
        if (LastStepCycles <= 0)
            throw new InvalidOperationException($"80286 opcode 0x{opcode:X2} completed without cycle accounting.");
        TotalCycles += LastStepCycles;
    }

    /// <summary>REP (unconditional, MOVS/STOS/LODS) vs REPE/REPZ vs REPNE/REPNZ (conditional,
    /// CMPS/SCAS) — both conditional forms share opcode 0xF3, distinguished only by which string
    /// mnemonic follows; see docs/emulation/archive/tasks/E24-cpu-80286.md.</summary>
    private enum RepPrefix { None, F3, F2 }
    private enum BusOwner : byte { None, Prefetch, Eu }
    private enum BusPreparationPhase : byte { None, Tr, Ts, T0, Ready }

    private sealed class FaultAbortException : Exception { }

    private sealed record CpuSnapshotState(Cpu80286State State, long TotalCycles, bool TrapPending, bool MaskableInterruptShadow,
        bool SuppressSingleStep, byte InterruptVector, bool RepContinuation = false, ushort RepInstructionStartIp = 0,
        ushort RepInterruptReturnIp = 0, bool? ExactTimingEnabled = null, byte[]? PrefetchBytes = null,
        ushort[]? PrefetchOffsets = null, ushort[]? PrefetchSegments = null, int PrefetchTransferPhase = 0,
        ushort PrefetchTransferSegment = 0, ushort PrefetchTransferOffset = 0, byte PrefetchTransferLow = 0,
        byte PrefetchTransferHigh = 0, int PrefetchTransferByteCount = 0, bool HasPendingOpcode = false,
        byte PendingOpcode = 0, ushort PendingOpcodeAddress = 0,
        BusOwner BusPreparationOwner = BusOwner.None, BusPreparationPhase BusPreparationPhase = BusPreparationPhase.None,
        ushort BusPreparationSegment = 0, ushort BusPreparationOffset = 0, int BusPreparationByteCount = 0,
        bool BusPreparationCommitted = false, bool PrefetchHasFetched = false, bool PrefetchStoppedByFullQueue = false,
        bool PendingDataBusT4 = false,
        uint PendingDataBusAddress = 0, byte? RepDecodedOpcode = null, ushort RepNextIp = 0,
        RepPrefix RepPrefix = RepPrefix.None, ushort? RepSegmentOverride = null,
        Cpu80286SegmentRegister RepSegmentRegister = Cpu80286SegmentRegister.Unspecified, int BusTimingVersion = 0);
}
