using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class ZxUlaDemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("screen"), InlineData("flash"), InlineData("interrupt"), InlineData("port"), InlineData("beeper")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new ZxUlaDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error);
        verdict.Checks.Count.Should().BeGreaterThanOrEqualTo(4);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void BorderChoice_ShouldChangeTheFrameAndThePortRegister()
    {
        var demo = new ZxUlaDemo();
        demo.SelectScenario("screen");
        demo.Reset();

        demo.SetParameter("border", 2);

        var snapshot = demo.Snapshot();
        snapshot.Frame!.Pixels[0].Should().Be(0xFFD70000u);
        snapshot.Registers.Should().Contain(static r => r.Name == "FE (zapis)" && (r.Value & 7) == 2);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void FlashAttribute_ShouldAlternateAfter16Frames()
    {
        var demo = new ZxUlaDemo();
        demo.SelectScenario("flash");
        demo.Reset();
        demo.SetParameter("flash", 1);
        demo.SetParameter("beephz", 0);
        var normal = demo.Snapshot().Frame!.Pixels;

        demo.SetParameter("frames", 16);
        demo.SetParameter("run", 1);

        demo.Snapshot().Frame!.Pixels.Should().NotEqual(normal);
        demo.Snapshot().Registers.Should().Contain(static r => r.Name == "FLASH" && r.Value == 1);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Step_ShouldProduceBeeperAudioAndKeyShouldShowInPortRead()
    {
        var demo = new ZxUlaDemo();
        demo.SelectScenario("beeper");
        demo.Reset();
        demo.Step(350_000);
        demo.Snapshot().Traces.Should().NotBeEmpty();

        demo.SelectScenario("port");
        demo.Reset();
        demo.SetParameter("keyrow", 1);
        demo.SetParameter("keycol", 0);
        demo.SetParameter("key", 1);
        demo.Snapshot().Registers.Should().Contain(static r => r.Name == "FE (odczyt)" && r.Value == 0xBE);
    }
}
