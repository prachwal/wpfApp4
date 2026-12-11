namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Piksel wiersza sprite’a: przezroczysty albo kolor z informacją o priorytecie.</summary>
/// <param name="Transparent">Czy piksel jest przezroczysty, czyli nie zasłania niczego.</param>
/// <param name="Color">Indeks koloru 0–15; nieistotny, gdy piksel jest przezroczysty.</param>
/// <param name="IsBackground">
/// Czy kolor jest tłem w rozumieniu priorytetu i kolizji. Artykuł 3.8.2: przy MCM=1 kombinacje
/// „00” i „01” są tłem, „10” i „11” pierwszym planem. Kombinacja „00” jest jednak **przezroczysta**,
/// więc tłem w tym znaczeniu jest tylko „01”.
/// </param>
public readonly record struct C64VicIISpritePixel(bool Transparent, byte Color, bool IsBackground)
{
    /// <summary>Piksel przezroczysty, który nie bierze udziału w priorytecie ani w kolizjach.</summary>
    public static C64VicIISpritePixel TransparentPixel { get; } = new(true, 0, false);

    /// <summary>Czy sprite zasłania to miejsce, czyli czy jego piksel nie jest przezroczysty.</summary>
    public bool IsOpaque => !Transparent;
}

/// <summary>Stan jednego sprite’a potrzebny do wyliczenia jego pikseli.</summary>
/// <param name="XCoordinate">Dziewięciobitowa współrzędna X z rejestrów <c>$D000</c>–<c>$D00F</c> i <c>$D010</c>.</param>
/// <param name="Color">Kolor z rejestrów <c>$D027</c>–<c>$D02E</c>.</param>
/// <param name="MulticolorColor0">Kolor z rejestru <c>$D025</c>, para „01”.</param>
/// <param name="MulticolorColor1">Kolor z rejestru <c>$D026</c>, para „11”.</param>
/// <param name="Multicolor">Stan bitu MxMC z rejestru <c>$D01C</c>.</param>
/// <param name="XExpanded">Stan bitu MxXE z rejestru <c>$D01D</c>.</param>
/// <param name="BehindForeground">
/// Stan bitu MxDP z rejestru <c>$D01B</c>. Ustawiony oznacza, że sprite jest za pierwszym planem
/// grafiki, skasowany — przed nim.
/// </param>
public readonly record struct C64VicIISpriteAttributes(
    int XCoordinate,
    byte Color,
    byte MulticolorColor0,
    byte MulticolorColor1,
    bool Multicolor,
    bool XExpanded,
    bool BehindForeground);

/// <summary>Wylicza piksele sprite’ów z bajtów pobranych w s-accessach.</summary>
/// <remarks>
/// Sprite jest 24 piksele szeroki i 21 wierszy wysoki; trzy bajty tworzą jeden wiersz, a bity są
/// wypychane z rejestru przesuwającego, więc najstarszy bit jest pikselem najbardziej z lewej
/// (artykuł 3.8.1, reguła 5 i 6). Rozciąganie X powoduje, że rejestr przesuwa się co drugi piksel,
/// a tryb multicolor łączy dwa sąsiednie bity w jeden podwójnie szeroki piksel; kombinacja obu
/// daje piksel czterokrotnie szerszy, co artykuł wymienia wprost w opisie rozciągania.
/// Typ nie zna pamięci ani cykli: dostaje gotowy wiersz i numer piksela, dzięki czemu fixture może
/// policzyć wartości oczekiwane ręcznie.
/// </remarks>
public static class C64VicIISpriteRenderer
{
    /// <summary>Szerokość sprite’a w pikselach, czyli liczba bitów jednego wiersza.</summary>
    public const int WidthDots = 24;

    /// <summary>Wysokość sprite’a w wierszach rastra.</summary>
    public const int HeightLines = 21;

    /// <summary>Liczba bajtów jednego wiersza sprite’a.</summary>
    public const int BytesPerRow = 3;

    /// <summary>Największa szerokość sprite’a w pikselach, czyli przy rozciągnięciu X.</summary>
    public const int MaxWidthDots = WidthDots * 2;

