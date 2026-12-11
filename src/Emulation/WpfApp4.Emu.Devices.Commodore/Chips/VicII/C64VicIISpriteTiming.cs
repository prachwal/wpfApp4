namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Reguły cyklu życia sprite’ów, wyprowadzone z artykułu dla potwierdzonego profilu.</summary>
/// <remarks>
/// Typ zawiera wyłącznie czyste funkcje i stałe. Nie zna pamięci ani schedulera, dzięki czemu
/// fixture może policzyć wartości oczekiwane ręcznie i porównać je bez udziału produkcyjnego kodu.
/// </remarks>
public static class C64VicIISpriteTiming
{
    /// <summary>Pierwszy cykl, w którym VIC porównuje Y sprite’ów z rastrem i może włączyć DMA.</summary>
    public const int DmaCompareFirstCycle = 55;

    /// <summary>Drugi cykl porównania Y; w jego drugiej fazie odwracany jest flip-flop advance.</summary>
    public const int DmaCompareSecondCycle = 56;

    /// <summary>Cykl, w którym MC jest ładowane z MCBASE, a display włączany lub wyłączany.</summary>
    public const int DisplayLoadCycle = 58;

    /// <summary>Cykl, w którym sprawdzany jest flip-flop advance i postępuje wiersz sprite’a.</summary>
    public const int AdvanceRowCycle = 16;

    /// <summary>Wartość MCBASE, po której DMA sprite’a jest wyłączane.</summary>
    public const byte FinalMemoryCounterBase = 63;

    /// <summary>Oblicza MCBASE używane po skasowaniu rozciągania pionowego w trakcie wiersza.</summary>
    /// <param name="previousMemoryCounterBase">MCBASE sprzed postępu wiersza.</param>
    /// <param name="memoryCounter">Bieżące MC po trzech s-accesses.</param>
    /// <returns>MCBASE wyliczone mieszanką bitów zamiast zwykłego przepisania MC.</returns>
    /// <remarks>
    /// Artykuł, reguła 7a: gdy CPU skasuje bit MxYE, a flip-flop advance nie był ustawiony,
    /// MCBASE nie jest ładowane z MC, lecz z formuły
    /// <c>(0x2A &amp; (MCBASE &amp; MC)) | (0x15 &amp; (MCBASE | MC))</c>. Efektem jest „sprite crunch":
    /// kolejny wiersz jest czytany z przesuniętym MC.
    /// </remarks>
    public static byte CrunchMemoryCounterBase(byte previousMemoryCounterBase, byte memoryCounter) =>
        (byte)((0x2A & (previousMemoryCounterBase & memoryCounter))
            | (0x15 & (previousMemoryCounterBase | memoryCounter)));

    /// <summary>Czy DMA sprite’a powinno się wyłączyć po osiągnięciu danego MCBASE.</summary>
    /// <param name="memoryCounterBase">Wartość MCBASE po postępie wiersza.</param>
    public static bool IsFinalRow(byte memoryCounterBase) => memoryCounterBase == FinalMemoryCounterBase;
}
