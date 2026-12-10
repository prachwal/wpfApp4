using WpfApp4.Emu.Machines.SinclairQl;

namespace WpfApp4.Emu.ChipDemos.Picture.Modes;

/// <summary>
/// Kodowanie pikseli w pamięci ekranu Sinclair QL, czytane przez <see cref="Zx8301Video"/> (QL Technical Guide, rejestr MC_STAT, 0x18063):
/// mode 4 (bit 3 = 0) to 512 pikseli w wierszu, para bajtów (parzysty = zielony, nieparzysty = czerwony) opisuje 8 pikseli, najstarszy bit pierwszy;
/// mode 8 (bit 3 = 1) to 256 pikseli (każdy rysowany podwójnie), para bajtów opisuje 4: bit 1 pary dwubitowej to zielony (bajt parzysty) albo czerwony (nieparzysty),
/// bit 0 to FLASH (parzysty) albo niebieski (nieparzysty). Wiersz zajmuje 128 bajtów, ekran 0 zaczyna się od 0x20000, ekran 1 od 0x28000.
/// </summary>
internal static class QlScreen
{
    public const int RamSize = 0x30000;
    public const int Screen0 = 0x20000, Screen1 = 0x28000;

    /// <summary>Paleta trybu 4: indeks = zielony·2 + czerwony (czarny, czerwony, zielony, biały).</summary>
    public static readonly uint[] Palette4 = [0xFF000000, 0xFFFF0000, 0xFF00FF00, 0xFFFFFFFF];

    /// <summary>Paleta trybu 8: indeks = zielony + czerwony·2 + niebieski·4.</summary>
    public static readonly uint[] Palette8 = [0xFF000000, 0xFF00FF00, 0xFFFF0000, 0xFFFFFF00, 0xFF0000FF, 0xFF00FFFF, 0xFFFF00FF, 0xFFFFFFFF];

    public static void SetPixel(byte[] ram, int screenBase, bool eightColor, int x, int y, int color, bool flash = false)
    {
        var row = screenBase + y * Zx8301Video.BytesPerLine;
        if (!eightColor)
        {
            var even = row + (x >> 3) * 2;
            var mask = (byte)(1 << (7 - (x & 7)));
            ram[even] = (byte)((ram[even] & ~mask) | ((color & 2) != 0 ? mask : 0));
            ram[even + 1] = (byte)((ram[even + 1] & ~mask) | ((color & 1) != 0 ? mask : 0));
            return;
        }

        var pair = row + (x >> 2) * 2;
        var shift = 6 - (x & 3) * 2;
        var clear = (byte)~(3 << shift);
        ram[pair] = (byte)((ram[pair] & clear) | (((color & 1) != 0 ? 2 : 0) | (flash ? 1 : 0)) << shift);
        ram[pair + 1] = (byte)((ram[pair + 1] & clear) | (((color & 2) != 0 ? 2 : 0) | ((color & 4) != 0 ? 1 : 0)) << shift);
    }
}

/// <summary>
/// ZX8301 w trybie 4 (512×256, 4 kolory) albo 8 (256×256, 8 kolorów). Obraz kodujemy do pamięci ekranu 0, a ramkę renderuje <see cref="Zx8301Video"/>;
/// bit FLASH jest wyłączony, więc ramka jest stała. Pamięć ekranu nie ogranicza kolorów komórkami: każdy piksel ma dowolny kolor z palety trybu.
/// </summary>
public sealed class SinclairQlPictureMode(bool eightColor) : PictureMode
{
    public override string Id => eightColor ? "mode8" : "mode4";
    public override string Title => eightColor ? "QL mode 8 256×256, 8 kolorów" : "QL mode 4 512×256, 4 kolory";
    public override int Width => eightColor ? 256 : 512;
    public override int Height => 256;
    public override double PixelAspect => (4.0 / 3.0) / (Width / 256.0);

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var palette = eightColor ? QlScreen.Palette8 : QlScreen.Palette4;
        var indices = Quantizer.Map(fitted, palette, dither);

        var ram = new byte[QlScreen.RamSize];
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
            QlScreen.SetPixel(ram, QlScreen.Screen0, eightColor, x, y, indices[y * Width + x]);

        var pixels = new uint[Zx8301Video.Width * Zx8301Video.Height];
        new Zx8301Video().Render(ram, (byte)(eightColor ? 0x08 : 0x00), pixels);

        var expected = indices.Select(index => palette[index]).ToArray();
        return new PictureRender(new DemoFrame(Zx8301Video.Width, Zx8301Video.Height, pixels, 0),
            OriginX: 0, OriginY: 0, ScaleX: eightColor ? 2 : 1, ScaleY: 1, Width, Height, expected);
    }
}
