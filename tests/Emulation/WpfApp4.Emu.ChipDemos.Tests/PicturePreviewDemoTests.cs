using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Picture;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

/// <summary>
/// Podgląd obrazka w trybach graficznych układów: ramy (skalowanie, kwantyzacja) oraz zbiorcze sprawdzenie KAŻDEGO trybu z <see cref="PictureModeCatalog"/>:
/// obraz zakodowany do pamięci układu i wyrenderowany przez układ musi zgadzać się piksel po pikselu z oczekiwaniem po kwantyzacji.
/// </summary>
public sealed class PicturePreviewDemoTests
{
    public static IEnumerable<object[]> AllModes() =>
        PictureModeCatalog.Chips.SelectMany(static chip => chip.Modes.Select(mode => new object[] { chip.Key, mode.Id }));

    [Fact]
    public void Demo_ShouldReportModeResolutionNotTheStretchedFrame()
    {
        // CGA 320×200 jest rysowana na ramce 640×200 (piksel × 2 w poziomie): etykieta ma podać tryb, nie ramkę.
        var cga320 = PictureModeCatalog.Chips.Single(chip => chip.Key == "cga").Modes.First(m => m.Width == 320);
        var demo = new PicturePreviewDemo("cga-test", "CGA", "IBM PC", [cga320]);

        var frame = demo.Snapshot().Frame!;

        (frame.Width, frame.Height).Should().Be((640, 200));
        frame.Resolution.Should().Be((320, 200));
    }

    [Theory]
    [MemberData(nameof(AllModes))]
    public void Mode_ShouldShowExactlyWhatWasEncoded_ForEveryDither(string chipKey, string modeId)
    {
        var mode = PictureModeCatalog.Chips.Single(chip => chip.Key == chipKey).Modes.Single(m => m.Id == modeId);
        var pattern = PictureImage.TestPattern();

        foreach (var dither in Enum.GetValues<Dither>())
        {
            var render = mode.Render(mode.Fit(pattern), dither);

            render.Mismatches().Should().Be(0, $"{chipKey}/{modeId} {dither}: ramka układu ma pokazywać dokładnie zakodowany obraz");
            render.Expected.Should().HaveCount(mode.Width * mode.Height);
            render.Expected.Distinct().Count().Should().BeGreaterThan(1, "wzorzec testowy ma wiele kolorów");
        }
    }

    [Theory]
    [MemberData(nameof(AllModes))]
    public void Mode_ShouldHaveAFourByThreePictureOnScreen(string chipKey, string modeId)
    {
        // Obraz trybu na ekranie ma mieć proporcje 4:3: szerokość × proporcja piksela / wysokość = 4/3. Inaczej obraz byłby rozciągnięty w pionie lub w poziomie.
        var mode = PictureModeCatalog.Chips.Single(chip => chip.Key == chipKey).Modes.Single(m => m.Id == modeId);

        (mode.Width * mode.PixelAspect / mode.Height).Should().BeApproximately(4.0 / 3.0, 0.02, $"{chipKey}/{modeId}: proporcja piksela {mode.PixelAspect:0.###}");
    }

    [Theory]
    [MemberData(nameof(AllModes))]
    public void Mode_ShouldFillTheWholePictureAreaWithAFourByThreeSource(string chipKey, string modeId)
    {
        // Źródło 4:3 nie może dostać czarnych pasów: dopasowanie uwzględnia proporcję piksela trybu. Wzorzec zaczyna się od białego słupka w rogu.
        var mode = PictureModeCatalog.Chips.Single(chip => chip.Key == chipKey).Modes.Single(m => m.Id == modeId);

        var fitted = mode.Fit(PictureImage.TestPattern(320, 240));

        fitted[0, 0].Should().Be(0xFFFFFFFF, "lewy górny róg (biały słupek) bez letterboxa");
        fitted[mode.Width - 1, 0].Should().Be(0xFF000000, "prawy górny róg: ostatni słupek jest czarny, ale to treść obrazu, nie pas");
    }

    [Fact]
    public void Demo_ShouldReportPixelAspectOfTheDisplayedFrame()
    {
        var cga640 = PictureModeCatalog.Chips.Single(chip => chip.Key == "cga").Modes.Single(m => m.Id == "640");
        var demo = new PicturePreviewDemo("cga-test", "CGA", "IBM PC", [cga640]);

        var frame = demo.Snapshot().Frame!;

        // CGA 640×200 na ekranie 4:3: piksel ramki jest 2,4× wyższy niż szeroki
        frame.PixelAspect.Should().BeApproximately((4.0 / 3.0) / (640.0 / 200.0), 0.001);
        (frame.Width * frame.PixelAspect / frame.Height).Should().BeApproximately(4.0 / 3.0, 0.02);
    }

