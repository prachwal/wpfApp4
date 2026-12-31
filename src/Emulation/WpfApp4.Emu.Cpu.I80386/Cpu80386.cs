using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.I8086.Fpu;

namespace WpfApp4.Emu.Cpu.I80386;

/// <summary>
/// 80386DX real-mode integer core. Protected-mode descriptor validation, paging and snapshots remain separate work.
/// </summary>
public sealed partial class Cpu80386 : IDebuggableCpu, IInterruptible, IPicInterruptTarget, ICpuShutdownState, ICpuInstructionSlice, ICpuBatchRunner, ICoprocessorHost
{
    private static readonly (string Name, int Bits)[] RegisterDefinitions =
    [
        ("EAX", 32), ("EBX", 32), ("ECX", 32), ("EDX", 32),
        ("ESI", 32), ("EDI", 32), ("EBP", 32), ("ESP", 32), ("EIP", 32), ("EFLAGS", 32),
        ("AX", 16), ("BX", 16), ("CX", 16), ("DX", 16),
        ("SI", 16), ("DI", 16), ("BP", 16), ("SP", 16), ("IP", 16), ("FLAGS", 16),
        ("AL", 8), ("AH", 8), ("BL", 8), ("BH", 8), ("CL", 8), ("CH", 8), ("DL", 8), ("DH", 8),
        ("CS", 16), ("DS", 16), ("SS", 16), ("ES", 16), ("FS", 16), ("GS", 16),
        ("CR0", 32), ("CR2", 32), ("CR3", 32),
        ("DR0", 32), ("DR1", 32), ("DR2", 32), ("DR3", 32), ("DR6", 32), ("DR7", 32),
        ("TR3", 32), ("TR4", 32), ("TR5", 32), ("TR6", 32), ("TR7", 32)
    ];
    private readonly RegisterValue[] _registers = new RegisterValue[RegisterDefinitions.Length];
    private const int TlbEntries = 1024;
    private readonly Cpu80386TlbEntry[] _tlb = new Cpu80386TlbEntry[TlbEntries];
    private readonly uint[] _tlbPteAddress = new uint[TlbEntries];
    private uint _tlbGeneration = 1;
    private uint _codeTlbGeneration;
    private uint _codeTlbLinearPage;
    private uint _codeTlbPhysicalPage;
    private bool _codeTlbUser;
    private uint _cachedPhysCodePage = uint.MaxValue;
    private bool _cachedPhysCodeA20;
    private byte[]? _cachedCodeBuffer;
    private int _cachedCodePageOffset;
    private bool _cachedA20Enabled = true;
    private bool _interruptShadow;
    private bool _setsInterruptShadow;
    private Cpu80386RepeatContinuation? _repeatContinuation;
    internal Cpu80386State State { get; private set; } = new();
    internal IBus Bus { get; }
    private readonly IWideBus _physicalBus;
    private readonly IDirectRamBus? _directRamBus;
    private readonly byte[]? _denseRam;
    private readonly uint _lowRamEnd;
    private readonly uint _highRamStart;
    // Bez stronicowania adres liniowy == fizyczny: pomijamy warstwę tłumaczenia na każdy bajt (gorąca ścieżka).
    private readonly IWideBus _pagedLinearBus;
    private readonly IWideBus _pagedSystemLinearBus;
    private readonly IWordPortBus? _wordPorts;
    private readonly bool _is486;
    private readonly bool _supportsCpuid;
    private readonly byte[] _baseOpcodeCycles;
    internal IWideBus LinearBus => (int)State.CR0 >= 0 ? _physicalBus : _pagedLinearBus;
    internal IWideBus SystemLinearBus => (int)State.CR0 >= 0 ? _physicalBus : _pagedSystemLinearBus;
    internal IPortBus Ports { get; }

