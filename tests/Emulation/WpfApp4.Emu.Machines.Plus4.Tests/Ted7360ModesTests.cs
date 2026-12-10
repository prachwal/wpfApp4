using WpfApp4.Emu.Machines.Plus4;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Plus4.Tests;

/// <summary>
/// TED 7360 (Plus/4, C16): tryby tekstowe (standard z odwroceniem, RVSDIS = 256 znakow, multicolor, ECM), bitmapa hires i multicolor,
/// ramka (CSEL/RSEL), paleta, geometria PAL/NTSC, zmiana koloru ramki w trakcie klatki.
/// Zrodla oczekiwan: opis TED w dokumentacji repo (cpu-vibe-010/docs/chips/ted-7360.md, tabela trybow: ECM/BMM/MCM/RVSDIS,
/// $FF06 DEN/RSEL/BMM/ECM, $FF07 CSEL/MCM/RVSDIS, $FF12 bity 3-5 = baza bitmapy, $FF13 bity 7-2 = baza znakow, $FF14 bity 7-3 = baza
/// pamieci kolorow (pierwszy 1K), ekran = +1K; $FF15 tlo, $FF16/$FF17 kolory multicolor, $FF19 ramka) oraz zegary i linie z
/// datasheetu TED (PAL 312 linii, NTSC 262, 57 cykli na linie).
/// Nieustalone w dostepnej dokumentacji (NIE testowane jako wartosci): kolor pikseli bitmapy hires (ktore zrodlo koloru dla 0/1),
/// kolory par bitmapy multicolor, polaryzacja $FF12 bit 2 (ROM znakow) i mruganie (flash/kursor). Dla bitmap sprawdzana jest tylko struktura.
/// Okno aktywne (320x200 / po CSEL/RSEL) renderowane jest w ramce 384x264; jego polozenie w ramce jest odnajdywane przez porownanie
/// z wzorcem (nie jest zakladane).
/// </summary>
public sealed class Ted7360ModesTests(ITestOutputHelper output)
{
    private const int CanvasW = Ted7360.CanvasWidth;
    private const int CanvasH = Ted7360.CanvasHeight;
    private const int Iterations = 40;

    public enum TextMode { Standard, Reversed256, Multicolor, Ecm }

    // ---------------------------------------------------------------- plansza

    private sealed class Board
    {
        public byte[] Ram { get; } = new byte[0x10000];
        public byte[] Rom { get; } = new byte[0x1000];
        public Ted7360 Ted { get; }

        public Board(bool pal = true)
        {
            Ted = new Ted7360((address, fromRom) => fromRom ? Rom[address & 0xFFF] : Ram[address & 0xFFFF], pal);
        }

        public void Reg(int register, byte value) => Ted.Write((ushort)(0xFF00 + register), value);

        /// <summary>Bit 7 koloru = miganie (poza zakresem testow): zerowany w pamieci kolorow aktywnej bazy.</summary>
        public void MaskColourFlash()
        {
            var colourBase = (Ted.Peek(0x14) & 0xF8) << 8;
            for (var i = 0; i < 1000; i++) Ram[(colourBase + i) & 0xFFFF] &= 0x7F;
        }

        public void Frame()
        {
            MaskColourFlash();
            Ted.Advance((long)Ted.TotalLines * Ted7360.CyclesPerLine);
        }

        public uint[] Canvas() => Ted.Canvas.ToArray();

        /// <summary>Stabilna konfiguracja: tekst 40x25, bez przesuniec, kursor poza ekranem, baza znakow $1000, kolory $0800, ekran $0C00.</summary>
        public void Defaults()
        {
            Reg(0x06, 0x18);  // DEN, RSEL=1, YSCROLL=0
            Reg(0x07, 0x08);  // CSEL=1, MCM=0, RVSDIS=0, XSCROLL=0
            Reg(0x12, 0x00);  // bitmapa $0000, znaki z RAM
            Reg(0x13, 0x10);  // znaki $1000
            Reg(0x14, 0x08);  // kolory $0800, ekran $0C00
            Reg(0x15, 0x02);  // tlo
            Reg(0x16, 0x03);
            Reg(0x17, 0x04);
            Reg(0x18, 0x05);
            Reg(0x19, 0x06);  // ramka
            Reg(0x0C, 0x03);  // kursor = 1023 (poza 1000 komorkami)
            Reg(0x0D, 0xFF);
        }
    }

