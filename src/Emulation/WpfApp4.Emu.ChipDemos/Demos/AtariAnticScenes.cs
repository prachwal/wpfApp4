using WpfApp4.Emu.Machines.Atari800.Chips;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Sprawdzenia ANTIC na małej, własnej liście wyświetlania: przewijanie precyzyjne HSCROL/VSCROL, przerwanie DLI z WSYNC i CHACTL.
/// Źródło: Atari Hardware Manual (CO14887), rozdz. 4 „ANTIC" (HSCROL, VSCROL, CHACTL, NMIEN, WSYNC).
/// </summary>
internal static class AtariAnticScenes
{
    private const ushort DisplayList = 0x2000, Screen = 0x3000, Font = 0x4000;
    private const int FrameWidth = AtariGtia.Width;

    /// <summary>Plansza ANTIC: tryb 2, znak 1 ma w wierszu r piksel r (wzór 0x80 &gt;&gt; r), a znak $81 ten sam kształt z bitem inwersji.</summary>
    private static (AtariGtia Gtia, AtariAntic Antic) Rig(byte instruction, int lines, byte chactl, byte hscrol, byte vscrol, bool inverseOddColumns)
    {
        var memory = new byte[65536];
        var gtia = new AtariGtia();
        var antic = new AtariAntic(address => memory[address], gtia);
        var entry = (int)DisplayList;
        memory[entry++] = 0x70;
        memory[entry++] = 0x70;
        memory[entry++] = 0x70;
        memory[entry++] = (byte)(instruction | 0x40);
        memory[entry++] = Screen & 0xFF;
        memory[entry++] = Screen >> 8;
        for (var line = 1; line < lines; line++) memory[entry++] = instruction;
        memory[entry++] = 0x41;
        memory[entry++] = DisplayList & 0xFF;
        memory[entry] = DisplayList >> 8;
        for (var row = 0; row < 8; row++) memory[Font + 8 + row] = (byte)(0x80 >> row);
        for (var i = 0; i < 960; i++) memory[Screen + i] = (byte)(inverseOddColumns && (i & 1) != 0 ? 0x81 : 1);
        gtia.Write(0x16, 0x2A);
        gtia.Write(0x17, 0x0E);
        gtia.Write(0x18, 0x00);
        gtia.Write(0x1A, 0x00);
        antic.Write(2, DisplayList & 0xFF);
        antic.Write(3, DisplayList >> 8);
        antic.Write(0, 0x22);
        antic.Write(9, Font >> 8);
        antic.Write(1, chactl);
        antic.Write(4, hscrol);
        antic.Write(5, vscrol);
        antic.Advance(224L * AtariAntic.CyclesPerLine);
        return (gtia, antic);
    }

    /// <summary>Piksele rzędu różniące się od tła (tło = prawy dolny róg klatki, pusty).</summary>
    private static List<int> LitPixels(AtariGtia gtia, int y, int max = 6)
    {
        var background = gtia.Frame[191 * FrameWidth + FrameWidth - 1];
        var lit = new List<int>(max);
        for (var x = 0; x < FrameWidth && lit.Count < max; x++)
            if (gtia.Frame[y * FrameWidth + x] != background) lit.Add(x);
        return lit;
    }

    internal static IEnumerable<DemoCheck> HScrollChecks()
    {
        // Wiersz 0 znaku ma piksel w kolumnie 0 komórki (co 8 px). HSCROL przesuwa obraz w prawo o 2 piksele na takt koloru.
        foreach (var hscrol in new byte[] { 0, 1, 2, 3 })
        {
            var (gtia, _) = Rig(0x12, 2, 0, hscrol, 0, false);
            var lit = LitPixels(gtia, 0);
            yield return DemoCheck.True($"HSCROL = {hscrol}: pierwszy piksel w kolumnie {hscrol * 2}", lit.Count > 0 && lit[0] == hscrol * 2, $"x = {hscrol * 2}", lit.Count > 0 ? $"x = {lit[0]}" : "brak");
        }

        // Bez bitu $10 w liście wyświetlania HSCROL jest ignorowany.
        var (plain, _) = Rig(0x02, 2, 0, 3, 0, false);
        yield return DemoCheck.True("Linia bez bitu $10: HSCROL ignorowany", LitPixels(plain, 0)[0] == 0, "x = 0", $"x = {LitPixels(plain, 0)[0]}");
    }

