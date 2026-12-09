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
    public void ReceiverRaisesBufferFullInterruptAndUdrReadClearsBufferFlag()
    {
        Mfp68901 mfp = new();
        mfp.Write(0x15, 0x01); // receiver enabled
        mfp.Write(4, 0x10); // source 12 enabled in IERB
        mfp.Write(10, 0x10); // source 12 unmasked in IMRB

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
        mfp.Write(4, 0x02); // source 9 (transmit buffer empty) enabled in IERB
        mfp.Write(10, 0x02); // source 9 unmasked in IMRB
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
