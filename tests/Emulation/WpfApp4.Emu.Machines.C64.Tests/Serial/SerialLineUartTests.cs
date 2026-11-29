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

    [Fact]
    public void ChangingFormatMidFrame_DoesNotStallTheNextFrame()
    {
        var sender = Uart(300, "8N1");
        var receiver = Uart(300, "8N1");
        var got = new List<SerialByte>();
        receiver.Received += got.Add;

        Assert.True(sender.TrySend(0x55));
        for (var cycle = 0; cycle < Clock * 14 / 300; cycle++)
        {
            // The stop bit of 8N1 is sampled after cycle ~31196; switch to 7N1 before that, after data bit 7.
            if (cycle == 30_000) receiver.Settings = SerialLineSettings.Default with { Baud = 300, DataBits = 7 };
            sender.Advance(1, true);
            receiver.Advance(1, sender.Rxd);
        }

        Assert.Equal(new SerialByte(0x55, false, false), Assert.Single(got));

        sender.Settings = receiver.Settings;
        Assert.True(sender.TrySend(0x2A));
        for (var cycle = 0; cycle < Clock * 14 / 300; cycle++)
        {
            sender.Advance(1, true);
            receiver.Advance(1, sender.Rxd);
        }

        Assert.Equal(new SerialByte(0x2A, false, false), got[1]);
        Assert.Equal(2, got.Count);
    }

    [Fact]
    public void Advance_RefusesNegativeCycles()
    {
        var uart = Uart(300);

        Assert.Throws<ArgumentOutOfRangeException>(() => uart.Advance(-1, true));
    }

    [Fact]
    public void SettingsChangedMidFrame_DoNotChangeTheSpeedOfTheRestOfThatFrame()
    {
        var sender = Uart(300);
        var receiver = Uart(300);
        var got = new List<SerialByte>();
        receiver.Received += got.Add;

        Assert.True(sender.TrySend(0x55));
        for (var cycle = 0; cycle < Clock * 14 / 300; cycle++)
        {
            if (cycle == 5_000) sender.Settings = SerialLineSettings.Default with { Baud = 9600 };
            sender.Advance(1, true);
            receiver.Advance(1, sender.Rxd);
        }

        Assert.False(sender.IsSending);
        Assert.Equal(new SerialByte(0x55, false, false), Assert.Single(got));
    }

    [Fact]
    public void BackToBackFrames_KeepTheBitClockWithoutDrift()
    {
        var sender = Uart(300);
        const int frames = 200;
        long cycles = 0;

        for (var i = 0; i < frames; i++)
        {
            Assert.True(sender.TrySend(0x55));
            while (sender.IsSending)
            {
                sender.Advance(1, true);
                cycles++;
            }
        }

        // Ten bits at 300 baud take 10 * Clock / 300 cycles per frame; the total must match to within one cycle.
        var ideal = (double)frames * 10 * Clock / 300;
        Assert.True(Math.Abs(cycles - ideal) < 2, $"cycles={cycles}, ideal={ideal}");
    }
}
