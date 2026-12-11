namespace WpfApp4.Emu.Chips.C64.Contracts;

/// <summary>Opis transferu magistrali, który rdzeń próbował wykonać w sterowanym takcie.</summary>
/// <param name="Address">Adres, którego dotyczyła próba transferu.</param>
/// <param name="IsWrite">Wartość <see langword="true"/> dla zapisu, <see langword="false"/> dla odczytu.</param>
/// <param name="Value">Wartość odczytana albo zapisana; <see langword="null"/>, gdy transfer nie dotarł do pamięci.</param>
/// <param name="Outcome">Wynik sterowanego taktu opisujący, czy transfer fizycznie zaszedł.</param>
/// <remarks>
/// Typ należy do rdzenia rodziny 6502 i nie zawiera terminologii żadnej maszyny.
/// Przy odmowie magistrali (<see cref="Mos6502TickResult.BusDenied"/>, <see cref="Mos6502TickResult.WriteConflict"/>)
/// <paramref name="Value"/> jest <see langword="null"/>, ponieważ urządzenie nie zostało odczytane ani zapisane.
/// Przy wstrzymaniu odczytu przez RDY (<see cref="Mos6502TickResult.ReadHeld"/>) fizyczny odczyt zachodzi,
/// więc <paramref name="Value"/> jest dostępne, ale rdzeń nie akceptuje wyniku.
/// </remarks>
public readonly record struct Mos6502BusTransfer(
    ushort Address,
    bool IsWrite,
    byte? Value,
    Mos6502TickResult Outcome)
{
    /// <summary>Czy transfer fizycznie dotarł do urządzenia i został przez rdzeń zaakceptowany.</summary>
    public bool Completed => Outcome == Mos6502TickResult.Advanced;
}
