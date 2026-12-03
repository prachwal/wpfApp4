using FluentAssertions;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.Pc;
using Xunit;

namespace WpfApp4.Emu.Devices.Pc.Tests;

/// <summary>UART 8250 of COM1: divisor and format, frame timing against the far end, OUT2 gating, loopback and modem deltas.</summary>
public sealed class Uart8250Tests
{
    private const long Clock = 4_772_727;

    // Frame time of 8N1 at 9600 baud: 10 bits, rounded up to cycles.
    private const long Frame9600 = (Clock * 10 + 9600 - 1) / 9600;

    private static (Uart8250 Uart, List<SerialByte> Sent) Create()
    {
        var uart = new Uart8250(() => { }, Clock);
        var sent = new List<SerialByte>();
        uart.FarReceived += sent.Add;
        return (uart, sent);
    }

    private static void SetFormat(Uart8250 uart, int divisor, byte lcr)
    {
        uart.Out(3, 0x80); // DLAB
        uart.Out(0, (byte)(divisor & 0xFF));
        uart.Out(1, (byte)(divisor >> 8));
        uart.Out(3, lcr);
    }

    [Fact]
    public void Divisor_SetsBaudRateAndFormat()
    {
        var (uart, _) = Create();
        SetFormat(uart, divisor: 12, lcr: 0x03);

        uart.ChipSettings.Should().Be(new SerialLineSettings(9600, 8, SerialParity.None, 1));
    }

    [Fact]
    public void Divisor_ZeroMeansNoClock()
    {
        var (uart, _) = Create();
        SetFormat(uart, divisor: 0, lcr: 0x03);

        uart.ChipSettings.Should().BeNull();
    }

    [Fact]
    public void Transmit_ReachesFarEnd_OnlyAfterTheFrameTime()
    {
        var (uart, sent) = Create();
        uart.FarSettings = new SerialLineSettings(9600);
        SetFormat(uart, divisor: 12, lcr: 0x03);

        uart.Out(0, 0x55);
        uart.Advance(0); // the character moves from the holding register to the shift register
        uart.In(5).Should().Be(0x20, "THRE is set again; TEMT waits for the shift register");

        uart.Advance(Frame9600 - 1);
        sent.Should().BeEmpty();
        uart.Advance(1);

        sent.Should().ContainSingle().Which.Value.Should().Be(0x55);
        sent[0].FramingError.Should().BeFalse();
        (uart.In(5) & 0x60).Should().Be(0x60, "shift register and holding register are both empty again");
    }

    [Fact]
    public void Transmit_ThreInterrupt_NeedsOut2()
    {
        var raised = 0;
        var uart = new Uart8250(() => raised++, Clock);
        SetFormat(uart, divisor: 12, lcr: 0x03);

        uart.Out(1, 0x02); // THRE interrupt enabled while the holding register is empty
        raised.Should().Be(0, "OUT2 (MCR bit 3) is off, so the card does not drive the line");

        uart.Out(4, 0x08);
        raised.Should().Be(1, "enabling OUT2 with THRE pending raises the line once");
        uart.In(2).Should().Be(0x02, "the THRE source is reported");
        uart.In(2).Should().Be(0x01, "reading IIR clears the THRE source");
    }

    [Fact]
    public void Receive_DeliversByteToRbr_WhenFormatsAgree()
    {
        var (uart, _) = Create();
        uart.FarSettings = new SerialLineSettings(9600);
        SetFormat(uart, divisor: 12, lcr: 0x03);

        uart.TrySendToComputer(0x41).Should().BeTrue();
        uart.Advance(0); // the frame starts on the wire
        uart.Advance(Frame9600);

        (uart.In(5) & 0x01).Should().Be(0x01, "data ready");
        uart.In(0).Should().Be(0x41);
        (uart.In(5) & 0x01).Should().Be(0, "reading RBR clears data ready");
    }

    [Fact]
    public void Receive_WithDifferentParity_ShowsFramingError()
    {
        // 0x41 has two 1-bits, so even parity sends a 0 parity bit. A receiver set to 8N1 reads that bit as its stop bit.
        var (uart, _) = Create();
        uart.FarSettings = new SerialLineSettings(9600, 8, SerialParity.Even, 1);
        SetFormat(uart, divisor: 12, lcr: 0x03);

        uart.TrySendToComputer(0x41);
        uart.Advance(0);
        uart.Advance(Frame9600 + 1000);

        (uart.In(5) & 0x08).Should().Be(0x08, "framing error bit set");
    }

    [Fact]
    public void Loopback_FeedsTransmitBackToReceiver_WithoutTheFarEnd()
    {
        var (uart, sent) = Create();
        SetFormat(uart, divisor: 12, lcr: 0x03);
        uart.Out(4, 0x10); // loopback

        uart.Out(0, 0x5A);
        uart.Advance(0);
        uart.Advance(Frame9600);

        sent.Should().BeEmpty();
        uart.In(0).Should().Be(0x5A);
    }

    [Fact]
    public void ModemLines_ReportDeltasUntilMsrIsRead()
    {
        var (uart, _) = Create();

        uart.SetDeviceLines(new SerialDeviceLines(Cts: true, Dsr: false, Dcd: false, Ri: false));

        uart.In(6).Should().Be(0x11, "CTS is active and its delta bit is set");
        uart.In(6).Should().Be(0x10, "the delta clears when MSR is read");
    }

    [Fact]
    public void ComputerLines_FollowDtrAndRtsInMcr()
    {
        var (uart, _) = Create();
        uart.Out(4, 0x02);

        uart.ComputerLines.Should().Be(new SerialControlLines(Dtr: false, Rts: true));
    }
}
