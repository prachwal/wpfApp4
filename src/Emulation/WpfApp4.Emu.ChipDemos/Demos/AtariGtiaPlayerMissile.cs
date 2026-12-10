using WpfApp4.Emu.Machines.Atari800.Chips;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Gracze i pociski GTIA: pozycja (HPOSP/HPOSM), szerokość (SIZEP/SIZEM), kolizje (M0PF…P3PL, HITCLR) i priorytety (PRIOR).
/// Źródło: Atari Hardware Manual (CO14887), rozdz. 7 „Player-Missile Graphics" i opis GTIA (CO14805).
/// </summary>
internal static class AtariGtiaPlayerMissile
{
    // Rejestry zapisu GTIA.
    private const int HposP0 = 0x00, HposM0 = 0x04, SizeP0 = 0x08, SizeM = 0x0C, GrafP0 = 0x0D, GrafM = 0x11;
    private const int ColPm0 = 0x12, ColPf0 = 0x16, ColBk = 0x1A, Prior = 0x1B, GractL = 0x1D, HitClr = 0x1E;
    // Rejestry odczytu: kolizje.
    private const int M0Pf = 0x00, P0Pf = 0x04, M0Pl = 0x08, P0Pl = 0x0C;
    private const int Line = 40;
    private static readonly int[] BothPlayers = [0, 1];

    /// <summary>Pozycja w klatce (320 px) odpowiadająca HPOS: klatka zaczyna się na $30, a jeden takt koloru to 2 piksele.</summary>
    internal static int FrameX(int hpos) => (hpos - 0x30) * 2;

    /// <summary>Tworzy GTIA z czterema strefami pola gry (PF0–PF3) po 40 taktów koloru albo z pustym tłem.</summary>
    internal static AtariGtia Scene(bool playfield, Action<AtariGtia> setup)
    {
        var gtia = new AtariGtia();
        gtia.Write(ColPf0, 0x2A);
        gtia.Write(ColPf0 + 1, 0x6A);
        gtia.Write(ColPf0 + 2, 0xAA);
        gtia.Write(ColPf0 + 3, 0xEA);
        gtia.Write(ColBk, 0x00);
        for (var player = 0; player < 4; player++) gtia.Write((uint)(ColPm0 + player), (byte)(0x46 + player * 0x40));
        gtia.Write(GractL, 0);
        setup(gtia);
        Span<byte> pixels = stackalloc byte[AtariGtia.Width];
        for (var x = 0; x < pixels.Length; x++) pixels[x] = playfield ? (byte)(x / 80 + 1) : (byte)0;
        gtia.DrawPlayfieldLine(Line, pixels);
        return gtia;
    }

    private static uint Pixel(AtariGtia gtia, int x) => gtia.Frame[Line * AtariGtia.Width + x];

    /// <summary>Liczba pikseli różniących się od lewego (tłowego) piksela rzędu.</summary>
    private static int CountOver(AtariGtia gtia)
    {
        var background = Pixel(gtia, 0);
        var count = 0;
        for (var x = 0; x < AtariGtia.Width; x++) if (Pixel(gtia, x) != background) count++;
        return count;
    }

    private static int FirstOver(AtariGtia gtia)
    {
        var background = Pixel(gtia, 0);
        for (var x = 0; x < AtariGtia.Width; x++) if (Pixel(gtia, x) != background) return x;
        return -1;
    }

    private static AtariGtia PlayerScene(int player, int hpos, byte size, bool playfield = false) => Scene(playfield, gtia =>
    {
        gtia.Write((uint)(HposP0 + player), (byte)hpos);
        gtia.Write((uint)(SizeP0 + player), size);
        gtia.Write((uint)(GrafP0 + player), 0xFF);
    });

