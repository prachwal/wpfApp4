using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Machines.Cpc;
using Xunit;

namespace WpfApp4.Modules.Amstrad.Tests;

public sealed class CpcPpiTests
{
    [Fact]
    public void PortC_ShouldUpdateKeyboardRowMotorTapeOutAndBsr()
    {
        Ay38910 ay = new(1_000_000);
        CpcKeyboard keyboard = new();
        keyboard.SetKey(5, 2, true);
        CpcPpi ppi = new(ay, keyboard, () => false, () => false);

        ppi.Write(2, 0x15); // motor on (bit 4), row 5
        Assert.True(ppi.MotorOn);
        Assert.False(ppi.TapeOut);
        Assert.Equal((byte)0x15, ppi.PortC);
        Assert.Equal((byte)0x15, ppi.Read(2));
        Assert.Equal((byte)0xFB, ay.PortAInput);

        ppi.Write(3, 0x0B); // BSR: set PC5 (TapeOut = 1)
        Assert.True(ppi.TapeOut);
        Assert.Equal((byte)0x35, ppi.PortC);
        Assert.Equal((byte)0x35, ppi.Read(2));

        ppi.Write(3, 0x0A); // BSR: clear PC5 (TapeOut = 0)
        Assert.False(ppi.TapeOut);
        Assert.Equal((byte)0x15, ppi.PortC);
    }

    [Fact]
    public void Psg_ShouldLatchAddressWriteAndReadRegisterAcrossModes82And92()
    {
        Ay38910 ay = new(1_000_000);
        CpcKeyboard keyboard = new();
        CpcPpi ppi = new(ay, keyboard, () => false, () => false);

        ppi.Write(3, 0x82); // Port A output, Port B input, Port C output
        ppi.Write(0, 0x07); // select R7
        ppi.Write(2, 0xC0); // PSG latch address
        ppi.Write(2, 0x00); // inactive
        ppi.Write(0, 0x38);
        ppi.Write(2, 0x80); // PSG write
        ppi.Write(2, 0x00);

        Assert.Equal((byte)0x38, ay.ReadRegister(7));

        // Switch Port A to input (mode 0x92) and read back from PSG
        ppi.Write(3, 0x92);
        ppi.Write(2, 0x40); // PSG read
        Assert.Equal((byte)0x38, ppi.Read(0));
        Assert.Equal((byte)0x38, ppi.PortA);

        // Legacy mode 0x82 PSG read also exposes register on Port A
        ppi.Write(3, 0x82);
        ppi.Write(0, 0x07);
        ppi.Write(2, 0xC0);
        ppi.Write(2, 0x40);
        Assert.Equal((byte)0x38, ppi.Read(0));
    }

    [Fact]
    public void PortB_ShouldReflectVsyncFiftyHzTapeAndPrinterBusyAndControlReadReturnsFF()
    {
        Ay38910 ay = new(1_000_000);
        CpcKeyboard keyboard = new();
        bool vsync = false;
        bool tapeIn = false;
        bool busy = true;
        CpcPpi ppi = new(ay, keyboard, () => vsync, () => tapeIn, fiftyHz: false, () => busy);

        Assert.Equal((byte)0x6E, ppi.Read(1)); // 0x7E & ~0x10 (60 Hz), vsync=0, tapeIn=0, busy=1
        vsync = true;
        tapeIn = true;
        busy = false;
        Assert.Equal((byte)0xAF, ppi.Read(1)); // (0x7E & ~0x10 & ~0x40) | 0x01 | 0x80 = 0x2E | 0x81 = 0xAF
        Assert.Equal((byte)0xFF, ppi.Read(3));
    }

    [Fact]
    public void Reset_ShouldClearPortsAndRestoreDefaultMode82()
    {
        Ay38910 ay = new(1_000_000);
        CpcKeyboard keyboard = new();
        CpcPpi ppi = new(ay, keyboard, () => false, () => false);

        ppi.Write(0, 0x55);
        ppi.Write(2, 0x35);
        ppi.Write(3, 0x92);

        ppi.Reset();

        Assert.Equal((byte)0, ppi.PortA);
        Assert.Equal((byte)0, ppi.PortC);
        Assert.Equal((byte)0, ppi.ControlWord);
        Assert.Equal((byte)0, ppi.Read(0));
        Assert.Equal((byte)0, ppi.Read(2));
    }
}
