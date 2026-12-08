namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>Hardware family of an emulated ZX Spectrum model.</summary>
public enum ZxModelKind
{
    Spectrum48,
    Spectrum128,
    SpectrumPlus2,
    SpectrumPlus3,
    Spectrum16,
    SpectrumPlus2A,
    Pentagon128,
    TimexTc2048,
    TimexTs2068,
}

/// <summary>Hardware parameters for a ZX Spectrum model (16K, 48K, +, 128K, +2, +2A/+2B, +3, Pentagon 128, Timex TC2048 and TS2068).</summary>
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

    /// <summary>The 48K board with only the lower 16 KB of RAM fitted.</summary>
    public static ZxSpectrumModel Spectrum16 { get; } = Spectrum48 with
    {
        Id = "zx16",
        DisplayName = "ZX Spectrum 16K",
        Kind = ZxModelKind.Spectrum16,
    };

    /// <summary>The Spectrum+: the 48K board and ROM in a new case with a better keyboard.</summary>
    public static ZxSpectrumModel SpectrumPlus { get; } = Spectrum48 with
    {
        Id = "zxplus",
        DisplayName = "ZX Spectrum+",
    };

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

    /// <summary>The +2A and +2B: a +3 without the floppy controller, running the same ROMs.</summary>
    public static ZxSpectrumModel SpectrumPlus2A { get; } = SpectrumPlus3 with
    {
        Id = "zxplus2a",
        DisplayName = "ZX Spectrum +2A",
        Kind = ZxModelKind.SpectrumPlus2A,
    };

    /// <summary>
    /// The Pentagon 128 clone: 128K paging and AY, its own frame timing, no contention, and a built-in
    /// Beta 128 disk interface. Frame and clock follow libspectrum's Pentagon timings.
    /// </summary>
    public static ZxSpectrumModel Pentagon128 { get; } = Spectrum128 with
    {
        Id = "pentagon128",
        DisplayName = "Pentagon 128",
        Kind = ZxModelKind.Pentagon128,
        RomFileName = "zx-spectrum-pentagon.rom",
        ClockHz = 3_584_000,
        FrameTStates = 71_680,
    };

    /// <summary>The Timex TC2048: a 48K with the SCLD video chip and a built-in Kempston port.</summary>
    public static ZxSpectrumModel TimexTc2048 { get; } = Spectrum48 with
    {
        Id = "tc2048",
        DisplayName = "Timex TC2048",
        Kind = ZxModelKind.TimexTc2048,
        RomFileName = "zx-spectrum-tc2048.rom",
    };

    /// <summary>
    /// The Timex Sinclair 2068: 60 Hz, SCLD, AY with two joystick ports, 16 KB of ROM and an 8 KB EXROM
    /// (the ROM file holds both).
    /// </summary>
    public static ZxSpectrumModel TimexTs2068 { get; } = Spectrum48 with
    {
        Id = "ts2068",
        DisplayName = "Timex Sinclair 2068",
        Kind = ZxModelKind.TimexTs2068,
        RomFileName = "zx-spectrum-ts2068.rom",
        RomSizeBytes = 24_576,
        ClockHz = 3_528_000,
        FrameTStates = 58_688,
        HasAy = true,
    };

    // Must stay below the models: static initialisers run in textual order.
    public static IReadOnlyList<ZxSpectrumModel> All { get; } =
    [
        Spectrum48,
        Spectrum16,
        SpectrumPlus,
        Spectrum128,
        SpectrumPlus2,
        SpectrumPlus2A,
        SpectrumPlus3,
        Pentagon128,
        TimexTc2048,
        TimexTs2068,
    ];

    /// <summary>RAM in 16 KB banks.</summary>
    public int RamBankCount => Has128Paging ? 8 : Kind == ZxModelKind.Spectrum16 ? 1 : 3;

    /// <summary>The +3 has a 3" drive on a µPD765 (Fdc765 in PIO mode).</summary>
    public bool HasPlus3Disk => Kind == ZxModelKind.SpectrumPlus3;

    /// <summary>The Pentagon has the Beta 128 interface and TR-DOS.</summary>
    public bool HasBetaDisk => Kind == ZxModelKind.Pentagon128;

    public bool HasFloppyDrive => HasPlus3Disk || HasBetaDisk;

    /// <summary>Timex machines: the SCLD screen modes, ports $FF and $F4, and fully decoded ports.</summary>
    public bool IsTimex => Kind is ZxModelKind.TimexTc2048 or ZxModelKind.TimexTs2068;

    public bool HasBuiltInKempston => Kind == ZxModelKind.TimexTc2048;

    /// <summary>Two joystick ports read through AY register 14.</summary>
    public bool HasTimexJoysticks => Kind == ZxModelKind.TimexTs2068;

    /// <summary>Whether a Kempston interface can be plugged in or pulled out.</summary>
    public bool SupportsKempstonInterface => !IsTimex;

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
