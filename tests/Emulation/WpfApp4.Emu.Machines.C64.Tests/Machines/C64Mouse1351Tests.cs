using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.C64;

namespace WpfApp4.Emu.Tests.Machines;

public sealed class C64Mouse1351Tests
{
    [Fact]
    public void Move_ShouldEncodePositionInEvenPotValues_AndWrapModulo64()
    {
        var mouse = new C64Mouse1351();

        Assert.Equal(new PaddleState(0xFF, 0xFF, false), mouse.State);
        Assert.Equal(new PaddleState(0, 122, false), mouse.Move(1, -2));
        Assert.Equal(new PaddleState(126, 124, false), mouse.Move(63, 1));
    }

    [Fact]
    public void SetLeftButton_ShouldPreservePositionAndSetFireInput()
    {
        var mouse = new C64Mouse1351();
        mouse.Move(5, 7);

        Assert.Equal(new PaddleState(8, 12, true), mouse.SetLeftButton(true));
        Assert.Equal(new PaddleState(8, 12, false), mouse.SetLeftButton(false));
    }
}
