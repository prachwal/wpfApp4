namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Kolor jednego piksela grafiki VIC-II.</summary>
/// <param name="Index">Czterobitowy indeks koloru, czyli dokładnie to, co VIC podaje na wyjście.</param>
/// <param name="IsBackground">
/// Czy piksel jest tłem. W trybach multicolor także kombinacja „01" jest tłem, co ma znaczenie
/// dla priorytetu sprite’ów i detekcji kolizji, a nie dla samego koloru.
/// </param>
/// <remarks>
/// Indeks, a nie wartość RGB: VIC wystawia numer jednego z 16 kolorów, a paleta PAL jest
/// analogowa, więc konwersja na RGB należy do warstwy wyżej i jest wstrzykiwana.
/// </remarks>
public readonly record struct C64VicIIColor(byte Index, bool IsBackground);

/// <summary>Cztery rejestry tła VIC-II: <c>$D021</c>–<c>$D024</c>.</summary>
/// <param name="Background0">Kolor z <c>$D021</c>.</param>
/// <param name="Background1">Kolor z <c>$D022</c>, używany tylko przez tryby multicolor i ECM.</param>
/// <param name="Background2">Kolor z <c>$D023</c>, używany tylko przez tryby multicolor i ECM.</param>
/// <param name="Background3">Kolor z <c>$D024</c>, używany tylko przez tryb ECM.</param>
public readonly record struct C64VicIIBackground(
    byte Background0,
    byte Background1,
    byte Background2,
    byte Background3)
{
    /// <summary>Wybiera jedno z czterech teł, tak jak robi to dwubitowy wybór w trybie ECM.</summary>
    /// <param name="selection">Wybór 0–3; bity powyżej dwubitowego pola są pomijane.</param>
    /// <returns>Kolor wskazanego tła.</returns>
    public byte Select(int selection) => (selection & 0x03) switch
    {
        1 => Background1,
        2 => Background2,
        3 => Background3,
        _ => Background0,
    };
}

/// <summary>Zamienia dane jednej linii na indeksy kolorów, czyli piksele grafiki tła.</summary>
/// <remarks>
/// Kody bitowe i zestawy kolorów są przepisane z tabel artykułu, sekcje 3.7.3.1–3.7.3.9.
/// Kolejność bitów wynika z artykułu: sekwencer to rejestr przesuwany, a przy sprite’ach artykuł
/// mówi wprost, że bity wypychane są wyświetlane (reguła 6 z 3.8.1), więc najstarszy bit jest
/// pikselem najbardziej z lewej. Cross-check z przypiętym VICE (`vicii-draw.c`) potwierdza to samo:
/// tabele pikseli indeksuje się najpierw górnym nibble bajtu.
/// Tryby nieprawidłowe nie mają osobnej ścieżki: to te same kształty pikseli z wyzerowanym
/// kolorem, co odpowiada opisowi artykułu („the color black", „generated graphics is similar to
/// that of the multicolor text mode").
/// </remarks>
public static class C64VicIIPixelGenerator
{
    /// <summary>Liczba pikseli przypadających na jedną kolumnę, także w trybach multicolor.</summary>
    public const int PixelsPerCharacter = 8;

    /// <summary>Liczba różnych pikseli w kolumnie trybu multicolor; każdy zajmuje dwa miejsca.</summary>
    public const int MulticolorPixelsPerCharacter = 4;

    /// <summary>Liczba kolumn w wierszu video matrix.</summary>
    public const int CharactersPerLine = C64VicIIAddressGenerator.TextLineAddresses;

    /// <summary>Liczba pikseli jednego wiersza display window.</summary>
    public const int PixelsPerLine = CharactersPerLine * PixelsPerCharacter;

    /// <summary>Największe przesunięcie poziome, jakie mieści się w polu XSCROLL.</summary>
    public const int MaxXScroll = 7;

