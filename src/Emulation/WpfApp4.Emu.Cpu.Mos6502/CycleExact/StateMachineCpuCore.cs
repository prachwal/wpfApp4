// Adapted from owner project E:\emulators\vibe-emulator-002, src/Mos6502/CycleExact/StateMachineCpuCore.cs.
using WpfApp4.Emu.Cpu.Mos6502;

namespace WpfApp4.Emu.Cpu.Mos6502.CycleExact;

public enum CpuAction
{
    Lda, Ldx, Ldy, Sta, Stx, Sty, Adc, Sbc,
    Inc, Dec, Inx, Dex, Iny, Dey,
    Tax, Tay, Txa, Tya, Jmp, Nop, Brk,
    Stz, IncA, DecA,
    Tsx, Txs, Clc, Sec, Cli, Sei, Clv, Cld, Sed,

    // Etap A: logika i porównania (opkody Read; bez zmian faz).
    And, Ora, Eor, Cmp, Cpx, Cpy, Bit,

    // Etap B: przesunięcia i rotacje. Wariant pamięciowy to RMW, akumulatorowy to Accumulator.
    Asl, Lsr, Rol, Ror,

    // Etap C: rozgałęzienia warunkowe (OpKind.Branch; warunek sprawdzany w fazie BranchTaken).
    Bpl, Bmi, Bvc, Bvs, Bcc, Bcs, Bne, Beq,

    // Etap D: stos. Push zapisuje pod $0100+S i dekrementuje S; pull czyta spod $0100+S po inkrementacji.
    Pha, Php, Pla, Plp,

    // Etap E: sterowanie. Jsr odkłada adres powrotu (PCH, PCL) i skacze; Rts zdejmuje PC i dodaje 1;
    // Rti zdejmuje P (maska jak PLP), potem PC bez inkrementacji.
    Jsr, Rts, Rti,

    // Etap H: opkody wyłącznie 65C02. Phx/Phy/Plx/Ply korzystają z faz Push/Pull (etap D);
    // Rmb/Smb czyszczą/ustawiają bit o numerze z CpuOpcode.BitNumber w pamięci (zp, RMW);
    // Bbr/Bbs to gałęzie testujące bit pamięci (tryb zp,rel); Bra to gałąź bezwarunkowa;
    // Tsb/Trb to RMW z akumulatorem (Z z A & M); Wai czeka na IRQ, Stp zatrzymuje rdzeń.
    Phx, Phy, Plx, Ply, Rmb, Smb, Bbr, Bbs, Bra, Tsb, Trb, Wai, Stp,

    // Etap J: nieoficjalne NMOS. Rodziny łączące (RMW + ALU) i niestabilne (wynik zależy od układu —
    // zachowanie z wektorów): patrz OpcodeCatalog.Nmos.Unofficial.cs.
    Slo, Rla, Sre, Rra, Dcp, Isc,
    Lax, Sax, Anc, Alr, Arr, Axs,
    Las, Tas, Shx, Shy, Ahx, Xaa,

    // Etap I: NOP 65C02 w trybie abs (5C/DC/FC) czyta dummy spod PC-1, nie spod operandu —
    // NMOS-owe NOP-y (0C/1C/…) czytają operand, więc mają zwykłe Nop.
    NopDummy,

    // Etap K: KIL/JAM — rdzeń zatrzymuje się bez wyjątku. Akcja jest jawna (nie „nieznany bajt”),
    // a sekwencję dostępów wybiera OpKind.Kil.
    Kil,
}

public enum OpKind
{
    Read,
    Write,
    ReadModifyWrite,
    Implied,
    Jump,
    Accumulator,

    // Etap C: rozgałęzienia warunkowe. Mają własną fazę (BranchTaken), bo cykle zależą od warunku
    // i przekroczenia strony — nie da się ich wyrazić przez Read ani Jump.
    Branch,

