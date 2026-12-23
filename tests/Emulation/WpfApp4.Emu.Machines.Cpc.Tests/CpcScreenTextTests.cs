using WpfApp4.Emu.Machines.Cpc;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Cpc.Tests;

public sealed class CpcScreenTextTests
{
    [Fact]
    public void WriteProtectionKeepsTheMountedDsk()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cpc-protect-{Guid.NewGuid():N}.dsk");
        try
        {
            byte[] header = new byte[256];
            System.Text.Encoding.ASCII.GetBytes("EXTENDED CPC DSK").CopyTo(header, 0);
            header[0x30] = header[0x31] = 1;
            var source = DskImage.Load(header, writable: true);
            source.FormatTrack(0, 0, [(0, 0, 0xC1, 2)], 0xE5);
            File.WriteAllBytes(path, source.Save());
            var fdc = new Fdc765();
            var drive = new CpcFloppyDrive(fdc, 1, "B");
            drive.Insert(path, writable: false);
            fdc.Advance(1);
            var mounted = Assert.IsType<DskImage>(fdc.Disk(1));
            mounted.Track(0, 0)!.Sectors[0].Data[0] = 0x11;
            Assert.True(drive.SetWritable(true));
            Assert.True(drive.SetWritable(false));
            fdc.Advance(1);
            Assert.Same(mounted, fdc.Disk(1));
            Assert.Equal(0x11, mounted.Track(0, 0)!.Sectors[0].Data[0]);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 40)]
    [InlineData(2, 80)]
    public void TextGridUsesTheActiveGateArrayMode(int mode, int columns)
    {
        var bus = new CpcBus(new CpcMemory(new byte[0x8000], 64), new CpcKeyboard());
        Assert.Equal(columns, CpcScreenText.Columns(bus.Crtc, mode));
        Assert.Equal(25, bus.Rows);
    }

    [Fact]
    public void ScreenReadRecognizesBlockAndLineGlyphs()
    {
        var rom = new byte[0x8000];
        var memory = new CpcMemory(rom, 64);
        var font = new byte[0x800];
        for (int raster = 0; raster < 8; raster++) font[0x89 * 8 + raster] = 0xA5;
        var bus = new CpcBus(memory, new CpcKeyboard());
        for (int raster = 0; raster < 8; raster++)
            memory.Write(CpcGateArray.VideoAddress(0, raster, 0), 0xA5);
        var cells = new byte[1];
        new CpcScreenText(font).Read(memory, bus.Crtc, 2, cells);
        Assert.Equal((byte)0x89, cells[0]);
        Assert.Equal('▚', CpcScreenText.DisplayCharacter(cells[0]));
        Assert.Equal('▒', CpcScreenText.DisplayCharacter(0x7F));
        Assert.Equal('┼', CpcScreenText.DisplayCharacter(0x9F));
    }

    [Fact]
    public void UnknownGraphicsAreRepresentedAsBrailleInTextPreview()
    {
        var memory = new CpcMemory(new byte[0x8000], 64);
        var bus = new CpcBus(memory, new CpcKeyboard());
        for (int raster = 0; raster < 2; raster++)
            memory.Write(CpcGateArray.VideoAddress(0, raster, 0), 0xF0);
        var cells = new byte[1];
        var preview = new char[1];
        new CpcScreenText(memory.Font).Read(memory, bus.Crtc, 2, cells, preview);
        Assert.Equal((byte)'?', cells[0]);
        Assert.Equal('⠁', preview[0]);
    }
}