    /// <summary>Zamienia jeden znak na osiem pikseli.</summary>
    /// <param name="mode">Tryb grafiki.</param>
    /// <param name="graphics">Bajt grafiki z g-accessu, czyli wiersz generatora znaków albo bitmapy.</param>
    /// <param name="matrixCode">Dolne osiem bitów danych c-accessu, czyli bajt video matrix.</param>
    /// <param name="colorNibble">Górne cztery bity danych c-accessu, czyli nibble Color RAM.</param>
    /// <param name="background">Rejestry tła <c>$D021</c>–<c>$D024</c>.</param>
    /// <param name="destination">Osiem miejsc na piksele znaku.</param>
    /// <exception cref="ArgumentException">Miejsce docelowe jest za małe.</exception>
    /// <remarks>
    /// Dane c-accessu tworzą razem dwanaście bitów: bity 0–7 to bajt video matrix, a bity 8–11 to
    /// nibble Color RAM. Artykuł opisuje wybór koloru wyłącznie tymi dwunastoma bitami — bajt
    /// g-accessu jest wzorcem pikseli, nie paletą. W trybach bitmapowych kolory pochodzą z bajtu
    /// video matrix (kolory par „0”/„1” oraz „01”/„10”), więc oba argumenty są potrzebne osobno.
    /// </remarks>
    public static void RenderCharacter(
        C64VicIIMode mode,
        byte graphics,
        byte matrixCode,
        byte colorNibble,
        in C64VicIIBackground background,
        Span<C64VicIIColor> destination)
    {
        if (destination.Length < PixelsPerCharacter)
            throw new ArgumentException("A character needs eight pixel slots.", nameof(destination));

        Span<byte> colors = stackalloc byte[4];
        colors.Clear();
        C64VicIIRenderShape shape = ResolveColors(mode, matrixCode, colorNibble, background, colors);

        if (!shape.Multicolor)
        {
            C64VicIIColor backgroundPixel = new(colors[0], IsBackground: true);
            C64VicIIColor foreground = new(colors[3], IsBackground: false);
            for (var pixel = 0; pixel < PixelsPerCharacter; pixel++)
            {
                bool set = (graphics & (0x80 >> pixel)) != 0;
                destination[pixel] = set ? foreground : backgroundPixel;
            }

            return;
        }

        for (var pixel = 0; pixel < MulticolorPixelsPerCharacter; pixel++)
        {
            // Two adjacent bits form one pixel, most significant pair first, and the pixel is twice
            // as wide, so both slots of the pair get the same colour.
            int pair = (graphics >> (6 - (2 * pixel))) & 0x03;
            C64VicIIColor color = new(colors[pair], IsBackground: pair < shape.BackgroundColors);
            destination[2 * pixel] = color;
            destination[(2 * pixel) + 1] = color;
        }
    }

    /// <summary>Zamienia cały wiersz matrix, Color RAM i grafiki na <see cref="PixelsPerLine"/> pikseli.</summary>
    /// <param name="mode">Tryb grafiki.</param>
    /// <param name="graphicsLine">Czterdzieści bajtów grafiki pobranych w g-accessach.</param>
    /// <param name="colorLine">Czterdzieści nibbli Color RAM pobranych w c-accessach.</param>
    /// <param name="matrixLine">Czterdzieści bajtów video matrix pobranych w c-accessach.</param>
    /// <param name="background">Rejestry tła <c>$D021</c>–<c>$D024</c>.</param>
    /// <param name="destination">Miejsce na <see cref="PixelsPerLine"/> pikseli.</param>
    /// <exception cref="ArgumentException">Którekolwiek wejście jest za krótkie.</exception>
    /// <remarks>
    /// Wiersz matrix jest potrzebny w każdym trybie: bity 6–7 jego bajtu wybierają tło znaku
    /// w trybie ECM, a w trybach bitmapowych jego dwa nibble są kolorami par „0”/„1” i „01”/„10”.
    /// </remarks>
    public static void RenderLine(
        C64VicIIMode mode,
        ReadOnlySpan<byte> graphicsLine,
        ReadOnlySpan<byte> colorLine,
        ReadOnlySpan<byte> matrixLine,
        in C64VicIIBackground background,
        Span<C64VicIIColor> destination)
    {
        if (graphicsLine.Length < CharactersPerLine)
            throw new ArgumentException("A text line holds forty graphics bytes.", nameof(graphicsLine));
        if (colorLine.Length < CharactersPerLine)
            throw new ArgumentException("A text line holds forty Color RAM nibbles.", nameof(colorLine));
        if (matrixLine.Length < CharactersPerLine)
            throw new ArgumentException("A text line holds forty video matrix bytes.", nameof(matrixLine));
        if (destination.Length < PixelsPerLine)
            throw new ArgumentException("A text line needs 320 pixel slots.", nameof(destination));

        for (var column = 0; column < CharactersPerLine; column++)
        {
            RenderCharacter(
                mode,
                graphicsLine[column],
                matrixLine[column],
                colorLine[column],
                background,
                destination.Slice(column * PixelsPerCharacter, PixelsPerCharacter));
        }
    }

