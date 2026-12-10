using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Dma16BitDemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void Demo_ShouldPass()
    {
        var verdict = new Dma16BitDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(7);
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("ch5", 0x34)]
    [InlineData("page", 0xA5)]
    [InlineData("cascade", 0x00)]
    [InlineData("count0", 0x00)]
    public void EveryScenario_ShouldProgramItsPageRegisterIntoLiveChip(string scenarioId, byte page)
    {
        var demo = new Dma16BitDemo();
        demo.SelectScenario(scenarioId);
        demo.Reset();

        demo.Snapshot().Registers.Single(static r => r.Name == "PAGE5").Value.Should().Be(page);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Ch5Scenario_ShouldTransferWordAtByteAddressFromPageAndOffset()
    {
        var demo = new Dma16BitDemo();
        demo.SelectScenario("ch5");
        demo.Reset();

        demo.SetParameter("transfer", 1);

        demo.Snapshot().Events.Should().ContainSingle(static e => e.Source == "DMA5" && e.Text == "342468");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void PageScenario_ShouldBuildPhysicalAddressAndTerminate()
    {
        var demo = new Dma16BitDemo();
        demo.SelectScenario("page");
        demo.Reset();

        demo.SetParameter("transfer", 1);

        demo.Snapshot().Events.Should().ContainSingle(static e => e.Source == "DMA5" && e.Text == "A40002 TC");
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData(6, "PAGE6", 0x89, "120200")]
    [InlineData(7, "PAGE7", 0x8A, "120200")]
    public void Ch67Scenario_ShouldUseTheChannelOwnPageRegister(int channel, string pageName, int pagePort, string address)
    {
        var demo = new Dma16BitDemo();
        demo.SelectScenario("ch67");
        demo.Reset();
        demo.SetParameter("channel", channel);

        demo.SetParameter("transfer", 1);

        var snapshot = demo.Snapshot();
        snapshot.Registers.Single(r => r.Name == pageName).Offset.Should().Be(pagePort);
        snapshot.Events.Should().ContainSingle(e => e.Source == $"DMA{channel}" && e.Text == address);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Count0Scenario_ShouldTerminateAfterOneWord()
    {
        var demo = new Dma16BitDemo();
        demo.SelectScenario("count0");
        demo.Reset();

        demo.SetParameter("transfer", 1);

        demo.Snapshot().Events.Should().ContainSingle(static e => e.Source == "DMA5" && e.Text == "004000 TC");
    }
}
