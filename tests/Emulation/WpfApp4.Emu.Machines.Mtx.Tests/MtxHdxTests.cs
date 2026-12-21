using WpfApp4.Emu.Machines.Mtx;
using Xunit;

namespace WpfApp4.Emu.Machines.Mtx.Tests;

public sealed class MtxHdxTests
{
    [Fact]
    public void HdxPortsAreOnlyDecodedWithAnAttachedImage()
    {
        var bus = new MtxBus();
        byte[] image = new byte[256];
        Assert.Throws<InvalidOperationException>(() => bus.SetHdxImage(image));
        bus.SetFdxAttached(true);
        Assert.Equal(0xff, bus.In(0x20));
        bus.SetHdxImage(image);
        bus.Out(0x24, 2);
        bus.Out(0x22, 0x40);
        Assert.Equal(0, bus.In(0x20));
        SelectTarget(bus);
        SendCommand(bus, 0, 0, 0);
        CompleteCommand(bus, 0);
        bus.SetFdxAttached(false);
        Assert.Equal(0xff, bus.In(0x20));
    }

    [Fact]
    public void SixByteCommandsReadAndWriteLinearBlocks()
    {
        var bus = new MtxBus();
        // Explicit local image convention: 256 bytes per block.
        byte[] image = new byte[3 * 256];
        bus.SetFdxAttached(true);
        bus.SetHdxImage(image);
        SelectTarget(bus);
        SendCommand(bus, 0x0a, 1, 2);
        for (int i = 0; i < 512; i++)
        {
            Assert.Equal(0x90, bus.In(0x20));
            bus.Out(0x24, Pattern(i));
        }
        CompleteCommand(bus, 0);
        Assert.All(image[..256], value => Assert.Equal(0, value));
        Assert.Equal(Enumerable.Range(0, 512).Select(Pattern), image[256..]);

        SelectTarget(bus);
        SendCommand(bus, 0x08, 1, 2);
        for (int i = 0; i < 512; i++)
        {
            Assert.Equal(0x98, bus.In(0x20));
            Assert.Equal(Pattern(i), bus.In(0x24));
        }
        CompleteCommand(bus, 0);
    }

    [Fact]
    public void InvalidAddressAndResetDuringWriteDoNotModifyImage()
    {
        var bus = new MtxBus();
        byte[] image = new byte[256];
        bus.SetFdxAttached(true);
        bus.SetHdxImage(image);
        SelectTarget(bus);
        SendCommand(bus, 0x0a, 0, 0); // Zero count denotes 256 blocks.
        CompleteCommand(bus, 2);
        SelectTarget(bus);
        SendCommand(bus, 0x0a, 0, 1);
        bus.Out(0x24, 0xff);
        bus.Reset();
        Assert.Equal(0, bus.In(0x20));
        Assert.All(image, value => Assert.Equal(0, value));
    }

    [Theory]
    [InlineData(0x04)]
    [InlineData(0x06)]
    [InlineData(0x0a)]
    public void FormattingAndWriteProtectedCommandsReturnCheckCondition(byte operation)
    {
        var bus = new MtxBus();
        byte[] image = new byte[256];
        bus.SetFdxAttached(true);
        bus.SetHdxImage(image, writable: operation != 0x0a);
        SelectTarget(bus);
        SendCommand(bus, operation, 0, 1);
        CompleteCommand(bus, 2);
        Assert.All(image, value => Assert.Equal(0, value));
    }

    [Fact]
    public void SnapshotRestoreKeepsMountedImageAndResetsTransport()
    {
        var bus = new MtxBus();
        bus.SetFdxAttached(true);
        bus.SetHdxImage(new byte[256]);
        var snapshot = bus.CaptureState();
        SelectTarget(bus);
        SendCommand(bus, 0x0a, 0, 1);
        bus.Out(0x24, 0xff);
        bus.RestoreState(snapshot);
        Assert.True(bus.HdxImageAttached);
        Assert.Equal(0, bus.In(0x20));
        SelectTarget(bus);
        SendCommand(bus, 0x08, 0, 1);
        Assert.Equal(0, bus.In(0x24));
    }

    private static byte Pattern(int offset) => (byte)((offset >> 8) ^ (offset & 0xff));

    private static void SelectTarget(MtxBus bus)
    {
        bus.Out(0x22, 0);
        Assert.Equal(0, bus.In(0x20) & 0x80);
        bus.Out(0x24, 1);
        bus.Out(0x22, 0x40);
        Assert.Equal(0x80, bus.In(0x20) & 0x80);
        bus.Out(0x22, 0);
    }

    private static void SendCommand(MtxBus bus, byte operation, byte address, byte count)
    {
        byte[] command = [operation, 0, 0, address, count, 0];
        foreach (byte value in command)
        {
            Assert.Equal(0xb0, bus.In(0x20));
            bus.Out(0x24, value);
        }
    }

    private static void CompleteCommand(MtxBus bus, byte expected)
    {
        Assert.Equal(0xb8, bus.In(0x20));
        Assert.Equal(expected, bus.In(0x24));
        Assert.Equal(0xf8, bus.In(0x20));
        Assert.Equal(0, bus.In(0x24));
        Assert.Equal(0, bus.In(0x20));
    }
}
