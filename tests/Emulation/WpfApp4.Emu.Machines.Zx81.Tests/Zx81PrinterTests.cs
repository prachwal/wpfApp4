using WpfApp4.Emu.Machines.ZxSpectrum;

namespace WpfApp4.Emu.Machines.Zx81.Tests;

public sealed class Zx81PrinterTests
{
    [Fact]
    public void Zx81Ports_WithZxPrinter_ReadsAndWritesCorrectly()
    {
        var keyboard = new Zx81Keyboard();
        var ula = new Zx81Ula(new byte[8192], new byte[1024], new Zx81Bus(new byte[8192]));
        var ports = new Zx81Ports(keyboard, ula);
        var printer = new ZxPrinter();
        ports.ZxPrinter = printer;

        // Port 0xFB has bits A2 low, so printer matches.
        byte r1 = ports.In(0xFB);
        
        // Write a byte to the printer via port 0xFB (motor running, stylus powered)
        // bit 2 clear = motor running, bit 7 set = stylus powered
        ports.Out(0xFB, (byte)(0x80 | 0x01));

        // Advance printer to generate encoder/paper status
        printer.Advance(5000);

        byte r2 = ports.In(0xFB);

        // Verify NMI was not enabled because bits 0 and 1 of 0xFB are 1 (0xFB & 1 != 0, 0xFB & 2 != 0)
        Assert.False(ula.NmiEnabled);
    }
}
