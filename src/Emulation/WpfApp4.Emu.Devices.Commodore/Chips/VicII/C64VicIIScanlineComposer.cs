namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Co wybrało kolor danego piksela wyjścia wideo.</summary>
/// <remarks>
/// Kolejność wyliczenia jest zarazem kolejnością priorytetu: blanking wyłącza cały sygnał, border ma
/// najwyższy priorytet obrazu (przykrywa grafikę i sprite’y), a dopiero pod nim jest grafika.
/// Typ jest potrzebny krokowi sprite’ów, żeby kolizje i priorytet liczyły się tylko wewnątrz okna.
/// </remarks>
public enum C64VicIIPixelSource
{
    /// <summary>Pionowy blanking: sygnał wideo jest wyłączony.</summary>
    Blanking,

    /// <summary>Border: kolor <c>$D020</c>.</summary>
    Border,

    /// <summary>Piksel tła grafiki albo tło wymuszone przez pionowy przerzutnik borderu.</summary>
    Background,

    /// <summary>Piksel pierwszego planu grafiki.</summary>
    Foreground,

    /// <summary>Piksel sprite’a, który wygrał rozstrzygnięcie priorytetu.</summary>
    Sprite,
}

/// <summary>Piksel wyjścia wideo VIC-II.</summary>
/// <param name="Index">Czterobitowy indeks koloru.</param>
/// <param name="Source">Jednostka, która wybrała ten kolor.</param>
/// <remarks>
/// Flaga tła piksela sprite’a nie jest tu powtarzana: dla sprite’a „tło” oznacza rolę w priorytecie
/// i ma znaczenie tylko przy rozstrzyganiu, które element jest widoczny. Rozstrzygnięty piksel wideo
/// niesie już tylko kolor i źródło.
/// </remarks>
public readonly record struct C64VicIIVideoPixel(byte Index, C64VicIIPixelSource Source)
{
    /// <summary>Czy piksel jest tłem grafiki, czyli czy nie jest pierwszym planem ani sprite’em.</summary>
    /// <remarks>
    /// Blanking nie jest tłem grafiki, a pionowy przerzutnik borderu wymusza tło, żeby w obszarze
    /// borderu nie mogło dojść do kolizji sprite–grafika; to zachowanie artykuł przypisuje wprost
    /// przerzutnikowi pionowemu.
    /// </remarks>
    public bool IsBackground => Source is C64VicIIPixelSource.Blanking or C64VicIIPixelSource.Background;
}

/// <summary>Jeden sprite w linii rastra: jego ustawienia, wiersz danych i stan DMA.</summary>
/// <param name="Attributes">Ustawienia z rejestrów <c>$D000</c>–<c>$D01D</c>.</param>
/// <param name="Row">24-bitowy wiersz danych z <see cref="C64VicIISpriteRenderer.PackRow"/>.</param>
/// <param name="Visible">
/// Czy sprite ma włączone DMA i wyświetlanie, czyli czy jego bity <c>$D015</c> i stan display
/// z cyklu 58 pozwalają mu cokolwiek wystawić.
/// </param>
public readonly record struct C64VicIISpriteLineEntry(
    C64VicIISpriteAttributes Attributes,
    uint Row,
    bool Visible);

/// <summary>Składa pełną linię wyjścia wideo z borderu, blankingu i grafiki tła.</summary>
/// <remarks>
/// Linia ma tyle pikseli, ile pozycji licznika X zużywa jeden cykl, czyli
/// <c>DotsPerCycle * cyclesPerLine</c>. Border nie jest liczony z zakresów, lecz z przerzutników
/// jednostki <see cref="C64VicIIBorderUnit"/>, dzięki czemu działa też przypadek, w którym program
/// nie pozwala porównaniom trafić (hyperscreen) i okno nigdy nie zostaje włączone.
/// Sprite’y są dokładane w tym samym przebiegu, bo tylko tutaj znane są stany obu przerzutników
/// borderu: border ma najwyższy priorytet i musi przykryć sprite’y, a pionowy przerzutnik wyłącza
/// wyjście sekwencera i tym samym uniemożliwia kolizje sprite–grafika.
/// </remarks>
public static class C64VicIIScanlineComposer
{
    /// <summary>Liczba pikseli, które wyjście wideo ma na jedną linię rastra dla danego profilu.</summary>
    /// <param name="profile">Profil rewizji.</param>
    /// <param name="geometry">Geometria licznika X.</param>
    public static int DotsPerRasterLine(C64VicIITimingProfile profile, C64VicIIBorderGeometry geometry) =>
        geometry.DotsPerCycle * profile.CyclesPerLine;

