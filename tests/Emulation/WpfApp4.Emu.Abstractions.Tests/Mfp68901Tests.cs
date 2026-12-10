using WpfApp4.Emu.Abstractions.Chips;

namespace WpfApp4.Emu.Abstractions.Tests;

public sealed class Mfp68901Tests
{
    [Fact]
    public void TimerDConfigurationProducesTheAtari9600BaudRate()
    {
        Mfp68901 mfp = new();
        mfp.Write(0x12, 2);
        mfp.Write(0x0E, 1); // Timer D prescaler /4.
        mfp.Write(0x14, 0x88); // asynchronous 8N1, USART clock /16.

        Assert.Equal(9600, mfp.SerialBaudRate);
        Assert.Equal(new WpfApp4.Emu.Abstractions.Serial.SerialLineSettings(9600), mfp.TransmitSettings);
    }

    [Fact]
    public void ChannelsFifteenToEightLiveInTheARegistersAndSevenToZeroInTheBRegisters()
    {
        Mfp68901 mfp = new();
        mfp.Write(1, 0x00); // falling edges
        mfp.Write(3, 0x81); mfp.Write(9, 0x81); // IERA/IMRA: channels 15 (GPIP7) and 8 (Timer B)
        mfp.Write(4, 0x01); mfp.Write(10, 0x01); // IERB/IMRB: channel 0 (GPIP0)

        mfp.GpipInput = 0x7E; // GPIP7 and GPIP0 fall

        Assert.Equal(0x80, mfp.Read(5)); // IPRA: channel 15
        Assert.Equal(0x01, mfp.Read(6)); // IPRB: channel 0
        Assert.Equal(0x4F, mfp.Acknowledge());
    }

    [Theory]
    [InlineData(0x40, 0x00)] // S = 0: automatic end of interrupt, no in-service bit
    [InlineData(0x48, 0x01)] // S = 1: software end of interrupt, in-service bit stays until written to zero
    public void VectorRegisterSBitSelectsWhetherAcknowledgeSetsTheInServiceBit(byte vr, byte expectedIsrb)
    {
        Mfp68901 mfp = new();
        mfp.Write(0x0B, vr);
        mfp.Write(1, 0x00);
        mfp.Write(4, 0x01); mfp.Write(10, 0x01);
        mfp.GpipInput = 0xFE;

        Assert.Equal(0x40 | 0x00, mfp.Acknowledge() & 0x4F);

        Assert.Equal(expectedIsrb, mfp.Read(8)); // ISRB
        Assert.Equal(0, mfp.Read(6)); // IPRB cleared by the acknowledge
    }

    [Fact]
    public void ReceiverRaisesBufferFullInterruptAndUdrReadClearsBufferFlag()
    {
        Mfp68901 mfp = new();
        mfp.Write(0x15, 0x01); // receiver enabled
        mfp.Write(3, 0x10); // channel 12 (receive buffer full) enabled in IERA
        mfp.Write(9, 0x10); // channel 12 unmasked in IMRA

        mfp.Receive(0x41);

        Assert.Equal(0x80, mfp.Read(0x15) & 0x80);
        Assert.Equal(6, mfp.InterruptLevel);
        Assert.Equal(0x4C, mfp.Acknowledge());
        Assert.Equal(0x41, mfp.Read(0x17));
        Assert.Equal(0, mfp.Read(0x15) & 0x80);
    }

    [Fact]
    public void TransmitterSendsOnlyAfterTimerDClocksAndSnapshotRestoresInFlightCharacter()
    {
        Mfp68901 mfp = new();
        mfp.Write(0x12, 2);
        mfp.Write(0x0E, 1);
        mfp.Write(0x14, 0x88);
        mfp.Write(3, 0x02); // channel 9 (transmit error) enabled in IERA
        mfp.Write(9, 0x02); // channel 9 unmasked in IMRA
        mfp.Write(0x16, 0x01); // transmitter enabled
        List<byte> sent = [];
        mfp.Transmitted += sent.Add;
        mfp.Write(0x17, 0xA5);
        mfp.Advance(4000);

        Assert.Empty(sent);
        byte[] snapshot = mfp.CaptureState();
        mfp.Advance(6000);
        Assert.Equal([0xA5], sent);
        Assert.Equal(0xC0, mfp.Read(0x16) & 0xC0); // TBE and transmit underrun after the frame.
        Assert.Equal(6, mfp.InterruptLevel);

        Mfp68901 restored = new();
        restored.RestoreState(snapshot);
        List<byte> restoredSent = [];
        restored.Transmitted += restoredSent.Add;
        restored.Advance(6000);
        Assert.Equal([0xA5], restoredSent);
    }

    [Fact]
    public void PreUsartSnapshotRestoresTheOriginalMfpStateLayout()
    {
        Mfp68901 mfp = new();
        byte[] oldSnapshot = mfp.CaptureState()[..114];
        Mfp68901 restored = new();

        restored.RestoreState(oldSnapshot);

        Assert.Equal(114, oldSnapshot.Length);
        Assert.Equal(0, restored.Read(0x15));
        Assert.Equal(0x80, restored.Read(0x16) & 0x80);
    }
}
