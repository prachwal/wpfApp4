using WpfApp4.Emu.Chips.C64.Contracts;
using WpfApp4.Emu.Chips.C64.VicII;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Tests.Video;

/// <summary>
/// VIC-II cykliczny (C64): osiem trybow z 8 kombinacji ECM/BMM/MCM (7 poprawnych + nieprawidlowe = czarny), CSEL/RSEL, geometria PAL.
/// Klatka renderowana jest przez <see cref="C64VicIIFrameRenderer.Render"/> na pelnym rastrze PAL 6569 (scheduler + kompozytor linii),
/// z pamiecia VIC wystawiana przez <see cref="IC64HostMemory"/>. Oczekiwania z opisu VIC-II (C64 Programmer's Reference / artykul
/// VIC-II): $D011 bit 6 ECM, bit 5 BMM, bit 4 DEN, bit 3 RSEL (25/24 wiersze), bity 0-2 YSCROLL; $D016 bit 4 MCM, bit 3 CSEL (40/38 kolumn);
/// $D018 bity 4-7 ekran (x1K), bity 1-3 znaki (x2K), bit 3 bitmapa (8K); $D020 ramka; $D021-$D024 tla; kolor RAM (cela komorka, 4 bity).
/// Pary MC tekstu: 00 = $D021, 01 = $D022, 10 = $D023, 11 = kolor RAM (3 bity). Bitmapa hires: bit 1 = gorny nibble bajtu ekranu, 0 = dolny.
/// Bitmapa MC: 00 = $D021, 01 = gorny nibble, 10 = dolny nibble, 11 = kolor RAM. ECM: tlo z $D021+(kod>>6), znak 6-bitowy.
/// Tryby nieprawidlowe (ECM z BMM lub MCM): czarny ekran (indeks 0).
/// Okno obrazu 320 px (kompozytor), 200 linii przy RSEL=1 albo 192 przy RSEL=0 (pierwsze i ostatnie 4 linie obciete).
/// Sprite'y: testowane w testach punktowych; w roznicowym pominiete (osobna sciezka DMA).
/// </summary>
public sealed class C64VicIICycleModesTests(ITestOutputHelper output)
{
    private const int Iterations = 40;
    private const int WindowWidth = 320;
    private const int Rows25 = 200;

    public enum Mode { StandardText, MulticolorText, Ecm, StandardBitmap, MulticolorBitmap, InvalidEcmBitmap, InvalidEcmMulticolor }

    // ---------------------------------------------------------------- plansza

    private sealed class Memory(byte[] ram, byte[] colorRam) : IC64HostMemory
    {
        public byte ReadVic(byte bank, ushort offset) => ram[((bank << 14) | offset) & 0xFFFF];
        public byte ReadVicColorRam(ushort offset) => colorRam[offset & 0x3FF];
        public byte ReadRam(ushort address) => ram[address];
    }

    private sealed class IdleCpu : IC64HostCpu
    {
        public ushort ProgramCounter => 0;
        public Mos6502BusTransfer? LastBusTransfer => null;
        public Mos6502TickResult Tick(bool rdyHigh, bool aecHigh) => Mos6502TickResult.Advanced;
        public void SetIrq(bool asserted) { }
        public void SetNmiPinHigh(bool high) { }
    }

    private sealed class Board
    {
        public byte[] Ram { get; } = new byte[0x10000];
        public byte[] ColorRam { get; } = new byte[0x400];
        public byte[] Regs { get; } = new byte[0x40];
        public C64VicIIRegisters Registers { get; } = new();
        public C64VicIIPalRasterScheduler Scheduler { get; }

        public Board()
        {
            var host = new C64CycleHost(new IdleCpu(), new Memory(Ram, ColorRam));
            Scheduler = new C64VicIIPalRasterScheduler(host, 0, 0x0400, 0x1000,
                d011: 0x1B, d016: 0x08, profile: C64VicIITimingProfile.Pal6569, registers: Registers, dynamicBases: true);
        }

        /// <summary>Zapis przed pierwszym taktem (bez kontekstu cyklu zapis obowiazuje od razu).</summary>
        public void Set(int register, byte value)
        {
            Regs[register] = value;
            Registers.Write((ushort)register, value);
        }

