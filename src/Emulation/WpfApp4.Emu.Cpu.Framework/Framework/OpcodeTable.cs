namespace WpfApp4.Emu.Cpu.Framework;

/// <summary>
/// Tabela opkodów: wskaźnik do statycznego handlera i bazowa liczba cykli na opkod.
/// Budowana raz dla typu CPU w <c>Configure</c>, po <see cref="Seal"/> tylko do odczytu i współdzielona przez wszystkie instancje.
/// Handler dostaje instancję CPU i zwraca cykle dodatkowe ponad bazowe (np. zajęty skok warunkowy).
/// </summary>
public sealed unsafe class OpcodeTable<TSelf>
    where TSelf : class
{
    internal readonly struct Entry(delegate*<TSelf, int> handler, int baseCycles)
    {
        public readonly delegate*<TSelf, int> Handler = handler;
        public readonly int BaseCycles = baseCycles;
    }

    private readonly int _opcodeCount;
    private readonly Entry[] _entries = new Entry[256];
    private bool _sealed;

    public OpcodeTable(int opcodeCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(opcodeCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(opcodeCount, 256);
        _opcodeCount = opcodeCount;
    }

    internal Entry[] Entries => _entries;

    /// <summary>Przypisuje handler opkodowi; ponowne wywołanie dla tego samego opkodu podmienia wpis.</summary>
    public void Set(byte opcode, delegate*<TSelf, int> handler, byte baseCycles)
    {
        if (_sealed) throw new InvalidOperationException("Tabela opkodów jest zapieczętowana; wpisy ustawia się tylko w Configure.");
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(opcode, _opcodeCount);
        if (handler == null) throw new ArgumentNullException(nameof(handler));
        _entries[opcode] = new Entry(handler, baseCycles);
    }

    /// <summary>Kończy budowę tabeli; późniejsze <see cref="Set"/> rzuca <see cref="InvalidOperationException"/>.</summary>
    public void Seal() => _sealed = true;
}
