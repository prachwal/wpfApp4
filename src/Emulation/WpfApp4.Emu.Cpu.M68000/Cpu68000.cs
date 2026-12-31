using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Cpu.M68000;

/// <summary>Motorola M68k CPU model selector.</summary>
public enum M68kCpuModel
{
    Mc68000 = 0,
    Mc68ec020 = 1,
    Mc68ec030 = 2,
    Mc68030 = 3
}

/// <summary>Instruction-level Motorola MC68000 core (extended by Cpu68020).</summary>
public partial class Cpu68000 : IDebuggableCpu, IInterruptible, ICpuBatchRunner, ICpuShutdownState
{
    internal const ushort SupervisorBit = 0x2000;
    internal const ushort MasterBit = 0x1000;
    private const ushort SrMask68000 = 0xA71F;
    private const ushort SrMask68020 = 0xF71F;
    internal const int ICacheLineCount = 64;
    internal const uint ICacheInvalid = 0xFFFF_FFFFu;
    internal const uint CacrEnable = 0x0001u;
    internal const uint CacrFreeze = 0x0002u;
    internal const uint CacrClearEntry = 0x0004u;
    internal const uint CacrClearCache = 0x0008u;
    private readonly IBus _bus;
    private readonly IM68kBus? _m68kBus;
    private readonly IM68k32BitBus? _m68k32BitBus;
    private readonly M68kCpuModel _model;
    internal readonly uint _addressMask;
    private bool _mmuEnabled;
    protected bool MmuEnabled { get => _mmuEnabled; set => _mmuEnabled = value; }
    private readonly RegisterValue[] _registers;
    internal readonly uint[] _dataAddress = new uint[16];
    internal readonly uint[]? _icacheTags;
    internal readonly ushort[]? _icacheData;
    private bool _lastProgramFetchHitCache;
    private bool _irdHitCache;
    private bool _ircHitCache;
    internal uint _pc;
    internal uint _usp;
    internal uint _ssp;
    internal uint _isp;
    internal uint _msp;
    internal uint _vbr;
    internal uint _cacr;
    internal uint _caar;
    internal byte _sfc;
    internal byte _dfc;
    internal ushort _sr;
    internal ushort _ird;
    internal ushort _irc;
    internal bool _prefetchValid;
    private long _totalCycles;
    internal int _exceptionCycles;
    internal uint _exceptionReturnPc;
    internal uint _instructionPc;
    private ushort _instructionIrc;
    private ushort _instructionOpcode;
    internal bool _halted;
    internal bool _shutdown;
    internal bool EnableTraceException { get; set; } = true;
    private bool _irq;
    private int _interruptLevel;
    private bool _interruptPending;

