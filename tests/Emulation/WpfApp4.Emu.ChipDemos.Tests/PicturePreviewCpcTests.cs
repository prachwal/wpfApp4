using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Picture;
using WpfApp4.Emu.Machines.Cpc;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

/// <summary>
/// Gate Array CPC w trybach 0/1/2 (podgląd obrazka): ramka wyrenderowana przez układ musi używać najwyżej tylu barw, ile pióra ma tryb,
/// tylko barw z 27-kolorowej palety sprzętowej, a piksel trybu zajmuje 4/2/1 punkty ramki (zgodnie z dokumentacją Gate Array: 16/4/2 pióra, 160/320/640 pikseli).
/// </summary>
public sealed class PicturePreviewCpcTests
{
    private static readonly (int Mode, int Pens, int Width, int ScaleX)[] Modes = [(0, 16, 160, 4), (1, 4, 320, 2), (2, 2, 640, 1)];

    public static IEnumerable<object[]> CpcModes() => Modes.Select(static m => new object[] { m.Mode });

    private static PictureMode Mode(int mode) =>
        PictureModeCatalog.Chips.Single(static chip => chip.Key == "cpc").Modes.Single(m => m.Id == $"mode{mode}");

    private static IEnumerable<PictureImage> Sources()
    {
        yield return PictureImage.TestPattern();
        var random = new Random(43);
        var pixels = new uint[320 * 200];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = 0xFF000000u | (uint)random.Next(0x1000000);
        yield return new PictureImage(320, 200, pixels);
    }

    private static IEnumerable<uint> WindowColours(PictureRender render)
    {
        for (var y = 0; y < render.Height * render.ScaleY; y++)
        for (var x = 0; x < render.Width * render.ScaleX; x++)
            yield return render.Frame.Pixels[(render.OriginY + y) * render.Frame.Width + render.OriginX + x];
    }

    [Theory]
    [MemberData(nameof(CpcModes))]
    public void Frame_ShouldUseNoMoreColoursThanThePensOfTheMode(int mode)
    {
        var (_, pens, width, scaleX) = Modes.Single(m => m.Mode == mode);
        var hardware = CpcGateArray.HardwareColors.ToHashSet();
        foreach (var source in Sources())
        foreach (var dither in Enum.GetValues<Dither>())
        {
            var picture = Mode(mode);
            var render = picture.Render(picture.Fit(source), dither);
            var colours = WindowColours(render).ToHashSet();

            colours.Count.Should().BeLessThanOrEqualTo(pens, $"tryb {mode} {dither}: liczba pióra = {pens}");
            colours.Should().OnlyContain(colour => hardware.Contains(colour), "każdy kolor ramki to barwa z palety sprzętowej CPC");
            render.Width.Should().Be(width);
            render.ScaleX.Should().Be(scaleX);
        }
    }

    [Theory]
    [MemberData(nameof(CpcModes))]
    public void Pixel_ShouldOccupyFourTwoOrOneFrameDots(int mode)
    {
        var (_, _, _, scaleX) = Modes.Single(m => m.Mode == mode);
        var picture = Mode(mode);
        var render = picture.Render(picture.Fit(PictureImage.TestPattern()), Dither.None);

        // Każdy piksel trybu to blok scaleX × 1 punktów ramki o jednym kolorze.
        for (var y = 0; y < render.Height; y += 37)
        for (var x = 0; x < render.Width; x++)
        {
            var first = render.Frame.Pixels[(render.OriginY + y) * render.Frame.Width + render.OriginX + x * scaleX];
            for (var sx = 1; sx < scaleX; sx++)
                render.Frame.Pixels[(render.OriginY + y) * render.Frame.Width + render.OriginX + x * scaleX + sx].Should().Be(first, $"tryb {mode}: piksel {x},{y}");
        }
    }

    [Fact]
    public void Mode2_ShouldShowTheHalfAndHalfImageInTwoColours()
    {
        var picture = Mode(2);
        var pixels = new uint[64 * 48];
        for (var y = 0; y < 48; y++)
        for (var x = 0; x < 64; x++) pixels[y * 64 + x] = x < 32 ? 0xFF000000 : 0xFFFFFFFF;

        var render = picture.Render(picture.Fit(new PictureImage(64, 48, pixels)), Dither.None);

        WindowColours(render).ToHashSet().Should().HaveCount(2, "czarny i biały: dwa pióra wystarczą");
        render.Mismatches().Should().Be(0);
    }
}
