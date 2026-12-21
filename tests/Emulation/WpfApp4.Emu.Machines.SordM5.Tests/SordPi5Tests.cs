using WpfApp4.Emu.Machines.SordM5;
using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordPi5Tests
{
    [Fact]
    public void ResetClearsPendingTransfersAndFd5KeepsTheSharedInterface()
    {
        SordM5Bus bus = new();
        bus.AttachPi5();
        var pi = bus.Pi5!;
        bus.AttachFd5(new byte[0x4000]);
        Assert.Same(pi, bus.Fd5!.Interface);
        Assert.Throws<InvalidOperationException>(bus.DetachPi5);
        pi.HostWrite(3, 0xc0);
        pi.HostWrite(0, 0x55);
        pi.PeripheralWriteData(0xa6);
        bus.Reset();
        Assert.Same(pi, bus.Pi5);
        var reset = pi.CaptureState();
        var expected = new SordPi5().CaptureState();
        Assert.Equal(expected.Ppi.Ports, reset.Ppi.Ports);
        Assert.Equal(expected.Ppi.Control, reset.Ppi.Control);
        Assert.Equal(expected.Ppi.IbfA, reset.Ppi.IbfA);
        Assert.Equal(expected.Ppi.ObfA, reset.Ppi.ObfA);
        Assert.Equal(expected.Nmi, reset.Nmi);
        bus.DetachFd5();
        Assert.Same(pi, bus.Pi5);
        bus.DetachPi5();
        Assert.Null(bus.Pi5);
    }

    [Fact]
    public void ReadingStatusPreservesTheNextStrobeAndAck()
    {
        SordPi5 pi = new();
        pi.Reset();
        pi.HostWrite(3, 0xc1);
        pi.PeripheralWriteControl(0x03); // FD-5 reports STB and ACK low in its status byte.
        pi.HostWrite(0, 0x61);

        Assert.Equal(0, pi.HostRead(2) & 0xf0);
        Assert.True(pi.CaptureState().Ppi.ObfA);
        Assert.Equal(0x61, pi.PeripheralReadData());
        pi.PeripheralWriteData(0x0b);
        Assert.Equal(0xa0, pi.HostRead(2) & 0xf0);
        Assert.Equal(0x0b, pi.HostRead(0));
        Assert.Equal(0x80, pi.HostRead(2) & 0xf0);
    }

    [Fact]
    public void NmiFollowsPortBOutputDirectionAndModeReset()
    {
        SordPi5 pi = new();
        int interrupts = 0;
        pi.Nmi += () => interrupts++;
        Assert.Equal(3, pi.PeripheralReadStatus() & 3);
        pi.HostWrite(1, 0);
        Assert.Equal(0, interrupts);
        Assert.Equal(3, pi.PeripheralReadStatus() & 3);
        pi.HostWrite(3, 0xc0);
        Assert.Equal(1, interrupts);
        pi.HostWrite(1, 0);
        Assert.Equal(1, interrupts);
        pi.HostWrite(1, 0x40);
        pi.HostWrite(1, 0);
        Assert.Equal(2, interrupts);
        pi.HostWrite(3, 0xc2);
        var inputState = pi.CaptureState();
        pi.HostWrite(3, 0xc0);
        pi.RestoreState(inputState);
        Assert.Equal(3, pi.PeripheralReadStatus() & 3);
        pi.HostWrite(1, 0);
        Assert.Equal(3, interrupts);
    }

    [Fact]
    public void ModeTwoKeepsBothDirectionsAcrossRestore()
    {
        SordPi5 pi = new();
        pi.Reset();
        pi.HostWrite(3, 0xC0);
        pi.HostWrite(0, 0x11);
        pi.PeripheralWriteData(0x22);
        var state = pi.CaptureState();

        Assert.Equal(0x11, pi.PeripheralReadData());
        Assert.Equal(0x22, pi.HostRead(0));
        pi.HostWrite(0, 0x33);
        pi.PeripheralWriteData(0x44);
        pi.RestoreState(state);
        Assert.Equal(0x11, pi.PeripheralReadData());
        Assert.Equal(0x22, pi.HostRead(0));
    }
}
