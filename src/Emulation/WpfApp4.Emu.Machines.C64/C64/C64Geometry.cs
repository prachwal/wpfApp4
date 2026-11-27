using WpfApp4.Emu.Devices;

namespace WpfApp4.Emu.Machines.C64;

/// <summary>Visible picture of the VIC-II: the 320×200 text area plus border. Sizes follow typical emulator "visible area" crops.</summary>
public static class C64Geometry
{
    public const int Columns = 40;
    public const int Rows = 25;
    public const int ScreenWidth = Columns * 8;
    public const int ScreenHeight = Rows * 8;
    public const double DisplayAspectRatio = 4d / 3d;

    public static int BorderLeft(TvStandard standard) => 32;

    /// <summary>Linie obrazu nad oknem tekstu 200 linii (PAL: 272 linie, okno od linii 36; NTSC: 235 linii wg wygaszania VIC 6567R8, okno od linii 10).</summary>
    public static int BorderTop(TvStandard standard, C64VicRevision revision = C64VicRevision.Default) => standard == TvStandard.Pal ? 36 : 10;

    /// <summary>Wysokość widocznego obrazu zgodna z rastrem VIC-II (PAL 272, NTSC 235); szerokość to zawsze 384.</summary>
    public static int RasterHeight(TvStandard standard, C64VicRevision revision = C64VicRevision.Default) =>
        standard == TvStandard.Pal ? 272 : revision == C64VicRevision.Ntsc6567R56A ? 234 : 235;

    public static (int Width, int Height) RasterSize(TvStandard standard, C64VicRevision revision = C64VicRevision.Default) =>
        (ScreenWidth + (2 * BorderLeft(standard)), RasterHeight(standard, revision));

    /// <summary>Pixel width/height so the picture fills a 4:3 TV (PAL ≈ 0.94, NTSC ≈ 0.83).</summary>
    public static double PixelAspectRatio(TvStandard standard, C64VicRevision revision = C64VicRevision.Default)
    {
        var (width, height) = RasterSize(standard, revision);
        return DisplayAspectRatio * height / width;
    }
}
