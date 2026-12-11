using WpfApp4.Emu.Chips.C64.Contracts;

namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>
/// Serializowalny stan sequencera VIC-II, wersjonowany i niezależny od zachowania.
/// </summary>
/// <param name="Version">Wersja kontraktu; pozwala odrzucić stan zapisany przez starszą wersję modelu.</param>
/// <param name="RasterLine">Linia rastra 0–311.</param>
/// <param name="RasterCycle">Następny cykl 1-based w linii.</param>
/// <param name="VideoCounterBase">Baza licznika wideo dla bieżącego wiersza tekstu.</param>
/// <param name="VideoCounter">Bieżąca wartość licznika wideo.</param>
/// <param name="VideoMatrixLineIndex">Indeks w wierszu video matrix, czyli licznik kolumn c-access.</param>
/// <param name="RasterCharacterCounter">Licznik wiersza znaku 0–7.</param>
/// <param name="DenLatched">Stan zatrzasku DEN.</param>
/// <param name="DisplayState">Czy sekwencer jest w display state.</param>
/// <param name="MatrixDmaActive">Czy trwa DMA video matrix.</param>
/// <param name="SampledBadLineCondition">Warunek badline próbkowany na starcie bieżącego cyklu.</param>
/// <param name="RasterIrqFiredThisLine">Czy przerwanie rastrowe już się w tej linii pojawiło.</param>
/// <param name="PreviousRasterCompareLine">Poprzednio widziana wartość porównania rastra.</param>
/// <param name="CAccessFirstCycle">Pierwszy cykl c-access dla harmonogramu w tej linii.</param>
/// <param name="InvalidCSamples">Liczba próbek nieważnych w tej linii.</param>
/// <param name="LateSchedule">Harmonogram późnego warunku albo <see langword="null"/>.</param>
/// <param name="BaHigh">Bieżący poziom BA.</param>
/// <param name="PreviousBaHigh">Poprzedni poziom BA, potrzebny do wykrycia zbocza.</param>
/// <param name="AecHigh">Bieżący poziom AEC.</param>
/// <param name="PreviousAecHigh">Poprzedni poziom AEC.</param>
/// <param name="SpriteYExpansionObserved">Poprzednio widziana maska rozciągania pionowego.</param>
/// <param name="SpriteYCoordinates">Osiem współrzędnych Y sprite’ów.</param>
/// <param name="SpritePointers">Osiem wskaźników danych sprite’ów.</param>
/// <param name="SpriteMemoryCounters">Osiem liczników MC.</param>
/// <param name="SpriteMemoryCounterBases">Osiem wartości MCBASE.</param>
/// <param name="SpriteDmaActive">Osiem znaczników aktywnego DMA.</param>
/// <param name="SpriteAdvanceLine">Osiem przerzutników advance.</param>
/// <param name="SpriteDisplay">Osiem zatrzasków display.</param>
/// <param name="SpriteCrunchPending">Osiem oczekujących crunch’y.</param>
/// <param name="SpriteCrunchApplied">Osiem zastosowanych crunch’y.</param>
/// <param name="SpriteFetchedRows">Osiem pobranych wierszy danych sprite’ów.</param>
/// <param name="MatrixLine">Czterdzieści bajtów wiersza video matrix.</param>
/// <param name="ColorLine">Czterdzieści nibbli Color RAM.</param>
/// <param name="GraphicsLine">Czterdzieści bajtów grafiki pobranych w tej linii.</param>
/// <param name="Registers">Stan pliku rejestrów wraz z kolejką widoczności, albo <see langword="null"/>.</param>
/// <remarks>
/// Stan jest **danymi**, a nie zachowaniem: nie ma tu metod, które coś liczą, bo odtworzenie ma
/// polegać na przepisaniu wartości, a nie na powtórzeniu logiki. To jest cała różnica między
/// kontraktem gotowym a dopisywaniem serializacji po fakcie — drugie wymagałoby wyciągania logiki
/// z pól prywatnych i przenoszenia jej do osobnego typu.
/// Wersja jest częścią kontraktu, więc zmiana układu pól musi ją podnieść; odtworzenie stanu
/// o nieznanej wersji jest odrzucane zamiast interpretowane.
/// Kolejka widoczności zapisów rejestru nie należy do sequencera i jest odtwarzana razem z plikiem
/// rejestrów, żeby oba elementy nie mogły się rozjechać.
/// </remarks>
public sealed record C64VicIIState(
    int Version,
    int RasterLine,
    int RasterCycle,
    ushort VideoCounterBase,
    ushort VideoCounter,
    int VideoMatrixLineIndex,
    byte RasterCharacterCounter,
    bool DenLatched,
    bool DisplayState,
    bool MatrixDmaActive,
    bool SampledBadLineCondition,
    bool RasterIrqFiredThisLine,
    int PreviousRasterCompareLine,
    int CAccessFirstCycle,
    int InvalidCSamples,
    C64VicIIBadLineSchedule? LateSchedule,
    bool BaHigh,
    bool PreviousBaHigh,
    bool AecHigh,
    bool PreviousAecHigh,
    byte SpriteYExpansionObserved,
    byte[] SpriteYCoordinates,
    byte[] SpritePointers,
    byte[] SpriteMemoryCounters,
    byte[] SpriteMemoryCounterBases,
    bool[] SpriteDmaActive,
    bool[] SpriteAdvanceLine,
    bool[] SpriteDisplay,
    bool[] SpriteCrunchPending,
    bool[] SpriteCrunchApplied,
    uint[] SpriteFetchedRows,
    byte[] MatrixLine,
    byte[] ColorLine,
    byte[] GraphicsLine,
    C64VicIIRegistersState? Registers = null)
{
    /// <summary>Wersja kontraktu zapisywana w każdym stanie.</summary>
    public const int CurrentVersion = 1;
}

/// <summary>Serializowalny stan pliku rejestrów VIC wraz z kolejką widoczności.</summary>
/// <param name="Version">Wersja kontraktu.</param>
/// <param name="Registers">Czterdzieści bajtów okna rejestrów.</param>
/// <param name="PendingWrites">Kolejka widoczności, w kolejności dodania.</param>
/// <param name="LastValueOnWindow">Ostatnia wartość wystawiona na okno, czyli artefakt magistrali.</param>
/// <param name="WriteCount">Licznik przyjętych zapisów.</param>
/// <param name="Position">Pozycja w cyklu albo <see langword="null"/> bez kontekstu cyklu.</param>
/// <param name="CyclesPerLine">Długość linii używana przez kolejkę.</param>
/// <param name="RasterLine">Linia rastra widziana przez odczyt <c>$D011</c>/<c>$D012</c>.</param>
/// <param name="LightPenTriggered">Czy wyzwalacz lightpena jest już zajęty w tej klatce.</param>
/// <remarks>
/// Kolejka jest częścią stanu, bo wpisy mają licznik cykli, który biegnie razem z rastrem: gdyby
/// odtworzenie ją pominęło, zapis sprzed zapisu stanu stałby się widoczny natychmiast.
/// </remarks>
public sealed record C64VicIIRegistersState(
    int Version,
    byte[] Registers,
    C64VicIIPendingWrite[] PendingWrites,
    byte LastValueOnWindow,
    int WriteCount,
    C64CyclePosition? Position,
    int CyclesPerLine,
    int RasterLine,
    bool LightPenTriggered)
{
    /// <summary>Wersja kontraktu zapisywana w każdym stanie.</summary>
    public const int CurrentVersion = 1;
}