    /// <summary>Okno aktywne: wzorzec (kolory 7-bitowe i struktura) odnajdywany w ramce. Zwraca pozycje lewego gornego rogu w ramce.</summary>
    private static (int X, int Y) FindWindow(uint[] canvas, int width, int height, Func<int, int, bool> matches)
    {
        for (var y = 0; y <= CanvasH - height; y++)
        for (var x = 0; x <= CanvasW - width; x++)
            if (matches(x, y)) return (x, y);
        return (-1, -1);
    }

    private static bool ExactAt(uint[] canvas, uint[] expected, int width, int height, int x0, int y0)
    {
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            if (canvas[(y0 + y) * CanvasW + x0 + x] != expected[y * width + x]) return false;
        return true;
    }

    // ---------------------------------------------------------------- wzorzec (niezalezny renderer z opisu)

    /// <summary>Indeks koloru (7 bitow) dla kazdego piksela tekstu 320x200 (przed przycieciem CSEL/RSEL). Flash (bit 7 koloru) wylaczony w testach.</summary>
    private static int[] TextColours(byte[] ram, byte[] r, TextMode mode)
    {
        var image = new int[320 * 200];
        var colourBase = (r[0x14] & 0xF8) << 8;
        var screen = colourBase + 0x400;
        var chars = (r[0x13] & 0xFC) << 8;
        var rvsdis = mode == TextMode.Reversed256 || (r[0x07] & 0x80) != 0;
        var backgrounds = new[] { r[0x15] & 0x7F, r[0x16] & 0x7F, r[0x17] & 0x7F, r[0x18] & 0x7F };

        for (var row = 0; row < 25; row++)
        for (var column = 0; column < 40; column++)
        {
            var position = row * 40 + column;
            var code = ram[(screen + position) & 0xFFFF];
            var foreground = ram[(colourBase + position) & 0xFFFF] & 0x7F;
            for (var line = 0; line < 8; line++)
            {
                var y = row * 8 + line;
                switch (mode)
                {
                    case TextMode.Ecm:
                    {
                        var glyph = ram[(chars + (code & 0x3F) * 8 + line) & 0xFFFF];
                        var background = backgrounds[(code >> 6) & 3];
                        for (var bit = 0; bit < 8; bit++)
                            image[y * 320 + column * 8 + bit] = ((glyph >> (7 - bit)) & 1) != 0 ? foreground : background;
                        break;
                    }
                    case TextMode.Multicolor:
                    {
                        var glyph = ram[(chars + (code & 0x7F) * 8 + line) & 0xFFFF];
                        int[] colours = [backgrounds[0], backgrounds[1], backgrounds[2], foreground];
                        for (var pair = 0; pair < 4; pair++)
                        {
                            var value = colours[(glyph >> (6 - pair * 2)) & 3];
                            image[y * 320 + column * 8 + pair * 2] = value;
                            image[y * 320 + column * 8 + pair * 2 + 1] = value;
                        }
                        break;
                    }
                    default:
                    {
                        var index = rvsdis ? code : code & 0x7F;
                        var invert = !rvsdis && (code & 0x80) != 0;
                        var glyph = ram[(chars + index * 8 + line) & 0xFFFF];
                        for (var bit = 0; bit < 8; bit++)
                        {
                            var on = (((glyph >> (7 - bit)) & 1) != 0) ^ invert;
                            image[y * 320 + column * 8 + bit] = on ? foreground : backgrounds[0];
                        }
                        break;
                    }
                }
            }
        }
        return image;
    }

    /// <summary>Klasa piksela bitmapy (hires: 0/1; multi: para 0-3) i numer komorki, bez przypisywania kolorow.</summary>
    private static (int[] Class, int[] Cell) BitmapClasses(byte[] ram, byte[] r, bool multicolor)
    {
        var bitmap = (r[0x12] & 0x38) << 10;
        var classes = new int[320 * 200];
        var cells = new int[320 * 200];
        for (var row = 0; row < 25; row++)
        for (var column = 0; column < 40; column++)
        {
            var position = row * 40 + column;
            for (var line = 0; line < 8; line++)
            {
                var bits = ram[(bitmap + position * 8 + line) & 0xFFFF];
                var y = row * 8 + line;
                for (var x = 0; x < 8; x++)
                {
                    var index = y * 320 + column * 8 + x;
                    cells[index] = position;
                    classes[index] = multicolor ? (bits >> (6 - (x / 2) * 2)) & 3 : (bits >> (7 - x)) & 1;
                }
            }
        }
        return (classes, cells);
    }