    // Etap D: stos. Push = dummy read spod PC + zapis pod $0100+S; pull = dummy read spod PC
    // + dummy read spod $0100+S + odczyt spod $0100+S po inkrementacji. Osobne rodzaje, bo liczba
    // faz (3 vs 4) wynika z sekwencji dostępów, nie z trybu adresowania (wszystkie Implied).
    Push,
    Pull,

    // Etap E: podprogramy i powroty. JSR/RTS/RTI mają własne fazy, bo sekwencje dostępów
    // (push adresu, pull PC/P, dummy ready) nie mieszczą się w Read/Write/Jump.
    Subroutine,

    // Etap F: BRK. Sekwencja siedmiu cykli: sygnatura, trzy pushy (PCH/PCL/P|B=1) i wektor
    // $FFFE/$FFFF — ta sama maszyna faz obsługuje też IRQ/NMI (wektor i inkrementacja PC
    // zależą od źródła, nie od tabeli).
    Interrupt,

    // Etap H: BBR/BBS (tryb zp,rel). Dwa odczyty zp (dummy i właściwy — wektory wdc65c02),
    // potem operand rel i — przy skoku — dummy read spod PC (+1 przy przekroczeniu strony).
    // Osobny rodzaj, bo sekwencja dostępów nie mieści się w Read (dwa odczyty zp) ani w Branch.
    BitBranch,

    // Etap I: jednobajtowe niezdefiniowane NOP-y 65C02 (02…FB oprócz imm/zp/zpx/abs).
    // Mają **1 cykl** — tylko fetch, bez drugiego odczytu (wektory wdc65c02); dlatego nie mogą
    // użyć Implied, które zawsze dokłada ImpliedRead (2 cykle).
    NopByte,

    // Etap K: KIL/JAM. Fetch + dummy read spod PC, potem 9 dostępów (wektory 02.json itd.:
    // $FFFF, $FFFE, $FFFE, $FFFF×6) — razem 11 cykli; na końcu rdzeń się zatrzymuje.
    // Osobny rodzaj, bo żadna istniejąca sekwencja nie daje tego wzorca dostępów.
    Kil,
}

/// <summary>Wpis tablicy wariantu rdzenia cyklowego.</summary>
public readonly record struct CpuOpcode(
    byte Opcode,
    string Mnemonic,
    AddressingMode Mode,
    OpKind Kind,
    CpuAction Action,
    int InternalCycles = 0,
    byte BitNumber = 0);

/// <summary>
/// Rdzeń CPU w modelu cyklowym: maszyna stanów, jeden <see cref="Tick"/> = jeden cykl.
/// Cykle nie są deklarowane w tabeli — <b>wynikają</b> z liczby faz wykonania,
/// a każda faza to jeden dostęp do magistrali.
/// </summary>
/// <remarks>
/// Wariant (<see cref="CpuVariant"/>) dostarcza tabelę opkodów, styl RMW i adres dummy read przy indeksowaniu;
/// domyślnie NMOS 6502. Obsługiwane tryby: implied, immediate, zero page (+X, +Y), absolute (+X, +Y),
/// (zp,X), (zp),Y i relative (rozgałęzienia). Zgodność z wektorami SingleStepTests/65x02 — patrz <c>Vectors/README.md</c>.
/// Tryb <c>Indirect</c> (JMP (abs)) nie ma jeszcze fazy — tablica go nie zawiera.
/// </remarks>
public sealed partial class StateMachineCpuCore
{
    internal enum Phase
    {
        Fetch,
        OperandLow,
        IndexInternal,
        OperandHigh,
        DummyRead,
        Access,
        ImpliedRead,
        Internal,
        AccumulatorRead,
        PointerLow,
        PointerHigh,
        RmwOld,
        RmwNew,

        // Etap C: rozgałęzienia. BranchOperand = odczyt offsetu; BranchTaken = dummy read spod PC
        // i test warunku; BranchCrossed = dummy read przy przejściu strony. Rozdzielone, bo harness
        // wymaga dokładnie jednego dostępu na Tick, a każdy cykl rozgałęzienia to jeden odczyt.
        BranchOperand,
        BranchTaken,
        BranchCrossed,