    public Cpu80386(IBus bus, IPortBus ports, Cpu80386Model model = Cpu80386Model.I80386DX)
    {
        if (!Enum.IsDefined(model)) throw new ArgumentOutOfRangeException(nameof(model));
        Model = model;
        _is486 = model != Cpu80386Model.I80386DX;
        _supportsCpuid = model == Cpu80386Model.I80486DX2;
        _baseOpcodeCycles = _is486 ? BaseOpcodeCycles486 : BaseOpcodeCycles;
        Bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _physicalBus = bus as IWideBus ?? new FallbackWideBus(bus);
        _directRamBus = bus as IDirectRamBus;
        _denseRam = _directRamBus?.DenseRam;
        _lowRamEnd = _directRamBus?.LowRamEnd ?? 0;
        _highRamStart = _directRamBus?.HighRamStart ?? 0;
        _pagedLinearBus = new LinearMemoryBus(this);
        _pagedSystemLinearBus = new LinearMemoryBus(this, supervisor: true);
        Ports = ports ?? throw new ArgumentNullException(nameof(ports));
        _wordPorts = ports as IWordPortBus;
        Reset();
    }

    public Cpu80386Model Model { get; }
    public string Name => Model switch
    {
        Cpu80386Model.I80386DX => "Intel 80386",
        Cpu80386Model.I80486SX => "Intel 80486SX",
        Cpu80386Model.I80486DX => "Intel 80486DX",
        Cpu80386Model.I80486DX2 => "Intel 80486DX2",
        _ => throw new InvalidOperationException("Nieznany model CPU.")
    };
    public long TotalCycles { get; private set; }
    public bool Halted => State.Halted;
    public bool IsInstructionSliceContinuation { get; private set; }
    public bool Shutdown => State.Shutdown;
    internal byte? LastFaultVector { get; private set; }
    internal string? LastFaultMessage { get; private set; }
    internal string? LastShutdownFault { get; private set; }
    // Linear CS:EIP only; paging is introduced by I303.
    public uint ProgramCounter => unchecked(State.CsCache.Base + State.EIP);
    /// <summary>Default operand and address size for the current code segment.</summary>
    public bool Default32BitCode => (State.CR0 & 1) != 0 && (State.SystemEflags & 0x20000) == 0 && State.CsCache.Default32Bit;
    public byte InterruptVector { get; set; }

    public IReadOnlyList<RegisterValue> Registers
    {
        get
        {
            for (var i = 0; i < RegisterDefinitions.Length; i++)
            {
                var (name, bits) = RegisterDefinitions[i];
                _registers[i] = new(name, GetRegister(name), bits);
            }
            return _registers;
        }
    }

    public long GetRegister(string name) => name.ToUpperInvariant() switch
    {
        "EAX" => State.EAX, "EBX" => State.EBX, "ECX" => State.ECX, "EDX" => State.EDX,
        "ESI" => State.ESI, "EDI" => State.EDI, "EBP" => State.EBP, "ESP" => State.ESP,
        "AX" => State.AX, "BX" => State.BX, "CX" => State.CX, "DX" => State.DX,
        "SI" => State.SI, "DI" => State.DI, "BP" => State.BP, "SP" => State.SP,
        "AL" => State.AL, "AH" => State.AH, "BL" => State.BL, "BH" => State.BH,
        "CL" => State.CL, "CH" => State.CH, "DL" => State.DL, "DH" => State.DH,
        "CS" => State.CS, "DS" => State.DS, "SS" => State.SS,
        "ES" => State.ES, "FS" => State.FS, "GS" => State.GS,
        "EIP" => State.EIP, "IP" => State.IP, "PC" => ProgramCounter,
        "EFLAGS" => State.EFLAGS, "FLAGS" => State.Flags,
        "CR0" => State.CR0, "CR2" => State.CR2, "CR3" => State.CR3,
        "DR0" => State.DR0, "DR1" => State.DR1, "DR2" => State.DR2,
        "DR3" => State.DR3, "DR6" => State.DR6, "DR7" => State.DR7,
        "TR3" => State.TR3, "TR4" => State.TR4, "TR5" => State.TR5,
        "TR6" => State.TR6, "TR7" => State.TR7,
        _ => throw new ArgumentException($"Nieznany rejestr 80386: {name}.", nameof(name))
    };

