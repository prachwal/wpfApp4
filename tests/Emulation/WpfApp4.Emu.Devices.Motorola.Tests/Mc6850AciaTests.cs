using WpfApp4.Emu.Devices.Motorola;

namespace WpfApp4.Emu.Devices.Motorola.Tests;

public sealed class Mc6850AciaTests
{
    [Fact]
    public void ReceiveInterruptClearsWhenDataIsRead()
    {
        Mc6850Acia acia = new();
        acia.Write(0, Mc6850Acia.ControlRxIrqEnable);
        Assert.True(acia.TryEnqueue(0x41));
        Assert.True(acia.IrqActive);
        Assert.Equal((byte)0x41, acia.Read(1));
        Assert.False(acia.IrqActive);
        Assert.Equal(Mc6850Acia.StatusTdre, acia.Read(0));
    }

    [Fact]
    public void MasterResetClearsQueueAndTransmitUsesCallback()
    {
        byte transmitted = 0;
        Mc6850Acia acia = new(receiveCapacity: 2, onTransmit: value => transmitted = value);
        Assert.True(acia.TryEnqueue(0x41));
        acia.Write(1, 0x42);
        Assert.Equal((byte)0x42, transmitted);
        acia.Write(0, Mc6850Acia.ControlMasterResetMask);
        Assert.False(acia.HasReceiveData);
    }
}
