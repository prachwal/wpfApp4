using WpfApp4.Emu.Machines.Msx;
using Xunit;

namespace WpfApp4.Modules.Msx.Tests;

public sealed class MsxPpiTests
{
    [Fact]
    public void Ports_ShouldRouteSlotsKeyboardRowAndPortC()
    {
        byte[] bios = new byte[32 * 1024];
        MsxMemory memory = new(bios);
        MsxKeyboard keyboard = new(MsxKeyboard.ForBios(bios));
        keyboard.SetKey(5, 3, true);
        MsxBus bus = new(memory, keyboard);

        bus.Out(0xA8, 0xE4);
        Assert.Equal((byte)0xE4, memory.PrimarySlots);
        Assert.Equal((byte)0xE4, bus.In(0xA8));
        Assert.Equal((byte)0xE4, bus.Ppi.PortA);

        bus.Out(0xAA, 0x05);
        Assert.Equal((byte)0x05, bus.PortC);
        Assert.Equal((byte)0x05, bus.In(0xAA));
        Assert.Equal((byte)0xF7, bus.In(0xA9));

        bus.Out(0xAA, 0x04);
        Assert.Equal((byte)0xFF, bus.In(0xA9));
    }

    [Fact]
    public void ControlPort0xAb_ShouldSupportBsrAndIgnoreModeWord()
    {
        byte[] bios = new byte[32 * 1024];
        MsxMemory memory = new(bios);
        MsxKeyboard keyboard = new(MsxKeyboard.ForBios(bios));
        MsxBus bus = new(memory, keyboard);

        bus.Out(0xA8, 0xE4);
        bus.Out(0xAA, 0x05);

        bus.Out(0xAB, 0x09); // BSR: set bit 4
        Assert.Equal((byte)0x15, bus.PortC);
        Assert.Equal((byte)0x15, bus.In(0xAA));

        bus.Out(0xAB, 0x08); // BSR: clear bit 4
        Assert.Equal((byte)0x05, bus.PortC);

        bus.Out(0xAB, 0x82); // mode word ignored on MSX
        Assert.Equal((byte)0xE4, bus.In(0xA8));
        Assert.Equal((byte)0x05, bus.In(0xAA));
        Assert.Equal((byte)0xFF, bus.In(0xAB));
    }
}