    /// <summary>Struktura bitmapy: w obrębie jednej komorki wszystkie piksele tej samej klasy maja ten sam kolor.</summary>
    private static bool StructureAt(uint[] canvas, int[] classes, int[] cells, int width, int height, int x0, int y0, int xs, int ys)
    {
        var colours = new uint[1000 * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var index = (y + ys) * 320 + (x + xs);
            var key = cells[index] * 4 + classes[index];
            var value = canvas[(y0 + y) * CanvasW + x0 + x];
            if (colours[key] == 0) colours[key] = value;
            else if (colours[key] != value) return false;
        }
        return true;
    }

    // ---------------------------------------------------------------- (a) roznicowe: tekst

    [Theory]
    [InlineData(TextMode.Standard)]
    [InlineData(TextMode.Reversed256)]
    [InlineData(TextMode.Multicolor)]
    [InlineData(TextMode.Ecm)]
    public void Text_ShouldMatchReference(TextMode mode)
    {
        var origins = new HashSet<(int, int)>();
        var failures = new List<string>();
        for (var seed = 0; seed < Iterations; seed++)
        {
            var random = new Random(seed * 7919 + (int)mode * 131);
            var board = new Board();
            random.NextBytes(board.Ram);
            board.Defaults();
            var columns40 = random.Next(3) != 0;
            var rows25 = random.Next(3) != 0;
            var cr1 = (byte)(0x10 | (rows25 ? 0x08 : 0) | (mode == TextMode.Ecm ? 0x40 : 0));
            var cr2 = (byte)(0x00 | (columns40 ? 0x08 : 0) | (mode == TextMode.Multicolor ? 0x10 : 0) | (mode == TextMode.Reversed256 ? 0x80 : 0));
            board.Reg(0x06, cr1);
            board.Reg(0x07, cr2);
            board.Reg(0x12, 0x00);
            board.Reg(0x13, (byte)(random.Next(0x100) & 0xFC));
            board.Reg(0x14, (byte)(random.Next(0x100) & 0xF8));
            for (var register = 0x15; register <= 0x19; register++) board.Reg(register, (byte)random.Next(0x100));
            var regs = Enumerable.Range(0, 0x40).Select(register => board.Ted.Peek(register)).ToArray();

            board.Frame();
            var canvas = board.Canvas();
            var image = TextColours(board.Ram, regs, mode);
            var expected = image.Select(index => Ted7360.ToArgb((byte)index)).ToArray();
            var xs = columns40 ? 0 : 8;
            var ys = rows25 ? 0 : 4;
            var width = columns40 ? 320 : 304;
            var height = rows25 ? 200 : 192;
            var cropped = new uint[width * height];
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                cropped[y * width + x] = expected[(y + ys) * 320 + x + xs];

            var found = FindWindow(canvas, width, height, (x0, y0) => ExactAt(canvas, cropped, width, height, x0, y0));
            if (found.X < 0)
            {
                failures.Add($"seed {seed}: okno {width}x{height} nie znalezione w ramce; $FF06=0x{cr1:X2} $FF07=0x{cr2:X2} $FF14=0x{regs[0x14]:X2} $FF13=0x{regs[0x13]:X2}");
                continue;
            }
            origins.Add((found.X - xs, found.Y - ys));
        }

        foreach (var failure in failures.Take(5)) output.WriteLine($"[{mode}] {failure}");
        Assert.True(failures.Count == 0, $"[{mode}] {failures.Count}/{Iterations} przebiegow bez zgodnego okna; pierwszy: {failures.FirstOrDefault()}");
        Assert.True(origins.Count == 1, $"[{mode}] polozenie bazowe okna zmienia sie miedzy przebiegami: {string.Join(", ", origins)}");
    }

