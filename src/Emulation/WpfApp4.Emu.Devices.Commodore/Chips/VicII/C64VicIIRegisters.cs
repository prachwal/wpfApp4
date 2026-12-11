using System.Diagnostics.CodeAnalysis;
using WpfApp4.Emu.Chips.C64.Contracts;

namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Źródła flag w rejestrze statusu przerwań <c>$D019</c>.</summary>
[Flags]
[SuppressMessage("Naming", "CA1711", Justification = "Nazwa zgodna z nazwą rejestru statusu przerwań VIC-II; zmiana zerwałaby czytelność API.")]
public enum C64VicIIIrqFlags : byte
{
    /// <summary>Brak flagi.</summary>
    None = 0,

    /// <summary>Zgodność rastra ustawiła bit 0.</summary>
    Raster = 0x01,

    /// <summary>Kolizja sprite–dane ustawiła bit 1.</summary>
    SpriteDataCollision = 0x02,

    /// <summary>Kolizja sprite–sprite ustawiła bit 2.</summary>
    SpriteSpriteCollision = 0x04,

    /// <summary>Lightpen ustawił bit 3.</summary>
    LightPen = 0x08
}

/// <summary>Zapis zarejestrowany w oknie rejestrów VIC wraz z pozycją w rastrze.</summary>
/// <param name="RasterLine">Linia rastra, w której zapis dotarł do VIC.</param>
/// <param name="RasterCycle">Cykl w linii, w którym zapis dotarł do VIC.</param>
/// <param name="Offset">Offset rejestru w oknie <c>$D000</c>–<c>$D03F</c>.</param>
/// <param name="Value">Bajt zapisany przez CPU.</param>
public readonly record struct C64VicIIRegisterWrite(int RasterLine, int RasterCycle, ushort Offset, byte Value);

/// <summary>Zapis oczekujący w kolejce widoczności rejestru VIC.</summary>
/// <param name="Offset">Offset rejestru w oknie <c>0</c>–<c>$3F</c>.</param>
/// <param name="Value">Bajt wystawiony przez CPU.</param>
/// <param name="Mask">Zmienione bity objęte tym wpisem; pozostałe bity rejestru pozostają bez zmian.</param>
/// <param name="CyclesRemaining">Liczba cykli, po których wpis obowiązuje; 0 oznacza bieżący cykl.</param>
/// <param name="VisibleAt">Pozycja w cyklu, od której wpis obowiązuje, gdy licznik spadnie do zera.</param>
/// <remarks>
/// Typ jest publiczny, aby stan kolejki mógł wejść do snapshotu bez kopiowania
/// logiki rejestru. Sam zapis nie zmienia stanu, dopóki licznik i pozycja na to nie pozwolą.
/// </remarks>
public readonly record struct C64VicIIPendingWrite(
    ushort Offset,
    byte Value,
    byte Mask,
    int CyclesRemaining,
    C64CyclePosition VisibleAt);

/// <summary>Rejestr rejestrów VIC-II widoczny dla CPU w oknie <c>$D000</c>–<c>$D3FF</c>.</summary>
/// <remarks>
/// Klasa modeluje wyłącznie dekodowanie rejestrów, maski odczytu i semantykę read-clear.
/// Nie zawiera logiki rastra, DMA ani pikseli — te pozostają w schedulerze i rendererze.
/// Typ jest urządzeniem memory-mapped: deklaruje okno <see cref="C64IoWindows.Vic"/> i priorytet,
/// a argumenty <see cref="Read"/>/<see cref="Write"/> to znormalizowane offsety okna
/// <c>0</c>–<c>$3F</c>, ponieważ mirrory adresów usuwa wspólny mechanizm mapy pamięci.
/// Nieobsługiwane offsety <c>$2F</c>–<c>$3F</c> zwracają ostatnią wartość zapisaną w oknie,
/// a nie wymyśloną stałą.
/// </remarks>
public sealed class C64VicIIRegisters : IMemoryMappedDevice
{
    /// <summary>Nazwa urządzenia używana w diagnostyce mapy pamięci.</summary>
    public const string DeviceName = "VIC-II";

    /// <inheritdoc />
    public string Name => DeviceName;

    /// <inheritdoc />
    public AddressRange Range => C64IoWindows.Vic;