        /// <summary>Stabilna konfiguracja: tekst 40x25, DEN, YSCROLL=3 (pierwsza linia tekstu na rastrze $33), baza ekranu $0400, znakow $1000.</summary>
        public void Defaults()
        {
            Set(0x11, 0x1B);
            Set(0x16, 0x08);
            Set(0x18, 0x14);
            Set(0x20, 0x06);
            Set(0x21, 0x00);
            Set(0x22, 0x02);
            Set(0x23, 0x03);
            Set(0x24, 0x04);
        }

        public C64VicIIFrame Render() => C64VicIIFrameRenderer.Render(Scheduler, Registers, C64VicIIBorderGeometry.Pal6569);
    }

    // ---------------------------------------------------------------- wzorzec (niezalezny renderer z opisu VIC-II)

    /// <summary>Indeks koloru piksela okna wedlug opisu VIC-II. (x, y): okno 320 x wysokosc; ramka (CSEL=0) i ostatnie linie RSEL=0 uwzgledniane.</summary>
    private static byte Expected(byte[] ram, byte[] colorRam, byte[] regs, Mode mode, int x, int y)
    {
        var d11 = regs[0x11];
        var d16 = regs[0x16];
        var d18 = regs[0x18];
        var rows25 = (d11 & 0x08) != 0;
        var columns40 = (d16 & 0x08) != 0;
        var border = (byte)(regs[0x20] & 0x0F);
        // CSEL=0: 38 kolumn, okno 304 px (X 31-334 wzgledem 24-343): border wchodzi 7 px z lewej i 9 px z prawej
        if (!columns40 && (x < 7 || x >= 311)) return border;

        var dataY = rows25 ? y : y + 4; // RSEL=0: okno zaczyna sie 4 linie pozniej i konczy 4 linie wczesniej
        var cellRow = dataY / 8;
        var line = dataY % 8;
        var column = x / 8;
        var bit = x % 8;
        var cell = cellRow * 40 + column;
        var screen = ((d18 >> 4) & 0x0F) * 0x400;
        var chars = ((d18 >> 1) & 0x07) * 0x800;
        var bitmap = ((d18 >> 3) & 0x01) * 0x2000;
        var colour = (byte)(colorRam[cell] & 0x0F);
        var background0 = (byte)(regs[0x21] & 0x0F);

        switch (mode)
        {
            case Mode.InvalidEcmBitmap:
            case Mode.InvalidEcmMulticolor:
                return 0;

            case Mode.StandardBitmap:
            {
                var screenByte = ram[(screen + cell) & 0xFFFF];
                var bits = ram[(bitmap + cell * 8 + line) & 0xFFFF];
                var set = ((bits >> (7 - bit)) & 1) != 0;
                return (byte)(set ? screenByte >> 4 : screenByte & 0x0F);
            }

            case Mode.MulticolorBitmap:
            {
                var screenByte = ram[(screen + cell) & 0xFFFF];
                var bits = ram[(bitmap + cell * 8 + line) & 0xFFFF];
                var pair = (bits >> (6 - 2 * (bit / 2))) & 3;
                return pair switch
                {
                    0 => background0,
                    1 => (byte)(screenByte >> 4),
                    2 => (byte)(screenByte & 0x0F),
                    _ => colour,
                };
            }

            case Mode.MulticolorText when (colour & 0x08) != 0:
            {
                var code = ram[(screen + cell) & 0xFFFF];
                var glyph = ram[(chars + code * 8 + line) & 0xFFFF];
                var pair = (glyph >> (6 - 2 * (bit / 2))) & 3;
                return pair switch
                {
                    0 => background0,
                    1 => (byte)(regs[0x22] & 0x0F),
                    2 => (byte)(regs[0x23] & 0x0F),
                    _ => (byte)(colour & 0x07),
                };
            }

            case Mode.Ecm:
            {
                var code = ram[(screen + cell) & 0xFFFF];
                var background = regs[0x21 + (code >> 6)] & 0x0F;
                var glyph = ram[(chars + (code & 0x3F) * 8 + line) & 0xFFFF];
                return (byte)((((glyph >> (7 - bit)) & 1) != 0) ? colour : background);
            }

            default:
            {
                // standard text, a takze multicolor text z kolorem bez bitu 3 (tryb hires dla komorki)
                var code = ram[(screen + cell) & 0xFFFF];
                var glyph = ram[(chars + code * 8 + line) & 0xFFFF];
                return (byte)((((glyph >> (7 - bit)) & 1) != 0) ? colour : background0);
            }
        }
    }

