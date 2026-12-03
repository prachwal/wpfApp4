using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>Model płyty. Obie wersje mają ten sam rdzeń i BIOS (XT BIOS nie jest w repo, patrz checklist).</summary>
public enum PcModel
{
    Pc5150,
    Xt5160,
    At5170,
}

/// <summary>Karta graficzna w gnieździe wideo; wybiera się ją razem z profilem.</summary>
public enum PcVideoCard
{
    Cga,
    Mda,
    Hercules,
    Ega,
    Vga,
}

/// <summary>Profil komputera: model i karta graficzna. Id jest zapisywane w ustawieniach i w MCP (<c>select_profile</c>).</summary>
public sealed record PcProfile(string Id, PcModel Model, PcVideoCard Video, string DisplayName)
{
    public bool IsMonochrome => Video is PcVideoCard.Mda or PcVideoCard.Hercules;

    /// <summary>IBM PC/AT 5170: 80286 at 6 MHz, 2 MiB RAM, WD1003 hard disk on the board (no XT-IDE card).</summary>
    public bool IsAt => Model == PcModel.At5170;
}

public static class PcProfiles
{
    public const string DefaultId = "ibm-pc-5150-cga";

    public static IReadOnlyList<PcProfile> All { get; } =
    [
        .. new[] { (PcModel.Pc5150, "IBM PC 5150"), (PcModel.Xt5160, "IBM PC/XT 5160") }.SelectMany(model =>
            new[] { PcVideoCard.Cga, PcVideoCard.Mda, PcVideoCard.Hercules, PcVideoCard.Ega, PcVideoCard.Vga }.Select(video =>
                new PcProfile(ProfileId(model.Item1, video), model.Item1, video, $"{model.Item2} · {VideoName(video)}"))),
        // The AT board carries the EGA (PcAtHardware.EgaAdapter) or, in the VGA profile, a VGA card in its place; MDA and Hercules are not offered on the AT.
        new PcProfile(ProfileId(PcModel.At5170, PcVideoCard.Ega), PcModel.At5170, PcVideoCard.Ega, $"IBM PC/AT 5170 · {VideoName(PcVideoCard.Ega)}"),
        new PcProfile(ProfileId(PcModel.At5170, PcVideoCard.Vga), PcModel.At5170, PcVideoCard.Vga, $"IBM PC/AT 5170 · {VideoName(PcVideoCard.Vga)}"),
    ];

    /// <summary>Id profilu: <c>ibm-pc-5150-cga</c>, <c>ibm-pc-xt-5160-hercules</c>, <c>ibm-pc-at-5170-ega</c> itd.</summary>
    public static string ProfileId(PcModel model, PcVideoCard video) =>
        $"{ModelId(model)}-{video.ToString().ToLowerInvariant()}";

    private static string ModelId(PcModel model) => model switch
    {
        PcModel.Pc5150 => "ibm-pc-5150",
        PcModel.Xt5160 => "ibm-pc-xt-5160",
        _ => "ibm-pc-at-5170",
    };

    public static PcProfile? Find(string id) =>
        All.FirstOrDefault(profile => string.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Składa wejście dla <see cref="PcMachine.Create"/> (8088 przy 4,77 MHz) albo <see cref="PcAtMachine.Create"/> (80286 przy 6 MHz).</summary>
    public static MachineProfile ToMachineProfile(PcProfile profile) => profile.IsAt
        ? new(profile.Id, "80286", PcAtMachine.ClockHz, [], [], [], DisplayName: profile.DisplayName)
        : new(profile.Id, "8086", PcMachine.ClockHz, [], [], [], DisplayName: profile.DisplayName);

    /// <summary>Wyposażenie AT: EGA na płycie, stacja A 1,2 MB, stacja B 1,44 MB, dysk C: na WD1003 (CMOS 12h).</summary>
    /// <summary>Płyta AT: stacja A 1,2 MB, B 1,44 MB; dysk C nie jest zadeklarowany w CMOS, dopóki sesja nie włoży obrazu.</summary>
    public static PcAtHardware AtHardware(PcProfile? profile = null) =>
        new(DriveAType: 2, DriveBType: 4, HardDiskInstalled: false, VgaAdapter: profile?.Video == PcVideoCard.Vga);

    /// <summary>Sprzęt płyty dla profilu; <paramref name="xtIde"/> to karta dysku twardego w gnieździe (rozszerzenie <c>hdc</c>).</summary>
    public static PcHardware Hardware(PcProfile profile, bool xtIde) => new(
        DriveB: true,
        RamKb: 640,
        ExactTiming: false,
        MdaAdapter: profile.Video == PcVideoCard.Mda,
        HerculesAdapter: profile.Video == PcVideoCard.Hercules,
        EgaAdapter: profile.Video is PcVideoCard.Ega or PcVideoCard.Vga,
        VgaAdapter: profile.Video == PcVideoCard.Vga,
        XtIde: xtIde);

    private static string VideoName(PcVideoCard video) => video switch
    {
        PcVideoCard.Cga => "CGA",
        PcVideoCard.Mda => "MDA",
        PcVideoCard.Hercules => "Hercules",
        PcVideoCard.Vga => "VGA",
        _ => "EGA",
    };
}
