// Pochodzi z: personal-007/src/Personal.Cpu.Intel8086/Intel8086Cpu.cs (autor: Przemyslaw Rachwal), licencja MIT.
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.I8086.Fpu;

namespace WpfApp4.Emu.Cpu.I8086;

/// <summary>
/// Intel 8086 CPU — fresh implementation (not a wrap; the 8086 is source-compatible but not
/// binary-compatible with the 8080 family, see docs/emulation/archive/tasks/E24-cpu-8086.md). ModR/M-driven
/// opcode dispatch: the base 256-entry table plus a second dispatch layer (ModR/M's <c>reg</c>
/// field) for the GRP1-GRP5 sub-opcode families. See docs/emulation/archive/tasks/E24-cpu-8086.md for implementation
/// decisions and source links.
/// was built from (registers/memory, encoding, opcode reference, exact flag/BCD formulas, quirks).
/// </summary>
public sealed partial class Cpu8086 : IDebuggableCpu, IInterruptible, ICpuInstructionSlice, ICpuBatchRunner, ICoprocessorHost
{
    private const int InterruptServiceCycles = 50;
    private const int HaltedStepCycles = 2;
    private readonly IBus _bus;
    private Cpu8086State _state;
    private readonly Cpu8086PortAdapter _ports;

    internal ushort? _segmentOverride;
    private RepPrefix _repPrefix;
    private bool _repContinuation;
    private bool _instructionHadPrefix;
    private bool _sliceRepeatingString;
    private ushort _instructionStartIp;
    private ushort _repInstructionStartIp;
    private ushort _repInterruptReturnIp;
    private bool _trapPending;
    private bool _maskableInterruptShadow;
    private bool _interruptShadowForCurrentStep;
    private ushort _lastPrefixIp;
    // Real-8086 single-step quirk: after IRET/POPF (which load a fresh FLAGS that may re-set TF),
    // the trap is NOT taken immediately — the CPU executes ONE more instruction first and only
    // then fires the Trace Interrupt (see StackOverflow "does single step interrupt clear TF";
    // ecm: "after an interrupt call, iret runs one more instruction and then causes a Trace
    // Interrupt"). Without this, a single-step handler that returns via IRET re-traps on the same
    // return address forever (found live: skiselev's 8088_bios CPU-detection code spun in its
    // TF-based 8088-variant test). This flag defers the pending trap by one instruction.
    private bool _suppressSingleStep;
    private int _extraCyclesThisStep;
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
    private bool _pendingDataBusT4;
    private uint _pendingDataBusAddress;
    private int _lastModRmByteTState;
    private int _euBusRequestTState = -1;
    private bool _euBusRequestPending;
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
    /// docs/emulation/archive/tasks/E24-cpu-8086.md. Lower confidence than the other CPUs in this repo (that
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

    /// <param name="is8088">Procesor 8088 z 8-bitową magistralą danych (IBM PC 5150/XT): każdy dostęp do słowa w pamięci kosztuje 4 takty więcej niż w 8086.</param>
    public Cpu8086(IBus bus, IPortBus ports, bool is8088 = false, bool exactTimingEnabled = false)
    {
        _is8088 = is8088;
        _exactTimingEnabled = exactTimingEnabled;
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(ports);
        _bus = bus;
        _state = new Cpu8086State();
        _ports = new Cpu8086PortAdapter(ports);
        RegisterAluFamily();
        RegisterDataTransfer();
        RegisterGroups();
        RegisterStringOps();
        RegisterControlTransfer();
        RegisterProcessorControl();
        RegisterCoprocessorEsc();
        RegisterBaseCycles();
        Reset();
    }

    private readonly bool _is8088;
    private ICoprocessor8087? _coprocessor;

    /// <summary>Czy model liczy czasy 8088 (8-bitowa magistrala) zamiast 8086.</summary>
    public bool Is8088 => _is8088;

    /// <summary>Włącza kolejkę instrukcji 8088/8086. Koszt jej napełniania nakłada się na wolne takty instrukcji.</summary>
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
    internal readonly record struct BusStart(int Cycle, string Status, uint Address, byte Bhe);
    internal IEnumerable<BusStart> LastStepBusStarts => _lastStepBusTrace
        .Where(static entry => entry.Phase == 1 && entry.Bus is "CODE" or "MEMR" or "MEMW")
        .Select(static entry => new BusStart(entry.TState, entry.Bus, entry.Address, entry.Bhe));

    internal byte? PendingOpcode => _hasPendingOpcode ? _pendingOpcode : null;