        // Etap D: stos. StackDummy = dummy read spod PC (wspólny dla push i pull);
        // Push = zapis pod $0100+S i S--; PullDummy = dummy read spod $0100+S (stare S) i S++;
        // Pull = odczyt spod $0100+S (nowe S) i zastosowanie (PLA/PLP). Rozdzielone, bo każdy
        // cykl to jeden dostęp, a pull ma dwa odczyty stosu (dummy + właściwy).
        StackDummy,
        Push,
        PullDummy,
        Pull,

        // Etap E: sterowanie. JSR: OperandLow (low celu), JsrDummy (dummy read stosu),
        // JsrPushHigh (zapis PCH adresu powrotu, S--), JsrPushLow (zapis PCL, S--),
        // JsrFetch (odczyt high-byte celu i skok). RTS: RtsDummy (dummy PC),
        // RtsPullDummy (dummy stos, S++), RtsPullLow (PCL, S++), RtsPullHigh (PCH, bez S++),
        // RtsFetch (dummy spod zdjętego PC, PC++). RTI: RtiDummy, RtiPullDummy, RtiPullStatus (P z maską
        // PLP, S++), RtiPullLow (PCL, S++), RtiPullHigh (PCH i skok bez inkrementacji, bez S++).
        // JMP (ind.): JmpIndirectLow (low spod wskaźnika), JmpIndirectHigh (high spod wskaźnika
        // z błędem strony w NMOS), JmpIndirectFixup (65C02: ponowny odczyt poprawnego high-byte).
        JsrDummy,
        JsrPushHigh,
        JsrPushLow,
        JsrFetch,
        RtsDummy,
        RtsPullDummy,
        RtsPullLow,
        RtsPullHigh,
        RtsFetch,
        RtiDummy,
        RtiPullDummy,
        RtiPullStatus,
        RtiPullLow,
        RtiPullHigh,
        JmpIndirectLow,
        JmpIndirectHigh,
        JmpIndirectFixup,

        // Etap F: przerwania (BRK/IRQ/NMI — siedem cykli, docs/cpu/interrupts-and-reset.md).
        // Cykl 1: BRK robi własny Fetch; IRQ/NMI czytają opkod odrzucony w StartInterrupt (bez PC++).
        // InterruptSignature = cykl 2: bajt sygnatury odrzucony; BRK robi PC++, IRQ/NMI nie.
        // Trzy pushy (PCH, PCL, P|B) i dwa odczyty wektora.
        InterruptSignature,
        InterruptPushPch,
        InterruptPushPcl,
        InterruptPushP,
        InterruptVectorLow,
        InterruptVectorHigh,

        // Etap G: 65C02, ADC/SBC z D=1 — jeden dodatkowy cykl po odczycie operandu (wektory wdc65c02).
        DecimalExtra,

        // Etap H: BBR/BBS (zp,rel). BitBranchDummy = dummy read zp (wektory: dwa odczyty zp);
        // BitBranchRead = odczyt zp i test bitu; BitBranchRel = operand rel (zawsze czytany);
        // BitBranchTaken/Crossed = dummy ready przy skoku (jak rozgałęzienia etapu C).
        BitBranchDummy,
        BitBranchRead,
        BitBranchRel,
        BitBranchTaken,
        BitBranchCrossed,

        // Etap H: JMP (abs,X) — odczyt wskaźnika po dummy read (bez zawijania strony, w przeciwieństwie
        // do wskaźników zerostronicowych w PointerLow/PointerHigh).
        JmpAxPointerLow,
        JmpAxPointerHigh,

        // Etap K: KIL — dummy read spod PC (KilDummy), potem kolejne cykle (KilRead), których adres
        // zależy od liczby pozostałych dostępów ($FFFF, $FFFE, $FFFE, potem $FFFF). Na końcu rdzeń
        // się zatrzymuje.
        KilDummy,
        KilRead,
        NopExtra,
    }

    /// <summary>Źródło sekwencji przerwań: instrukcja BRK albo linia IRQ/NMI.</summary>
    internal enum InterruptSource : byte
    {
        Brk,
        Irq,
        Nmi,
    }

