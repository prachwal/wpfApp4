using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.RasterDisplay.Glyphs;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class PcEgaPaletteTests
{
    [Theory]
    [InlineData(200, 0x10, 0xFF555555u)]
    [InlineData(350, 0x21, 0xFF5500AAu)]
    [InlineData(350, 0x08, 0xFF000055u)]
    public void GraphicsUsesAllSixEgaPaletteBits(int height, byte color, uint expected)
    {
        var ega = new EgaAdapter();
        void Register(ushort port, byte index, byte value)
        {
            ega.Out(port, index);
            ega.Out((ushort)(port + 1), value);
        }
        Register(0x3D4, 1, 79);
        Register(0x3D4, 7, (byte)(((height - 1) >> 8) << 1));
        Register(0x3D4, 0x12, (byte)(height - 1));
        Register(0x3D4, 0x18, 255);
        Register(0x3C4, 1, 1);
        Register(0x3C4, 2, 1);
        Register(0x3C4, 4, 6);
        Register(0x3CE, 5, 0);
        Register(0x3CE, 6, 5);
        Register(0x3CE, 8, 255);
        ega.In(0x3DA);
        ega.Out(0x3C0, 0x21);
        ega.Out(0x3C0, color);
        ega.WriteMemory(0xA0000, 0x80);
        var pixels = new uint[PcEmulatorSession.ScreenWidth * PcEmulatorSession.ScreenHeight];
        new PcFrameRenderer(BuiltInRetroFont.Instance).Render(ega, monochrome: false, pixels);
        Assert.Equal(expected, pixels[0]);
    }
}
