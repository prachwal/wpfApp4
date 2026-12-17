namespace WpfApp4.Emu.Devices.Tms9918;

public sealed record Tms9918aStateSnapshot(
    byte[] Vram,
    byte[] Registers,
    byte Status,
    int Address,
    byte AddressLatch,
    bool SecondByte,
    byte ReadAhead);

/// <summary>
/// TMS9918A VDP: Text 1, Graphics I/II, Multicolor oraz 32 sprite'y (8×8/16×16, powiększenie,
/// limit 4 na linię z flagą 5S, kolizja, Early Clock) – cała klatka renderowana naraz.
/// Port z personal-003 <c>Retro.Devices/Chips/Tms9918aChip.cs</c> i <c>Tms9918aPalette.cs</c>
/// (poprawki 003: maska R3 bit 7 / R4 bit 2 w Graphics II, kolejność ćwiartek sprite'a 16×16,
/// paleta MAME). Zmiany: porty jako <c>port &amp; 1</c> (bez StartPort), brak RenderFrame() bez
/// argumentu i ReadRaw (bufor trzyma magistrala), bufor sprite'ów linii alokowany raz.
/// Rendering linia po linii (<see cref="RenderLine"/>): zmiany rejestrów w trakcie klatki działają, flagi C i 5S są trzymane do odczytu.
/// ponytail: bez limitu dostępu do VRAM (zapis/odczyt w dowolnym momencie) i bez dokładnego taktu w obrębie linii; bity 0–4 statusu bez 5S = 0.
/// </summary>
public sealed class Tms9918a
{
    public const int FrameWidth = 280, FrameHeight = 240, FrameSize = FrameWidth * FrameHeight;

    /// <summary>16 stałych kolorów ARGB (0xFFRRGGBB) wg MAME <c>tms9928a.cpp</c>; 0 = przezroczysty (czarny).</summary>
    public static ReadOnlySpan<uint> Palette =>
    [
        0xFF000000, 0xFF000000, 0xFF21C842, 0xFF5EDC78,
        0xFF5455ED, 0xFF7D76FC, 0xFFD4524D, 0xFF42EBF5,
        0xFFFC5554, 0xFFFF7978, 0xFFD4C154, 0xFFE6CE80,
        0xFF21B03B, 0xFFC95BBA, 0xFFCCCCCC, 0xFFFFFFFF,
    ];

    private readonly byte[] _reg = new byte[8];
    private readonly int[] _lineSprites = new int[256];
    private int _addr;
    private byte _readAhead;
    private bool _firstByte = true;
    private byte _latch;
    private byte _status;

    public Tms9918a() => Reset();

    /// <summary>16 KB VRAM.</summary>
    public byte[] Vram { get; } = new byte[0x4000];

    /// <summary>Rejestry R0–R7 (diagnostyka; układ nie udostępnia ich przez porty).</summary>
    public ReadOnlySpan<byte> Registers => _reg;

    /// <summary>Przerwanie: flaga F (status bit 7) i R1 bit 5.</summary>
    public bool IntPending => (_status & 0x80) != 0 && (_reg[1] & 0x20) != 0;

    /// <summary>Text 1 (40 kolumn): M1 (R1 bit 4) bez M2 (R1 bit 3) i M3 (R0 bit 1).</summary>
    public bool TextMode => (_reg[1] & 0x18) == 0x10 && (_reg[0] & 0x02) == 0;

    public int NameTableAddress => (_reg[2] & 0x0F) << 10;

    public void Reset()
    {
        Array.Clear(Vram);
        Array.Clear(_reg);
        _addr = 0;
        _readAhead = 0;
        _firstByte = true;
        _latch = 0;
        _status = 0;
    }

    public Tms9918aStateSnapshot CaptureState() => new(
        (byte[])Vram.Clone(),
        (byte[])_reg.Clone(),
        _status,
        _addr,
        _latch,
        !_firstByte,
        _readAhead);

    public void RestoreState(Tms9918aStateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Vram is null || snapshot.Vram.Length != Vram.Length)
            throw new ArgumentException("TMS9918A snapshot must contain 16 KiB of VRAM.", nameof(snapshot));
        if (snapshot.Registers is null || snapshot.Registers.Length != _reg.Length)
            throw new ArgumentException("TMS9918A snapshot must contain 8 registers.", nameof(snapshot));