    public Cpu68000(IBus bus, M68kCpuModel model = M68kCpuModel.Mc68000)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _bus = bus;
        _m68kBus = bus as IM68kBus;
        _m68k32BitBus = model >= M68kCpuModel.Mc68ec020 ? bus as IM68k32BitBus : null;
        _model = model;
        _addressMask = model >= M68kCpuModel.Mc68ec030 ? 0xFFFF_FFFFu : 0x00FF_FFFFu;
        _registers = CreateRegisters(model);
        if (model >= M68kCpuModel.Mc68ec020)
        {
            _icacheTags = new uint[ICacheLineCount];
            _icacheData = new ushort[ICacheLineCount * 2];
        }
        Reset();
    }

    public M68kCpuModel Model => _model;
    internal bool Is68020 => _model >= M68kCpuModel.Mc68ec020;
    internal bool Is68030 => _model is M68kCpuModel.Mc68ec030 or M68kCpuModel.Mc68030;
    public virtual string Name => _model switch
    {
        M68kCpuModel.Mc68030 => "Motorola 68030",
        M68kCpuModel.Mc68ec030 => "Motorola 68EC030",
        M68kCpuModel.Mc68ec020 => "Motorola 68EC020",
        _ => "Motorola 68000"
    };
    public long TotalCycles => _totalCycles;
    public bool Halted => _halted;
    public bool Shutdown => _shutdown;
    public uint ProgramCounter => _pc & _addressMask;
    public IReadOnlyList<RegisterValue> Registers { get { UpdateRegisters(); return _registers; } }

    public void Reset()
    {
        Array.Clear(_dataAddress);
        _usp = _ssp = _isp = _msp = 0;
        _vbr = _cacr = _caar = 0;
        _sfc = _dfc = 0;
        InvalidateInstructionCache();
        _sr = 0x2700;
        _pc = 0;
        _totalCycles = 0;
        _exceptionCycles = 0;
        _halted = _shutdown = false;
        _irq = false;
        _interruptLevel = 0;
        _interruptPending = false;
        try
        {
            _isp = _ssp = ReadLong(0, M68kFunctionCode.SupervisorProgram);
            _dataAddress[15] = _ssp;
            _pc = ReadLong(4, M68kFunctionCode.SupervisorProgram) & _addressMask;
            _ird = ReadProgramWord(_pc);
            _irdHitCache = _lastProgramFetchHitCache;
            _irc = ReadProgramWord((_pc + 2) & _addressMask);
            _ircHitCache = _lastProgramFetchHitCache;
            _prefetchValid = true;
        }
        catch (IndexOutOfRangeException)
        {
            _pc = _ird = _irc = 0;
            _prefetchValid = false;
        }
        UpdateRegisters();
    }

    // perf-reviewed 2026-12-08: moved UpdateRegisters() to lazy Registers getter and added SR.T trace check; measured 6.637 -> 1.008 ms / 25k NOPs (Release, best of 5), 0 B.
    public CpuStepResult Step()
    {
        if (_shutdown) { _totalCycles += 4; return new CpuStepResult(4, _halted); }
        _exceptionCycles = 0;
        _suppressTrace = false;
        if (_interruptPending && TryAcceptInterrupt(out var interruptCycles))
        {
            _totalCycles += interruptCycles;
            return new CpuStepResult(interruptCycles, _halted);
        }
        if (_halted)
        {
            _totalCycles += 4;
            return new CpuStepResult(4, true);
        }
        if (!_prefetchValid)
        {
            RefillPrefetch();
            if (_exceptionCycles != 0)
            {
                _totalCycles += _exceptionCycles;
                return new CpuStepResult(_exceptionCycles, _halted);
            }
        }
        var tracePending = EnableTraceException && (_sr & 0x8000) != 0;
        var opcode = _ird;
        _instructionOpcode = opcode;
        _instructionPc = _pc;
        _instructionIrc = _irc;
        int cycles;
        if (opcode == 0x4E72)
        {
            cycles = ExecuteStop(opcode);
        }
        else
        {
            var opcodeHitCache = _irdHitCache;
            _ird = _irc;
            _irdHitCache = _ircHitCache;
            _pc = (_pc + 2) & _addressMask;
            _exceptionReturnPc = _pc;
            var skipPrefetch = Is68020 && (
                opcode is 0x4E75 or 0x4E77 or 0x4E73 ||
                (opcode & 0xFFF8) == 0x4ED0 ||
                ((opcode & 0xFF00) == 0x6000 && (opcode & 0x00FF) is not (0 or 0xFF)));
            if (!skipPrefetch)
            {
                _irc = ReadProgramWord((_pc + 2) & _addressMask);
                _ircHitCache = _lastProgramFetchHitCache;
                if (_exceptionCycles != 0)
                {
                    _totalCycles += _exceptionCycles;
                    return new CpuStepResult(_exceptionCycles, _halted);
                }
            }
            cycles = Execute(opcode) + _exceptionCycles;
            if (Is68020 && opcodeHitCache && _exceptionCycles == 0 && !IsFixedTimingMulDiv(opcode))
                cycles = Math.Max(2, cycles >> 1);
        }
        if (tracePending && !_suppressTrace && !_shutdown)
        {
            RaiseException(9);
            cycles += 34;
        }
        _totalCycles += cycles;
        return new CpuStepResult(cycles, _halted);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public int StepBatch(int maxCycles, out bool halted)
    {
        if (maxCycles <= 0) { halted = _halted || _shutdown; return 0; }
        var cycles = 0;
        long batchTotal = 0;
        var addressMask = _addressMask;
        var is68020 = Is68020;
        var traceEnabled = EnableTraceException;
        while (cycles < maxCycles && !_shutdown)
        {
            if (_interruptPending || _halted || !_prefetchValid || (traceEnabled && (_sr & 0x8000) != 0))
            {
                _totalCycles += batchTotal;
                batchTotal = 0;
                var step = Step();
                if (step.Cycles == 0) break;
                cycles += step.Cycles;
                continue;
            }
            var opcode = _ird;
            if (opcode == 0x4E72) // STOP
            {
                _totalCycles += batchTotal;
                batchTotal = 0;
                var step = Step();
                if (step.Cycles == 0) break;
                cycles += step.Cycles;
                continue;
            }
            _exceptionCycles = 0;
            _suppressTrace = false;
            _instructionOpcode = opcode;
            _instructionPc = _pc;
            _instructionIrc = _irc;
            var opcodeHitCache = _irdHitCache;
            _ird = _irc;
            _irdHitCache = _ircHitCache;
            var nextPc = (_pc + 2) & addressMask;
            _pc = nextPc;
            _exceptionReturnPc = nextPc;
            if (!is68020 || !(opcode is 0x4E75 or 0x4E77 or 0x4E73 || (opcode & 0xFFF8) == 0x4ED0 || ((opcode & 0xFF00) == 0x6000 && (opcode & 0x00FF) is not (0 or 0xFF))))
            {
                _irc = ReadProgramWord((nextPc + 2) & addressMask);
                _ircHitCache = _lastProgramFetchHitCache;
                if (_exceptionCycles != 0)
                {
                    batchTotal += _exceptionCycles;
                    cycles += _exceptionCycles;
                    continue;
                }
            }
            var stepCycles = Execute(opcode) + _exceptionCycles;
            if (is68020 && opcodeHitCache && _exceptionCycles == 0 && !IsFixedTimingMulDiv(opcode))
                stepCycles = Math.Max(2, stepCycles >> 1);
            batchTotal += stepCycles;
            cycles += stepCycles;
        }
        _totalCycles += batchTotal;
        halted = _halted || _shutdown;
        return cycles;
    }

    public void SetIrq(bool asserted) { _irq = asserted; _interruptPending = asserted || _interruptLevel != 0; }
    public void RaiseNmi() => SetInterruptLevel(7);
    public void SetInterruptLevel(int level) { _interruptLevel = Math.Clamp(level, 0, 7); _interruptPending = _irq || _interruptLevel != 0; }

    private bool TryAcceptInterrupt(out int cycles)
    {
        cycles = 0;
        var level = Math.Max(_interruptLevel, _irq ? 1 : 0);
        var mask = (_sr >> 8) & 7;
        if (level == 0 || (level != 7 && level <= mask)) return false;

        var vector = _m68kBus?.AcknowledgeInterrupt(level) ?? 0xFF;
        if (vector == 0xFF) vector = (byte)(24 + level);
        _halted = false;
        if (Is68020 && Master)
        {
            var oldSr = _sr;
            var vectorOffset = (ushort)(vector * 4);
            // Push Format $0 frame on MSP (currently active A7)
            _dataAddress[15] = unchecked(_dataAddress[15] - 8);
            var mspFrame = _dataAddress[15];
            WriteWord(mspFrame + 6, vectorOffset, M68kFunctionCode.SupervisorData);
            WriteLong(mspFrame + 2, _pc, M68kFunctionCode.SupervisorData);
            WriteWord(mspFrame, oldSr, M68kFunctionCode.SupervisorData);
            _msp = _dataAddress[15];
            // Clear M bit (switching active A7 to ISP) and update interrupt mask / clear trace
            _sr = (ushort)((_sr & ~(0x8000 | MasterBit | 0x0700)) | (level << 8));
            _dataAddress[15] = _isp;
            // Push Format $1 throwaway frame on ISP
            _dataAddress[15] = unchecked(_dataAddress[15] - 8);
            var ispFrame = _dataAddress[15];
            WriteWord(ispFrame + 6, (ushort)(0x1000 | vectorOffset), M68kFunctionCode.SupervisorData);
            WriteLong(ispFrame + 2, _pc, M68kFunctionCode.SupervisorData);
            WriteWord(ispFrame, oldSr, M68kFunctionCode.SupervisorData);
            _isp = _ssp = _dataAddress[15];
            if (!_shutdown)
            {
                _pc = ReadLong((_vbr + vectorOffset) & _addressMask, M68kFunctionCode.SupervisorProgram) & _addressMask;
                _ird = ReadProgramWord(_pc);
                _irdHitCache = _lastProgramFetchHitCache;
                _irc = ReadProgramWord((_pc + 2) & _addressMask);
                _ircHitCache = _lastProgramFetchHitCache;
                _prefetchValid = !_shutdown;
            }
        }
        else
        {
            RaiseExceptionFrame(vector, false, 0, false);
            _sr = (ushort)((_sr & ~0x0700) | (level << 8));
        }
        _interruptLevel = 0;
        _irq = false;
        _interruptPending = false;
        cycles = 44;
        return true;
    }

    public virtual long GetRegister(string name) => name.ToUpperInvariant() switch
    {
        "PC" => _pc, "SR" => _sr, "CCR" => _sr & 0x1F, "USP" => _usp, "SSP" => _ssp,
        "SP" => _dataAddress[15],
        "VBR" when Is68020 => _vbr,
        "CACR" when Is68020 => _cacr,
        "CAAR" when Is68020 => _caar,
        "SFC" when Is68020 => _sfc,
        "DFC" when Is68020 => _dfc,
        "MSP" when Is68020 => _msp,
        "ISP" when Is68020 => _isp,
        _ when TryRegister(name, out var index) => _dataAddress[index],
        _ => throw new ArgumentException($"Unknown register: {name}.", nameof(name))
    };

    public virtual void SetRegister(string name, long value)
    {
        var key = name.ToUpperInvariant();
        switch (key)
        {
            case "PC":
                _pc = (uint)value & _addressMask;
                _prefetchValid = false;
                break;
            case "SR": SetStatusRegister((ushort)value); break;
            case "CCR": _sr = (ushort)((_sr & 0xFFE0) | ((ushort)value & 0x1F)); break;
            case "USP": _usp = (uint)value; if (!Supervisor) _dataAddress[15] = _usp; break;
            case "SSP": _ssp = _isp = (uint)value; if (Supervisor && !Master) _dataAddress[15] = _ssp; break;
            case "SP": _dataAddress[15] = (uint)value; SyncStackPointer(); break;
            case "VBR" when Is68020: _vbr = (uint)value; break;
            case "CACR" when Is68020: WriteCacr((uint)value); break;
            case "CAAR" when Is68020: _caar = (uint)value; break;
            case "SFC" when Is68020: _sfc = (byte)(value & 7); break;
            case "DFC" when Is68020: _dfc = (byte)(value & 7); break;
            case "MSP" when Is68020: _msp = (uint)value; if (Supervisor && Master) _dataAddress[15] = _msp; break;
            case "ISP" when Is68020: _isp = _ssp = (uint)value; if (Supervisor && !Master) _dataAddress[15] = _isp; break;
            default:
                if (!TryRegister(key, out var index)) throw new ArgumentException($"Unknown register: {name}.", nameof(name));
                _dataAddress[index] = (uint)value;
                if (index == 15) SyncStackPointer();
                break;
        }
    }

    public CpuSnapshot Capture()
    {
        using var stream = new MemoryStream(Is68020 ? 128 : 96);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        foreach (var value in _dataAddress) writer.Write(value);
        writer.Write(_pc); writer.Write(_usp); writer.Write(_ssp); writer.Write(_sr);
        writer.Write(_ird); writer.Write(_irc); writer.Write(_totalCycles);
        writer.Write(_halted); writer.Write(_shutdown); writer.Write(_irq); writer.Write(_interruptLevel);
        writer.Write(_prefetchValid);
        if (Is68020)
        {
            writer.Write(_vbr);
            writer.Write(_cacr);
            writer.Write(_caar);
            writer.Write(_msp);
            writer.Write(_isp);
            writer.Write(_sfc);
            writer.Write(_dfc);
            WriteExtraState(writer);
        }
        return new CpuSnapshot(Name, 1, stream.ToArray());
    }

    protected virtual void WriteExtraState(BinaryWriter writer) { }
    protected virtual void ReadExtraState(BinaryReader reader, Stream stream) { }

    public void Restore(CpuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.CpuName != Name || snapshot.FormatVersion != 1) throw new ArgumentException($"Incompatible {Name} snapshot.", nameof(snapshot));
        using var stream = new MemoryStream(snapshot.State, false);
        using var reader = new BinaryReader(stream);
        for (var i = 0; i < _dataAddress.Length; i++) _dataAddress[i] = reader.ReadUInt32();
        _pc = reader.ReadUInt32() & _addressMask; _usp = reader.ReadUInt32(); _ssp = reader.ReadUInt32();
        _sr = reader.ReadUInt16(); _ird = reader.ReadUInt16(); _irc = reader.ReadUInt16();
        _totalCycles = reader.ReadInt64(); _halted = reader.ReadBoolean(); _shutdown = reader.ReadBoolean();
        _irq = reader.ReadBoolean(); _interruptLevel = reader.ReadInt32(); _interruptPending = _irq || _interruptLevel != 0;
        _prefetchValid = stream.Position < stream.Length && reader.ReadBoolean();
        if (Is68020 && stream.Position < stream.Length)
        {
            _vbr = reader.ReadUInt32();
            _cacr = reader.ReadUInt32();
            _caar = reader.ReadUInt32();
            _msp = reader.ReadUInt32();
            _isp = reader.ReadUInt32();
            _sfc = reader.ReadByte();
            _dfc = reader.ReadByte();
            ReadExtraState(reader, stream);
        }
        else
        {
            _vbr = _cacr = _caar = _msp = 0;
            _isp = _ssp;
            _sfc = _dfc = 0;
        }
        InvalidateInstructionCache();
        UpdateRegisters();
    }

    private static bool IsFixedTimingMulDiv(ushort opcode) =>
        (((opcode >> 12) is 8 or 12) && ((opcode >> 6) & 3) == 3) ||
        (opcode & 0xFF80) == 0x4C00;

    protected virtual bool TryExecuteExtended(ushort opcode, out int cycles) { cycles = 0; return false; }
    protected virtual bool ExecuteBitfield(ushort opcode, out int cycles) { cycles = 0; return false; }
    protected virtual int ExecuteRte68020() => 20;
    protected virtual void WriteCacr(uint value) { }
    protected virtual void InvalidateInstructionCache() { }

    internal void ApplyStatusRegister(ushort value) => SetStatusRegister(value);
    internal bool IsSupervisorMode => Supervisor;
    internal bool IsMasterMode => Master;

    private bool Supervisor => (_sr & SupervisorBit) != 0;
    private bool Master => Is68020 && (_sr & MasterBit) != 0;
    internal M68kFunctionCode CurrentProgramFunctionCode => Supervisor ? M68kFunctionCode.SupervisorProgram : M68kFunctionCode.UserProgram;
    private M68kFunctionCode CurrentDataFunctionCode => Supervisor ? M68kFunctionCode.SupervisorData : M68kFunctionCode.UserData;

    private void SetStatusRegister(ushort value)
    {
        var wasSupervisor = Supervisor;
        var wasMaster = Master;
        _sr = (ushort)(value & (Is68020 ? SrMask68020 : SrMask68000));
        var nowSupervisor = Supervisor;
        var nowMaster = Master;
        if (wasSupervisor == nowSupervisor && wasMaster == nowMaster) return;
        if (!wasSupervisor) _usp = _dataAddress[15];
        else if (wasMaster) _msp = _dataAddress[15];
        else _isp = _ssp = _dataAddress[15];
        if (!nowSupervisor) _dataAddress[15] = _usp;
        else if (nowMaster) _dataAddress[15] = _msp;
        else _dataAddress[15] = _isp;
    }

    internal void SyncStackPointer()
    {
        if (!Supervisor) _usp = _dataAddress[15];
        else if (Master) _msp = _dataAddress[15];
        else _isp = _ssp = _dataAddress[15];
    }

    private static RegisterValue[] CreateRegisters(M68kCpuModel model)
    {
        var is68020 = model >= M68kCpuModel.Mc68ec020;
        var is68030 = model == M68kCpuModel.Mc68030;
        var result = new RegisterValue[is68030 ? 32 : is68020 ? 26 : 19];
        for (var i = 0; i < 8; i++) result[i] = new RegisterValue($"D{i}", 0, 32);
        for (var i = 0; i < 8; i++) result[8 + i] = new RegisterValue($"A{i}", 0, 32);
        result[16] = new RegisterValue("PC", 0, model >= M68kCpuModel.Mc68ec030 ? 32 : 24); result[17] = new RegisterValue("SR", 0, 16); result[18] = new RegisterValue("CCR", 0, 5);
        if (is68020)
        {
            result[19] = new RegisterValue("VBR", 0, 32);
            result[20] = new RegisterValue("CACR", 0, 32);
            result[21] = new RegisterValue("CAAR", 0, 32);
            result[22] = new RegisterValue("SFC", 0, 3);
            result[23] = new RegisterValue("DFC", 0, 3);
            result[24] = new RegisterValue("MSP", 0, 32);
            result[25] = new RegisterValue("ISP", 0, 32);
        }
        if (is68030)
        {
            result[26] = new RegisterValue("TC", 0, 32);
            result[27] = new RegisterValue("SRP", 0, 64);
            result[28] = new RegisterValue("CRP", 0, 64);
            result[29] = new RegisterValue("TT0", 0, 32);
            result[30] = new RegisterValue("TT1", 0, 32);
            result[31] = new RegisterValue("MMUSR", 0, 16);
        }
        return result;
    }

    protected virtual void UpdateExtraRegisters(RegisterValue[] registers) { }

    private void UpdateRegisters()
    {
        for (var i = 0; i < 16; i++) _registers[i] = _registers[i] with { Value = _dataAddress[i] };
        _registers[16] = _registers[16] with { Value = _pc };
        _registers[17] = _registers[17] with { Value = _sr };
        _registers[18] = _registers[18] with { Value = _sr & 0x1F };
        if (Is68020)
        {
            _registers[19] = _registers[19] with { Value = _vbr };
            _registers[20] = _registers[20] with { Value = _cacr };
            _registers[21] = _registers[21] with { Value = _caar };
            _registers[22] = _registers[22] with { Value = _sfc };
            _registers[23] = _registers[23] with { Value = _dfc };
            _registers[24] = _registers[24] with { Value = _msp };
            _registers[25] = _registers[25] with { Value = _isp };
        }
        if (_model == M68kCpuModel.Mc68030) UpdateExtraRegisters(_registers);
    }

    private static bool TryRegister(string name, out int index)
    {
        if (name.Length == 2 && name[0] is 'D' or 'A' && name[1] is >= '0' and <= '7')
        { index = name[1] - '0' + (name[0] == 'A' ? 8 : 0); return true; }
        index = 0; return false;
    }
}
