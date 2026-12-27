using WpfApp4.Emu.Abstractions.Serial;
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
        Assert.Equal(0x4141, serial.ReadDataRegister() & 0xC7FF);
        Assert.Contains((11, true), interrupts);

        Assert.True(serial.TrySendToComputer(0x42));
        serial.Advance(20);
        Assert.NotEqual(0, serial.ReadDataRegister() & 0x8000);
        Assert.Equal(0x0141, serial.ReadDataRegister() & 0x07FF); // overrun keeps the unread byte and its stop bit
        serial.AcknowledgeReceive();
        Assert.Equal(0, serial.ReadDataRegister() & 0xC000);
        Assert.Contains((11, false), interrupts);
    }

    [Fact]
    public void NineBitReceiveSetsTheNinthSerdatrBitAndStopBitTen()
    {
        AmigaPaulaSerial serial = new();
        serial.WritePeriod(0x8000);
        Assert.True(serial.TrySendToComputer(0x01A5));
        serial.Advance(22);

        Assert.Equal(0x43A5, serial.ReadDataRegister() & 0xC7FF);
    }

    [Fact]
    public void NineBitReceivePreservesZeroNinthBitAndStopBitTen()
    {
        AmigaPaulaSerial serial = new();
        serial.WritePeriod(0x8000);
        Assert.True(serial.TrySendToComputer(0x00A5));
        serial.Advance(22);

        Assert.Equal(0x42A5, serial.ReadDataRegister() & 0xC7FF);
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

        Assert.Equal(0x417E, restored.ReadDataRegister() & 0xC7FF);
    }

    [Fact]
    public void NineBitWirePlugLoopbackPreservesBitEightInSerdatAndSerdatr()
    {
        AmigaPaulaSerial serial = new() { WirePlug = true };
        serial.WritePeriod(0x8000); // LONG=1 (9-bit mode), period=0 (22 cycles/char)
        serial.WriteData(0x0155);   // bit 8 = 1, low byte = 0x55
        serial.Advance(22);         // finish transmit -> loops back into receive queue
        serial.Advance(22);         // finish receive -> lands in SERDATR

        Assert.Equal(0x4355, serial.ReadDataRegister() & 0xC7FF);

        serial.AcknowledgeReceive();
        serial.WriteData(0x0055);   // bit 8 = 0
        serial.Advance(44);

        Assert.Equal(0x4255, serial.ReadDataRegister() & 0xC7FF);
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

    [Fact]
    public void WritingZeroToSerdatDoesNothing()
    {
        AmigaPaulaSerial serial = new();
        bool transmitted = false;
        serial.FrameTransmitted += _ => transmitted = true;
        serial.WritePeriod(0);
        serial.WriteData(0);

        Assert.False(serial.NeedsAdvance);
        Assert.Equal(0x3800, serial.ReadDataRegister() & 0x3800);
        serial.Advance(40);
        Assert.False(transmitted);
    }

    [Fact]
    public void SerdatHonorsExplicitStopBitsForEightN2AndNineN1AndNineN2()
    {
        AmigaPaulaSerial serial = new() { WirePlug = true };
        List<ushort> frames = [];
        serial.FrameTransmitted += frames.Add;

        // 8N2: 0x0300 | 0x5A -> 1 start + 8 data + 2 stop = 11 bits -> 22 CPU cycles at SERPER=0
        serial.WritePeriod(0);
        serial.WriteData(0x035A);
        serial.Advance(21);
        Assert.Empty(frames);
        serial.Advance(1);
        Assert.Equal([(ushort)0x005A], frames);
        serial.Advance(20);
        Assert.Equal(0x415A, serial.ReadDataRegister() & 0xC7FF);
        serial.AcknowledgeReceive();

        // 9N1 with explicit stop bit at bit 9: 0x0200 | 0x01A5 = 0x03A5 -> 1 start + 9 data + 1 stop = 11 bits -> 22 cycles
        frames.Clear();
        serial.WritePeriod(0x8000);
        serial.WriteData(0x03A5);
        serial.Advance(21);
        Assert.Empty(frames);
        serial.Advance(1);
        Assert.Equal([(ushort)0x01A5], frames);
        serial.Advance(22);
        Assert.Equal(0x43A5, serial.ReadDataRegister() & 0xC7FF);
        serial.AcknowledgeReceive();

        // 9N2 with explicit stop bits at bits 9 and 10: 0x0600 | 0x00A5 = 0x06A5 -> 12 bits -> 24 cycles
        frames.Clear();
        serial.WriteData(0x06A5);
        serial.Advance(23);
        Assert.Empty(frames);
        serial.Advance(1);
        Assert.Equal([(ushort)0x00A5], frames);
    }

    [Fact]
    public void FramingErrorClearsStopBitInSerdatrAndReportsFramingErrorOnTransmit()
    {
        AmigaPaulaSerial serial = new();
        serial.WritePeriod(0);

        // Simulated 8-bit receive with framing error (stop bit 8 = 0)
        Assert.True(serial.TrySendToComputer(0x55, framingError: true));
        serial.Advance(20);
        Assert.Equal(0x4055, serial.ReadDataRegister() & 0xC7FF);
        Assert.Equal(0, serial.ReadDataRegister() & 0x0100);
        serial.AcknowledgeReceive();

        // Simulated 9-bit receive with framing error (stop bit 9 = 0, bit 8 = 1)
        serial.WritePeriod(0x8000);
        Assert.True(serial.TrySendToComputer(0x0155, framingError: true));
        serial.Advance(22);
        Assert.Equal(0x4155, serial.ReadDataRegister() & 0xC7FF);
        Assert.Equal(0, serial.ReadDataRegister() & 0x0200);
        serial.AcknowledgeReceive();

        // Transmit 8-bit word with bit 8 = 0 and bit 9 = 1 -> framing error on stop bit 8
        List<SerialByte> farBytes = [];
        serial.FarReceived += farBytes.Add;
        serial.WirePlug = true;
        serial.WritePeriod(0);
        serial.WriteData(0x025A);
        serial.Advance(22); // 11 bits
        Assert.Single(farBytes);
        Assert.Equal(new SerialByte(0x5A, FramingError: true, ParityError: false), farBytes[0]);
        serial.Advance(20);
        Assert.Equal(0x405A, serial.ReadDataRegister() & 0xC7FF);
    }

    [Fact]
    public void RxdBitReflectsReceiveBreakAndLoopbackUartBrk()
    {
        AmigaPaulaSerial serial = new();
        Assert.Equal(0x0800, serial.ReadDataRegister() & 0x0800);

        serial.SetReceiveLineLow(true);
        Assert.Equal(0, serial.ReadDataRegister() & 0x0800);

        serial.SetReceiveLineLow(false);
        Assert.Equal(0x0800, serial.ReadDataRegister() & 0x0800);

        serial.SetBreakEnabled(true);
        Assert.Equal(0x0800, serial.ReadDataRegister() & 0x0800); // TXD break only affects RXD when looped back

        serial.WirePlug = true;
        Assert.Equal(0, serial.ReadDataRegister() & 0x0800);

        AmigaPaulaSerialSnapshot snap = serial.Capture();
        AmigaPaulaSerial restored = new() { WirePlug = true };
        restored.Restore(snap);
        Assert.Equal(0, restored.ReadDataRegister() & 0x0800);
    }
}