    /// <summary>Przesuwa gotowe piksele w prawo o XSCROLL, wypełniając powstałą lukę.</summary>
    /// <param name="pixels">Piksele jednego wiersza, modyfikowane w miejscu.</param>
    /// <param name="xscroll">Przesunięcie 0–7 z bitów 0–2 rejestru <c>$D016</c>.</param>
    /// <param name="gap">Kolor, który trafia w zwolnione miejsca po lewej stronie.</param>
    /// <exception cref="ArgumentOutOfRangeException">Przesunięcie spoza zakresu 0–7.</exception>
    /// <remarks>
    /// Artykuł (3.4 i 3.7.3) mówi, że XSCROLL przesuwa grafikę w oknie o 0–7 pikseli w prawo,
    /// a zwiększenie XSCROLL w środku linii dokłada piksele tła. Przesunięcie w prawo jest tym
    /// samym mechanizmem: zawartość wychodzi za prawą krawędź okna, a po lewej zostaje luka.
    /// Kolor tej luki jest parametrem, bo normalnie zasłania ją lewe obramowanie; dopiero
    /// przy otwartym obramowaniu widać tam wyjście sekwencera, więc decyzja należy do wołającego.
    /// </remarks>
    public static void ApplyXScroll(Span<C64VicIIColor> pixels, int xscroll, in C64VicIIColor gap)
    {
        if (xscroll is < 0 or > MaxXScroll)
            throw new ArgumentOutOfRangeException(nameof(xscroll), xscroll, "XSCROLL is a three-bit value.");

        for (int pixel = pixels.Length - 1; pixel >= 0; pixel--)
            pixels[pixel] = pixel >= xscroll ? pixels[pixel - xscroll] : gap;
    }

    /// <summary>Pierwszy cykl, w którym fetch phi1 może zobaczyć zapis rejestru.</summary>
    /// <param name="profile">Profil rewizji.</param>
    /// <param name="writeCycle">Cykl, w którym wykonano zapis w phi2.</param>
    /// <param name="seen">Potwierdzona kategoria widoczności bitu.</param>
    /// <returns>Numer cyklu; wartości poza linią oznaczają, że linia jest nietknięta.</returns>
    /// <remarks>
    /// g-accessy odbywają się w phi1, więc zapis widoczny dopiero od phi2 tego samego cyklu nie może
    /// wpłynąć na fetch z tego cyklu — dopiero na fetch następnego. Kategoria
    /// <see cref="C64VicIISeen.SameCyclePhi1"/> jest jedyną, która trafia jeszcze w phi1 zapisu.
    /// Model dotyczy bitów próbkowanych przy adresowaniu i wyborze trybu (ECM/BMM/MCM, <c>$D018</c>,
    /// bity scrollu); moment próbkowania rejestrów kolorów nie jest jeszcze potwierdzony.
    /// </remarks>
    public static int FirstCycleSeeingTheWrite(
        C64VicIITimingProfile profile,
        int writeCycle,
        C64VicIISeen seen)
    {
        int cycles = seen == C64VicIISeen.SameCyclePhi1
            ? 0
            : Math.Max(1, C64VicIIWriteVisibility.ToCyclesRemaining(seen, profile.CyclesPerLine));
        return writeCycle + cycles;
    }

