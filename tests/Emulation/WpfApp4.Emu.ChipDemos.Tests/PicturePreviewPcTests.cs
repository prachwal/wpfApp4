using WpfApp4.Emu.ChipDemos.Picture;
using WpfApp4.Emu.ChipDemos.Picture.Modes;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

/// <summary>
/// Podgląd obrazka na kartach PC (EGA, VGA): ograniczenia kolorów i rozmiary ramek z adapterów (docs/emulation/pc-vga.md). MCGA: patrz test Skip na końcu.
/// Oczekiwania z dokumentacji i opisu trybów, nie z bieżącego wyjścia kodera.
/// </summary>
public sealed class PicturePreviewPcTests
{
    private static PictureMode Mode(string chip, string id) => PictureModeCatalog.Chips.Single(c => c.Key == chip).Modes.Single(m => m.Id == id);

    private static PictureRender Render(PictureMode mode, PictureImage source, Dither dither = Dither.None) => mode.Render(mode.Fit(source), dither);

    private static PictureImage Uniform(int width, int height, uint colour) => new(width, height, Enumerable.Repeat(colour, width * height).ToArray());

    // --- EGA ---

    [Theory]
    [InlineData("0d", 320, 200)]
    [InlineData("0e", 640, 200)]
    [InlineData("10", 640, 350)]
    public void Ega_ShouldRenderFramesOfTheModeSize(string modeId, int width, int height)
    {
        var render = Render(Mode("ega", modeId), PictureImage.TestPattern());

        render.Frame.Width.Should().Be(width);
        render.Frame.Height.Should().Be(height);
        render.Width.Should().Be(width);
        render.Height.Should().Be(height);
        (render.ScaleX, render.ScaleY, render.OriginX, render.OriginY).Should().Be((1, 1, 0, 0));
    }

    [Theory]
    [InlineData("0d")]
    [InlineData("0e")]
    public void Ega200LineModes_ShouldUseOnlyTheSixteenCgaColours(string modeId)
    {
        var mode = Mode("ega", modeId);
        foreach (var dither in Enum.GetValues<Dither>())
        {
            var render = Render(mode, PictureImage.TestPattern(), dither);

            render.Expected.Should().OnlyContain(colour => PictureColors.Rgbi.Contains(colour), $"{modeId} {dither}: kolory oczekiwane to RGBI");
            render.Frame.Pixels.Should().OnlyContain(colour => PictureColors.Rgbi.Contains(colour), $"{modeId} {dither}: ramka 200-liniowa jak monitor CGA");
        }
    }

    [Fact]
    public void Ega0D_ShouldShowEachOfTheSixteenCgaColoursInItsOwnBlock()
    {
        // 16 pasów po 20 pikseli, każdy w jednym z 16 kolorów RGBI: bez ditheringu każdy pas musi być dokładnie swoim kolorem.
        var pixels = new uint[320 * 200];
        for (var y = 0; y < 200; y++)
        for (var x = 0; x < 320; x++) pixels[y * 320 + x] = PictureColors.Rgbi[x / 20];
        var mode = Mode("ega", "0d");

        var render = mode.Render(new PictureImage(320, 200, pixels), Dither.None);

        render.Mismatches().Should().Be(0);
        render.Frame.Pixels.Distinct().Should().BeEquivalentTo(PictureColors.Rgbi);
    }

    [Theory]
    [InlineData("0d", 320, 200)]
    [InlineData("0e", 640, 200)]
    public void Ega200LineModes_BlackAndWhiteImagesShouldBeBlackAndBright(string modeId, int width, int height)
    {
        var mode = Mode("ega", modeId);

        // Obraz już w rozmiarze trybu (bez Fit, który dodałby czarne pasy).
        mode.Render(Uniform(width, height, 0xFFFFFFFF), Dither.None).Frame.Pixels.Should().OnlyContain(colour => colour == 0xFFFFFFFF);
        mode.Render(Uniform(width, height, 0xFF000000), Dither.None).Frame.Pixels.Should().OnlyContain(colour => colour == 0xFF000000);
    }

    [Fact]
    public void Ega10_ShouldShowAtMostSixteenColoursFromTheSixtyFourEgaColours()
    {
        var mode = Mode("ega", "10");
        foreach (var dither in Enum.GetValues<Dither>())
        {
            var render = Render(mode, PictureImage.TestPattern(), dither);

            render.Frame.Pixels.Distinct().Count().Should().BeInRange(2, 16, $"10h {dither}: paleta 16 kolorów");
            render.Frame.Pixels.Should().OnlyContain(colour => EgaChannelsOnly(colour), $"10h {dither}: składowe z zestawu EGA 00h/55h/AAh/FFh");
        }
    }

