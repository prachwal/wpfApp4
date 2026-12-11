namespace WpfApp4.Emu.Chips.C64.Contracts;

/// <summary>Uporządkowana pozycja zdarzenia w obrębie jednego cyklu rastra.</summary>
/// <remarks>
/// Typ opisuje wyłącznie <em>kolejność</em> zdarzeń w cyklu, a nie konkretne numery
/// dotów ani czas w nanosekundach. Uporządkowanie wynika z potwierdzonych faktów:
/// faza phi1 poprzedza phi2, a zapis CPU w phi2 nie może wpłynąć na zdarzenie, które
/// już się odbyło. Przypisanie tych kategorii do konkretnych pozycji w takcie zegara
/// wymaga niezależnego źródła i nie jest tu zakładane.
/// Wartości liczbowe rosną wraz z postępem cyklu, więc porównania są poprawne.
/// </remarks>
public enum C64CyclePosition
{
    /// <summary>Początek cyklu, przed próbkowaniem wejść przez sekwencer.</summary>
    Start = 0,

    /// <summary>Pierwsza faza cyklu, w której VIC wykonuje własny fetch.</summary>
    Phi1 = 1,

    /// <summary>Koniec phi1, po fetchu a przed przekazaniem phi2.</summary>
    Phi1End = 2,

    /// <summary>Druga faza cyklu, przydzielana CPU albo masterowi VIC.</summary>
    Phi2 = 3,

    /// <summary>Koniec phi2, po zakończeniu transferów tej fazy.</summary>
    Phi2End = 4,

    /// <summary>Koniec cyklu; od tego punktu obowiązują wartości przeznaczone na następny cykl.</summary>
    End = 5
}
