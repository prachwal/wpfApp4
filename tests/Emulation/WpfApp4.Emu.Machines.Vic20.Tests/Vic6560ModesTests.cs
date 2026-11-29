using WpfApp4.Emu.Devices.Vic6560;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Vic20.Tests;

/// <summary>
/// VIC-I 6560/6561 (VIC-20): tryby renderu tekstowego (standard, odwrocony, multicolor), kolory z $900E/$900F i pamieci koloru,
/// geometria klatki PAL/NTSC, skrajne wartosci rejestrow. Oczekiwane wartosci z opisu VIC-I (VIC-20 Programmer's Reference / datasheet 6560/6561):
/// $9000 origin X, $9001 origin Y, $9002 bity 6-0 kolumny + bit 7 = A9 macierzy ekranu, $9003 bity 6-1 wiersze + bit 0 wysokosc znaku,
/// $9005 bity 7-4 = A10-A13 ekranu, bity 3-0 = A10-A13 generatora znakow, $900E bity 7-4 = kolor pomocniczy, bity 3-0 = glosnosc,
/// $900F bity 7-4 = kolor tla/ekranu, bit 3 = 0 odwraca ekran, bity 2-0 = ramka.
/// Multicolor (bit 3 koloru z pamieci koloru): pary bitow 00 = tlo, 01 = ramka, 10 = kolor znaku (3 dolne bity koloru), 11 = pomocniczy.
/// Kolor komorki ma 4 bity: wartosci 0-7 to kolory znaku, bit 3 wlacza multicolor.
/// Klatka renderowana jest tylko z obszaru znakow (bez ramki i bez origin – patrz komentarz w <see cref="Vic6560.RenderFrame"/>).
/// </summary>
public sealed class Vic6560ModesTests(ITestOutputHelper output)
{
    private const int Iterations = 40;

    // Paleta VIC-20 (ARGB) z opisu VIC-I – kopia niezalezna od implementacji.
    private static readonly uint[] DatasheetPalette =
    [
        0xFF000000, 0xFFFFFFFF, 0xFF782922, 0xFF87D6DD, 0xFFAA5FB6, 0xFF55A049, 0xFF40318D, 0xFFBFCE72,
        0xFFAA7449, 0xFFEAB489, 0xFFB86962, 0xFFC7FFFF, 0xFFEA9FF6, 0xFF94E089, 0xFF8071CC, 0xFFFFFFB2,
    ];

    // ---------------------------------------------------------------- pomocnicze

    /// <summary>Plansza: 16K pamieci VIC (adresy 14-bitowe) i 1K pamieci koloru, z jednym ukladem.</summary>
    private sealed class Board
    {
        public byte[] Memory { get; } = new byte[0x4000];
        public byte[] Color { get; } = new byte[0x400];
        public Vic6560 Vic { get; }

        public Board(Vic6560Standard standard = Vic6560Standard.Pal) =>
            Vic = new Vic6560(address => Memory[address & 0x3FFF], address => Color[address & 0x3FF], standard);

        /// <summary>Ustawia rejestry: kolumny/wiersze (wysokosc 8), macierz ekranu i generator znakow (adresy VIC, wyrownane do 1K / 512 dla A9).</summary>
        public void Layout(int columns, int rows, int screen, int chars, byte border = 0, byte screenColor = 0, bool normal = true, byte aux = 0, byte volume = 0)
        {
            Vic.Write(0x02, (byte)((columns & 0x7F) | ((screen >> 9) & 1) << 7));
            Vic.Write(0x03, (byte)((rows & 0x3F) << 1));
            Vic.Write(0x05, (byte)((((screen >> 10) & 0x0F) << 4) | ((chars >> 10) & 0x0F)));
            Vic.Write(0x0E, (byte)(((aux & 0x0F) << 4) | (volume & 0x0F)));
            Vic.Write(0x0F, (byte)(((screenColor & 0x0F) << 4) | (normal ? 0x08 : 0) | (border & 0x07)));
        }

