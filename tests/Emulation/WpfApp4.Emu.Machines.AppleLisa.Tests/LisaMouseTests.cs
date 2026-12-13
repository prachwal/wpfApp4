using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

/// <summary>
/// The pointing device without a ROM: the packet framing the boot ROM reads at $FE2D24-$FE2D54, the scaling it applies at
/// $FE2F2C, the button bytes the panel answers to ($06 press, $86 release), and the rule that nothing reaches port A before
/// the host has acknowledged a COPS command.
/// </summary>
public sealed class LisaMouseTests
{
    private const int Threshold = 8; // what the boot ROM keeps at $48E

    [Fact]
    public void RomScalingIsReproduced()
    {
        Assert.Equal((15, 10), LisaMouse.Step(10, 10, Threshold));       // fast: 1.5 x horizontally, 1:1 vertically
        Assert.Equal((0, 1), LisaMouse.Step(0, 2, Threshold));           // slow: 5/8 vertically
        Assert.Equal((0, -1), LisaMouse.Step(0, -2, Threshold));
        Assert.Equal((-2, 0), LisaMouse.Step(-2, 0, Threshold));         // slow: 1:1 horizontally
        Assert.Equal((-15, -10), LisaMouse.Step(-10, -10, Threshold));   // fast, negative
        Assert.Equal((191, 127), LisaMouse.Step(200, 200, Threshold));   // the packet bytes are signed 8-bit
        Assert.Equal((0, 0), LisaMouse.Step(0, 0, Threshold));
    }

    [Fact]
    public void HostPixelsAreTurnedBackIntoPacketDeltas()
    {
        foreach ((int pixelX, int pixelY) in new[] { (60, 10), (-60, 10), (0, 40), (5, 0), (-3, -2), (120, 120), (-120, -120) })
        {
            (int deltaX, int deltaY) = LisaMouse.DeltasFor(pixelX, pixelY, Threshold);
            (int stepX, int stepY) = LisaMouse.Step(deltaX, deltaY, Threshold);
            Assert.InRange(stepX, pixelX - 1, pixelX + 1);
            Assert.InRange(stepY, pixelY - 1, pixelY + 1);
        }
        Assert.Equal((0, 0), LisaMouse.DeltasFor(0, 0, Threshold));
    }

    [Fact]
    public void PacketFramingCarriesThePresentMarkerOnce()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        Assert.True(cops.QueueMouse(10, -4));
        Assert.True(cops.MouseReported); // queued: the chip announces the mouse before the first packet
        Assert.Equal(4, cops.QueuedKeys); // $86, $00, dx, dy
        Assert.True(cops.QueueMouse(1, 1));
        Assert.Equal(7, cops.QueuedKeys); // only $00, dx, dy the second time

        SendCommand(via);
        cops.Advance(1);
        Assert.Equal(LisaMouse.Present, via.PortAInput); // the mouse announces itself before the first packet
        Assert.True(cops.MouseReported);
        _ = via.Read(1);
        for (int i = 0; i < 6; i++) { cops.Advance(400); _ = via.Read(1); }
        Assert.Equal(0, cops.QueuedKeys); // $00, 10, -4, then $00, 1, 1
        Assert.Equal((byte)1, via.PortAInput); // the last byte of the second packet is its dy
    }

    [Fact]
    public void ButtonSendsTheClickOnAPressAndTheArmingByteOnARelease()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        Assert.True(cops.QueueButton(true));
        Assert.Equal(1, cops.QueuedKeys);
        Assert.True(cops.QueueButton(true)); // held: no second byte
        Assert.Equal(1, cops.QueuedKeys);
        Assert.True(cops.QueueButton(false));
        Assert.Equal(2, cops.QueuedKeys);
        Assert.False(cops.ButtonDown);

        SendCommand(via);
        cops.Advance(1);
        Assert.Equal(LisaMouse.Click, via.PortAInput); // the press: what the ROM's hit loop answers with the region id
        _ = via.Read(1);
        cops.Advance(10_000);
        Assert.Equal(LisaMouse.Present, via.PortAInput); // the release arms the hit test again
    }

    [Fact]
    public void AClickTakesTheArmingFlagAwayAndTheReleaseBringsItBack()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        Assert.True(cops.QueueMouse(80, 0)); // the first packet announces the mouse
        Assert.True(cops.MouseReported);

        Assert.True(cops.QueueButton(true));
        Assert.False(cops.MouseReported); // the ROM clears $02A2 bit 4 on $06, so the next packet has to arm it again
        Assert.True(cops.QueueMouse(1, 0));
        Assert.True(cops.MouseReported);

        Assert.True(cops.QueueButton(false));
        Assert.True(cops.MouseReported);
    }

    [Fact]
    public void NothingReachesThePortBeforeTheCommandIsAcknowledged()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        via.Write(11, 0x01);
        via.Write(12, 0x09);
        via.Write(14, 0x82);
        Assert.True(cops.QueueMouse(20, 0));
        cops.Advance(100_000);
        Assert.Equal(4, cops.QueuedKeys);
        Assert.Equal(0x00, via.Read(13) & 0x02);
    }

    [Fact]
    public void TheNextByteWaitsForTheHostToReadThePreviousOne()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        SendCommand(via);
        Assert.True(cops.QueueMouse(20, 0));
        cops.Advance(1);
        Assert.Equal(LisaMouse.Present, via.PortAInput);
        int queuedAfterFirst = cops.QueuedKeys;

        cops.Advance(10_000); // pulse gone, but the ROM has not read ORA yet
        Assert.Equal(queuedAfterFirst, cops.QueuedKeys);
        Assert.NotEqual(LisaMouse.PacketStart, via.PortAInput);

        _ = via.Read(1); // the ROM's ORA read clears CA1
        cops.Advance(10_000);
        Assert.Equal(LisaMouse.PacketStart, via.PortAInput);
    }

    [Fact]
    public void SnapshotKeepsTheMouseState()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        SendCommand(via);
        Assert.True(cops.QueueMouse(5, 5));
        Assert.True(cops.QueueButton(true));

        LisaCopsSnapshot state = cops.Capture();
        cops.Reset();
        Assert.False(cops.MouseReported);
        Assert.False(cops.ButtonDown);
        Assert.Equal(0, cops.QueuedKeys);

        cops.Restore(state);
        Assert.False(cops.MouseReported); // the press took the arming bit away, exactly as the ROM does
        Assert.True(cops.ButtonDown);
        Assert.Equal(5, cops.QueuedKeys); // $86, $00, dx, dy and the click byte
    }

    private static void SendCommand(Via6522 via)
    {
        via.Write(11, 0x01);   // ACR: latch port A on CA1
        via.Write(12, 0x09);   // PCR: CA1 rising edge
        via.Write(15, 0x70);   // a command byte
        via.Write(3, 0xFF);
        via.Write(3, 0x00);
        via.Write(14, 0x82);   // CA1 enabled
    }
}
