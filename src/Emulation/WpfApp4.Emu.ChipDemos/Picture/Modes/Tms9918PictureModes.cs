using WpfApp4.Emu.Devices.Tms9918;

namespace WpfApp4.Emu.ChipDemos.Picture.Modes;

/// <summary>Wspólne programowanie TMS9918A i render klatki; tryby dziedziczą po tej klasie. Wzorzec dla innych układów.</summary>
public abstract class Tms9918PictureMode : PictureMode
{
    protected const int FrameLeft = 12, FrameTop = 24;   // obszar aktywny w ramce 280×240 (patrz Tms9918a.RenderFrame)

    /// <summary>16 kolorów TMS9918A jako lista ARGB.</summary>
    protected static readonly uint[] Palette = Tms9918a.Palette.ToArray();

    protected static void Register(Tms9918a chip, byte register, byte value)
    {
        chip.Write(1, value);
        chip.Write(1, (byte)(0x80 | register));
    }

    /// <summary>Pusta lista sprite'ów: tablica atrybutów 0x3F80 z terminatorem; domyślnie R5 = 0 wskazywałby na wzory trybu i VDP rysowałby z nich „sprite'y”.</summary>
    protected static void NoSprites(Tms9918a chip)
    {
        chip.Vram[0x3F80] = 0xD0;
        Register(chip, 5, 0x7F);
    }

    protected static PictureRender Capture(Tms9918a chip, int width, int height, int scaleX, int scaleY, uint[] expected)
    {
        var indices = new byte[Tms9918a.FrameSize];
        chip.RenderFrame(indices);
        var pixels = new uint[indices.Length];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = Palette[indices[i]];
        return new PictureRender(new DemoFrame(Tms9918a.FrameWidth, Tms9918a.FrameHeight, pixels, 0), FrameLeft, FrameTop, scaleX, scaleY, width, height, expected);
    }
}

/// <summary>Graphics II: 256×192, w każdym wierszu 8 pikseli dwa kolory z 15 (kolor 0 jest przezroczysty); tablice wzorów i kolorów po 6 KB.</summary>
public sealed class Tms9918Graphics2PictureMode : Tms9918PictureMode
{
    public override string Id => "g2";
    public override string Title => "Graphics II 256×192, 2 kolory na 8×1";
    public override int Width => 256;
    public override int Height => 192;

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var cells = Quantizer.ChooseCellColors(fitted, Palette, 8, 1, 2, [.. Enumerable.Range(1, 15)], []);
        var indices = Quantizer.Map(fitted, Palette, dither, 8, 1, cells);

        var chip = new Tms9918a();
        Register(chip, 0, 0x02);   // M3: Graphics II
        Register(chip, 1, 0x40);   // 16 KB, ekran włączony
        Register(chip, 2, 0x06);   // tablica nazw 0x1800
        Register(chip, 3, 0xFF);   // kolory 0x2000, pełna maska (trzy osobne części ekranu)
        Register(chip, 4, 0x03);   // wzory 0x0000, pełna maska
        Register(chip, 7, 0x01);
        NoSprites(chip);
        for (var i = 0; i < 768; i++) chip.Vram[0x1800 + i] = (byte)i;

        for (var y = 0; y < Height; y++)
        for (var column = 0; column < 32; column++)
        {
            var cell = cells[y * 32 + column];
            int foreground = cell[0], background = cell[1];
            var name = (y >> 3) * 32 + column;
            var address = ((name >> 8) * 0x800) + ((name & 0xFF) * 8) + (y & 7);
            byte bits = 0;
            for (var bit = 0; bit < 8; bit++)
                if (indices[y * Width + column * 8 + bit] == foreground) bits |= (byte)(0x80 >> bit);
            chip.Vram[address] = bits;
            chip.Vram[0x2000 + address] = (byte)((foreground << 4) | background);
        }

        var expected = indices.Select(static index => Palette[index]).ToArray();
        return Capture(chip, Width, Height, 1, 1, expected);
    }
}

/// <summary>Multicolor: 64×48 bloków 4×4 piksele, 15 kolorów (kolor 0 jest przezroczysty); wzór 8 bajtów = 4 pary wierszy bloków.</summary>
public sealed class Tms9918MulticolorPictureMode : Tms9918PictureMode
{
    public override string Id => "multicolor";
    public override string Title => "Multicolor 64×48 bloków, 15 kolorów";
    public override int Width => 64;
    public override int Height => 48;

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var allowed = new[] { Enumerable.Range(1, 15).ToArray() };
        var indices = Quantizer.Map(fitted, Palette, dither, Width, Height, allowed);

        var chip = new Tms9918a();
        Register(chip, 0, 0x00);
        Register(chip, 1, 0x48);   // M2: multicolor, ekran włączony
        Register(chip, 2, 0x02);   // tablica nazw 0x0800
        Register(chip, 4, 0x00);   // wzory 0x0000
        Register(chip, 7, 0x01);
        NoSprites(chip);
        for (var row = 0; row < 24; row++)
        for (var column = 0; column < 32; column++)
            chip.Vram[0x0800 + row * 32 + column] = (byte)((row / 4) * 32 + column);

        for (var blockY = 0; blockY < Height; blockY++)
        for (var cellColumn = 0; cellColumn < 32; cellColumn++)
        {
            var row = blockY / 2;
            var code = (row / 4) * 32 + cellColumn;
            var address = code * 8 + (row % 4) * 2 + (blockY & 1);
            var left = indices[blockY * Width + cellColumn * 2];
            var right = indices[blockY * Width + cellColumn * 2 + 1];
            chip.Vram[address] = (byte)((left << 4) | right);
        }

        var expected = indices.Select(static index => Palette[index]).ToArray();
        return Capture(chip, Width, Height, 4, 4, expected);
    }
}
