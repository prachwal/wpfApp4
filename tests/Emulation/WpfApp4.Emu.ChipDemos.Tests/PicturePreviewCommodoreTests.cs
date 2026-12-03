using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Picture;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

/// <summary>
/// Ograniczenia kolorów komórek z dokumentacji układów Commodore (VIC-II, TED), sprawdzane na RAMCE wyrenderowanej przez układ, nie na oczekiwaniu:
/// VIC-II hires: 2 kolory na 8×8; VIC-II multicolor: 4 kolory na 4×8 przy jednym tle wspólnym ($D021); TED hires: 2 kolory na 8×8;
/// TED multicolor: co najwyżej 4 kolory na 4×8 (pary 00/11 są wspólne – ich wartości nie są w dokumentacji, więc test nie zakłada, które to są).
/// </summary>
public sealed class PicturePreviewCommodoreTests
{
    public static IEnumerable<object[]> ChipModes() =>
        PictureModeCatalog.Chips.Where(static chip => chip.Key is "vicii" or "ted")
            .SelectMany(static chip => chip.Modes.Select(mode => new object[] { chip.Key, mode.Id }));

    private static PictureMode Mode(string chipKey, string modeId) =>
        PictureModeCatalog.Chips.Single(chip => chip.Key == chipKey).Modes.Single(mode => mode.Id == modeId);

    /// <summary>Źródła: wzorzec testowy oraz szum o stałym ziarnie (ostre krawędzie w każdej komórce).</summary>
    private static IEnumerable<PictureImage> Sources()
    {
        yield return PictureImage.TestPattern();
        var random = new Random(41);
        var pixels = new uint[320 * 200];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = 0xFF000000u | (uint)random.Next(0x1000000);
        yield return new PictureImage(320, 200, pixels);
    }

    /// <summary>Kolory pikseli ramki należące do jednej komórki w jednostkach trybu (x0, y0, szer. × wys.) – z uwzględnieniem skali piksela.</summary>
    private static HashSet<uint> CellColours(PictureRender render, int x0, int y0, int cellWidth, int cellHeight)
    {
        var colours = new HashSet<uint>();
        for (var y = y0; y < y0 + cellHeight; y++)
        for (var x = x0; x < x0 + cellWidth; x++)
        for (var sy = 0; sy < render.ScaleY; sy++)
        for (var sx = 0; sx < render.ScaleX; sx++)
        {
            var fx = render.OriginX + (x * render.ScaleX) + sx;
            var fy = render.OriginY + (y * render.ScaleY) + sy;
            colours.Add(render.Frame.Pixels[fy * render.Frame.Width + fx]);
        }
        return colours;
    }

    [Theory]
    [InlineData("vicii", "hires")]
    [InlineData("ted", "hires")]
    public void HiresCell_ShouldShowAtMostTwoColours(string chipKey, string modeId)
    {
        var mode = Mode(chipKey, modeId);
        foreach (var source in Sources())
        foreach (var dither in Enum.GetValues<Dither>())
        {
            var render = mode.Render(mode.Fit(source), dither);
            var failures = new List<string>();
            for (var cellY = 0; cellY < 25; cellY++)
            for (var cellX = 0; cellX < 40; cellX++)
            {
                var colours = CellColours(render, cellX * 8, cellY * 8, 8, 8);
                if (colours.Count > 2) failures.Add($"komórka ({cellX},{cellY}): {colours.Count} kolorów");
            }
            failures.Should().BeEmpty($"{chipKey}/{modeId} {dither}: co najwyżej 2 kolory na komórkę 8×8; pierwsza: {failures.FirstOrDefault()}");
        }
    }

    [Fact]
    public void VicIIMulticolorCell_ShouldShowAtMostFourColoursWithOneSharedBackground()
    {
        var mode = Mode("vicii", "multicolor");
        foreach (var source in Sources())
        foreach (var dither in Enum.GetValues<Dither>())
        {
            var render = mode.Render(mode.Fit(source), dither);
            var cells = new List<HashSet<uint>>();
            for (var cellY = 0; cellY < 25; cellY++)
            for (var cellX = 0; cellX < 40; cellX++)
            {
                var colours = CellColours(render, cellX * 4, cellY * 8, 4, 8);
                cells.Add(colours);
                colours.Count.Should().BeLessThanOrEqualTo(4, $"{dither}: komórka 4×8 ({cellX},{cellY}) ma co najwyżej 4 kolory");
            }

            // Tło ($D021) jest jedno dla całego obrazu: musi istnieć kolor, który po odjęciu daje co najwyżej 3 kolory w każdej komórce.
            var candidates = cells.SelectMany(static cell => cell).Distinct();
            candidates.Any(background => cells.All(cell => cell.Count(colour => colour != background) <= 3))
                .Should().BeTrue($"{dither}: wspólne tło + 3 kolory komórki w każdej komórce 4×8");
        }
    }

    [Fact]
    public void TedMulticolorCell_ShouldShowAtMostFourColours()
    {
        var mode = Mode("ted", "multicolor");
        foreach (var source in Sources())
        foreach (var dither in Enum.GetValues<Dither>())
        {
            var render = mode.Render(mode.Fit(source), dither);
            for (var cellY = 0; cellY < 25; cellY++)
            for (var cellX = 0; cellX < 40; cellX++)
                CellColours(render, cellX * 4, cellY * 8, 4, 8).Count
                    .Should().BeLessThanOrEqualTo(4, $"{dither}: komórka 4×8 ({cellX},{cellY}) ma co najwyżej 4 kolory (2 wspólne + 2 z komórki)");
        }
    }

    [Fact]
    public void VicIIHires_ShouldShowHalfAndHalfCellsAsSingleColourCells()
    {
        // Lewa połowa czarna, prawa biała: każda komórka 8×8 po lewej ma jeden kolor (czerń), po prawej jeden (biel) – bez „mieszanych” komórek.
        var mode = Mode("vicii", "hires");
        var pixels = new uint[64 * 48];
        for (var y = 0; y < 48; y++)
        for (var x = 0; x < 64; x++) pixels[y * 64 + x] = x < 32 ? 0xFF000000 : 0xFFFFFFFF;

        var render = mode.Render(mode.Fit(new PictureImage(64, 48, pixels)), Dither.None);

        render.Mismatches().Should().Be(0);
        CellColours(render, 0, 0, 8, 8).Should().HaveCount(1);
        CellColours(render, 36, 0, 8, 8).Should().HaveCount(1);
    }
}