    private static bool WindowMatches(C64VicIIFrame frame, byte[] ram, byte[] colorRam, byte[] regs, Mode mode, out string firstDifference)
    {
        firstDifference = string.Empty;
        for (var y = 0; y < frame.Height; y++)
        for (var x = 0; x < frame.Width; x++)
        {
            var expected = Expected(ram, colorRam, regs, mode, x, y);
            var actual = frame[x, y].Index;
            if (actual != expected)
            {
                firstDifference = $"piksel ({x}, {y}) uklad={actual} wzorzec={expected}";
                return false;
            }
        }
        return true;
    }

    // ---------------------------------------------------------------- (a) roznicowe

    [Theory]
    [InlineData(Mode.StandardText)]
    [InlineData(Mode.MulticolorText)]
    [InlineData(Mode.Ecm)]
    [InlineData(Mode.StandardBitmap)]
    [InlineData(Mode.MulticolorBitmap)]
    [InlineData(Mode.InvalidEcmBitmap)]
    [InlineData(Mode.InvalidEcmMulticolor)]
    public void Modes_ShouldMatchReference(Mode mode)
    {
        var failures = new List<string>();
        for (var seed = 0; seed < Iterations; seed++)
        {
            var random = new Random(seed * 7919 + (int)mode * 977);
            var board = new Board();
            random.NextBytes(board.Ram);
            for (var i = 0; i < board.ColorRam.Length; i++) board.ColorRam[i] = (byte)random.Next(16);

            var rows25 = random.Next(3) != 0;
            var columns40 = random.Next(3) != 0;
            var ecm = mode is Mode.Ecm or Mode.InvalidEcmBitmap or Mode.InvalidEcmMulticolor;
            var bitmap = mode is Mode.StandardBitmap or Mode.MulticolorBitmap or Mode.InvalidEcmBitmap;
            var multicolor = mode is Mode.MulticolorText or Mode.MulticolorBitmap or Mode.InvalidEcmMulticolor;
            var d11 = (byte)(0x10 | 0x03 | (rows25 ? 0x08 : 0) | (ecm ? 0x40 : 0) | (bitmap ? 0x20 : 0));
            var d16 = (byte)(0x00 | (columns40 ? 0x08 : 0) | (multicolor ? 0x10 : 0));
            board.Set(0x11, d11);
            board.Set(0x16, d16);
            board.Set(0x18, (byte)random.Next(0x100));
            for (var register = 0x20; register <= 0x24; register++) board.Set(register, (byte)random.Next(0x10));

            var frame = board.Render();
            if (WindowMatches(frame, board.Ram, board.ColorRam, board.Regs, mode, out var difference)) continue;
            failures.Add($"seed {seed}: {difference}; $D011=0x{d11:X2} $D016=0x{d16:X2} $D018=0x{board.Regs[0x18]:X2} okno={frame.Width}x{frame.Height}");
        }

        foreach (var failure in failures.Take(5)) output.WriteLine($"[{mode}] {failure}");
        Assert.True(failures.Count == 0, $"[{mode}] {failures.Count}/{Iterations} przebiegow rozni sie od wzorca; pierwszy: {failures.FirstOrDefault()}");
    }

    // ---------------------------------------------------------------- (b) geometria

    [Fact]
    public void Geometry_PalProfileAndWindowSize()
    {
        var profile = C64VicIITimingProfile.Pal6569;
        profile.CyclesPerLine.Should().Be(63);
        profile.LinesPerFrame.Should().Be(312);
        C64VicIIFrameRenderer.WindowWidth.Should().Be(320);
        C64VicIIFrameRenderer.WindowHeight25Rows.Should().Be(200);
        C64VicIIFrameRenderer.WindowHeight24Rows.Should().Be(192);
        C64VicIIFrameRenderer.VisibleWidth.Should().Be(384);
        C64VicIIFrameRenderer.VisibleHeight.Should().Be(272);
    }

