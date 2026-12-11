using WpfApp4.Emu.Abstractions.Chips;

namespace WpfApp4.Emu.Abstractions.Tests;

public sealed class Scc8530Tests
{
    [Fact]
    public void RegisterPointerWritesTheSelectedRegisterAndThenReturnsToWr0()
    {
        Scc8530 scc = new();

        scc.WriteControl(0, 0x09); // Select WR9.
        scc.WriteControl(0, 0x08); // Set MIE.
        scc.WriteControl(0, 0x01); // Select WR1.
        scc.WriteControl(0, 0x01); // Enable external/status interrupts.
        scc.WriteControl(0, 0x0F);
        scc.WriteControl(0, 0x08); // Enable DCD changes.
        scc.SetDcd(0, true);

        Assert.True(scc.Irq);
        Assert.Equal(0x08, ReadRegister(scc, 0, 0) & 0x08);
        Assert.Equal(0x08, ReadRegister(scc, 0, 3) & 0x08);
    }

    [Fact]
    public void Rr2OfChannelBNamesTheHighestPriorityInterruptSourceAndIsOnlyWr2OnChannelA()
    {
        Scc8530 scc = CreateDcdInterruptScc();
        WriteRegister(scc, 1, 1, 0x01); WriteRegister(scc, 1, 15, 0x08); // channel B too
        Assert.Equal(0x06, ReadRegister(scc, 1, 2)); // nothing pending: 011 in bits 3-1
        scc.SetDcd(1, true); // external/status of channel B
        Assert.Equal(0x02, ReadRegister(scc, 1, 2));
        scc.SetDcd(0, true); // external/status of channel A wins
        Assert.Equal(0x0A, ReadRegister(scc, 1, 2));
        Assert.Equal(0x00, ReadRegister(scc, 0, 2)); // channel A: WR2 unmodified
        scc.WriteControl(0, 0x10); // reset A's latch
        Assert.Equal(0x02, ReadRegister(scc, 1, 2));
    }

    [Fact]
    public void Rr2StatusHighPutsTheVectorInBitsSixToFourReversed()
    {
        Scc8530 scc = CreateDcdInterruptScc();
        scc.WriteControl(0, 0x09); scc.WriteControl(0, 0x18); // MIE and status high
        scc.SetDcd(0, true); // channel A ext/status: 101
        Assert.Equal(0x50, ReadRegister(scc, 1, 2) & 0x70);
    }

    [Fact]
    public void ResetExternalStatusCommandClearsLatchButKeepsDcdLevel()
    {
        Scc8530 scc = CreateDcdInterruptScc();
        scc.SetDcd(0, true);
        Assert.True(scc.Irq);

        scc.WriteControl(0, 0x10); // WR0 Reset External/Status Interrupts.

        Assert.False(scc.Irq);
        Assert.Equal(0x08, ReadRegister(scc, 0, 0) & 0x08);
        Assert.Equal(0, ReadRegister(scc, 0, 3) & 0x08);
    }

    [Fact]
    public void TransmitReportsByteAfterTransmitterIsEnabledAndLeavesBufferEmpty()
    {
        Scc8530 scc = new();
        List<(int Channel, byte Value)> sent = [];
        scc.Transmitted += (channel, value) => sent.Add((channel, value));
        WriteRegister(scc, 1, 5, 0x08);

        scc.WriteData(1, 0x41);

        (int Channel, byte Value) transmission = Assert.Single(sent);
        Assert.Equal(1, transmission.Channel);
        Assert.Equal(0x41, transmission.Value);
        Assert.Equal(0x04, ReadRegister(scc, 1, 0) & 0x04);
    }

    [Fact]
    public void TransmitAndReceiveInterruptsAreReportedInRr3()
    {
        Scc8530 scc = new();
        WriteRegister(scc, 0, 1, 0x02); // Transmit interrupt enable.
        WriteRegister(scc, 0, 5, 0x08); // Transmitter enable.
        WriteRegister(scc, 1, 1, 0x10); // Receive interrupt on all characters.
        WriteRegister(scc, 1, 3, 0x01); // Receiver enable.
        WriteRegister(scc, 0, 9, 0x08); // MIE.

        scc.WriteData(0, 0x50);
        scc.Receive(1, 0x41);

        Assert.Equal(0x14, ReadRegister(scc, 0, 3) & 0x14); // A TX and B RX (RR3 is read on channel A).
        Assert.True(scc.Irq);
    }

