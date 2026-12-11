namespace WpfApp4.Emu.Chips.C64.Contracts;

/// <summary>
/// CPU widziany przez <see cref="C64CycleHost"/>: sterowany takt z pinami RDY/AEC i linie przerwań.
/// Zastępuje Mos6510Cpu z repo źródłowego, żeby chipy nie zależały od konkretnego rdzenia 6502.
/// </summary>
public interface IC64HostCpu
{
    /// <summary>Adres następnego bajtu do pobrania.</summary>
    ushort ProgramCounter { get; }

    /// <summary>Transfer, którego CPU próbował w ostatnim takcie (null, gdy nie dotknął magistrali).</summary>
    Mos6502BusTransfer? LastBusTransfer { get; }

    Mos6502TickResult Tick(bool rdyHigh, bool aecHigh);
    void SetIrq(bool asserted);
    void SetNmiPinHigh(bool high);
}

/// <summary>Fizyczny widok pamięci C64 dla VIC i dla magistrali danych: RAM bez nakładek ROM i bank VIC z Color RAM.</summary>
public interface IC64HostMemory
{
    byte ReadVic(byte bank, ushort offset);
    byte ReadVicColorRam(ushort offset);
    byte ReadRam(ushort address);
}
