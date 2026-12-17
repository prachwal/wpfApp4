using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaPaulaSerialTests
{
    [Fact]
    public void TransmitUsesSerperAndRaisesTbeWhenHoldingRegisterMoves()
    {
        AmigaPaulaSerial serial = new();
        List<(int Bit, bool Active)> interrupts = [];
        List<byte> output = [];
        serial.AttachInterrupt((bit, active) => interrupts.Add((bit, active)));
        serial.FarReceived += value => output.Add(value.Value);
        serial.WritePeriod(0);
        serial.WriteData(0x005A);

        Assert.Equal(0x2800, serial.ReadDataRegister() & 0x3800); // TBE, RXD; shifter busy
        Assert.Contains((0, true), interrupts);
        serial.Advance(19);
        Assert.Empty(output);
        serial.Advance(1);

        Assert.Equal(new byte[] { 0x5A }, output);
        Assert.True((serial.ReadDataRegister() & 0x3000) == 0x3000);
    }

    [Fact]
    public void ReceiveRaisesRbfAndTracksOverrunUntilAcknowledged()
    {
        AmigaPaulaSerial serial = new();
        List<(int Bit, bool Active)> interrupts = [];
        serial.AttachInterrupt((bit, active) => interrupts.Add((bit, active)));
        serial.WritePeriod(0);
        Assert.True(serial.TrySendToComputer(0x41));
        serial.Advance(20);
        Assert.Equal(0x4041, serial.ReadDataRegister() & 0xC7FF);
        Assert.Contains((11, true), interrupts);

        Assert.True(serial.TrySendToComputer(0x42));
        serial.Advance(20);
        Assert.NotEqual(0, serial.ReadDataRegister() & 0x8000);
        Assert.Equal(0x0041, serial.ReadDataRegister() & 0x07FF); // overrun keeps the unread byte
        serial.AcknowledgeReceive();
        Assert.Equal(0, serial.ReadDataRegister() & 0xC000);
        Assert.Contains((11, false), interrupts);
    }

    [Fact]
    public void NineBitReceiveSetsTheNinthSerdatrBit()
    {
        AmigaPaulaSerial serial = new();
        serial.WritePeriod(0x8000);
        Assert.True(serial.TrySendToComputer(0x01A5));
        serial.Advance(22);

        Assert.Equal(0x41A5, serial.ReadDataRegister() & 0xC7FF);
    }

    [Fact]
    public void NineBitReceivePreservesZeroNinthBit()
    {
        AmigaPaulaSerial serial = new();
        serial.WritePeriod(0x8000);
        Assert.True(serial.TrySendToComputer(0x00A5));
        serial.Advance(22);

        Assert.Equal(0x40A5, serial.ReadDataRegister() & 0xC7FF);
    }

    [Fact]
    public void NineBitTransmitPreservesTheNinthDataBit()
    {
        AmigaPaulaSerial serial = new();
        ushort? transmitted = null;
        serial.FrameTransmitted += value => transmitted = value;
        serial.WritePeriod(0x8000);
        serial.WriteData(0x01A5);
        serial.Advance(22);

        Assert.Equal((ushort)0x01A5, transmitted);
    }

    [Fact]
    public void WirePlugLoopsBackAndSnapshotPreservesAnInFlightFrame()
    {
        AmigaPaulaSerial serial = new() { WirePlug = true };
        serial.WritePeriod(0);
        serial.WriteData(0x007E);
        serial.Advance(8);
        AmigaPaulaSerialSnapshot snapshot = serial.Capture();
        AmigaPaulaSerial restored = new() { WirePlug = true };
        restored.Restore(snapshot);
        restored.Advance(12);
        restored.Advance(20);

        Assert.Equal(0x407E, restored.ReadDataRegister() & 0xC7FF);
    }

    [Fact]
    public void NineBitWirePlugLoopbackPreservesBitEightInSerdatAndSerdatr()
    {
        AmigaPaulaSerial serial = new() { WirePlug = true };
        serial.WritePeriod(0x8000); // LONG=1 (9-bit mode), period=0 (22 cycles/char)
        serial.WriteData(0x0155);   // bit 8 = 1, low byte = 0x55
        serial.Advance(22);         // finish transmit -> loops back into receive queue
        serial.Advance(22);         // finish receive -> lands in SERDATR

        Assert.Equal(0x4155, serial.ReadDataRegister() & 0xC7FF);

        serial.AcknowledgeReceive();
        serial.WriteData(0x0055);   // bit 8 = 0
        serial.Advance(44);

        Assert.Equal(0x4055, serial.ReadDataRegister() & 0xC7FF);
    }

    [Fact]
    public void NineBitTransmitLatchesLongBitAcrossPeriodChanges()
    {
        AmigaPaulaSerial serial = new();
        ushort? transmitted = null;
        serial.FrameTransmitted += value => transmitted = value;
        serial.WritePeriod(0x8000); // 9-bit mode when SERDAT starts
        serial.WriteData(0x01A5);
        serial.WritePeriod(0x0000); // switch SERPER back to 8-bit mid-frame
        serial.Advance(22);

        Assert.Equal((ushort)0x01A5, transmitted);
    }
}