    internal static IEnumerable<DemoCheck> VScrollChecks()
    {
        // Trzy linie z bitem $20: pierwsza zaczyna się od wiersza VSCROL znaku (wiersz r ma piksel w kolumnie r).
        foreach (var vscrol in new byte[] { 0, 3, 5 })
        {
            var (gtia, _) = Rig(0x22, 3, 0, 0, vscrol, false);
            var first = LitPixels(gtia, 0);
            yield return DemoCheck.True($"VSCROL = {vscrol}: pierwsza linia pokazuje wiersz {vscrol} znaku", first.Count > 0 && first[0] == vscrol, $"x = {vscrol}", first.Count > 0 ? $"x = {first[0]}" : "brak");
        }

        // Obszar przewijany skraca pierwszą linię o VSCROL wierszy, więc po 8 − VSCROL wierszach zaczyna się wiersz 0 kolejnej linii.
        var (scrolled, _) = Rig(0x22, 3, 0, 0, 5, false);
        var next = LitPixels(scrolled, 3);
        yield return DemoCheck.True("VSCROL = 5: po 3 wierszach zaczyna się druga linia (wiersz 0)", next.Count > 0 && next[0] == 0, "x = 0", next.Count > 0 ? $"x = {next[0]}" : "brak");
    }

    internal static IEnumerable<DemoCheck> CharacterControlChecks()
    {
        // Wiersz 0, znaki naprzemiennie normalny i z bitem 7 (inwersja). Wzór: normalny znak ma piksel co 16 px, parzyste kolumny.
        var (normal, _) = Rig(0x02, 1, 0, 0, 0, true);
        yield return DemoCheck.True("CHACTL = 0: znaki z bitem 7 wyglądają jak zwykłe", LitPixels(normal, 0).SequenceEqual([0, 8, 16, 24, 32, 40]), "piksele co 8", string.Join(",", LitPixels(normal, 0)));

        var (blank, _) = Rig(0x02, 1, 0x01, 0, 0, true);
        yield return DemoCheck.True("CHACTL b0 = 1: znaki z bitem 7 są puste", LitPixels(blank, 0).SequenceEqual([0, 16, 32, 48, 64, 80]), "piksele co 16", string.Join(",", LitPixels(blank, 0)));

        var (inverse, _) = Rig(0x02, 1, 0x02, 0, 0, true);
        yield return DemoCheck.True("CHACTL b1 = 1: znaki z bitem 7 są odwrócone", LitPixels(inverse, 0).Take(2).SequenceEqual([0, 9]), "x = 0, 9, …", string.Join(",", LitPixels(inverse, 0)));

        var (reflect, _) = Rig(0x02, 1, 0x04, 0, 0, false);
        yield return DemoCheck.True("CHACTL b2 = 1: odbicie pionowe (wiersz 0 pokazuje wiersz 7)", LitPixels(reflect, 0)[0] == 7, "x = 7", $"x = {LitPixels(reflect, 0)[0]}");
        var (reflect1, _) = Rig(0x02, 1, 0x04, 0, 0, false);
        yield return DemoCheck.True("CHACTL b2 = 1: wiersz 1 pokazuje wiersz 6", LitPixels(reflect1, 1)[0] == 6, "x = 6", $"x = {LitPixels(reflect1, 1)[0]}");
    }