    /// <summary>Wybiera kolor jednego piksela spośród borderu, tła i pierwszego planu.</summary>
    /// <param name="mainBorderSet">Stan głównego przerzutnika borderu.</param>
    /// <param name="verticalBorderSet">Stan pionowego przerzutnika borderu.</param>
    /// <param name="borderColor">Kolor borderu z rejestru <c>$D020</c>.</param>
    /// <param name="background0">Kolor tła 0 z rejestru <c>$D021</c>.</param>
    /// <param name="sequencerPixel">Piksel wyjścia sekwencera dla tego miejsca.</param>
    /// <returns>Piksel wyjścia wideo wraz z jednostką, która wybrała kolor.</returns>
    /// <remarks>
    /// Kolejność jest kolejnością priorytetu: ustawiony przerzutnik główny wybiera border, a jego brak
    /// dopiero dopuszcza wyjście sekwencera. Pionowy przerzutnik wymusza wtedy tło, co jest mechanizmem
    /// przeciw kolizjom sprite–grafika w obszarze borderu. Kombinacja „główny skasowany, pionowy
    /// ustawiony" jest osiągalna na sprzęcie tylko wtedy, gdy program nie pozwoli porównaniu prawej
    /// krawędzi trafić, więc jest osobnym wejściem tej funkcji, a nie osobną ścieżką w pętli linii.
    /// </remarks>
    public static C64VicIIVideoPixel SelectPixel(
        bool mainBorderSet,
        bool verticalBorderSet,
        byte borderColor,
        byte background0,
        in C64VicIIColor sequencerPixel)
    {
        if (mainBorderSet)
            return new C64VicIIVideoPixel(borderColor, C64VicIIPixelSource.Border);

        if (verticalBorderSet)
            return new C64VicIIVideoPixel(background0, C64VicIIPixelSource.Background);

        return new C64VicIIVideoPixel(
            sequencerPixel.Index,
            sequencerPixel.IsBackground ? C64VicIIPixelSource.Background : C64VicIIPixelSource.Foreground);
    }

    /// <summary>Zamienia piksele okna na wartości palety dostarczonej przez aplikację.</summary>
    /// <param name="pixels">Piksele wyjścia wideo.</param>
    /// <param name="palette">Co najmniej 16 wartości, po jednej na indeks koloru; kodowanie wybiera aplikacja.</param>
    /// <param name="blankingValue">Wartość dla pikseli pionowego blankingu, gdzie sygnał wideo jest wyłączony.</param>
    /// <param name="destination">Miejsce na tyle wartości, ile jest pikseli.</param>
    /// <exception cref="ArgumentException">Paleta jest za krótka albo miejsce docelowe za małe.</exception>
    /// <remarks>
    /// VIC wystawia numer koloru, a paleta PAL jest analogowa i nie ma jej w repozytorium, więc
    /// konwersję na wartości RGB wykonuje aplikacja. Blanking nie jest kolorem, dlatego dostaje osobną
    /// wartość, a nie indeks 0.
    /// </remarks>
    public static void Lookup(
        ReadOnlySpan<C64VicIIVideoPixel> pixels,
        ReadOnlySpan<uint> palette,
        uint blankingValue,
        Span<uint> destination)
    {
        if (palette.Length < 16)
            throw new ArgumentException("A VIC-II palette needs at least sixteen entries.", nameof(palette));
        if (destination.Length < pixels.Length)
            throw new ArgumentException("The destination must hold one value per pixel.", nameof(destination));

        for (var pixel = 0; pixel < pixels.Length; pixel++)
        {
            destination[pixel] = pixels[pixel].Source == C64VicIIPixelSource.Blanking
                ? blankingValue
                : palette[pixels[pixel].Index & 0x0F];
        }
    }

    /// <summary>Bit DEN w rejestrze <c>$D011</c>.</summary>
    public const byte DisplayEnableMask = 0x10;

    /// <summary>Bit RSEL w rejestrze <c>$D011</c>, wybierający próg pionowy borderu.</summary>
    public const byte RasterLineSelectMask = 0x08;

    /// <summary>Bit CSEL w rejestrze <c>$D016</c>, wybierający progi poziome borderu.</summary>
    public const byte ColumnSelectMask = 0x08;

