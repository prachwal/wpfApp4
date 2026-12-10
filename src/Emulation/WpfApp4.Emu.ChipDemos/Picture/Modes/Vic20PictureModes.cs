using WpfApp4.Emu.Devices.Vic6560;

namespace WpfApp4.Emu.ChipDemos.Picture.Modes;

/// <summary>
/// Pamięć wideo VIC-I na szynie VIC-20: 14-bitowa przestrzeń VIC widzi tylko pamięć CPU $0000-$1FFF (adresy VIC $2000-$3FFF)
/// i ROM/IO od $8000. Macierz ekranu leży pod adresem VIC $2400 (CPU $0400, blok rozszerzenia 3 KB), generator znaków pod $3000 (CPU $1000),
/// więc $9005 = $9C. Kolor znaku trafia do osobnej pamięci kolorów (10 bitów adresu).
/// </summary>
internal sealed class Vic20Screen
{
    public const int ScreenBase = 0x2400, CharBase = 0x3000, Columns = 22, GlyphCount = 7;

    public Vic20Screen(Vic6560Standard standard = Vic6560Standard.Pal)
    {
        Vic = new Vic6560(address => Memory[address & 0x3FFF], address => Color[address & 0x3FF], standard);
    }

    public byte[] Memory { get; } = new byte[0x4000];
    public byte[] Color { get; } = new byte[0x400];
    public Vic6560 Vic { get; }

    /// <summary>Rejestry ekranu: 22 kolumny, <paramref name="rows"/> wierszy, znaki 8×8 albo 8×16, kolory w $900E i $900F ($08 w $900F = tryb normalny).</summary>
    public void Program(int rows, bool doubleHeight, int screen, int border, int aux, bool reverse = false, int volume = 0)
    {
        var pal = Vic.Standard == Vic6560Standard.Pal;
        Vic.Write(0x00, (byte)(pal ? 0x0C : 0x05));
        Vic.Write(0x01, (byte)(pal ? 0x26 : 0x19));
        Vic.Write(0x02, Columns);
        Vic.Write(0x03, (byte)((rows << 1) | (doubleHeight ? 1 : 0)));
        Vic.Write(0x05, 0x9C);
        Vic.Write(0x0E, (byte)((aux << 4) | (volume & 0x0F)));
        Vic.Write(0x0F, (byte)((screen << 4) | (reverse ? 0 : 0x08) | (border & 7)));
    }

    public void SetCell(int index, int code, int color)
    {
        Memory[ScreenBase + index] = (byte)code;
        Color[index] = (byte)color;
    }

    /// <summary>Siedem prostych znaków: 0 puste, 1 pełny, 2 szachownica, 3 lewa połowa, 4 cztery pary bitów (tło, ramka, znak, pomocniczy), 5 górna połowa, 6 przekątna.</summary>
    public void FillGlyphs(int height)
    {
        for (var code = 0; code < GlyphCount; code++)
        for (var line = 0; line < height; line++)
            Memory[CharBase + code * height + line] = Glyph(code, line, height);
    }

    public static byte Glyph(int code, int line, int height) => code switch
    {
        1 => 0xFF,
        2 => (line & 1) == 0 ? (byte)0xAA : (byte)0x55,
        3 => 0xF0,
        4 => 0x1B,
        5 => line < height / 2 ? (byte)0xFF : (byte)0x00,
        6 => (byte)(0x80 >> (line & 7)),
        _ => 0x00,
    };

    public uint Pixel(int x, int y) => Vic.FrameBuffer[y * Vic.FrameWidth + x];
}

/// <summary>
/// Wspólne programowanie VIC-I dla obrazka. VIC-I nie ma trybu bitmapowego: obraz powstaje ze znaków, a kod znaku w macierzy ekranu ma 8 bitów,
/// więc różnych komórek jest najwyżej 256. Pole 22×23 komórek 8×8 (506 komórek) się nie zmieści, a 22×11 komórek 8×16 (242) tak:
/// każda komórka dostaje własny znak i obraz ma 176×176 punktów.
/// </summary>
public abstract class Vic20PictureMode : PictureMode
{
    protected const int Rows = 11, CellHeight = 16;

    protected static readonly uint[] Palette = Vic6560.Palette;

    /// <summary>Ramka układu: sam obszar znaków (bez ramki), wyrenderowany z pamięci wideo.</summary>
    private protected static PictureRender Capture(Vic20Screen screen, int width, int scaleX, uint[] expected)
    {
        var vic = screen.Vic;
        vic.RenderFrame();
        return new PictureRender(new DemoFrame(vic.FrameWidth, vic.FrameHeight, vic.FrameBuffer.ToArray(), 0), 0, 0, scaleX, 1, width, vic.FrameHeight, expected);
    }
}