    private int PrefetchCapacity => _is8088 ? 4 : 6;

    /// <summary>Podłącza koprocesor 8087 (null = brak; ESC są wtedy rozkazami bez skutku, jak w maszynie bez 8087).</summary>
    public void AttachCoprocessor(ICoprocessor8087? coprocessor) => _coprocessor = coprocessor;

    ushort ICoprocessorHost.AX
    {
        get => _state.AX;
        set => _state.AX = value;
    }

    ushort ICoprocessorHost.InstructionOffset => _instructionStartIp;

    int ICoprocessorHost.LinearAddress(ushort segment, ushort offset) => ((segment << 4) + offset) & 0xFFFFF;

    public string Name => _is8088 ? "Intel 8088" : "Intel 8086";
    public uint ProgramCounter => (uint)PhysicalAddress(_state.CS, _state.IP);
    private readonly RegisterValue[] _registers = new RegisterValue[22];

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
        "IP" => _state.IP, "PC" => ProgramCounter, "FLAGS" => _state.Flags,
        _ => throw new ArgumentException($"Nieznany rejestr 8086: {name}.", nameof(name))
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
            case "CS": _state.CS = registerValue; break; case "DS": _state.DS = registerValue; break;
            case "SS": _state.SS = registerValue; break; case "ES": _state.ES = registerValue; break;
            case "IP": _state.IP = registerValue; break;
            case "PC":
            {
                var physicalAddress = unchecked((uint)value) & 0xFFFFF;
                _state.CS = (ushort)(physicalAddress >> 4);
                _state.IP = (ushort)(physicalAddress & 0x0F);
                break;
            }
            case "FLAGS": _state.Flags = registerValue; break;
            default: throw new ArgumentException($"Nieznany rejestr 8086: {name}.", nameof(name));
        }
        ClearPrefetchQueue();
        if (_exactTimingEnabled) FillPrefetchQueue(PrefetchCapacity * 4 + 2, initializeQueue: true);
    }

    public void Reset()
    {
        _state.Reset();
        _pendingDataBusT4 = false;
        TotalCycles = 0;
        LastStepCycles = 0;
        _trapPending = _maskableInterruptShadow = _suppressSingleStep = _interruptShadowForCurrentStep = false;
        _segmentOverride = null;
        _repPrefix = RepPrefix.None;
        _repContinuation = false;
        _sliceRepeatingString = false;
        _instructionStartIp = 0;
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
        _euBusRequestTState = -1;
        _euBusRequestPending = false;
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
        _prefetchStoppedByFullQueue = _is8088 ? _prefetchCount == PrefetchCapacity : _prefetchCount >= 5;
        if (!_prefetchStoppedByFullQueue)
            TryStartPrefetchPreparation(initializeQueue: false, duringTransfer: false, startAtTs: true);
    }

    // SST begins an empty-queue trace with the first opcode in the loader and the
    // following fetch already at T2. T1 occurred before the trace boundary.
    internal void PrimeEmptyQueueInstruction()
    {
        if (!_exactTimingEnabled || !_is8088 || _prefetchCount != 0) throw new InvalidOperationException();
        ClearPrefetchQueue();
        _pendingOpcodeAddress = _state.IP;
        _pendingOpcode = _bus.Read((uint)PhysicalAddress(_state.CS, _state.IP));
        _hasPendingOpcode = true;
        _prefetchTransferSegment = _state.CS;
        _prefetchTransferOffset = (ushort)(_state.IP + 1);
        _prefetchTransferByteCount = 1;
        _prefetchTransferPhase = 1;
        _prefetchHasFetched = true;
    }

    internal byte[] CopyPrefetchQueue()
    {
        var result = new byte[_prefetchCount];
        for (var index = 0; index < result.Length; index++)
            result[index] = _prefetchBytes[(_prefetchHead + index) % PrefetchCapacity];
        return result;
    }

    // perf-reviewed 2026-12-22: ADD/JMP 8088 Release 89.91 -> 91.00 ms exact, 0 B (best of five).
    private void RefillPrefetchQueue()
    {
        if (!_exactTimingEnabled) return;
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

        // A byte arriving at T4 can only be loaded by the EU on the next clock.
        if (_is8088 && !_exactStepCyclesFollowTrace && !_state.Halted && !_repContinuation && !_hasPendingOpcode &&
            _prefetchCount == 1 && _prefetchSegments[_prefetchHead] == _state.CS &&
            _prefetchOffsets[_prefetchHead] == _state.IP && _lastStepBusTrace.Count >= 3 &&
            _lastStepBusTrace[^1].Phase == 4 && _lastStepBusTrace[^2].Phase == 3 &&
            _lastStepBusTrace[^3].Bus == "CODE" && _lastStepBusTrace[^3].Phase == 2)
        {
            LastStepCycles++;
            TotalCycles++;
            AdvancePrefetchCycles(1);
        }
    }

    private void AdvancePrefetchCycles(int cycles)
    {
        if (!_exactTimingEnabled || cycles <= 0) return;
        FillPrefetchQueue(cycles);
    }

    // perf-reviewed 2026-12-23: odd-word MOV/JMP, 100k steps, Release, 0 B:
    // 8086 fast 16.0→15.9 ms, exact 36.9→37.2; 8088 fast 16.0→16.2, exact 39.6→39.5.
    private void RecordBusTState(string bus, int phase, uint address, byte? data = null, bool wordTransfer = false)
    {
        byte bhe = (byte)(wordTransfer || (address & 1) != 0 ? 0 : 1);
        _lastStepBusTrace.Add(new BusTState(_stepTraceTState, bus, phase, address, data is { } value ? value : -1, bhe));
        if (phase == 2 && bus is "CODE" or "MEMR" or "MEMW" && _busPreparationOwner == BusOwner.None && !_euBusRequestPending)
            TryStartPrefetchPreparation(initializeQueue: false, duringTransfer: bus == "CODE", startAtTs: bus != "CODE");
        _stepTraceTState++;
        if (phase is 3 or 4) AdvanceBusPreparation();
    }

    private void RecordIdleTState()
    {
        _lastStepBusTrace.Add(new BusTState(_stepTraceTState, "PASV", 0, 0, -1));
        _stepTraceTState++;
    }

    /// <summary>
    /// Takt magistrali zapisany jako dane. Tekst jest składany dopiero przy odczycie <see cref="LastStepBusTrace"/>:
    /// zatrzymany procesor (HLT) w trybie dokładnego czasu produkuje takt bezczynny co 2 cykle, więc łańcuchy
    /// tworzone na bieżąco dawały ok. 270 MB/s śmieci w bezczynnym DOS-ie. Phase 0 oznacza bezczynny takt Ti.
    /// </summary>
    private readonly record struct BusTState(int TState, string Bus, int Phase, uint Address, int Data, byte Bhe = 1)
    {
        public override string ToString() => Phase == 0
            ? $"{TState}:{Bus}:Ti"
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
        var remainingTransferCycles = 4 - _prefetchTransferPhase;
        AdvancePrefetchCycles(remainingTransferCycles);
    }

    // perf-reviewed 2026-12-22: Release PUSH/POP/JMP, 250k steps, median of three best-of-5:
    // fast 46.13→44.23 ms, exact 87.94→93.89 ms, 0 B; requests now cover stack writes too.
    private void FillPrefetchQueue(int availableCycles, bool initializeQueue = false)
    {
        if (!_exactTimingEnabled) return;
        while (availableCycles-- > 0)
        {
            if (_pendingDataBusT4)
            {
                RecordBusTState("PASV", 4, _pendingDataBusAddress);
                _pendingDataBusT4 = false;
                continue;
            }

            var euRequestDue = _euBusRequestTState >= 0 && _stepTraceTState >= _euBusRequestTState;
            if (_prefetchTransferPhase != 0)
            {
                var phase = _prefetchTransferPhase + 1;
                RecordPrefetchTransferTState(phase);
                if (phase == 4) CompletePrefetchTransfer();

                if (euRequestDue || _euBusRequestPending)
                {
                    _euBusRequestPending = true;
                    if (phase is 2 or 4 && _busPreparationOwner != BusOwner.Eu)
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
                if ((euRequestDue || _euBusRequestPending) && !_busPreparationCommitted)
                {
                    _euBusRequestPending = true;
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

            if (euRequestDue) _euBusRequestPending = true;
            if (_euBusRequestPending)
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
        // A byte fetched from an odd address uses the high bank with A0=1.
        // The address latch retains that odd address even though the bank pair shares A19:A1.
        var busAddress = (uint)PhysicalAddress(_prefetchTransferSegment, _prefetchTransferOffset);
        byte? busData = null;
        if (phase == 3)
        {
            _prefetchTransferLow = _bus.Read(busAddress);
            if (_prefetchTransferByteCount == 2)
                _prefetchTransferHigh = _bus.Read((uint)PhysicalAddress(_prefetchTransferSegment, (ushort)(_prefetchTransferOffset + 1)));
            busData = _prefetchTransferLow;
        }
        else if (phase == 4)
        {
            EnqueuePrefetchByte(_prefetchTransferSegment, _prefetchTransferOffset, _prefetchTransferLow);
            if (_prefetchTransferByteCount == 2)
                EnqueuePrefetchByte(_prefetchTransferSegment, (ushort)(_prefetchTransferOffset + 1), _prefetchTransferHigh);
        }
        _prefetchTransferPhase = phase;
        RecordBusTState(phase <= 2 ? "CODE" : "PASV", phase, busAddress, busData, _prefetchTransferByteCount == 2);
    }

    private void CompletePrefetchTransfer()
    {
        _prefetchTransferPhase = 0;
        _prefetchTransferByteCount = 0;
        _prefetchHasFetched = true;
        _prefetchStoppedByFullQueue = _is8088 ? _prefetchCount == PrefetchCapacity : _prefetchCount >= 5;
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

        var byteCount = _is8088 || (offset & 1) != 0 ? 1 : 2;
        var canStart = initializeQueue ||
            (_is8088
                ? queuedBytes + byteCount <= PrefetchCapacity
                : queuedBytes <= 4 && queuedBytes + byteCount <= PrefetchCapacity);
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

    private void ScheduleEuMemoryAccess(int effectiveAddressCycles)
    {
        if (!_exactTimingEnabled) return;
        _euBusRequestTState = _lastModRmByteTState + effectiveAddressCycles - 2;
    }

    private void ConsumeEuMemoryRequest()
    {
        if (!_exactTimingEnabled || _euBusRequestTState < 0) return;
        while (_busPreparationOwner != BusOwner.Eu || _busPreparationPhase != BusPreparationPhase.Ready || _prefetchTransferPhase != 0)
            AdvancePrefetchCycles(1);
        _euBusRequestTState = -1;
        _euBusRequestPending = false;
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

    // perf-reviewed 2026-12-31: ICpuBatchRunner.StepBatch skips per-step Machine.cs dispatch, trace clear, and prefetch calls in non-exact mode.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public int StepBatch(int maxCycles, out bool halted)
    {
        if (maxCycles <= 0) { halted = Halted; return 0; }
        var cycles = 0;
        var coproc = _coprocessor;
        if (_exactTimingEnabled)
        {
            while (cycles < maxCycles)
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
        while (cycles < maxCycles)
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
    /// <returns>true if accepted (always true for 8086).</returns>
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

    /// <summary>Far jump to CS:IP without resetting other state (e.g., 8086 reset vector F000:FFF0).</summary>
    /// <param name="segment">New code segment.</param>
    /// <param name="offset">New instruction pointer.</param>
    public void JumpFar(ushort segment, ushort offset)
    {
        _repContinuation = false;
        _hasPendingOpcode = false;
        _state.CS = segment;
        _state.IP = offset;
        _state.Halted = false;
        ClearPrefetchQueue();
        if (_exactTimingEnabled) FillPrefetchQueue(PrefetchCapacity * 4 + 2, initializeQueue: true);
    }

    /// <summary>Whether the CPU is halted (HLT instruction).</summary>
    public bool Halted => _state.Halted;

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

    public void Restore(CpuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.CpuName != Name || snapshot.FormatVersion != 1)
            throw new ArgumentException("Migawka nie pasuje do rdzenia Intel 8086.", nameof(snapshot));
        var restored = JsonSerializer.Deserialize<CpuSnapshotState>(snapshot.State)
            ?? throw new ArgumentException("Nieprawidłowa migawka Intel 8086.", nameof(snapshot));
        _state = restored.State;
        _trapPending = restored.TrapPending;
        _maskableInterruptShadow = restored.MaskableInterruptShadow;
        _suppressSingleStep = restored.SuppressSingleStep;
        InterruptVector = restored.InterruptVector;
        _repContinuation = restored.RepContinuation;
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
            _pendingDataBusT4 = restored.PendingDataBusT4;
            _pendingDataBusAddress = restored.PendingDataBusAddress;
            _hasPendingOpcode = restored.HasPendingOpcode;
            _pendingOpcode = restored.PendingOpcode;
            _pendingOpcodeAddress = restored.PendingOpcodeAddress;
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
            _pendingDataBusT4, _pendingDataBusAddress);
        return new CpuSnapshot(Name, 1, JsonSerializer.SerializeToUtf8Bytes(snapshotState));
    }

    /// <summary>Reads the vector, pushes FLAGS, CS and IP, clears IF/TF and loads the handler.
    /// See docs/emulation/archive/tasks/E24-cpu-8086.md.</summary>
    // perf-reviewed 2026-12-23: Release IDIV fault/JMP, 100k steps, median of three
    // best-of-five: fast 21.85→21.01 ms, exact 43.88→43.37 ms, 0 B.
    internal void ServiceInterrupt(byte vector)
    {
        // The 8086 reads both vector words before writing the stack. This matters
        // when SS:SP aliases the interrupt vector table.
        int vectorAddr = vector * 4;
        var newIp = ReadMem16(0, (ushort)vectorAddr);
        var newCs = ReadMem16(0, (ushort)(vectorAddr + 2));
        Push16(_state.Flags);
        _state.IF = false;
        _state.TF = false;
        Push16(_state.CS);
        Push16(_state.IP);
        _state.Halted = false;

        _state.IP = newIp;
        _state.CS = newCs;
        FlushPrefetchQueue();
    }

    /// <summary>#DE (vector 0) — on real 8086 silicon this behaves like a trap, not a modern-x86-style
    /// restartable fault: the pushed return address is the byte AFTER the whole faulting DIV/IDIV/AAM
    /// instruction (same as INT n), not the instruction's own start. Confirmed against the
    /// SingleStepTests/8086 suite (see the E24 implementation report) — an earlier attempt at
    /// this rewound IP to the instruction's start first, which is the 386+ convention, not the
    /// 8086's; by the time Div8/Idiv8/Aam detect the fault, IP has already advanced past the whole
    /// instruction (opcode/ModR/M/displacement/immediate all fetched), which is exactly the address
    /// real hardware pushes — no rewind needed, this is just ServiceInterrupt.</summary>
    private void ServiceFault(byte vector) => ServiceInterrupt(vector);

    private void ExecuteOneInstruction()
    {
        _instructionStartIp = _state.IP;
        _instructionHadPrefix = _repContinuation;
        _segmentOverride = null;
        _repPrefix = RepPrefix.None;
        byte opcode = 0;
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
                case 0x26: _instructionHadPrefix = true; _lastPrefixIp = opcodeAddress; _segmentOverride = _state.ES; if (!_repContinuation) _extraCyclesThisStep += 2; goto advancePrefix;
                case 0x2E: _instructionHadPrefix = true; _lastPrefixIp = opcodeAddress; _segmentOverride = _state.CS; if (!_repContinuation) _extraCyclesThisStep += 2; goto advancePrefix;
                case 0x36: _instructionHadPrefix = true; _lastPrefixIp = opcodeAddress; _segmentOverride = _state.SS; if (!_repContinuation) _extraCyclesThisStep += 2; goto advancePrefix;
                case 0x3E: _instructionHadPrefix = true; _lastPrefixIp = opcodeAddress; _segmentOverride = _state.DS; if (!_repContinuation) _extraCyclesThisStep += 2; goto advancePrefix;
                case 0xF0: case 0xF1: _instructionHadPrefix = true; _lastPrefixIp = opcodeAddress; if (!_repContinuation) _extraCyclesThisStep += 2; goto advancePrefix; // LOCK (+ undocumented 0xF1 alias); bus locking is not modeled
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
        if (!Opcodes.TryResolve(opcode, out var handler))
        {
            throw new NotSupportedException($"Opcode 0x{opcode:X2} not implemented");
        }

        handler!(opcode);
        int baseCycles = BaseCycles.TryResolve(opcode, out var cost) ? cost : 0;
        LastStepCycles = _exactTimingEnabled && _exactStepCyclesFollowTrace
            ? _stepTraceTState
            : baseCycles + _extraCyclesThisStep;
        if (LastStepCycles <= 0)
            throw new InvalidOperationException($"8086 opcode 0x{opcode:X2} completed without cycle accounting.");
        TotalCycles += LastStepCycles;
    }

    /// <summary>REP (unconditional, MOVS/STOS/LODS) vs REPE/REPZ vs REPNE/REPNZ (conditional,
    /// CMPS/SCAS) — both conditional forms share opcode 0xF3, distinguished only by which string
    /// mnemonic follows; see docs/emulation/archive/tasks/E24-cpu-8086.md.</summary>
    private enum RepPrefix { None, F3, F2 }
    private enum BusOwner : byte { None, Prefetch, Eu }
    private enum BusPreparationPhase : byte { None, Tr, Ts, T0, Ready }

    private sealed record CpuSnapshotState(Cpu8086State State, long TotalCycles, bool TrapPending, bool MaskableInterruptShadow,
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
        uint PendingDataBusAddress = 0);
}