    internal static IEnumerable<DemoCheck> DliChecks()
    {
        var memory = new byte[65536];
        var gtia = new AtariGtia();
        var antic = new AtariAntic(address => memory[address], gtia);
        // 3 puste linie, trzy linie trybu 2 z DLI na drugiej (bit $80).
        byte[] list = [0x70, 0x70, 0x70, 0x42, Screen & 0xFF, Screen >> 8, 0x82, 0x02, 0x41, DisplayList & 0xFF, DisplayList >> 8];
        Array.Copy(list, 0, memory, DisplayList, list.Length);
        antic.Write(2, DisplayList & 0xFF);
        antic.Write(3, DisplayList >> 8);
        antic.Write(0, 0x22);

        // Bez NMIEN b7 flaga DLI w NMIST jest ustawiana, ale linia NMI nie jest aktywna.
        var sawFlag = false;
        var sawNmiMasked = false;
        var dliLine = -1;
        for (var cycle = 0; cycle < 262 * AtariAntic.CyclesPerLine && !sawFlag; cycle++)
        {
            antic.Advance(1);
            if ((antic.Read(0x0F) & 0x80) == 0) continue;
            sawFlag = true;
            sawNmiMasked = antic.NmiAsserted;
            dliLine = antic.RasterLine;
        }
        yield return DemoCheck.True("Linia z bitem $80: NMIST bit 7 = 1", sawFlag, "bit 7 = 1", sawFlag ? "bit 7 = 1" : "bit 7 = 0");
        yield return DemoCheck.True("NMIEN b7 = 0: linia NMI nieaktywna", !sawNmiMasked, "NMI = 0", sawNmiMasked ? "NMI = 1" : "NMI = 0");

        // Linia z DLI to druga linia trybu 2: ostatni wiersz skanowania tej linii to 8 + 24 + 8 + 7 = 47. Flaga pojawia się w jej ostatnim wierszu.
        yield return DemoCheck.Equal("DLI zgłasza się w ostatnim wierszu linii z bitem $80 (wiersz rastra)", 47, dliLine);

        // Z NMIEN b7 = 1 linia NMI jest aktywna, a zapis NMIRES ($D40F) ją kasuje.
        var second = new AtariAntic(address => memory[address], new AtariGtia());
        second.Write(2, DisplayList & 0xFF);
        second.Write(3, DisplayList >> 8);
        second.Write(0, 0x22);
        second.Write(0x0E, 0x80);
        var asserted = false;
        for (var cycle = 0; cycle < 262 * AtariAntic.CyclesPerLine && !asserted; cycle++)
        {
            second.Advance(1);
            asserted = second.NmiAsserted;
        }
        yield return DemoCheck.True("NMIEN b7 = 1: linia NMI aktywna przy DLI", asserted, "NMI = 1", asserted ? "NMI = 1" : "NMI = 0");
        second.Write(0x0F, 0);
        yield return DemoCheck.True("Zapis NMIRES kasuje DLI", !second.NmiAsserted && (second.Read(0x0F) & 0x80) == 0, "NMI = 0, NMIST b7 = 0", $"NMIST = {second.Read(0x0F):X2}");

        // WSYNC wstrzymuje procesor do końca linii: obejmuje cykle do 103 włącznie.
        var wsync = new AtariAntic(address => memory[address], new AtariGtia());
        wsync.Advance(40 * AtariAntic.CyclesPerLine + 20);
        wsync.Write(0x0A, 0);
        var lastHalted = -1;
        var haltLine = wsync.RasterLine;
        while (wsync.RasterLine == haltLine)
        {
            if (wsync.CpuStolenThisCycle) lastHalted = wsync.RasterCycle;
            wsync.Advance(1);
        }
        yield return DemoCheck.True("WSYNC wstrzymuje procesor do końca linii (cykl ≥ 100)", lastHalted is >= 100 and < AtariAntic.CyclesPerLine, "ostatni wstrzymany cykl 100–113", $"cykl {lastHalted}");
    }
}