    [Fact]
    public void Geometry_Rsel_ShouldSelect25Or24Rows()
    {
        var board25 = new Board();
        board25.Defaults();
        var frame25 = board25.Render();
        frame25.Width.Should().Be(320);
        frame25.Height.Should().Be(200);

        var board24 = new Board();
        board24.Defaults();
        board24.Set(0x11, 0x13);            // RSEL=0
        var frame24 = board24.Render();
        frame24.Width.Should().Be(320);
        frame24.Height.Should().Be(192);
    }

    // ---------------------------------------------------------------- (b) punktowe: tekst

    [Fact]
    public void StandardText_CornersAndLastCell_ShouldMatchExpectedPixels()
    {
        var board = new Board();
        board.Defaults();
        var random = new Random(1);
        random.NextBytes(board.Ram);
        for (var i = 0; i < board.ColorRam.Length; i++) board.ColorRam[i] = 0x01;
        for (var line = 0; line < 8; line++) board.Ram[0x1000 + 8 + line] = 0x80;     // znak 1: lewy piksel
        for (var line = 0; line < 8; line++) board.Ram[0x1000 + 16 + line] = 0x00;    // znak 2
        board.Ram[0x1000 + 16 + 7] = 0x01;                                            // znak 2: prawy dolny piksel
        board.Ram[0x0400] = 1;
        board.ColorRam[0] = 5;
        board.Ram[0x0400 + 24 * 40 + 39] = 2;
        board.ColorRam[24 * 40 + 39] = 6;

        var frame = board.Render();

        frame[0, 0].Index.Should().Be(5, "lewy gorny piksel znaku 1 w kolorze z kolor RAM");
        frame[1, 0].Index.Should().Be(0, "tlo $D021");
        frame[319, 199].Index.Should().Be(6, "ostatni piksel ostatniej komorki");
        frame[318, 199].Index.Should().Be(0);
    }

    [Fact]
    public void StandardText_ShouldUseColourRamLowFourBits()
    {
        var board = new Board();
        board.Defaults();
        board.Set(0x21, 0x0C);
        board.Ram[0x1000 + 8] = 0x80;
        board.Ram[0x0400] = 1;
        board.ColorRam[0] = 0x0F;      // bit 3 ustawiony, ale tryb MC wylaczony w $D016: hires, kolor 15

        var frame = board.Render();

        frame[0, 0].Index.Should().Be(0x0F);
        frame[1, 0].Index.Should().Be(0x0C);
    }

    [Fact]
    public void MulticolorText_PairsShouldUseDocumentedSources()
    {
        var board = new Board();
        board.Defaults();
        board.Set(0x16, 0x18);                 // MCM=1, CSEL=1
        board.Set(0x22, 0x03);
        board.Set(0x23, 0x04);
        board.Ram[0x1000 + 8] = 0x1B;          // pary 00 01 10 11
        board.Ram[0x0400] = 1;
        board.ColorRam[0] = 0x08 | 0x05;       // bit 3: MC dla komorki, kolor 11 = 5

        var frame = board.Render();

        frame[0, 0].Index.Should().Be(0, "00 = $D021");
        frame[2, 0].Index.Should().Be(3, "01 = $D022");
        frame[4, 0].Index.Should().Be(4, "10 = $D023");
        frame[6, 0].Index.Should().Be(5, "11 = kolor RAM (3 dolne bity)");
    }

    [Fact]
    public void MulticolorText_ColourRamBit3Clear_ShouldFallBackToHires()
    {
        var board = new Board();
        board.Defaults();
        board.Set(0x16, 0x18);
        board.Set(0x22, 0x03);
        board.Ram[0x1000 + 8] = 0x80;
        board.Ram[0x0400] = 1;
        board.ColorRam[0] = 0x05;              // bit 3 = 0: komorka hires

        var frame = board.Render();

        frame[0, 0].Index.Should().Be(5);
        frame[1, 0].Index.Should().Be(0);
    }

