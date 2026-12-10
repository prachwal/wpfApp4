using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class MegaDriveAudioDemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("fm-algorithms"), InlineData("fm-dac"), InlineData("fm-timers"), InlineData("psg-tones"), InlineData("psg-noise")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new MegaDriveAudioDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error);
        verdict.Checks.Count.Should().BeGreaterThanOrEqualTo(5);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Step_ShouldProduceFmAudioAndKeyEvents()
    {
        var demo = new MegaDriveAudioDemo();
        demo.SelectScenario("fm-algorithms");
        demo.Reset();

        demo.Step(53_693_175);

        var snapshot = demo.Snapshot();
        snapshot.Events.Count(static e => e.Text.Contains("klawisz")).Should().BeGreaterThanOrEqualTo(2);
        demo.Audio!.Should().NotBeNull();
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("psg-tones"), InlineData("psg-noise")]
    public void PsgScenario_ShouldPlayAndShowItsRegisters(string scenario)
    {
        var demo = new MegaDriveAudioDemo();
        demo.SelectScenario(scenario);
        demo.Reset();
        demo.SetParameter("hold", 1);

        demo.Step(53_693_175 / 5);

        var snapshot = demo.Snapshot();
        snapshot.Registers.Should().Contain(static r => r.Name == "VOL4");
        snapshot.Traces.Should().NotBeEmpty();
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void DacScenario_ShouldPlayTheTable()
    {
        var demo = new MegaDriveAudioDemo();
        demo.SelectScenario("fm-dac");
        demo.Reset();

        demo.Step(53_693_175 / 10);

        demo.Snapshot().Registers.Should().Contain(static r => r.Name == "DAC" && r.Text == "DAC włączony");
    }
}