    /// <summary>Składa linię bez sprite’ów; przeciążenie ze sprite’ami zwraca dodatkowo kolizje.</summary>
    /// <param name="profile">Profil rewizji.</param>
    /// <param name="border">Jednostka borderu.</param>
    /// <param name="rasterLine">Numer linii rastra.</param>
    /// <param name="denSet">Czy bit DEN jest ustawiony.</param>
    /// <param name="borderColor">Kolor borderu z rejestru <c>$D020</c>.</param>
    /// <param name="mode">Tryb grafiki.</param>
    /// <param name="graphicsLine">Czterdzieści bajtów grafiki.</param>
    /// <param name="colorLine">Czterdzieści nibbli Color RAM.</param>
    /// <param name="matrixLine">Czterdzieści bajtów video matrix.</param>
    /// <param name="background">Rejestry tła.</param>
    /// <param name="xscroll">Przesunięcie grafiki w oknie.</param>
    /// <param name="destination">Miejsce na piksele linii.</param>
    public static void Compose(
        C64VicIITimingProfile profile,
        C64VicIIBorderUnit border,
        int rasterLine,
        bool denSet,
        byte borderColor,
        C64VicIIMode mode,
        ReadOnlySpan<byte> graphicsLine,
        ReadOnlySpan<byte> colorLine,
        ReadOnlySpan<byte> matrixLine,
        in C64VicIIBackground background,
        int xscroll,
        Span<C64VicIIVideoPixel> destination) =>
        Compose(
            profile,
            border,
            rasterLine,
            denSet,
            borderColor,
            mode,
            graphicsLine,
            colorLine,
            matrixLine,
            background,
            xscroll,
            destination,
            ReadOnlySpan<C64VicIISpriteLineEntry>.Empty,
            out _);

