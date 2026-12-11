using WpfApp4.Emu.Chips.C64.Contracts;

namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Od którego momentu zapisany bit rejestru staje się widoczny dla logiki VIC.</summary>
/// <remarks>
/// Kategoria mówi, kiedy sekwencer może zobaczyć nową wartość bitu. Nie mówi nic
/// o dokładnym numerze dotu; to rozstrzygnięcie wymaga niezależnego źródła.
/// </remarks>
public enum C64VicIISeen
{
    /// <summary>Bit jest widoczny jeszcze w phi1 tego samego cyklu.</summary>
    SameCyclePhi1,

    /// <summary>Bit jest widoczny od phi2 tego samego cyklu.</summary>
    SameCyclePhi2,

    /// <summary>Bit jest widoczny dopiero od następnego cyklu.</summary>
    NextCycle,

    /// <summary>Bit jest widoczny dopiero od następnej linii rastra.</summary>
    NextLine
}

/// <summary>Reguła widoczności jednej grupy bitów rejestru VIC.</summary>
/// <param name="Mask">Bity rejestru, których dotyczy reguła.</param>
/// <param name="Rising">Moment widoczności dla zbocza 0 → 1.</param>
/// <param name="Falling">Moment widoczności dla zbocza 1 → 0.</param>
/// <remarks>
/// Osobne zbocza są konieczne, bo układ nie musi traktować ich identycznie: to jeden
/// z mechanizmów, który w innych implementacjach odpowiada za zachowanie trybów
/// przełączanych w trakcie linii.
/// </remarks>
public readonly record struct C64VicIIWriteRule(byte Mask, C64VicIISeen Rising, C64VicIISeen Falling);

/// <summary>Tabela widoczności zapisów rejestrów VIC dla potwierdzonego profilu.</summary>
/// <remarks>
/// Produkcyjna tabela zawiera wyłącznie reguły potwierdzone. Dla profilu PAL 6569
/// potwierdzony jest jeden baseline: zapis CPU w phi2 cyklu N jest widoczny dla
/// sekwencera najwcześniej od cyklu N+1. Węższe pozycje (widoczność w tym samym
/// cyklu, rozdzielone zbocza, odroczenie do następnej linii) są obsługiwane przez
/// mechanizm i przez jawnie podane reguły w testach, ale nie wolno ich włączyć do
/// tabeli produkcyjnej bez niezależnego źródła.
/// </remarks>
public static class C64VicIIWriteVisibility
{
    /// <summary>Reguła stosowana dla każdego rejestru, dla którego nie ma reguły szczegółowej.</summary>
    public static C64VicIIWriteRule Fallback { get; } =
        new(Mask: 0xFF, Rising: C64VicIISeen.NextCycle, Falling: C64VicIISeen.NextCycle);

    private static readonly Dictionary<ushort, C64VicIIWriteRule[]> ConfirmedRules =
        new Dictionary<ushort, C64VicIIWriteRule[]>
        {
            // Baseline obejmuje całe okno rejestrów: dla profilu PAL 6569 nie ma
            // potwierdzonego bitu, który byłby widoczny wcześniej niż od następnego cyklu.
            // Wpis jest jawny, żeby rozszerzanie tabeli o węższe pozycje było świadomą zmianą.
            [0x11] = [new(Mask: 0xFF, Rising: C64VicIISeen.NextCycle, Falling: C64VicIISeen.NextCycle)]
        };

    /// <summary>Zwraca potwierdzone reguły dla rejestru.</summary>
    /// <param name="registerOffset">Offset rejestru w oknie <c>0</c>–<c>$3F</c>.</param>
    /// <returns>Reguły o rozłącznych maskach; gdy brak wpisu, reguła <see cref="Fallback"/>.</returns>
    public static IReadOnlyList<C64VicIIWriteRule> RulesFor(ushort registerOffset) =>
        ConfirmedRules.TryGetValue(registerOffset, out C64VicIIWriteRule[]? rules) ? rules : [Fallback];

    /// <summary>Mapuje kategorię widoczności na pozycję w cyklu, w której zapis obowiązuje.</summary>
    /// <param name="seen">Kategoria widoczności z reguły.</param>
    /// <returns>Pozycja w cyklu zapisu.</returns>
    public static C64CyclePosition ToPosition(C64VicIISeen seen) => seen switch
    {
        C64VicIISeen.SameCyclePhi1 => C64CyclePosition.Phi1,
        C64VicIISeen.SameCyclePhi2 => C64CyclePosition.Phi2,
        _ => C64CyclePosition.Start
    };

    /// <summary>Wyraża moment widoczności jako liczbę cykli, po których wpis obowiązuje.</summary>
    /// <param name="seen">Kategoria widoczności z reguły.</param>
    /// <param name="cyclesPerLine">Liczba cykli w linii, potrzebna dla odroczenia do następnej linii.</param>
    /// <returns>Liczba cykli do osiągnięcia widoczności; 0 oznacza ten sam cykl.</returns>
    /// <remarks>
    /// Licznik jest względny, a nie oparty na numerze linii i cyklu, dzięki czemu
    /// zawinięcie rastra i klatki nie wymaga arytmetyki modulo w kolejce.
    /// </remarks>
    public static int ToCyclesRemaining(C64VicIISeen seen, int cyclesPerLine) => seen switch
    {
        C64VicIISeen.SameCyclePhi1 => 0,
        C64VicIISeen.SameCyclePhi2 => 0,
        C64VicIISeen.NextCycle => 1,
        C64VicIISeen.NextLine => Math.Max(1, cyclesPerLine),
        _ => 1
    };
}