    // ---------------------------------------------------------------- (a) roznicowe: bitmapa (struktura)

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Bitmap_ShouldMatchReferenceStructure(bool multicolor)
    {
        var failures = new List<string>();
        for (var seed = 0; seed < Iterations; seed++)
        {
            var random = new Random(seed * 7919 + (multicolor ? 4242 : 1717));
            var board = new Board();
            random.NextBytes(board.Ram);
            board.Defaults();
            var columns40 = random.Next(3) != 0;
            var rows25 = random.Next(3) != 0;
            board.Reg(0x06, (byte)(0x30 | (rows25 ? 0x08 : 0)));           // DEN + BMM
            board.Reg(0x07, (byte)((columns40 ? 0x08 : 0) | (multicolor ? 0x10 : 0)));
            board.Reg(0x12, (byte)(random.Next(0x100) & 0x38));
            board.Reg(0x14, (byte)(random.Next(0x100) & 0xF8));
            var regs = Enumerable.Range(0, 0x40).Select(register => board.Ted.Peek(register)).ToArray();

            board.Frame();
            var canvas = board.Canvas();
            var (classes, cells) = BitmapClasses(board.Ram, regs, multicolor);
            var xs = columns40 ? 0 : 8;
            var ys = rows25 ? 0 : 4;
            var width = columns40 ? 320 : 304;
            var height = rows25 ? 200 : 192;
            var found = FindWindow(canvas, width, height, (x0, y0) => StructureAt(canvas, classes, cells, width, height, x0, y0, xs, ys));
            if (found.X < 0) failures.Add($"seed {seed}: struktura bitmapy {width}x{height} nie zgadza sie w zadnym miejscu ramki; $FF06=0x{regs[6]:X2} $FF07=0x{regs[7]:X2} $FF12=0x{regs[0x12]:X2}");
        }

        foreach (var failure in failures.Take(5)) output.WriteLine($"[bitmap mc={multicolor}] {failure}");
        Assert.True(failures.Count == 0, $"[bitmap mc={multicolor}] {failures.Count}/{Iterations} przebiegow bez zgodnej struktury; pierwszy: {failures.FirstOrDefault()}");
    }

    // ---------------------------------------------------------------- (b) paleta

    [Fact]
    public void Palette_Chrominance0_ShouldBeBlackAtEveryLuminance()
    {
        for (var luma = 0; luma < 8; luma++)
            Ted7360.ToArgb((byte)(luma << 4)).Should().Be(0xFF000000u, $"kolor 0 = czern przy jasnosci {luma}");
    }

    [Fact]
    public void Palette_FullLuminanceWhite_ShouldBeWhite()
    {
        Ted7360.ToArgb(0x71).Should().Be(0xFFFFFFFFu, "jasnosc 7, chroma 1 = biel");
    }

    [Fact]
    public void Palette_Luminance_ShouldIncreaseBrightnessMonotonically()
    {
        var brightness = Enumerable.Range(0, 8).Select(luma => Ted7360.ToArgb((byte)((luma << 4) | 0x05)) & 0xFF).ToArray();
        brightness.Should().BeInAscendingOrder("wyzsza jasnosc = jasniejszy kolor (ta sama chroma)");
        brightness[7].Should().BeGreaterThan(brightness[0]);
    }

    [Fact]
    public void Palette_ShouldHave121DistinctColours()
    {
        // 15 barw x 8 jasnosci + jedna czern (barwa 0 przy kazdej jasnosci); wczesniej barwy 8/9 i 11/12 zlewaly sie po przeskalowaniu jasnoscia (115 kolorow).
        Enumerable.Range(0, 128).Select(value => Ted7360.ToArgb((byte)value)).Distinct().Should().HaveCount(121);
    }

    [Fact]
    public void Palette_ColourBit7_ShouldBeIgnored()
    {
        Ted7360.ToArgb(0x85).Should().Be(Ted7360.ToArgb(0x05));
    }

    // ---------------------------------------------------------------- (b) geometria i zegary

    [Fact]
    public void Geometry_ShouldMatchTedClocksAndLines()
    {
        Ted7360.CyclesPerLine.Should().Be(57);
        Ted7360.CanvasWidth.Should().Be(384);
        Ted7360.CanvasHeight.Should().Be(264);
        new Ted7360((_, _) => 0, pal: true).TotalLines.Should().Be(312);
        new Ted7360((_, _) => 0, pal: false).TotalLines.Should().Be(262);
        new Ted7360((_, _) => 0, pal: true).ClockHz.Should().Be(886_724);
        new Ted7360((_, _) => 0, pal: false).ClockHz.Should().Be(894_886);
    }