    /// <summary>Składa linię wyjścia wideo razem ze sprite’ami i zwraca kolizje tej linii.</summary>
    /// <param name="profile">Profil rewizji.</param>
    /// <param name="border">Jednostka borderu.</param>
    /// <param name="rasterLine">Numer linii rastra.</param>
    /// <param name="denSet">Czy bit DEN jest ustawiony.</param>
    /// <param name="borderColor">Kolor borderu z rejestru <c>$D020</c>.</param>
    /// <param name="mode">Tryb grafiki.</param>
    /// <param name="graphicsLine">Czterdzieści bajtów grafiki.</param>
    /// <param name="colorLine">Czterdzieści nibbli Color RAM.</param>
    /// <param name="matrixLine">Czterdzieści bajtów video matrix.</param>
    /// <param name="background">Rejestry tła.</param>
    /// <param name="xscroll">Przesunięcie grafiki w oknie.</param>
    /// <param name="destination">Miejsce na piksele linii.</param>
    /// <param name="sprites">
    /// Osiem wpisów w kolejności numerów sprite’ów; krótsza lub pusta sekwencja oznacza brak sprite’ów.
    /// </param>
    /// <param name="collisions">Suma masek kolizji wykrytych w tej linii.</param>
    /// <exception cref="ArgumentException">Wejście grafiki albo miejsce docelowe jest za małe.</exception>
    /// <remarks>
    /// Sprite’y są nakładane **po** rozstrzygnięciu borderu, bo border ma najwyższy priorytet
    /// i przykrywa je. Kolizje liczone są tylko tam, gdzie sprite rzeczywiście wystawia piksel, więc
    /// nie zależą od obramowania; artykuł mówi jednak, że kolizje mogą zachodzić również poza
    /// widocznym obszarem, dlatego liczenie obejmuje całą linię, a nie tylko okno obrazu.
    /// </remarks>
    public static void Compose(
        C64VicIITimingProfile profile,
        C64VicIIBorderUnit border,
        int rasterLine,
        bool denSet,
        byte borderColor,
        C64VicIIMode mode,
        ReadOnlySpan<byte> graphicsLine,
        ReadOnlySpan<byte> colorLine,
        ReadOnlySpan<byte> matrixLine,
        in C64VicIIBackground background,
        int xscroll,
        Span<C64VicIIVideoPixel> destination,
        ReadOnlySpan<C64VicIISpriteLineEntry> sprites,
        out C64VicIISpriteCollisions collisions)
    {
        collisions = default;
        C64VicIIBorderGeometry geometry = border.Geometry;
        int dotsPerLine = DotsPerRasterLine(profile, geometry);
        if (destination.Length < dotsPerLine)
            throw new ArgumentException($"A raster line needs {dotsPerLine} pixel slots.", nameof(destination));
        if (!sprites.IsEmpty && sprites.Length != C64VicIIPriorityMux.SpriteCount)
            throw new ArgumentException($"The sprite layer needs exactly {C64VicIIPriorityMux.SpriteCount} entries.", nameof(sprites));

        if (geometry.IsVerticallyBlanked(rasterLine))
        {
            destination[..dotsPerLine].Fill(new C64VicIIVideoPixel(0, C64VicIIPixelSource.Blanking));
            return;
        }

        // The sequencer output does not move when CSEL changes: CSEL only moves the border thresholds
        // inward, which is exactly the 7 and 9 pixels the article names. The graphics are therefore
        // laid out at the fixed sequencer span, independent of CSEL.
        int spanStart = geometry.ForwardDistance(geometry.LineStartDot, C64VicIIBorderGeometry.SequencerLeftDot);
        int spanWidth = C64VicIIBorderGeometry.SequencerWidth;
        Span<C64VicIIColor> sequencerPixels = stackalloc C64VicIIColor[spanWidth];
        C64VicIIPixelGenerator.RenderLine(mode, graphicsLine, colorLine, matrixLine, background, sequencerPixels);
        C64VicIIPixelGenerator.ApplyXScroll(
            sequencerPixels,
            xscroll,
            new C64VicIIColor(background.Background0, IsBackground: true));

        Span<int> spriteStarts = stackalloc int[C64VicIIPriorityMux.SpriteCount];
        for (var sprite = 0; sprite < C64VicIIPriorityMux.SpriteCount; sprite++)
        {
            spriteStarts[sprite] = sprites.IsEmpty
                ? int.MinValue
                : geometry.ForwardDistance(geometry.LineStartDot, sprites[sprite].Attributes.XCoordinate);
        }

        // Border flip-flops react only on the dots where a comparison can fire (left, right and the cycle-63
        // vertical comparison). CSEL does not change while one line is composed, so those dots are fixed here
        // and the per-dot dot-counter arithmetic and comparisons run only at them instead of on all 504 dots.
        bool csel = border.ColumnSelect;
        int leftIndex = geometry.ForwardDistance(geometry.LineStartDot, C64VicIIBorderGeometry.LeftComparisonDot(csel));
        int rightIndex = geometry.ForwardDistance(geometry.LineStartDot, C64VicIIBorderGeometry.RightComparisonDot(csel));
        int verticalIndex = geometry.ForwardDistance(geometry.LineStartDot, geometry.DotAtCycle(profile.CyclesPerLine));

        Span<C64VicIISpriteLayer> layers = stackalloc C64VicIISpriteLayer[C64VicIIPriorityMux.SpriteCount];
        for (var index = 0; index < dotsPerLine; index++)
        {
            // Only the comparison dots can change the flip-flops. CSEL is latched per frame (BeginFrame), so the
            // thresholds are fixed for the whole line; RSEL and DEN are read inside OnDot at the comparison itself.
            if (index == leftIndex || index == rightIndex || index == verticalIndex)
                border.OnDot(rasterLine, geometry.Wrap(geometry.LineStartDot + index), denSet);

            int spanIndex = index - spanStart;
            bool insideSpan = spanIndex >= 0 && spanIndex < spanWidth;
            C64VicIIColor sequencerPixel = insideSpan
                ? sequencerPixels[spanIndex]
                : new C64VicIIColor(background.Background0, IsBackground: true);

            C64VicIIVideoPixel pixel = SelectPixel(
                border.MainBorderSet,
                border.VerticalBorderSet,
                borderColor,
                background.Background0,
                sequencerPixel);

            // Sprites only reach the line where the border is off, and a set vertical flip-flop turns
            // the sequencer output into background, which is what suppresses sprite-graphics
            // collisions in the upper/lower border.
            if (!sprites.IsEmpty && !border.MainBorderSet)
            {
                for (var sprite = 0; sprite < C64VicIIPriorityMux.SpriteCount; sprite++)
                {
                    C64VicIISpriteLineEntry entry = sprites[sprite];
                    C64VicIISpritePixel spritePixel = entry.Visible
                        ? C64VicIISpriteRenderer.PixelAt(entry.Attributes, entry.Row, index - spriteStarts[sprite])
                        : C64VicIISpritePixel.TransparentPixel;
                    layers[sprite] = new C64VicIISpriteLayer(spritePixel, entry.Attributes.BehindForeground);
                }

                C64VicIIColor graphics = border.VerticalBorderSet
                    ? new C64VicIIColor(background.Background0, IsBackground: true)
                    : sequencerPixel;

                C64VicIIPriorityResult result = C64VicIIPriorityMux.Resolve(graphics, layers);
                if (result.SpriteIndex is { } winner)
                    pixel = new C64VicIIVideoPixel(result.Index, C64VicIIPixelSource.Sprite);

                C64VicIISpriteCollisions hit = C64VicIIPriorityMux.DetectCollisions(graphics, layers);
                collisions = new C64VicIISpriteCollisions(
                    (byte)(collisions.SpriteSprite | hit.SpriteSprite),
                    (byte)(collisions.SpriteData | hit.SpriteData));
            }

            destination[index] = pixel;
        }
    }
}
