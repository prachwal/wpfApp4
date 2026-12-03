using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class ChipDemoScenarioLiveTests
{
    private static readonly string[] RegisterScenarioIds = ["test", "reset", "manual"];

    [Fact, Trait("Category", "ChipDemos")]
    public void CrtcStartScenario_ShouldShowStartAddressOnLiveChip()
    {
        var demo = new Crtc6545Demo();
        demo.SelectScenario("start");
        demo.SetParameter("startAddress", 0x1234);

        demo.Snapshot().Registers.Single(static register => register.Name == "START").Text.Should().Be("1234");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void PetCrtc80ScrollScenario_ShouldShowStartAddressOnLiveChip()
    {
        var demo = new PetCrtc80Demo();
        demo.SelectScenario("scroll");
        demo.SetParameter("startAddress", 0x0800);

        demo.Snapshot().Registers.Single(static register => register.Name == "R12").Text.Should().Be("start 0800");
    }

    [Fact(Skip = "Acia6551Demo: w WpfApp4 jest tylko Mos6551 (inny model); wrapper SuperPetAcia6551 z wpf-app nie został przeniesiony. Asercje zostają w źródle wpf-app."), Trait("Category", "ChipDemos")]
    public void AciaTxScenario_ShouldRecordSendOnLiveChip() { }

    [Fact, Trait("Category", "ChipDemos")]
    public void Cpu6809AluScenario_ShouldStoreSumAfterProgramRuns()
    {
        var demo = new Cpu6809AluDemo();
        demo.SelectScenario("alu16");
        demo.Reset();
        demo.Step(100);

        demo.Snapshot().Text.Should().Contain("[1000]=12 35");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Cpu6809AluDemo_ShouldSnapshotBeforeAnyReset()
    {
        // Strona czyta migawkę przy wyborze dema, zanim ktokolwiek wywoła Reset (regresja: NullReferenceException bez CPU w konstruktorze).
        var demo = new Cpu6809AluDemo();

        demo.Snapshot().Registers.Should().NotBeEmpty();
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void AyTriangleScenario_ShouldLoadShapeIntoR13OnLiveChip()
    {
        var demo = new AyEnvelopesDemo();
        demo.SelectScenario("triangle");
        demo.Reset();

        demo.Snapshot().Registers.Single(static register => register.Name == "R0D").Value.Should().Be(10);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void RegisterTesterDemos_ShouldBeGroupedAsTools()
    {
        var demos = ChipDemoCatalog.CreateAll().Where(static demo => demo.Id.StartsWith("regs.", StringComparison.Ordinal)).ToArray();

        demos.Should().NotBeEmpty();
        demos.Select(static demo => demo.Group).Should().OnlyContain(static group => group == "Narzędzia — rejestry");
        demos.Should().OnlyContain(static demo => demo.Scenarios.Select(static scenario => scenario.Id).SequenceEqual(RegisterScenarioIds));
    }
}