        /// <summary>Wpisuje wzor znaku (8 bajtow) pod kodem <paramref name="code"/> w generatorze o bazie <paramref name="chars"/>.</summary>
        public void Glyph(int chars, int code, params byte[] lines)
        {
            for (var line = 0; line < 8; line++) Memory[(chars + code * 8 + line) & 0x3FFF] = lines[line];
        }

        public void Cell(int screen, int row, int column, int columns, byte code, byte color)
        {
            var pos = screen + row * columns + column;
            Memory[pos & 0x3FFF] = code;
            Color[pos & 0x3FF] = color;
        }
    }

    private static uint[] Render(Vic6560 vic)
    {
        vic.RenderFrame();
        return vic.FrameBuffer.ToArray();
    }

    private static uint Pixel(uint[] frame, int width, int x, int y) => frame[y * width + x];

    // Typowy ekran VIC-20: 22x23 znaki, macierz $0400, generator $0800 (w kodzie VIC: adres VIC, nie CPU).
    private const int Screen = 0x0400, Chars = 0x0800;

    // ---------------------------------------------------------------- wzorzec (niezalezny renderer)

    /// <summary>
    /// Naiwny renderer VIC-I wprost z opisu: dla kazdej komorki kod z macierzy, kolor z pamieci koloru pod ta sama pozycja adresu (10 bitow),
    /// dekodowanie trybu z bitu 3 koloru, tryb odwrocony z bitu 3 $900F, wiersze po 8 linii, bez ramki.
    /// </summary>
    private static (int Width, int Height, uint[] Frame) Reference(byte[] memory, byte[] colorRam, int columns, int rows, int screen, int chars, byte r0F, byte r0E)
    {
        var width = columns * 8;
        var height = rows * 8;
        var frame = new uint[width * height];
        var background = DatasheetPalette[r0F >> 4];
        var border = DatasheetPalette[r0F & 7];
        var auxiliary = DatasheetPalette[r0E >> 4];
        var reverse = (r0F & 0x08) == 0;

        for (var row = 0; row < rows; row++)
        for (var column = 0; column < columns; column++)
        {
            var address = screen + row * columns + column;
            var code = memory[address & 0x3FFF];
            var color = colorRam[address & 0x3FF];
            var foreground = DatasheetPalette[color & 7];
            var multicolor = (color & 8) != 0;
            for (var line = 0; line < 8; line++)
            {
                var bits = memory[(chars + code * 8 + line) & 0x3FFF];
                var y = row * 8 + line;
                for (var bit = 0; bit < 8; bit++)
                {
                    uint value;
                    if (multicolor)
                    {
                        // pary bitow: bit 7-6 = piksele 0-1 itd.; kazda para to dwa piksele o tej samej barwie
                        var pair = (bits >> (6 - (bit / 2) * 2)) & 3;
                        value = pair switch { 0 => background, 1 => border, 2 => foreground, _ => auxiliary };
                    }
                    else
                    {
                        var on = ((bits >> (7 - bit)) & 1) == 1;
                        value = (on ^ reverse) ? foreground : background;
                    }
                    frame[y * width + column * 8 + bit] = value;
                }
            }
        }
        return (width, height, frame);
    }

    // ---------------------------------------------------------------- (a) test roznicowy

    [Fact] public void Standard_ShouldMatchReference() => CompareRandom("standard", colorMode: 0, reverse: null);

    [Fact] public void Standard_Reversed_ShouldMatchReference() => CompareRandom("reverse", colorMode: 0, reverse: true);

    [Fact] public void Multicolor_ShouldMatchReference() => CompareRandom("multicolor", colorMode: 1, reverse: null);

    [Fact] public void Mixed_StandardAndMulticolorCells_ShouldMatchReference() => CompareRandom("mixed", colorMode: 2, reverse: null);

