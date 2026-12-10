using WpfApp4.Emu.ChipDemos.Picture.Modes;

namespace WpfApp4.Emu.ChipDemos.Picture;

/// <summary>Układ z trybami graficznymi dla podglądu obrazka (<see cref="PicturePreviewDemo"/>).</summary>
public sealed record PictureChip(string Key, string Chip, string Group, IReadOnlyList<PictureMode> Modes);

/// <summary>
/// Jedyna lista układów i ich trybów podglądu obrazka. Dodanie trybu = nowa klasa <see cref="PictureMode"/> i wpis tutaj; testy zbiorcze
/// (<c>PicturePreviewDemoTests</c>) automatycznie sprawdzają każdy tryb: ramka układu musi zgadzać się z kwantyzacją piksel po pikselu.
/// </summary>
public static class PictureModeCatalog
{
    public static IReadOnlyList<PictureChip> Chips { get; } =
    [
        new("tms9918", "TMS9918A (MSX)", "MSX", [new Tms9918Graphics2PictureMode(), new Tms9918MulticolorPictureMode()]),
        new("cga", "CGA (IBM PC)", "IBM PC", [new Cga320PictureMode(1, true), new Cga320PictureMode(1, false), new Cga320PictureMode(0, true), new Cga320PictureMode(0, false), new Cga640PictureMode()]),
        new("ega", "EGA (IBM PC)", "IBM PC", [new Ega200PictureMode(false), new Ega200PictureMode(true), new Ega350PictureMode()]),
        new("vga", "VGA (IBM PC)", "IBM PC", [new Vga13PictureMode(), new Vga12PictureMode()]),
        new("vicii", "VIC-II (C64)", "Commodore", [new VicIIHiresPictureMode(), new VicIIMulticolorPictureMode()]),
        new("ted", "TED 7360 (Plus/4)", "Commodore", [new TedHiresPictureMode(), new TedMulticolorPictureMode()]),
        new("vic20", "VIC-I (VIC-20)", "Commodore", [new Vic20HiresPictureMode(), new Vic20MulticolorPictureMode()]),
        new("zx", "ULA (ZX Spectrum)", "Sinclair", [new ZxSpectrumPictureMode()]),
        new("ql", "ZX8301 (Sinclair QL)", "Sinclair QL", [new SinclairQlPictureMode(false), new SinclairQlPictureMode(true)]),
        new("cpc", "Gate Array (CPC)", "Amstrad CPC", [new CpcPictureMode(0), new CpcPictureMode(1), new CpcPictureMode(2)]),
        new("amiga", "Denise (Amiga)", "Amiga", [new AmigaLoResPictureMode(), new AmigaHiresPictureMode()]),
        new("atarist", "Shifter (Atari ST)", "Atari ST", [new AtariStLowPictureMode(), new AtariStMediumPictureMode(), new AtariStHighPictureMode()]),
    ];
}
