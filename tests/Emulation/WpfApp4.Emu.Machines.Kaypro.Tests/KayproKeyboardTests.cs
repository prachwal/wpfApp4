using WpfApp4.Emu.Devices.Z80Sio;
using WpfApp4.Emu.Machines.Kaypro;

namespace WpfApp4.Emu.Machines.Kaypro.Tests;

public sealed class KayproKeyboardTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BulkInputWaitsForFifoWithoutReportingHardwareOverrun(bool serial)
    {
        var sio = new Z80Sio();
        var keyboard = new KayproKeyboard(sio);
        var endpoint = new KayproSioEndpoint(sio);
        foreach (byte value in "HELLO WORLD"u8)
            Assert.True(serial ? endpoint.TryEnqueueInput(value) : keyboard.TryEnqueueInput(value));
        var received = new List<byte>();
        for (int i = 0; i < 11; i++)
        {
            if (serial) endpoint.Advance(1); else keyboard.Advance(1);
            Assert.False(sio.CaptureState().ReceiveOverrun[serial ? 0 : 1]);
            received.Add(sio.In((ushort)(serial ? 0 : 1)));
        }
        Assert.Equal("HELLO WORLD"u8.ToArray(), received);
    }

    [Fact]
    public void HardwareReceiveStillSignalsOverrunWhenFifoIsFull()
    {
        var sio = new Z80Sio();
        for (byte i = 0; i < Z80Sio.ReceiveFifoDepth; i++) Assert.True(sio.TryReceive(i));
        Assert.False(sio.TryReceive(9));
        Assert.True(sio.CaptureState().ReceiveOverrun[1]);
    }
}
