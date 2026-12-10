namespace WpfApp4.Emu.Chips.C64.Contracts;

/// <summary>Okna układów w obszarze I/O C64 oraz fabryka dekodera tego obszaru.</summary>
/// <remarks>
/// Typ zbiera wyłącznie fakty adresowe: gdzie leży każdy układ i ile linii adresowych dochodzi
/// do jego rejestrów. /// Mirrory wynikają z liczby linii adresowych układu: VIC-II używa 6 linii w oknie 1 KiB,
/// dlatego jego rejestry powtarzają się co <c>$40</c>; CIA używa 4 linii w oknie 256 bajtów.
/// </remarks>
public static class C64IoWindows
{
    /// <summary>Priorytet układów w obszarze I/O; okna są rozłączne, więc jedna wartość wystarcza.</summary>
    public const int DevicePriority = 100;

    /// <summary>Okno rejestrów VIC-II, <c>$D000</c>–<c>$D3FF</c>, z mirrormi co <c>$40</c>.</summary>
    public static readonly AddressRange Vic = new(0xD000, 0x03FF, 0x003F);

    /// <summary>Okno rejestrów SID, <c>$D400</c>–<c>$D7FF</c>, z mirrormi co <c>$20</c>.</summary>
    public static readonly AddressRange Sid = new(0xD400, 0x03FF, 0x001F);

    /// <summary>Okno rejestrów CIA1, <c>$DC00</c>–<c>$DCFF</c>, z mirrormi co <c>$10</c>.</summary>
    public static readonly AddressRange Cia1 = new(0xDC00, 0x00FF, 0x000F);

    /// <summary>Okno rejestrów CIA2, <c>$DD00</c>–<c>$DDFF</c>, z mirrormi co <c>$10</c>.</summary>
    public static readonly AddressRange Cia2 = new(0xDD00, 0x00FF, 0x000F);

    /// <summary>Okno kartridża, <c>$DE00</c>–<c>$DFFF</c>; oba okna 256-bajtowe trafiają do jednego urządzenia.</summary>
    public static readonly AddressRange Expansion = new(0xDE00, 0x01FF, 0x00FF);

    // Import: fabryka MemoryMap (Build/Bind/RejectingBus) pominięta — dekodowanie I/O robi C64CycleBus.
}
