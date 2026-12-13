using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

/// <summary>
/// The keyboard/mouse COPS contract without a ROM: the boot ROM's command transfer ($FE0960-$FE09B2: ORA latch,
/// PB6 low, DDRA = $FF, PB6 high, DDRA = 0, IER = $82) has to be acknowledged by the chip, and a key byte may only
/// reach port A and CA1 after that acknowledgement.
/// </summary>
public sealed class LisaCopsTests
{
    private static void SendCommand(Via6522 via, byte command)
    {
        via.Write(11, 0x01);   // ACR: latch port A on CA1
        via.Write(12, 0x09);   // PCR: CA1 rising edge, CA2 handshake - what the ROM ORs in at $FE092C
        via.Write(15, command); // ORA, no handshake: the byte the ROM wants to send
        via.Write(3, 0xFF);     // DDRA = output: the host drives port A
        via.Write(3, 0x00);     // release the port again
    }

    [Fact]
    public void CommandTransferPulsesCommandReadyAndAcknowledgesThePort()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        Assert.False(cops.KeyboardAddressed);

        via.Write(11, 0x01);
        via.Write(15, 0x70);
        via.Write(3, 0xFF);
        Assert.Equal(LisaCops.ReadyLine, via.PortBInput & LisaCops.ReadyLine); // PB6 high while the host drives the byte
        Assert.True(cops.HostDrivingPort);
        Assert.Equal(0x70, cops.LastCommand);
        Assert.False(cops.MouseEnabled); // $70 = mouse command with the enable bit clear

