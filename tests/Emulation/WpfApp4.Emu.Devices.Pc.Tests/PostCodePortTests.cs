using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Devices.Pc.Tests;

public sealed class PostCodePortTests
{
    [Fact]
    public void Port_ShouldRememberLastCodeAndRecentHistory()
    {
        var port = new PostCodePort();
        Assert.Null(port.LastCode);
        Assert.Empty(port.Recent);
        Assert.Equal(0xFF, port.In(0x80)); // open bus, like a real PC

        for (byte code = 1; code <= 20; code++) port.Out(0x80, code);
        Assert.Equal((byte?)20, port.LastCode);
        Assert.Equal(20, port.WriteCount);
        Assert.Equal(PostCodePort.HistoryLength, port.Recent.Count);
        Assert.Equal(5, port.Recent[0]);   // oldest kept
        Assert.Equal(20, port.Recent[^1]);

        port.Reset();
        Assert.Null(port.LastCode);
        Assert.Equal(0, port.WriteCount);
    }
}
