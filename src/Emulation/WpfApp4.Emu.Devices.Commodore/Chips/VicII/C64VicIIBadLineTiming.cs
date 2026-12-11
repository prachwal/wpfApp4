namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Wyprowadzony z artykułu harmonogram c-accessów dla warunku badline w danej linii.</summary>
/// <param name="ConditionCycle">Cykl, w którym warunek badline pojawił się w tej linii.</param>
/// <param name="BaLowCycle">Pierwszy cykl z BA low.</param>
/// <param name="AecLowCycle">Pierwszy cykl, w którym VIC rzeczywiście posiada phi2.</param>
/// <param name="FirstCAccessCycle">Pierwszy cykl z c-access.</param>
/// <param name="LastCAccessCycle">Ostatni cykl z c-access.</param>
/// <param name="CAccessCount">Liczba c-accessów w linii.</param>
/// <param name="InvalidSampleCount">Liczba c-accessów wykonanych, zanim AEC zeszło.</param>
/// <remarks>
/// Model jest wyprowadzony z reguł artykułu Cebix, a nie z implementacji emulatora:
/// BA idzie low od cyklu następującego po powstaniu warunku, ale nie wcześniej niż
/// w cyklu BA warning; AEC podąża za BA z opóźnieniem trzech cykli; c-accessy mieszczą
/// się w cyklach 15–54 i zaczynają się nie wcześniej niż w cyklu BA low. Odczyty wykonane,
/// gdy AEC jest jeszcze high, nie docierają do pamięci — magistrala danych VIC jest
/// w tri-state — więc liczą się jako próbki nieważne.
/// </remarks>
public readonly record struct C64VicIIBadLineSchedule(
    int ConditionCycle,
    int BaLowCycle,
    int AecLowCycle,
    int FirstCAccessCycle,
    int LastCAccessCycle,
    int CAccessCount,
    int InvalidSampleCount)
{
    /// <summary>Czy warunek powstał tak późno, że część próbek jest nieważna.</summary>
    public bool HasInvalidSamples => InvalidSampleCount > 0;
}

/// <summary>Wyprowadza harmonogram c-accessów z reguł artykułu dla potwierdzonego profilu.</summary>
/// <remarks>
/// Typ jest czystą funkcją: nie czyta rejestrów, nie zna pamięci i nie zmienia stanu.
/// Dzięki temu fixture może porównać jego wynik z wartościami policzonymi ręcznie
/// z artykułu, bez udziału produkcyjnego schedulera.
/// </remarks>
public static class C64VicIIBadLineTiming
{
    /// <summary>Pierwszy cykl, w którym BA może zostać opuszczone.</summary>
    public const int FirstPossibleBaCycle = 12;

    /// <summary>Pierwszy cykl okna c-accessów.</summary>
    public const int FirstCAccessWindowCycle = 15;

    /// <summary>Ostatni cykl okna c-accessów.</summary>
    public const int LastCAccessWindowCycle = 54;

    /// <summary>Opóźnienie AEC za BA, wyrażone w cyklach.</summary>
    public const int AecDelayAfterBa = 3;

    /// <summary>Wartość odczytana, gdy magistrala danych VIC nie jest napędzana.</summary>
    public const byte InvalidSampleData = 0xFF;

    /// <summary>Harmonogram dla warunku, który trwa od początku linii (standardowy badline).</summary>
    /// <param name="profile">Profil rewizji definiujący okno c-accessów.</param>
    public static C64VicIIBadLineSchedule Standard(C64VicIITimingProfile profile) => Derive(profile, 1);

    /// <summary>Wyprowadza harmonogram dla warunku, który pojawił się w danym cyklu linii.</summary>
    /// <param name="profile">Profil rewizji definiujący okno c-accessów.</param>
    /// <param name="conditionCycle">Cykl, w którym warunek badline pojawił się w tej linii.</param>
    /// <returns>Harmonogram z cyklami BA, AEC, zakresem c-accessów i liczbą próbek nieważnych.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Cykl warunku leży poza zakresem linii.</exception>
    public static C64VicIIBadLineSchedule Derive(C64VicIITimingProfile profile, int conditionCycle)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (conditionCycle < 1 || conditionCycle > profile.CyclesPerLine)
            throw new ArgumentOutOfRangeException(nameof(conditionCycle), conditionCycle, "Condition cycle must lie inside the line.");

        int lastCAccess = Math.Min(profile.GraphicsLastCycle - 1, LastCAccessWindowCycle);

        // BA can only be pulled after the warning point, and only from the cycle after the
        // condition appeared. The article states that a condition created late pulls BA low
        // "in the next cycle"; an early condition is limited by the warning window.
        int baLow = Math.Max(FirstPossibleBaCycle, conditionCycle + 1);

        int aecLow = baLow + AecDelayAfterBa;

        // Once BA is low the VIC takes the bus, but c-accesses only happen inside the window.
        int firstCAccess = Math.Max(FirstCAccessWindowCycle, baLow);

        int count = firstCAccess > lastCAccess ? 0 : lastCAccess - firstCAccess + 1;
        int invalid = Math.Clamp(aecLow - firstCAccess, 0, count);

        return new C64VicIIBadLineSchedule(
            conditionCycle,
            baLow,
            aecLow,
            firstCAccess,
            lastCAccess,
            count,
            invalid);
    }
}
