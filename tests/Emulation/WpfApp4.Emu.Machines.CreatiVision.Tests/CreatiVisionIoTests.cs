using WpfApp4.Emu.Machines.CreatiVision;
using Xunit;

namespace WpfApp4.Emu.Machines.CreatiVision.Tests;

public sealed class CreatiVisionIoTests
{
    [Fact]
    public void OptionalPortUsesDirectionRegisterAndMirroredAddresses()
    {
        var machine = CreatiVisionMachine.Create();
        var bus = machine.Bus;
        byte before = bus.Read(0xe800);
        bus.Write(0xe800, 0x0f);
        Assert.Equal(before, bus.Read(0xe800));

        bus.SetIoCardAttached(true);
        bus.Write(0xe800, 0x0f);
        Assert.Equal(0x0f, bus.Read(0xe802));
        bus.Write(0xe801, 0x04);
        bus.IoInput = 0xa0;
        bus.Write(0xe800, 0x05);
        Assert.Equal(0xa5, bus.Read(0xeffe));
        Assert.Equal((0x05, 0x0f), ((int)bus.IoOutput.Output, (int)bus.IoOutput.Mask));
    }

    [Fact]
    public void SnapshotAndResetKeepCardSeparateFromConsolePia()
    {
        var machine = CreatiVisionMachine.Create();
        var bus = machine.Bus;
        bus.SetIoCardAttached(true);
        bus.Write(0xe800, 0xff);
        bus.Write(0xe801, 0x04);
        bus.Write(0xe800, 0x56);
        var state = machine.Capture();
        machine.Reset();
        Assert.True(bus.IoCardAttached);
        Assert.Equal((byte)0, bus.IoOutput.Mask);
        bus.SetIoCardAttached(false);
        machine.Restore(state);
        Assert.Equal((byte)0x56, bus.Read(0xe800));
        Assert.Equal((byte)0xff, bus.IoOutput.Mask);
    }
}
