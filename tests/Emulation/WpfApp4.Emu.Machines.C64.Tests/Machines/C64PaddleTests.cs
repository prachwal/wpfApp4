using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Devices;

namespace WpfApp4.Emu.Tests.Machines;

public sealed class C64PaddleTests
{
    [Theory]
    [InlineData(1, false, TvStandard.Pal)]
    [InlineData(1, false, TvStandard.Ntsc)]
    [InlineData(2, false, TvStandard.Pal)]
    [InlineData(2, false, TvStandard.Ntsc)]
    [InlineData(1, true, TvStandard.Pal)]
    [InlineData(1, true, TvStandard.Ntsc)]
    [InlineData(2, true, TvStandard.Pal)]
    [InlineData(2, true, TvStandard.Ntsc)]
    public void SelectedPaddle_ShouldReachSidPotRegisters(int port, bool cycle, TvStandard region)
    {
        var built = cycle
            ? C64CycleMachine.Create(C64Machine.CreateTestRoms(), region: region)
            : C64Machine.Create(C64Machine.CreateTestRoms(), region);
        var bus = built.Machine.Bus;
        var paddles = Assert.IsAssignableFrom<IPaddleInput>(bus);
        paddles.SetPaddle(1, new PaddleState(0x24, 0x68, false));
        paddles.SetPaddle(2, new PaddleState(0x9A, 0xDC, false));

        bus.Write(0xDC02, 0xC0);
        bus.Write(0xDC00, port == 1 ? (byte)0x40 : (byte)0x80);
        ((IDevice)bus).Advance(MosPotentiometerSampleCycles);

        Assert.Equal(port == 1 ? (byte)0x24 : (byte)0x9A, bus.Read(0xD419));
        Assert.Equal(port == 1 ? (byte)0x68 : (byte)0xDC, bus.Read(0xD41A));
    }

    [Theory]
    [InlineData(1, 0xDC01)]
    [InlineData(2, 0xDC00)]
    public void PaddleButton_ShouldPullItsPortFireLineLow(int port, int ciaAddress)
    {
        var bus = C64Machine.Create(C64Machine.CreateTestRoms()).Machine.Bus;
        var paddles = Assert.IsAssignableFrom<IPaddleInput>(bus);
        paddles.SetPaddle(port, new PaddleState(0xFF, 0xFF, true));

        Assert.True(paddles.GetPaddle(port).Button);
        Assert.Equal(JoystickButtons.Fire, ((IJoystickInput)bus).GetJoystick(port) & JoystickButtons.Fire);
        Assert.Equal(0u, bus.Read((uint)ciaAddress) & (uint)JoystickButtons.Fire);
    }

    private const int MosPotentiometerSampleCycles = 512;
}