    internal static IEnumerable<DemoCheck> PositionChecks()
    {
        // Gracz 0 (GRAFP0 = FF) przy HPOSP0 = $60: zaczyna się na pikselu (HPOS − $30) × 2 i ma 8 taktów = 16 px.
        var player = PlayerScene(0, 0x60, 0);
        yield return DemoCheck.Equal("HPOSP0 = $60: pierwszy piksel gracza", FrameX(0x60), FirstOver(player));
        yield return DemoCheck.Equal("SIZEP0 = 0: gracz ma 8 taktów (16 px)", 16, CountOver(player));
        yield return DemoCheck.Equal("SIZEP0 = 1: podwójna szerokość (32 px)", 32, CountOver(PlayerScene(0, 0x60, 1)));
        yield return DemoCheck.Equal("SIZEP0 = 2: tak samo jak 0 (16 px)", 16, CountOver(PlayerScene(0, 0x60, 2)));
        yield return DemoCheck.Equal("SIZEP0 = 3: poczwórna szerokość (64 px)", 64, CountOver(PlayerScene(0, 0x60, 3)));

        // Pocisk: dwa bity GRAFM na pocisk, każdy bit to 1 / 2 / 4 takty zależnie od SIZEM.
        foreach (var (size, clocks) in new[] { (0, 1), (1, 2), (3, 4) })
        {
            var missile = Scene(false, gtia =>
            {
                gtia.Write(HposM0, 0x60);
                gtia.Write(SizeM, (byte)size);
                gtia.Write(GrafM, 0x03);
            });
            yield return DemoCheck.Equal($"SIZEM0 = {size}: pocisk ma 2 bity × {clocks} takt(y) ({clocks * 4} px)", clocks * 4, CountOver(missile));
        }
    }

    internal static IEnumerable<DemoCheck> CollisionChecks()
    {
        // Gracz 0 w strefie PF1 (HPOS $60–$67): P0PF bit 1 = 1, a bit 0 (PF0) = 0.
        var inPf1 = PlayerScene(0, 0x60, 0, playfield: true);
        yield return DemoCheck.Equal("P0PF: gracz 0 nad PF1 → bit 1", 0b0010, inPf1.Read(P0Pf));
        yield return DemoCheck.Equal("P1PF: gracz 1 niewidoczny → 0", 0, inPf1.Read(P0Pf + 1));

        // Granica stref PF0/PF1 leży na HPOS $58: gracz od $54 do $5B dotyka obu pól.
        yield return DemoCheck.Equal("P0PF: gracz na granicy PF0/PF1 → bity 0 i 1", 0b0011, PlayerScene(0, 0x54, 0, playfield: true).Read(P0Pf));

        // Gracz–gracz: P0 i P1 w tym samym miejscu; każdy widzi drugiego, ale nie siebie.
        var pair = Scene(false, gtia =>
        {
            foreach (var p in BothPlayers)
            {
                gtia.Write((uint)(HposP0 + p), 0x80);
                gtia.Write((uint)(GrafP0 + p), 0xFF);
            }
        });
        yield return DemoCheck.Equal("P0PL: gracz 0 trafia gracza 1 (bit 1)", 0b0010, pair.Read(P0Pl));
        yield return DemoCheck.Equal("P1PL: gracz 1 trafia gracza 0 (bit 0)", 0b0001, pair.Read(P0Pl + 1));

        // Pocisk–gracz i pocisk–pole gry.
        var missileOnPlayer = Scene(true, gtia =>
        {
            gtia.Write(HposM0, 0x60);
            gtia.Write(GrafM, 0x03);
            gtia.Write((uint)(HposP0 + 2), 0x60);
            gtia.Write((uint)(GrafP0 + 2), 0xFF);
        });
        yield return DemoCheck.Equal("M0PL: pocisk 0 w graczu 2 (bit 2)", 0b0100, missileOnPlayer.Read(M0Pl));
        yield return DemoCheck.Equal("M0PF: pocisk 0 nad PF1 (bit 1)", 0b0010, missileOnPlayer.Read(M0Pf));

        // HITCLR kasuje wszystkie zatrzaski kolizji.
        missileOnPlayer.Write(HitClr, 0);
        var cleared = true;
        for (var register = 0; register < 16; register++) cleared &= missileOnPlayer.Read((uint)register) == 0;
        yield return DemoCheck.True("HITCLR zeruje M0PF…P3PL", cleared, "16 rejestrów = 0", cleared ? "0" : "zatrzask został");
    }

    internal static IEnumerable<DemoCheck> PriorityChecks()
    {
        const int overPf1 = 0x60;
        var playfieldOnly = Scene(true, static _ => { });
        var playerOnly = PlayerScene(0, overPf1, 0);
        var x = FrameX(overPf1);
        var playfieldColor = Pixel(playfieldOnly, x);
        var playerColor = Pixel(playerOnly, x);
        yield return DemoCheck.True("Kolor gracza różni się od koloru pola", playerColor != playfieldColor, "różne", "różne");

        // PRIOR bit 0: gracze przed polem gry; bit 2: PF0–PF1 przed graczami.
        yield return DemoCheck.True("PRIOR = 1: gracz zasłania PF1", Pixel(PriorityScene(0x01), x) == playerColor, "kolor gracza", "kolor pola");
        yield return DemoCheck.True("PRIOR = 4: PF1 zasłania gracza", Pixel(PriorityScene(0x04), x) == playfieldColor, "kolor pola", "kolor gracza");

        // Piąty gracz: PRIOR bit 4 łączy pociski w jeden obiekt kolorowany COLPF3.
        var fifth = Scene(false, gtia =>
        {
            gtia.Write(HposM0, 0x60);
            gtia.Write(GrafM, 0x03);
            gtia.Write(Prior, 0x10);
        });
        var normalMissile = Scene(false, gtia =>
        {
            gtia.Write(HposM0, 0x60);
            gtia.Write(GrafM, 0x03);
        });
        yield return DemoCheck.True("PRIOR bit 4: pocisk ma kolor COLPF3 zamiast COLPM0", Pixel(fifth, x) != Pixel(normalMissile, x), "inny kolor", "ten sam");
    }

