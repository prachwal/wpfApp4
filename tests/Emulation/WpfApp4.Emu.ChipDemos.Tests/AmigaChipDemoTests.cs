using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;
using WpfApp4.Emu.ChipDemos.Picture;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

[Trait("Category", "ChipDemos")]
public sealed class AmigaChipDemoTests
{
    [Theory]
    [InlineData("amiga.paula")]
    [InlineData("amiga.denise")]
    [InlineData("picture.amiga")]
    public void CatalogIncludesAmigaDemoAndAutoChecksPass(string id)
    {
        var demo = ChipDemoCatalog.CreateAll().Single(item => item.Id == id);

        var verdict = demo.RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed,
            string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")));
    }

    [Fact]
    public void PaulaDemo_EmitsAudioAndRespondsToFilterAndChannelParameters()
    {
        var demo = new AmigaPaulaDemo();
        demo.Reset();
        demo.ClockHz.Should().Be(7_093_790);
        demo.Capabilities.Should().Be(DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Registers | DemoCapabilities.Events);

        demo.Step(200_000);
        var initial = demo.Snapshot();
        initial.Traces.Should().Contain(trace => trace.Name == "audio");
        initial.Events.Should().Contain(e => e.Source == "IRQ");
        initial.Registers.Select(static r => r.Name).Should().Contain(["AUD0PER", "AUD1PER", "AUD2PER", "AUD3PER", "AUD0VOL", "AUD1VOL", "AUD2VOL", "AUD3VOL", "DMACON", "FILTER"]);
        initial.Registers.Single(static r => r.Name == "FILTER").Value.Should().Be(0);

        demo.SetParameter("filter", 1);
        demo.SetParameter("channel", 2);
        demo.Step(100_000);
        var updated = demo.Snapshot();
        updated.Registers.Single(static r => r.Name == "FILTER").Value.Should().Be(1);
        updated.Registers.Single(static r => r.Name == "AUD2VOL").Value.Should().Be(64);
        updated.Registers.Single(static r => r.Name == "AUD0VOL").Value.Should().Be(0);
    }

    [Fact]
    public void DeniseDemo_RendersAllSixModesAndSupportsInterlaceAndCollisions()
    {
        var demo = new AmigaDeniseDemo();
        demo.Reset();
        var hashes = new HashSet<ulong>();
        long previousVersion = 0;

        for (var mode = 0; mode <= 5; mode++)
        {
            if (mode > 0) demo.SetParameter("mode", mode);
            var snapshot = demo.Snapshot();
            var frame = snapshot.Frame!;

            frame.Width.Should().Be(640);
            frame.Height.Should().Be(512);
            frame.Version.Should().BeGreaterThan(previousVersion);
            frame.PixelAspect.Should().BeApproximately((4.0 / 3.0) / (640.0 / 512.0), 0.001);
            frame.Resolution.Should().Be(mode == 1 ? (640, 256) : (320, 256));
            previousVersion = frame.Version;
            hashes.Add(frame.Pixels.Aggregate(17UL, (hash, pixel) => hash * 31 + pixel));

            snapshot.Registers.Select(static r => r.Name).Should().Contain(["BPLCON0", "BPLCON1", "BPLCON2", "DIWSTRT", "DDFSTRT", "CLXDAT"]);
        }

        hashes.Should().HaveCount(6);

        // Tryb 5 (sprite'y): kolizja CLXDAT powinna być niezerowa w bitach kolizji (< bit 15).
        var spriteClx = demo.Snapshot().Registers.Single(static r => r.Name == "CLXDAT").Value;
        (spriteClx & 0xFF).Should().NotBe(0);

        // Przeplot LACE: rozdzielczość pionowa rośnie do 512 linii.
        demo.SetParameter("lace", 1);
        demo.Snapshot().Frame!.Resolution.Should().Be((320, 512));
        demo.SetParameter("mode", 1);
        demo.Snapshot().Frame!.Resolution.Should().Be((640, 512));
    }

    [Fact]
    public void AmigaPictureModes_MatchQuantizedOcsOutputPixelForPixel()
    {
        var chip = PictureModeCatalog.Chips.Single(static c => c.Key == "amiga");
        chip.Modes.Should().HaveCount(2);

        var lores = chip.Modes.Single(static m => m.Id == "lores");
        var hires = chip.Modes.Single(static m => m.Id == "hires");

        (lores.Width, lores.Height).Should().Be((320, 256));
        (hires.Width, hires.Height).Should().Be((640, 256));

        var pattern = PictureImage.TestPattern();
        var loresRender = lores.Render(lores.Fit(pattern), Dither.FloydSteinberg);
        var hiresRender = hires.Render(hires.Fit(pattern), Dither.FloydSteinberg);

        loresRender.Mismatches().Should().Be(0);
        hiresRender.Mismatches().Should().Be(0);
        loresRender.Expected.Distinct().Count().Should().BeInRange(2, 32);
        hiresRender.Expected.Distinct().Count().Should().BeInRange(2, 16);
    }
}
