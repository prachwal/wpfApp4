using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Cpu.Framework;

/// <summary>
/// Wspólna baza procesorów: fetch, naliczanie cykli, reset, migawka i linie przerwań.
/// Wariant dziedziczy po tej klasie (CRTP: <typeparamref name="TSelf"/> to typ wariantu) i nadpisuje tylko różnice.
/// </summary>
public abstract unsafe class CpuBase<TSelf, TConfig> : IDebuggableCpu, IInterruptible
    where TSelf : CpuBase<TSelf, TConfig>
    where TConfig : CpuConfig
{
    private const int FormatVersion = 1;
    private const int HeaderSize = 8 + 2 + 3 + 4; // cykle, PC, halted/irq/nmi, długość części podklasy
    private const int HaltedCycles = 4; // zatrzymany CPU nadal taktuje; krok musi zużyć cykle

    // Jedna zapieczętowana tabela na konkretny typ CPU (wariant ma własną); budowana przy pierwszej instancji typu.
    private static readonly Dictionary<Type, OpcodeTable<TSelf>> Tables = [];

    private readonly IBus _bus;
    private readonly OpcodeTable<TSelf>.Entry[] _entries;
    private ushort _pc;
    private bool _halted;
    private byte _opcode;
    private long _cycles;

    protected CpuBase(TConfig config, IBus bus)
    {
        if (this is not TSelf)
            throw new InvalidOperationException($"{GetType().Name} nie jest typem {typeof(TSelf).Name}; parametr TSelf musi wskazywać typ wariantu lub jego przodka.");
        Config = config ?? throw new ArgumentNullException(nameof(config));
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        Table = GetOrBuildTable();
        _entries = Table.Entries;
    }

    public TConfig Config { get; }

    /// <summary>Zapieczętowana tabela opkodów tego typu CPU.</summary>
    protected OpcodeTable<TSelf> Table { get; }

    public string Name => Config.Name;

    public long TotalCycles => _cycles;

    /// <summary>
    /// CPU zatrzymany (HLT/WAI/STP). Wariant może nadpisać getter (np. 8080: zatrzymanie kończy wystawione i dozwolone przerwanie),
    /// ale <see cref="Step"/> i migawka korzystają z surowej flagi, nie z tej właściwości.
    /// </summary>
    public virtual bool Halted
    {
        get => _halted;
        protected set => _halted = value;
    }

    public uint ProgramCounter
    {
        get => _pc;
        protected set => _pc = (ushort)value;
    }

    /// <summary>
    /// Opkod rozkazu, który właśnie jest wykonywany (ustawiany w <see cref="Step"/> przed wywołaniem handlera).
    /// Pozwala jednemu statycznemu handlerowi obsłużyć całą grupę opkodów (np. MOV r,r') bez osobnej funkcji na opkod.
    /// </summary>
    protected byte CurrentOpcode => _opcode;

    /// <summary>Linia IRQ jest wystawiona (poziom ustawiony przez <see cref="SetIrq"/>).</summary>
    public bool IrqAsserted { get; protected set; }

    /// <summary>Zgłoszono NMI, którego rdzeń jeszcze nie obsłużył.</summary>
    public bool NmiPending { get; protected set; }

    public abstract IReadOnlyList<RegisterValue> Registers { get; }

    public abstract long GetRegister(string name);

    public abstract void SetRegister(string name, long value);

    public void SetIrq(bool asserted) => IrqAsserted = asserted;

    /// <summary>Zgłasza NMI; wirtualne, bo wariant (8085: impuls TRAP) może mieć własny stan żądania zamiast wspólnej flagi.</summary>
    public virtual void RaiseNmi() => NmiPending = true;

    public void Reset()
    {
        _pc = 0;
        _cycles = 0;
        _halted = false;
        IrqAsserted = false;
        NmiPending = false;
        OnReset();
    }

    // perf-reviewed 2026-12-11: dispatch przez tabelę struktur (wskaźnik + cykle bazowe); pilot 8080 na tej bazie, Intel8080PerformanceTests, 1 mln kroków, Release, najlepszy z 5, kolejność rdzeni zmienna co próbkę: stosunek do Cpu8080 0,41-0,71 na pętli JMP i 0,32-0,47 na programie mieszanym w 7 przebiegach (jeden wcześniejszy przebieg przy obciążonej maszynie dał 1,07, przed zmianą kolejności), 0 B; Debug 0,88 / 0,71.
    public CpuStepResult Step()
    {
        // Jedno sprawdzenie flag na gorącej ścieżce; wirtualne wywołanie tylko przy wystawionej linii.
        if (IrqAsserted || NmiPending)
        {
            if (TryServiceInterrupt(out var interruptCycles))
            {
                _cycles += interruptCycles;
                return new CpuStepResult(interruptCycles, false);
            }
        }

        if (_halted)
        {
            _cycles += HaltedCycles;
            return new CpuStepResult(HaltedCycles, true);
        }

        var cycles = ExecuteOpcode(Fetch());
        _cycles += cycles;
        return new CpuStepResult(cycles, _halted);
    }

    /// <summary>Wykonuje opkod (ustawia <see cref="CurrentOpcode"/>) i zwraca jego pełny koszt w cyklach, bez doliczania do <see cref="TotalCycles"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected int ExecuteOpcode(byte opcode)
    {
        _opcode = opcode;
        var entry = _entries[opcode];
        return entry.Handler == null
            ? OnUnknownOpcode(opcode)
            : entry.BaseCycles + entry.Handler(Unsafe.As<TSelf>(this));
    }

    /// <summary>
    /// Wołane na początku <see cref="Step"/>, gdy wystawiono IRQ lub zgłoszono NMI. Wariant decyduje, czy przerwanie jest dozwolone,
    /// obsługuje je (stos, wektor, <see cref="ExecuteOpcode"/>), zdejmuje obsłużone zgłoszenie i zwraca <c>true</c> z kosztem w cyklach;
    /// wtedy ten krok nie wykonuje już instrukcji. Domyślnie: brak obsługi.
    /// Wynik kroku obsługi ma <c>Halted = false</c> także wtedy, gdy wstrzyknięty opkod to HLT (jak w <c>Cpu8080</c>): obsługa przerwania budzi CPU.
    /// </summary>
    protected virtual bool TryServiceInterrupt(out int cycles)
    {
        cycles = 0;
        return false;
    }

    /// <summary>
    /// Wypełnia tabelę opkodów; wywoływane raz na typ CPU, na pierwszej instancji tego typu (nie korzystaj ze stanu instancji).
    /// Wariant woła <c>base.Configure(table)</c> i podmienia wybrane wpisy.
    /// <see cref="Config"/> musi być stały dla typu CPU: tabela jest współdzielona przez wszystkie jego instancje i budowana z konfiguracji pierwszej z nich.
    /// </summary>
    protected abstract void Configure(OpcodeTable<TSelf> table);

    private OpcodeTable<TSelf> GetOrBuildTable()
    {
        var type = GetType();
        lock (Tables)
        {
            if (Tables.TryGetValue(type, out var table)) return table;
            table = new OpcodeTable<TSelf>(Config.OpcodeCount);
            Configure(table);
            table.Seal();
            Tables[type] = table;
            return table;
        }
    }

    /// <summary>Opkod bez wpisu: brak zmiany stanu, 4 cykle.</summary>
    protected virtual int OnUnknownOpcode(byte opcode) => 4;

    /// <summary>Czyści stan podklasy po resecie bazy.</summary>
    protected virtual void OnReset()
    {
    }

    /// <summary>Stan podklasy dołączany do migawki.</summary>
    protected virtual byte[] CaptureExtra() => [];

    protected virtual void RestoreExtra(byte[] data)
    {
    }

    /// <summary>Czyta bajt spod PC i zwiększa PC z zawijaniem 16-bitowym.</summary>
    protected byte Fetch() => _bus.Read(_pc++);

    public CpuSnapshot Capture()
    {
        var extra = CaptureExtra() ?? [];
        var state = new byte[HeaderSize + extra.Length];
        BinaryPrimitives.WriteInt64LittleEndian(state, _cycles);
        BinaryPrimitives.WriteUInt16LittleEndian(state.AsSpan(8), _pc);
        state[10] = _halted ? (byte)1 : (byte)0;
        state[11] = IrqAsserted ? (byte)1 : (byte)0;
        state[12] = NmiPending ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt32LittleEndian(state.AsSpan(13), extra.Length);
        extra.CopyTo(state, HeaderSize);
        return new CpuSnapshot(Name, FormatVersion, state);
    }

    public void Restore(CpuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.CpuName != Name || snapshot.FormatVersion != FormatVersion)
            throw new ArgumentException($"Migawka nie pasuje do rdzenia {Name}.", nameof(snapshot));
        var state = snapshot.State;
        if (state is null || state.Length < HeaderSize)
            throw new ArgumentException($"Nieprawidłowa migawka {Name}.", nameof(snapshot));
        var extraLength = BinaryPrimitives.ReadInt32LittleEndian(state.AsSpan(13));
        if (extraLength < 0 || state.Length != HeaderSize + extraLength)
            throw new ArgumentException($"Nieprawidłowa migawka {Name}.", nameof(snapshot));

        // Najpierw stan podklasy: wyjątek z RestoreExtra nie zostawia bazy w połowie przywróconej.
        RestoreExtra(state.AsSpan(HeaderSize, extraLength).ToArray());
        _cycles = BinaryPrimitives.ReadInt64LittleEndian(state);
        _pc = BinaryPrimitives.ReadUInt16LittleEndian(state.AsSpan(8));
        _halted = state[10] != 0;
        IrqAsserted = state[11] != 0;
        NmiPending = state[12] != 0;
        OnRestored();
    }

    /// <summary>Wołane na końcu <see cref="Restore"/>, gdy stan bazy jest już przywrócony (wariant może przeliczyć pola pochodne, np. bramkę przerwań).</summary>
    protected virtual void OnRestored()
    {
    }
}