    private readonly IMemoryBus _bus;
    private readonly CpuOpcode?[] _table;

    // Ustawienia wariantu czytane raz w konstruktorze — w Tick tylko odczyt pola.
    private readonly bool _doubleReadRmw;
    private readonly bool _ghostIndexedDummy;
    private readonly bool _jmpNoWrap;
    private readonly bool _interruptClearsDecimal;
    private readonly bool _decimalExtraCycle;
    private readonly bool _decimalNzFromResult;

    // Etap P: Ricoh 2A03 nie ma trybu dziesiętnego, choć flaga D istnieje.
    private readonly bool _decimalMode;

    private CpuState _state;

    private Phase _phase;
    private bool _rdyStalledInstruction;
    private CpuOpcode _entry;
    private byte _lo;
    private byte _hi;
    private byte _pointer;
    private byte _index;
    private ushort _address;
    private ushort _baseAddress;
    private byte _value;
    private int _internal;
    private bool _jammed;
    private long _cycles;

    // Etap F: _nmiPending przechowuje zbocze NMI; _deferIrq opóźnia IRQ po wyczyszczeniu I,
    // a _irqAccepted zachowuje IRQ zaakceptowane przed ustawieniem I przez SEI/PLP.
    private InterruptSource _interruptSource;
    private ushort _interruptVector;
    private bool _nmiPending;
    private bool _previousNmiLevel;
    private bool _deferIrq;
    private bool _irqAccepted;
    private bool _deferInterruptAfterEntry;

    // Próbkowanie przerwań na końcu przedostatniego cyklu instrukcji (NESdev „CPU interrupts"; MOS HWRM §3.4):
    // Now = stan na początku bieżącego cyklu, H1 = o cykl wcześniej, H2 = o dwa cykle wcześniej. Fetch (pierwszy cykl
    // następnej instrukcji) używa H2, czyli stanu z końca przedostatniego cyklu poprzedniej; rozkazy zmieniające I
    // (CLI, SEI, PLP) i rozgałęzienie wzięte używają H1, bo wykonują się w ostatnim cyklu.
    private bool _irqNow;
    private bool _irqH1;
    private bool _irqH2;
    private bool _nmiNow;
    private bool _nmiH1;
    private bool _nmiH2;
    private readonly bool _nmiPollsEarly;

    // Etap H: WAI czeka na IRQ (Pending=1 do nadejścia), STP zatrzymuje rdzeń (jak JAM, ale jawnie).
    private bool _waiting;
    private bool _stopped;

    /// <summary>Rdzeń NMOS 6502 (<see cref="CpuVariants.Nmos6502"/>).</summary>
    public StateMachineCpuCore(IMemoryBus bus)
        : this(bus, CpuVariants.Nmos6502)
    {
    }

    /// <summary>Rdzeń wskazanego wariantu rodziny 6502.</summary>
    public StateMachineCpuCore(IMemoryBus bus, CpuVariant variant)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(variant);

        _bus = bus;
        _doubleReadRmw = variant.Rmw == RmwStyle.DoubleRead;
        _ghostIndexedDummy = variant.IndexedDummy == IndexedDummyRead.GhostByte;
        _jmpNoWrap = variant.JmpWrap == JmpIndirectWrap.NoWrap;
        _interruptClearsDecimal = variant.InterruptClearsDecimal;
        _decimalExtraCycle = variant.DecimalExtraCycle;
        _decimalNzFromResult = variant.DecimalNzFromResult;
        _decimalMode = variant.HasDecimalMode;
        _nmiPollsEarly = variant.NmiPollsEarly;
        _table = new CpuOpcode?[256];

        foreach (CpuOpcode entry in variant.Opcodes)
        {
            _table[entry.Opcode] = entry;
        }