    private void CompareRandom(string mode, int colorMode, bool? reverse)
    {
        var failures = new List<string>();
        for (var seed = 0; seed < Iterations; seed++)
        {
            var random = new Random(seed * 7919 + colorMode * 101 + (reverse == true ? 17 : 0));
            var board = new Board(random.Next(2) == 0 ? Vic6560Standard.Pal : Vic6560Standard.Ntsc);
            random.NextBytes(board.Memory);
            var columns = 1 + random.Next(40);
            var rows = 1 + random.Next(30);
            var screen = random.Next(0x80) << 9;      // macierz wyrownana do 512 (A9 z $9002)
            var chars = random.Next(0x10) << 10;      // generator wyrownany do 1K
            var r0F = (byte)random.Next(0x100);
            if (reverse.HasValue) r0F = (byte)((r0F & ~0x08) | (reverse.Value ? 0 : 0x08));
            var r0E = (byte)random.Next(0x100);
            board.Layout(columns, rows, screen, chars, border: 0, normal: false);
            board.Vic.Write(0x0F, r0F);
            board.Vic.Write(0x0E, r0E);
            board.Vic.Write(0x00, (byte)random.Next(0x100));
            board.Vic.Write(0x01, (byte)random.Next(0x100));
            for (var i = 0; i < board.Color.Length; i++)
            {
                var nibble = random.Next(16);
                board.Color[i] = (byte)(colorMode switch { 0 => nibble & 7, 1 => nibble | 8, _ => nibble });
            }

            var expected = Reference(board.Memory, board.Color, columns, rows, screen, chars, r0F, r0E);
            var actual = Render(board.Vic);

            Assert.Equal(expected.Width, board.Vic.FrameWidth);
            Assert.Equal(expected.Height, board.Vic.FrameHeight);
            var at = -1;
            for (var i = 0; i < actual.Length && at < 0; i++)
                if (actual[i] != expected.Frame[i]) at = i;
            if (at >= 0)
            {
                failures.Add($"seed {seed}: piksel ({at % expected.Width}, {at / expected.Width}) uklad=0x{actual[at]:X8} wzorzec=0x{expected.Frame[at]:X8} " +
                             $"kolumny={columns} wiersze={rows} ekran=0x{screen:X4} znaki=0x{chars:X4} $900E=0x{r0E:X2} $900F=0x{r0F:X2}");
            }
        }

        foreach (var failure in failures.Take(5)) output.WriteLine($"[{mode}] {failure}");
        Assert.True(failures.Count == 0, $"[{mode}] {failures.Count}/{Iterations} przebiegow rozni sie od wzorca; pierwszy: {failures.FirstOrDefault()}");
    }

    // ---------------------------------------------------------------- (b) testy punktowe: paleta

    [Fact]
    public void Palette_ShouldMatchVic20Colors()
    {
        Vic6560.Palette.Should().HaveCount(16);
        Vic6560.Palette.Should().Equal(DatasheetPalette);
    }

    // ---------------------------------------------------------------- (b) standard: geometria, wzor, rogi

    [Fact]
    public void Standard_DefaultScreen_ShouldBe176x184()
    {
        var board = new Board();
        board.Layout(22, 23, Screen, Chars);

        Render(board.Vic);

        board.Vic.FrameWidth.Should().Be(176, "22 kolumny x 8");
        board.Vic.FrameHeight.Should().Be(184, "23 wiersze x 8");
        board.Vic.FrameBuffer.Length.Should().Be(176 * 184);
    }