    [Theory]
    [MemberData(nameof(AllModes))]
    public void Mode_ShouldReproduceAHalfAndHalfImageWithBothColours(string chipKey, string modeId)
    {
        // Lewa połowa czarna, prawa biała: każdy tryb ma czerń i biel (lub bliskie), więc w ramce muszą być oba obszary.
        var mode = PictureModeCatalog.Chips.Single(chip => chip.Key == chipKey).Modes.Single(m => m.Id == modeId);
        var pixels = new uint[64 * 48];
        for (var y = 0; y < 48; y++)
        for (var x = 0; x < 64; x++) pixels[y * 64 + x] = x < 32 ? 0xFF000000 : 0xFFFFFFFF;

        var render = mode.Render(mode.Fit(new PictureImage(64, 48, pixels)), Dither.None);

        render.Mismatches().Should().Be(0);
        var left = render.Expected[(mode.Height / 2) * mode.Width + 2];
        var right = render.Expected[(mode.Height / 2) * mode.Width + mode.Width - 3];
        (right >> 16 & 0xFF).Should().BeGreaterThan(left >> 16 & 0xFF, "prawa strona ma być jaśniejsza niż lewa");
    }

    [Fact]
    public void AllPictureDemos_ShouldPassTheirAutoChecks()
    {
        foreach (var factory in ChipDemoCatalog.Factories.Select(static f => f()).OfType<PicturePreviewDemo>())
        {
            var verdict = factory.RunAuto(CancellationToken.None);
            verdict.Status.Should().Be(VerdictStatus.Passed, $"{factory.Id}: {string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => c.Name + " " + c.Actual))} {verdict.Error}");
        }
    }

    [Fact]
    public void Catalog_ShouldListOnePictureDemoPerChip()
    {
        var demos = ChipDemoCatalog.CreateAll().OfType<PicturePreviewDemo>().ToArray();

        demos.Select(static d => d.Id).Should().BeEquivalentTo(PictureModeCatalog.Chips.Select(static c => $"picture.{c.Key}"));
        demos.Should().OnlyContain(static d => d.Capabilities.HasFlag(DemoCapabilities.Frame));
    }

    [Fact]
    public void Demo_ShouldRenderFrameAndFollowParameters()
    {
        var demo = new PicturePreviewDemo("test", "Test", "Retro", PictureModeCatalog.Chips[0].Modes);

        var first = demo.Snapshot().Frame!;
        demo.SetParameter("mode", 1);
        var second = demo.Snapshot().Frame!;
        demo.SetPicture(new PictureImage(2, 2, [0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0xFFFFFFFF]));
        var third = demo.Snapshot();

        first.Pixels.Should().HaveCount(280 * 240);
        second.Version.Should().BeGreaterThan(first.Version);
        third.Frame!.Version.Should().BeGreaterThan(second.Version);
        third.Text.Should().Contain("obraz użytkownika");
    }

    [Fact]
    public void Fit_ShouldKeepTheScreenAspectRatioAndLetterbox()
    {
        var wide = new PictureImage(200, 100, Enumerable.Repeat(0xFFFF0000u, 200 * 100).ToArray());

        var fitted = wide.Fit(100, 100);   // kwadratowe piksele: 2:1 → pasek 100×50 w środku
        var sideBySide = wide.Fit(320, 200, (4.0 / 3.0) / (320.0 / 200.0));   // piksele CGA węższe niż wysokie

        fitted[50, 0].Should().Be(0xFF000000, "czarny pas u góry");
        fitted[50, 50].Should().Be(0xFFFF0000);
        fitted[50, 99].Should().Be(0xFF000000, "czarny pas u dołu");
        sideBySide[160, 100].Should().Be(0xFFFF0000);
        sideBySide.Width.Should().Be(320);
    }

    [Fact]
    public void Quantizer_ShouldChooseTheTwoColoursOfACellAndDitherToThem()
    {
        uint[] palette = [0xFF000000, 0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0xFFFFFFFF];
        var pixels = new uint[8];
        for (var x = 0; x < 8; x++) pixels[x] = x % 2 == 0 ? 0xFFFF0000 : 0xFF0000FF;
        var image = new PictureImage(8, 1, pixels);

        var cells = Quantizer.ChooseCellColors(image, palette, 8, 1, 2, [0, 1, 2, 3, 4], []);
        var mapped = Quantizer.Map(image, palette, Dither.None, 8, 1, cells);

        cells.Should().ContainSingle().Which.Should().BeEquivalentTo([1, 3]);
        mapped.Should().Equal(1, 3, 1, 3, 1, 3, 1, 3);
        Quantizer.Nearest(0xFF010101, palette).Should().Be(0);
    }

    [Fact]
    public void MedianCut_ShouldReturnTheDominantColours()
    {
        var pixels = new uint[100];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = i < 60 ? 0xFF102030 : 0xFFE0D0C0;

        var palette = Quantizer.MedianCut(new PictureImage(10, 10, pixels), 2);

        palette.Should().Equal(0xFF102030u, 0xFFE0D0C0u);
    }

    [Fact]
    public void TestPattern_ShouldBeDeterministic()
    {
        PictureImage.TestPattern().Argb.Should().Equal(PictureImage.TestPattern().Argb);
        PictureImage.TestPattern(64, 48).Argb.Distinct().Count().Should().BeGreaterThan(8);
    }
}
