using WpfApp4.Emu.Abstractions.Serial;
using Xunit;

namespace WpfApp4.Emu.Machines.C64.Tests.Serial;

public sealed class SerialFrameCodecTests
{
    [Theory]
    [InlineData("8N1")]
    [InlineData("7E1")]
    [InlineData("7O1")]
    [InlineData("8N2")]
    [InlineData("8E1")]
    public void MatchingSettings_CarryEveryValue(string format)
    {
        Assert.True(SerialLineSettings.TryParse(2400, format, out var settings));
        Assert.Equal(format, settings.Format);
        var mask = (1 << settings.DataBits) - 1;
        for (var value = 0; value < 256; value++)
        {
            var result = SerialFrameCodec.Transfer((byte)value, settings, settings);
            Assert.Equal(new SerialByte((byte)(value & mask), false, false), result);
        }
    }

    [Fact]
    public void WrongBaud_GarblesTheByte()
    {
        var fast = new SerialLineSettings(2400);
        var slow = new SerialLineSettings(1200);

        var wrong = Enumerable.Range(0, 256).Count(value =>
        {
            var result = SerialFrameCodec.Transfer((byte)value, fast, slow);
            return result.Value != value || result.FramingError;
        });

        Assert.True(wrong > 200, $"only {wrong} bytes were distorted");
    }

    [Fact]
    public void ParityMismatch_RaisesTheParityError()
    {
        var even = new SerialLineSettings(1200, 7, SerialParity.Even);
        var odd = even with { Parity = SerialParity.Odd };

        var result = SerialFrameCodec.Transfer(0x41, even, odd);

        Assert.Equal(0x41, result.Value);
        Assert.True(result.ParityError);
        Assert.False(result.FramingError);
    }

    [Fact]
    public void EncodedFrame_IsStartLsbFirstParityStop()
    {
        var bits = SerialFrameCodec.Encode(0x01, new SerialLineSettings(300, 7, SerialParity.Even));

        Assert.Equal([false, true, false, false, false, false, false, false, true, true], bits);
    }

    [Fact]
    public void SlowSenderToFastReceiver_ReadsExactBytes()
    {
        var slow = new SerialLineSettings(1200);
        var fast = new SerialLineSettings(2400);

        // A 1200 baud 8N1 sender read at 2400 baud: 0xFF loses its first data bit to the start cell,
        // and 0x00 has its stop bit read as a framing error.
        Assert.Equal(new SerialByte(0xFE, false, false), SerialFrameCodec.Transfer(0xFF, slow, fast));
        Assert.Equal(new SerialByte(0x00, true, false), SerialFrameCodec.Transfer(0x00, slow, fast));
    }

    [Theory]
    [InlineData(0, "8N1")]
    [InlineData(2400, "9N1")]
    [InlineData(2400, "8X1")]
    [InlineData(2400, "8N3")]
    [InlineData(2400, "81")]
    public void BadSettings_AreRefused(int baud, string format) =>
        Assert.False(SerialLineSettings.TryParse(baud, format, out _));

    [Fact]
    public void Transfer_RefusesAReceiverWithoutABaudRate()
    {
        // The record constructor accepts any value (restored states rely on it); the division must never see a zero.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SerialFrameCodec.Transfer(0x55, SerialLineSettings.Default, new SerialLineSettings(0)));
    }
}