        via.Write(3, 0x00);
        Assert.Equal(0x00, via.PortBInput & LisaCops.ReadyLine); // CRDY back low: the command was acknowledged
        Assert.True(cops.KeyboardAddressed);
        Assert.False(cops.HostDrivingPort);
    }

    [Fact]
    public void MouseCommandBitsAreDecoded()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        SendCommand(via, 0x7D); // $70 | (enable << 3) | cadence 5
        Assert.True(cops.MouseEnabled);
        Assert.Equal(0x05, cops.MouseCadence);
        SendCommand(via, 0x72); // mouse disabled again, cadence 2
        Assert.False(cops.MouseEnabled);
        Assert.Equal(0x02, cops.MouseCadence);
    }

    [Fact]
    public void KeyWithoutAnAcknowledgedCommandIsNotDelivered()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        via.Write(11, 0x01);
        via.Write(14, 0x82); // CA1 enabled, exactly what the ROM does after a command

        Assert.True(cops.TryQueueKey(0x90));
        cops.Advance(10_000);

        Assert.Equal(1, cops.QueuedKeys);                   // still pending: no ACK, no event
        Assert.Equal(0x00, via.Read(13) & 0x02);            // no CA1 flag
        Assert.Equal(0x00, via.PortAInput);
    }

    [Fact]
    public void AcknowledgedCommandLetsTheKeyReachPortAAndCa1()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        SendCommand(via, 0x70);
        via.Write(14, 0x82);

        Assert.True(cops.TryQueueKey(0x90));
        cops.Advance(1);

        Assert.Equal(0x90, via.PortAInput);
        Assert.Equal(0x02, via.Read(13) & 0x02); // CA1 flag set for the ROM's poll at $FE2DC0
        Assert.Equal(0, cops.QueuedKeys);
        Assert.Equal(0x90, via.Read(1)); // ORA hands the byte to the CPU and clears the flag
        Assert.Equal(0x00, via.Read(13) & 0x02);
    }

    [Fact]
    public void KeyWaitsWhileTheHostStillDrivesPortA()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        SendCommand(via, 0x70);
        via.Write(14, 0x82);
        via.Write(15, 0x50);
        via.Write(3, 0xFF); // the host started another command and keeps port A driven

        Assert.True(cops.TryQueueKey(0x91));
        cops.Advance(1_000);
        Assert.Equal(1, cops.QueuedKeys);
        Assert.Equal(0x00, via.Read(13) & 0x02);

        via.Write(3, 0x00);
        cops.Advance(1);
        Assert.Equal(0x91, via.PortAInput);
        Assert.Equal(0, cops.QueuedKeys);
    }

    [Fact]
    public void QueueIsBoundedAndFifo()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        SendCommand(via, 0x70);
        for (int i = 0; i < LisaCops.KeyQueueCapacity; i++) Assert.True(cops.TryQueueKey((byte)(0x80 | (i & 0x0F))));
        Assert.False(cops.TryQueueKey(0x90));
        cops.Advance(1);
        Assert.Equal((byte)0x80, via.PortAInput);
    }

    [Fact]
    public void KeyEventsGoOutAsThePrefixAndTheCodeTheRomReads()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        SendCommand(via, 0x70);
        via.Write(14, 0x82);

        Assert.True(LisaKeyboard.TryMap('1', out byte one));
        Assert.True(cops.QueueKeyEvent(one));
        Assert.Equal(2, cops.QueuedKeys); // $80 prefix and the code: the reader at $FE2D40 consumes both

        cops.Advance(1);
        Assert.Equal(LisaCops.KeyEventPrefix, via.Read(1)); // the ROM reads the prefix first
        cops.Advance(10_000);
        Assert.Equal(one, via.Read(1));                     // ...and then the code, which it stores at $01B2
        Assert.Equal(0, cops.QueuedKeys);

        cops.Advance(10_000); // the CA1 pulse of the last byte has to finish before the next one may start
        Assert.True(cops.QueueKeyEvent(LisaKeyboard.Release(one))); // a release is the same framing with bit 7 clear
        cops.Advance(1);
        Assert.Equal(LisaCops.KeyEventPrefix, via.PortAInput);
        _ = via.Read(1);
        cops.Advance(10_000);
        Assert.Equal(0x01, via.PortAInput);
    }

    [Fact]
    public void AKeyEventNeedsRoomForBothOfItsBytes()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        for (int i = 0; i < LisaCops.KeyQueueCapacity - 1; i++) Assert.True(cops.TryQueueKey(0x00));
        Assert.False(cops.QueueKeyEvent(0x81)); // one free slot is not enough for the prefix and the code
        Assert.True(cops.TryQueueKey(0x00));
        Assert.Equal(LisaCops.KeyQueueCapacity, cops.QueuedKeys);
    }

    [Fact]
    public void HostCharactersMapToKeyDownEventBytes()
    {
        Assert.True(LisaKeyboard.TryMap('1', out byte one));
        Assert.Equal(0x81, one); // row 0, column 1, key-down bit set
        Assert.True(LisaKeyboard.TryMap('A', out byte letterA));
        Assert.Equal(0x90, letterA);
        Assert.True(LisaKeyboard.TryMap((char)13, out byte enter));
        Assert.Equal(0xB0, enter); // control row (3), column 0
        Assert.True(LisaKeyboard.TryMap((char)27, out byte escape));
        Assert.Equal(0xB1, escape);
        Assert.True(LisaKeyboard.TryMap((char)0x2192, out byte right));
        Assert.Equal(0xB5, right);
        Assert.True(LisaKeyboard.TryMap('a', out byte lowerA));
        Assert.Equal(letterA, lowerA); // lower case types the same key
        Assert.False(LisaKeyboard.TryMap('@', out _));
        Assert.Equal(0x01, LisaKeyboard.Release(0x81));
    }

    [Fact]
    public void SnapshotKeepsQueueAndHandshake()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        SendCommand(via, 0x78);
        Assert.True(cops.TryQueueKey(0x83));
        Assert.True(cops.TryQueueKey(0x84));

        LisaCopsSnapshot state = cops.Capture();
        cops.Reset();
        Assert.Equal(0, cops.QueuedKeys);
        Assert.False(cops.KeyboardAddressed);

        cops.Restore(state);
        Assert.Equal(2, cops.QueuedKeys);
        Assert.True(cops.MouseEnabled);
        Assert.Equal(0x78, cops.LastCommand);
        cops.Advance(1);
        Assert.Equal(0x83, via.PortAInput);
    }
}