    /// <summary>Liczba pikseli multicolor w jednym wierszu, każdy podwójnie szeroki.</summary>
    public const int MulticolorPixelsPerRow = WidthDots / 2;

    /// <summary>Składa 24-bitowy wiersz sprite’a z trzech bajtów s-accessu.</summary>
    /// <param name="first">Bajt z pierwszego s-accessu, bity 23–16.</param>
    /// <param name="second">Bajt z drugiego s-accessu, bity 15–8.</param>
    /// <param name="third">Bajt z trzeciego s-accessu, bity 7–0.</param>
    /// <returns>Wiersz z najstarszym bitem jako pikselem najbardziej z lewej.</returns>
    /// <remarks>
    /// Artykuł, reguła 5: dane pierwszego s-accessu trafiają do górnych ośmiu bitów rejestru
    /// przesuwającego, drugiego do środkowych, trzeciego do dolnych.
    /// </remarks>
    public static uint PackRow(byte first, byte second, byte third) =>
        ((uint)first << 16) | ((uint)second << 8) | third;

    /// <summary>Szerokość sprite’a w pikselach dla jego ustawień.</summary>
    /// <param name="attributes">Ustawienia sprite’a.</param>
    /// <returns>24 piksele, a 48 przy ustawionym rozciąganiu X.</returns>
    public static int WidthOf(in C64VicIISpriteAttributes attributes) =>
        attributes.XExpanded ? MaxWidthDots : WidthDots;

    /// <summary>Wylicza piksel sprite’a na wskazanej pozycji wzdłuż linii.</summary>
    /// <param name="attributes">Ustawienia sprite’a.</param>
    /// <param name="row">24-bitowy wiersz z <see cref="PackRow"/>.</param>
    /// <param name="dot">Pozycja piksela od lewej krawędzi sprite’a, liczona od zera.</param>
    /// <returns>Piksel przezroczysty albo kolor wraz z informacją o priorytecie.</returns>
    /// <remarks>
    /// Gdy pozycja wypada poza szerokość sprite’a, rejestr przesuwający jest już pusty i sprite nie
    /// zasłania niczego — artykuł opisuje to jako „after 24 displayed pixels, the shift register has
    /// run empty”. Na 6569 dodatkowo ostatnie osiem współrzędnych X nie jest osiąganych, więc sprite
    /// o takiej pozycji nie jest nigdy widoczny; ten przypadek obsługuje warstwa umieszczająca sprite
    /// w linii, bo zależy od geometrii rastra, a nie od samego sprite’a.
    /// </remarks>
    public static C64VicIISpritePixel PixelAt(
        in C64VicIISpriteAttributes attributes,
        uint row,
        int dot)
    {
        if (dot < 0 || dot >= WidthOf(attributes))
            return C64VicIISpritePixel.TransparentPixel;

        // X expansion shifts the register every second pixel, so two consecutive dots read the same
        // bit (or the same pair in multicolor mode).
        int shift = attributes.XExpanded ? dot >> 1 : dot;

        if (!attributes.Multicolor)
        {
            bool set = (row & (1u << (WidthDots - 1 - shift))) != 0;
            return set
                ? new C64VicIISpritePixel(Transparent: false, attributes.Color, IsBackground: false)
                : C64VicIISpritePixel.TransparentPixel;
        }

        int pair = (int)((row >> (WidthDots - 2 - (2 * (shift >> 1)))) & 0x03);
        return pair switch
        {
            // "00" is transparent, "01" is a background colour but still opaque; only "10" and "11"
            // are foreground, which is the split article 3.8.2 uses for priority and collisions.
            0 => C64VicIISpritePixel.TransparentPixel,
            1 => new C64VicIISpritePixel(Transparent: false, attributes.MulticolorColor0, IsBackground: true),
            2 => new C64VicIISpritePixel(Transparent: false, attributes.Color, IsBackground: false),
            _ => new C64VicIISpritePixel(Transparent: false, attributes.MulticolorColor1, IsBackground: false),
        };
    }
}
