using Xunit;
using Via = WpfApp4.Emu.Devices.Via6522.Via6522;

namespace WpfApp4.Emu.Machines.Vic20.Tests;

/// <summary>
/// Shift register of the 6522 as the VICE testprogs VIC20/via_sr measured it on a VIC-20 (dump08.bin, dump18.bin): the bus advances
/// the VIA by one cycle after each CPU access. Internally clocked modes make two half-steps per bit.
/// </summary>
public sealed class ViaShiftRegisterTests
{
    [Fact]
    public void ShiftInUnderPhi2MovesCb2IntoBitZeroAndShiftsLeftTwoCyclesPerBit()
    {
        var via = new Via();
        via.Reset();                                         // CB2 idles high
        via.Write(11, 0x08);                                 // shift in under phi2
        via.Write(10, 0x01);                                 // starts the byte
        via.Advance(7);
        Assert.Equal(0x0F, via.Peek(10));                    // dump08.bin: 01 0F 7F FF ... (7-cycle samples)
        via.Advance(7);
        Assert.Equal(0x7F, via.Peek(10));
    }

    [Fact]
    public void PhiTwoByteTakesSixteenCyclesAndTheFlagComesWithTheLastStep()
    {
        var via = new Via();
        via.Reset();
        via.Write(11, 0x08);
        via.Write(10, 0x00);
        via.Advance(16);
        Assert.Equal(0, via.Peek(13) & 0x04);
        via.Advance(1);
        Assert.Equal(0x04, via.Peek(13) & 0x04);
        Assert.Equal(0xFF, via.Peek(10));
    }

    [Fact]
    public void ShiftOutUnderPhi2RotatesLeftAndRestartsOnAReadAfterTheByteIsDone()
    {
        var via = new Via();
        via.Reset();
        via.Write(11, 0x18);                                 // shift out under phi2
        via.Write(10, 0x01);
        via.Advance(7);
        Assert.Equal(0x08, via.Peek(10));                    // dump18.bin: 01 08 80 01 08 80 ...
        via.Advance(7);
        Assert.Equal(0x80, via.Peek(10));
    }

    [Fact]
    public void ShiftOutClocksTheOldBitSevenOntoCb2()
    {
        var via = new Via();
        via.Reset();
        var levels = new List<bool>();
        via.Cb2OutputChanged += levels.Add;
        via.Write(11, 0x18);
        via.Write(10, 0xA0);                                 // 1010 0000
        via.Advance(40);
        Assert.Equal([false, true, false], levels.Take(3));  // bits 1,0,1,0: CB2 stays high, then goes low, high, low
    }
}