    [Theory]
    [InlineData(true, 312)]
    [InlineData(false, 262)]
    public void Frame_ShouldCompleteAfterTotalLines(bool pal, int lines)
    {
        var board = new Board(pal);
        var cycles = (long)lines * Ted7360.CyclesPerLine;

        board.Ted.Advance(cycles - 1).Should().BeFalse();
        board.Ted.Frames.Should().Be(0);
        board.Ted.Advance(1).Should().BeTrue();
        board.Ted.Frames.Should().Be(1);
        board.Ted.RasterLine.Should().Be(0);
    }

    // ---------------------------------------------------------------- (b) punktowe: tekst

    [Fact]
    public void Text_40x25_CornersAndCentre_ShouldMatchExpectedPixels()
    {
        var board = new Board();
        board.Defaults();
        var random = new Random(99);
        random.NextBytes(board.Ram);
        // znaki o wyraznych wzorach w rogach i srodku; kolor 5 (zielony) z pamieci kolorow
        var chars = 0x1000;
        for (var line = 0; line < 8; line++) board.Ram[chars + 1 * 8 + line] = 0x80;     // znak 1: lewy piksel w kazdej linii
        board.Ram[chars + 2 * 8 + 7] = 0x01;                                          // znak 2: prawy dolny piksel
        for (var line = 0; line < 8; line++) board.Ram[chars + 3 * 8 + line] = 0x10;     // znak 3: 4. piksel
        board.Ram[0x0C00 + 0] = 1;                                                    // lewy gorny rog
        board.Ram[0x0800 + 0] = 0x05;
        board.Ram[0x0C00 + 24 * 40 + 39] = 2;                                         // prawy dolny rog
        board.Ram[0x0800 + 24 * 40 + 39] = 0x06;
        board.Ram[0x0C00 + 12 * 40 + 20] = 3;                                         // srodek
        board.Ram[0x0800 + 12 * 40 + 20] = 0x07;
        board.Frame();
        var canvas = board.Canvas();

        var regs = Enumerable.Range(0, 0x40).Select(register => board.Ted.Peek(register)).ToArray();
        var image = TextColours(board.Ram, regs, TextMode.Standard).Select(index => Ted7360.ToArgb((byte)index)).ToArray();
        var found = FindWindow(canvas, 320, 200, (x0, y0) => ExactAt(canvas, image, 320, 200, x0, y0));
        found.X.Should().BeGreaterThanOrEqualTo(0, "okno 320x200 musi byc w ramce");
        var (x0, y0) = found;

        canvas[y0 * CanvasW + x0].Should().Be(Ted7360.ToArgb(0x05), "lewy gorny piksel znaku 1 w kolorze 5");
        canvas[y0 * CanvasW + x0 + 1].Should().Be(Ted7360.ToArgb(0x02), "reszta komorki = tlo $FF15");
        canvas[(y0 + 199) * CanvasW + x0 + 319].Should().Be(Ted7360.ToArgb(0x06), "ostatnia komorka: prawy dolny piksel znaku 2");
        canvas[(y0 + 199) * CanvasW + x0 + 318].Should().Be(Ted7360.ToArgb(0x02));
        canvas[(y0 + 12 * 8 + 3) * CanvasW + x0 + 20 * 8 + 3].Should().Be(Ted7360.ToArgb(0x07), "srodek: znak 3, 4. piksel");
    }

    [Fact]
    public void Text_38x24_ShouldBeCroppedBy8ColumnsAnd4Rows()
    {
        var board = new Board();
        board.Defaults();
        var random = new Random(7);
        random.NextBytes(board.Ram);
        board.Frame();
        var canvas40 = board.Canvas();
        var regs40 = Enumerable.Range(0, 0x40).Select(register => board.Ted.Peek(register)).ToArray();
        var image40 = TextColours(board.Ram, regs40, TextMode.Standard).Select(index => Ted7360.ToArgb((byte)index)).ToArray();
        var origin40 = FindWindow(canvas40, 320, 200, (x0, y0) => ExactAt(canvas40, image40, 320, 200, x0, y0));
        origin40.X.Should().BeGreaterThanOrEqualTo(0);

        var small = new Board();
        small.Defaults();
        small.Reg(0x06, 0x10);   // RSEL=0: 24 wiersze
        small.Reg(0x07, 0x00);   // CSEL=0: 38 kolumn
        Buffer.BlockCopy(board.Ram, 0, small.Ram, 0, board.Ram.Length);
        small.Frame();
        var canvasSmall = small.Canvas();
        var regsSmall = Enumerable.Range(0, 0x40).Select(register => small.Ted.Peek(register)).ToArray();
        var imageSmall = TextColours(small.Ram, regsSmall, TextMode.Standard);
        var cropped = new uint[304 * 192];
        for (var y = 0; y < 192; y++)
        for (var x = 0; x < 304; x++)
            cropped[y * 304 + x] = Ted7360.ToArgb((byte)imageSmall[(y + 4) * 320 + x + 8]);
        var originSmall = FindWindow(canvasSmall, 304, 192, (x0, y0) => ExactAt(canvasSmall, cropped, 304, 192, x0, y0));

        originSmall.X.Should().Be(origin40.X + 8, "38 kolumn: 8 px ramki z lewej");
        originSmall.Y.Should().Be(origin40.Y + 4, "24 wiersze: 4 px ramki u gory");
    }