    [Fact]
    public void ReadDataClearsReceiveAvailableAndSnapshotRestoresPointerAndInterrupts()
    {
        Scc8530 scc = CreateDcdInterruptScc();
        scc.SetDcd(0, true);
        scc.WriteControl(0, 0x09); // Leave a pending write to WR9 in the snapshot.
        Scc8530Snapshot snapshot = scc.Capture();

        Scc8530 restored = new();
        restored.Restore(snapshot);
        restored.WriteControl(0, 0x08); // Completes the saved WR9 write.
        Assert.True(restored.Irq);
        Assert.Equal(0x08, ReadRegister(restored, 0, 3) & 0x08);

        WriteRegister(restored, 1, 3, 0x01);
        restored.Receive(1, 0x41);
        Assert.Equal(0x01, ReadRegister(restored, 1, 0) & 0x01);
        Assert.Equal(0x41, restored.ReadData(1));
        Assert.Equal(0, ReadRegister(restored, 1, 0) & 0x01);
    }

    [Fact]
    public void CanReceiveTracksEnableAndTheThreeCharacterFifo()
    {
        Scc8530 scc = new();
        Assert.False(scc.CanReceive(0));

        WriteRegister(scc, 0, 3, 0x01);
        Assert.True(scc.CanReceive(0));

        scc.Receive(0, 0x41); scc.Receive(0, 0x42);
        Assert.True(scc.CanReceive(0));
        scc.Receive(0, 0x43);
        Assert.False(scc.CanReceive(0));
        Assert.Equal(0x41, scc.ReadData(0)); // first in, first out
        Assert.True(scc.CanReceive(0));
        Assert.Equal(0x42, scc.ReadData(0));
        Assert.Equal(0x43, scc.ReadData(0));
        Assert.Equal(0, ReadRegister(scc, 0, 0) & 0x01);
    }

    [Fact]
    public void Wr0CommandsAreDecodedFromBitsFiveToThreeAndOnlyPointHighReachesRegistersEightToFifteen()
    {
        Scc8530 scc = CreateDcdInterruptScc();
        WriteRegister(scc, 0, 1, 0x03); // external and transmit interrupts
        WriteRegister(scc, 0, 5, 0x08);
        scc.WriteData(0, 0x55);
        Assert.Equal(0x10, ReadRegister(scc, 0, 3) & 0x10); // Tx pending

        scc.WriteControl(0, 0x28); // command 101: reset Tx interrupt pending, no register pointer
        Assert.Equal(0, ReadRegister(scc, 0, 3) & 0x10);
        WriteRegister(scc, 0, 12, 0x5A); // a pointer left over from 0x28 would have swallowed the register number
        Assert.Equal(0x5A, ReadRegister(scc, 0, 12));

        scc.WriteControl(0, 0x38); // command 111: reset highest IUS, no register pointer
        scc.WriteControl(0, 0x0C); // point high + 4: WR12
        scc.WriteControl(0, 0x34);
        Assert.Equal(0x34, ReadRegister(scc, 0, 0x0C));
    }

