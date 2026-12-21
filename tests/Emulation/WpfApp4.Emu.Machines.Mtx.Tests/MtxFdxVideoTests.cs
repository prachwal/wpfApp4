using WpfApp4.Emu.Machines.Mtx;
using Xunit;

namespace WpfApp4.Emu.Machines.Mtx.Tests;

public sealed class MtxFdxVideoTests
{
    [Fact]
    public void PortsLatchCharactersAndAttributesAtTheSelectedAddress()
    {
        var video = new MtxFdxVideo();
        video.Out(0x32, (byte)'A');
        video.Out(0x33, 2);
        video.Out(0x31, 0xe0);
        video.Out(0x30, 0);
        video.Out(0x31, 0);
        Assert.Equal((byte)'A', video.In(0x32));
        Assert.Equal((byte)2, video.In(0x33));
        Assert.StartsWith("A ", video.ReadText(), StringComparison.Ordinal);
        Assert.Contains(0xff00ff00u, video.Render().ToArray());
    }

    [Fact]
    public void DisplayStartAndStateAreRestoredThroughTheBus()
    {
        var bus = new MtxBus();
        bus.SetFdxAttached(true);
        bus.Out(0x32, (byte)'Z');
        bus.Out(0x31, 0xc0);
        bus.Out(0x30, 42);
        bus.Out(0x38, 13);
        bus.Out(0x39, 42);
        Assert.StartsWith("Z ", bus.ReadFdxText(), StringComparison.Ordinal);
        var snapshot = bus.CaptureState();
        bus.Reset();
        Assert.StartsWith("  ", bus.ReadFdxText(), StringComparison.Ordinal);
        bus.RestoreState(snapshot);
        Assert.StartsWith("Z ", bus.ReadFdxText(), StringComparison.Ordinal);
        Assert.Equal((MtxFdxVideo.Width, MtxFdxVideo.Height), bus.FrameSize);
        bus.SetFdxAttached(false);
        Assert.Empty(bus.ReadFdxText());
    }
}
