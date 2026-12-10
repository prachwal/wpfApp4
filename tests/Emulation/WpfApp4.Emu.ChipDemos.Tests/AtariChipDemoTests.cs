using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;
using WpfApp4.Emu.Machines.Atari800.Chips;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

[Trait("Category", "ChipDemos")]
public sealed class AtariChipDemoTests
{
    [Theory]
    [InlineData("atari.antic")]
    [InlineData("atari.gtia")]
    [InlineData("atari.pokey")]
    [InlineData("atari.pokey.audio")]
    public void DedicatedChipDemoPasses(string id)
    {
        var demo = ChipDemoCatalog.CreateAll().Single(item => item.Id == id);

        demo.RunAuto(CancellationToken.None).Status.Should().Be(VerdictStatus.Passed);
    }

    [Theory]
    [InlineData("basic")]
    [InlineData("modes")]
    [InlineData("pm")]
    [InlineData("collision")]
    [InlineData("priority")]
    public void GtiaScenarioPasses(string scenario)
    {
        var demo = ChipDemoCatalog.CreateAll().Single(item => item.Id == "atari.gtia");

        var verdict = demo.RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: oczekiwano {check.Expected}, jest {check.Actual}")));
    }

    [Theory]
    [InlineData("modes")]
    [InlineData("hscrol")]
    [InlineData("vscrol")]
    [InlineData("chactl")]
    [InlineData("dli")]
    public void AnticScenarioPasses(string scenario)
    {
        var demo = ChipDemoCatalog.CreateAll().Single(item => item.Id == "atari.antic");

        var verdict = demo.RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: oczekiwano {check.Expected}, jest {check.Actual}")));
    }

    [Fact]
    public void AnticScrollAndCharacterControlChangeTheFrame()
    {
        var demo = ChipDemoCatalog.CreateAll().Single(item => item.Id == "atari.antic");
        demo.Reset();
        var reference = demo.Snapshot().Frame!.Pixels.ToArray();

        foreach (var (key, value) in new[] { ("hscrol", 3d), ("vscrol", 3d), ("chactl", 2d), ("dli", 1d) })
        {
            demo.Reset();
            demo.SetParameter(key, value);
            demo.Snapshot().Frame!.Pixels.Should().NotEqual(reference, $"{key} zmienia obraz");
        }
    }

    [Fact]
    public void GtiaSpritesToggleDrawsPlayersAndLatchesCollisions()
    {
        var demo = ChipDemoCatalog.CreateAll().Single(item => item.Id == "atari.gtia");
        demo.Reset();
        var without = demo.Snapshot().Frame!.Pixels.ToArray();

        demo.SetParameter("sprites", 1);

        var snapshot = demo.Snapshot();
        snapshot.Frame!.Pixels.Should().NotEqual(without);
        snapshot.Registers.Single(register => register.Name == "P0PF").Value.Should().NotBe(0);
        snapshot.Registers.Single(register => register.Name == "P0PL").Value.Should().Be(0x02, "gracze 0 i 1 nakładają się przy HPOSP0 = $80");
    }

    [Fact]
    public void GtiaDemoProvidesFrameAndPokeyDemoProvidesAudio()
    {
        var gtia = ChipDemoCatalog.CreateAll().Single(item => item.Id == "atari.gtia");
        var pokey = ChipDemoCatalog.CreateAll().Single(item => item.Id == "atari.pokey");

        gtia.Snapshot().Frame.Should().NotBeNull();
        pokey.Step(50_000);
        pokey.Snapshot().Traces.Should().Contain(trace => trace.Name == "audio");
    }

