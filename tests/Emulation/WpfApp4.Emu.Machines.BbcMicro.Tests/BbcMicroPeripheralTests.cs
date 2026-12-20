using WpfApp4.Emu.Machines.BbcMicro;
using Xunit;

namespace WpfApp4.Emu.Machines.BbcMicro.Tests;

public sealed class BbcMicroPeripheralTests
{
    [Fact]
    public void TextInputAcceptsOsCommandsAndRejectsUnsupportedCharacters()
    {
        BbcMicroBus bus = new();
        Assert.False(bus.TypeText("LOAD €"));
        Assert.True(bus.TypeText("*LOAD \"TEST\" 1900\r"));
        Assert.True(bus.TypeText("!\"#$%&'()*=+<>?:@^"));
    }

    [Fact]
    public void PrinterUserViaStrobeCapturesDataAndSignalsAck()
    {
        BbcMicroBus bus = new();
        List<byte> sent = [];
        bus.PrinterByte += sent.Add;
        bus.PrinterReady = () => true;
        bus.Write((ushort)0xfe63, 0xff);
        bus.Write((ushort)0xfe6f, 0x41);
        bus.Write((ushort)0xfe6e, 0x82);
        bus.Write((ushort)0xfe6c, 0x0c);
        Assert.Empty(sent);
        bus.Write((ushort)0xfe6c, 0x0e);
        Assert.Equal(0x41, Assert.Single(sent));
        Assert.True(bus.UserVia.Irq);
    }

    [Fact]
    public void SerialModeRoutesBytesThroughAcia()
    {
        BbcMicroBus bus = new();
        List<byte> sent = [];
        bus.SerialTransmitted += sent.Add;
        Assert.False(bus.ReceiveSerial(0x41));
        bus.Write((ushort)0xfe10, 0x40);
        bus.Write((ushort)0xfe08, 0x80);
        Assert.True(bus.ReceiveSerial(0x41));
        Assert.Equal(0x81, bus.Read((ushort)0xfe08) & 0x81);
        Assert.Equal(0x41, bus.Read((ushort)0xfe09));
        bus.Write((ushort)0xfe09, 0x42);
        Assert.Equal(0x42, Assert.Single(sent));
    }

    [Fact]
    public void TapeAdvancesOnlyWithMotorAndCassetteSelected()
    {
        byte[] image = [.. "UEF File!\0"u8, 0, 0, 0, 1, 1, 0, 0, 0, 0x41];
        BbcUefTape tape = BbcUefTape.Parse(image);
        tape.Playing = true;
        BbcMicroBus bus = new();
        bus.SetTape(tape);
        bus.Advance(BbcMicroBus.ClockHz);
        Assert.Equal(0, tape.Position);
        bus.Write((ushort)0xfe10, 0x80);
        bus.Advance(BbcMicroBus.ClockHz);
        Assert.Equal(1, tape.Position);
        Assert.Equal(0x41, bus.Read((ushort)0xfe09));
    }

    [Fact]
    public void TapeRejectsTruncatedChunk()
    {
        byte[] image = [.. "UEF File!\0"u8, 0, 0, 0, 1, 8, 0, 0, 0, 0x41];
        Assert.Throws<InvalidDataException>(() => BbcUefTape.Parse(image));
    }

    [Fact]
    public void CassetteCarrierSignalsAciaUntilDataRegisterIsRead()
    {
        byte[] image = [.. "UEF File!\0"u8, 0, 0, 0x10, 0x01, 2, 0, 0, 0, 10, 0];
        BbcUefTape tape = BbcUefTape.Parse(image);
        tape.Playing = true;
        BbcMicroBus bus = new();
        bus.SetTape(tape);
        bus.Write((ushort)0xfe08, 0x80);
        bus.Write((ushort)0xfe10, 0x80);
        bus.Advance(BbcMicroBus.ClockHz);
        Assert.Equal(0x84, bus.Read((ushort)0xfe08) & 0x84);
        _ = bus.Read((ushort)0xfe09);
        Assert.Equal(0, bus.Read((ushort)0xfe08) & 0x84);
    }
}