    [Fact]
    public void Text_ReverseCharacter_ShouldInvertUnlessRvsdis()
    {
        var board = new Board();
        board.Defaults();
        var random = new Random(3);
        random.NextBytes(board.Ram);
        board.Ram[0x1000 + 1 * 8] = 0x80;     // glif 1: piksel 0 w linii 0
        board.Ram[0x1000 + 0x81 * 8] = 0x80;  // glif 129: piksel 0 w linii 0
        board.Ram[0x0C00] = 0x81;             // komorka 0: kod 0x81 (odwrocony glif 1)
        board.Ram[0x0800] = 0x05;
        board.Frame();
        var canvas = board.Canvas();
        var regs = Enumerable.Range(0, 0x40).Select(register => board.Ted.Peek(register)).ToArray();
        var image = TextColours(board.Ram, regs, TextMode.Standard).Select(index => Ted7360.ToArgb((byte)index)).ToArray();
        var origin = FindWindow(canvas, 320, 200, (x0, y0) => ExactAt(canvas, image, 320, 200, x0, y0));
        origin.X.Should().BeGreaterThanOrEqualTo(0);
        canvas[origin.Y * CanvasW + origin.X].Should().Be(Ted7360.ToArgb(0x02), "odwrocenie: piksel 0 glifu 1 ustawiony -> tlo");
        canvas[origin.Y * CanvasW + origin.X + 1].Should().Be(Ted7360.ToArgb(0x05), "odwrocenie: piksel 1 wyzerowany -> kolor znaku");

        board.Reg(0x07, 0x88);                // RVSDIS=1: bez odwracania, kod 0x81 = glif 129
        board.Frame();
        canvas = board.Canvas();
        regs = Enumerable.Range(0, 0x40).Select(register => board.Ted.Peek(register)).ToArray();
        image = TextColours(board.Ram, regs, TextMode.Reversed256).Select(index => Ted7360.ToArgb((byte)index)).ToArray();
        origin = FindWindow(canvas, 320, 200, (x0, y0) => ExactAt(canvas, image, 320, 200, x0, y0));
        origin.X.Should().BeGreaterThanOrEqualTo(0, "RVSDIS=1: 256 znakow");
        canvas[origin.Y * CanvasW + origin.X].Should().Be(Ted7360.ToArgb(0x05), "glif 129 bez odwracania: piksel 0 = kolor znaku");
    }

    [Fact]
    public void Text_Multicolor_PairsShouldSelectBackgroundsAndForeground()
    {
        var board = new Board();
        board.Defaults();
        board.Reg(0x07, 0x18);                // CSEL=1, MCM=1
        var random = new Random(5);
        random.NextBytes(board.Ram);
        board.Ram[0x1000 + 1 * 8] = 0x1B;     // pary 00 01 10 11
        board.Ram[0x0C00] = 1;
        board.Ram[0x0800] = 0x05;             // kolor 11
        board.Frame();
        var canvas = board.Canvas();
        var regs = Enumerable.Range(0, 0x40).Select(register => board.Ted.Peek(register)).ToArray();
        var image = TextColours(board.Ram, regs, TextMode.Multicolor).Select(index => Ted7360.ToArgb((byte)index)).ToArray();
        var origin = FindWindow(canvas, 320, 200, (x0, y0) => ExactAt(canvas, image, 320, 200, x0, y0));
        origin.X.Should().BeGreaterThanOrEqualTo(0);
        canvas[origin.Y * CanvasW + origin.X].Should().Be(Ted7360.ToArgb(0x02), "para 00 = $FF15");
        canvas[origin.Y * CanvasW + origin.X + 2].Should().Be(Ted7360.ToArgb(0x03), "para 01 = $FF16");
        canvas[origin.Y * CanvasW + origin.X + 4].Should().Be(Ted7360.ToArgb(0x04), "para 10 = $FF17");
        canvas[origin.Y * CanvasW + origin.X + 6].Should().Be(Ted7360.ToArgb(0x05), "para 11 = kolor z pamieci kolorow");
    }