    [Fact]
    public void Ecm_BackgroundFromCodeBits67_AndGlyphMaskedTo6Bits()
    {
        var board = new Board();
        board.Defaults();
        board.Set(0x11, 0x5B);                 // ECM=1, DEN, RSEL, YSCROLL=3
        board.Ram[0x1000 + 1 * 8] = 0x80;      // glif 1
        board.Ram[0x1000 + 0x41 * 8] = 0x00;   // glif 0x41 (bity 7-6 kodu, nie znak): pusty
        board.Ram[0x0400] = 0x41;              // kod 0x41: tlo $D022, znak 1 (6 bitow)
        board.ColorRam[0] = 0x07;

        var frame = board.Render();

        frame[0, 0].Index.Should().Be(7, "piksel ustawiony = kolor znaku");
        frame[1, 0].Index.Should().Be(2, "tlo = $D022 wybrane bitami 7-6 kodu");
    }

    [Fact]
    public void Csel_Off_ShouldShowBorderColourInEightPixelsOnEachSide()
    {
        var board = new Board();
        board.Defaults();
        board.Set(0x16, 0x00);                 // CSEL=0: 38 kolumn
        board.Ram[0x1000 + 8] = 0xFF;          // znak 1 pelny w linii 0
        board.Ram[0x0400] = 1;
        board.ColorRam[0] = 0x07;

        var frame = board.Render();

        frame[6, 0].Index.Should().Be(6, "7 px ramki z lewej (kolor $D020), okno 38 kolumn zaczyna sie od X=31");
        frame[7, 0].Index.Should().Be(7, "pierwszy piksel okna 38 kolumn");
        frame[310, 0].Index.Should().Be(0, "ostatnia kolumna okna 38 kolumn: komorka 38 bez wzoru = tlo");
        frame[311, 0].Index.Should().Be(6, "9 px ramki z prawej");
    }

    [Fact]
    public void Rsel_Off_ShouldHideFourFirstAndLastLines()
    {
        var board = new Board();
        board.Defaults();
        board.Set(0x11, 0x13);                 // RSEL=0
        board.Ram[0x1000 + 4] = 0x80;          // znak 0 linia 4 (pierwsza widoczna), piksel 0
        board.ColorRam[0] = 0x07;
        board.Ram[0x0400] = 0;

        var frame = board.Render();

        frame[0, 0].Index.Should().Be(7, "wiersz 0 okna to linia 4 wiersza tekstu");
    }

    // ---------------------------------------------------------------- (b) punktowe: bitmapa

    [Fact]
    public void StandardBitmap_ShouldUseUpperNibbleForSetBitsAndLowerForClear()
    {
        var board = new Board();
        board.Defaults();
        board.Set(0x11, 0x3B);                 // BMM=1
        board.Set(0x18, 0x08);                 // bitmapa $2000, ekran $0000
        board.Ram[0x2000] = 0x80;
        board.Ram[0x0000] = 0x3A;              // gorny nibble 3 (bit 1), dolny A (bit 0)
        board.Ram[0x0000 + 24 * 40 + 39] = 0x3A; // ostatnia komorka: ekran
        board.Ram[0x2000 + (24 * 40 + 39) * 8 + 7] = 0x80; // ostatnia komorka, linia 7: piksel 0 ustawiony

        var frame = board.Render();

        frame[0, 0].Index.Should().Be(3);
        frame[1, 0].Index.Should().Be(0x0A);
        frame[312, 199].Index.Should().Be(3, "ostatnia komorka, linia 7, piksel 0 = bit 1 = gorny nibble");
        frame[319, 199].Index.Should().Be(0x0A, "ostatni piksel ostatniej komorki = bit 0");
    }

    [Fact]
    public void MulticolorBitmap_ShouldUseDocumentedPairSources()
    {
        var board = new Board();
        board.Defaults();
        board.Set(0x11, 0x3B);
        board.Set(0x16, 0x18);
        board.Set(0x18, 0x08);
        board.Set(0x21, 0x0F);
        board.Ram[0x2000] = 0x1B;              // pary 00 01 10 11
        board.Ram[0x0000] = 0x52;              // 01 = 5, 10 = 2
        board.ColorRam[0] = 0x09;              // 11 = kolor RAM

        var frame = board.Render();

        frame[0, 0].Index.Should().Be(0x0F);
        frame[2, 0].Index.Should().Be(5);
        frame[4, 0].Index.Should().Be(2);
        frame[6, 0].Index.Should().Be(9);
    }