    [Fact]
    public void Standard_TopLeftCell_ShouldDrawForegroundWhereBitIsSet()
    {
        var board = new Board();
        board.Layout(22, 23, Screen, Chars, screenColor: 6, border: 3);
        board.Glyph(Chars, 1, 0x80, 0, 0, 0, 0, 0, 0, 0x01);
        board.Cell(Screen, 0, 0, 22, code: 1, color: 2);

        var frame = Render(board.Vic);

        Pixel(frame, 176, 0, 0).Should().Be(DatasheetPalette[2], "bit 7 wzoru = piksel znaku w kolorze z pamieci koloru");
        Pixel(frame, 176, 1, 0).Should().Be(DatasheetPalette[6], "bit 6 wyzerowany = tlo ($900F, kolor 6)");
        Pixel(frame, 176, 7, 7).Should().Be(DatasheetPalette[2], "bit 0 ostatniej linii = prawy dolny piksel komorki");
        Pixel(frame, 176, 6, 7).Should().Be(DatasheetPalette[6]);
    }

    [Fact]
    public void Standard_LastCell_ShouldBeRenderedInBottomRightCorner()
    {
        var board = new Board();
        board.Layout(22, 23, Screen, Chars, screenColor: 0);
        var last = 22 * 23 - 1;
        board.Glyph(Chars, 0x55, 0, 0, 0, 0, 0, 0, 0, 0x01);
        board.Memory[(Screen + last) & 0x3FFF] = 0x55;
        board.Color[(Screen + last) & 0x3FF] = 1;

        var frame = Render(board.Vic);

        Pixel(frame, 176, 175, 183).Should().Be(DatasheetPalette[1], "ostatni piksel ostatniej komorki");
        Pixel(frame, 176, 174, 183).Should().Be(DatasheetPalette[0]);
    }

    [Fact]
    public void Standard_CenterCell_ShouldPlaceBitAtExpectedPixel()
    {
        var board = new Board();
        board.Layout(22, 23, Screen, Chars, screenColor: 0);
        board.Glyph(Chars, 0x20, 0, 0, 0, 0x10, 0, 0, 0, 0);
        // komorka (11, 11) -> piksel w kolumnie 11*8+3 i wierszu 11*8+3 (bit 4 wzoru = pozycja 3)
        board.Cell(Screen, 11, 11, 22, code: 0x20, color: 7);

        var frame = Render(board.Vic);

        Pixel(frame, 176, 91, 91).Should().Be(DatasheetPalette[7]);
        Pixel(frame, 176, 90, 91).Should().Be(DatasheetPalette[0]);
    }

    [Fact]
    public void Standard_ColorNibble_ShouldUseLowThreeBits()
    {
        var board = new Board();
        board.Layout(22, 23, Screen, Chars, screenColor: 0);
        board.Glyph(Chars, 3, 0x80, 0, 0, 0, 0, 0, 0, 0);
        board.Cell(Screen, 0, 0, 22, code: 3, color: 0x05); // bit 3 = 0 -> standard, kolor 5

        var frame = Render(board.Vic);

        Pixel(frame, 176, 0, 0).Should().Be(DatasheetPalette[5]);
    }

    [Fact]
    public void Standard_ReverseMode_ShouldInvertForegroundAndBackground()
    {
        var board = new Board();
        board.Layout(22, 23, Screen, Chars, screenColor: 2, normal: false);
        board.Glyph(Chars, 1, 0x80, 0, 0, 0, 0, 0, 0, 0);
        board.Cell(Screen, 0, 0, 22, code: 1, color: 1);

        var frame = Render(board.Vic);

        Pixel(frame, 176, 0, 0).Should().Be(DatasheetPalette[2], "bit ustawiony w odwroconym trybie = tlo ($900F, kolor 2)");
        Pixel(frame, 176, 1, 0).Should().Be(DatasheetPalette[1], "bit wyzerowany w odwroconym trybie = kolor znaku");
    }

    [Fact]
    public void Standard_ScreenMatrixA9_ShouldSelectUpperHalfOf512Bytes()
    {
        var board = new Board();
        board.Layout(22, 23, 0x0200, Chars, screenColor: 0); // A9 = 1 przez $9002 bit 7
        board.Glyph(Chars, 0x10, 0x80, 0, 0, 0, 0, 0, 0, 0);
        board.Cell(0x0200, 0, 0, 22, code: 0x10, color: 4);

        var frame = Render(board.Vic);

        Pixel(frame, 176, 0, 0).Should().Be(DatasheetPalette[4]);
    }

