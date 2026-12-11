namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Geometria jednostki borderu jednej rewizji VIC-II.</summary>
/// <param name="DotsPerCycle">Liczba pikseli przypadających na jeden cykl zegara.</param>
/// <param name="DotsPerLine">Liczba pozycji licznika X, po której następuje zawinięcie.</param>
/// <param name="LineStartDot">Pozycja licznika X odpowiadająca początkowi linii rastra, czyli cyklowi 1.</param>
/// <param name="FirstVerticalLine">Pierwsza linia pionowego blankingu.</param>
/// <param name="LastVerticalLine">Ostatnia linia pionowego blankingu.</param>
/// <remarks>
/// Wartości pochodzą z artykułu: para liczb CSEL/RSEL z 3.9 oraz tabela rozmiarów obrazu z 3.4.
/// Porównania w jednostce borderu działają na współrzędnych X i Y rastra, a nie na numerach cykli,
/// dlatego mapowanie cykl → X należy do tej geometrii i jest sprawdzalne: szerokość okna
/// (<c>RightComparisonDot - LeftComparisonDot</c>) musi wyjść 320 przy CSEL=1 i 304 przy CSEL=0,
/// czyli dokładnie tyle, ile podaje tabela rozmiarów obrazu.
/// <see cref="LineStartDot"/> jest wielkością zależną od układu, więc po dodaniu kolejnych rewizji
/// ta geometria powinna przenieść się do <see cref="C64VicIITimingProfile"/> razem z pokryciem
/// w manifeście zakresu; teraz jest osobnym typem, żeby nie rozszerzać profilu o dane bez
/// niezależnego źródła dla innych układów.
/// </remarks>
public readonly record struct C64VicIIBorderGeometry(
    int DotsPerCycle,
    int DotsPerLine,
    int LineStartDot,
    int FirstVerticalLine,
    int LastVerticalLine,
    int FirstVisibleDot = 0,
    int VisiblePixelCount = 0)
{
    /// <summary>Wartości porównań X i Y oraz geometrii cyklu dla MOS 6569 PAL.</summary>
    public static C64VicIIBorderGeometry Pal6569 { get; } = new(
        DotsPerCycle: 8,
        DotsPerLine: 512,
        LineStartDot: 404,
        FirstVerticalLine: 300,
        LastVerticalLine: 15,
        FirstVisibleDot: 480,
        VisiblePixelCount: 403);

    /// <summary>Widoczny zakres rastra MOS 6567R8: 235 linii i 418 pikseli w linii.</summary>
    public static C64VicIIBorderGeometry Ntsc6567R8 { get; } = new(
        DotsPerCycle: 8,
        DotsPerLine: 512,
        LineStartDot: 412,
        FirstVerticalLine: 13,
        LastVerticalLine: 40,
        FirstVisibleDot: 489,
        VisiblePixelCount: 418);

    /// <summary>Widoczny zakres rastra MOS 6567R56A: 234 linie i 411 pikseli w linii.</summary>
    public static C64VicIIBorderGeometry Ntsc6567R56A { get; } = new(
        DotsPerCycle: 8,
        DotsPerLine: 512,
        LineStartDot: 412,
        FirstVerticalLine: 13,
        LastVerticalLine: 40,
        FirstVisibleDot: 488,
        VisiblePixelCount: 411);

    /// <summary>Wartość porównania lewej krawędzi dla stanu bitu CSEL.</summary>
    /// <param name="csel">Stan bitu CSEL z rejestru <c>$D016</c>.</param>
    public static int LeftComparisonDot(bool csel) => csel ? 24 : 31;

    /// <summary>Wartość porównania prawej krawędzi dla stanu bitu CSEL.</summary>
    /// <param name="csel">Stan bitu CSEL z rejestru <c>$D016</c>.</param>
    public static int RightComparisonDot(bool csel) => csel ? 344 : 335;

    /// <summary>Pozycja licznika X, w której sekwencer zaczyna wystawiać grafikę.</summary>
    /// <remarks>
    /// CSEL nie przesuwa grafiki, a tylko progi borderu: artykuł 3.4 mówi, że pozycja i rozdzielczość
    /// okna się nie zmieniają, a CSEL=0 jedynie rozszerza border o 7 pikseli z lewej i 9 z prawej.
    /// Oba te przyrosty wynikają z różnicy obu par progów, więc początek grafiki to lewy próg przy
    /// CSEL=1, a jej szerokość to 320 pikseli.
    /// </remarks>
    public static int SequencerLeftDot => LeftComparisonDot(csel: true);

    /// <summary>Szerokość wyjścia sekwencera w pikselach, niezależna od CSEL.</summary>
    public static int SequencerWidth => RightComparisonDot(csel: true) - LeftComparisonDot(csel: true);

    /// <summary>O ile pikseli border wchodzi w okno z lewej strony przy CSEL=0.</summary>
    public static int LeftBorderGrowth => LeftComparisonDot(csel: false) - LeftComparisonDot(csel: true);

    /// <summary>O ile pikseli border wchodzi w okno z prawej strony przy CSEL=0.</summary>
    public static int RightBorderGrowth => RightComparisonDot(csel: true) - RightComparisonDot(csel: false);

    /// <summary>Wartość porównania górnej krawędzi dla stanu bitu RSEL.</summary>
    /// <param name="rsel">Stan bitu RSEL z rejestru <c>$D011</c>.</param>
    public static int TopComparisonLine(bool rsel) => rsel ? 51 : 55;

    /// <summary>Wartość porównania dolnej krawędzi dla stanu bitu RSEL.</summary>
    /// <param name="rsel">Stan bitu RSEL z rejestru <c>$D011</c>.</param>
    public static int BottomComparisonLine(bool rsel) => rsel ? 251 : 247;

    /// <summary>Szerokość okna obrazu w pikselach, wynikająca wprost z porównań krawędzi.</summary>
    /// <param name="csel">Stan bitu CSEL.</param>
    /// <returns>320 pikseli przy CSEL=1 i 304 przy CSEL=0, zgodnie z tabelą rozmiarów obrazu.</returns>
    public static int WindowWidth(bool csel) => RightComparisonDot(csel) - LeftComparisonDot(csel);

    /// <summary>Wysokość okna obrazu w liniach, wynikająca wprost z porównań krawędzi.</summary>
    /// <param name="rsel">Stan bitu RSEL z rejestru <c>$D011</c>.</param>
    /// <returns>200 linii przy RSEL=1 i 192 przy RSEL=0, zgodnie z tabelą rozmiarów obrazu.</returns>
    /// <remarks>
    /// Obie wartości są jedynymi możliwymi, bo para progów pionowych jest dobierana przez ten sam bit
    /// RSEL: górny i dolny próg zmieniają się razem, więc różnica nigdy nie daje wartości pośredniej.
    /// Dzięki temu wysokość okna jest własnością geometrii, a nie warunkiem sprawdzanym w pętli klatki.
    /// </remarks>
    public static int WindowHeight(bool rsel) => BottomComparisonLine(rsel) - TopComparisonLine(rsel);

    /// <summary>Zamienia numer cyklu w linii na pozycję licznika X.</summary>
    /// <param name="cycle">Numer cyklu 1–<c>DotsPerLine / DotsPerCycle</c>; wartości poza linią są zawijane.</param>
    /// <returns>Pozycja licznika X na początku tego cyklu.</returns>
    public int DotAtCycle(int cycle) => Wrap(LineStartDot + (DotsPerCycle * (cycle - 1)));

    /// <summary>Numer cyklu, w którym osiągana jest podana pozycja licznika X.</summary>
    /// <param name="dot">Pozycja licznika X.</param>
    /// <returns>Numer cyklu 1-based; pozycja może należeć do środka cyklu, bo porównania nie są wielokrotnościami ośmiu.</returns>
    public int CycleOfDot(int dot) => (ForwardDistance(LineStartDot, dot) / DotsPerCycle) + 1;

    /// <summary>Liczba pikseli od <paramref name="from"/> do <paramref name="to"/> w kierunku rosnącego rastra.</summary>
    /// <param name="from">Pozycja początkowa licznika X.</param>
    /// <param name="to">Pozycja końcowa licznika X.</param>
    /// <returns>Odległość w pikselach, zawsze w zakresie 0–<c>DotsPerLine - 1</c>.</returns>
    public int ForwardDistance(int from, int to) => Wrap(to - from);

    /// <summary>Zawija pozycję licznika X do zakresu linii.</summary>
    /// <param name="dot">Pozycja licznika X, także ujemna.</param>
    /// <returns>Pozycja w zakresie 0–<c>DotsPerLine - 1</c>.</returns>
    public int Wrap(int dot) => ((dot % DotsPerLine) + DotsPerLine) % DotsPerLine;

    /// <summary>Czy linia rastra leży w pionowym blankingu.</summary>
    /// <param name="rasterLine">Numer linii rastra.</param>
    /// <returns><see langword="true"/>, gdy sygnał wideo jest wyłączony dla całej linii.</returns>
    /// <remarks>
    /// Blanking obejmuje dwie sekcje klatki: linie przed pierwszym widocznym wierszem i po ostatnim.
    /// Wartości są z tabeli rozmiarów obrazu artykułu (6569: 300–311 i 0–15).
    /// </remarks>
    public bool IsVerticallyBlanked(int rasterLine) =>
        FirstVerticalLine <= LastVerticalLine
            ? rasterLine >= FirstVerticalLine && rasterLine <= LastVerticalLine
            : rasterLine >= FirstVerticalLine || rasterLine <= LastVerticalLine;

    /// <summary>Pierwsza widoczna linia w kolejności wyjścia obrazu.</summary>
    public int VisibleFirstLine(C64VicIITimingProfile profile) => (LastVerticalLine + 1) % profile.LinesPerFrame;

    /// <summary>Wysokość widocznego obrazu wyjściowego: PAL 6569 ma stały kadr 272 linii, pozostałe profile wynikają z wygaszania.</summary>
    public int OutputHeight(C64VicIITimingProfile profile) =>
        profile.Id == C64VicIITimingProfile.Pal6569Id ? C64VicIIFrameRenderer.VisibleHeight : VisibleLineCount(profile);

    /// <summary>Liczba linii poza pionowym wygaszaniem.</summary>
    public int VisibleLineCount(C64VicIITimingProfile profile)
    {
        int blankLines = FirstVerticalLine <= LastVerticalLine
            ? LastVerticalLine - FirstVerticalLine + 1
            : profile.LinesPerFrame - FirstVerticalLine + LastVerticalLine + 1;
        return profile.LinesPerFrame - blankLines;
    }

    /// <summary>Wiersz widocznego obrazu dla linii rastra albo -1, gdy trwa wygaszanie.</summary>
    public int VisibleRow(int rasterLine, C64VicIITimingProfile profile) => IsVerticallyBlanked(rasterLine)
        ? -1
        : (rasterLine - VisibleFirstLine(profile) + profile.LinesPerFrame) % profile.LinesPerFrame;

    /// <summary>Początkowy offset linii do przycięcia widocznego zakresu do szerokości wyjścia.</summary>
    public int VisibleCropStart(int outputWidth)
    {
        if (VisiblePixelCount < outputWidth)
            throw new ArgumentOutOfRangeException(nameof(outputWidth), "Output width must fit inside the visible raster width.");
        return ForwardDistance(LineStartDot, FirstVisibleDot) + ((VisiblePixelCount - outputWidth) / 2);
    }
}

