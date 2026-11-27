namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Jeden sprite w warstwie priorytetu: jego piksel i bit MxDP.</summary>
/// <param name="Pixel">Piksel sprite’a na tej pozycji; przezroczysty nie bierze udziału w wyborze.</param>
/// <param name="BehindForeground">Czy sprite jest za pierwszym planem grafiki (MxDP ustawiony).</param>
public readonly record struct C64VicIISpriteLayer(C64VicIISpritePixel Pixel, bool BehindForeground)
{
    /// <summary>Czy sprite zasłania tę pozycję.</summary>
    public bool IsOpaque => Pixel.IsOpaque;
}

/// <summary>Wynik rozstrzygnięcia priorytetu dla jednej pozycji linii.</summary>
/// <param name="Index">Indeks koloru 0–15.</param>
/// <param name="IsBackground">
/// Czy wybrany piksel jest tłem w rozumieniu priorytetu i kolizji. Dla sprite’a jest to flaga jego
/// piksela, dla grafiki — flaga piksela tła.
/// </param>
/// <param name="SpriteIndex">Numer sprite’a 0–7, który wygrał, albo <see langword="null"/> dla grafiki.</param>
public readonly record struct C64VicIIPriorityResult(byte Index, bool IsBackground, int? SpriteIndex);

/// <summary>Zatrzaski kolizji wykrytych w jednej pozycji linii.</summary>
/// <param name="SpriteSprite">Bity MxM sprite’ów uczestniczących w kolizji sprite–sprite.</param>
/// <param name="SpriteData">Bity MxD sprite’ów uczestniczących w kolizji sprite–grafika.</param>
public readonly record struct C64VicIISpriteCollisions(byte SpriteSprite, byte SpriteData);

/// <summary>Rozstrzyga priorytet grafiki i sprite’ów oraz wykrywa kolizje.</summary>
/// <remarks>
/// Reguły pochodzą z artykułu 3.8.2. Hierarchia sprite’ów jest stała: sprite 0 ma najwyższy
/// priorytet, sprite 7 najniższy. Bit MxDP decyduje, czy sprite jest przed pierwszym planem grafiki
/// (skasowany), czy za nim (ustawiony). Gdy sprite jest za pierwszym planem, a piksel pierwszego
/// planu go zasłania, ten piksel „dziedziczy” priorytet sprite’a — artykuł opisuje to jako
/// „baked into the sprite image” i to jest jedyny powód, dla którego piksel pierwszego planu może
/// wygrać z niżej priorytetowanym sprite’em ustawionym przed pierwszym planem.
/// Typ jest czystą funkcją: nie zna cykli, pamięci ani rejestrów, więc fixture może policzyć
/// oczekiwane rozstrzygnięcia ręcznie.
/// </remarks>
public static class C64VicIIPriorityMux
{
    /// <summary>Liczba sprite’ów VIC-II.</summary>
    public const int SpriteCount = 8;

    /// <summary>Rozstrzyga, który element jest widoczny na pozycji, dla której podano warstwy.</summary>
    /// <param name="graphics">Piksel grafiki tła wraz z informacją, czy jest pierwszym planem.</param>
    /// <param name="sprites">
    /// Osiem warstw w kolejności numerów sprite’ów; przezroczyste warstwy są pomijane.
    /// </param>
    /// <returns>Kolor, informację o tle i numer sprite’a, jeśli to sprite wygrał.</returns>
    /// <exception cref="ArgumentException">Liczba warstw nie wynosi osiem.</exception>
    public static C64VicIIPriorityResult Resolve(
        in C64VicIIColor graphics,
        ReadOnlySpan<C64VicIISpriteLayer> sprites)
    {
        if (sprites.Length != SpriteCount)
            throw new ArgumentException($"The sprite layer needs exactly {SpriteCount} entries.", nameof(sprites));

        bool foreground = !graphics.IsBackground;

        // A foreground pixel that overlaps a sprite drawn behind the foreground takes over that
        // sprite's priority. The highest such sprite (lowest number) is the one the pixel joins.
        int inherited = -1;
        if (foreground)
        {
            for (var sprite = 0; sprite < SpriteCount; sprite++)
            {
                if (sprites[sprite].IsOpaque && sprites[sprite].BehindForeground)
                {
                    inherited = sprite;
                    break;
                }
            }
        }

        for (var sprite = 0; sprite < SpriteCount; sprite++)
        {
            ref readonly C64VicIISpriteLayer layer = ref sprites[sprite];
            if (!layer.IsOpaque)
                continue;

            // A sprite behind the foreground loses to a foreground pixel on the same position.
            if (foreground && layer.BehindForeground)
                continue;

            // A foreground pixel that inherited a sprite's priority beats every sprite with a lower
            // priority than that one, so it may also win over sprites drawn in front of the graphics.
            if (inherited >= 0 && sprite > inherited)
                continue;

            return new C64VicIIPriorityResult(layer.Pixel.Color, layer.Pixel.IsBackground, sprite);
        }

        return new C64VicIIPriorityResult(graphics.Index, graphics.IsBackground, SpriteIndex: null);
    }

    /// <summary>Wykrywa kolizje dla jednej pozycji linii.</summary>
    /// <param name="graphics">Piksel grafiki tła wraz z informacją, czy jest pierwszym planem.</param>
    /// <param name="sprites">Osiem warstw w kolejności numerów sprite’ów.</param>
    /// <returns>Maski sprite’ów uczestniczących w kolizji sprite–sprite i sprite–grafika.</returns>
    /// <exception cref="ArgumentException">Liczba warstw nie wynosi osiem.</exception>
    /// <remarks>
    /// Artykuł: kolizję sprite–sprite wykrywa się, gdy dwa lub więcej sprite’ów wystawia
    /// nieprzezroczysty piksel, a kolizję sprite–grafika, gdy co najmniej jeden sprite wystawia
    /// nieprzezroczysty piksel, a sekwencer grafiki wystawia piksel pierwszego planu. W obu
    /// przypadkach ustawiane są bity **wszystkich** sprite’ów biorących udział w kolizji.
    /// Sprawdzenie, czy sekwencer grafiki w ogóle wystawia dane, należy do wołającego: artykuł mówi,
    /// że przy ustawionym pionowym przerzutniku borderu wyjście sekwencera jest wyłączone i kolizji
    /// sprite–grafika wtedy nie ma.
    /// </remarks>
    public static C64VicIISpriteCollisions DetectCollisions(
        in C64VicIIColor graphics,
        ReadOnlySpan<C64VicIISpriteLayer> sprites)
    {
        if (sprites.Length != SpriteCount)
            throw new ArgumentException($"The sprite layer needs exactly {SpriteCount} entries.", nameof(sprites));

        byte opaque = 0;
        for (var sprite = 0; sprite < SpriteCount; sprite++)
        {
            if (sprites[sprite].IsOpaque)
                opaque |= (byte)(1 << sprite);
        }

        if (opaque == 0)
            return default;

        // Sprite-sprite collisions need at least two opaque sprites; every one of them is marked.
        byte spriteSprite = HasTwoOrMoreBits(opaque) ? opaque : (byte)0;

        // Sprite-data collisions need a foreground pixel of the graphics sequencer.
        byte spriteData = graphics.IsBackground ? (byte)0 : opaque;

        return new C64VicIISpriteCollisions(spriteSprite, spriteData);
    }

    private static bool HasTwoOrMoreBits(byte value) => (value & (byte)(value - 1)) != 0;
}
