using WpfApp4.Emu.Machines.SordM5;
using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordPi5Tests
{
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