/// <summary>Stan dwóch przerzutników jednostki borderu VIC-II.</summary>
/// <remarks>
/// Przerzutniki są przełączane przez porównania pozycji wiązki z wartościami zależnymi od CSEL i RSEL,
/// zgodnie z regułami 1–6 artykułu 3.9. Porównania dopasowują się wyłącznie przy dokładnym trafieniu,
/// więc kolejność i moment zdarzeń mają znaczenie: najpierw porównania opisujące pion, a dopiero
/// potem reguła 6, która kasuje przerzutnik główny tylko przy skasowanym pionie.
/// </remarks>
public sealed class C64VicIIBorderUnit
{
    private readonly int _cyclesPerLine;

    /// <summary>Tworzy jednostkę borderu dla podanej geometrii i profilu.</summary>
    /// <param name="geometry">Geometria porównań i cyklu.</param>
    /// <param name="cyclesPerLine">Liczba cykli w linii rastra; wyznacza cykl porównania pionu.</param>
    /// <exception cref="ArgumentException">Liczba cykli jest mniejsza niż dwa.</exception>
    public C64VicIIBorderUnit(C64VicIIBorderGeometry geometry, int cyclesPerLine)
    {
        if (cyclesPerLine < 2)
            throw new ArgumentException("A raster line needs at least two cycles.", nameof(cyclesPerLine));

        Geometry = geometry;
        _cyclesPerLine = cyclesPerLine;
    }

