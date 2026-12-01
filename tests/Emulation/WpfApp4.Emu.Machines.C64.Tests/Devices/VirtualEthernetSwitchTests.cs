using WpfApp4.Emu.Machines.C64.Cartridges;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class VirtualEthernetSwitchTests
{
    [Fact]
    public void FramesAreCopiedToOtherPortsOnly()
    {
        var network = new VirtualEthernetSwitch();
        using var first = network.Connect();
        using var second = network.Connect();
        byte[] frame = [1, 2, 3];
        first.Send(frame);
        frame[0] = 9;
        Assert.False(first.TryReceive(out _));
        Assert.True(second.TryReceive(out var received));
        Assert.Equal(new byte[] { 1, 2, 3 }, received);
        second.Send([4, 5]);
        Assert.True(first.TryReceive(out received));
        Assert.Equal(new byte[] { 4, 5 }, received);
    }

    [Fact]
    public void FullQueueDropsNewFramesAndDisconnectedPortsCannotSend()
    {
        var network = new VirtualEthernetSwitch();
        using var first = network.Connect();
        using var second = network.Connect();
        for (int i = 0; i < 65; i++) first.Send([(byte)i]);
        Assert.Equal(1, second.Dropped);
        for (int i = 0; i < 64; i++)
        {
            Assert.True(second.TryReceive(out var frame));
            Assert.Equal(new byte[] { (byte)i }, frame);
        }
        second.Dispose();
        second.Send([1]);
        Assert.False(first.TryReceive(out _));
    }

    [Fact]
    public void ReconnectedPortStartsEmptyAndTrafficStaysWithinItsSwitch()
    {
        var network = new VirtualEthernetSwitch();
        using var other = new VirtualEthernetSwitch().Connect();
        using var sender = network.Connect();
        using var previous = network.Connect();
        sender.Send([1]);
        using var current = previous.Reconnect();
        Assert.Equal(previous.Id, current.Id);
        previous.Dispose();
        Assert.False(current.TryReceive(out _));
        previous.Send([2]);
        Assert.False(sender.TryReceive(out _));
        sender.Send([3]);
        Assert.True(current.TryReceive(out var frame));
        Assert.Equal(new byte[] { 3 }, frame);
        Assert.False(other.TryReceive(out _));
    }
}
