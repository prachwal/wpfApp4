using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.X68000;

namespace WpfApp4.Emu.Machines.X68000.Tests;

public sealed class X68000VideoTests
{
    [Fact]
    public void GraphicsMemorySharesBytesBetweenEightAndSixteenBitModes()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        const M68kFunctionCode fc = M68kFunctionCode.SupervisorData;
        WriteCrtc(bus, 20, 0x0110);
        bus.WriteByte(0xC00001, 0xAB, fc);
        bus.WriteByte(0xC80001, 0xCD, fc);
        Assert.Equal(0xAB, bus.ReadByte(0xC00001, fc));
        Assert.Equal(0xCD, bus.ReadByte(0xC80001, fc));
        WriteCrtc(bus, 20, 0x0310);
        Assert.Equal(0xCDAB, bus.ReadWordBigEndian(0xC00000, fc));
        bus.WriteWordBigEndian(0xC00000, 0x1234, fc);
        WriteCrtc(bus, 20, 0x0110);
        Assert.Equal(0x34, bus.ReadByte(0xC00001, fc));
        Assert.Equal(0x12, bus.ReadByte(0xC80001, fc));
    }

    [Fact]
    public void GraphicsPagesAndPaletteComposeWithTextPriority()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        const M68kFunctionCode fc = M68kFunctionCode.SupervisorData;
        WriteCrtc(bus, 2, 1); WriteCrtc(bus, 3, 33);
        WriteCrtc(bus, 6, 2); WriteCrtc(bus, 7, 258); WriteCrtc(bus, 20, 0x10);
        bus.WriteByte(0xC00001, 3, fc);
        bus.WriteWordBigEndian(0xE82006, 0x07C0, fc);
        bus.WriteWordBigEndian(0xE82600, 1, fc);
        uint[] frame = new uint[X68000Profile.Width * X68000Profile.Height];
        X68000TextVideo.Render(bus, frame);
        Assert.Equal(0xFFFB0000u, frame[3 * X68000Profile.Width + 9]);

        bus.WriteByte(X68000Bus.TvramBase, 0x80, fc);
        bus.WriteWordBigEndian(0xE82202, 0x003E, fc);
        bus.WriteWordBigEndian(0xE82600, 0x21, fc);
        X68000TextVideo.Render(bus, frame);
        Assert.Equal(0xFF0000FBu, frame[3 * X68000Profile.Width + 9]);
        bus.WriteWordBigEndian(0xE82500, 0x0400, fc); // graphics in front of text
        X68000TextVideo.Render(bus, frame);
        Assert.Equal(0xFFFB0000u, frame[3 * X68000Profile.Width + 9]);
    }

    [Fact]
    public void BackgroundTileUsesPatternRamAndPalette()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        const M68kFunctionCode fc = M68kFunctionCode.SupervisorData;
        WriteCrtc(bus, 2, 1); WriteCrtc(bus, 3, 33);
        WriteCrtc(bus, 6, 2); WriteCrtc(bus, 7, 258); WriteCrtc(bus, 20, 0x10);
        bus.WriteWordBigEndian(0xEB080C, 5, fc);
        bus.WriteWordBigEndian(0xEB080E, 3, fc);
        bus.WriteWordBigEndian(0xEB0808, 3, fc);
        bus.WriteWordBigEndian(0xEBE000, 0x0100, fc);
        bus.WriteByte(0xEB8001, 0x10, fc);
        bus.WriteWordBigEndian(0xE82222, 0x07C0, fc);
        bus.WriteWordBigEndian(0xE82600, 0x40, fc);
        uint[] frame = new uint[X68000Profile.Width * X68000Profile.Height];
        X68000TextVideo.Render(bus, frame);
        Assert.Equal(0xFFFB0000u, frame[3 * X68000Profile.Width + 9]);
        Assert.Equal(0xFF000000u, frame[3 * X68000Profile.Width + 10]);
    }

    [Fact]
    public void SpritePatternsRegistersPaletteAndStateReachTheFrame()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        const M68kFunctionCode fc = M68kFunctionCode.SupervisorData;
        WriteCrtc(bus, 2, 1); WriteCrtc(bus, 3, 97);
        WriteCrtc(bus, 6, 2); WriteCrtc(bus, 7, 514); WriteCrtc(bus, 20, 0x16);
        bus.WriteWordBigEndian(0xEB080C, 5, fc);
        bus.WriteWordBigEndian(0xEB080E, 3, fc);
        bus.WriteWordBigEndian(0xEB0000, 16, fc);
        bus.WriteWordBigEndian(0xEB0002, 16, fc);
        bus.WriteWordBigEndian(0xEB0004, 0x0200, fc);
        bus.WriteWordBigEndian(0xEB0006, 1, fc);
        bus.WriteByte(0xEB8001, 0x10, fc);
        bus.WriteWordBigEndian(0xE82200 + 0x21 * 2, 0x07C0, fc);
        bus.WriteWordBigEndian(0xE82600, 0x0040, fc);
        X68000BusSnapshot state = bus.Capture();
        uint[] frame = new uint[X68000Profile.Width * X68000Profile.Height];
        X68000TextVideo.Render(bus, frame);
        Assert.Equal(0xFFFB0000u, frame[3 * X68000Profile.Width + 9]);
        Assert.Equal(0xFF000000u, frame[3 * X68000Profile.Width + 10]);

        bus.WriteWordBigEndian(0xEB0004, 0x4200, fc); // horizontal flip
        X68000TextVideo.Render(bus, frame);
        Assert.Equal(0xFF000000u, frame[3 * X68000Profile.Width + 9]);
        Assert.Equal(0xFFFB0000u, frame[3 * X68000Profile.Width + 24]);
        bus.Restore(state);
        X68000TextVideo.Render(bus, frame);
        Assert.Equal(0xFFFB0000u, frame[3 * X68000Profile.Width + 9]);
        Assert.Equal(0x10, bus.ReadByte(0xEB8001, fc));
    }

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

    [Fact]
    public void CRTC768By512WindowUsesDisplayStartEndAndWrappedTextScroll()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        WriteCrtc(bus, 2, 1);   // x begin = 1*8+1 = 9
        WriteCrtc(bus, 3, 97);  // x end = 97*8 = 776, inclusive: 768 pixels
        WriteCrtc(bus, 6, 2);   // y begin = 3
        WriteCrtc(bus, 7, 514); // y end = 514, inclusive: 512 lines
        WriteCrtc(bus, 10, 1023);
        WriteCrtc(bus, 11, 1023);
        WriteCrtc(bus, 20, 0x16); // 768x512 at 31.5 kHz, progressive.
        bus.WriteByte(X68000Bus.TvramBase + 1023 * 128 + 1023 / 8, 0x01, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(X68000Bus.TextPaletteBase + 2, 0x07C0, M68kFunctionCode.SupervisorData);
        uint[] frame = new uint[X68000Profile.Width * X68000Profile.Height];

        X68000TextVideo.Render(bus, frame);

        Assert.Equal(0xFFFB0000u, frame[3 * X68000Profile.Width + 9]);
        Assert.Equal(0xFF000000u, frame[3 * X68000Profile.Width + 8]);
        Assert.Equal(0xFF000000u, frame[515 * X68000Profile.Width + 9]);
    }

    [Fact]
    public void CRTCProgressive512By512WindowUsesTextScrollAndLeavesOutsideBlack()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        WriteCrtc(bus, 2, 2);  // x begin 17
        WriteCrtc(bus, 3, 66); // x end 528, inclusive: 512 pixels
        WriteCrtc(bus, 6, 5);  // y begin 6
        WriteCrtc(bus, 7, 517);
        WriteCrtc(bus, 20, 0x15); // 512x512 progressive (HF set).
        bus.WriteByte(X68000Bus.TvramBase, 0x80, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(X68000Bus.TextPaletteBase + 2, 0x07C0, M68kFunctionCode.SupervisorData);
        uint[] frame = new uint[X68000Profile.Width * X68000Profile.Height];

        X68000TextVideo.Render(bus, frame);

        Assert.Equal(0xFFFB0000u, frame[6 * X68000Profile.Width + 17]);
        Assert.Equal(0xFF000000u, frame[6 * X68000Profile.Width + 16]);
        Assert.Equal(0xFF000000u, frame[518 * X68000Profile.Width + 17]);
    }

    private static void WriteCrtc(X68000Bus bus, int register, ushort value) =>
        bus.WriteWordBigEndian(0xE80000 + (uint)(register * 2), value, M68kFunctionCode.SupervisorData);
}
