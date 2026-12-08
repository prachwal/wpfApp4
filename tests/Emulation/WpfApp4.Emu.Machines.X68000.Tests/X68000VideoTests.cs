using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.X68000;

namespace WpfApp4.Emu.Machines.X68000.Tests;

public sealed class X68000VideoTests
{
    [Fact]
    public void FourPlanesDecodeMsbFirstPixelAndGrbiTextPalette()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        bus.WriteByte(0xE00000, 0x80, M68kFunctionCode.SupervisorData); // index bit 0
        bus.WriteByte(0xE20000, 0x80, M68kFunctionCode.SupervisorData); // index bit 1 => 3
        bus.WriteWordBigEndian(0xE82206, 0x07C0, M68kFunctionCode.SupervisorData); // GRBi red
        uint[] frame = new uint[X68000Profile.Width * X68000Profile.Height];
        X68000TextVideo.Render(bus, frame);
        Assert.Equal(0xFFFB0000u, frame[0]); // 5-bit channel 31 with I=0 expands to 62/63.
        Assert.Equal(0xFF000000u, frame[1]);
    }

    [Fact]
    public void TextVideoRejectsWrongOutputGeometry()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        Assert.Throws<ArgumentException>(() => X68000TextVideo.Render(bus, new uint[4]));
    }
}