/// <summary>
/// Hires: 176×176, w każdej komórce 8×16 dwa kolory: tło wspólne ($900F bity 4–7, jeden z 16) i kolor znaku z pamięci kolorów (jeden z 8, bit 3 = 0).
/// </summary>
public sealed class Vic20HiresPictureMode : Vic20PictureMode
{
    public override string Id => "hires";
    public override string Title => "VIC-I hires 176×176, 2 kolory na 8×16 (tło wspólne)";
    public override int Width => 176;
    public override int Height => 176;
    public override double PixelAspect => (4.0 / 3.0) / (176.0 / 176.0);

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var all = Enumerable.Range(0, 16).ToArray();
        var background = Quantizer.ChooseCellColors(fitted, Palette, Width, Height, 1, all, [])[0][0];
        var cells = Quantizer.ChooseCellColors(fitted, Palette, 8, CellHeight, 1, [.. Enumerable.Range(0, 8).Where(index => index != background)], [background]);
        var indices = Quantizer.Map(fitted, Palette, dither, 8, CellHeight, cells);

        var screen = new Vic20Screen();
        screen.Program(Rows, true, background, 0, 0);
        for (var cell = 0; cell < cells.Length; cell++)
        {
            var (row, column) = (cell / Vic20Screen.Columns, cell % Vic20Screen.Columns);
            screen.SetCell(cell, cell, cells[cell][1]);
            for (var line = 0; line < CellHeight; line++)
            {
                byte bits = 0;
                for (var bit = 0; bit < 8; bit++)
                    if (indices[(row * CellHeight + line) * Width + column * 8 + bit] == cells[cell][1]) bits |= (byte)(0x80 >> bit);
                screen.Memory[Vic20Screen.CharBase + cell * CellHeight + line] = bits;
            }
        }

        return Capture(screen, Width, 1, indices.Select(static index => Palette[index]).ToArray());
    }
}

/// <summary>
/// Multicolor: 88×176 (piksel = 2 punkty VIC), komórka 4×16. Pary bitów: 00 = tło ($900F bity 4–7), 01 = kolor ramki ($900F bity 0–2),
/// 10 = kolor znaku (pamięć kolorów bity 0–2, bit 3 = 1 włącza multicolor), 11 = kolor pomocniczy ($900E bity 4–7). Trzy kolory wspólne dobierane raz
/// dla całego obrazu, czwarty (kolor znaku) osobno w każdej komórce.
/// </summary>
public sealed class Vic20MulticolorPictureMode : Vic20PictureMode
{
    public override string Id => "multicolor";
    public override string Title => "VIC-I multicolor 88×176, 4 kolory na 4×16 (3 wspólne)";
    public override int Width => 88;
    public override int Height => 176;
    public override double PixelAspect => (4.0 / 3.0) / (88.0 / 176.0);

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var all = Enumerable.Range(0, 16).ToArray();
        var background = Quantizer.ChooseCellColors(fitted, Palette, Width, Height, 1, all, [])[0][0];
        var border = Quantizer.ChooseCellColors(fitted, Palette, Width, Height, 1, [.. Enumerable.Range(0, 8).Where(index => index != background)], [background])[0][1];
        var aux = Quantizer.ChooseCellColors(fitted, Palette, Width, Height, 1, [.. all.Where(index => index != background && index != border)], [background, border])[0][2];
        var cells = Quantizer.ChooseCellColors(fitted, Palette, 4, CellHeight, 1, [.. Enumerable.Range(0, 8).Where(index => index != background && index != border && index != aux)], [background, border, aux]);
        var indices = Quantizer.Map(fitted, Palette, dither, 4, CellHeight, cells);

        var screen = new Vic20Screen();
        screen.Program(Rows, true, background, border, aux);
        for (var cell = 0; cell < cells.Length; cell++)
        {
            var (row, column) = (cell / Vic20Screen.Columns, cell % Vic20Screen.Columns);
            var foreground = cells[cell][3];
            screen.SetCell(cell, cell, foreground | 8);
            for (var line = 0; line < CellHeight; line++)
            {
                byte bits = 0;
                for (var pair = 0; pair < 4; pair++)
                {
                    var index = indices[(row * CellHeight + line) * Width + column * 4 + pair];
                    var code = index == background ? 0 : index == border ? 1 : index == foreground ? 2 : 3;
                    bits |= (byte)(code << (6 - pair * 2));
                }
                screen.Memory[Vic20Screen.CharBase + cell * CellHeight + line] = bits;
            }
        }

        return Capture(screen, Width, 2, indices.Select(static index => Palette[index]).ToArray());
    }
}