        snapshot.Vram.CopyTo(Vram, 0);
        snapshot.Registers.CopyTo(_reg, 0);
        _status = snapshot.Status;
        _addr = snapshot.Address & 0x3FFF;
        _latch = snapshot.AddressLatch;
        _firstByte = !snapshot.SecondByte;
        _readAhead = snapshot.ReadAhead;
    }

    /// <summary>Renders the full frame without mutating the latched VDP status register (used on state restore).</summary>
    public void RenderFramePreserveStatus(Span<byte> indices)
    {
        var savedStatus = _status;
        RenderFrame(indices);
        _status = savedStatus;
    }

    /// <summary>port &amp; 1: 0 = dane VRAM (read-ahead), 1 = status (kasuje F, 5S, C).</summary>
    public byte Read(int port)
    {
        _firstByte = true;
        if ((port & 1) == 0)
        {
            var value = _readAhead;
            _readAhead = Vram[_addr];
            _addr = (_addr + 1) & 0x3FFF;
            return value;
        }

        var status = _status;
        _status &= 0x1F;
        return status;
    }

    public void Write(int port, byte value)
    {
        if ((port & 1) == 0)
        {
            // Zapis danych trafia do VRAM zawsze (bit 6 adresu decyduje tylko o wstępnym odczycie przy ustawianiu adresu).
            Vram[_addr] = value;
            _readAhead = value;
            _addr = (_addr + 1) & 0x3FFF;
            _firstByte = true;
            return;
        }

        if (_firstByte)
        {
            _latch = value; // pierwszy bajt czeka w zatrzasku; wskaźnik adresu zmienia się dopiero po drugim
            _firstByte = false;
            return;
        }

        if ((value & 0x80) != 0)
        {
            _reg[value & 0x07] = _latch; // zapis rejestru nie rusza wskaźnika adresu VRAM
        }
        else
        {
            _addr = (_latch | ((value & 0x3F) << 8)) & 0x3FFF;
            if ((value & 0x40) == 0)
            {
                _readAhead = Vram[_addr];
                _addr = (_addr + 1) & 0x3FFF;
            }
        }

        _firstByte = true;
    }

    /// <summary>Rysuje całą klatkę 280×240 indeksów palety (linia po linii) i ustawia F; skrót dla testów i prostych wywołań.</summary>
    public void RenderFrame(Span<byte> indices)
    {
        if (indices.Length != FrameSize)
            throw new ArgumentException($"expected {FrameSize} bytes", nameof(indices));

        for (var line = 0; line < 192; line++) RenderLine(indices, line);
        EndFrame(indices);
    }

    /// <summary>
    /// Rysuje jedną linię obszaru aktywnego (0–191) w wierszu line+24 klatki (ramka 12 px po bokach – 18 w trybie tekstowym), według
    /// bieżących rejestrów i VRAM – zmiana rejestrów między liniami (efekty rastrowe) działa. Linia 0 wypełnia też górną ramkę (24 linie).
    /// Flagi C i 5S ustawiane są tu, w linii, w której wystąpiły.
    /// </summary>
    public void RenderLine(Span<byte> indices, int line)
    {
        if (indices.Length != FrameSize)
            throw new ArgumentException($"expected {FrameSize} bytes", nameof(indices));
        ArgumentOutOfRangeException.ThrowIfNegative(line);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(line, 192);

        var backdrop = (byte)(_reg[7] & 0x0F);
        if (line == 0) indices[..(24 * FrameWidth)].Fill(backdrop);
        var row = indices.Slice((line + 24) * FrameWidth, FrameWidth);
        row.Fill(backdrop);
        if ((_reg[1] & 0x40) == 0) return;

        var r1 = _reg[1];
        var m1 = (r1 >> 4) & 1;
        var m2 = (r1 >> 3) & 1;
        var m3 = (_reg[0] >> 1) & 1;
        var text = m1 == 1 && m2 == 0 && m3 == 0;
        var multicolor = m1 == 0 && m2 == 1 && m3 == 0;
        var graphics2 = m1 == 0 && m2 == 0 && m3 == 1;
        var nameTable = NameTableAddress;
        // Graphics II: baza tablic to R3 bit 7 i R4 bit 2 (połówka 8 KB); pozostałe bity R3/R4 maskują indeks kafla (patrz niżej).
        var colorTable = (graphics2 ? _reg[3] & 0x80 : _reg[3]) << 6;
        var patternTable = (graphics2 ? _reg[4] & 0x04 : _reg[4] & 0x07) << 11;
        var textColor = (byte)((_reg[7] >> 4) & 0x0F);
        var left = text ? 18 : 12;
        var width = text ? 240 : 256;
        var y = line;

        for (var x = 0; x < width; x++)
        {
            byte color;
            if (text)
            {
                var code = Vram[(nameTable + (y >> 3) * 40 + x / 6) & 0x3FFF];
                var bits = Vram[(patternTable + code * 8 + (y & 7)) & 0x3FFF];
                color = ((bits >> (7 - x % 6)) & 1) != 0 && textColor != 0 ? textColor : backdrop; // kolor 0 = przezroczysty → tło
            }
            else if (multicolor)
            {
                // Nazwa na komórkę 8×8 (tablica 32×24, jak Graphics I); wzór 8 bajtów = 4 pary: (wiersz komórek mod 4) × 2 + (górny/dolny blok 4×4).
                var code = Vram[(nameTable + (y >> 3) * 32 + (x >> 3)) & 0x3FFF];
                var value = Vram[(patternTable + code * 8 + ((y >> 3) & 3) * 2 + ((y >> 2) & 1)) & 0x3FFF];
                var nibble = ((x >> 2) & 1) == 0 ? value >> 4 : value & 0x0F;
                color = nibble != 0 ? (byte)nibble : backdrop;
            }
            else
            {
                var charRow = y >> 3;
                var pixelRow = y & 7;
                var code = Vram[(nameTable + charRow * 32 + (x >> 3)) & 0x3FFF];
                int pattern, colorAddress;
                if (graphics2)
                {
                    // Indeks kafla = część ekranu (2 bity) i kod (8 bitów); R4 bity 0–1 i R3 bity 0–6 maskują go (prawdziwy układ):
                    // R4=00/R3=9F (logo C-BIOS) → trzy części dzielą jedną tablicę, R4=03/R3=FF (gry) → trzy osobne.
                    var tile = (charRow / 8) << 8 | code;
                    pattern = patternTable + ((tile & ((_reg[4] & 3) << 8 | 0xFF)) << 3) + pixelRow;
                    colorAddress = colorTable + ((tile & ((_reg[3] & 0x7F) << 3 | 7)) << 3) + pixelRow;
                }
                else
                {
                    pattern = patternTable + (code << 3) + pixelRow;
                    colorAddress = colorTable + (code >> 3);
                }
                var bits = Vram[pattern & 0x3FFF];
                var colors = Vram[colorAddress & 0x3FFF];
                var chosen = ((bits >> (7 - (x & 7))) & 1) != 0 ? colors >> 4 : colors & 0x0F;
                color = chosen != 0 ? (byte)chosen : backdrop; // kolor 0 = przezroczysty → tło (także dla koloru pierwszego planu)
            }

            row[x + left] = color;
        }

        if (!text)
            RenderSpritesLine(row, line, r1);
    }

    /// <summary>Koniec obszaru aktywnego: dolna ramka (24 linie) kolorem tła i flaga F (status bit 7).</summary>
    public void EndFrame(Span<byte> indices)
    {
        if (indices.Length != FrameSize)
            throw new ArgumentException($"expected {FrameSize} bytes", nameof(indices));

        indices[((24 + 192) * FrameWidth)..].Fill((byte)(_reg[7] & 0x0F));
        _status |= 0x80;
    }

    private void RenderSpritesLine(Span<byte> row, int line, byte r1)
    {
        var size16 = (r1 & 0x02) != 0;
        var magnified = (r1 & 0x01) != 0;
        var spriteSize = (size16 ? 16 : 8) * (magnified ? 2 : 1);
        var spriteTable = (_reg[5] & 0x7F) << 7;
        var spritePatterns = (_reg[6] & 0x07) << 11;

        Array.Fill(_lineSprites, -1);
        var count = 0;
        for (var sprite = 0; sprite < 32; sprite++)
        {
            var attribute = spriteTable + sprite * 4;
            var yPosition = Vram[attribute & 0x3FFF];
            if (yPosition == 0xD0) break;
            var xPosition = Vram[(attribute + 1) & 0x3FFF];
            var patternNumber = Vram[(attribute + 2) & 0x3FFF];
            var colorValue = Vram[(attribute + 3) & 0x3FFF];
            var spriteRowIndex = (line - yPosition - 1) & 0xFF;
            if (spriteRowIndex >= spriteSize) continue;

            if (++count > 4)
            {
                // 5S: numer piątego sprite'a zatrzaskuje pierwsze wystąpienie i trzyma się do odczytu statusu.
                if ((_status & 0x40) == 0) _status = (byte)((_status & 0xA0) | 0x40 | sprite);
                continue;
            }

            var spriteRow = magnified ? spriteRowIndex >> 1 : spriteRowIndex;
            var patternBase = spritePatterns + (size16 ? patternNumber & 0xFC : patternNumber) * 8;
            for (var column = 0; column < spriteSize; column++)
            {
                var spriteColumn = magnified ? column >> 1 : column;
                // 16×16: 4 kolejne wzory 8×8 – N lewa góra, N+1 lewy dół, N+2 prawa góra, N+3 prawy dół;
                // połówka (lewa/prawa) wybiera parę 16 bajtów, spriteRow 0–15 przechodzi wprost przez N/N+1.
                var patternAddress = size16
                    ? patternBase + (spriteColumn >> 3) * 16 + spriteRow
                    : patternBase + spriteRow + (spriteColumn >> 3);
                var bits = Vram[patternAddress & 0x3FFF];
                if (((bits >> (7 - (spriteColumn & 7))) & 1) == 0) continue;

                var x = xPosition + column - ((colorValue & 0x80) != 0 ? 32 : 0);
                if ((uint)x >= 256) continue;
                if (_lineSprites[x] >= 0) _status |= 0x20; // C: sticky do odczytu statusu
                else _lineSprites[x] = sprite;
            }
        }

        for (var x = 0; x < 256; x++)
        {
            var sprite = _lineSprites[x];
            if (sprite < 0) continue;
            var color = Vram[(spriteTable + sprite * 4 + 3) & 0x3FFF] & 0x0F;
            if (color != 0) row[x + 12] = (byte)color;
        }
    }
}
