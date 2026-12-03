using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Dma8237DemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void Demo_ShouldPass()
    {
        var demo = new Dma8237Demo();
        var verdict = demo.RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(18);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Step_ShouldTransferAndRecordTerminalCount()
    {
        var demo = new Dma8237Demo();
        demo.Reset();
        demo.Step(4 * 4);

        var snapshot = demo.Snapshot();
        snapshot.Events.Should().ContainSingle(static e => e.Source == "TC");
        snapshot.Registers.Single(static r => r.Name == "CNT2").Text.Should().Be("65535");
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("program", 2)]
    [InlineData("single", 1)]
    [InlineData("autoinit", 2)]
    [InlineData("mask", 0)]
    [InlineData("modes", 1)]
    [InlineData("pages", 2)]
    public void EveryScenario_ShouldProgramItsChannelIntoLiveChip(string scenarioId, int channel)
    {
        var demo = new Dma8237Demo();
        demo.SelectScenario(scenarioId);
        demo.Reset();

        demo.Values["channel"].Should().Be(channel);
        demo.Snapshot().Registers.Should().Contain(register => register.Name == $"ADR{channel}");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SingleScenario_ShouldRaiseTcAfterFiveTransfers()
    {
        var demo = new Dma8237Demo();
        demo.SelectScenario("single");
        demo.Reset();

        demo.Step(4 * 4);
        demo.Snapshot().Events.Should().NotContain(static e => e.Source == "TC");

        demo.Step(4);
        demo.Snapshot().Events.Should().ContainSingle(static e => e.Source == "TC");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void AutoInitScenario_ShouldReloadBaseAddressAndCountAfterEachTc()
    {
        var demo = new Dma8237Demo();
        demo.SelectScenario("autoinit");
        demo.Reset();

        demo.Step(4 * 3);
        var snapshot = demo.Snapshot();
        snapshot.Events.Should().ContainSingle(static e => e.Source == "TC");
        snapshot.Registers.Single(static r => r.Name == "ADR2").Text.Should().Be("0x1000");
        snapshot.Registers.Single(static r => r.Name == "CNT2").Text.Should().Be("2");

        demo.Step(4 * 3);
        demo.Snapshot().Events.Count(static e => e.Source == "TC").Should().Be(2);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void MaskScenario_ShouldBlockTransfersOnLiveChannelWithoutMovingAddress()
    {
        var demo = new Dma8237Demo();
        demo.SelectScenario("mask");
        demo.Reset();
        demo.SetParameter("mask", 1);

        demo.Step(4 * 10);

        var snapshot = demo.Snapshot();
        snapshot.Events.Should().NotContain(static e => e.Source == "TC");
        snapshot.Registers.Single(static r => r.Name == "ADR0").Text.Should().Be("0x2000");
        snapshot.Registers.Single(static r => r.Name == "CNT0").Text.Should().Be("9");
    }
}
