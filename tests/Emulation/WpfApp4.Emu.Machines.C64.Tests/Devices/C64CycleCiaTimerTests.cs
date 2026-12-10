using WpfApp4.Emu.Chips.C64.Cia;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class C64CycleCiaTimerTests
{
    [Theory]
    [InlineData(4, 5, 14, 0x01)]
    [InlineData(6, 7, 15, 0x02)]
    public void TimerUnderflowOccursAfterLatchPlusOneCycles(byte low, byte high, byte control, byte irqMask)
    {
        var cia = new Cia6526(C64SystemClock.Pal);
        cia.Write(low, 2);
        cia.Write(high, 0);
        cia.Write(13, (byte)(0x80 | irqMask));
        cia.Write(control, 0x01);

        cia.Tick();
        cia.Tick();

        Assert.Equal(0, control == 14 ? cia.TimerACounter : cia.TimerBCounter);
        Assert.False(cia.IrqAsserted);

        cia.Tick();

        Assert.True(cia.IrqAsserted);
        Assert.Equal(0x80 | irqMask, cia.Read(13) & (0x80 | irqMask));
    }

    [Theory]
    [InlineData(4, 5, 14)]
    [InlineData(6, 7, 15)]
    public void TimerHighWriteWhileRunningUpdatesLatchWithoutReloadingCounter(byte low, byte high, byte control)
    {
        var cia = new Cia6526(C64SystemClock.Pal);
        cia.Write(low, 10);
        cia.Write(high, 0);
        cia.Write(control, 0x01);
        cia.Tick();
        cia.Tick();

        cia.Write(low, 2);
        cia.Write(high, 0);

        Assert.Equal(8, control == 14 ? cia.TimerACounter : cia.TimerBCounter);
        Assert.Equal(2, control == 14 ? cia.TimerALatch : cia.TimerBLatch);
    }

    [Theory]
    [InlineData(4, 5, 14, 0x01)]
    [InlineData(6, 7, 15, 0x02)]
    public void TimerHighWriteDoesNotAcknowledgePendingIrq(byte low, byte high, byte control, byte irqMask)
    {
        var cia = new Cia6526(C64SystemClock.Pal);
        cia.Write(low, 0);
        cia.Write(high, 0);
        cia.Write(13, (byte)(0x80 | irqMask));
        cia.Write(control, 0x01);
        cia.Tick();
        Assert.True(cia.IrqAsserted);

        cia.Write(low, 1);
        cia.Write(high, 0);

        Assert.True(cia.IrqAsserted);
    }
}
