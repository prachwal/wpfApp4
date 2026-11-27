namespace WpfApp4.Emu.Chips.C64.Contracts;

/// <summary>Faza magistrali w obrębie jednego cyklu rastra C64.</summary>
public enum C64BusPhase
{
    /// <summary>Pierwsza faza cyklu, w której VIC wykonuje własny fetch.</summary>
    Phi1,

    /// <summary>Druga faza cyklu, przydzielana CPU albo masterowi VIC/script.</summary>
    Phi2
}

/// <summary>Transfer CPU przypisany do konkretnego cyklu i fazy rastra.</summary>
/// <param name="RasterLine">Numer linii rastra, w której zaobserwowano transfer.</param>
/// <param name="RasterCycle">Numer cyklu w linii, 1-based, zgodnie z konwencją profilu.</param>
/// <param name="Phase">Faza magistrali, w której CPU wykonywał transfer.</param>
/// <param name="Transfer">Surowa obserwacja transferu z rdzenia, bez terminologii maszyny w rdzeniu.</param>
public readonly record struct C64CpuAccess(
    int RasterLine,
    int RasterCycle,
    C64BusPhase Phase,
    Mos6502BusTransfer Transfer)
{
    /// <summary>Czy transfer fizycznie dotarł do pamięci lub urządzenia i został zaakceptowany.</summary>
    public bool Completed => Transfer.Completed;

    /// <summary>Czy próba dotyczyła zapisu.</summary>
    public bool IsWrite => Transfer.IsWrite;

    /// <summary>Adres, którego dotyczyła próba transferu.</summary>
    public ushort Address => Transfer.Address;

    /// <summary>Wartość odczytana albo zapisana; <see langword="null"/>, gdy transfer nie dotarł do urządzenia.</summary>
    public byte? Value => Transfer.Value;
}
