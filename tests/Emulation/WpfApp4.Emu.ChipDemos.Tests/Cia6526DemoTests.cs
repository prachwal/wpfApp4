using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Cia6526DemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData(typeof(Cia6526TimersDemo), 14)]
    [InlineData(typeof(Cia6526TodDemo), 7)]
    [InlineData(typeof(Cia6526SerialDemo), 3)]
    [InlineData(typeof(Cia6526JoystickDemo), 6)]
    public void Demo_ShouldPass(Type demoType, int checks)
    {
        var demo = (ChipDemo)Activator.CreateInstance(demoType)!;
        var verdict = demo.RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(checks);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void JoystickDemo_ShouldMapAll32Combinations()
    {
        var demo = new Cia6526JoystickDemo();
        for (var i = 0; i < 32; i++)
        {
            demo.SetPad(new(true, (JoystickButtons)i, 0, 0));
            (demo.Snapshot().Registers.Single(static register => register.Name == "PRA").Value & 0x1F).Should().Be((byte)(~i & 0x1F));
        }
        demo.SetPad(new(true, JoystickButtons.Left | JoystickButtons.Fire, 0, 0));
        demo.Snapshot().Leds.Where(static led => led.Lit).Select(static led => led.Name).Should().BeEquivalentTo("LEWO", "OGIEŃ");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void DirectionsScenario_ShouldMapPadToPortB()
    {
        var demo = new Cia6526JoystickDemo();
        demo.SelectScenario("directions");
        demo.Reset();
        demo.SetPad(new(true, JoystickButtons.Left, 0, 0));

        (demo.Snapshot().Registers.Single(static register => register.Name == "PRB").Value & 0x1F).Should().Be((byte)(~(byte)JoystickButtons.Left & 0x1F));
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void CascadeScenario_ShouldCountTimerAUnderflowsInTimerB()
    {
        var demo = new Cia6526TimersDemo();
        demo.SelectScenario("cascade");
        demo.Reset();
        demo.Step(4000);

        (demo.Snapshot().Registers.Single(static register => register.Name == "ICR").Value & 0x02).Should().NotBe(0);
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("hz50", 50)]
    [InlineData("hz60", 60)]
    public void TodScenario_ShouldAdvanceSecondOncePerSecond(string scenarioId, int hz)
    {
        var demo = new Cia6526TodDemo();
        demo.SelectScenario(scenarioId);
        demo.Reset();
        demo.Step((long)demo.ClockHz);

        demo.Values["todHz"].Should().Be(hz);
        demo.Snapshot().Registers.Single(static register => register.Name == "TODSEC").Value.Should().Be(0x59);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SerialOutScenario_ShouldShiftEightBitsOnCnt()
    {
        var demo = new Cia6526SerialDemo();
        demo.SelectScenario("out");
        demo.Reset();
        demo.Step(200);

        demo.Snapshot().Events.Count(static item => item.Source == "CNT" && item.Text == "↑").Should().Be(8);
    }
}
