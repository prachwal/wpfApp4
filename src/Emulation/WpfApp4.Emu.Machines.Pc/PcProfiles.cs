using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>Model płyty. Obie wersje mają ten sam rdzeń i BIOS (XT BIOS nie jest w repo, patrz checklist).</summary>
public enum PcModel
{
    Pc5150,
    Xt5160,
}

/// <summary>Karta graficzna w gnieździe wideo; wybiera się ją razem z profilem.</summary>
public enum PcVideoCard
{
    Cga,
    Mda,
    Hercules,
    Ega,
}

/// <summary>Profil komputera: model i karta graficzna. Id jest zapisywane w ustawieniach i w MCP (<c>select_profile</c>).</summary>
public sealed record PcProfile(string Id, PcModel Model, PcVideoCard Video, string DisplayName)
{
    public bool IsMonochrome => Video is PcVideoCard.Mda or PcVideoCard.Hercules;
}

public static class PcProfiles
{
    public const string DefaultId = "ibm-pc-5150-cga";

    public static IReadOnlyList<PcProfile> All { get; } =
    [
        .. new[] { (PcModel.Pc5150, "IBM PC 5150"), (PcModel.Xt5160, "IBM PC/XT 5160") }.SelectMany(model =>
            new[] { PcVideoCard.Cga, PcVideoCard.Mda, PcVideoCard.Hercules, PcVideoCard.Ega }.Select(video =>
                new PcProfile(ProfileId(model.Item1, video), model.Item1, video, $"{model.Item2} · {VideoName(video)}"))),
    ];

    /// <summary>Id profilu: <c>ibm-pc-5150-cga</c>, <c>ibm-pc-xt-5160-hercules</c> itd.</summary>
    public static string ProfileId(PcModel model, PcVideoCard video) =>
        $"{(model == PcModel.Pc5150 ? "ibm-pc-5150" : "ibm-pc-xt-5160")}-{video.ToString().ToLowerInvariant()}";

    public static PcProfile? Find(string id) =>
        All.FirstOrDefault(profile => string.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Składa wejście dla <see cref="PcMachine.Create"/>: 8088 przy 4,77 MHz, 640 KB, dwie stacje 5,25 cala.</summary>
    public static MachineProfile ToMachineProfile(PcProfile profile) =>
        new(profile.Id, "8086", PcMachine.ClockHz, [], [], [], DisplayName: profile.DisplayName);

    /// <summary>Sprzęt płyty dla profilu; <paramref name="xtIde"/> to karta dysku twardego w gnieździe (rozszerzenie <c>hdc</c>).</summary>
    public static PcHardware Hardware(PcProfile profile, bool xtIde) => new(
        DriveB: true,
        RamKb: 640,
        ExactTiming: false,
        MdaAdapter: profile.Video == PcVideoCard.Mda,
        HerculesAdapter: profile.Video == PcVideoCard.Hercules,
        EgaAdapter: profile.Video == PcVideoCard.Ega,
        XtIde: xtIde);

    private static string VideoName(PcVideoCard video) => video switch
    {
        PcVideoCard.Cga => "CGA",
        PcVideoCard.Mda => "MDA",
        PcVideoCard.Hercules => "Hercules",
        _ => "EGA",
    };
}