    /// <summary>Tryby GTIA wybiera PRIOR b6–7: 01 = 16 jasności (jeden odcień z COLBK), 10 = 9 kolorów z rejestrów, 11 = 16 barw (jedna jasność z COLBK).</summary>
    /// <summary>
    /// Wypełnia linię tak, jak ANTIC tryb F (hires): GTIA 9/10/11 składa z czterech kolejnych punktów hires jeden
    /// 4-bitowy piksel (bit 1 każdego punktu, najstarszy pierwszy). Wartości 0–15 co 20 punktów dają wszystkie nibble.
    /// </summary>
    internal static void FillHiresNibbles(Span<byte> pixels)
    {
        for (var x = 0; x < pixels.Length; x++)
        {
            var nibble = (x / 20) % 16;
            pixels[x] = (nibble >> (3 - (x & 3)) & 1) != 0 ? (byte)0x02 : (byte)0;
        }
    }

    internal static IEnumerable<DemoCheck> ModeChecks()
    {
        var colorsAt = new uint[4][];
        Span<byte> pixels = stackalloc byte[AtariGtia.Width];
        FillHiresNibbles(pixels);
        for (var mode = 0; mode < 4; mode++)
        {
            var gtia = Scene(false, g =>
            {
                // Bity COLBK są sumowane (OR) z pikselem: tryb 9 wymaga COLBK z jasnością 0, tryb 11 z odcieniem 0.
                g.Write(ColBk, mode == 1 ? (byte)0x00 : mode == 3 ? (byte)0x02 : (byte)0x42);
                g.Write(Prior, (byte)(mode << 6));
            });
            gtia.DrawPlayfieldLine(Line, pixels, highResolutionText: mode != 0);
            colorsAt[mode] = [.. gtia.Frame.Slice(Line * AtariGtia.Width, AtariGtia.Width)];
        }

        // Źródło: atari800 (gtia.c, antic.c): tryb 9 = COLBK | piksel (16 jasności), tryb 10 = 9 kolorów z COLPM0-3, COLPF0-3
        // i COLBK, tryb 11 = COLBK | piksel << 4 (16 barw). Podajemy wszystkie 16 nibbli, więc oczekujemy dokładnych liczb.
        yield return DemoCheck.Equal("Tryb 9 (PRIOR = 40): 16 jasności jednego odcienia", 16, colorsAt[1].Distinct().Count());
        yield return DemoCheck.Equal("Tryb 10 (PRIOR = 80): 9 kolorów z rejestrów COLPM/COLPF/COLBK", 9, colorsAt[2].Distinct().Count());
        yield return DemoCheck.Equal("Tryb 11 (PRIOR = C0): 16 barw jednej jasności", 16, colorsAt[3].Distinct().Count());
        yield return DemoCheck.True("Obraz trybu 9 różni się od trybu 11", !colorsAt[1].SequenceEqual(colorsAt[3]), "różne obrazy", "różne obrazy");
        yield return DemoCheck.True("Obraz trybu 10 różni się od trybu 9", !colorsAt[2].SequenceEqual(colorsAt[1]), "różne obrazy", "różne obrazy");
        yield return DemoCheck.True("Tryb standardowy różni się od trybu 9", !colorsAt[0].SequenceEqual(colorsAt[1]), "różne obrazy", "różne obrazy");

        var mode10 = Scene(false, g => g.Write(Prior, 0x80));
        yield return DemoCheck.Equal("PRIOR zachowuje bity 6–7 trybu", 0x80, mode10.PriorityRegister);
    }

    private static AtariGtia PriorityScene(byte prior) => Scene(true, gtia =>
    {
        gtia.Write(HposP0, 0x60);
        gtia.Write(GrafP0, 0xFF);
        gtia.Write(Prior, prior);
    });
}
