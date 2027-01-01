using WpfApp4.Emu.Machines.ZxSpectrum;

namespace WpfApp4.Emu.Machines.Zx81.Tests;

public sealed class Zx81PrinterTests
{
    [Fact]
    public void Zx81Ports_WithZxPrinter_ReadsPresenceEncoderPaperAndResetsCleanly()
    {
        var bus = new Zx81Bus(new byte[8192]);
        var ula = bus.Ula;
        var ports = bus.Ports;

        // Without printer attached, port 0xFB bit 6 is high (printer absent).
        Assert.NotEqual(0, ports.In(0xFB) & 0x40);

        var printer = new ZxPrinter();
        bus.ZxPrinter = printer;

        // With printer attached, port 0xFB bit 6 is low (printer present), encoder/paper idle low.
        byte r1 = ports.In(0xFB);
        Assert.Equal(0, r1 & 0x40);
        Assert.Equal(0, r1 & 0x81);

        // Write a byte to the printer via port 0xFB (motor running, stylus powered)
        // bit 2 clear = motor running, bit 7 set = stylus powered
        ports.Out(0xFB, 0x80 | 0x01);

        // Advance printer to generate encoder/paper status
        bus.Advance(5000);

        byte r2 = ports.In(0xFB);
        Assert.Equal(0, r2 & 0x40);
        Assert.NotEqual(0, r2 & 0x01);
        Assert.NotEqual(0, r2 & 0x80);

        // Verify NMI was not enabled because bits 0 and 1 of 0xFB are 1 (0xFB & 1 != 0, 0xFB & 2 != 0)
        Assert.False(ula.NmiEnabled);

        // Bus reset clears printer motor/encoder/paper latches.
        bus.Reset();
        byte r3 = ports.In(0xFB);
        Assert.Equal(0, r3 & 0x40);
        Assert.Equal(0, r3 & 0x81);
    }
}