    [Fact]
    public void CharGenerator_NibbleFifteen_ShouldMapTo3C00()
    {
        var board = new Board();
        board.Layout(22, 23, Screen, 0x3C00, screenColor: 0);
        board.Glyph(0x3C00, 0, 0x80, 0, 0, 0, 0, 0, 0, 0);
        board.Cell(Screen, 0, 0, 22, code: 0, color: 6);

        var frame = Render(board.Vic);

        Pixel(frame, 176, 0, 0).Should().Be(DatasheetPalette[6]);
    }

    // ---------------------------------------------------------------- (b) multicolor

    [Fact]
    public void Multicolor_PairsShouldSelectBackgroundBorderCharacterAndAuxiliary()
    {
        var board = new Board();
        board.Layout(22, 23, Screen, Chars, screenColor: 0xA, border: 0x3, aux: 0x9);
        board.Glyph(Chars, 1, 0x1B, 0, 0, 0, 0, 0, 0, 0); // 00 01 10 11 w pierwszym bajcie linii 0
        board.Cell(Screen, 0, 0, 22, code: 1, color: 0x08 | 0x02);

        var frame = Render(board.Vic);

        Pixel(frame, 176, 0, 0).Should().Be(DatasheetPalette[0xA], "para 00 = tlo ($900F bity 7-4)");
        Pixel(frame, 176, 1, 0).Should().Be(DatasheetPalette[0xA]);
        Pixel(frame, 176, 2, 0).Should().Be(DatasheetPalette[0x3], "para 01 = ramka ($900F bity 2-0)");
        Pixel(frame, 176, 3, 0).Should().Be(DatasheetPalette[0x3]);
        Pixel(frame, 176, 4, 0).Should().Be(DatasheetPalette[0x2], "para 10 = kolor znaku z pamieci koloru");
        Pixel(frame, 176, 5, 0).Should().Be(DatasheetPalette[0x2]);
        Pixel(frame, 176, 6, 0).Should().Be(DatasheetPalette[0x9], "para 11 = pomocniczy ($900E bity 7-4)");
        Pixel(frame, 176, 7, 0).Should().Be(DatasheetPalette[0x9]);
    }

    [Fact]
    public void Multicolor_CharacterColorShouldUseThreeLowBits()
    {
        var board = new Board();
        board.Layout(22, 23, Screen, Chars, screenColor: 0);
        board.Glyph(Chars, 1, 0xAA, 0, 0, 0, 0, 0, 0, 0); // same pary 10
        board.Cell(Screen, 0, 0, 22, code: 1, color: 0x0F); // 1111: bit 3 = multicolor, kolor znaku = 7

        var frame = Render(board.Vic);

        Pixel(frame, 176, 0, 0).Should().Be(DatasheetPalette[7]);
    }

    [Fact]
    public void Multicolor_SinglePixelPairs_ShouldBeDoubleWide()
    {
        var board = new Board();
        board.Layout(22, 23, Screen, Chars, screenColor: 0, border: 1);
        board.Glyph(Chars, 1, 0x40, 0, 0, 0, 0, 0, 0, 0); // para 01 na pikselach 0-1 (bity 7-6 = 01)
        board.Cell(Screen, 0, 0, 22, code: 1, color: 0x08);

        var frame = Render(board.Vic);

        Pixel(frame, 176, 0, 0).Should().Be(DatasheetPalette[1]);
        Pixel(frame, 176, 1, 0).Should().Be(DatasheetPalette[1], "kazda para zajmuje dwa piksele");
        Pixel(frame, 176, 2, 0).Should().Be(DatasheetPalette[0]);
    }

    // ---------------------------------------------------------------- (b) skrajne rejestry i geometria

