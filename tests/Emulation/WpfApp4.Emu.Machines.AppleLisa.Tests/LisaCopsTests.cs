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
        Assert.Equal(LisaKeyboard.Release(one), via.PortAInput);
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

    /// <summary>
    /// Command $02 asks for the clock ($FE12A6). The answer the ROM reads at $FE12AE-$FE12E0 is $80, a marker byte whose
    /// high nibble is $E, and five packed BCD values for day, hour, minute, second and tenths.
    /// </summary>
    [Fact]
    public void TheClockCommandIsAnsweredWithTheHostTimeInPackedBcd()
    {
        Via6522 via = new();
        LisaCops cops = new(via, new FixedClock(new DateTimeOffset(2026, 12, 13, 14, 48, 51, 300, TimeSpan.Zero)));
        SendCommand(via, LisaCops.ClockCommand);
        via.Write(14, 0x82);

        Assert.Equal(1, cops.ClockRequests);
        cops.Advance(10); // the answer is built as soon as the handshake is complete
        Assert.Equal(LisaCops.ClockReplyBytes - 1, cops.QueuedKeys);
        Assert.Equal(LisaCops.KeyEventPrefix, via.Read(1)); // ...and its first byte is already in ORA

        cops.Advance(400);
        Assert.Equal(LisaCops.ClockMarker, via.Read(1));
        cops.Advance(400);
        Assert.Equal(0x13, via.Read(1)); // day   13
        cops.Advance(400);
        Assert.Equal(0x14, via.Read(1)); // hour  14
        cops.Advance(400);
        Assert.Equal(0x48, via.Read(1)); // minute 48
        cops.Advance(400);
        Assert.Equal(0x51, via.Read(1)); // second 51
        cops.Advance(400);
        Assert.Equal(0x03, via.Read(1)); // tenths
        Assert.Equal(0, cops.QueuedKeys);
    }

    [Fact]
    public void TheClockAnswerWaitsForTheCommandHandshake()
    {
        Via6522 via = new();
        LisaCops cops = new(via, new FixedClock(new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.Zero)));
        via.Write(11, 0x01);
        via.Write(14, 0x82);
        cops.Advance(10_000); // no command was acknowledged: nothing may be built

        Assert.Equal(0, cops.ClockRequests);
        Assert.False(cops.HasWork);
        Assert.Equal(0, cops.QueuedKeys);
    }

    /// <summary>
    /// The ROM resets the keyboard by driving ORB bit 0 low ($FE0AAA) and releases it at $FE0AC4; the chip then announces
    /// the devices it has ($87/$07) and its identity ($80 + a code up to $DF), which is what $FE09C2-$FE0A36 reads.
    /// </summary>
    [Fact]
    public void ReleasingTheKeyboardResetAnnouncesTheDevices()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        via.Write(2, 0x01); // DDRB bit 0 becomes an output, still driving 0
        via.Write(0, 0x01); // ...and now high: the line is idle
        SendCommand(via, 0x70);
        via.Write(14, 0x82);
        for (int i = 0; i < 4; i++) { cops.Advance(400); _ = via.Read(1); } // drain the boot announcement

        Assert.Equal(0, cops.QueuedKeys);
        Assert.True(cops.QueueMouse(5, 0)); // something pending, to be lost on the reset

        via.Write(0, 0x00); // hold the keyboard in reset
        Assert.True(cops.ResetAsserted);
        Assert.Equal(0, cops.QueuedKeys); // the reset drops what was queued
        Assert.False(cops.MouseReported); // and the pointer forgets what it announced

        via.Write(0, 0x01); // release
        Assert.False(cops.ResetAsserted);
        Assert.Equal(4, cops.QueuedKeys); // $87, $07, $80, $2F
        cops.Advance(400); // the CA1 pulse of the last announcement byte has to expire first
        Assert.Equal(LisaCops.DevicePresent, via.Read(1));
        cops.Advance(400);
        Assert.Equal(LisaCops.DevicePresentEnd, via.Read(1));
        cops.Advance(400);
        Assert.Equal(LisaCops.KeyEventPrefix, via.Read(1));
        cops.Advance(400);
        Assert.Equal(LisaCops.KeyboardId, via.Read(1));
    }

    /// <summary>
    /// The boot ROM's first assertion is invisible: it clears ORB bit 0 while DDRB bit 0 is still an input ($FE0AAA), so the
    /// port's output byte does not change. What the chip sees is the release, and it has to announce then as well.
    /// </summary>
    [Fact]
    public void TheFirstReleaseOfABootAnnouncesWithoutASeenAssert()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        SendCommand(via, 0x70);
        via.Write(0, 0x00); // ORB bit 0 low, still an input: the output byte stays 0
        via.Write(2, 0x01); // ...and now it drives 0, which is the reset
        Assert.False(cops.ResetAsserted); // no edge was visible
        via.Write(0, 0x01); // releasing it is the edge that matters
        Assert.Equal(4, cops.QueuedKeys);
        Assert.False(cops.ResetAsserted);
    }

    [Fact]
    public void ThePowerOffEventIsAPrefixedByte()
    {
        Via6522 via = new();
        LisaCops cops = new(via);
        SendCommand(via, 0x70);
        via.Write(14, 0x82);
        Assert.True(cops.QueueKeyEvent(LisaCops.PowerOff));
        Assert.Equal(2, cops.QueuedKeys);
        cops.Advance(1);
        Assert.Equal(LisaCops.KeyEventPrefix, via.Read(1));
        cops.Advance(400);
        Assert.Equal(LisaCops.PowerOff, via.Read(1));
    }

    [Fact]
    public void HostCharactersMapToKeyDownEventBytes()
    {
        Assert.True(LisaKeyboard.TryMap('1', out byte one));
        Assert.Equal(0xC4, one);
        Assert.True(LisaKeyboard.TryMap('A', out byte letterA));
        Assert.Equal(0xF0, letterA);
        Assert.True(LisaKeyboard.NeedsShift('A'));
        Assert.False(LisaKeyboard.NeedsShift('a'));
        Assert.True(LisaKeyboard.TryMap((char)13, out byte enter));
        Assert.Equal(0xF6, enter);
        Assert.True(LisaKeyboard.TryMap((char)27, out byte escape));
        Assert.Equal(0xA0, escape);
        Assert.True(LisaKeyboard.TryMap((char)0x2192, out byte right));
        Assert.Equal(0xAC, right);
        Assert.True(LisaKeyboard.TryMap('a', out byte lowerA));
        Assert.Equal(letterA, lowerA); // lower case types the same key
        Assert.True(LisaKeyboard.TryMap('@', out byte atSign));
        Assert.Equal(0xC5, atSign);
        Assert.True(LisaKeyboard.NeedsShift('@'));
        Assert.False(LisaKeyboard.TryMap('€', out _));
        Assert.Equal(0x44, LisaKeyboard.Release(0xC4));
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

    /// <summary>
    /// A clock answer that has been asked for but not yet built, and a reset the host currently holds low, are part of the
    /// machine state: restoring a save must not lose the request or mistake the held line for a release.
    /// </summary>
    [Fact]
    public void SnapshotKeepsAPendingClockRequestAndAHeldReset()
    {
        Via6522 via = new();
        LisaCops cops = new(via, new FixedClock(new DateTimeOffset(2026, 12, 13, 1, 2, 3, TimeSpan.Zero)));
        via.Write(2, 0x01);
        via.Write(0, 0x01);
        via.Write(0, 0x00); // hold the keyboard in reset
        Assert.True(cops.ResetAsserted);
        SendCommand(via, LisaCops.ClockCommand); // the request arrives while the line is held
        Assert.Equal(1, cops.ClockRequests);

        LisaCopsSnapshot state = cops.Capture();
        cops.Reset();
        Assert.False(cops.ResetAsserted);

        cops.Restore(state);
        Assert.True(cops.ResetAsserted);
        Assert.True(cops.HasWork); // the pending request survived
        via.Write(0, 0x01); // the release now announces, exactly as it would without the save
        Assert.False(cops.ResetAsserted);
        Assert.Equal(4, cops.QueuedKeys);
    }

    /// <summary>A frozen clock so the packed BCD answer can be asserted byte by byte.</summary>
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
