using WpfApp4.Emu.Abstractions.Serial;
using Xunit;

namespace WpfApp4.Emu.Machines.C64.Tests.Serial;

public sealed class SerialLineUartTests
{
    private const long Clock = 985_248;

    private static SerialLineUart Uart(int baud, string format = "8N1")
    {
        Assert.True(SerialLineSettings.TryParse(baud, format, out var settings));
        return new SerialLineUart(Clock) { Settings = settings };
    }

    [Theory]
    [InlineData(300, "8N1")]
    [InlineData(2400, "7E1")]
    [InlineData(9600, "8N1")]
    [InlineData(38400, "8N2")]
    public void WhatOneUartSends_AnotherReads(int baud, string format)
    {
        var sender = Uart(baud, format);
        var receiver = Uart(baud, format);
        var got = new List<SerialByte>();
        receiver.Received += got.Add;
        var mask = (1 << sender.Settings.DataBits) - 1;
        byte[] sent = [0x00, 0x55, 0x7F, 0x2A, 0x41];

        foreach (var value in sent)
        {
            Assert.True(sender.TrySend(value));
            Assert.False(sender.TrySend(value), "one frame at a time");
            for (var i = 0; i < Clock * 14 / baud; i++)
            {
                sender.Advance(1, true);
                receiver.Advance(1, sender.Rxd);
            }

            Assert.False(sender.IsSending);
        }

        Assert.Equal(sent.Select(v => new SerialByte((byte)(v & mask), false, false)), got);
    }

    [Fact]
    public void ShortGlitch_IsNotAStartBit()
    {
        var receiver = Uart(300);
        var got = 0;
        receiver.Received += _ => got++;

        receiver.Advance(10, false);
        for (var i = 0; i < 20_000; i++) receiver.Advance(1, true);

        Assert.Equal(0, got);
    }

    [Fact]
    public void LineStuckLow_GivesOneFramingError_NotAStream()
    {
        var receiver = Uart(2400);
        var got = new List<SerialByte>();
        receiver.Received += got.Add;

        receiver.Advance(1, true);
        for (var i = 0; i < 50_000; i++) receiver.Advance(1, false);

        Assert.True(Assert.Single(got).FramingError);
    }

    [Fact]
    public void Reset_LeavesTheLineIdle()
    {
        var uart = Uart(300);
        Assert.True(uart.TrySend(0));
        Assert.False(uart.Rxd);

        uart.Reset();

        Assert.True(uart.Rxd);
        Assert.False(uart.IsSending);
    }
}