    /// <inheritdoc />
    public int Priority => C64IoWindows.DevicePriority;

    /// <inheritdoc />
    public bool CanRead => true;

    /// <inheritdoc />
    public bool CanWrite => true;

    /// <summary>Liczba adresów w oknie rejestrów VIC.</summary>
    public const int WindowSize = 0x40;

    /// <summary>Offset rejestru kontrolnego <c>$D011</c>.</summary>
    public const int DisplayControlOffset = 0x11;

    /// <summary>Offset rejestru porównania rastra <c>$D012</c>.</summary>
    public const int RasterOffset = 0x12;

    /// <summary>Offset rejestru pozycji X lightpena <c>$D013</c>.</summary>
    public const int LightPenXOffset = 0x13;

    /// <summary>Offset rejestru pozycji Y lightpena <c>$D014</c>.</summary>
    public const int LightPenYOffset = 0x14;
    private const int SpriteEnableOffset = 0x15;
    private const int Control2Offset = 0x16;
    private const int SpriteYExpansionOffset = 0x17;
    private const int MemoryPointersOffset = 0x18;
    private const int IrqStatusOffset = 0x19;
    private const int IrqMaskOffset = 0x1A;
    private const int SpritePriorityOffset = 0x1B;
    private const int SpriteMulticolorOffset = 0x1C;
    private const int SpriteXExpansionOffset = 0x1D;
    private const int SpriteSpriteCollisionOffset = 0x1E;
    private const int SpriteDataCollisionOffset = 0x1F;
    private const int SpriteXMsbOffset = 0x10;
    private const int BorderColorOffset = 0x20;
    private const int BackgroundColor0Offset = 0x21;
    private const int BackgroundColor1Offset = 0x22;
    private const int BackgroundColor2Offset = 0x23;
    private const int BackgroundColor3Offset = 0x24;
    private const int SpriteMulticolorColor0Offset = 0x25;
    private const int SpriteMulticolorColor1Offset = 0x26;
    private const int SpriteColorFirstOffset = 0x27;

    private readonly byte[] _registers = new byte[WindowSize];
    private readonly List<C64VicIIPendingWrite> _pending = [];
    private readonly Func<ushort, IReadOnlyList<C64VicIIWriteRule>> _ruleResolver;
    private byte _lastValueOnWindow;

    /// <summary>Tworzy rejestr z opcjonalnym resolverem reguł widoczności.</summary>
    /// <param name="ruleResolver">
    /// Resolver reguł widoczności; <see langword="null"/> używa potwierdzonej tabeli
    /// profilu przez <see cref="C64VicIIWriteVisibility.RulesFor"/>. Wstrzyknięcie służy testom
    /// mechanizmu, które muszą podać jawnie skonstruowane reguły.
    /// </param>
    public C64VicIIRegisters(Func<ushort, IReadOnlyList<C64VicIIWriteRule>>? ruleResolver = null) =>
        _ruleResolver = ruleResolver ?? C64VicIIWriteVisibility.RulesFor;

    /// <summary>Bieżąca linia rastra, ustawiana przez scheduler; potrzebna do odczytu <c>$D011</c> i <c>$D012</c>.</summary>
    public int RasterLine { get; set; }

    /// <summary>Bieżąca pozycja w cyklu, ustawiana przez scheduler.</summary>
    /// <remarks>
    /// Wartość <see langword="null"/> oznacza brak kontekstu cyklu: zapis obowiązuje od razu.
    /// Taki tryb zachowuje zachowanie sprzed kolejki dla skryptów i testów, które nie
    /// modelują pozycji w cyklu.
    /// </remarks>
    public C64CyclePosition? Position { get; set; }

    /// <summary>Liczba cykli w linii, potrzebna regułom odroczonym do następnej linii.</summary>
    public int CyclesPerLine { get; set; } = 63;

    /// <summary>Zapisy oczekujące na osiągnięcie swojej pozycji widoczności.</summary>
    public IReadOnlyList<C64VicIIPendingWrite> PendingWrites => _pending;

    /// <summary>Ostatnia wartość zapisana w oknie rejestrów; źródło odczytu nieobsługiwanych offsetów.</summary>
    public byte LastValueOnWindow => _lastValueOnWindow;

