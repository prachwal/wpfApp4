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
        verdict.Checks.Should().HaveCount(10);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void CursorParameter_ShouldMoveCursorAddressInSnapshot()
    {
        var demo = new Crtc6545Demo();
        demo.Reset();
        demo.SetParameter("cursorAddress", 1000);
        demo.Snapshot().Registers.Single(static register => register.Name == "CUR").Text.Should().Be("03E8");
    }
}
