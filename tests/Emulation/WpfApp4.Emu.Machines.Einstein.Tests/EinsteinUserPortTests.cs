using WpfApp4.Emu.Machines.Einstein;
using Xunit;

namespace WpfApp4.Emu.Machines.Einstein.Tests;

public sealed class EinsteinUserPortTests
{
    [Fact]
    public void UserPortInputAndOutputSurvivePrinterAccessAndRestore()
    {
        EinsteinBus bus = new();
        bus.Out(0x33, 0x4f); // Port B input mode
        bus.SetUserPortInput(0xa5);
        bus.StrobeUserPort();
        Assert.Equal(0xa5, bus.In(0x32));
        var state = bus.CaptureState();
        bus.SetUserPortInput(0x55);
        bus.RestoreState(state);
        Assert.Equal(0xa5, bus.In(0x32));
        List<byte> output = [];
        bus.UserPortOutput += output.Add;
        bus.Out(0x33, 0x0f); // Port B output mode
        bus.Out(0x32, 0x69);
        Assert.Equal(0x69, output[^1]);
    }
}