    /// <summary>Liczba zapisów przyjętych przez rejestr.</summary>
    public int WriteCount { get; private set; }

    /// <summary>Wartość rejestru kontrolnego <c>$D011</c>.</summary>
    public byte DisplayControl => RegisterValue(DisplayControlOffset);

    /// <summary>Wartość porównania rastra zapisana do <c>$D012</c>.</summary>
    public byte RasterCompare => RegisterValue(RasterOffset);

    /// <summary>Pełna dziewięciobitowa wartość porównania rastra dla przerwania rastrowego.</summary>
    /// <remarks>
    /// Artykuł 3.12: linię przerwania wyznacza zapis do <c>$D012</c> **oraz bit 7** <c>$D011</c>,
    /// a VIC przechowuje ją wewnętrznie dla porównania z licznikiem rastra. Bit 7 <c>$D011</c> jest
    /// przy odczycie zastępowany bieżącym bitem 8 licznika, więc do porównania trzeba użyć wartości
    /// **zapisanej**, a nie tej, którą widzi procesor. Składanie obu rejestrów w jedno miejsce
    /// pilnuje, że porównanie nie pominie linii powyżej 255.
    /// </remarks>
    public int RasterCompareLine =>
        RegisterValue(RasterOffset) | ((RegisterValue(DisplayControlOffset) & 0x80) << 1);

    /// <summary>Wartość rejestru kontrolnego <c>$D016</c>.</summary>
    public byte Control2 => RegisterValue(Control2Offset);

    /// <summary>Wartość wskaźników pamięci <c>$D018</c>.</summary>
    public byte MemoryPointers => RegisterValue(MemoryPointersOffset);

    /// <summary>Maska zezwoleń przerwań <c>$D01A</c>.</summary>
    public byte IrqMask => (byte)(RegisterValue(IrqMaskOffset) & 0x0F);

    /// <summary>Zatrzask kolizji sprite–sprite <c>$D01E</c>.</summary>
    public byte SpriteSpriteCollision => RegisterValue(SpriteSpriteCollisionOffset);

    /// <summary>Zatrzask kolizji sprite–dane <c>$D01F</c>.</summary>
    public byte SpriteDataCollision => RegisterValue(SpriteDataCollisionOffset);

    /// <summary>Maska włączonych sprite’ów <c>$D015</c>.</summary>
    public byte SpriteEnable => RegisterValue(SpriteEnableOffset);

    /// <summary>Maska rozciągania pionowego sprite’ów <c>$D017</c>.</summary>
    public byte SpriteYExpansion => RegisterValue(SpriteYExpansionOffset);

    /// <summary>Maska priorytetu sprite’ów <c>$D01B</c>.</summary>
    public byte SpritePriority => RegisterValue(SpritePriorityOffset);

    /// <summary>Maska multicolor sprite’ów <c>$D01C</c>.</summary>
    public byte SpriteMulticolor => RegisterValue(SpriteMulticolorOffset);

    /// <summary>Maska rozciągania poziomego sprite’ów <c>$D01D</c>.</summary>
    public byte SpriteXExpansion => RegisterValue(SpriteXExpansionOffset);

    /// <summary>Starsze bity współrzędnych X sprite’ów, rejestr <c>$D010</c>.</summary>
    public byte SpriteXMsb => RegisterValue(SpriteXMsbOffset);

    /// <summary>Kolor borderu, rejestr <c>$D020</c>.</summary>
    public byte BorderColor => (byte)(RegisterValue(BorderColorOffset) & 0x0F);

    /// <summary>Rejestry tła <c>$D021</c>–<c>$D024</c> jako typ używany przez renderer.</summary>
    public C64VicIIBackground Background => new(
        BackgroundColor0,
        BackgroundColor1,
        BackgroundColor2,
        BackgroundColor3);

    /// <summary>Kolor tła 0, rejestr <c>$D021</c>.</summary>
    public byte BackgroundColor0 => (byte)(RegisterValue(BackgroundColor0Offset) & 0x0F);

    /// <summary>Kolor tła 1, rejestr <c>$D022</c>.</summary>
    public byte BackgroundColor1 => (byte)(RegisterValue(BackgroundColor1Offset) & 0x0F);

    /// <summary>Kolor tła 2, rejestr <c>$D023</c>.</summary>
    public byte BackgroundColor2 => (byte)(RegisterValue(BackgroundColor2Offset) & 0x0F);

