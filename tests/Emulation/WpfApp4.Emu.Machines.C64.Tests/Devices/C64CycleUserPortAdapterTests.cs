using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Machines.C64.Cycle;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class C64CycleUserPortAdapterTests
{
    [Fact]
    public void ExternalPortLevelsAreVisibleToCiaAndAdapter()
    {
        var cia = new Cia6526();
        using var port = new C64CycleUserPortAdapter(cia);

        port.SetPortBInput(0xA5);
        port.SetPa2Input(false);
        port.SetFlag2Input(false);
        port.SetSp2Input(false);
        port.SetCnt2Input(false);

        Assert.Equal(0xA5, cia.Read(1));
        Assert.Equal(0xA5, port.PortBPins);
        Assert.Equal(0, cia.Read(0) & 0x04);
        Assert.False(port.Flag2PinHigh);
        Assert.False(port.Sp2PinHigh);
        Assert.False(port.Cnt2PinHigh);
        Assert.Equal(0x10, cia.Read(13) & 0x10);
    }

    [Fact]
    public void OutputPinChangesAreForwarded()
    {
        var cia = new Cia6526();
        using var port = new C64CycleUserPortAdapter(cia);
        var dataLevels = new List<byte>();
        var txLevels = new List<bool>();
        port.PortBPinsChanged += dataLevels.Add;
        port.Pa2PinChanged += txLevels.Add;

        cia.Write(3, 0xFF);
        cia.Write(2, 0x04);
        cia.Write(0, 0x04);

        Assert.Equal((byte)0x00, Assert.Single(dataLevels));
        Assert.Collection(txLevels, level => Assert.False(level), level => Assert.True(level));
    }
}
