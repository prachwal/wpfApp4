using Xunit;
using Via = WpfApp4.Emu.Devices.Via6522.Via6522;

namespace WpfApp4.Emu.Machines.Vic20.Tests;

/// <summary>
/// Timer phase of the 6522 as the VICE testprogs VIC20/viavarious measured it on hardware (via1, via3, via4, via9, via10).
/// The bus advances the VIA by one cycle after each CPU access, so the Advance(1) of the write cycle follows the write.
/// </summary>
public sealed class ViaTimerPhaseTests
{
    private static ushort T1(Via via) => (ushort)(via.Read(4) | via.Read(5) << 8);

    [Fact]
    public void T1CounterReadsLatchFirstThenZeroThenFFFFWhereTheFlagIsSetThenLatchAgain()
    {
        var via = new Via();
        via.Write(6, 3); via.Write(7, 0); via.Write(5, 0);   // T1C-H write loads the counter
        via.Advance(1);                                      // write cycle
        Assert.Equal(3, via.Read(4));                        // w+1: latch
        via.Advance(3);
        Assert.Equal(0, via.Read(4));                        // w+4 = w+1+latch: zero, flag not yet set
        Assert.Equal(0, via.Read(13) & 0x40);
        via.Advance(1);
        Assert.Equal(0x40, via.Read(13) & 0x40);             // w+5: the flag is visible (reading T1C-L would clear it)
        Assert.Equal(0xFF, via.Read(4));                     // and the counter reads $FFFF
        via.Advance(1);
        Assert.Equal(3, via.Read(4));                        // reloaded
    }

    [Fact]
    public void OneShotTimerReloadsButRaisesOneInterruptAndSwitchingToFreeRunDoesNotRaiseAnother()
    {
        var via = new Via();
        via.Write(11, 0x00);
        via.Write(6, 2); via.Write(7, 0); via.Write(5, 0);
        via.Advance(1 + 20);
        Assert.Equal(0x40, via.Read(13) & 0x40);
        via.Write(13, 0x40);                                 // acknowledge
        via.Write(11, 0x40);                                 // free run, but T1C-H was not written again
        via.Advance(100);
        Assert.Equal(0, via.Read(13) & 0x40);
        Assert.NotEqual(0, T1(via));                         // it keeps reloading from the latch
    }

    [Fact]
    public void ResetKeepsTheTimersAndLatches()
    {
        var via = new Via();
        via.Write(6, 0x34); via.Write(7, 0x12); via.Write(5, 0x12);
        via.Reset();
        Assert.Equal(0x34, via.Read(6));                     // latches survive (Rockwell datasheet)
    }

    [Fact]
    public void T2StopsOneCycleAfterTheSwitchToPulseCounting()
    {
        var via = new Via();
        via.Write(8, 0x20); via.Write(9, 0x00);
        via.Advance(1);
        via.Advance(5);                                      // counter reads $20 - 5
        var before = via.Read(8);
        via.Write(11, 0x20);                                 // stop: the write cycle still counts
        via.Advance(1);
        via.Advance(50);
        Assert.Equal(before - 1, via.Read(8));
    }

    [Fact]
    public void T2InShiftModeIsEightBitAndRaisesItsInterruptWhenTheHighByteWraps()
    {
        // viavarious via20: ACR $50, T2 = $0105. Low byte period 5+2 = 7 cycles; the high byte (1) wraps on the second underflow.
        var via = new Via();
        via.Write(11, 0x50);
        via.Write(8, 0x05); via.Write(9, 0x01);
        via.Advance(1 + 6);
        Assert.Equal(0, via.Read(13) & 0x20);                // first low-byte underflow: high byte 1 -> 0, no flag
        via.Advance(7);
        Assert.Equal(0x20, via.Read(13) & 0x20);             // second: high byte 0 -> $FF, flag
        via.Write(13, 0x20);
        via.Advance(100);
        Assert.Equal(0, via.Read(13) & 0x20);                // one interrupt per write of T2C-H
    }
}