    [Fact]
    public void RegisterImagesFollowTheNmosPart()
    {
        Scc8530 scc = new();
        WriteRegister(scc, 0, 12, 0x12); WriteRegister(scc, 0, 13, 0x34); WriteRegister(scc, 0, 15, 0xFF);
        Assert.Equal(0x12, ReadRegister(scc, 0, 12));
        Assert.Equal(0x34, ReadRegister(scc, 0, 13));
        Assert.Equal(0x34, ReadRegister(scc, 0, 9)); // RR9 = RR13
        Assert.Equal(0xFA, ReadRegister(scc, 0, 15)); // RR15 = WR15 without the two unused bits
        Assert.Equal(0xFA, ReadRegister(scc, 0, 11));
        Assert.Equal(ReadRegister(scc, 0, 0), ReadRegister(scc, 0, 4)); // RR4 = RR0
        Assert.Equal(ReadRegister(scc, 0, 1), ReadRegister(scc, 0, 5)); // RR5 = RR1
        Assert.Equal(0, ReadRegister(scc, 1, 3)); // RR3 exists on channel A only
        WriteRegister(scc, 1, 3, 0x01);
        scc.Receive(1, 0x77);
        Assert.Equal(0x77, ReadRegister(scc, 1, 8)); // RR8 = receive data
        WriteRegister(scc, 1, 2, 0x40); // one WR2 for both channels
        Assert.Equal(0x40, ReadRegister(scc, 0, 2));
    }

    [Fact]
    public void ReceiveInterruptModesOverrunAndErrorReset()
    {
        Scc8530 scc = new();
        WriteRegister(scc, 0, 9, 0x08); WriteRegister(scc, 0, 3, 0x01);
        WriteRegister(scc, 0, 1, 0x08); // mode 01: interrupt on the first character only
        scc.Receive(0, 1);
        Assert.True(scc.Irq);
        Assert.Equal(1, scc.ReadData(0));
        Assert.False(scc.Irq);
        scc.Receive(0, 2);
        Assert.False(scc.Irq); // not armed again
        Assert.Equal(2, scc.ReadData(0));
        scc.WriteControl(0, 0x20); // command 100: enable interrupt on next character
        scc.Receive(0, 3);
        Assert.True(scc.Irq);
        scc.ReadData(0);

        WriteRegister(scc, 0, 1, 0x10); // mode 10: every character, the interrupt stays while characters wait
        scc.Receive(0, 4); scc.Receive(0, 5);
        scc.ReadData(0);
        Assert.True(scc.Irq);
        scc.ReadData(0);
        Assert.False(scc.Irq);

        scc.Receive(0, 6); scc.Receive(0, 7); scc.Receive(0, 8); scc.Receive(0, 9); // the fourth replaces the last, overrun
        Assert.Equal(0x20, ReadRegister(scc, 0, 1) & 0x20);
        Assert.Equal(6, scc.ReadData(0)); Assert.Equal(7, scc.ReadData(0)); Assert.Equal(9, scc.ReadData(0));
        scc.WriteControl(0, 0x30); // command 110: error reset
        Assert.Equal(0, ReadRegister(scc, 0, 1) & 0x20);
        Assert.False(scc.Irq);
    }

    [Fact]
    public void TransmitterWithClocksTakesCharacterTimeAndDoubleBuffers()
    {
        Scc8530 scc = new();
        scc.SetClocks(7_833_600, 3_672_000);
        List<byte> sent = [];
        scc.Transmitted += (_, value) => sent.Add(value);
        WriteRegister(scc, 0, 4, 0x44); // x16, 1 stop bit
        WriteRegister(scc, 0, 11, 0x50); // clocks from the baud rate generator
        WriteRegister(scc, 0, 12, 10); WriteRegister(scc, 0, 13, 0);
        WriteRegister(scc, 0, 14, 0x01); // generator on
        WriteRegister(scc, 0, 5, 0x68); // 8 bits, transmitter on
        // 10 bits x 16 x 2 x (10 + 2) x 7.8336 / 3.672 CPU cycles per SCC clock = 8192 cycles

        scc.WriteData(0, 0x41);
        Assert.Equal(0x04, ReadRegister(scc, 0, 0) & 0x04); // moved to the shift register: buffer empty again
        Assert.Equal(0, ReadRegister(scc, 0, 1) & 0x01); // not all sent
        scc.WriteData(0, 0x42);
        Assert.Equal(0, ReadRegister(scc, 0, 0) & 0x04); // second character waits in the buffer
        Assert.Empty(sent);

        scc.Advance(8000);
        Assert.Empty(sent);
        scc.Advance(200);
        Assert.Equal([(byte)0x41], sent);
        Assert.Equal(0x04, ReadRegister(scc, 0, 0) & 0x04); // the buffer moved on
        scc.Advance(8192);
        Assert.Equal([(byte)0x41, (byte)0x42], sent);
        Assert.Equal(0x01, ReadRegister(scc, 0, 1) & 0x01); // all sent
    }

