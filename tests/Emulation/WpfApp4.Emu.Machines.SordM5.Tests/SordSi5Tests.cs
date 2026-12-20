using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordSi5Tests
{
    [Fact]
    public void SerialIsOptionalAndMirrorsDataAndControl()
    {
        SordM5Bus bus = new();
        Assert.Equal(0xff, bus.In(0x61));

        bus.SetSi5Attached(true);
        Assert.Equal(0x85, bus.In(0x6f));
        byte? transmitted = null;
        bus.Si5!.Transmitted += value => transmitted = value;
        bus.Out(0x6f, 0x4d); // 8N1 x1
        bus.Out(0x61, 0x01);
        bus.Out(0x6e, 0x5a);
        bus.Advance(1000);
        Assert.Null(transmitted);

        bus.Out(2, 0x47); // Counter, external clock / 8
        bus.Out(2, 2);
        bus.Advance(159);
        Assert.Null(transmitted);
        bus.Advance(1);
        Assert.Equal((byte)0x5a, transmitted);
        Assert.Equal(0x85, bus.In(0x61));

        bus.SetSi5Attached(false);
        Assert.Equal(0xff, bus.In(0x6f));
    }

    [Fact]
    public void ReceiveResumesFromSnapshotAndInterruptsOnCtcChannelOne()
    {
        SordM5Bus bus = new();
        bus.SetSi5Attached(true);
        bus.Out(0, 0xe0);
        bus.Out(1, 0xc7); // Falling edge on the inverted RXRDY input
        bus.Out(1, 1);
        bus.Out(2, 0x47);
        bus.Out(2, 1);
        bus.Out(0x61, 0x4d);
        bus.Out(0x61, 0x04);
        Assert.True(bus.Si5!.TryReceive(0xa6));
        bus.Advance(27);

        SordM5Bus restored = new();
        restored.RestoreState(bus.CaptureState());
        byte? vector = null;
        restored.AttachVectorInterrupt(value => vector = value);
        restored.Advance(52);
        Assert.Null(vector);
        restored.Advance(1);
        Assert.Equal((byte)0xe2, vector);
        Assert.Equal(0x87, restored.In(0x61));
        Assert.Equal(0xa6, restored.In(0x6c));
        Assert.Equal(0x85, restored.In(0x61));

        restored.Reset();
        Assert.NotNull(restored.Si5);
        Assert.Equal(0x85, restored.In(0x61));
    }
}
