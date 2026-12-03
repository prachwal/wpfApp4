using FluentAssertions;
using WpfApp4.Emu.Devices.Pc;
using Xunit;

namespace WpfApp4.Emu.Devices.Pc.Tests;

/// <summary>Microsoft serial mouse on COM1: identification with DTR and RTS, and the three-byte packet at 1200 7N1.</summary>
public sealed class MicrosoftSerialMouseTests
{
    private const long Clock = 4_772_727;

    private static (Uart8250 Uart, MicrosoftSerialMouse Mouse) Create()
    {
        var uart = new Uart8250(() => { }, Clock);
        var mouse = new MicrosoftSerialMouse(uart, Clock);
        uart.FarSettings = MicrosoftSerialMouse.Format;
        // The program's side: 1200 baud (divisor 96), 7 data bits, no parity, one stop bit (LCR 0x02).
        uart.Out(3, 0x80);
        uart.Out(0, 96);
        uart.Out(1, 0);
        uart.Out(3, 0x02);
        return (uart, mouse);
    }

    /// <summary>Runs both devices for <paramref name="cycles"/> in small steps and collects the bytes the UART receives.</summary>
    private static List<byte> Run(Uart8250 uart, MicrosoftSerialMouse mouse, long cycles)
    {
        var received = new List<byte>();
        for (long done = 0; done < cycles; done += 100)
        {
            mouse.Advance(100);
            uart.Advance(100);
            if ((uart.In(5) & 0x01) != 0) received.Add(uart.In(0));
        }

        return received;
    }

    [Fact]
    public void PoweredByDtrAndRts_IdentifiesWithLetterM()
    {
        var (uart, mouse) = Create();
        uart.Out(4, 0x00);
        Run(uart, mouse, 300_000).Should().BeEmpty("no power while DTR and RTS are low");

        uart.Out(4, 0x03); // DTR and RTS up: power on
        var received = Run(uart, mouse, 300_000);

        received.Should().ContainSingle().Which.Should().Be((byte)'M');
    }

    [Fact]
    public void Motion_IsSentAsThreeBytePacket_WithButtons()
    {
        var (uart, mouse) = Create();
        uart.Out(4, 0x03);
        Run(uart, mouse, 300_000); // identification first
        mouse.Move(5, -3);
        mouse.SetButtons(left: true, right: false);

        var received = Run(uart, mouse, 300_000);

        // Byte 1: sync bit 6, left button bit 5, Y high bits 3-2 (-3 = ...11111101 gives 11), X high bits 1-0 (5 gives 00).
        received.Should().Equal(0x6C, 0x05, 0x3D);
    }

    [Fact]
    public void LargeMotion_IsSplitIntoPacketsOf127()
    {
        var (uart, mouse) = Create();
        uart.Out(4, 0x03);
        Run(uart, mouse, 300_000);
        mouse.Move(200, 0);

        // 200 = 127 + 73: two packets, 25 ms apart. X6 of each value is bit 0 of byte 1; X5..X0 are byte 2.
        var received = Run(uart, mouse, 600_000);

        received.Should().Equal(0x41, 0x3F, 0x00, 0x41, 0x09, 0x00);
    }
}