    /// <summary>Pierwszy piksel wiersza, na który może wpłynąć zapis rejestru.</summary>
    /// <param name="profile">Profil rewizji.</param>
    /// <param name="writeCycle">Cykl, w którym wykonano zapis w phi2.</param>
    /// <param name="seen">Potwierdzona kategoria widoczności bitu.</param>
    /// <returns>
    /// Indeks piksela 0–319 albo wartość <see cref="PixelsPerLine"/> lub większa, gdy zapis nie
    /// zdąży wpłynąć na tę linię, bo wszystkie g-accessy już się odbyły.
    /// </returns>
    /// <remarks>
    /// Wiersz matrix jest pobierany w cyklach <see cref="C64VicIITimingProfile.GraphicsFirstCycle"/>
    /// do ostatniego slotu grafiki, po jednej kolumnie na cykl, więc kolumna <c>k</c> jest adresowana
    /// w cyklu <c>GraphicsFirstCycle + k</c>, a jej piksele zajmują osiem miejsc od <c>8k</c>.
    /// Opóźnienie potoku jest więc wyrażone w kolumnach, a nie w dotach: artykuł zastrzega, że wiersz
    /// „Graph." na diagramach nie odpowiada rzeczywistemu sygnałowi wideo, tylko służy do pozycjonowania
    /// sprite’ów, więc mapowanie cykl–dot nie jest tu twierdzone.
    /// </remarks>
    public static int FirstAffectedPixel(
        C64VicIITimingProfile profile,
        int writeCycle,
        C64VicIISeen seen)
    {
        int cycle = FirstCycleSeeingTheWrite(profile, writeCycle, seen);
        int column = cycle - profile.GraphicsFirstCycle;
        return column <= 0 ? 0 : column * PixelsPerCharacter;
    }

    /// <summary>Kształt pikseli znaku i liczba pierwszych kolorów liczących się jako tło.</summary>
    /// <param name="Multicolor">Czy piksele są dwubitowe, czyli dwa bity na jeden piksel.</param>
    /// <param name="BackgroundColors">
    /// Ile pierwszych kolorów znaku jest tłem dla priorytetu i kolizji, a nie pierwszym planem.
    /// </param>
    private readonly record struct C64VicIIRenderShape(bool Multicolor, int BackgroundColors);