    /// <summary>Kolor tła 3, rejestr <c>$D024</c>, używany tylko przez tryb ECM.</summary>
    public byte BackgroundColor3 => (byte)(RegisterValue(BackgroundColor3Offset) & 0x0F);

    /// <summary>Kolor multicolor 0 dla sprite’ów, rejestr <c>$D025</c>.</summary>
    public byte SpriteMulticolorColor0 => (byte)(RegisterValue(SpriteMulticolorColor0Offset) & 0x0F);

    /// <summary>Kolor multicolor 1 dla sprite’ów, rejestr <c>$D026</c>.</summary>
    public byte SpriteMulticolorColor1 => (byte)(RegisterValue(SpriteMulticolorColor1Offset) & 0x0F);

    /// <summary>Kolor wskazanego sprite’a, rejestry <c>$D027</c>–<c>$D02E</c>.</summary>
    /// <param name="sprite">Indeks sprite’a 0–7.</param>
    /// <exception cref="ArgumentOutOfRangeException">Indeks jest spoza zakresu 0–7.</exception>
    public byte SpriteColor(int sprite) => sprite is >= 0 and <= 7
        ? (byte)(RegisterValue(SpriteColorOffset(sprite)) & 0x0F)
        : throw new ArgumentOutOfRangeException(nameof(sprite), sprite, "Sprite index must be between 0 and 7.");

    /// <summary>Dolny bajt współrzędnej X wskazanego sprite’a, rejestry <c>$D000</c>–<c>$D00E</c>.</summary>
    /// <param name="sprite">Indeks sprite’a 0–7.</param>
    /// <exception cref="ArgumentOutOfRangeException">Indeks jest spoza zakresu 0–7.</exception>
    public byte SpriteXLow(int sprite) => sprite is >= 0 and <= 7
        ? RegisterValue(SpriteXLowOffset(sprite))
        : throw new ArgumentOutOfRangeException(nameof(sprite), sprite, "Sprite index must be between 0 and 7.");

    /// <summary>Pełna dziewięciobitowa współrzędna X wskazanego sprite’a.</summary>
    /// <param name="sprite">Indeks sprite’a 0–7.</param>
    /// <returns>Wartość 0–511, z bitem 8 z rejestru <c>$D010</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Indeks jest spoza zakresu 0–7.</exception>
    public int SpriteXCoordinate(int sprite)
    {
        if (sprite is < 0 or > 7)
            throw new ArgumentOutOfRangeException(nameof(sprite), sprite, "Sprite index must be between 0 and 7.");

        int high = (SpriteXMsb >> sprite) & 0x01;
        return (high << 8) | SpriteXLow(sprite);
    }

    /// <summary>Czy linia IRQ VIC jest opuszczona, czyli czy zatrzask i maska wskazują przerwanie.</summary>
    /// <remarks>
    /// Artykuł: „If at least one latch bit and the corresponding bit in the enable register is set,
    /// the VIC holds the IRQ line low.” Bit 7 odczytu <c>$D019</c> jest odwrotnością tego stanu,
    /// co pozwala programowi sprawdzić oczekujące przerwanie bez kasowania zatrzasku.
    /// </remarks>
    public bool IrqAsserted => (byte)(_registers[IrqStatusOffset] & IrqMask) != 0;

    /// <summary>Współrzędna Y wskazanego sprite’a, rejestry <c>$D001</c>–<c>$D00F</c> (nieparzyste).</summary>
    /// <param name="sprite">Indeks sprite’a 0–7.</param>
    /// <returns>Wartość rejestru Y, porównywana z dolnymi ośmioma bitami rastra.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Indeks jest spoza zakresu 0–7.</exception>
    public byte SpriteY(int sprite) => sprite is >= 0 and <= 7
        ? RegisterValue(SpriteYOffset(sprite))
        : throw new ArgumentOutOfRangeException(nameof(sprite), sprite, "Sprite index must be between 0 and 7.");

    /// <summary>Offset rejestru Y wskazanego sprite’a.</summary>
    private static int SpriteYOffset(int sprite) => 0x01 + (sprite << 1);

    /// <summary>Offset dolnego bajtu współrzędnej X wskazanego sprite’a.</summary>
    private static int SpriteXLowOffset(int sprite) => sprite << 1;