    [Fact]
    public void ExtremeRegisters_Columns127Rows63_ShouldGive1016x504()
    {
        var board = new Board();
        board.Vic.Write(0x02, 0xFF); // 127 kolumn, A9 = 1
        board.Vic.Write(0x03, 0x7E); // 63 wiersze, wysokosc 8
        board.Vic.Write(0x0F, 0x08);

        Render(board.Vic);

        board.Vic.FrameWidth.Should().Be(1016);
        board.Vic.FrameHeight.Should().Be(63 * 8);
    }

    [Fact]
    public void ExtremeRegisters_DoubleHeightChars_ShouldDoubleFrameHeight()
    {
        var board = new Board();
        board.Layout(22, 23, Screen, Chars);
        board.Vic.Write(0x03, (byte)((23 << 1) | 1)); // bit 0: znaki 16 linii

        Render(board.Vic);

        board.Vic.FrameWidth.Should().Be(176);
        board.Vic.FrameHeight.Should().Be(23 * 16, "wysokosc znaku 16 linii (pikseli dla wzoru: nie testowane punktowo)");
    }

    [Fact]
    public void ExtremeRegisters_ZeroColumns_ShouldProduceEmptyFrameWithoutThrowing()
    {
        var board = new Board();
        board.Layout(0, 23, Screen, Chars);

        var frame = Render(board.Vic);

        board.Vic.FrameWidth.Should().Be(0);
        frame.Should().BeEmpty();
    }

    [Fact]
    public void Origin_ShouldNotChangeFrameSize()
    {
        var board = new Board();
        board.Layout(22, 23, Screen, Chars);
        board.Vic.Write(0x00, 0xFF); // origin X = 127 (maska 7 bitow)
        board.Vic.Write(0x01, 0xFF); // origin Y = 255

        Render(board.Vic);

        board.Vic.FrameWidth.Should().Be(176, "origin przesuwa obszar na ekranie, nie zmienia rozmiaru");
        board.Vic.FrameHeight.Should().Be(184);
    }

    [Theory]
    [InlineData(Vic6560Standard.Pal, 312, 71, 176, 184)]
    [InlineData(Vic6560Standard.Ntsc, 261, 65, 176, 184)]
    public void Frame_ShouldBeRenderedExactlyAtEndOfRasterFrame(Vic6560Standard standard, int lines, int cyclesPerLine, int width, int height)
    {
        var board = new Board(standard);
        board.Layout(22, 23, Screen, Chars);
        var frameCycles = (long)lines * cyclesPerLine;

        board.Vic.Advance(frameCycles - 1);
        board.Vic.FrameWidth.Should().Be(0, "klatka jeszcze sie nie skonczyla");

        board.Vic.Advance(1);
        board.Vic.FrameWidth.Should().Be(width);
        board.Vic.FrameHeight.Should().Be(height);
        board.Vic.RasterLine.Should().Be(0, "raster zawija sie po pelnej klatce");
    }

    [Fact]
    public void PalAndNtsc_ShouldUseTheSameCharacterGeometry()
    {
        var pal = new Board(Vic6560Standard.Pal);
        var ntsc = new Board(Vic6560Standard.Ntsc);
        pal.Layout(22, 23, Screen, Chars);
        ntsc.Layout(22, 23, Screen, Chars);
        pal.Glyph(Chars, 1, 0x80, 0, 0, 0, 0, 0, 0, 0);
        ntsc.Glyph(Chars, 1, 0x80, 0, 0, 0, 0, 0, 0, 0);
        pal.Cell(Screen, 0, 0, 22, 1, 1);
        ntsc.Cell(Screen, 0, 0, 22, 1, 1);

        var palFrame = Render(pal.Vic);
        var ntscFrame = Render(ntsc.Vic);

        palFrame.Should().Equal(ntscFrame, "standard wpływa na zegar i linie, nie na mapowanie znaków");
    }
}