    [Fact]
    public void GtiaModeChoiceUpdatesFrameAndSurvivesReset()
    {
        var demo = ChipDemoCatalog.CreateAll().Single(item => item.Id == "atari.gtia");
        demo.Parameters.Should().ContainSingle(parameter => parameter.Key == "mode" && parameter.Kind == DemoParameterKind.Choice);
        demo.Reset();
        var standard = demo.Snapshot().Frame!;
        var previousVersion = standard.Version;
        var images = new List<uint[]> { standard.Pixels };
        var expectedColors = new[] { 4, 16, 9, 16 };
        standard.Pixels.Distinct().Should().HaveCount(expectedColors[0]);

        foreach (var mode in new[] { 1d, 2d, 3d })
        {
            demo.SetParameter("mode", mode);
            var frame = demo.Snapshot().Frame!;
            frame.Version.Should().BeGreaterThan(previousVersion);
            previousVersion = frame.Version;
            images.Add(frame.Pixels);
            frame.Pixels.Distinct().Should().HaveCount(expectedColors[(int)mode]);
            demo.Snapshot().Registers.Single(register => register.Name == "PRIOR").Value.Should().Be((byte)((int)mode << 6));
        }

        images.Select(pixels => pixels.Aggregate(17UL, (hash, pixel) => hash * 31 + pixel)).Distinct().Should().HaveCount(4);
        demo.Reset();
        demo.Values["mode"].Should().Be(3);
        demo.Snapshot().Registers.Single(register => register.Name == "PRIOR").Value.Should().Be(0xC0);
        demo.Snapshot().Frame!.Pixels.Should().Equal(images[3]);
        demo.Snapshot().Frame!.Resolution.Should().Be((80, AtariGtia.Height));
    }

    [Fact]
    public void AnticDemoProvidesAllDisplayModesAndRefreshesFrame()
    {
        var demo = ChipDemoCatalog.CreateAll().Single(item => item.Id == "atari.antic");
        var parameter = demo.Parameters.Should().ContainSingle(item => item.Key == "mode" && item.Kind == DemoParameterKind.Choice).Subject;
        parameter.Choices.Should().HaveCount(14);
        demo.Parameters.Should().ContainSingle(item => item.Key == "standard" && item.Kind == DemoParameterKind.Choice)
            .Which.Choices.Should().Contain(choice => choice.Label == "PAL");
        demo.Parameters.Should().ContainSingle(item => item.Key == "width" && item.Kind == DemoParameterKind.Choice)
            .Which.Choices.Should().HaveCount(3);
        demo.Reset();
        var before = demo.Snapshot().Frame!;
        before.PixelAspect.Should().BeApproximately(0.857, 0.001);
        before.Resolution.Should().Be((40, 24));
        before.ResolutionUnit.Should().Be("znaków");
        var hashes = new HashSet<ulong> { before.Pixels.Aggregate(17UL, (hash, pixel) => hash * 31 + pixel) };
        var previousVersion = before.Version;
        for (var mode = 3; mode <= 15; mode++)
        {
            demo.SetParameter("mode", mode);
            var frame = demo.Snapshot().Frame!;
            frame.Version.Should().BeGreaterThan(previousVersion);
            previousVersion = frame.Version;
            hashes.Add(frame.Pixels.Aggregate(17UL, (hash, pixel) => hash * 31 + pixel));
        }
        hashes.Should().HaveCount(14);
        var after = demo.Snapshot().Frame!;
        after.Resolution.Should().Be((320, 192));
        after.ResolutionUnit.Should().Be("px");
        after.PixelAspect.Should().BeApproximately(0.857, 0.001);
        demo.RunAuto(CancellationToken.None).Status.Should().Be(VerdictStatus.Passed);

        demo.SetParameter("standard", 1);
        demo.ClockHz.Should().Be(AtariPokey.PalClockHz);
        demo.Snapshot().Frame!.PixelAspect.Should().BeApproximately(1.04, 0.001);
        demo.Reset();
        demo.Values["standard"].Should().Be(1);
        demo.RunAuto(CancellationToken.None).Status.Should().Be(VerdictStatus.Passed);

        demo.SetParameter("mode", 2);
        demo.SetParameter("width", 1);
        demo.Snapshot().Frame!.Resolution.Should().Be((32, 24));
        demo.SetParameter("width", 3);
        demo.Snapshot().Frame!.Resolution.Should().Be((48, 24));
    }

    [Fact]
    public void NtscPaletteHasFifteenDistinctHuesAndSixteenGrays()
    {
        // atari800 colours_ntsc.c: krok odcienia 26,8 stopnia (nie 360/14, bo wtedy odcienie 1 i 15 byłyby identyczne).
        Enumerable.Range(0, 16).Select(hue => AtariPalette.ToArgb((byte)(hue << 4 | 0x08)))
            .Distinct().Should().HaveCount(16);
        // GTIA 9 zachowuje bit 0 jasności: 16 poziomów szarości, a nie 15 (jasności 14 i 15 nie zlewają się w biel).
        Enumerable.Range(0, 16).Select(luminance => AtariPalette.ToArgb((byte)luminance, preserveLowLuminanceBit: true))
            .Distinct().Should().HaveCount(16);
    }
}