    [Fact]
    public void LocalLoopbackFeedsTheReceiverAndAutoEchoRepeatsReceivedCharacters()
    {
        Scc8530 scc = new();
        List<byte> sent = [];
        scc.Transmitted += (_, value) => sent.Add(value);
        WriteRegister(scc, 0, 3, 0x01); WriteRegister(scc, 0, 5, 0x08);
        WriteRegister(scc, 0, 14, 0x10); // local loopback
        scc.WriteData(0, 0x5A);
        Assert.Empty(sent); // TxD stays marking
        Assert.Equal(0x5A, scc.ReadData(0));

        WriteRegister(scc, 0, 14, 0x08); // auto echo
        scc.Receive(0, 0x33);
        Assert.Equal([(byte)0x33], sent);
    }

    [Fact]
    public void Wr9ResetsChannelsAndKeepsOnlyMieStatusAndDlc()
    {
        Scc8530 scc = new();
        WriteRegister(scc, 0, 1, 0x1F); WriteRegister(scc, 1, 1, 0x1F);
        WriteRegister(scc, 0, 9, 0x80); // reset channel A
        Assert.Equal(0x00, ReadRegister(scc, 0, 12));
        scc.Receive(0, 1); // receiver is off after the reset
        Assert.Equal(0, ReadRegister(scc, 0, 0) & 0x01);

        WriteRegister(scc, 1, 12, 0x77);
        WriteRegister(scc, 0, 9, 0xC8); // hardware reset with MIE
        Assert.Equal(0x00, ReadRegister(scc, 1, 12));
        WriteRegister(scc, 0, 15, 0x08);
        scc.SetDcd(0, true);
        Assert.False(scc.Irq); // WR1 was cleared, so the external interrupt is not enabled
        WriteRegister(scc, 0, 1, 0x01);
        Assert.True(scc.Irq); // MIE survived the reset
    }

    [Fact]
    public void FifoAndShifterSurviveASnapshot()
    {
        Scc8530 scc = new();
        scc.SetClocks(7_833_600, 3_672_000);
        WriteRegister(scc, 0, 3, 0x01); WriteRegister(scc, 0, 4, 0x44); WriteRegister(scc, 0, 11, 0x50);
        WriteRegister(scc, 0, 12, 10); WriteRegister(scc, 0, 14, 0x01); WriteRegister(scc, 0, 5, 0x68);
        scc.Receive(0, 0x11); scc.Receive(0, 0x22);
        scc.WriteData(0, 0x99);
        scc.Advance(1000);

        Scc8530 restored = new();
        restored.SetClocks(7_833_600, 3_672_000);
        List<byte> sent = [];
        restored.Transmitted += (_, value) => sent.Add(value);
        restored.Restore(scc.Capture());
        Assert.Equal(0x11, restored.ReadData(0));
        Assert.Equal(0x22, restored.ReadData(0));
        restored.Advance(7000);
        Assert.Empty(sent);
        restored.Advance(300);
        Assert.Equal([(byte)0x99], sent);
    }

    private static Scc8530 CreateDcdInterruptScc()
    {
        Scc8530 scc = new();
        WriteRegister(scc, 0, 9, 0x08); // MIE.
        WriteRegister(scc, 0, 1, 0x01); // External/status interrupt enable.
        WriteRegister(scc, 0, 15, 0x08); // DCD interrupt enable.
        return scc;
    }

    private static byte ReadRegister(Scc8530 scc, int channel, byte register)
    {
        scc.WriteControl(channel, register);
        return scc.ReadControl(channel);
    }

    private static void WriteRegister(Scc8530 scc, int channel, byte register, byte value)
    {
        scc.WriteControl(channel, register);
        scc.WriteControl(channel, value);
    }
}