    /// <summary>Debugger register editing; this does not execute MOV or protected-mode segment loads.</summary>
    public void SetRegister(string name, long value)
    {
        _repeatContinuation = null;
        var dword = unchecked((uint)value);
        var word = unchecked((ushort)value);
        var octet = unchecked((byte)value);
        switch (name.ToUpperInvariant())
        {
            case "EAX": State.EAX = dword; break; case "EBX": State.EBX = dword; break;
            case "ECX": State.ECX = dword; break; case "EDX": State.EDX = dword; break;
            case "ESI": State.ESI = dword; break; case "EDI": State.EDI = dword; break;
            case "EBP": State.EBP = dword; break; case "ESP": State.ESP = dword; break;
            case "EIP": State.EIP = dword; break;
            case "AX": State.AX = word; break; case "BX": State.BX = word; break;
            case "CX": State.CX = word; break; case "DX": State.DX = word; break;
            case "SI": State.SI = word; break; case "DI": State.DI = word; break;
            case "BP": State.BP = word; break; case "SP": State.SP = word; break;
            case "IP": State.IP = word; break;
            case "AL": State.AL = octet; break; case "AH": State.AH = octet; break;
            case "BL": State.BL = octet; break; case "BH": State.BH = octet; break;
            case "CL": State.CL = octet; break; case "CH": State.CH = octet; break;
            case "DL": State.DL = octet; break; case "DH": State.DH = octet; break;
            case "EFLAGS": State.EFLAGS = dword; break; case "FLAGS": State.Flags = word; break;
            // Only real-mode debugger editing is supported here; PM validation belongs to I302.
            case "CS": State.CS = word; State.CsCache = State.CsCache with { Selector = word, Base = (uint)word << 4 }; State.ProtectedModeEntryCplZero = false; break;
            case "DS": State.DS = word; State.DsCache = State.DsCache with { Selector = word, Base = (uint)word << 4 }; break;
            case "SS": State.SS = word; State.SsCache = State.SsCache with { Selector = word, Base = (uint)word << 4 }; break;
            case "ES": State.ES = word; State.EsCache = State.EsCache with { Selector = word, Base = (uint)word << 4 }; break;
            case "FS": State.FS = word; State.FsCache = State.FsCache with { Selector = word, Base = (uint)word << 4 }; break;
            case "GS": State.GS = word; State.GsCache = State.GsCache with { Selector = word, Base = (uint)word << 4 }; break;
            case "CR0": WriteCr0(dword); break; case "CR2": State.CR2 = dword; break; case "CR3": State.CR3 = dword; FlushTlb(); break;
            case "DR0": State.DR0 = dword; break; case "DR1": State.DR1 = dword; break;
            case "DR2": State.DR2 = dword; break; case "DR3": State.DR3 = dword; break;
            case "DR6": State.DR6 = dword; break; case "DR7": State.DR7 = dword; break;
            case "TR3": State.TR3 = dword; break; case "TR4": State.TR4 = dword; break; case "TR5": State.TR5 = dword; break;
            case "TR6": State.TR6 = dword; break; case "TR7": State.TR7 = dword; break;
            default: throw new ArgumentException($"Nieznany rejestr 80386: {name}.", nameof(name));
        }
    }

    public void Reset()
    {
        if (!State.Shutdown) LastShutdownFault = null;
        State.Reset(Model);
        _pendingNativeFpuError = false;
        if (_is486 || _coprocessor is Fpu80387) State.CR0 |= 0x10;
        FlushTlb();
        Array.Clear(_decodeCache);
        _cachedPhysCodePage = uint.MaxValue;
        _cachedCodeBuffer = null;
        RefreshA20();
        _interruptShadow = _setsInterruptShadow = false;
        _repeatContinuation = null;
        IsInstructionSliceContinuation = false;
        TotalCycles = 0;
        InterruptVector = 0;
        LastFaultVector = null;
        LastFaultMessage = null;
    }

    // IRQ is a level, NMI is latched; delivery/acknowledgement is implemented with instruction execution.
    public void SetIrq(bool asserted)
    {
        State.PendingMaskableInterrupt = asserted;
        if (asserted) State.MaskableInterruptVector = InterruptVector;
    }

    public bool CanAcceptMaskableInterrupt => (State.SystemEflags & 0x200) != 0
        && !_interruptShadow && !State.PendingNmi && !State.PendingMaskableInterrupt;

    public void RaiseMaskableInterrupt(byte vector)
    {
        State.MaskableInterruptVector = vector;
        State.PendingMaskableInterrupt = true;
    }

    public void RaiseNmi() => State.PendingNmi = true;

    internal Cpu80386Decoder BeginDecode(Cpu80386RepeatContinuation? continuation = null) => new(State, LinearBus, continuation);

