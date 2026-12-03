using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class ChipDemoScenarioLiveTests
{
    private static readonly string[] RegisterScenarioIds = ["test", "reset", "manual"];

    [Fact(Skip = "Crtc6545Demo: Zależy od demonstracji etapu 3 (układ nie jest jeszcze w WpfApp4.Emu.ChipDemos); asercje zostają w źródle wpf-app."), Trait("Category", "ChipDemos")]
    public void CrtcStartScenario_ShouldShowStartAddressOnLiveChip() { }

    [Fact(Skip = "PetCrtc80Demo: Zależy od demonstracji etapu 3 (układ nie jest jeszcze w WpfApp4.Emu.ChipDemos); asercje zostają w źródle wpf-app."), Trait("Category", "ChipDemos")]
    public void PetCrtc80ScrollScenario_ShouldShowStartAddressOnLiveChip() { }

    [Fact(Skip = "Acia6551Demo: Zależy od demonstracji etapu 3 (układ nie jest jeszcze w WpfApp4.Emu.ChipDemos); asercje zostają w źródle wpf-app."), Trait("Category", "ChipDemos")]
    public void AciaTxScenario_ShouldRecordSendOnLiveChip() { }

    [Fact(Skip = "Cpu6809AluDemo: Zależy od demonstracji etapu 3 (układ nie jest jeszcze w WpfApp4.Emu.ChipDemos); asercje zostają w źródle wpf-app."), Trait("Category", "ChipDemos")]
    public void Cpu6809AluScenario_ShouldStoreSumAfterProgramRuns() { }

    [Fact(Skip = "AyEnvelopesDemo: Zależy od demonstracji etapu 3 (układ nie jest jeszcze w WpfApp4.Emu.ChipDemos); asercje zostają w źródle wpf-app."), Trait("Category", "ChipDemos")]
    public void AyTriangleScenario_ShouldLoadShapeIntoR13OnLiveChip() { }

    [Fact, Trait("Category", "ChipDemos")]
    public void RegisterTesterDemos_ShouldBeGroupedAsTools()
    {
        var demos = ChipDemoCatalog.CreateAll().Where(static demo => demo.Id.StartsWith("regs.", StringComparison.Ordinal)).ToArray();

        demos.Should().NotBeEmpty();
        demos.Select(static demo => demo.Group).Should().OnlyContain(static group => group == "Narzędzia — rejestry");
        demos.Should().OnlyContain(static demo => demo.Scenarios.Select(static scenario => scenario.Id).SequenceEqual(RegisterScenarioIds));
    }
}
