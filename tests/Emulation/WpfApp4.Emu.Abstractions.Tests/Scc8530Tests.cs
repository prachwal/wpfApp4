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
        Assert.Equal(0x08, ReadRegister(scc, 1, 3) & 0x08);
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
        Assert.Equal(0, ReadRegister(scc, 1, 3) & 0x08);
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

        Assert.Equal(0x14, ReadRegister(scc, 1, 3) & 0x14); // A TX and B RX.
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
        Assert.Equal(0x08, ReadRegister(restored, 1, 3) & 0x08);

        WriteRegister(restored, 1, 3, 0x01);
        restored.Receive(1, 0x41);
        Assert.Equal(0x01, ReadRegister(restored, 1, 0) & 0x01);
        Assert.Equal(0x41, restored.ReadData(1));
        Assert.Equal(0, ReadRegister(restored, 1, 0) & 0x01);
    }

    [Fact]
    public void CanReceiveTracksEnableAndReceiveBufferAvailability()
    {
        Scc8530 scc = new();
        Assert.False(scc.CanReceive(0));

        WriteRegister(scc, 0, 3, 0x01);
        Assert.True(scc.CanReceive(0));

        scc.Receive(0, 0x41);
        Assert.False(scc.CanReceive(0));
        Assert.Equal(0x41, scc.ReadData(0));
        Assert.True(scc.CanReceive(0));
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