    /// <summary>Tworzy jednostkę borderu dla podanego profilu i geometrii.</summary>
    /// <param name="profile">Profil rewizji.</param>
    /// <param name="geometry">Geometria porównań i cyklu.</param>
    public static C64VicIIBorderUnit ForProfile(C64VicIITimingProfile profile, C64VicIIBorderGeometry geometry)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new C64VicIIBorderUnit(geometry, profile.CyclesPerLine);
    }

    /// <summary>Geometria porównań i cyklu używana przez tę jednostkę.</summary>
    public C64VicIIBorderGeometry Geometry { get; }

    /// <summary>
    /// Czy bit RSEL jest ustawiony. Jest to wejście sterujące, a nie pamiętane ustawienie: program
    /// może zmienić RSEL w środku linii, a porównanie użyje wartości obowiązującej w momencie trafienia.
    /// </summary>
    public bool RasterLineSelect { get; set; }

    /// <summary>Czy bit CSEL jest ustawiony; steruje wartościami porównań poziomych.</summary>
    public bool ColumnSelect { get; set; }

    /// <summary>Główny przerzutnik borderu; ustawiony wybiera kolor <c>$D020</c> na wyjściu.</summary>
    public bool MainBorderSet { get; private set; }

    /// <summary>Pionowy przerzutnik borderu; ustawiony blokuje kasowanie głównego i tło zamiast grafiki.</summary>
    public bool VerticalBorderSet { get; private set; }

    /// <summary>Kasuje oba przerzutniki, czyli stan przyjęty dla początku pracy modelu.</summary>
    /// <remarks>
    /// Artykuł nie mówi, w jakim stanie są przerzutniki po włączeniu zasilania. Model jest
    /// deterministyczny od pierwszego porównania prawej krawędzi, bo to ono ustawia przerzutnik główny
    /// i od tego momentu stan nie zależy już od wartości początkowej.
    /// </remarks>
    public void Reset()
    {
        MainBorderSet = false;
        VerticalBorderSet = false;
    }

    /// <summary>Przetwarza osiągnięcie jednej pozycji licznika X w linii.</summary>
    /// <param name="rasterLine">Numer linii rastra, czyli bieżąca współrzędna Y.</param>
    /// <param name="dot">Bieżąca pozycja licznika X.</param>
    /// <param name="denSet">Czy bit DEN w rejestrze <c>$D011</c> jest ustawiony.</param>
    /// <remarks>
    /// Porównania są bezstanowe: w każdej pozycji licznik X jest porównywany z aktualnym progiem
    /// i przerzutnik przełącza się tylko przy dokładnym trafieniu. Właśnie dlatego działa trik
    /// z hyperscreenem: jeśli program zmieni CSEL albo RSEL tak, że próg znajdzie się za wiązką,
    /// równość nigdy nie zajdzie i border pozostanie w stanie, w którym był — bez potrzeby
    /// pamiętania, że porównanie zostało pominięte.
    /// </remarks>
    public void OnDot(int rasterLine, int dot, bool denSet)
    {
        if (dot == C64VicIIBorderGeometry.LeftComparisonDot(ColumnSelect))
            OnLeftComparison(rasterLine, denSet);
        else if (dot == C64VicIIBorderGeometry.RightComparisonDot(ColumnSelect))
            MainBorderSet = true;

        if (dot == Geometry.DotAtCycle(_cyclesPerLine))
            OnVerticalComparisonInCycle63(rasterLine, denSet);
    }

    /// <summary>Przetwarza osiągnięcie prawej krawędzi: reguła 1 ustawia przerzutnik główny.</summary>
    public void OnRightComparison() => MainBorderSet = true;

    /// <summary>Przetwarza osiągnięcie lewej krawędzi: reguły 4, 5 i 6.</summary>
    /// <param name="rasterLine">Numer linii rastra, z którym porównywana jest bieżąca współrzędna Y.</param>
    /// <param name="denSet">Czy bit DEN w rejestrze <c>$D011</c> jest ustawiony.</param>
    /// <remarks>
    /// Reguły 4 i 5 dotyczą dolnej i górnej wartości porównania Y w tym samym momencie, w którym
    /// porównywana jest lewa krawędź X. Reguła 6 kasuje przerzutnik główny tylko wtedy, gdy pionowy
    /// przerzutnik jest skasowany, dlatego jest stosowana po dwóch poprzednich.
    /// </remarks>
    public void OnLeftComparison(int rasterLine, bool denSet)
    {
        OnVerticalComparison(rasterLine, denSet);

        if (!VerticalBorderSet)
            MainBorderSet = false;
    }

    /// <summary>Przetwarza porównanie pionu w cyklu 63: reguły 2 i 3.</summary>
    /// <param name="rasterLine">Numer linii rastra.</param>
    /// <param name="denSet">Czy bit DEN w rejestrze <c>$D011</c> jest ustawiony.</param>
    public void OnVerticalComparisonInCycle63(int rasterLine, bool denSet) =>
        OnVerticalComparison(rasterLine, denSet);

    private void OnVerticalComparison(int rasterLine, bool denSet)
    {
        if (rasterLine == C64VicIIBorderGeometry.BottomComparisonLine(RasterLineSelect))
            VerticalBorderSet = true;
        else if (denSet && rasterLine == C64VicIIBorderGeometry.TopComparisonLine(RasterLineSelect))
            VerticalBorderSet = false;
    }
}