    /// <summary>Offset koloru wskazanego sprite’a.</summary>
    private static int SpriteColorOffset(int sprite) => SpriteColorFirstOffset + sprite;

    /// <summary>Odczytuje stan rejestru po zastosowaniu zapisów osiągniętych do bieżącej pozycji.</summary>
    private byte RegisterValue(int offset)
    {
        ApplyThrough(Position);
        return _registers[offset];
    }

    /// <summary>Odczytuje rejestr VIC albo ostatnią wartość okna dla offsetu nieobsługiwanego.</summary>
    /// <param name="offset">Offset okna <c>0</c>–<c>$3F</c>.</param>
    /// <returns>Bajt widoczny dla CPU, z maskami dla bitów nieużywanych.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Offset jest spoza okna rejestrów.</exception>
    [SuppressMessage("Naming", "CA1725", Justification = "Nazwa parametru zgodna z opisem offsetu okna rejestrów VIC-II; zmiana zerwałaby czytelność API.")]
    public byte Read(ushort offset)
    {
        if (offset >= WindowSize)
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "VIC register offset must be below $40.");

        ApplyThrough(Position);

        return offset switch
        {
            DisplayControlOffset => (byte)((_registers[offset] & 0x7F) | ((RasterLine & 0x100) != 0 ? 0x80 : 0x00)),
            RasterOffset => (byte)(RasterLine & 0xFF),            Control2Offset => (byte)((_registers[offset] & 0x1F) | 0xE0),
            MemoryPointersOffset => (byte)((_registers[offset] & 0x7E) | 0x01),
            IrqStatusOffset => ReadIrqStatus(),
            IrqMaskOffset => (byte)((_registers[offset] & 0x0F) | 0xF0),
            SpriteSpriteCollisionOffset => ReadAndClear(SpriteSpriteCollisionOffset, 0x00),
            SpriteDataCollisionOffset => ReadAndClear(SpriteDataCollisionOffset, 0x00),
            >= 0x20 and <= 0x2E => (byte)(_registers[offset] & 0x0F),
            >= 0x2F => _lastValueOnWindow,
            _ => _registers[offset]
        };
    }

    /// <summary>Zapisuje rejestr VIC.</summary>
    /// <param name="offset">Offset okna <c>0</c>–<c>$3F</c>.</param>
    /// <param name="value">Bajt wystawiony przez CPU.</param>
    /// <remarks>
    /// Gdy <see cref="Position"/> ma wartość, zapis trafia do kolejki widoczności:
    /// każdy zmieniony bit dostaje wpis z momentem widoczności z reguły, a osobne wpisy
    /// powstają dla zbocza narastającego i opadającego. Bez kontekstu cyklu zapis
    /// obowiązuje od razu. Ostatnia wartość okna aktualizuje się zawsze, bo jest
    /// artefaktem magistrali, a nie rejestrem.
    /// Zapis do <c>$D019</c> jest wyjątkiem: to zatrzask kasowany przez „1”, a nie rejestr
    /// sekwencera, więc obowiązuje od razu i nie przechodzi kolejki widoczności.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">Offset jest spoza okna rejestrów.</exception>
    [SuppressMessage("Naming", "CA1725", Justification = "Nazwa parametru zgodna z opisem offsetu okna rejestrów VIC-II; zmiana zerwałaby czytelność API.")]
    public void Write(ushort offset, byte value)
    {
        if (offset >= WindowSize)
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "VIC register offset must be below $40.");

        _lastValueOnWindow = value;
        WriteCount++;

        if (offset == IrqStatusOffset)
        {
            // Article: "To clear it, the processor has to write a \"1\" there \"by hand\"."
            // Bits 4-7 are not part of the latch, so only the low nibble can be cleared this way.
            _registers[IrqStatusOffset] &= (byte)~value;
            return;
        }

        if (Position is null)
        {
            ApplyImmediately(offset, value);
            return;
        }

        EnqueueWrite(offset, value);
    }

    /// <summary>Zmniejsza licznik oczekiwania każdego wpisu o jeden cykl.</summary>
    /// <remarks>Scheduler wywołuje tę metodę raz na cykl, po jego zakończeniu.</remarks>
    public void AdvanceCycle()
    {
        for (int index = 0; index < _pending.Count; index++)
        {
            C64VicIIPendingWrite write = _pending[index];
            if (write.CyclesRemaining > 0)
                _pending[index] = write with { CyclesRemaining = write.CyclesRemaining - 1 };
        }
    }

    /// <summary>Stosuje oczekujące zapisy, których moment widoczności został osiągnięty.</summary>
    /// <param name="position">
    /// Bieżąca pozycja w cyklu albo <see langword="null"/>, co oznacza brak kontekstu cyklu
    /// i zastosowanie całej kolejki.
    /// </param>
    public void ApplyThrough(C64CyclePosition? position)
    {
        for (int index = _pending.Count - 1; index >= 0; index--)
        {
            C64VicIIPendingWrite write = _pending[index];
            bool reached = position is null
                || (write.CyclesRemaining <= 0 && write.VisibleAt <= position.Value);
            if (!reached)
                continue;

            ApplyPending(write);
            _pending.RemoveAt(index);
        }
    }

    private void ApplyImmediately(ushort offset, byte value)
    {
        // Offsety $2F-$3F nie mają rejestru, a rejestry kolorów przechowują cztery bity.
        if (offset >= 0x2F)
            return;

        byte mask = offset is >= 0x20 and <= 0x2E ? (byte)0x0F : (byte)0xFF;
        _registers[offset] = (byte)((_registers[offset] & ~mask) | (value & mask));
    }

    private void ApplyPending(C64VicIIPendingWrite write) =>
        _registers[write.Offset] = (byte)((_registers[write.Offset] & ~write.Mask) | (write.Value & write.Mask));

    private void EnqueueWrite(ushort offset, byte value)
    {
        // Offsety $2F-$3F nie mają rejestru; zapis zmienia tylko wartość okna.
        if (offset >= 0x2F)
            return;

        IReadOnlyList<C64VicIIWriteRule> rules = _ruleResolver(offset);
        byte current = _registers[offset];
        int covered = 0;

        foreach (C64VicIIWriteRule rule in rules)
        {
            if ((covered & rule.Mask) != 0)
                throw new InvalidOperationException($"Reguły widoczności rejestru ${offset:X2} mają nakładające się maski.");

            covered |= rule.Mask;
            int changed = (current ^ value) & rule.Mask;
            if (changed == 0)
                continue;

            byte rising = (byte)(changed & value);
            byte falling = (byte)(changed & ~value);
            if (rising != 0)
                Enqueue(offset, value, rising, rule.Rising);
            if (falling != 0)
                Enqueue(offset, value, falling, rule.Falling);
        }

        int uncovered = ~covered & 0xFF;
        if (uncovered != 0)
            Enqueue(offset, value, (byte)uncovered, C64VicIISeen.NextCycle);
    }

    private void Enqueue(ushort offset, byte value, byte mask, C64VicIISeen seen)
    {
        // Rejestry kolorów przechowują cztery bity; pozostałe bity nie są rejestrem.
        byte effectiveMask = offset is >= 0x20 and <= 0x2E ? (byte)(mask & 0x0F) : mask;
        if (effectiveMask == 0)
            return;

        _pending.Add(new C64VicIIPendingWrite(
            offset,
            value,
            effectiveMask,
            C64VicIIWriteVisibility.ToCyclesRemaining(seen, CyclesPerLine),
            C64VicIIWriteVisibility.ToPosition(seen)));
    }

    /// <summary>Ustawia bity zatrzasku przerwań <c>$D019</c>.</summary>
    /// <param name="flags">Flagi do ustawienia.</param>
    public void RaiseIrq(C64VicIIIrqFlags flags) => _registers[IrqStatusOffset] |= (byte)flags;

    /// <summary>Ustawia bity zatrzasku kolizji sprite–sprite.</summary>
    /// <param name="mask">Maska kolizji do ustawienia.</param>
    public void LatchSpriteSpriteCollision(byte mask) => _registers[SpriteSpriteCollisionOffset] |= mask;

    /// <summary>Ustawia bity zatrzasku kolizji sprite–dane.</summary>
    /// <param name="mask">Maska kolizji do ustawienia.</param>
    public void LatchSpriteDataCollision(byte mask) => _registers[SpriteDataCollisionOffset] |= mask;

    /// <summary>Zapisuje wynik detekcji kolizji jednej linii do zatrzasków i flag przerwań.</summary>
    /// <param name="collisions">Maski kolizji sprite–sprite i sprite–grafika.</param>
    /// <returns>Czy po tym zapisie linia IRQ jest opuszczona.</returns>
    /// <remarks>
    /// Artykuł: zatrzaski <c>$D01E</c>/<c>$D01F</c> zbierają bity wszystkich sprite’ów biorących
    /// udział w kolizji i pozostają ustawione aż do odczytu przez procesor, a jednocześnie
    /// ustawiane są odpowiednie bity flag w <c>$D019</c>. Sam poziom IRQ zależy od maski
    /// <c>$D01A</c> i jest wyliczany, a nie pamiętany, więc nie trzeba go przeliczać po zapisie maski.
    /// </remarks>
    public bool ApplySpriteCollisions(in C64VicIISpriteCollisions collisions)
    {
        if (collisions.SpriteSprite != 0)
        {
            LatchSpriteSpriteCollision(collisions.SpriteSprite);
            RaiseIrq(C64VicIIIrqFlags.SpriteSpriteCollision);
        }

        if (collisions.SpriteData != 0)
        {
            LatchSpriteDataCollision(collisions.SpriteData);
            RaiseIrq(C64VicIIIrqFlags.SpriteDataCollision);
        }

        return IrqAsserted;
    }

    /// <summary>Czy zbocze lightpena zostało już rozpoznane w bieżącej klatce.</summary>
    public bool LightPenTriggered { get; private set; }

    /// <summary>Zatrzaskuje pozycję wiązki jako zbocze lightpena, najwyżej raz na klatkę.</summary>
    /// <param name="x">Pozycja X licznika rastra, 0–511.</param>
    /// <param name="y">Pozycja Y licznika rastra, 0–311.</param>
    /// <returns><see langword="true"/>, gdy zbocze zostało przyjęte.</returns>
    /// <remarks>
    /// Artykuł 3.11: na zboczu opadającym LP pozycja wiązki trafia do `$D013`/`$D014`, ale
    /// „only one negative edge on LP is recognized per frame. If multiple edges occur on LP, all
    /// following ones are ignored.” Wyzwalacz zwalnia się dopiero na starcie następnej klatki, więc
    /// odrzucenie kolejnych zboczy należy do tego zatrzasku, a nie do wołającego.
    /// `LPX` trzyma górne 8 z 9 bitów X, więc rozdzielczość pozioma wynosi dwa piksele; `LPY` trzyma
    /// dolne 8 bitów Y, więc górny bit jest odrzucony i linie 256–311 aliasują do 0–55.
    /// Pozycja jest **argumentem**, a nie wartością wyprowadzoną z licznika: patrz
    /// <see cref="C64VicIIPalRasterScheduler.LatchLightPen"/> dla uzasadnienia.
    /// </remarks>
    public bool LatchLightPen(int x, int y)
    {
        if (LightPenTriggered)
            return false;

        _registers[LightPenXOffset] = (byte)((x >> 1) & 0xFF);
        _registers[LightPenYOffset] = (byte)(y & 0xFF);
        LightPenTriggered = true;
        RaiseIrq(C64VicIIIrqFlags.LightPen);
        return true;
    }

    /// <summary>Zwalnia wyzwalacz lightpena na starcie nowej klatki.</summary>
    /// <remarks>
    /// Artykuł: „The trigger is not released until the start of the next frame.” Zatrzaśnięta
    /// pozycja pozostaje w rejestrach — zwalniany jest wyłącznie wyzwalacz, więc program może
    /// odczytać `$D013`/`$D014` w dowolnym momencie klatki.
    /// </remarks>
    public void ReleaseLightPenTrigger() => LightPenTriggered = false;

    /// <summary>Przywraca rejestr do stanu po resecie, zachowując ostatnią wartość okna.</summary>
    public void Reset()
    {
        Array.Clear(_registers);
        _pending.Clear();
        WriteCount = 0;
        LightPenTriggered = false;
    }

    /// <summary>Przechwytuje cały stan pliku rejestrów razem z kolejką widoczności.</summary>
    /// <returns>Stan gotowy do serializacji.</returns>
    /// <remarks>
    /// Kolejka jest kopiowana, nie przekazywana przez referencję, żeby odtworzenie nie mogło
    /// zmodyfikować stanu, z którego powstało.
    /// </remarks>
    public C64VicIIRegistersState CaptureState() =>
        new(
            C64VicIIRegistersState.CurrentVersion,
            (byte[])_registers.Clone(),
            _pending.ToArray(),
            _lastValueOnWindow,
            WriteCount,
            Position,
            CyclesPerLine,
            RasterLine,
            LightPenTriggered);

    /// <summary>Waliduje stan pliku rejestrów bez mutowania obiektu.</summary>
    /// <param name="state">Stan do sprawdzenia.</param>
    /// <exception cref="ArgumentNullException">Stan ma wartość <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Stan ma nieznaną wersję, brak tablic albo nieprawidłowy rozmiar okna.</exception>
    public static void ValidateState(C64VicIIRegistersState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != C64VicIIRegistersState.CurrentVersion)
        {
            throw new ArgumentException(
                $"Register state version {state.Version} is not supported; this model writes {C64VicIIRegistersState.CurrentVersion}.",
                nameof(state));
        }

        if (state.Registers is null || state.Registers.Length != WindowSize)
        {
            throw new ArgumentException(
                $"A register window needs {WindowSize} bytes, got {state.Registers?.Length ?? 0}.",
                nameof(state));
        }

        if (state.PendingWrites is null)
            throw new ArgumentException("The register state needs a pending-write queue.", nameof(state));
        foreach (C64VicIIPendingWrite write in state.PendingWrites)
        {
            if (write.Offset >= 0x2F || write.CyclesRemaining < 0 || !Enum.IsDefined(write.VisibleAt))
                throw new ArgumentException("A pending register write is outside the register file or has an invalid delay.", nameof(state));
        }

        if (state.Position is { } position && !Enum.IsDefined(position))
            throw new ArgumentException("The register state has an unknown cycle position.", nameof(state));
        if (state.CyclesPerLine <= 0 || state.RasterLine < 0 || state.WriteCount < 0)
            throw new ArgumentException("The register state has an invalid raster geometry or write counter.", nameof(state));
    }

    /// <summary>Odtwarza stan pliku rejestrów i kolejkę widoczności.</summary>
    /// <param name="state">Stan przechwycony wcześniej.</param>
    /// <exception cref="ArgumentNullException">Stan ma wartość <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Stan ma nieznaną wersję albo nieprawidłowy rozmiar okna; obiekt pozostaje bez zmian.</exception>
    public void RestoreState(C64VicIIRegistersState state)
    {
        ValidateState(state);

        Array.Copy(state.Registers, _registers, WindowSize);
        _pending.Clear();
        _pending.AddRange(state.PendingWrites);
        _lastValueOnWindow = state.LastValueOnWindow;
        WriteCount = state.WriteCount;
        Position = state.Position;
        CyclesPerLine = state.CyclesPerLine;
        RasterLine = state.RasterLine;
        LightPenTriggered = state.LightPenTriggered;
    }

    private byte ReadAndClear(int offset, byte readbackHighBits)
    {
        byte readback = (byte)((_registers[offset] & (byte)~readbackHighBits) | readbackHighBits);
        _registers[offset] = 0;
        return readback;
    }

    /// <summary>Odczytuje <c>$D019</c> bez kasowania zatrzasku i wystawia stan linii IRQ w bicie 7.</summary>
    /// <remarks>
    /// Artykuł: „The bit 7 in the latch $d019 reflects the inverted state of the IRQ output of the
    /// VIC.” Odwrotność oznacza jedynkę przy opuszczonej linii, czyli przy zatrzasku przynajmniej
    /// jednego źródła objętego maską. Odczyt niczego nie kasuje: zatrzask zeruje dopiero zapis jedynki
    /// (<see cref="Write"/>), co potwierdza <c>irqnoack/ackcia</c> z VICE-testprogs. Bity 4–6 nie są
    /// częścią zatrzasku i czytają się jako 1.
    /// </remarks>
    private byte ReadIrqStatus()
    {
        byte readback = (byte)((_registers[IrqStatusOffset] & 0x0F) | 0x70);
        if (IrqAsserted)
            readback |= 0x80;

        return readback;
    }
}
