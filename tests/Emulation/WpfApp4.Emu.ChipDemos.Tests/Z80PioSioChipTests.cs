using WpfApp4.Emu.Devices.Z80Pio;
using WpfApp4.Emu.Devices.Z80Sio;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

/// <summary>Z80 PIO and SIO (Kaypro) against Zilog UM0081 and the Z80 SIO manual.</summary>
public sealed class Z80PioSioChipTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void Pio_InterruptDisableWord_ShouldOnlyChangeTheEnableBit()
    {
        var pio = new Z80Pio();
        pio.Out(2, 0xCF); // mode 3
        pio.Out(2, 0xFF); // all bits inputs
        pio.Out(2, 0xB7); // enable, OR, active high, mask follows
        pio.Out(2, 0xFE); // monitor bit 0 only
        pio.Out(2, 0x03); // disable
        pio.Out(2, 0x83); // enable again: polarity must still be "high"

        pio.InterruptRequested.Should().BeFalse("bit 0 is low and the programmed polarity is active high");
        pio.PortAInput = 0x01;
        pio.InterruptRequested.Should().BeTrue();
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Pio_Mode2_ShouldNotExpectAMaskWordAndExistsOnlyOnPortA()
    {
        var pio = new Z80Pio();
        pio.Out(2, 0x8F); // port A mode 2
        pio.Out(2, 0xA0); // vector word, not an I/O mask
        pio.InterruptVector.Should().Be(0xA0);

        var written = new List<byte>();
        pio.PortBOutput += written.Add;
        pio.Out(3, 0x0F); // port B mode 0
        pio.Out(3, 0x8F); // mode 2 on port B is not valid and is ignored
        pio.Out(1, 0x55);
        written.Should().Equal((byte)0, (byte)0x55);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Sio_ReceiveFifoHoldsThreeCharactersAndTheFourthOverruns()
    {
        var sio = new Z80Sio();
        sio.Out(3, 0x05); sio.Out(3, 0x08); // WR5 = Tx enable (not needed here)
        sio.TryReceive(0, 1).Should().BeTrue();
        sio.TryReceive(0, 2).Should().BeTrue();
        sio.TryReceive(0, 3).Should().BeTrue();
        sio.TryReceive(0, 4).Should().BeFalse();

        sio.Out(2, 0x01); // RR1 of channel A
        (sio.In(2) & 0x20).Should().Be(0x20, "RR1 bit 5 is receive overrun");
        sio.In(0).Should().Be(1);
        sio.In(0).Should().Be(2);
        sio.In(0).Should().Be(3);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Sio_Rr2_ShouldCarryTheHighestPriorityConditionInVectorBits3To1()
    {
        var sio = new Z80Sio();
        sio.Out(3, 0x02); sio.Out(3, 0x10); // WR2 = 10h (shared vector)
        sio.Out(3, 0x01); sio.Out(3, 0x04); // WR1 (B): status affects vector
        ReadRr2(sio).Should().Be(0x16, "nothing pending reports 011");

        sio.Out(3, 0x01); sio.Out(3, 0x14); // channel B: Rx interrupt on all characters
        sio.TryReceive(1, 0x42);
        ReadRr2(sio).Should().Be(0x14, "B Rx character available is 010");

        sio.Out(2, 0x01); sio.Out(2, 0x10); // channel A: Rx interrupt on all characters
        sio.TryReceive(0, 0x41);
        ReadRr2(sio).Should().Be(0x1C, "A Rx character available is 110 and wins over channel B");
    }

    private static byte ReadRr2(Z80Sio sio)
    {
        sio.Out(3, 0x02);
        return sio.In(3);
    }
}
