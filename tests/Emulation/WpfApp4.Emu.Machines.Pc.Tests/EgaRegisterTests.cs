using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class EgaRegisterTests
{
    private static void Register(EgaAdapter ega, ushort port, byte index, byte value)
    {
        ega.Out(port, index);
        ega.Out((ushort)(port + 1), value);
    }

    private static void Attribute(EgaAdapter ega, byte index, byte value)
    {
        ega.In(0x3DA);
        ega.Out(0x3C0, (byte)(index | 0x20));
        ega.Out(0x3C0, value);
    }

    private static EgaAdapter Graphics(int width, int height)
    {
        var ega = new EgaAdapter();
        Register(ega, 0x3D4, 1, (byte)(width / 8 - 1));
        Register(ega, 0x3D4, 7, (byte)(0x10 | (((height - 1) >> 8) << 1)));
        Register(ega, 0x3D4, 0x12, (byte)(height - 1));
        Register(ega, 0x3D4, 0x13, (byte)(width / 16));
        Register(ega, 0x3D4, 0x18, 0xFF);
        Register(ega, 0x3C4, 1, 1);
        Register(ega, 0x3C4, 4, 6);
        Register(ega, 0x3CE, 5, 0);
        Register(ega, 0x3CE, 6, 5);
        Register(ega, 0x3CE, 8, 0xFF);
        Attribute(ega, 0x12, 0x0F);
        for (byte i = 0; i < 16; i++) Attribute(ega, i, i);
        return ega;
    }

    private static byte[] Frame(EgaAdapter ega)
    {
        var pixels = new byte[ega.GraphicsWidth * ega.GraphicsHeight];
        ega.CopyGraphicsFrameTo(pixels);
        return pixels;
    }

    [Theory]
    [InlineData(320, 200)] // 0Dh
    [InlineData(640, 200)] // 0Eh
    [InlineData(640, 350)] // 0Fh and 10h
    public void PlanesAndPaletteFollowTheProgrammedMode(int width, int height)
    {
        var ega = Graphics(width, height);
        Register(ega, 0x3C4, 2, 1);
        ega.WriteMemory(0xA0000, 0x80);
        Register(ega, 0x3C4, 2, 2);
        ega.WriteMemory(0xA0000, 0x40);
        var pixels = Frame(ega);
        Assert.Equal(1, pixels[0]);
        Assert.Equal(2, pixels[1]);
        Attribute(ega, 0x12, 1);
        Assert.Equal(0, Frame(ega)[1]);
    }

    [Fact]
    public void SplitResetsAddressAndKeepsEgaPanningInBothAreas()
    {
        var ega = Graphics(32, 4);
        Register(ega, 0x3D4, 7, 0);
        Register(ega, 0x3D4, 0x18, 1);
        Register(ega, 0x3D4, 0, 10);
        Register(ega, 0x3D4, 6, 20);
        Register(ega, 0x3D4, 0x10, 12);
        Register(ega, 0x3D4, 0x0D, 16);
        Register(ega, 0x3C4, 2, 1);
        ega.WriteMemory(0xA0010, 0x40);
        ega.WriteMemory(0xA0000, 0x40);
        Attribute(ega, 0x13, 1);
        Attribute(ega, 0x10, 0x21); // bit 5 has no EGA split-panning meaning
        ega.Advance(1000);
        var pixels = Frame(ega);
        Assert.Equal(1, pixels[0]);
        Assert.Equal(1, pixels[2 * 32]);
    }

    [Fact]
    public void StartAddressChangesAtRetraceAndSurvivesRestore()
    {
        var ega = Graphics(32, 4);
        Register(ega, 0x3D4, 0, 10);
        Register(ega, 0x3D4, 6, 20);
        Register(ega, 0x3D4, 7, 0);
        Register(ega, 0x3D4, 0x10, 12);
        Register(ega, 0x3C4, 2, 1);
        ega.WriteMemory(0xA0000, 0x80);
        ega.WriteMemory(0xA0010, 0x40);
        Register(ega, 0x3D4, 0x0D, 16);
        ega.Advance(415);
        Assert.Equal(1, Frame(ega)[0]);
        var state = ega.CaptureState();
        var restored = new EgaAdapter();
        restored.RestoreState(state);
        restored.Advance(1);
        Assert.Equal(1, Frame(restored)[1]);
        Assert.Equal(0, Frame(restored)[0]);
    }

    [Fact]
    public void ReadLoadsAllLatchesAndWriteModeOneCopiesThem()
    {
        var ega = Graphics(640, 350);
        for (byte plane = 0; plane < 4; plane++)
        {
            Register(ega, 0x3C4, 2, (byte)(1 << plane));
            ega.WriteMemory(0xA0000, (byte)(0x11 << plane));
        }
        Register(ega, 0x3CE, 4, 2);
        Assert.Equal(0x44, ega.ReadMemory(0xA0000));
        Register(ega, 0x3C4, 2, 15);
        Register(ega, 0x3CE, 5, 1);
        ega.WriteMemory(0xA0001, 0);
        for (byte plane = 0; plane < 4; plane++)
        {
            Register(ega, 0x3CE, 4, plane);
            Assert.Equal((byte)(0x11 << plane), ega.ReadMemory(0xA0001));
        }
    }

    [Fact]
    public void TextOddEvenAndSequentialFontAccessUseTheSameLatches()
    {
        var ega = new EgaAdapter();
        ega.WriteMemory(0xB8000, 0x41);
        ega.WriteMemory(0xB8001, 0x1E);
        Assert.Equal(0x41, ega.ReadMemory(0xB8000));
        Assert.Equal(0x1E, ega.ReadMemory(0xB8001));
        Register(ega, 0x3C4, 4, 6);
        Register(ega, 0x3C4, 2, 4);
        Register(ega, 0x3CE, 5, 0);
        Register(ega, 0x3CE, 6, 5);
        Register(ega, 0x3CE, 4, 2);
        ega.WriteMemory(0xA0000, 0xA5);
        Assert.Equal(0xA5, ega.ReadMemory(0xA0000));
        Register(ega, 0x3C4, 2, 15);
        Register(ega, 0x3CE, 5, 1);
        ega.WriteMemory(0xA0001, 0);
        Assert.Equal(0xA5, ega.ReadMemory(0xA0001));
    }

    [Fact]
    public void PresetScanAndMaximumScanLineAdvanceTheRowAddress()
    {
        var ega = Graphics(32, 5);
        Register(ega, 0x3D4, 9, 1);
        Register(ega, 0x3D4, 8, 1);
        Register(ega, 0x3C4, 2, 1);
        ega.WriteMemory(0xA0000, 0x80);
        ega.WriteMemory(0xA0004, 0x40);
        var pixels = Frame(ega);
        Assert.Equal(1, pixels[0]);
        Assert.Equal(1, pixels[32 + 1]);
        Assert.Equal(1, pixels[64 + 1]);
        Assert.Equal(0, pixels[96 + 1]);
    }

    [Fact]
    public void CrtcWordAddressAndScanBitsSelectThePlaneOffset()
    {
        var ega = Graphics(32, 4);
        Register(ega, 0x3D4, 0x17, 0x83); // word addressing, row bits enabled
        Register(ega, 0x3C4, 2, 1);
        ega.WriteMemory(0xA0002, 0x80);
        Assert.Equal(1, Frame(ega)[8]);
        Assert.Equal(0, Frame(ega)[16]);

        Register(ega, 0x3D4, 0x17, 0xC2); // byte addressing, scan bit 0 replaces address bit 13
        Register(ega, 0x3D4, 9, 1);
        ega.WriteMemory(0xA2000, 0x80);
        Assert.Equal(1, Frame(ega)[32]);
    }

    [Fact]
    public void ShiftLoadEveryOtherCharacterInterleavesPlanePairs()
    {
        var ega = Graphics(16, 350);
        Register(ega, 0x3C4, 1, 5);
        for (byte plane = 0; plane < 4; plane++)
        {
            Register(ega, 0x3C4, 2, (byte)(1 << plane));
            ega.WriteMemory(0xA0000, (byte)(0x80 >> plane));
        }
        var pixels = Frame(ega);
        Assert.Equal(1, pixels[0]);
        Assert.Equal(2, pixels[1]);
        Assert.Equal(4, pixels[2]);
        Assert.Equal(8, pixels[3]);
        Assert.Equal(2, pixels[8]);
        Assert.Equal(1, pixels[9]);
        Assert.Equal(8, pixels[10]);
        Assert.Equal(4, pixels[11]);
    }

    [Fact]
    public void MonochromeVgaCrtcStillUsesItsSelectedPorts()
    {
        var vga = new VgaAdapter();
        vga.Out(0x3C2, 0xA2);
        vga.Out(0x3B4, 0x0D);
        vga.Out(0x3B5, 0x42);
        Assert.Equal(0x42, vga.In(0x3B5));
        Assert.Equal(0xFF, vga.In(0x3D5));
    }
}
