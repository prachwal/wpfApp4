using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.ChipDemos.Picture.Modes;

/// <summary>
/// Wspólne kodowanie obrazu dla układu Amiga OCS Denise: paleta adaptacyjna (median cut) kwantyzowana do 12-bitowego RGB OCS (4096 kolorów)
/// oraz zapis planarny do pamięci Chip RAM i renderowanie wszystkich linii PAL przez <see cref="AmigaDenise"/>.
/// </summary>
public abstract class AmigaPictureMode : PictureMode
{
    protected PictureRender RenderPlanar(PictureImage fitted, Dither dither, int planes, ushort bplcon0, ushort ddfStrt, ushort ddfStop, int scaleX)
    {
        var rawPalette = Quantizer.MedianCut(fitted, 1 << planes);
        var ocsPalette = new ushort[rawPalette.Length];
        var palette = new uint[rawPalette.Length];
        for (var i = 0; i < rawPalette.Length; i++)
        {
            ocsPalette[i] = ToOcs12(rawPalette[i]);
            palette[i] = ToArgb12(ocsPalette[i]);
        }

        var indices = Quantizer.Map(fitted, palette, dither);
        var denise = new AmigaDenise();
        var chipRam = new byte[AmigaProfile.ChipRamBytes];

        denise.WriteRegister(0x08E, 0x2C81); // DIWSTRT: linia $2C, piksel $81
        denise.WriteRegister(0x090, 0x2CC1); // DIWSTOP: linia $12C, piksel $1C1
        denise.WriteRegister(0x092, ddfStrt);
        denise.WriteRegister(0x094, ddfStop);
        denise.WriteRegister(0x100, bplcon0);
        denise.WriteRegister(0x102, 0);
        denise.WriteRegister(0x104, 0);
        denise.WriteRegister(0x108, 0);
        denise.WriteRegister(0x10A, 0);

        for (var i = 0; i < ocsPalette.Length; i++)
            denise.WriteRegister((ushort)(0x180 + i * 2), ocsPalette[i]);

        var bytesPerLine = Width / 8;
        var planeSize = bytesPerLine * Height;
        for (var plane = 0; plane < planes; plane++)
        {
            var ptr = (uint)(plane * planeSize);
            denise.WriteRegister((ushort)(0x0E0 + plane * 4), (ushort)(ptr >> 16));
            denise.WriteRegister((ushort)(0x0E2 + plane * 4), (ushort)ptr);
        }

        for (var y = 0; y < Height; y++)
        {
            var rowOffset = y * bytesPerLine;
            for (var x = 0; x < Width; x++)
            {
                var index = indices[y * Width + x];
                var bit = (byte)(0x80 >> (x & 7));
                var byteOffset = rowOffset + (x >> 3);
                for (var plane = 0; plane < planes; plane++)
                {
                    if (((index >> plane) & 1) != 0)
                        chipRam[plane * planeSize + byteOffset] |= bit;
                }
            }
        }

        for (var line = 0; line < AmigaProfile.LinesPerFrame; line++)
            denise.RenderScanline(chipRam, line - AmigaProfile.FirstVisibleLine);

        var pixels = new uint[AmigaProfile.Width * AmigaProfile.Height];
        denise.Frame.CopyTo(pixels);
        var expected = indices.Select(index => palette[index]).ToArray();
        return new PictureRender(new DemoFrame(AmigaProfile.Width, AmigaProfile.Height, pixels, 0), 0, 0, scaleX, 2, Width, Height, expected);
    }

    private static ushort ToOcs12(uint argb)
    {
        var r = Math.Clamp((int)(((argb >> 16) & 0xFF) + 8) / 17, 0, 15);
        var g = Math.Clamp((int)(((argb >> 8) & 0xFF) + 8) / 17, 0, 15);
        var b = Math.Clamp((int)((argb & 0xFF) + 8) / 17, 0, 15);
        return (ushort)((r << 8) | (g << 4) | b);
    }

    private static uint ToArgb12(ushort ocs12)
    {
        var r = (uint)((ocs12 >> 8) & 0xF) * 17;
        var g = (uint)((ocs12 >> 4) & 0xF) * 17;
        var b = (uint)(ocs12 & 0xF) * 17;
        return 0xFF00_0000u | (r << 16) | (g << 8) | b;
    }
}

/// <summary>Amiga OCS LoRes: 320×256, 5 bitplanów, 32 kolory wybrane z 4096 (12-bit RGB).</summary>
public sealed class AmigaLoResPictureMode : AmigaPictureMode
{
    public override string Id => "lores";
    public override string Title => "Denise LoRes 320×256, 32 kolory OCS";
    public override int Width => 320;
    public override int Height => 256;
    public override double PixelAspect => (4.0 / 3.0) / (320.0 / 256.0);

    public override PictureRender Render(PictureImage fitted, Dither dither) =>
        RenderPlanar(fitted, dither, planes: 5, bplcon0: 0x5200, ddfStrt: 0x0038, ddfStop: 0x00D0, scaleX: 2);
}

/// <summary>Amiga OCS HiRes: 640×256, 4 bitplany, 16 kolorów wybranych z 4096 (12-bit RGB).</summary>
public sealed class AmigaHiresPictureMode : AmigaPictureMode
{
    public override string Id => "hires";
    public override string Title => "Denise HiRes 640×256, 16 kolorów OCS";
    public override int Width => 640;
    public override int Height => 256;
    public override double PixelAspect => (4.0 / 3.0) / (640.0 / 256.0);

    public override PictureRender Render(PictureImage fitted, Dither dither) =>
        RenderPlanar(fitted, dither, planes: 4, bplcon0: 0xC200, ddfStrt: 0x003C, ddfStop: 0x00D4, scaleX: 1);
}