        _state = CpuState.Reset();
    }

    /// <summary>Tablica o dowolnej zawartości; styl RMW i dummy read jak w NMOS (zgodność wsteczna).</summary>
    public StateMachineCpuCore(IMemoryBus bus, IReadOnlyList<CpuOpcode> table)
        : this(bus, new CpuVariant("niestandardowy", table, RmwStyle.DoubleWrite, IndexedDummyRead.GhostByte))
    {
    }

    internal ref CpuState State => ref _state;

    /// <summary>Linia IRQ (aktywny poziom niski); próbkowana na granicy instrukcji.</summary>
    public bool IrqLevel { get; set; }

    /// <summary>Linia NMI (aktywny poziom niski); rdzeń wykrywa zbocze opadające.</summary>
    public bool NmiLevel { get; set; }

    /// <summary>Przybliżenie — 0 gdy rdzeń stoi na granicy instrukcji, inaczej 1.</summary>
    public int Pending => _phase == Phase.Fetch ? 0 : 1;

    public bool Jammed => _jammed;

    internal bool Stopped => _stopped;

    public long Cycles => _cycles;

    public ushort InstructionPc { get; private set; }

    public byte Opcode { get; private set; }

    /// <summary>Tablica wariantu NMOS 6502 (zgodność wsteczna).</summary>
    internal static IReadOnlyList<CpuOpcode> Table => CpuVariants.Nmos6502.Opcodes;

    /// <summary>
    /// Wpis wariantu NMOS dla danego bajtu opkodu; <c>null</c>, gdy nie jest obsługiwany.
    /// Ścieżka diagnostyczna — nie używaj na gorącej ścieżce <see cref="Tick"/>.
    /// </summary>
    internal static CpuOpcode? Describe(byte opcode) => CpuVariants.Nmos6502.Describe(opcode);

    internal void Reset(ushort pc = 0)
    {
        _state = CpuState.Reset();
        _state.PC = pc;
        _phase = Phase.Fetch;
        _jammed = false;
        _cycles = 0;
        ConsumeNmi();
        _previousNmiLevel = false;
        _irqNow = _irqH1 = _irqH2 = IrqLevel;
        _deferIrq = false;
        _irqAccepted = false;
        _deferInterruptAfterEntry = false;
        _waiting = false;
        _stopped = false;
    }

    // perf-reviewed 2026-12-12: normal-cycle IRQ/NMI sampling remains inline; stalled-cycle sampling is only in Stall().
    // Release, 5M Step instructions: 302.8 ms before, best of 3 after 278.8 ms. No allocation was added per normal cycle.
    internal void Tick()
    {
        _cycles++;

        // Keep this sample inline: Tick is the CPU's hot path.
        if (NmiLevel && !_previousNmiLevel)
        {
            LatchNmiEdge();
        }

        _previousNmiLevel = NmiLevel;

        _irqH2 = _irqH1;
        _irqH1 = _irqNow;
        _irqNow = IrqLevel;
        _nmiH2 = _nmiH1;
        _nmiH1 = _nmiNow;
        _nmiNow = _nmiPending;

        if (_cycles == 1)
        {
            _irqH1 = _irqH2 = _irqNow;
            _nmiH1 = _nmiH2 = _nmiNow;
        }

        if (_jammed || _stopped)
        {
            return;
        }

        // Etap H: WAI — CPU czeka w miejscu, aż IRQ zgłosi poziom (NMI też wybudza; obsłuży je Fetch).
        // Blokada tylko na granicy instrukcji — ostatnia faza Internal doliczy się (3 cykle WAI).
        if (_waiting && _phase == Phase.Fetch)
        {
            if (!IrqLevel && !_nmiPending)
            {
                _ = _bus.Read(_state.PC);
                return;
            }

            _waiting = false;
        }

        Execute();
    }

    private void SampleInterruptLines()
    {
        // NMI jest wrażliwe na zbocze: detektor próbkuje linię w każdej fazie φ2 i utrzymuje
        // sygnał do obsłużenia (docs/cpu/interrupts-and-reset.md). Latch działa też przy JAM.
        if (NmiLevel && !_previousNmiLevel)
        {
            LatchNmiEdge();
        }

        _previousNmiLevel = NmiLevel;

        _irqH2 = _irqH1;
        _irqH1 = _irqNow;
        _irqNow = IrqLevel;
        _nmiH2 = _nmiH1;
        _nmiH1 = _nmiNow;
        _nmiNow = _nmiPending;

        if (_cycles == 1)
        {
            // First cycle after Reset: a line that is already active has been so through the reset sequence, so the poll
            // history is steady rather than empty.
            _irqH1 = _irqH2 = _irqNow;
            _nmiH1 = _nmiH2 = _nmiNow;
        }
    }

    internal int StepInstruction()
    {
        var cyclesBefore = _cycles;
        do
        {
            Tick();
        }
        while (_phase != Phase.Fetch && !_jammed && !_stopped);

        return checked((int)(_cycles - cyclesBefore));
    }

    internal void Stall()
    {
        if (_phase != Phase.Fetch)
            _rdyStalledInstruction = true;
        _cycles++;
        SampleInterruptLines();
    }

    internal void NotifyRdyStall()
    {
        if (_phase != Phase.Fetch)
            _rdyStalledInstruction = true;
    }

    // Zatrzask zbocza i jego historia próbek schodzą razem: obsłużone albo przejęte NMI nie może wrócić z H1/H2.
    private void ConsumeNmi()
    {
        _nmiPending = false;
        _nmiNow = _nmiH1 = _nmiH2 = false;
    }

    internal void RaiseNmi() => LatchNmiEdge();

    // The edge detector holds its signal until the NMI is served, so a line that stays low is never lost
    // (NESdev, "CPU interrupts"); during an interrupt entry it hijacks the vector or follows the entry.
    internal void LatchHeldNmiEdge() => _nmiPending = true;

    private void LatchNmiEdge()
    {
        _nmiPending = true;
    }

    internal Snapshot CaptureState() => new(
        _state.A, _state.X, _state.Y, _state.PC, _state.SP, (byte)_state.P,
        (int)_phase, _entry, _lo, _hi, _pointer, _index, _address, _baseAddress, _value, _internal,
        _rdyStalledInstruction,
        _jammed, _cycles, (byte)_interruptSource, _interruptVector, _nmiPending, _previousNmiLevel,
        _deferIrq, _irqAccepted, _deferInterruptAfterEntry, _waiting, _stopped, IrqLevel, NmiLevel, InstructionPc, Opcode,
        (_irqNow ? 1 : 0) | (_irqH1 ? 2 : 0) | (_irqH2 ? 4 : 0) | (_nmiNow ? 8 : 0) | (_nmiH1 ? 16 : 0) | (_nmiH2 ? 32 : 0));

    internal void RestoreState(Snapshot snapshot)
    {
        _state = new CpuState
        {
            A = snapshot.A, X = snapshot.X, Y = snapshot.Y, PC = snapshot.PC,
            SP = snapshot.SP, P = (StatusFlags)snapshot.P
        };
        _phase = (Phase)snapshot.Phase;
        _entry = snapshot.Entry;
        _lo = snapshot.Lo;
        _hi = snapshot.Hi;
        _pointer = snapshot.Pointer;
        _index = snapshot.Index;
        _address = snapshot.Address;
        _baseAddress = snapshot.BaseAddress;
        _value = snapshot.Value;
        _internal = snapshot.Internal;
        _rdyStalledInstruction = snapshot.RdyStalledInstruction;
        _jammed = snapshot.Jammed;
        _cycles = snapshot.Cycles;
        _interruptSource = (InterruptSource)snapshot.InterruptSource;
        _interruptVector = snapshot.InterruptVector;
        _nmiPending = snapshot.NmiPending;
        _previousNmiLevel = snapshot.PreviousNmiLevel;
        _deferIrq = snapshot.DeferIrq;
        _irqAccepted = snapshot.IrqAccepted;
        _deferInterruptAfterEntry = snapshot.DeferInterruptAfterEntry;
        _waiting = snapshot.Waiting;
        _stopped = snapshot.Stopped;
        IrqLevel = snapshot.IrqLevel;
        NmiLevel = snapshot.NmiLevel;
        InstructionPc = snapshot.InstructionPc;
        Opcode = snapshot.Opcode;

        // A snapshot from before the poll history existed (-1): the lines were steady, so seed from the current levels.
        int history = snapshot.PollHistory;
        if (history < 0)
        {
            _irqNow = _irqH1 = _irqH2 = snapshot.IrqLevel;
            _nmiNow = _nmiH1 = _nmiH2 = snapshot.NmiPending;
        }
        else
        {
            _irqNow = (history & 1) != 0;
            _irqH1 = (history & 2) != 0;
            _irqH2 = (history & 4) != 0;
            _nmiNow = (history & 8) != 0;
            _nmiH1 = (history & 16) != 0;
            _nmiH2 = (history & 32) != 0;
        }
    }

    internal sealed record Snapshot(
        byte A, byte X, byte Y, ushort PC, ushort SP, byte P,
        int Phase, CpuOpcode Entry, byte Lo, byte Hi, byte Pointer, byte Index, ushort Address,
        ushort BaseAddress, byte Value, int Internal, bool RdyStalledInstruction, bool Jammed, long Cycles, byte InterruptSource,
        ushort InterruptVector, bool NmiPending, bool PreviousNmiLevel, bool DeferIrq, bool IrqAccepted,
        bool DeferInterruptAfterEntry, bool Waiting,
        bool Stopped, bool IrqLevel, bool NmiLevel, ushort InstructionPc, byte Opcode, int PollHistory = -1);

    internal bool NextCycleIsWrite => _phase switch
    {
        Phase.Access => _entry.Kind == OpKind.Write,
        Phase.RmwOld => !_doubleReadRmw,
        Phase.RmwNew or Phase.Push or Phase.JsrPushHigh or Phase.JsrPushLow or
            Phase.InterruptPushPch or Phase.InterruptPushPcl or Phase.InterruptPushP => true,
        _ => false,
    };

    internal ushort NextCycleAddress => _phase switch
    {
        Phase.Access when _entry.Mode == AddressingMode.Immediate => _state.PC,
        Phase.IndexInternal => _lo,
        Phase.DummyRead => _entry.Kind == OpKind.Jump
            ? (ushort)(_state.PC - 2)
            : _ghostIndexedDummy
                ? (ushort)((_baseAddress & 0xFF00) | ((_baseAddress + _index) & 0xFF))
                : (ushort)(_state.PC - 1),
        Phase.Access or Phase.RmwOld or Phase.RmwNew => _address,
        Phase.PullDummy or Phase.Pull or Phase.RtsPullDummy or Phase.RtsPullLow or Phase.RtsPullHigh or
            Phase.RtiPullDummy or Phase.RtiPullStatus or Phase.RtiPullLow or Phase.RtiPullHigh =>
                (ushort)(0x0100 | (_state.SP & 0xFF)),
        Phase.JsrPushHigh or Phase.JsrPushLow or Phase.InterruptPushPch or
            Phase.InterruptPushPcl or Phase.InterruptPushP => (ushort)(0x0100 | (_state.SP & 0xFF)),
        Phase.PointerLow or Phase.PointerHigh => (byte)_address,
        Phase.InterruptVectorLow => _interruptVector,
        Phase.InterruptVectorHigh => (ushort)(_interruptVector + 1),
        Phase.JmpIndirectLow => _address,
        Phase.JmpIndirectHigh => (ushort)((_address & 0xFF00) | ((_address + 1) & 0xFF)),
        Phase.JmpIndirectFixup => (ushort)(_address + 1),
        Phase.JmpAxPointerLow => _address,
        Phase.JmpAxPointerHigh => (ushort)(_address + 1),
        Phase.BitBranchDummy or Phase.BitBranchRead => _address,
        Phase.KilRead => KilReadAddress(_internal),
        Phase.NopExtra => (ushort)(_state.PC - 1),
        _ => _state.PC,
    };
}
