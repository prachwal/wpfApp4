namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>Hardware family of an emulated ZX Spectrum model.</summary>
public enum ZxModelKind
{
    Spectrum48,
    Spectrum128,
    SpectrumPlus2,
    SpectrumPlus3,
}

/// <summary>Hardware parameters for a ZX Spectrum model (48K, 128K, +2, +3).</summary>
public sealed record ZxSpectrumModel(
    string Id,
    string DisplayName,
    ZxModelKind Kind,
    string RomFileName,
    int RomSizeBytes,
    long ClockHz,
    int FrameTStates,
    bool HasAy,
    bool Has128Paging,
    bool HasPlus3SpecialPaging)
{
    public static ZxSpectrumModel Spectrum48 { get; } = new(
        "zx48",
        "ZX Spectrum 48K",
        ZxModelKind.Spectrum48,
        "zx-spectrum.rom",
        16384,
        3_500_000,
        69_888,
        false,
        false,
        false);

    public static ZxSpectrumModel Spectrum128 { get; } = new(
        "zx128",
        "ZX Spectrum 128K",
        ZxModelKind.Spectrum128,
        "zx-spectrum128.rom",
        32768,
        3_546_900,
        70_908,
        true,
        true,
        false);

    public static ZxSpectrumModel SpectrumPlus2 { get; } = new(
        "zxplus2",
        "ZX Spectrum +2",
        ZxModelKind.SpectrumPlus2,
        "zx-spectrum-plus2.rom",
        32768,
        3_546_900,
        70_908,
        true,
        true,
        false);

    public static ZxSpectrumModel SpectrumPlus3 { get; } = new(
        "zxplus3",
        "ZX Spectrum +3",
        ZxModelKind.SpectrumPlus3,
        "zx-spectrum-plus3.rom",
        65536,
        3_546_900,
        70_908,
        true,
        true,
        true);

    public static IReadOnlyList<ZxSpectrumModel> All { get; } =
    [
        Spectrum48,
        Spectrum128,
        SpectrumPlus2,
        SpectrumPlus3,
    ];

    public static ZxSpectrumModel? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        foreach (var model in All)
        {
            if (string.Equals(model.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                return model;
            }
        }

        return null;
    }
}