    private sealed class FallbackWideBus(IBus inner) : IWideBus
    {
        public byte Read(uint address) => inner.Read(address);
        public void Write(uint address, byte value) => inner.Write(address, value);
    }

    private sealed class LinearMemoryBus(Cpu80386 cpu, bool supervisor = false) : IWideBus
    {
        public byte Read(uint address) => cpu._physicalBus.Read(cpu.TranslateLinearReadPaged(address, supervisor));

        public void Write(uint address, byte value)
        {
            var physicalAddress = cpu.TranslateLinearWritePaged(address, supervisor);
            cpu._physicalBus.Write(physicalAddress, value);
        }

        public ushort ReadWord(uint address)
        {
            if ((address & 0xFFFu) <= 0xFFEu)
                return cpu._physicalBus.ReadWord(cpu.TranslateLinearReadPaged(address, supervisor));
            var p0 = cpu.TranslateLinearReadPaged(address, supervisor);
            var p1 = cpu.TranslateLinearReadPaged(unchecked(address + 1), supervisor);
            return (ushort)(cpu._physicalBus.Read(p0) | (cpu._physicalBus.Read(p1) << 8));
        }

        public uint ReadDword(uint address)
        {
            if ((address & 0xFFFu) <= 0xFFCu)
                return cpu._physicalBus.ReadDword(cpu.TranslateLinearReadPaged(address, supervisor));
            var p0 = cpu.TranslateLinearReadPaged(address, supervisor);
            var p1 = cpu.TranslateLinearReadPaged(unchecked(address + 1), supervisor);
            var p2 = cpu.TranslateLinearReadPaged(unchecked(address + 2), supervisor);
            var p3 = cpu.TranslateLinearReadPaged(unchecked(address + 3), supervisor);
            return cpu._physicalBus.Read(p0)
                | ((uint)cpu._physicalBus.Read(p1) << 8)
                | ((uint)cpu._physicalBus.Read(p2) << 16)
                | ((uint)cpu._physicalBus.Read(p3) << 24);
        }

        public void WriteWord(uint address, ushort value)
        {
            if ((address & 0xFFFu) <= 0xFFEu)
            {
                cpu._physicalBus.WriteWord(cpu.TranslateLinearWritePaged(address, supervisor), value);
                return;
            }
            var p0 = cpu.TranslateLinearWritePaged(address, supervisor);
            var p1 = cpu.TranslateLinearWritePaged(unchecked(address + 1), supervisor);
            cpu._physicalBus.Write(p0, (byte)value);
            cpu._physicalBus.Write(p1, (byte)(value >> 8));
        }

        public void WriteDword(uint address, uint value)
        {
            if ((address & 0xFFFu) <= 0xFFCu)
            {
                cpu._physicalBus.WriteDword(cpu.TranslateLinearWritePaged(address, supervisor), value);
                return;
            }
            var p0 = cpu.TranslateLinearWritePaged(address, supervisor);
            var p1 = cpu.TranslateLinearWritePaged(unchecked(address + 1), supervisor);
            var p2 = cpu.TranslateLinearWritePaged(unchecked(address + 2), supervisor);
            var p3 = cpu.TranslateLinearWritePaged(unchecked(address + 3), supervisor);
            cpu._physicalBus.Write(p0, (byte)value);
            cpu._physicalBus.Write(p1, (byte)(value >> 8));
            cpu._physicalBus.Write(p2, (byte)(value >> 16));
            cpu._physicalBus.Write(p3, (byte)(value >> 24));
        }
    }

    private readonly record struct Cpu80386TlbEntry(
        uint Generation, uint LinearPage, uint PhysicalPage, byte Flags);

    private void FlushTlb()
    {
        _codeTlbGeneration = 0;
        unchecked { _tlbGeneration++; }
        if (_tlbGeneration == 0)
        {
            Array.Clear(_tlb);
            _tlbGeneration = 1;
        }
    }

    private void InvalidateTlbPage(uint linearAddress)
    {
        var linearPage = linearAddress >> 12;
        if (_codeTlbLinearPage == linearPage) _codeTlbGeneration = 0;
        var slot = (int)(linearPage & (TlbEntries - 1));
        if (_tlb[slot].Generation == _tlbGeneration && _tlb[slot].LinearPage == linearPage)
            _tlb[slot] = default;
    }

}