    /// <summary>Wybiera cztery kolory znaku i kształt pikseli dla trybu.</summary>
    /// <param name="mode">Tryb grafiki.</param>
    /// <param name="matrixCode">Dolne osiem bitów danych c-accessu, czyli bajt video matrix.</param>
    /// <param name="colorNibble">Górne cztery bity danych c-accessu, czyli nibble Color RAM.</param>
    /// <param name="background">Rejestry tła.</param>
    /// <param name="colors">Cztery kolory: tło 1, tło 2, tło 3 i pierwszy plan; przed wywołaniem wyzerowane.</param>
    /// <returns>Kształt pikseli i liczba pierwszych kolorów liczących się jako tło.</returns>
    /// <remarks>
    /// Podział na tło i pierwszy plan jest **niezależny od trybu**: artykuł 3.8.2 ustala go na
    /// podstawie samego bitu MCM i używa go w priorytecie sprite’ów oraz w detekcji kolizji, więc
    /// przy MCM=1 tylko kombinacje „00” i „01” są tłem. Różnica między trybami dotyczy wyłącznie
    /// tego, z którego rejestru pochodzi kolor: w multicolor text para „10” rysuje <c>$D023</c>,
    /// ale nadal jest pierwszym planem.
    /// Tryby nieprawidłowe nie ustawiają żadnego koloru, więc zostają przy zerach przekazanych przez
    /// wołającego — kolor czarny jest wynikiem braku przypisania koloru, a nie osobną ścieżką kodu.
    /// </remarks>
    private static C64VicIIRenderShape ResolveColors(
        C64VicIIMode mode,
        byte matrixCode,
        byte colorNibble,
        in C64VicIIBackground background,
        Span<byte> colors)
    {
        switch (mode)
        {
            case C64VicIIMode.StandardText:
                // "0": background 0, "1": colour from bits 8-11 of c-data.
                colors[0] = background.Background0;
                colors[3] = colorNibble;
                return new(Multicolor: false, BackgroundColors: 1);

            case C64VicIIMode.EcmText:
                // "0": background chosen by bits 6/7 of c-data, "1": colour from bits 8-11.
                colors[0] = background.Select(C64VicIIAddressGenerator.EcmBackgroundSelection(matrixCode));
                colors[3] = colorNibble;
                return new(Multicolor: false, BackgroundColors: 1);

            case C64VicIIMode.StandardBitmap:
                // "0": colour from bits 0-3 of c-data, "1": colour from bits 4-7. In bitmap modes
                // those bits are the two nibbles of the video matrix byte; Color RAM is not read.
                colors[0] = (byte)(matrixCode & 0x0F);
                colors[3] = (byte)(matrixCode >> 4);
                return new(Multicolor: false, BackgroundColors: 1);

            case C64VicIIMode.MulticolorText:
                // "00": $D021, "01": $D022, "10": $D023, "11": colour from bits 8-10 of c-data.
                // The "11" colour is limited to colours 0-7, because bit 3 of the nibble is the
                // multicolor flag of that character. The "10" pair draws $D023, a background
                // *register*, but it still counts as foreground for priority and collisions: article
                // 3.7.3.2 says only "00" and "01" are background there, and 3.8.2 fixes the split at
                // two background combinations for every mode with MCM set.
                colors[0] = background.Background0;
                colors[1] = background.Background1;
                colors[2] = background.Background2;
                colors[3] = (byte)(colorNibble & 0x07);
                return new(
                    Multicolor: C64VicIIAddressGenerator.IsMulticolorCharacter(mode, colorNibble),
                    BackgroundColors: 2);

            case C64VicIIMode.MulticolorBitmap:
                // "00": $D021, "01": bits 4-7 of c-data, "10": bits 0-3, "11": bits 8-11. The
                // "01" and "10" colours therefore come from the two nibbles of the video matrix
                // byte, and only "11" uses Color RAM.
                // Only "00" and "01" are background, so "10" is a foreground colour here even
                // though the multicolor text table gives it a background register.
                colors[0] = background.Background0;
                colors[1] = (byte)(matrixCode >> 4);
                colors[2] = (byte)(matrixCode & 0x0F);
                colors[3] = colorNibble;
                return new(Multicolor: true, BackgroundColors: 2);

            case C64VicIIMode.InvalidText:
                // Same shape as multicolor text mode with the character set reduced to 64 characters,
                // but every colour is black and only "00" and "01" count as background, so the sprite
                // collision trick can read out which pixels are foreground.
                return new(
                    Multicolor: C64VicIIAddressGenerator.IsMulticolorCharacter(mode, colorNibble),
                    BackgroundColors: 2);

            case C64VicIIMode.InvalidBitmap1:
                // Same shape as standard bitmap mode, with the addressing bits 9 and 10 zeroed.
                return new(Multicolor: false, BackgroundColors: 1);

            case C64VicIIMode.InvalidBitmap2:
                // Same shape as multicolor bitmap mode.
                return new(Multicolor: true, BackgroundColors: 2);

            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown graphics mode.");
        }
    }
}