    [Fact]
    public void Text_Ecm_BackgroundShouldComeFromCodeBits67()
    {
        var board = new Board();
        board.Defaults();
        board.Reg(0x06, 0x58);                // DEN, RSEL, ECM
        var random = new Random(11);
        random.NextBytes(board.Ram);
        board.Ram[0x1000 + 1 * 8] = 0x80;     // glif 1: piksel 0 w linii 0
        board.Ram[0x0C00] = 0x41;             // kod 0x41: tlo 1 ($FF16), glif 1
        board.Ram[0x0800] = 0x07;
        board.Frame();
        var canvas = board.Canvas();
        var regs = Enumerable.Range(0, 0x40).Select(register => board.Ted.Peek(register)).ToArray();
        var image = TextColours(board.Ram, regs, TextMode.Ecm).Select(index => Ted7360.ToArgb((byte)index)).ToArray();
        var origin = FindWindow(canvas, 320, 200, (x0, y0) => ExactAt(canvas, image, 320, 200, x0, y0));
        origin.X.Should().BeGreaterThanOrEqualTo(0);
        canvas[origin.Y * CanvasW + origin.X].Should().Be(Ted7360.ToArgb(0x07), "piksel 1 = kolor znaku");
        canvas[origin.Y * CanvasW + origin.X + 1].Should().Be(Ted7360.ToArgb(0x03), "piksel 0 = $FF16 wybrane bitami 7-6 kodu");
    }

    // ---------------------------------------------------------------- (b) punktowe: bitmapa

    [Fact]
    public void Bitmap_Hires_ShouldPlaceBitsAsTwoColoursPerCell()
    {
        var board = new Board();
        board.Defaults();
        board.Reg(0x06, 0x30 | 0x08);         // DEN, RSEL, BMM
        board.Reg(0x12, 0x08);                // baza bitmapy $2000
        var random = new Random(21);
        random.NextBytes(board.Ram);
        board.Ram[0x2000] = 0x80;             // komorka 0, linia 0: piksel 0 ustawiony
        board.Frame();
        var canvas = board.Canvas();
        var (classes, cells) = BitmapClasses(board.Ram, Enumerable.Range(0, 0x40).Select(register => board.Ted.Peek(register)).ToArray(), multicolor: false);
        var origin = FindWindow(canvas, 320, 200, (x0, y0) => StructureAt(canvas, classes, cells, 320, 200, x0, y0, 0, 0));
        origin.X.Should().BeGreaterThanOrEqualTo(0, "struktura bitmapy zgodna");
        var first = canvas[origin.Y * CanvasW + origin.X];
        var second = canvas[origin.Y * CanvasW + origin.X + 1];
        first.Should().NotBe(second, "bit 1 i bit 0 w tej samej komorce to dwa kolory");
        canvas[origin.Y * CanvasW + origin.X + 7].Should().Be(second);
    }

    [Fact]
    public void Bitmap_Multicolor_PairsShouldBeTwoPixelsWide()
    {
        var board = new Board();
        board.Defaults();
        board.Reg(0x06, 0x30 | 0x08);
        board.Reg(0x07, 0x18);                // MCM
        board.Reg(0x12, 0x08);
        var random = new Random(22);
        random.NextBytes(board.Ram);
        board.Ram[0x2000] = 0x40;             // para 01 na pikselach 0-1, reszta 00
        board.Frame();
        var canvas = board.Canvas();
        var regs = Enumerable.Range(0, 0x40).Select(register => board.Ted.Peek(register)).ToArray();
        var (classes, cells) = BitmapClasses(board.Ram, regs, multicolor: true);
        var origin = FindWindow(canvas, 320, 200, (x0, y0) => StructureAt(canvas, classes, cells, 320, 200, x0, y0, 0, 0));
        origin.X.Should().BeGreaterThanOrEqualTo(0);
        canvas[origin.Y * CanvasW + origin.X].Should().Be(canvas[origin.Y * CanvasW + origin.X + 1], "para = 2 piksele");
        canvas[origin.Y * CanvasW + origin.X + 1].Should().NotBe(canvas[origin.Y * CanvasW + origin.X + 2], "kolejna para ma inna klase");
    }

