using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Crtc6545DemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void Demo_ShouldPass()
    {
        var demo = new Crtc6545Demo();
        var verdict = demo.RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(18);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void CursorParameter_ShouldMoveCursorAddressInSnapshot()
    {
        var demo = new Crtc6545Demo();
        demo.Reset();
        demo.SetParameter("cursorAddress", 1000);
        demo.Snapshot().Registers.Single(static register => register.Name == "CUR").Text.Should().Be("03E8");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Strobe_ShouldLatchLightPenAddressAndRecordEvent()
    {
        var demo = new Crtc6545Demo();
        demo.Reset();
        demo.Step(114 * 8 * 3 + 20);

        demo.SetParameter("strobe", 1);

        demo.Snapshot().Events.Should().Contain(static e => e.Source == "LPEN");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void CharHeightParameter_ShouldChangeFrameLength()
    {
        var demo = new Crtc6545Demo();
        demo.Reset();
        demo.SetParameter("charHeight", 15);
        demo.Step(114 * (32 * 16 + 6) * 3);

        demo.Snapshot().Events.Count(static e => e.Source == "VSYNC").Should().Be(3);
    }
}