    [Theory]
    [InlineData(0x7B, 0x08)] // ECM + BMM
    [InlineData(0x5B, 0x18)] // ECM + MCM
    public void InvalidModes_ShouldRenderBlack(int d11, int d16)
    {
        var board = new Board();
        board.Defaults();
        board.Set(0x11, (byte)d11);
        board.Set(0x16, (byte)d16);
        board.Set(0x21, 0x0E);
        board.Ram[0x0400] = 0xFF;
        board.ColorRam[0] = 0x07;

        var frame = board.Render();

        frame[0, 0].Index.Should().Be(0, "tryb nieprawidlowy = czarny");
        frame[160, 100].Index.Should().Be(0);
    }

    // ---------------------------------------------------------------- (b) punktowe: sprite'y i kolizje (wyodrebnione)

    /// <summary>
    /// Sprite hires: wzor pierwszego bajtu 0x80 w kazdej linii, X=24 (lewa krawedz okna), Y: pierwsza linia wedlug modulu (Y+1, jak w
    /// istniejacych testach VicIISpriteTests). Asercja na zbior linii: 21 kolejnych wierszy.
    /// </summary>
    [Fact]
    public void Sprite_HiresColumnAndLineCount_ShouldMatchSpriteGeometry()
    {
        var board = new Board();
        board.Defaults();
        const int pointer = 0x80;
        board.Ram[0x0400 + 0x3F8] = pointer;
        for (var i = 0; i < 63; i++) board.Ram[pointer * 64 + i] = 0x80;
        board.Set(0x00, 24);                   // X sprite 0
        board.Set(0x01, 0x40);                 // Y sprite 0
        board.Set(0x27, 0x02);
        board.Set(0x15, 0x01);                 // sprite 0 wlaczony

        var frame = board.Render();

        var lines = Enumerable.Range(0, frame.Height).Where(y => frame[0, y].Index == 2).ToArray();
        lines.Length.Should().Be(21);
        lines[^1].Should().Be(lines[0] + 20);
        frame[1, lines[0]].Index.Should().Be(0, "dot 1 nie ma w bicie 0x80");
    }

    [Fact]
    public void Sprite_BehindForeground_ShouldKeepTextAndReportDataCollision()
    {
        var board = new Board();
        board.Defaults();
        const int pointer = 0x80;
        board.Ram[0x0400 + 0x3F8] = pointer;
        for (var i = 0; i < 63; i++) board.Ram[pointer * 64 + i] = 0x80;
        board.Ram[0x1000 + 8] = 0x80;          // znak 1: piksel (0,0) pierwszego planu
        board.Ram[0x0400] = 1;
        board.ColorRam[0] = 0x07;
        board.Set(0x00, 24);
        board.Set(0x01, 0x32);                 // pierwsza linia sprite'a = wiersz 0 okna
        board.Set(0x27, 0x02);
        board.Set(0x15, 0x01);
        board.Set(0x1B, 0x01);                 // sprite 0 za tekstem

        var frame = board.Render();

        frame[0, 0].Index.Should().Be(7, "tekst za sprite'em");
        frame.SpriteDataCollisions.Should().Be(0x01, "kolizja sprite-grafika mimo priorytetu");
    }

    // ---------------------------------------------------------------- (b) skrajne rejestry

    [Fact]
    public void ExtremeRegisters_ShouldRenderWindowWithoutFailure()
    {
        var board = new Board();
        board.Defaults();
        var random = new Random(77);
        random.NextBytes(board.Ram);
        board.Set(0x18, 0xFF);                 // ekran $0C00, znaki $3800, bitmapa $2000
        board.Set(0x11, 0x3F);                 // BMM, ECM, DEN, RSEL, YSCROLL 7 (ECM+BMM = nieprawidlowy)
        board.Set(0x16, 0x1F);
        var frame = board.Render();
        frame.Width.Should().Be(320);
        frame.Height.Should().Be(200);
    }
}