    // ---------------------------------------------------------------- (b) ramka i efekty rastrowe

    [Fact]
    public void Border_ShouldFillAreaOutsideActiveWindow()
    {
        var board = new Board();
        board.Defaults();
        var random = new Random(31);
        random.NextBytes(board.Ram);
        board.Frame();
        var canvas = board.Canvas();
        var regs = Enumerable.Range(0, 0x40).Select(register => board.Ted.Peek(register)).ToArray();
        var image = TextColours(board.Ram, regs, TextMode.Standard).Select(index => Ted7360.ToArgb((byte)index)).ToArray();
        var origin = FindWindow(canvas, 320, 200, (x0, y0) => ExactAt(canvas, image, 320, 200, x0, y0));
        origin.X.Should().BeGreaterThanOrEqualTo(1);
        var border = Ted7360.ToArgb(0x06);
        canvas[origin.Y * CanvasW + origin.X - 1].Should().Be(border, "piksel tuz przed oknem");
        canvas[(origin.Y + 100) * CanvasW + origin.X + 320].Should().Be(border, "piksel tuz za oknem");
        canvas[0].Should().Be(border, "gorny lewy rog ramki");
    }

    [Fact]
    public void Border_ChangeMidFrame_ShouldAffectOnlyLaterLines()
    {
        var board = new Board();
        board.Defaults();
        board.Ted.Advance(100L * Ted7360.CyclesPerLine); // linie 0..99 w starym kolorze
        board.Reg(0x19, 0x0E);                              // nowa ramka od linii 100
        board.Ted.Advance((312L - 100) * Ted7360.CyclesPerLine);
        var canvas = board.Canvas();

        // linia L -> wiersz ramki (L - 4 + 32) mod 312; wiersze 0..263 sa w ramce
        var before = canvas[(50 - 4 + 32) * CanvasW];
        var after = canvas[(150 - 4 + 32) * CanvasW];
        before.Should().Be(Ted7360.ToArgb(0x06), "linia 50 renderowana przed zmiana");
        after.Should().Be(Ted7360.ToArgb(0x0E), "linia 150 renderowana po zmianie");
    }

    // ---------------------------------------------------------------- (b) skrajne rejestry i PAL/NTSC

    [Fact]
    public void ExtremeRegisters_ShouldRenderWithoutFailure()
    {
        var board = new Board();
        board.Defaults();
        var random = new Random(41);
        random.NextBytes(board.Ram);
        board.Reg(0x14, 0xFF);                // kolory $F800, ekran $FC00
        board.Reg(0x13, 0xFF);                // znaki $FC00
        board.Reg(0x15, 0xFF);
        board.Reg(0x19, 0xFF);
        board.Frame();
        var canvas = board.Canvas();
        var regs = Enumerable.Range(0, 0x40).Select(register => board.Ted.Peek(register)).ToArray();
        var image = TextColours(board.Ram, regs, TextMode.Standard).Select(index => Ted7360.ToArgb((byte)index)).ToArray();
        var origin = FindWindow(canvas, 320, 200, (x0, y0) => ExactAt(canvas, image, 320, 200, x0, y0));
        origin.X.Should().BeGreaterThanOrEqualTo(0, "skrajne bazy pamieci: okno nadal zgodne z wzorcem");
    }

    [Fact]
    public void Ntsc_ShouldRenderSameWindowAsPal()
    {
        var board = new Board(pal: false);
        board.Defaults();
        var random = new Random(51);
        random.NextBytes(board.Ram);
        board.Frame();
        var canvas = board.Canvas();
        var regs = Enumerable.Range(0, 0x40).Select(register => board.Ted.Peek(register)).ToArray();
        var image = TextColours(board.Ram, regs, TextMode.Standard).Select(index => Ted7360.ToArgb((byte)index)).ToArray();
        var origin = FindWindow(canvas, 320, 200, (x0, y0) => ExactAt(canvas, image, 320, 200, x0, y0));
        origin.X.Should().BeGreaterThanOrEqualTo(0, "NTSC (262 linie): okno 320x200 zgodne z wzorcem");
    }
}