    private static bool EgaChannelsOnly(uint colour) =>
        new[] { colour >> 16, colour >> 8, colour }.All(channel => ((channel & 0xFF) is 0x00 or 0x55 or 0xAA or 0xFF));

    // --- VGA ---

    [Theory]
    [InlineData("13", 320, 200)]
    [InlineData("12", 640, 480)]
    public void Vga_ShouldRenderFramesOfTheModeSize(string modeId, int width, int height)
    {
        var render = Render(Mode("vga", modeId), PictureImage.TestPattern());

        render.Frame.Width.Should().Be(width);
        render.Frame.Height.Should().Be(height);
        (render.ScaleX, render.ScaleY).Should().Be((1, 1));
    }

    [Fact]
    public void Vga13_ShouldShowMoreThanSixteenColoursButAtMost256()
    {
        var mode = Mode("vga", "13");
        foreach (var dither in Enum.GetValues<Dither>())
        {
            var render = Render(mode, PictureImage.TestPattern(), dither);

            render.Frame.Pixels.Distinct().Count().Should().BeInRange(17, 256, $"13h {dither}: paleta DAC 256 kolorów");
        }
    }

    [Fact]
    public void Vga12_ShouldShowAtMostSixteenColours()
    {
        var mode = Mode("vga", "12");
        foreach (var dither in Enum.GetValues<Dither>())
        {
            var render = Render(mode, PictureImage.TestPattern(), dither);

            render.Frame.Pixels.Distinct().Count().Should().BeInRange(2, 16, $"12h {dither}: 16 kolorów");
        }
    }

    [Theory]
    [InlineData("13", 320, 200)]
    [InlineData("12", 640, 480)]
    public void Vga_ShouldShowAUniformColourAsTheDacRoundTripOfIt(string modeId, int width, int height)
    {
        // 0xFF102030 = składowe (16, 32, 48): każda dzieli się przez 4, więc DAC 6-bitowy odtwarza je dokładnie (v·4 + v/16).
        var render = Mode("vga", modeId).Render(Uniform(width, height, 0xFF102030), Dither.None);

        render.Mismatches().Should().Be(0);
        render.Frame.Pixels.Should().OnlyContain(colour => colour == 0xFF102030);
    }

    [Fact]
    public void Vga13_ShouldMapBlackAndWhiteToTheFullDacRange()
    {
        var render = Mode("vga", "13").Render(Uniform(320, 200, 0xFFFFFFFF), Dither.None);

        render.Frame.Pixels.Should().OnlyContain(colour => colour == 0xFFFFFFFF, "DAC 3Fh rozwijany do FFh");
    }

    [Fact]
    public void AllModes_ShouldKeepTheFourByThreeScreenAndFillTheFrameWithoutBlackBars()
    {
        // Proporcje ekranu 4:3 (W · PixelAspect / H = 4/3) i brak czarnych pasów dla wzorca 320×240 (piksel [0,0] = biały pasek).
        var pattern = PictureImage.TestPattern(320, 240);
        foreach (var chip in PictureModeCatalog.Chips)
        foreach (var mode in chip.Modes)
        {
            (mode.Width * mode.PixelAspect / mode.Height).Should().BeApproximately(4.0 / 3.0, 4.0 / 3.0 * 0.02, $"{chip.Key}/{mode.Id}: proporcje 4:3");
            var fitted = mode.Fit(pattern);
            fitted[0, 0].Should().Be(0xFFFFFFFF, $"{chip.Key}/{mode.Id}: brak czarnego pasa u góry");
            fitted[mode.Width - 1, mode.Height - 1].Should().NotBe(0xFF000000, $"{chip.Key}/{mode.Id}: brak czarnego pasa u dołu");
        }
    }

    // --- MCGA ---

    [Fact(Skip = "MCGA (IBM PS/2 25/30) nie ma jeszcze układu w WpfApp4: brak adaptera i podglądu. Oszacowanie i plan: docs/import/T13-chipdemos.md §13; po T15.")]
    public void Mcga_PreviewTestsWaitForTheMcgaAdapter() { }
}
